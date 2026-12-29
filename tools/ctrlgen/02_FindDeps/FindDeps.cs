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

		public static IEnumerable<string> Kinds => Called.Keys;

		public static string KindOf(string fileName)
		{
			if (!fileName.EndsWith(".yaml"))
				return null;
			string stem = fileName[..^5];
			int at = stem.LastIndexOf('_');
			return at < 1 || !Called.ContainsKey(stem[(at + 1)..]) ? null : stem[(at + 1)..];
		}

		public static string NameOf(string fileName) => fileName[..^(Whole.Contains(KindOf(fileName)) ? ".yaml".Length : $"_{KindOf(fileName)}.yaml".Length)];

		public static string FileOf(string kind, string name) => Whole.Contains(kind) ? $"{name}.yaml" : $"{name}_{kind}.yaml";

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
			Levels levels = Levels.Around(full, errors);
			if (levels == null)
				return null;
			string root = levels.Within(full);
			foreach ((string twice, List<string> paths) in levels.Twice(Block))
			{
				foreach (string other in paths.Skip(1))
					errors.Add(new P.Source(levels.Show(other), 1), $"block '{twice}' is defined here and in {levels.Show(paths[0])}; no two blocks share a name, wherever their files sit");
			}

			Dictionary<string, ctrlgen.FindDeps.File> byPath = [];
			Dictionary<(string From, string Kind, string Name), string> links = [];
			Dictionary<string, string> nodes = [];
			Queue<string> queue = new();
			HashSet<string> queued = [root];
			HashSet<string> shallow = [];
			queue.Enqueue(root);
			foreach (string listed in services && !levels.Loose && KindOf(Path.GetFileName(root)) == "share" ? levels.Every("svc") : [])
			{
				if (queued.Add(listed))
					queue.Enqueue(listed);
			}

			while (queue.Count > 0)
			{
				string path = queue.Dequeue();
				string kind = KindOf(Path.GetFileName(path));
				string display = levels.Show(path);
				string owner = levels.Of(path).Node;
				List<Reference> found = [];
				object model = Read(kind, levels.Full(path), display, errors, found);
				if (shallow.Contains(path))
					found.RemoveAll(i => i.Kind != "sm" || i.Import);
				else if (path == root && model is P.AlarmSet alarms && owner != null && alarms.Alarms.SelectMany(i => i.WhenAll ?? i.When1 ?? []).Any(i => !ctrlgen.EvalExpressions.Primitives.ByName.ContainsKey(i.T.Value)))
					found.Add(new Reference(null, "node", alarms.Name with { Value = owner }, false, true, "", true));
				byPath[display] = new ctrlgen.FindDeps.File(display, path, kind, owner, model, []);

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
					string from = path;
					List<Level> seen = [.. levels.Of(path).Outward()];
					if (reference.From != null)
					{
						if (!nodes.TryGetValue(reference.From, out from))
							continue;
						seen = [levels.Of(from), .. seen];
					}
					List<string> targets = levels.Find(seen, reference.Kind, name);
					string named = reference.Import ? $"import '{name}_{reference.Kind}'" : $"{Called[reference.Kind]} '{name}'";
					if (targets.Count == 0)
					{
						if (!reference.Optional)
							errors.Add(reference.Name.At, $"{named} would be {levels.Missing(seen, reference.Kind, name)}{reference.Why}{levels.Unseen(reference.Kind, name)}");
						continue;
					}
					if (targets.Count > 1 && reference.Kind != Block)
					{
						errors.Add(reference.Name.At, $"{named} is both {levels.Show(targets[0])} and {levels.Show(targets[1])}, and this file sees the two; no file hides another, so name one of them apart");
						continue;
					}
					string target = targets[0];
					if (kind == Manifest && reference.Kind == "node")
						nodes[name] = target;
					links[(levels.Show(from), reference.Kind, name)] = levels.Show(target);
					if (reference.Import)
						byPath[display].Imports.Add(levels.Show(target));
					if (queued.Add(target))
					{
						if (reference.Shallow || shallow.Contains(path))
							shallow.Add(target);
						queue.Enqueue(target);
					}
				}
			}

			return new Files(byPath[levels.Show(root)], byPath, links, levels.Loose, levels.Folder);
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
						foreach (P.Entry entry in vehicle.Nodes)
						{
							Refer("node", entry.Node);
							Blocks(entry.Steps.All(), entry.Node.Value);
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
