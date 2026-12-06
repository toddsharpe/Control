using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//One model file's text and the name diagnostics call it by.
public sealed record SourceFile(string Name, string Text);

//Reads a model from one root file, a manifest, a node or a file that stands alone, and every file it names in turn, each found at a path its kind and name fix under the configs directory, in its node's folder first when a node names it; it reads no other file.
public static class Expander
{
	//The kinds a model file holds, each named by its file's suffix and kept in a folder of that name under the configs, as share/Fc_to_Pyro_share.yaml holds a share, or in the folder of the one node it belongs to; a *.gen file's name with .gen removed must end in one.
	public static readonly string[] Kinds = { "svc", "manifest", "const", "type", "enum", "struct", "node", "telem", "share", "cmd", "sm", "calc" };

	//The kinds a file may import, which declare the services, constants, types and node enums it names.
	public static readonly string[] Importable = { "svc", "const", "type", "enum", "struct", "node" };

	//What each kind is called where an error names one.
	private static readonly Dictionary<string, string> Names = new()
	{
		["svc"] = "services",
		["manifest"] = "manifest",
		["const"] = "constants",
		["type"] = "types",
		["enum"] = "enum",
		["struct"] = "struct",
		["node"] = "node",
		["telem"] = "telemetry",
		["share"] = "share",
		["cmd"] = "commands",
		["sm"] = "machine",
		["calc"] = "calc"
	};

	private static readonly Regex Plain = new("^[A-Za-z_][A-Za-z0-9_]*$");

	//The kind a file's name says it holds, <name>_<kind>.yaml, or null for none.
	public static string KindOf(string name)
	{
		if (!name.EndsWith(".yaml"))
			return null;
		string stem = name[..^5];
		int at = stem.LastIndexOf('_');
		string kind = at < 1 ? null : stem[(at + 1)..];
		return kind != null && Names.ContainsKey(kind) ? kind : null;
	}

	//What a kind is called where an error names one.
	public static string Describe(string kind) => Names.GetValueOrDefault(kind ?? "", "model");

	//Where a file of a kind and name is under the configs when no node owns it: <kind>/<name>_<kind>.yaml.
	public static string PathOf(string kind, string name) => $"{kind}/{name}_{kind}.yaml";

	//Where a file of a kind and name may be, in the order a load looks: a node's file in the node's folder, then in node/; any other file in the folder of the node naming it, when a node does, then in its kind's folder.
	public static IEnumerable<string> PathsOf(string kind, string name, string node)
	{
		string folder = kind == "node" ? name : node;
		if (folder != null)
			yield return $"{folder}/{name}_{kind}.yaml";
		yield return PathOf(kind, name);
	}

	//The node a file at a path belongs to: a node's file to its node, any other file to the node whose folder holds it, and one in its kind's folder or at the top to none.
	private static string NodeOf(string path)
	{
		string name = Path.GetFileName(path);
		if (KindOf(name) == "node")
			return name[..^"_node.yaml".Length];
		int slash = path.IndexOf('/');
		string folder = slash < 0 ? null : path[..slash];
		return folder == null || Names.ContainsKey(folder) ? null : folder;
	}

	private static readonly TimeSpan GenTimeout = TimeSpan.FromSeconds(60);

