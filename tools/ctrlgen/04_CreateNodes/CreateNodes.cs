using System;
using System.Collections.Generic;
using System.Linq;
using ctrlgen.CreateNodes;
using ctrlgen.FindDeps;
using ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class CreateNodes
	{
		public const string Cycle = "Cycle";
		public const string Period = "Period";
		public const string Spin = "Spin";

		private static readonly HashSet<string> Declared = ["INDEX", "NAME", "Node", "NODE_ID", "PERIOD", "Program", "State", "Views"];

		public static Vehicle Run(Symbols symbols, Errors errors)
		{
			Files files = symbols.Files;
			if (files.Manifest == null)
				return new Vehicle(null, symbols, []);
			P.Vehicle manifest = (P.Vehicle)files.Manifest.Model;
			HashSet<string> physical = manifest.Nodes.Select(i => i.Name.Value).ToHashSet();
			List<Node> nodes = [];
			EnumType ids = symbols.Enum(null, Frame.NodeIds);
			if (ids.Members.Count > Frame.MaxNodes)
				errors.Add(ids.At, $"enum '{ids.Name}' has {ids.Members.Count} members, past the {Frame.MaxNodes} ids a frame's header tells apart");

			foreach (P.Entry entry in manifest.Nodes)
			{
				string name = entry.Name.Value;
				if (!Spelling.Identifier(name))
				{
					errors.Add(entry.Name.At, $"'{name}' is not a physical node's name: a plain name, one of enum {ids.Name}'s members");
					continue;
				}
				if (!ids.Members.Contains(name))
				{
					errors.Add(entry.Name.At, $"physical node '{name}' is no member of enum {ids.Name}{Spelling.Suggest(name, ids.Members)}; a node's id, which its frames carry, is the place of its name among that enum's members, so add it to {ids.File}");
					continue;
				}
				if (nodes.Any(i => i.Name == name))
				{
					errors.Add(entry.Name.At, $"two physical nodes are named '{name}'");
					continue;
				}
				File definition = files.Find(files.Manifest.Path, "node", entry.Node.Value);
				if (definition?.Model is not P.Node node)
					continue;
				if (files.Of("node").Any(i => (i.Model as P.Node)?.Name.Value == name) || files.Of("task").Any(i => (i.Model as P.NodeTask)?.Name.Value == name))
				{
					errors.Add(entry.Name.At, $"physical node '{name}' takes the name of a node or task file; name it apart, as {name}1");
					continue;
				}

				List<Node> tasks = [];
				foreach (P.Text listed in node.Tasks)
				{
					File taskFile = files.Find(definition.Path, "task", listed.Value);
					if (taskFile?.Model is not P.NodeTask task)
						continue;
					if (tasks.Any(i => i.Name == task.Name.Value))
					{
						errors.Add(listed.At, $"{node.Name.Value} lists task '{task.Name.Value}' twice");
						continue;
					}
					string beside = node.Name.Value;
					(string Peer, bool Task)? Host(P.Text peer)
					{
						if (peer.Value == beside)
							return (name, false);
						errors.Add(peer.At, $"task {task.Name.Value} shares only with the node it runs beside, {beside}, not '{peer.Value}'");
						return null;
					}
					List<Block> blocks = Blocks(files, taskFile.Path, task.Steps.All(), [], $"{name}.{task.Name.Value}", Host, errors);
					tasks.Add(new Node(task.Name.Value, task.Name.Value, name, taskFile, task.Period, null, blocks, [], task.At));
				}

				(string Peer, bool Task)? Peer(P.Text peer)
				{
					if (tasks.Any(i => i.Name == peer.Value))
						return (peer.Value, true);
					if (peer.Value == name)
					{
						errors.Add(peer.At, $"{name}'s share block names itself");
						return null;
					}
					if (physical.Contains(peer.Value))
						return (peer.Value, false);
					errors.Add(peer.At, $"{name}'s share block names '{peer.Value}', which is no physical node{Spelling.Suggest(peer.Value, physical.Concat(tasks.Select(i => i.Name)))}");
					return null;
				}

				foreach (P.Block listed in node.Steps.Dispatch.Concat(entry.Steps.Dispatch))
				{
					if (listed is P.DefinedBlock again && again.Definition.Value == Cycle)
						errors.Add(again.At, $"{name} runs block {Cycle} first without its dispatch listing it; the node's cycle key gives the block its period and whether it spins");
				}
				if (node.Spin != null && node.Spin.Value is not ("true" or "false"))
					errors.Add(node.Spin.At, $"{node.Name.Value}'s spin is true or false, not '{node.Spin.Value}'");
				if (files.Find(definition.Path, "block", Cycle)?.Model is P.BlockDefinition timing)
				{
					foreach ((string param, string type) in new[] { (Period, "i64"), (Spin, "bool") })
					{
						if (!timing.Params.Any(i => i.Name.Value == param))
							errors.Add(node.Period.At, $"{node.Name.Value}'s cycle gives block {Cycle} its params '{Period}' and '{Spin}', and the block has no '{param}'; add it, as {{ name: {param}, type: {type} }}");
					}
				}
				P.Text spin = node.Spin ?? node.Period with { Value = "false" };
				List<P.Bind> binds =
				[
					new(node.Period with { Value = Period }, new P.Value(node.Period with { Value = ctrlgen.EvalExpressions.Evaluator.Period }, null, node.Period.At)),
					new(spin with { Value = Spin }, new P.Value(spin, null, spin.At))
				];
				P.DefinedBlock cycle = new(node.Name with { Value = Cycle }, null, [], binds, node.At);
				List<Block> dispatch = Blocks(files, definition.Path, [cycle, .. node.Steps.All(entry.Steps).Where(i => i is not P.DefinedBlock again || again.Definition.Value != Cycle)], entry.Overrides, name, Peer, errors);
				if (!node.Steps.Dispatch.Any(i => i is P.CommandsBlock))
					errors.Add(node.At, $"{name} needs a commands block in its dispatch, as '- commands: {node.Name.Value}_commands'; every node takes exactly one command set");
				foreach (Node task in tasks)
				{
					if (Declared.Contains(task.Name))
						errors.Add(task.At, $"task '{task.Name}' takes a name {name}'s generated code declares for itself; name it apart");
					else if (dispatch.Any(i => (i is MachineInstance m && m.Name == task.Name) || (i is AlarmsBlock a && a.Name == task.Name)))
						errors.Add(task.At, $"task '{task.Name}' takes the name of a block of {name}, the node it runs beside; name one of them apart");
				}
				nodes.Add(new Node(name, node.Name.Value, null, definition, node.Period, files.Find(definition.Path, "block", TransformInputs.Mux), dispatch, tasks, entry.At));
			}

			foreach (File file in files.Of("node"))
			{
				if (file.Model is P.Node node && !manifest.Nodes.Any(i => i.Node.Value == node.Name.Value))
					errors.Add(node.Name.At, $"node '{node.Name.Value}' is in no manifest; list a physical node of it, or drop what imports it");
			}

			return new Vehicle(manifest.Name.Value, symbols, nodes);
		}

		private static List<Block> Blocks(Files files, string from, List<P.Block> dispatch, List<P.Override> overrides, string node, Func<P.Text, (string Peer, bool Task)?> peer, Errors errors)
		{
			List<Block> blocks = [];
			HashSet<string> names = [];
			List<(bool Tx, string Peer, File Share)> routes = [];
			List<File> sent = [];

			void Share(bool tx, P.Text to, P.Text share, P.Source at)
			{
				(string Peer, bool Task)? end = peer(to);
				File file = files.Find(from, "share", share.Value);
				if (end == null || file == null)
					return;
				if (routes.Contains((tx, end.Value.Peer, file)))
				{
					errors.Add(at, $"{node} lists {(tx ? "share_tx" : "share_rx")} of {share.Value} with {end.Value.Peer} twice");
					return;
				}
				routes.Add((tx, end.Value.Peer, file));
				blocks.Add(new ShareBlock(tx, end.Value.Peer, end.Value.Task, file, at));
			}

			foreach (P.Block block in dispatch)
			{
				switch (block)
				{
					case P.ShareRx rx:
						Share(false, rx.Node, rx.Share, rx.At);
						break;
					case P.ShareTx tx:
						Share(true, tx.Node, tx.Share, tx.At);
						break;
					case P.TelemetryBlock telemetry:
					{
						File file = files.Find(from, "telem", telemetry.Telemetry.Value);
						if (file == null)
							break;
						if (sent.Contains(file))
						{
							errors.Add(telemetry.At, $"{node} lists telemetry {telemetry.Telemetry.Value} twice");
							break;
						}
						sent.Add(file);
						blocks.Add(new TelemetryBlock(file, telemetry.At));
						break;
					}
					case P.CommandsBlock commands:
					{
						File file = files.Find(from, "commands", commands.Commands.Value);
						if (file == null)
							break;
						if (blocks.Any(i => i is CommandsBlock))
							errors.Add(commands.At, $"{node} takes one command set, so its dispatch has one commands block");
						else
							blocks.Add(new CommandsBlock(file, commands.At));
						break;
					}
					case P.ConsoleBlock console:
						if (blocks.Any(i => i is ConsoleBlock))
							errors.Add(console.At, $"{node} has one console, so its dispatch has one console block");
						else
							blocks.Add(new ConsoleBlock(console.Service, console.At));
						break;
					case P.AlarmsBlock alarms:
					{
						File file = files.Find(from, "alarms", alarms.Alarms.Value);
						if (file == null)
							break;
						if (!names.Add(alarms.Alarms.Value))
							errors.Add(alarms.At, $"{node} has two blocks named '{alarms.Alarms.Value}'; give each a name of its own");
						else
							blocks.Add(new AlarmsBlock(alarms.Alarms.Value, file, overrides.Where(i => i.Instance.Value == alarms.Alarms.Value).SelectMany(i => i.Binds).ToList(), alarms.At));
						break;
					}
					case P.MachineBlock machine:
					{
						File file = files.Find(from, "sm", machine.Machine.Value);
						if (file == null)
							break;
						if (!names.Add(machine.Machine.Value))
							errors.Add(machine.At, $"{node} has two blocks named '{machine.Machine.Value}'; give each a name of its own");
						else
							blocks.Add(new MachineInstance(machine.Machine.Value, file, machine));
						break;
					}
					case P.DefinedBlock defined:
					{
						File file = files.Find(from, "block", defined.Definition.Value);
						if (file == null)
							break;
						string name = (defined.Name ?? defined.Definition).Value;
						if (!names.Add(name))
						{
							errors.Add(defined.At, $"{node} has two blocks named '{name}'; give this one a name of its own");
							break;
						}
						List<P.Bind> binds = defined.Binds.ToList();
						foreach (P.Override replaced in overrides.Where(i => i.Instance.Value == name))
						{
							foreach (P.Bind bind in replaced.Binds)
							{
								binds.RemoveAll(i => i.Local.Value == bind.Local.Value);
								binds.Add(bind);
							}
						}
						blocks.Add(new BlockInstance(name, file, binds, defined));
						break;
					}
				}
			}
			string own = node[(node.LastIndexOf('.') + 1)..];
			foreach (Block block in blocks)
			{
				(string name, P.Source at) = block switch
				{
					MachineInstance m => (m.Name, m.Source.At),
					AlarmsBlock a => (a.Name, a.At),
					_ => (null, null)
				};
				if (name == own)
					errors.Add(at, $"{node}'s block '{name}' takes the node's own name, and with it the name of the node's generated file; name one of them apart");
				else if (name != null && Declared.Contains(name))
					errors.Add(at, $"{node}'s block '{name}' takes a name the node's generated code declares for itself; name it apart");
			}
			foreach (P.Override replaced in overrides)
			{
				if (!blocks.Any(i => (i is BlockInstance c && c.Name == replaced.Instance.Value) || (i is AlarmsBlock a && a.Name == replaced.Instance.Value)))
					errors.Add(replaced.Instance.At, $"{node} has no block '{replaced.Instance.Value}'{Spelling.Suggest(replaced.Instance.Value, blocks.Select(i => i is BlockInstance c ? c.Name : i is AlarmsBlock a ? a.Name : null).Where(i => i != null))}");
			}
			return blocks;
		}
	}
}
