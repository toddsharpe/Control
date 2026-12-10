using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ctrlgen;

//Where a model's files are under its configs: a manifest at the top, a node's file in its node's folder, and any other in its kind's folder, the naming node's first, or in imports/.
public static class Layout
{
	//The folder the shared files no kind's folder holds are in, the constants, types, structs and shares among them.
	public const string Imports = "imports";

	//The folder each node's own folder is in, nodes/<node, lowercased>/, as nodes/fc/ is Fc's.
	public const string Nodes = "nodes";

	//Where a file of a kind and name is under the configs when no node owns it: <kind>/<name>_<kind>.yaml.
	public static string PathOf(FileKind kind, string name) => $"{kind.Suffix}/{kind.FileOf(name)}";

	//Where a file of a kind and name may be, in the order a load looks: a node's in its folder, then node/; any other in its namer's kind folder, then the top's kind folder, then imports/.
	public static IEnumerable<string> Candidates(FileKind kind, string name, string node)
	{
		if (kind == Kinds.Node)
		{
			yield return $"{Nodes}/{name.ToLowerInvariant()}/{kind.FileOf(name)}";
			yield return PathOf(kind, name);
			yield break;
		}
		if (node != null)
			yield return $"{Nodes}/{node}/{PathOf(kind, name)}";
		yield return PathOf(kind, name);
		yield return $"{Imports}/{kind.FileOf(name)}";
	}

	//The node folder the files a file at a path names are looked for in first: a node's file its node's, any other file in a node's folder that node's, and one at the top none.
	public static string NodeOf(string path)
	{
		string[] parts = path.Split('/');
		if (parts.Length >= 3 && parts[0] == Nodes)
			return parts[1];
		string name = Path.GetFileName(path);
		return Kinds.Of(name) == Kinds.Node ? Kinds.StemOf(name, Kinds.Node).ToLowerInvariant() : null;
	}

	//The node folder that owns a file in a kind's folder there, nodes/<node>/<kind>/<file>, by the name an error calls the file, whatever leads its path; null for a file at the top, which every node shares.
	public static string OwnerOf(string file)
	{
		string[] parts = file.Replace('\\', '/').Split('/');
		return parts.Length >= 4 && parts[^4] == Nodes && parts[^2] == Kinds.Of(parts[^1])?.Suffix ? parts[^3] : null;
	}

	//The node folder a node's or task's own file looks in first: nodes/<node>/ for a node's file there or a task's in its task/ folder, and the folder its name gives for a node's file kept in node/.
	public static string FolderOf(string file)
	{
		string[] parts = file.Replace('\\', '/').Split('/');
		if (parts.Length >= 3 && parts[^3] == Nodes && Kinds.Of(parts[^1]) == Kinds.Node)
			return parts[^2];
		return OwnerOf(file) ?? (Kinds.Of(parts[^1]) == Kinds.Node ? Kinds.StemOf(parts[^1], Kinds.Node).ToLowerInvariant() : null);
	}

	//Finds the configs directory a file on disk is under and its path there, from where its kind says it sits; false after saying where it would go.
	public static bool Locate(string file, out string configs, out string path, Diagnostics diagnostics)
	{
		string name = Path.GetFileName(file);
		string produced = name.EndsWith(".gen") ? name[..^4] : name;
		FileKind kind = Kinds.Of(produced);
		string folder = Path.GetDirectoryName(Path.GetFullPath(file));
		configs = folder;
		path = produced;
		if (kind == null)
		{
			diagnostics.Error(null, $"'{name}' is not a model file, <name>_<kind>.yaml with a kind of {string.Join(", ", Kinds.All.Select(i => i.Suffix))}, or a .gen making one");
			return false;
		}
		if (kind == Kinds.Manifest)
			return true;

		string parent = Path.GetDirectoryName(folder);
		string grandparent = Path.GetDirectoryName(parent ?? "");
		string at = Path.GetFileName(folder);
		if (kind == Kinds.Node && Path.GetFileName(parent) == Nodes)
		{
			configs = grandparent;
			path = $"{Nodes}/{at}/{produced}";
			return true;
		}
		if (at == kind.Suffix && Path.GetFileName(grandparent) == Nodes)
		{
			configs = Path.GetDirectoryName(grandparent);
			path = $"{Nodes}/{Path.GetFileName(parent)}/{kind.Suffix}/{produced}";
			return true;
		}
		if (at == kind.Suffix || (at == Imports && kind != Kinds.Node))
		{
			configs = parent;
			path = $"{at}/{produced}";
			return true;
		}

		diagnostics.Error(null, kind == Kinds.Node
			? $"'{name}' is in {at}/, but a node's file is in its node's folder, {Nodes}/<node>/, or in node/"
			: $"'{name}' is in {at}/, but a {Kinds.Describe(kind)} file is in {kind.Suffix}/ or {Imports}/ at the configs' top, or in {kind.Suffix}/ in its node's folder");
		return false;
	}
}