	//Reads the root file, then each file it names, wholly when a manifest or node names it and only for what it declares when imported, until nothing names a file unread.
	public static ModelSyntax Load(ModelFiles files, string root, Diagnostics diagnostics)
	{
		Parser parser = new(diagnostics);
		Dictionary<string, (SourceFile Source, IReadOnlyList<FileReference> References, bool Whole)> read = new();
		Dictionary<FileReference, string> found = new();
		Queue<(string Path, bool Whole)> queue = new();

		//Finds each file the file at a path names, looking first in the folder of the node it belongs to.
		void Follow(IEnumerable<FileReference> references, string from, bool whole)
		{
			foreach (FileReference r in references)
			{
				if (!Plain.IsMatch(r.Name))
				{
					diagnostics.Error(r.Location, $"'{r.Name}' is not a plain name; a file is named by one, and found at {PathOf(r.Kind, "<name>")}");
					continue;
				}
				string[] paths = PathsOf(r.Kind, r.Name, NodeOf(from)).ToArray();
				string path = paths.FirstOrDefault(files.Exists);
				if (path == null)
				{
					diagnostics.Error(r.Location, $"{(r.Import ? $"import '{r.Name}_{r.Kind}'" : $"{Describe(r.Kind)} '{r.Name}'")} would be {string.Join(" or ", paths)}, and there is {(paths.Length == 1 ? "no such file" : "neither")}");
					continue;
				}
				found[r] = path;
				queue.Enqueue((path, whole && !r.Import));
			}
		}

		if (!files.Exists(root))
		{
			diagnostics.Error(null, $"no file '{files.Show(root)}'");
			return parser.Model;
		}
		queue.Enqueue((root, true));
		while (queue.Count > 0)
		{
			(string path, bool whole) = queue.Dequeue();
			if (read.TryGetValue(path, out var known))
			{
				if (whole && !known.Whole)
				{
					read[path] = (known.Source, known.References, true);
					Follow(known.References.Where(i => !i.Declaring), path, true);
				}
				continue;
			}

			SourceFile source = files.Read(path, diagnostics);
			IReadOnlyList<FileReference> references = source == null ? Array.Empty<FileReference>() : parser.Parse(source);
			read[path] = (source, references, whole);
			Follow(references.Where(i => whole || i.Declaring), path, whole);
		}

		foreach ((SourceFile source, IReadOnlyList<FileReference> references, _) in read.Values.Where(i => i.Source != null))
		{
			parser.Model.Imports[source.Name] = references.Where(i => i.Import)
				.Select(i => found.TryGetValue(i, out string path) ? read.GetValueOrDefault(path).Source?.Name : null)
				.Where(i => i != null)
				.ToList();
		}
		return parser.Model;
	}

	//Finds the configs directory a root file is under and the file's path there: a manifest sits at the configs' top, and every other file in its kind's folder or its node's.
	public static bool Locate(string file, out string configs, out string path, Diagnostics diagnostics)
	{
		string name = Path.GetFileName(file);
		string produced = name.EndsWith(".gen") ? name[..^4] : name;
		string kind = KindOf(produced);
		string folder = Path.GetDirectoryName(Path.GetFullPath(file));
		configs = folder;
		path = produced;
		if (kind == null)
		{
			diagnostics.Error(null, $"'{name}' is not a model file, <name>_<kind>.yaml with a kind of {string.Join(", ", Kinds)}, or a .gen making one");
			return false;
		}
		if (kind == "manifest")
			return true;
		configs = Path.GetDirectoryName(folder);
		path = $"{Path.GetFileName(folder)}/{produced}";
		return true;
	}

	//Runs one *.gen from its own directory and returns what it printed, or null after reporting why it failed.
	internal static string Run(string path, string directory, Location location, Diagnostics diagnostics)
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

	internal static string Relative(string path) => Path.GetRelativePath(Environment.CurrentDirectory, path);
}

//Where a load reads a model's files, each by its path under the configs directory, as share/Fc_to_Pyro_share.yaml.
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
			return new SourceFile(Expander.Relative(full), File.ReadAllText(full));

		string gen = full + ".gen";
		string text = Expander.Run(gen, Path.GetDirectoryName(Path.GetFullPath(gen)), new Location(Expander.Relative(gen), 1), diagnostics);
		if (text == null)
			return null;
		string expanded = Path.Combine(_expand, path);
		Files.WriteIfChanged(expanded, text);
		return new SourceFile(Expander.Relative(expanded), text);
	}

	public override string Show(string path) => Expander.Relative(Path.Combine(_configs, path));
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
