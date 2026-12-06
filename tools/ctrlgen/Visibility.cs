using System.Collections.Generic;
using System.IO;

namespace Ctrlgen;

//What each model file sees of what others declare: itself, the files it imports, and theirs in turn, so a file that stands alone renders from its imports alone.
public sealed class Visibility
{
	private readonly IReadOnlyDictionary<string, List<string>> _imports;
	private readonly Dictionary<string, HashSet<string>> _seen = new();

	public Visibility(IReadOnlyDictionary<string, List<string>> imports)
	{
		_imports = imports;
	}

	//Whether the file at one location sees a declaration at another; a file no load read, which has no imports to go by, sees everything.
	public bool Sees(Location from, Location declared)
	{
		if (from?.File == null || declared?.File == null || from.File == declared.File || !_imports.ContainsKey(from.File))
			return true;
		return Closure(from.File).Contains(declared.File);
	}

	//Why a file does not see a declaration, naming the import that would show it.
	public static string Hidden(string what, Location declared) =>
		$"{what} is declared in {declared.File}, which this file does not import; add {Path.GetFileNameWithoutExtension(declared.File)} to its imports";

	//Every file a file imports, through any number of others.
	private HashSet<string> Closure(string file)
	{
		if (_seen.TryGetValue(file, out HashSet<string> seen))
			return seen;

		seen = new HashSet<string>();
		Stack<string> pending = new();
		pending.Push(file);
		while (pending.Count > 0)
		{
			foreach (string import in _imports.GetValueOrDefault(pending.Pop(), new List<string>()))
			{
				if (seen.Add(import))
					pending.Push(import);
			}
		}
		_seen[file] = seen;
		return seen;
	}
}
