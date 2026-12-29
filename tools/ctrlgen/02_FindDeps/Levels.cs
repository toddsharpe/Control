using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static ctrlgen.Phases.FindDeps;

namespace ctrlgen.FindDeps
{
	public sealed record Level(string Folder, string Node, bool Beside, Level Above)
	{
		public string In(string path) => Folder.Length == 0 ? path : $"{Folder}/{path}";

		public IEnumerable<Level> Outward()
		{
			for (Level at = this; at != null; at = at.Above)
				yield return at;
		}
	}

	public sealed class Levels
	{
		private const string Nodes = "nodes";
		private const string Node = "node";
		private const string Shared = "imports";

		private readonly string _company;
		private readonly Level _top = new("", null, false, null);
		private readonly Level _own;
		private readonly Dictionary<(string Kind, string Name), List<(Level Level, string Path)>> _files = [];

		private Levels(string company, string folder, bool loose, Errors errors)
		{
			_company = company;
			_own = folder == null ? null : new Level(folder, null, loose, _top);
			foreach (Level level in _own == null ? [_top] : new[] { _own, _top })
			{
				if (level.Beside)
				{
					foreach (string file in Held(level.Folder))
						Add(level, file);
					continue;
				}
				Fill(level, errors);
				foreach (string file in Held(level.In(Node)).Where(i => KindOf(Path.GetFileName(i)) == Node))
					Add(level, file);
				foreach (string node in Inner(level.In(Nodes)))
				{
					Level inner = Within(level, node);
					if (System.IO.File.Exists(Full(inner.In($"{node}_{Node}.yaml"))))
						Add(level, inner.In($"{node}_{Node}.yaml"));
					Fill(inner, errors);
				}
			}
		}

		public string Folder => _own?.Folder;

		public bool Loose => _own is { Beside: true };

		public static Levels Around(string full, Errors errors)
		{
			string vehicle = Path.GetDirectoryName(full);
			while (vehicle != null && !Vehicle(vehicle))
				vehicle = Path.GetDirectoryName(vehicle);
			string company = vehicle == null ? Company(full) : null;
			if (company != null)
				return new Levels(company, null, false, errors);
			string folder = vehicle ?? Path.GetDirectoryName(full);
			string name = Path.GetFileName(folder);
			if (Spelling.Folder(name))
				return new Levels(Path.GetDirectoryName(folder), name, vehicle == null, errors);
			errors.Add(null, $"the model's folder '{name}' names the folder its code goes in, under the namespace's, so it is a plain name: letters, digits, underscores, hyphens and dots, starting with a letter or digit");
			return null;
		}

		public string Full(string path) => Path.Combine(_company, path);

		public string Show(string path) => Path.GetRelativePath(Environment.CurrentDirectory, Full(path));

		public string Within(string full) => Path.GetRelativePath(_company, full).Replace('\\', '/');

		public Level Of(string path)
		{
			Level level = _own != null && path.StartsWith(_own.Folder + "/", StringComparison.Ordinal) ? _own : _top;
			string[] parts = path[level.In("").Length..].Split('/');
			string node = parts.Length >= 3 && parts[0] == Nodes ? parts[1] : KindOf(parts[^1]) == Node ? NameOf(parts[^1]) : null;
			return node == null ? level : level.Beside ? new Level(level.Folder, node, true, level) : Within(level, node);
		}

		public IEnumerable<string> Every(string kind) => _files.Where(i => i.Key.Kind == kind).SelectMany(i => i.Value).Select(i => i.Path).Distinct().OrderBy(i => i, StringComparer.Ordinal);

		public List<string> Find(IEnumerable<Level> seen, string kind, string name) =>
			[.. _files.GetValueOrDefault((kind, name), []).Where(i => seen.Contains(i.Level)).Select(i => i.Path).Distinct().OrderBy(i => i, StringComparer.Ordinal)];

		public string Missing(IEnumerable<Level> seen, string kind, string name)
		{
			string folders = kind == Node ? $"{Nodes}/{name}/ or {Node}/" : string.Join(" or ", Folders(kind).Select(i => $"{i}/"));
			List<string> places = [.. seen.Where(i => i.Beside).Select(i => Show(i.Folder)).Distinct()];
			string[] levels = [.. seen.Where(i => !i.Beside).Select(i => Show(i.Folder)).Distinct()];
			places.Add($"{folders} of {(levels.Length == 1 ? levels[0] : $"{string.Join(", ", levels[..^1])} or {levels[^1]}")}");
			string deeper = kind == Block ? ", or in a folder under one" : "";
			return $"{FileOf(kind, name)} in {string.Join(", or in ", places)}{deeper}, and there is none";
		}

