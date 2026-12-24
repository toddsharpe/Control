using System.Collections.Generic;
using System.Linq;

namespace ctrlgen.FindDeps
{
	/*
	 * Files.
	 */
	public record File(string Path, string Within, string Kind, string Owner, object Model, List<string> Imports)
	{
		public string Name => System.IO.Path.GetFileName(Path)[..^(Phases.FindDeps.Whole.Contains(Kind) ? ".yaml".Length : $"_{Kind}.yaml".Length)];
	}

	public record Files(File Root, Dictionary<string, File> ByPath, Dictionary<(string From, string Kind, string Name), string> Links, bool Loose, string Folder)
	{
		public File Manifest => Root.Kind == Phases.FindDeps.Manifest ? Root : null;

		public File Find(string from, string kind, string name) => Links.TryGetValue((from, kind, name), out string path) ? ByPath.GetValueOrDefault(path) : null;

		public IEnumerable<File> Of(string kind) => ByPath.Values.Where(i => i.Kind == kind);
	}
}
