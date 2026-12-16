using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;

namespace ctrlgen.Phases
{
	public static class OutputArtifacts
	{
		public static Dictionary<string, string> Run(Vehicle vehicle, string ns)
		{
			Dictionary<string, string> files = [];
			List<(Node Node, string Folder)> all = vehicle.Nodes.SelectMany(i => i.Tasks.Select(j => (j, $"{ns}/{i.Name}/{j.Name}")).Prepend((i, $"{ns}/{i.Name}"))).ToList();

			foreach ((Node node, string folder) in all)
			{
				foreach (Block block in node.Blocks)
				{
					if (block.Source is C.MachineBlock machine)
						files[$"{folder}/{block.Name}.dot"] = Diagram(machine.Machine);
					if (block.Source is C.CommandsBlock commands)
						files[$"{folder}/node_commands.txt"] = Commands(commands);
				}
				files[$"{folder}/node_graph.dot"] = Graph(node);
				files[$"{folder}/node_state.txt"] = State(node);
				files[$"{folder}/node_blocks.txt"] = Blocks(node);
			}

			List<(string Node, C.SendBlock Block)> sends = all.SelectMany(i => i.Node.Blocks.Select(j => j.Source is C.SendBlock s ? (i.Node.Name, s) : (null, null)).Where(j => j.Item1 != null)).ToList();
			List<(Node Node, C.ConsoleBlock Block)> consoles = vehicle.Nodes.SelectMany(i => i.Blocks.Select(j => j.Source is C.ConsoleBlock c ? (i, c) : (null, null)).Where(j => j.Item1 != null)).ToList();
			StringBuilder budget = new();
			foreach (E.Service service in vehicle.Services.Where(i => i.Limit != null))
			{
				List<(string Node, C.SendBlock Block)> carried = sends.Where(i => i.Block.Service == service).ToList();
				List<(Node Node, C.ConsoleBlock Block)> printed = consoles.Where(i => i.Block.Service == service).ToList();
				double total = carried.Sum(i => i.Block.Message.Bits) + printed.Sum(i => Bits(i.Node, i.Block));
				budget.Append(CultureInfo.InvariantCulture, $"{service.Name}: {total:0} bit/s{(service.Limit > 0 ? $" of {service.Limit}" : "")}\n");
				foreach ((string node, C.SendBlock send) in carried)
				{
					C.Message message = send.Message;
					string frames = message.Frames == 1 ? "" : $" in {message.Frames} frames";
					string samples = message.Multi ? $"{message.Batch} samples, " : "";
					budget.Append(CultureInfo.InvariantCulture, $"\t{node}.{message.Name}: {samples}{message.Bytes} bytes{frames} every {message.Period} ns, {message.Bits:0} bit/s\n");
				}
				foreach ((Node node, C.ConsoleBlock console) in printed)
					budget.Append(CultureInfo.InvariantCulture, $"\t{node.Name}'s console: at most {console.Max} bytes every {node.Period} ns, {Bits(node, console):0} bit/s\n");
			}
			if (budget.Length > 0)
				files[$"{ns}/budget.txt"] = $"{Emit.Banner}\n{budget}";
			G.EnumType ids = vehicle.Enums.FirstOrDefault(i => i.Owner == null && i.Name == Frame.NodeIds);
			if (ids != null && vehicle.Nodes.Count > 0)
				files[$"{ns}/node_ids.txt"] = $"{Emit.Banner}\n{string.Concat(ids.Members.Select((name, i) => $"{i} {name}\n"))}";
			return files;
		}

		private static double Bits(Node node, C.ConsoleBlock console) => console.Max * 8.0 * 1e9 / node.Period;

		private sealed record Port(string Name, E.DataType Type, string Local, string Field);

		private static string Kind(Block block) => block.Source switch
		{
			C.DefinedBlock s => $"block {s.Instance.Definition.Name}",
			C.MuxBlock s => $"block {s.Definition.Name}",
			C.MachineBlock => "machine",
			C.CommandsBlock => "commands",
			C.AlarmsBlock => "alarms",
			C.ConsoleBlock => "console",
			C.ReceiveBlock s => $"share_rx {s.Message.Name} from {s.Peer}",
			C.SendBlock s => s.Peer == null ? $"telemetry {s.Message.Name}" : $"share_tx {s.Message.Name} to {s.Peer}",
			_ => ""
		};

