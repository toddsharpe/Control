using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ctlgen;

//One model file's text and the name diagnostics call it by.
public sealed record SourceFile(string Name, string Text);

//Gathers a model directory's files, running each *.gen and taking what it prints as the file its name says.
public static class Expander
{
	//The extensions a model file carries; a *.gen file's name with .gen removed must end in one.
	public static readonly string[] Extensions = { ".svc", ".node", ".telem", ".share", ".cmd", ".sm" };

	private static readonly TimeSpan GenTimeout = TimeSpan.FromSeconds(60);

	//Reads every model file in name order, writing each generated one under expandDir so its errors point somewhere real.
	public static List<SourceFile> Load(string modelDir, string expandDir, Diagnostics diagnostics)
	{
		List<SourceFile> sources = new();
		if (!Directory.Exists(modelDir))
		{
			diagnostics.Error(null, $"no model directory '{modelDir}'");
			return sources;
		}

		IEnumerable<string> paths = Directory.GetFiles(modelDir).OrderBy(i => Path.GetFileName(i), StringComparer.Ordinal);
		foreach (string path in paths)
		{
			string name = Path.GetFileName(path);
			if (name.StartsWith('.') || name.EndsWith(".md"))
				continue;

			Location location = new(Relative(path), 1);
			if (name.EndsWith(".gen"))
			{
				string produced = name[..^4];
				if (!IsModelFile(produced))
				{
					diagnostics.Error(location, $"'{name}' names no model file; call it <name>.node.gen, <name>.share.gen and so on");
					continue;
				}

				string text = Run(path, modelDir, location, diagnostics);
				if (text == null)
					continue;

				Directory.CreateDirectory(expandDir);
				string expanded = Path.Combine(expandDir, produced);
				Files.WriteIfChanged(expanded, text);
				sources.Add(new SourceFile(Relative(expanded), text));
			}
			else if (IsModelFile(name))
			{
				sources.Add(new SourceFile(Relative(path), File.ReadAllText(path)));
			}
			else
			{
				diagnostics.Error(location, $"'{name}' is not a model file (.svc, .node, .telem, .share, .cmd, .sm or .gen)");
			}
		}

		return sources;
	}

	public static bool IsModelFile(string name) => Extensions.Any(name.EndsWith);

	//Runs one *.gen from the model directory and returns what it printed, or null after reporting why it failed.
	private static string Run(string path, string modelDir, Location location, Diagnostics diagnostics)
	{
		ProcessStartInfo start = new(Path.GetFullPath(path))
		{
			WorkingDirectory = modelDir,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false
		};

		try
		{
			using Process process = Process.Start(start);
			System.Threading.Tasks.Task<string> stdout = process.StandardOutput.ReadToEndAsync();
			System.Threading.Tasks.Task<string> stderr = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(GenTimeout))
			{
				process.Kill();
				diagnostics.Error(location, $"'{Path.GetFileName(path)}' ran for more than {GenTimeout.TotalSeconds} s");
				return null;
			}

			if (process.ExitCode != 0)
			{
				string reason = stderr.Result.Trim();
				diagnostics.Error(location, $"'{Path.GetFileName(path)}' exited with {process.ExitCode}" + (reason.Length > 0 ? $": {reason}" : ""));
				return null;
			}

			return stdout.Result;
		}
		catch (Win32Exception e)
		{
			diagnostics.Error(location, $"'{Path.GetFileName(path)}' could not run ({e.Message}); give it a #! line and make it executable");
			return null;
		}
	}

	private static string Relative(string path) => Path.GetRelativePath(Environment.CurrentDirectory, path);
}

//Writes generated files only when their text changes, so an unchanged model leaves timestamps alone.
public static class Files
{
	public static void WriteIfChanged(string path, string text)
	{
		if (File.Exists(path) && File.ReadAllText(path) == text)
			return;

		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
		File.WriteAllText(path, text);
	}
}
