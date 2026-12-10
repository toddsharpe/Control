using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//A model file one file names: the kind and name that fix its path, where it is named, whether it is an import, and whether it is read even when the file naming it is read only for what it declares.
public sealed record FileRef(FileKind Kind, string Name, Location Location, bool Import, bool Declaring);

//Reads a model from one root file, a manifest, a node or a file that stands alone, and every file it names in turn, each at the path its kind and name fix under the configs; it reads no other file.
public static class Loader
{
	//One file a load has read: its text, the files it names, and whether it was read wholly or only for what it declares.
	private sealed record Read(SourceFile Source, IReadOnlyList<FileRef> Names, bool Whole);

	//Whether a name is plain, a letter or underscore then letters, digits and underscores, as a file is named by.
	private static bool Plain(string name) => name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(i => char.IsAsciiLetterOrDigit(i) || i == '_');

	//Reads the root file, then each file it names, wholly when a manifest or node names it and only for what it declares when imported, until nothing names a file unread.
	public static Declarations Load(ModelFiles files, string root, Diagnostics diagnostics)
	{
		Reader reader = new(diagnostics);
		Dictionary<string, Read> read = new();
		Dictionary<FileRef, string> found = new();
		Queue<(string Path, bool Whole)> queue = new();

		//Finds each file the file at a path names, looking first in the folder of the node it belongs to.
		void Follow(IEnumerable<FileRef> names, string from, bool whole)
		{
			foreach (FileRef r in names)
			{
				if (!Plain(r.Name))
				{
					diagnostics.Error(r.Location, $"'{r.Name}' is not a plain name; a file is named by one, and found at {Layout.PathOf(r.Kind, "<name>")}");
					continue;
				}
				string[] paths = Layout.Candidates(r.Kind, r.Name, Layout.NodeOf(from)).ToArray();
				string path = paths.FirstOrDefault(files.Exists);
				if (path == null)
				{
					string named = r.Import ? $"import '{r.Name}_{r.Kind.Suffix}'" : $"{Kinds.Describe(r.Kind)} '{r.Name}'";
					string none = paths.Length == 1 ? "no such file" : paths.Length == 2 ? "neither" : "none of them";
					diagnostics.Error(r.Location, $"{named} would be {string.Join(" or ", paths)}, and there is {none}");
					continue;
				}
				found[r] = path;
				queue.Enqueue((path, whole && !r.Import));
			}
		}

		if (!files.Exists(root))
		{
			diagnostics.Error(null, $"no file '{files.Show(root)}'");
			return reader.Declarations;
		}
		queue.Enqueue((root, true));
		while (queue.Count > 0)
		{
			(string path, bool whole) = queue.Dequeue();
			if (read.TryGetValue(path, out Read known))
			{
				//A file first read for what it declares is followed the rest of the way once something names it whole.
				if (whole && !known.Whole)
				{
					read[path] = known with { Whole = true };
					Follow(known.Names.Where(i => !i.Declaring), path, true);
				}
				continue;
			}

			SourceFile source = files.Read(path, diagnostics);
			IReadOnlyList<FileRef> names = source == null ? Array.Empty<FileRef>() : reader.Read(source);
			read[path] = new Read(source, names, whole);
			Follow(names.Where(i => whole || i.Declaring), path, whole);
		}

		foreach (Read file in read.Values.Where(i => i.Source != null))
		{
			reader.Declarations.Imports[file.Source.Name] = file.Names.Where(i => i.Import)
				.Select(i => found.TryGetValue(i, out string path) ? read.GetValueOrDefault(path)?.Source?.Name : null)
				.Where(i => i != null)
				.ToList();
		}
		return reader.Declarations;
	}
}
