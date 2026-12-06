using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ctrlgen;

//One model file's text and the name diagnostics call it by.
public sealed record SourceFile(string Name, string Text);

//Gathers a configs directory's files and the calcs directory's beside it, their subfolders' too, running each *.gen and taking what it prints as the file its name says.
public static class Expander
{
	//The extensions a configs file carries; a *.gen file's name with .gen removed must end in one.
	public static readonly string[] Extensions = { ".svc", ".manifest", ".const", ".type", ".enum", ".struct", ".node", ".telem", ".share", ".cmd", ".sm" };

	//The extension every file in the calcs directory carries.
	public const string CalcExtension = ".calc";

	//The extensions of the files that declare the constants, types and services a file that stands alone may name, which a render of one file reads from the configs.
	public static readonly string[] Declaring = { ".svc", ".const", ".type", ".enum", ".struct", ".node", ".sm" };

	private static readonly TimeSpan GenTimeout = TimeSpan.FromSeconds(60);

	//Reads every model file below the configs directory, then every calc below the calcs directory when there is one, each in path order, writing each generated one at the same place under its expand directory so its errors point somewhere real.
	public static List<SourceFile> Load(string modelDir, string expandDir, Diagnostics diagnostics, string calcsDir = null, string calcsExpandDir = null)
	{
		List<SourceFile> sources = new();
		Read(modelDir, expandDir, false, sources, diagnostics);
		if (calcsDir != null)
			Read(calcsDir, calcsExpandDir, true, sources, diagnostics);
		return sources;
	}

	//Reads the configs a render of one file needs from the configs directory: only the files that declare constants and types, and never the file it renders.
	public static List<SourceFile> LoadDeclaring(string modelDir, string expandDir, string rendered, Diagnostics diagnostics)
	{
		List<SourceFile> sources = new();
		Read(modelDir, expandDir, false, sources, diagnostics, Declaring, Path.GetFullPath(rendered));
		return sources;
	}

	//Reads one file a render stands alone on, running it when it is a *.gen, which must make a file of the extension given.
	public static SourceFile LoadOne(string path, string extension, string expandDir, Diagnostics diagnostics)
	{
		string name = Path.GetFileName(path);
		string produced = name.EndsWith(".gen") ? name[..^4] : name;
		Location location = new(Relative(path), 1);
		if (!produced.EndsWith(extension))
		{
			diagnostics.Error(location, $"'{name}' is not a {extension} file");
			return null;
		}
		if (!File.Exists(path))
		{
			diagnostics.Error(null, $"no file '{path}'");
			return null;
		}
		if (!name.EndsWith(".gen"))
			return new SourceFile(Relative(path), File.ReadAllText(path));

		string text = Run(path, Path.GetDirectoryName(Path.GetFullPath(path)), location, diagnostics);
		if (text == null)
			return null;
		string expanded = Path.Combine(expandDir, produced);
		Files.WriteIfChanged(expanded, text);
		return new SourceFile(Relative(expanded), text);
	}

	//Reads a directory's model files, only those with an extension in only when it is given, leaving out the file at skip.
	private static void Read(string dir, string expandDir, bool calcs, List<SourceFile> sources, Diagnostics diagnostics, string[] only = null, string skip = null)
	{
		if (!Directory.Exists(dir))
		{
			diagnostics.Error(null, $"no {(calcs ? "calcs" : "configs")} directory '{dir}'");
			return;
		}

		IEnumerable<string> paths = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
			.Select(i => Path.GetRelativePath(dir, i).Replace('\\', '/'))
			.Where(i => !i.Split('/').Any(j => j.StartsWith('.')))
			.OrderBy(i => i, StringComparer.Ordinal);
		foreach (string relative in paths)
		{
			string path = Path.Combine(dir, relative);
			string name = Path.GetFileName(path);
			if (name.EndsWith(".md"))
				continue;

			Location location = new(Relative(path), 1);
			string produced = name.EndsWith(".gen") ? name[..^4] : name;
			if ((only != null && !only.Any(produced.EndsWith)) || Path.GetFullPath(path) == skip)
				continue;
			if (!calcs && produced.EndsWith(CalcExtension))
			{
				diagnostics.Error(location, $"'{name}' is a calc, which goes in the calcs directory beside the configs");
				continue;
			}
			if (calcs && !produced.EndsWith(CalcExtension))
			{
				diagnostics.Error(location, $"'{name}' is not a calc; the calcs directory holds only .calc and .calc.gen files");
				continue;
			}

			if (name.EndsWith(".gen"))
			{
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
				diagnostics.Error(location, $"'{name}' is not a model file (.svc, .manifest, .const, .type, .enum, .struct, .node, .telem, .share, .cmd, .sm or .gen)");
			}
		}
	}

	public static bool IsModelFile(string name) => name.EndsWith(CalcExtension) || Extensions.Any(name.EndsWith);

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
