using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Ctrlgen;

//One model file's text and the name an error calls it by.
public sealed record SourceFile(string Name, string Text);

//Where a load reads a model's files, each by its path under the configs directory, as share/fc_to_pyro_share.yaml.
public abstract class ModelFiles
{
	//Whether the configs hold the file at a path, or a *.gen that makes it.
	public abstract bool Exists(string path);

	//The file at a path, run from its *.gen when that is what the configs hold, or null after saying why it could not be.
	public abstract SourceFile Read(string path, Diagnostics diagnostics);

	//A path as an error shows it.
	public virtual string Show(string path) => path;
}

//A configs directory on disk, each *.gen's output written at its path under the expand directory so its errors point somewhere real.
public sealed class DiskFiles : ModelFiles
{
	private readonly string _configs;
	private readonly string _expand;

	public DiskFiles(string configs, string expand)
	{
		_configs = configs;
		_expand = expand;
	}

	public override bool Exists(string path) => File.Exists(Path.Combine(_configs, path)) || File.Exists(Path.Combine(_configs, path + ".gen"));

	public override SourceFile Read(string path, Diagnostics diagnostics)
	{
		string full = Path.Combine(_configs, path);
		if (File.Exists(full))
			return new SourceFile(Relative(full), File.ReadAllText(full));

		string gen = full + ".gen";
		string text = Gen.Run(gen, new Location(Relative(gen), 1), diagnostics);
		if (text == null)
			return null;
		string expanded = Path.Combine(_expand, path);
		Files.WriteIfChanged(expanded, text);
		return new SourceFile(Relative(expanded), text);
	}

	public override string Show(string path) => Relative(Path.Combine(_configs, path));

	//A path as an error shows it, from where ctrlgen was run.
	private static string Relative(string path) => Path.GetRelativePath(Environment.CurrentDirectory, path);
}

//A model's files in memory, each by its path under the configs, as a test gives them.
public sealed class MemoryFiles : ModelFiles
{
	private readonly IReadOnlyDictionary<string, string> _files;

	public MemoryFiles(IReadOnlyDictionary<string, string> files)
	{
		_files = files;
	}

	public override bool Exists(string path) => _files.ContainsKey(path);

	public override SourceFile Read(string path, Diagnostics diagnostics) => new(path, _files[path]);
}

//A *.gen file: any program that prints the model file its name, less .gen, says it makes.
public static class Gen
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	//Runs one *.gen from its own directory and returns what it printed, or null after reporting why it failed.
	public static string Run(string path, Location location, Diagnostics diagnostics)
	{
		string full = Path.GetFullPath(path);
		string name = Path.GetFileName(path);
		ProcessStartInfo start = new(full)
		{
			WorkingDirectory = Path.GetDirectoryName(full),
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false
		};

		try
		{
			using Process process = Process.Start(start);
			System.Threading.Tasks.Task<string> stdout = process.StandardOutput.ReadToEndAsync();
			System.Threading.Tasks.Task<string> stderr = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(Timeout))
			{
				process.Kill();
				diagnostics.Error(location, $"'{name}' ran for more than {Timeout.TotalSeconds} s");
				return null;
			}

			if (process.ExitCode != 0)
			{
				string reason = stderr.Result.Trim();
				diagnostics.Error(location, $"'{name}' exited with {process.ExitCode}" + (reason.Length > 0 ? $": {reason}" : ""));
				return null;
			}

			return stdout.Result;
		}
		catch (Win32Exception e)
		{
			diagnostics.Error(location, $"'{name}' could not run ({e.Message}); give it a #! line and make it executable");
			return null;
		}
	}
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