		public IEnumerable<(string Name, List<string> Paths)> Twice(string kind) => _files.Where(i => i.Key.Kind == kind)
			.Select(i => (i.Key.Name, Paths: i.Value.Select(j => j.Path).Distinct().OrderBy(j => j, StringComparer.Ordinal).ToList())).Where(i => i.Paths.Count > 1).OrderBy(i => i.Name, StringComparer.Ordinal);

		public string Unseen(string kind, string name)
		{
			(Level level, string path) = _files.GetValueOrDefault((kind, name), []).OrderBy(i => i.Path, StringComparer.Ordinal).FirstOrDefault();
			return path == null ? "" : $"; {Show(path)} is seen only by the files of {Show(level.Folder)}";
		}

		private static string[] Folders(string kind) => kind == Block ? [Blocks] : Phases.ParseConfig.Importable.Contains(kind) ? [kind, Shared] : [kind];

		private static Level Within(Level level, string node) => new(level.In($"{Nodes}/{node}"), node, false, level);

		private static bool Vehicle(string folder)
		{
			try
			{
				return Directory.GetFiles(folder, "*.yaml").Any(i => KindOf(Path.GetFileName(i)) == Manifest);
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
		}

		private static string Company(string full)
		{
			string kind = KindOf(Path.GetFileName(full));
			string level = Path.GetDirectoryName(full);
			if (kind != Node || Path.GetFileName(level) == Node)
			{
				while (kind == Block && level != null && Path.GetFileName(level) != Blocks)
					level = Path.GetDirectoryName(level);
				if (level == null || !Folders(kind).Contains(Path.GetFileName(level)))
					return null;
				level = Path.GetDirectoryName(level);
			}
			string above = Path.GetDirectoryName(level);
			string company = above != null && Path.GetFileName(above) == Nodes ? Path.GetDirectoryName(above) : level;
			try
			{
				return company != null && Directory.GetDirectories(company).Any(Vehicle) ? company : null;
			}
			catch (UnauthorizedAccessException)
			{
				return null;
			}
		}

		private void Add(Level level, string path)
		{
			string file = Path.GetFileName(path);
			if (KindOf(file) is not string kind)
				return;
			if (!_files.TryGetValue((kind, NameOf(file)), out List<(Level, string)> held))
				_files[(kind, NameOf(file))] = held = [];
			held.Add((level, path));
		}

		private void Fill(Level level, Errors errors)
		{
			foreach (string kind in Kinds.Where(i => i is not (Node or Manifest or Block)))
			{
				foreach (string file in Folders(kind).SelectMany(i => Held(level.In(i))).Where(i => KindOf(Path.GetFileName(i)) == kind))
					Add(level, file);
			}
			if (Directory.Exists(Full(level.In(Blocks))))
				Under(level, level.In(Blocks), [], errors);
		}

		private void Under(Level level, string folder, List<string> held, Errors errors)
		{
			string full = Full(folder);
			try
			{
				string real = Path.TrimEndingDirectorySeparator(new DirectoryInfo(full).ResolveLinkTarget(true)?.FullName ?? (held.Count == 0 ? Path.GetFullPath(full) : Path.Combine(held[^1], Path.GetFileName(folder))));
				if (held.Any(i => i == real || i.StartsWith(real + Path.DirectorySeparatorChar)))
				{
					errors.Add(null, $"{Show(folder)} leads to {Path.GetRelativePath(Environment.CurrentDirectory, real)}, a folder that holds it; a link under {Blocks}/ may not lead back up, since the search for blocks would never end");
					return;
				}
				foreach (string file in Held(folder).Where(i => KindOf(Path.GetFileName(i)) == Block))
					Add(level, file);
				foreach (string inner in Inner(folder))
					Under(level, $"{folder}/{inner}", [.. held, real], errors);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				errors.Add(null, $"{Show(folder)} cannot be searched for blocks: {e.Message}");
			}
		}

		private IEnumerable<string> Held(string folder) => !Directory.Exists(Full(folder)) ? []
			: Directory.GetFiles(Full(folder), "*.yaml").Select(i => $"{folder}/{Path.GetFileName(i)}").OrderBy(i => i, StringComparer.Ordinal);

		private IEnumerable<string> Inner(string folder) => !Directory.Exists(Full(folder)) ? []
			: Directory.GetDirectories(Full(folder)).Select(Path.GetFileName).OrderBy(i => i, StringComparer.Ordinal);
	}
}
