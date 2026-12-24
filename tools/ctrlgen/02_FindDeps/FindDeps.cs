using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ctrlgen.FindDeps;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class FindDeps
	{
		private static readonly Dictionary<string, string> Called = new()
		{
			["svc"] = "services",
			["manifest"] = "manifest",
			["const"] = "constants",
			["type"] = "types",
			["enum"] = "enum",
			["node"] = "node",
			["task"] = "task",
			["telem"] = "telemetry",
			["share"] = "share",
			["devices"] = "device list",
			["commands"] = "commands",
			["sm"] = "machine",
			["block"] = "block",
			["alarms"] = "alarms"
		};

		private sealed record Reference(string From, string Kind, P.Text Name, bool Import, bool Optional = false, string Why = "", bool Shallow = false);

		public const string Manifest = "manifest";
		public const string Block = "block";
		public const string Blocks = "blocks";

		public static readonly string[] Whole = ["commands", "alarms"];

		public static string KindOf(string fileName)
		{
			if (!fileName.EndsWith(".yaml"))
				return null;
			string stem = fileName[..^5];
			int at = stem.LastIndexOf('_');
			return at < 1 || !Called.ContainsKey(stem[(at + 1)..]) ? null : stem[(at + 1)..];
		}

		public static IEnumerable<string> Candidates(string kind, string name, string node)
		{
			string file = Whole.Contains(kind) ? $"{name}.yaml" : $"{name}_{kind}.yaml";
			if (kind == "node")
			{
				yield return $"nodes/{name}/{file}";
				yield return $"node/{file}";
				yield break;
			}
			string folder = kind == Block ? Blocks : kind;
			bool importable = ParseConfig.Importable.Contains(kind);
			if (node != null)
				yield return $"nodes/{node}/{folder}/{file}";
			if (node != null && importable)
				yield return $"nodes/{node}/imports/{file}";
			yield return $"{folder}/{file}";
			if (importable)
				yield return $"imports/{file}";
		}

		public static string OwnerOf(string path)
		{
			string[] parts = path.Split('/');
			if (parts.Length >= 3 && parts[0] == "nodes")
				return parts[1];
			string name = parts[^1];
			return KindOf(name) == "node" ? name[..^"_node.yaml".Length] : null;
		}

		private static Dictionary<string, List<string>> BlockFiles(string configs, Func<string, string> show, Errors errors)
		{
			List<string> files = [];
			void Under(string folder, List<string> held)
			{
				string full = Path.Combine(configs, folder);
				try
				{
					string real = Path.TrimEndingDirectorySeparator(new DirectoryInfo(full).ResolveLinkTarget(true)?.FullName ?? (held.Count == 0 ? Path.GetFullPath(full) : Path.Combine(held[^1], Path.GetFileName(folder))));
					if (held.Any(i => i == real || i.StartsWith(real + Path.DirectorySeparatorChar)))
					{
						errors.Add(null, $"{show(folder)} leads to {Path.GetRelativePath(Environment.CurrentDirectory, real)}, a folder that holds it; a link under {Blocks}/ may not lead back up, since the search for blocks would never end");
						return;
					}
					files.AddRange(Directory.GetFiles(full, $"*_{Block}.yaml").Select(i => $"{folder}/{Path.GetFileName(i)}"));
					foreach (string inner in Directory.GetDirectories(full).Select(Path.GetFileName).OrderBy(i => i, StringComparer.Ordinal))
						Under($"{folder}/{inner}", [.. held, real]);
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					errors.Add(null, $"{show(folder)} cannot be searched for blocks: {e.Message}");
				}
			}

			if (Directory.Exists(Path.Combine(configs, Blocks)))
				Under(Blocks, []);
			if (Directory.Exists(Path.Combine(configs, "nodes")))
			{
				foreach (string node in Directory.GetDirectories(Path.Combine(configs, "nodes")).Select(Path.GetFileName).OrderBy(i => i, StringComparer.Ordinal))
				{
					if (Directory.Exists(Path.Combine(configs, "nodes", node, Blocks)))
						Under($"nodes/{node}/{Blocks}", []);
				}
			}
			return files.OrderBy(i => i, StringComparer.Ordinal).GroupBy(i => Path.GetFileName(i)[..^$"_{Block}.yaml".Length]).ToDictionary(i => i.Key, i => i.ToList());
		}

		private static string Model(string folder)
		{
			bool Holds(string at)
			{
				try
				{
					return Directory.GetFiles(at, "*.yaml").Any(i => KindOf(Path.GetFileName(i)) == Manifest);
				}
				catch (UnauthorizedAccessException)
				{
					return false;
				}
			}

			while (folder != null && !Holds(folder))
				folder = Path.GetDirectoryName(folder);
			return folder;
		}

		private static IEnumerable<string> Services(string configs)
		{
			List<string> folders = ["svc", "imports"];
			if (Directory.Exists(Path.Combine(configs, "nodes")))
				folders.AddRange(Directory.GetDirectories(Path.Combine(configs, "nodes")).SelectMany(i => (string[])[$"nodes/{Path.GetFileName(i)}/svc", $"nodes/{Path.GetFileName(i)}/imports"]));
			return folders.Where(i => Directory.Exists(Path.Combine(configs, i)))
				.SelectMany(i => Directory.GetFiles(Path.Combine(configs, i), "*_svc.yaml").Select(j => $"{i}/{Path.GetFileName(j)}"))
				.OrderBy(i => i, StringComparer.Ordinal);
		}

		public static Files Run(string file, bool services, Errors errors)
		{
			string full = Path.GetFullPath(file);
			if (KindOf(Path.GetFileName(full)) == null)
			{
				errors.Add(null, $"'{Path.GetFileName(full)}' is not a model's file, <name>_<kind>.yaml, the kind one of {string.Join(", ", Called.Keys)}");
				return null;
			}
			if (!System.IO.File.Exists(full))
			{
				errors.Add(null, $"no file '{file}'");
				return null;
			}
			string configs = Model(Path.GetDirectoryName(full));
			bool loose = configs == null;
			configs ??= Path.GetDirectoryName(full);
			string folder = Path.GetFileName(configs);
			if (!Spelling.Folder(folder))
			{
				errors.Add(null, $"the model's folder '{folder}' names the folder its code goes in, under the namespace's, so it is a plain name: letters, digits, underscores, hyphens and dots, starting with a letter or digit");
				return null;
			}
			string root = Path.GetRelativePath(configs, full).Replace('\\', '/');

			string Show(string path) => Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(configs, path));

			Dictionary<string, List<string>> blocks = loose ? [] : BlockFiles(configs, Show, errors);
			foreach ((string twice, List<string> paths) in blocks.Where(i => i.Value.Count > 1).OrderBy(i => i.Key, StringComparer.Ordinal))
			{
				foreach (string other in paths.Skip(1))
					errors.Add(new P.Source(Show(other), 1), $"block '{twice}' is defined here and in {Show(paths[0])}; no two blocks share a name, wherever their files sit");
			}

			Dictionary<string, ctrlgen.FindDeps.File> byPath = [];
			Dictionary<(string From, string Kind, string Name), string> links = [];
			Dictionary<string, List<Reference>> references = [];
			Queue<string> queue = new();
			HashSet<string> seen = [root];
			HashSet<string> shallow = [];
			queue.Enqueue(root);
			foreach (string listed in services && !loose && KindOf(root) == "share" ? Services(configs) : [])
			{
				if (seen.Add(listed))
					queue.Enqueue(listed);
			}

			while (queue.Count > 0)
			{
				string path = queue.Dequeue();
				string kind = KindOf(Path.GetFileName(path));
				string display = Show(path);
				List<Reference> found = [];
				object model = Read(kind, Path.Combine(configs, path), display, errors, found);
				if (shallow.Contains(path))
					found.RemoveAll(i => i.Kind != "sm" || i.Import);
				else if (path == root && model is P.AlarmSet alarms && OwnerOf(path) is string owner && alarms.Alarms.SelectMany(i => i.WhenAll ?? i.When1 ?? []).Any(i => !ctrlgen.EvalExpressions.Primitives.ByName.ContainsKey(i.T.Value)))
					found.Add(new Reference(null, "node", alarms.Name with { Value = owner }, false, true, "", true));
				references[display] = found;
				byPath[display] = new ctrlgen.FindDeps.File(display, path, kind, OwnerOf(path), model, []);

				foreach (Reference reference in found)
				{
					string name = reference.Name.Value;
					if (!Spelling.Identifier(name))
					{
						errors.Add(reference.Name.At, $"'{name}' is not a plain name; a file is named by one, and found at {(reference.Kind == Block ? Blocks : reference.Kind)}/<name>_{reference.Kind}.yaml");
						continue;
					}
					if (Whole.Contains(reference.Kind) && !name.EndsWith($"_{reference.Kind}"))
					{
						errors.Add(reference.Name.At, $"'{name}' is not the name of {Called[reference.Kind]}; one ends in _{reference.Kind} and is its file's name, as fc_{reference.Kind} in {reference.Kind}/fc_{reference.Kind}.yaml");
						continue;
					}
					if (loose && !reference.Import)
					{
						if (!reference.Optional)
							errors.Add(reference.Name.At, $"{Called[reference.Kind]} '{name}' is looked for in the model's folder, the one that holds its <name>_manifest.yaml, and '{file}' sits under no manifest; a file under none finds only its imports, beside it");
						continue;
					}
					string from = reference.From ?? path;
					string owner = OwnerOf(from);
					string[] paths = loose ? [$"{name}_{reference.Kind}.yaml"] : Candidates(reference.Kind, name, owner).ToArray();
					string target = reference.Kind == Block
						? blocks.GetValueOrDefault(name)?.FirstOrDefault(i => !i.StartsWith("nodes/") || (owner != null && i.StartsWith($"nodes/{owner}/")))
						: paths.FirstOrDefault(i => System.IO.File.Exists(Path.Combine(configs, i)));
					if (target == null && reference.Optional)
						continue;
					if (target == null)
					{
						string named = reference.Import ? $"import '{name}_{reference.Kind}'" : $"{Called[reference.Kind]} '{name}'";
						string none = paths.Length == 1 ? "no such file" : paths.Length == 2 ? "neither" : "none of them";
						errors.Add(reference.Name.At, reference.Kind == Block
							? $"{named} would be {name}_{Block}.yaml in {string.Join(" or ", paths.Select(i => Show(Path.GetDirectoryName(i))))}, or in a folder under one, and there is none{reference.Why}"
							: $"{named} would be {string.Join(" or ", paths.Select(Show))}, and there is {none}{reference.Why}");
						continue;
					}
					links[(Show(from), reference.Kind, name)] = Show(target);
					if (reference.Import)
						byPath[display].Imports.Add(Show(target));
					if (seen.Add(target))
					{
						if (reference.Shallow || shallow.Contains(path))
							shallow.Add(target);
						queue.Enqueue(target);
					}
				}
			}

			return new Files(byPath[Show(root)], byPath, links, loose, folder);
		}

		private static object Read(string kind, string path, string display, Errors errors, List<Reference> found)
		{
			void Refer(string to, P.Text name, string from = null) => found.Add(new Reference(from, to, name, false));

			void Imports(List<P.Text> imports)
			{
				foreach (P.Text import in imports)
				{
					int at = import.Value.LastIndexOf('_');
					found.Add(new Reference(null, import.Value[(at + 1)..], import with { Value = import.Value[..at] }, true));
				}
			}

			void Blocks(List<P.Block> dispatch, string from = null)
			{
				foreach (P.Block block in dispatch)
				{
					switch (block)
					{
						case P.DefinedBlock defined:
							Refer("block", defined.Definition, from);
							break;
						case P.MachineBlock machine:
							Refer("sm", machine.Machine, from);
							break;
						case P.ShareRx rx:
							Refer("share", rx.Share, from);
							break;
						case P.ShareTx tx:
							Refer("share", tx.Share, from);
							break;
						case P.TelemetryBlock telemetry:
							Refer("telem", telemetry.Telemetry, from);
							break;
						case P.AlarmsBlock alarms:
							Refer("alarms", alarms.Alarms, from);
							break;
					}
				}
			}

			void Devices(List<P.DeviceItem> devices)
			{
				foreach (P.DeviceItem device in devices)
				{
					if (device is P.DeviceInclude include)
						Refer("devices", include.List);
				}
			}

			switch (kind)
			{
				case "manifest":
					{
						P.Vehicle vehicle = ParseConfig.Read(path, display, errors, r => r.Vehicle());
						if (vehicle == null)
							return null;
						Imports(vehicle.Imports);
						found.Add(new Reference(null, "enum", vehicle.Name with { Value = Frame.NodeIds }, false, false, "; a node's id, which its frames carry, is the place of its name among that enum's members"));
						string configs = Path.GetDirectoryName(path);
						foreach (P.Entry entry in vehicle.Nodes)
						{
							Refer("node", entry.Node);
							string node = Candidates("node", entry.Node.Value, null).FirstOrDefault(i => System.IO.File.Exists(Path.Combine(configs, i)));
							if (node != null)
								Blocks(entry.Steps.All(), node);
						}
						return vehicle;
					}
				case "node":
					{
						P.Node node = ParseConfig.Read(path, display, errors, r => r.Node());
						if (node == null)
							return null;
						Imports(node.Imports);
						foreach (P.Text task in node.Tasks)
							Refer("task", task);
						found.Add(new Reference(null, "block", node.Name with { Value = TransformInputs.Mux }, false, true));
						found.Add(new Reference(null, "block", node.Name with { Value = CreateNodes.Cycle }, false, false, "; every node runs it first, without its dispatch listing it"));
						Refer("commands", node.Commands);
						Blocks(node.Steps.All());
						return node;
					}
				case "task":
					{
						P.NodeTask task = ParseConfig.Read(path, display, errors, r => r.Task());
						if (task == null)
							return null;
						Imports(task.Imports);
						Blocks(task.Steps.All());
						return task;
					}
				case "telem":
					{
						P.Telemetry telemetry = ParseConfig.Read(path, display, errors, r => r.Telemetry());
						if (telemetry == null)
							return null;
						Imports(telemetry.Imports);
						Devices(telemetry.Devices);
						return telemetry;
					}
				case "share":
					{
						P.Share share = ParseConfig.Read(path, display, errors, r => r.Share());
						if (share == null)
							return null;
						Imports(share.Imports);
						Devices(share.Devices);
						return share;
					}
				case "devices":
					{
						P.DeviceList list = ParseConfig.Read(path, display, errors, r => r.Devices());
						if (list == null)
							return null;
						Imports(list.Imports);
						Devices(list.Devices);
						return list;
					}
				case "svc":
					{
						P.ServicesFile services = ParseConfig.Read(path, display, errors, r => r.Services());
						Imports(services?.Imports ?? []);
						return services;
					}
				case "const":
					{
						P.ConstantsFile constants = ParseConfig.Read(path, display, errors, r => r.Constants());
						Imports(constants?.Imports ?? []);
						return constants;
					}
				case "type":
					{
						P.TypesFile types = ParseConfig.Read(path, display, errors, r => r.Types());
						Imports(types?.Imports ?? []);
						return types;
					}
				case "enum":
					{
						P.Enumeration enumeration = ParseConfig.Read(path, display, errors, r => r.Enum());
						Imports(enumeration?.Imports ?? []);
						return enumeration;
					}
				case "commands":
					{
						P.CommandSet commands = ParseConfig.Read(path, display, errors, r => r.Commands());
						Imports(commands?.Imports ?? []);
						return commands;
					}
				case "alarms":
					{
						P.AlarmSet alarms = ParseConfig.Read(path, display, errors, r => r.Alarms());
						Imports(alarms?.Imports ?? []);
						return alarms;
					}
				case "sm":
					{
						P.Machine machine = ParseConfig.Read(path, display, errors, r => r.Machine());
						Imports(machine?.Imports ?? []);
						return machine;
					}
				default:
					{
						P.BlockDefinition definition = ParseConfig.Read(path, display, errors, r => r.Block());
						Imports(definition?.Imports ?? []);
						return definition;
					}
			}
		}
	}
}