		private static string Shown(object value, E.DataType type) => value switch
		{
			bool flag => flag ? "true" : "false",
			int ordinal when type.Enum != null => type.Enum.Members[ordinal],
			E.Service service => service.Name,
			_ => Convert.ToString(value, CultureInfo.InvariantCulture)
		};

		private static List<Port> Ports(IEnumerable<Binding> bindings)
		{
			List<Port> ports = [];
			foreach (Binding binding in bindings)
			{
				if (binding.Items != null)
				{
					for (int i = 0; i < binding.Items.Count; i++)
						ports.AddRange(Ports([binding.Items[i] with { Local = $"{binding.Local}[{i}]" }]));
					continue;
				}
				if (binding.Constant != null)
				{
					string value = string.Join(", ", binding.Constant.Elements.Select(i => Shown(i, binding.Type)));
					ports.Add(new Port(binding.Type.IsArray ? $"= [{value}]" : $"= {value}", binding.Type, binding.Local, null));
					continue;
				}
				ports.Add(new Port(binding.Field + string.Concat(binding.Indices.Select(i => $"[{i}]")), binding.Type, binding.Local, binding.Field));
			}
			return ports;
		}

		private static List<Port> Inputs(Block block)
		{
			List<Port> ports = Ports(block.Source is C.SendBlock send ? block.Inputs.Where(i => i.Local == BuildModel.CycleTime || send.Message.Devices.Any(j => j.Name == i.Local)) : block.Inputs);
			ports.AddRange(block.Gates.Where(i => !ports.Any(j => j.Field == i)).Select(i => new Port(i, E.DataType.Bool, "gate", i)));
			return ports;
		}

		private static (List<Port> State, List<Port> Outputs) Written(Block block)
		{
			List<Port> all = Ports(block.Outputs);
			List<Port> Where(Func<Port, int, bool> kept) => all.Where(kept).ToList();
			bool Receipt(Port port) => port.Local == "Rejected" || port.Local.StartsWith("Receipt.", StringComparison.Ordinal);
			switch (block.Source)
			{
				case C.DefinedBlock defined:
				{
					int outputs = all.Count - defined.Instance.Resolved.State.Count;
					return (Where((_, i) => i >= outputs), Where((_, i) => i < outputs));
				}
				case C.MachineBlock:
					return (Where((_, i) => i < C.MachineBlock.Own), Where((_, i) => i >= C.MachineBlock.Own));
				case C.AlarmsBlock alarms:
				{
					int first = alarms.Alarms.Alarms.Count;
					int last = all.Count - alarms.Values.Count;
					return (Where((_, i) => i >= first && i < last), Where((_, i) => i < first || i >= last));
				}
				case C.ReceiveBlock:
					return (Where((i, _) => Receipt(i)), Where((i, _) => !Receipt(i)));
				case C.CommandsBlock:
				{
					int counts = all.Count - C.CommandsBlock.Counts.Length;
					return (Where((_, i) => i >= counts), Where((_, i) => i < counts));
				}
				case C.ConsoleBlock:
					return (all, []);
				default:
					return ([], all);
			}
		}

		private static string State(Node node)
		{
			StringBuilder text = new($"{Emit.Banner}\n");
			int width = node.Fields.Select(i => i.Name.Length).DefaultIfEmpty(0).Max();
			foreach (Field field in node.Fields)
				text.Append($"{field.Name.PadRight(width)}  {field.Type}\n");
			return text.ToString();
		}

		private static string Commands(C.CommandsBlock commands)
		{
			StringBuilder text = new($"{Emit.Banner}\n{commands.Service.Name} {string.Join(".", commands.Service.Address)}:{commands.Service.Port}\n");
			int width = commands.Commands.Select(i => i.Field.Length).DefaultIfEmpty(0).Max();
			foreach (C.Command command in commands.Commands)
			{
				string members = command.Type.Enum == null ? "" : $"  {string.Join(" ", command.Type.Enum.Members)}";
				text.Append($"{command.Field.PadRight(width)}  {E.Primitives.Name(command.Type.Primitive)}{members}\n");
			}
			return text.ToString();
		}

