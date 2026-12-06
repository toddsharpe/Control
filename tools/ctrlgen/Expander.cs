using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ctrlgen;

//One model file's text and the name diagnostics call it by.
public sealed record SourceFile(string Name, string Text);

//Gathers a configs directory's files, its subfolders' too, running each *.gen and taking what it prints as the file its name says.
public static class Expander
{
	//The extensions a model file carries; a *.gen file's name with .gen removed must end in one.
	public static readonly string[] Extensions = { ".svc", ".node", ".calc", ".telem", ".share", ".cmd", ".sm" };

	private static readonly TimeSpan GenTimeout = TimeSpan.FromSeconds(60);

	//Reads every model file below the directory in path order, writing each generated one at the same place under expandDir so its errors point somewhere real.
	public static List<SourceFile> Load(string modelDir, string expandDir, Diagnostics diagnostics)
	{
		List<SourceFile> sources = new();
		if (!Directory.Exists(modelDir))
		{
			diagnostics.Error(null, $"no configs directory '{modelDir}'");
			return sources;
		}

		IEnumerable<string> paths = Directory.GetFiles(modelDir, "*", SearchOption.AllDirectories)
			.Select(i => Path.GetRelativePath(modelDir, i).Replace('\\', '/'))
			.Where(i => !i.Split('/').Any(j => j.StartsWith('.')))
			.OrderBy(i => i, StringComparer.Ordinal);
		foreach (string relative in paths)
		{
			string path = Path.Combine(modelDir, relative);
			string name = Path.GetFileName(path);
			if (name.EndsWith(".md"))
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

				string text = Run(path, Path.GetDirectoryName(path), location, diagnostics);
				if (text == null)
					continue;

				string expanded = Path.Combine(expandDir, Path.GetDirectoryName(relative), produced);
				Files.WriteIfChanged(expanded, text);
				sources.Add(new SourceFile(Relative(expanded), text));
			}
			else if (IsModelFile(name))
			{
				sources.Add(new SourceFile(Relative(path), File.ReadAllText(path)));
			}
			else
			{
				diagnostics.Error(location, $"'{name}' is not a model file (.svc, .node, .calc, .telem, .share, .cmd, .sm or .gen)");
			}
		}

		return sources;
	}

	public static bool IsModelFile(string name) => Extensions.Any(name.EndsWith);

	//Runs one *.gen from its own directory and returns what it printed, or null after reporting why it failed.
	private static string Run(string path, string directory, Location location, Diagnostics diagnostics)
	{
		ProcessStartInfo start = new(Path.GetFullPath(path))
		{
			WorkingDirectory = directory,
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