		private static string Blocks(Node node)
		{
			List<(Block Block, List<Port> Inputs, List<Port> State, List<Port> Outputs)> blocks = node.Blocks.Select(i => (i, Inputs(i), Written(i).State, Written(i).Outputs)).ToList();
			List<Port> every = blocks.SelectMany(i => i.Inputs.Concat(i.State).Concat(i.Outputs)).ToList();
			int names = every.Select(i => i.Name.Length).DefaultIfEmpty(0).Max();
			int types = every.Select(i => i.Type.ToString().Length).DefaultIfEmpty(0).Max();
			StringBuilder text = new($"{Emit.Banner}\n");
			foreach ((Block block, List<Port> inputs, List<Port> state, List<Port> outputs) in blocks)
			{
				text.Append($"{block.Name}: {Kind(block)}\n");
				foreach ((string title, List<Port> ports) in (ReadOnlySpan<(string, List<Port>)>)[("inputs", inputs), ("state", state), ("outputs", outputs)])
				{
					text.Append($"\t{title}\n");
					foreach (Port port in ports)
						text.Append($"\t\t{port.Name.PadRight(names)}  {(port.Local == port.Name ? port.Type.ToString() : $"{port.Type.ToString().PadRight(types)}  {port.Local}")}\n");
				}
			}
			return text.ToString();
		}

		private static string Graph(Node node)
		{
			Dictionary<string, int> writers = [];
			for (int i = 0; i < node.Blocks.Count; i++)
			{
				foreach (Port port in Ports(node.Blocks[i].Outputs).Where(j => j.Field != null))
					writers.TryAdd(port.Field, i);
			}

			StringBuilder text = new($"{Emit.Banner}\ndigraph {node.Name}\n{{\n\trankdir=LR;\n\tnode [shape=box];\n");
			List<(string Id, string Name)> outside = [];
			List<string> links = [];
			void Outside(bool incoming, string name, string block, string label)
			{
				string id = $"{(incoming ? "from" : "to")}_{name}";
				if (!outside.Contains((id, name)))
					outside.Add((id, name));
				links.Add(incoming ? $"\t{id} -> {block} [label=\"{label}\"];\n" : $"\t{block} -> {id} [label=\"{label}\"];\n");
			}

			foreach (Block block in node.Blocks)
			{
				text.Append(block.Source is C.MuxBlock ? $"\t{block.Name} [shape=ellipse];\n" : $"\t{block.Name};\n");
				switch (block.Source)
				{
					case C.CommandsBlock commands:
						Outside(true, "operator", block.Name, commands.Service.Name);
						break;
					case C.ReceiveBlock receive:
						Outside(true, receive.Peer, block.Name, receive.Message.Name);
						break;
					case C.SendBlock send:
						Outside(false, send.Peer ?? send.Service.Name, block.Name, send.Message.Name);
						break;
					case C.ConsoleBlock console:
						Outside(false, console.Service.Name, block.Name, "console");
						break;
				}
			}
			foreach ((string id, string name) in outside)
				text.Append($"\t{id} [label=\"{name}\", shape=plaintext];\n");

			for (int i = 0; i < node.Blocks.Count; i++)
			{
				foreach (IGrouping<int, Port> from in Inputs(node.Blocks[i]).Where(j => j.Field != null && writers.ContainsKey(j.Field) && writers[j.Field] != i).GroupBy(j => writers[j.Field]).OrderBy(j => j.Key))
				{
					string label = string.Join("\\n", from.Select(j => j.Field).Distinct());
					text.Append($"\t{node.Blocks[from.Key].Name} -> {node.Blocks[i].Name} [label=\"{label}\"{(from.Key > i ? ", style=dashed" : "")}];\n");
				}
			}
			foreach (string link in links)
				text.Append(link);
			text.Append("}\n");
			return text.ToString();
		}

		private static string Diagram(E.Machine machine)
		{
			StringBuilder text = new($"{Emit.Banner}\n");
			text.Append($"digraph {machine.Name}\n{{\n");
			foreach (E.State state in machine.States)
			{
				string phase = state.Phase == null ? "" : $"\\n{state.Phase}";
				text.Append($"\t{state.Name} [label=\"{state.Name}{phase}\"];\n");
			}
			foreach (E.State state in machine.States)
			{
				foreach (E.Transition transition in state.Transitions)
				{
					E.Trigger trigger = machine.Triggers.FirstOrDefault(i => i.Command == transition.Command);
					string when = trigger == null || trigger.Conditions.Count == 0 ? "" : "\\n" + string.Join(trigger.Any ? "\\nor " : "\\n", trigger.Conditions.Select(i => $"{i.Field} {i.Op} {i.Value.Written}"));
					text.Append($"\t{state.Name} -> {transition.Target} [label=\"{transition.Command}{when}\"];\n");
				}
			}
			text.Append("}\n");
			return text.ToString();
		}
	}
}
