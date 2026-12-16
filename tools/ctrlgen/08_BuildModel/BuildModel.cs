using System;
using System.Collections.Generic;
using System.Linq;
using ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class BuildModel
	{
		public static Vehicle Run(C.Vehicle vehicle, Errors errors) => new Builder(vehicle, errors).Run();

		private sealed class Table
		{
			public List<Field> Fields { get; } = [];

			public Dictionary<string, (Field Field, int Written, string Peer)> ByName { get; } = [];
		}

		public const string CycleTime = "CycleTime";

		private sealed class Builder(C.Vehicle vehicle, Errors errors)
		{
			public Vehicle Run()
			{
				List<string> order = vehicle.Nodes.Select(i => i.Name).OrderBy(i => i, StringComparer.Ordinal).ToList();
				List<Node> nodes = vehicle.Nodes.Select(i => Node(i, order.IndexOf(i.Name), null)).ToList();
				return new Vehicle(vehicle.Name, vehicle.Services, vehicle.Constants, vehicle.Enums, vehicle.Typedefs, vehicle.Definitions, vehicle.Messages, nodes);
			}

			private static string Said(C.Block block) => block switch
			{
				C.CommandsBlock => "its commands",
				C.ReceiveBlock s => $"the share_rx block taking {s.Message.Name} from {s.Peer}",
				C.MachineBlock s => $"machine {s.Name}",
				C.DefinedBlock s => $"block {s.Name}",
				C.MuxBlock s => $"the override of {s.Field}",
				C.SendBlock s => $"the block sending {s.Message.Name}",
				C.AlarmsBlock s => $"alarms {s.Name}",
				C.ConsoleBlock => "its console",
				_ => null
			};

			private static string Named(C.Block block) => block switch
			{
				C.CommandsBlock s => s.Name,
				C.ReceiveBlock s => s.Name,
				C.MachineBlock s => s.Name,
				C.DefinedBlock s => s.Name,
				C.MuxBlock s => s.Name,
				C.SendBlock s => s.Name,
				C.AlarmsBlock s => s.Name,
				C.ConsoleBlock s => s.Name,
				_ => null
			};

			private static bool Chosen(C.Block block) => block is C.MachineBlock || block is C.DefinedBlock || block is C.AlarmsBlock;

			private static bool Counts(C.Block block) => block is C.CommandsBlock || block is C.ReceiveBlock;

			private static P.Source Where(C.Block block, Table table, C.Node node) => block switch
			{
				C.ReceiveBlock s => s.At,
				C.MachineBlock s => s.Machine.At,
				C.DefinedBlock s => s.Instance.At,
				C.MuxBlock s => table.ByName.TryGetValue(s.Field, out (Field Field, int Written, string Peer) found) ? found.Field.At : node.At,
				C.SendBlock s => s.At,
				C.AlarmsBlock s => s.Alarms.At,
				C.ConsoleBlock s => s.At,
				_ => node.At
			};

			private Node Node(C.Node node, int index, C.Node host)
			{
				string full = host == null ? node.Name : $"{host.Name}.{node.Name}";
				Table table = new();
				int commandsAt = node.Blocks.FindIndex(i => i is C.CommandsBlock);

				Dictionary<string, (C.Block Block, string Whole, string Said)> writers = [];

				bool Declare(C.Port output, C.Block block, int written, string whole, string said)
				{
					string peer = block is C.ReceiveBlock receive ? receive.Peer : null;
					if (!table.ByName.TryGetValue(output.Field, out (Field Field, int Written, string Peer) known))
					{
						Field field = new(output.Field, output.Type, Said(block), output.At);
						table.Fields.Add(field);
						table.ByName[output.Field] = (field, written, peer);
						writers[output.Field] = (block, whole, said);
						return true;
					}
					(C.Block Block, string Whole, string Said) first = writers[output.Field];
					bool counted = output.Field == "rx.rejected" && Counts(first.Block) && Counts(block);
					if (counted || (peer != null && known.Peer == peer && known.Field.Type.Same(output.Type)))
					{
						table.ByName[output.Field] = (known.Field, Math.Max(known.Written, written), known.Peer);
						return true;
					}
					string name = output.Companions.Count > 0 && first.Whole == whole ? whole : output.Field;
					errors.Add(output.At, $"{full}'s field '{name}' is written by both {first.Said} and {said}; each field has one writer");
					return false;
				}

				for (int i = 0; i < node.Blocks.Count; i++)
				{
					C.Block block = node.Blocks[i];
					List<C.Port> outputs = block switch
					{
						C.CommandsBlock s => s.Outputs,
						C.ReceiveBlock s => s.Outputs,
						C.MachineBlock s => s.Outputs,
						C.DefinedBlock s => s.Outputs,
						C.AlarmsBlock s => s.Outputs,
						C.ConsoleBlock s => s.Outputs,
						_ => []
					};
					foreach (C.Port output in outputs)
					{
						if (output.Companions.Count == 0)
						{
							Declare(output, block, i, null, Said(block));
							continue;
						}
						string field = output.Companions[2].Field;
						if (!Declare(output, block, i, field, Said(block)))
							continue;
						int mux = node.Blocks.FindIndex(j => j is C.MuxBlock m && m.Field == field);
						Declare(output.Companions[0], node.Blocks[commandsAt], commandsAt, field, $"the commands overriding {field}");
						Declare(output.Companions[1], node.Blocks[commandsAt], commandsAt, field, $"the commands overriding {field}");
						Declare(output.Companions[2], node.Blocks[mux], mux, field, Said(block));
					}
				}

				foreach (Field field in table.Fields)
				{
					Field under = table.Fields.FirstOrDefault(i => i.Name.StartsWith(field.Name + ".", StringComparison.Ordinal));
					if (under != null)
						errors.Add(under.At, $"{full}'s field '{under.Name}' sits under '{field.Name}', which is itself a field; a field holds one value, so name one of them apart");
					string[] parts = field.Name.Split('.');
					string kept = parts.Select((i, at) => Spelling.Taken(i, true) ?? (at < parts.Length - 1 ? Spelling.Group(i) : null)).FirstOrDefault(i => i != null);
					int twice = Enumerable.Range(0, Math.Max(0, parts.Length - 2)).FirstOrDefault(i => parts[i] == parts[i + 1], -1);
					if (!parts.All(Spelling.Identifier))
						errors.Add(field.At, $"'{field.Name}' is not a field's name: names joined by dots");
					else if (kept != null)
						errors.Add(field.At, $"'{field.Name}' is not a field's name: {kept}");
					else if (twice >= 0)
						errors.Add(field.At, $"{full}'s fields under '{string.Join('.', parts.Take(twice + 2))}' keep a group '{parts[twice]}' straight inside a group of the same name, which C++ does not allow; name one of them apart");
				}

				foreach (IGrouping<string, C.Block> same in node.Blocks.GroupBy(Named).Where(i => i.Count() > 1))
				{
					C.Block first = same.First();
					C.Block second = same.ElementAt(1);
					if (first is C.MuxBlock one && second is C.MuxBlock other && one.Field == other.Field)
						continue;
					(C.Block named, C.Block made) = Chosen(first) ? (first, second) : (second, first);
					if (Chosen(named))
						errors.Add(Where(named, table, node), $"{full}'s block '{same.Key}' takes the name ctrlgen gives {Said(made)}; name it apart");
					else
						errors.Add(Where(second, table, node), $"on {full}, {Said(first)} and {Said(second)} both make a block named '{same.Key}'; name one of them apart");
				}

				HashSet<string> read = [];
				List<Block> blocks = [];
				for (int i = 0; i < node.Blocks.Count; i++)
				{
					Block built = Resolve(node.Blocks[i], i, table, full, node, read);
					if (built != null)
						blocks.Add(built);
				}

				foreach (C.Block block in node.Blocks)
				{
					if (block is not C.MachineBlock machine)
						continue;
					foreach (string enabled in machine.Machine.Phases.SelectMany(i => i.Blocks).Distinct())
					{
						bool instance = node.Blocks.Any(i => i is C.DefinedBlock c && c.Name == enabled);
						if (!instance && !read.Contains($"{machine.Name}.enabled.{enabled}"))
							errors.Add(machine.Machine.At, $"machine {machine.Name}'s phases name '{enabled}', which is no block of {full} and a flag nothing reads{Spelling.Suggest(enabled, node.Blocks.Select(i => i is C.DefinedBlock c ? c.Name : null).Where(i => i != null))}");
					}
				}

				C.CommandsBlock commands = commandsAt < 0 ? null : node.Blocks[commandsAt] is C.CommandsBlock taken ? taken : null;
				foreach (IGrouping<ulong, C.Command> same in (commands?.Commands ?? []).GroupBy(i => i.Hash).Where(i => i.Select(j => j.Field).Distinct().Count() > 1))
					errors.Add(same.Last().At, $"{full}'s commands '{same.First().Field}' and '{same.Last().Field}' have the same hash, so a frame could mean either; rename one");

				List<Node> tasks = node.Tasks.Select(i => Node(i, 0, node)).ToList();
				return new Node(node.Name, node.Kind, host?.Name, node.Period, index, table.Fields, blocks, tasks, node.At);
			}

			private static Binding Bound(string local, Field field) => new(local, field.Type, field.Name, [], null, null);

			private static Binding Time(Table table) => Bound(CycleTime, table.ByName[CycleTime].Field);

			private bool Timed(Table table, string full, P.Source at, string reader)
			{
				if (table.ByName.TryGetValue(CycleTime, out (Field Field, int Written, string Peer) found) && found.Field.Type.Schema == "i64")
					return true;
				errors.Add(at, $"{reader} reads {full}'s field {CycleTime}, the cycle's time, an i64, which {(found.Field == null ? "no block writes" : $"is a {found.Field.Type}")}; a Cycle block in its dispatch writes it");
				return false;
			}

			private Field Find(Table table, string name, P.Source at, string full, string what)
			{
				if (table.ByName.TryGetValue(name, out (Field Field, int Written, string Peer) found))
					return found.Field;
				errors.Add(at, $"{what} '{name}', which is not a field of {full}{Spelling.Suggest(name, table.ByName.Keys)}");
				return null;
			}

			private Block Resolve(C.Block block, int at, Table table, string full, C.Node node, HashSet<string> read)
			{
				switch (block)
				{
					case C.CommandsBlock commands:
					{
						List<Binding> outputs = commands.Commands.Select(i => new Binding(i.Field, i.Type, i.Field, [], null, null)).ToList();
						outputs.AddRange(commands.Outputs.Skip(commands.Outputs.Count - C.CommandsBlock.Receipts).Select(i => Bound(i.Local, table.ByName[i.Field].Field)));
						return new Block(commands.Name, block, [], outputs, null, []);
					}
					case C.ReceiveBlock receive:
						if (!Timed(table, full, receive.At, $"the share_rx block taking {receive.Message.Name}"))
							return null;
						return new Block(receive.Name, block, [Time(table)], receive.Outputs.Select(i => Bound(i.Local, table.ByName[i.Field].Field)).ToList(), null, []);
					case C.ConsoleBlock console:
						if (!Timed(table, full, console.At, "its console"))
							return null;
						return new Block(console.Name, block, [Time(table)], console.Outputs.Select(i => Bound(i.Local, table.ByName[i.Field].Field)).ToList(), null, []);
					case C.MuxBlock mux:
					{
						List<Binding> inputs = mux.Definition.Inputs.Select(i => i.Name switch
						{
							TransformInputs.Value1 => new Binding(i.Name, mux.Type, $"{mux.Field}_ctrl", [], null, null),
							TransformInputs.Value2 => new Binding(i.Name, mux.Type, $"{mux.Field}_operator", [], null, null),
							_ => new Binding(i.Name, E.DataType.Bool, $"{mux.Field}_override", [], null, null)
						}).ToList();
						return new Block(mux.Name, block, inputs, [new Binding(TransformInputs.Value, mux.Type, mux.Field, [], null, null)], null, []);
					}
					case C.SendBlock send:
						return Send(send, at, table, full, node, read);
					case C.MachineBlock machine:
						return Machine(machine, table, full, read);
					case C.DefinedBlock defined:
						return Defined(defined, at, table, full, node, read);
					case C.AlarmsBlock alarms:
						return Alarms(alarms, table, full, read);
					default:
						return null;
				}
			}

			private Block Alarms(C.AlarmsBlock block, Table table, string full, HashSet<string> read)
			{
				Dictionary<string, E.Value> constants = [];
				List<Binding> inputs = [];
				bool sound = true;
				foreach (E.Alarm alarm in block.Alarms.Alarms)
				{
					if (block.Commanded)
					{
						inputs.Add(Bound(E.AlarmSet.InhibitLocal(alarm.Name), table.ByName[E.AlarmSet.Inhibit(alarm.Name)].Field));
						inputs.Add(Bound(E.AlarmSet.ResetLocal(alarm.Name), table.ByName[E.AlarmSet.Reset(alarm.Name)].Field));
					}
					for (int i = 0; i < alarm.Conditions.Count; i++)
					{
						E.AlarmCondition condition = alarm.Conditions[i];
						string what = $"alarm {alarm.Name}'s condition {i + 1}";
						E.Bind[] sides = [condition.Value1, condition.Value2];
						E.DataType[] types = new E.DataType[2];
						C.AlarmValue[] held = [.. Enumerable.Range(1, 2).Select(k => block.Values.FirstOrDefault(j => j.Input == E.AlarmSet.ValueLocal(alarm.Name, i + 1, k)))];
						bool failed = false;
						for (int k = 0; k < 2; k++)
						{
							E.Bind side = sides[k];
							if (held[k] != null || side.Path == null || !table.ByName.TryGetValue(side.Path, out (Field Field, int Written, string Peer) found))
								continue;
							E.DataType type = found.Field.Type;
							if (side.Indices.Count > 0)
							{
								if (side.Indices.Count != type.Extents.Count || side.Indices.Where((n, j) => n >= type.Extents[j]).Any())
								{
									errors.Add(side.At, $"{what} reads '{side.Path}[{string.Join(", ", side.Indices)}]', but '{side.Path}' is a {type}");
									failed = true;
									continue;
								}
								type = type.Element();
							}
							if (!type.IsScalar)
							{
								errors.Add(side.At, $"{what} reads '{side.Path}', a {type}; a condition compares one value");
								failed = true;
								continue;
							}
							types[k] = type;
						}
						if (failed)
						{
							sound = false;
							continue;
						}
						if (types[0] == null && types[1] == null)
						{
							E.Bind named = sides.FirstOrDefault(j => j.Path != null);
							errors.Add(condition.At, named == null
								? $"{what} compares two values; one of the two is a channel, a field of {full}"
								: $"{what} reads '{named.Path}', which is not a field of {full}{Spelling.Suggest(named.Path, table.ByName.Keys)}; one of its two values is a channel");
							sound = false;
							continue;
						}
						E.DataType compared = types[0] ?? types[1];
						if (types[0] != null && types[1] != null && !types[0].Same(types[1]))
						{
							errors.Add(condition.At, $"{what} compares '{sides[0].Path}', a {types[0]}, with '{sides[1].Path}', a {types[1]}; two channels compare when they are of one type");
							sound = false;
							continue;
						}
						if ((compared.IsBool || compared.Enum != null) && condition.Op != "eq" && condition.Op != "ne")
						{
							errors.Add(condition.At, $"{what} compares a {compared} by '{condition.Op}'; a bool or an enum compares only by eq or ne");
							sound = false;
							continue;
						}
						for (int k = 0; k < 2; k++)
						{
							E.Bind side = sides[k];
							string local = E.AlarmSet.ValueLocal(alarm.Name, i + 1, k + 1);
							if (types[k] != null)
							{
								read.Add(side.Path);
								inputs.Add(new Binding(local, compared, side.Path, side.Indices, null, null));
								continue;
							}
							string error = null;
							object value = side.Indices.Count > 0 ? null : side.Value.Fit(compared, out error);
							if (value != null && held[k] != null)
							{
								constants[held[k].Output] = new E.Value([value]);
								inputs.Add(Bound(local, table.ByName[held[k].Field].Field));
								continue;
							}
							if (value == null)
							{
								errors.Add(side.At, side.Path != null
									? $"{what} reads '{side.Path}', which is not a field of {full}{Spelling.Suggest(side.Path, table.ByName.Keys)}"
									: $"{what}: {error}");
								sound = false;
								continue;
							}
							inputs.Add(new Binding(local, compared, null, [], new E.Value([value]), null));
						}
					}
				}
				List<Binding> outputs = block.Outputs.Select(i => new Binding(i.Local, i.Type, i.Field, [], constants.GetValueOrDefault(i.Local), null)).ToList();
				return sound ? new Block(block.Name, block, inputs, outputs, null, []) : null;
			}

			private Block Send(C.SendBlock send, int at, Table table, string full, C.Node node, HashSet<string> read)
			{
				string name = send.Message.Name;
				foreach (C.Device device in send.Message.Devices)
				{
					if (!table.ByName.TryGetValue(device.Name, out (Field Field, int Written, string Peer) found))
					{
						errors.Add(device.At, $"'{device.Name}' is not a field of {full}, which sends {name}{Spelling.Suggest(device.Name, table.ByName.Keys)}");
						continue;
					}
					if (!found.Field.Type.Same(device.Type))
					{
						errors.Add(device.At, $"'{device.Name}' is a {found.Field.Type} on {full}, not the {device.Type} {name} gives it");
						continue;
					}
					if (found.Written > at)
					{
						errors.Add(device.At, $"{full} sends {name} before {found.Field.Writer} writes '{device.Name}' in its cycle; send it after its writer");
						continue;
					}
					read.Add(device.Name);
				}

				List<string> gates = [];
				foreach (P.Text gate in send.Message.Gates)
				{
					Field field = Find(table, gate.Value, gate.At, full, $"{name} is gated by");
					if (field == null)
						continue;
					if (!field.Type.IsBool)
						errors.Add(gate.At, $"{name}'s gate '{gate.Value}' is a {field.Type}; a gate is a bool field of its sender");
					read.Add(gate.Value);
					gates.Add(gate.Value);
				}

				if (send.Peer == null)
				{
					HashSet<string> carried = send.Message.Devices.Select(i => i.Name).ToHashSet();
					foreach (C.Device device in send.Message.Devices)
					{
						if (!table.ByName.ContainsKey($"{device.Name}_ctrl") || !table.ByName.ContainsKey($"{device.Name}_override"))
							continue;
						foreach (string suffix in (string[])["_ctrl", "_override", "_operator"])
						{
							if (!carried.Contains(device.Name + suffix))
								errors.Add(device.At, $"{System.IO.Path.GetFileName(send.At.File).Replace("_telem.yaml", "")} carries '{device.Name}', which the operator may override, so it carries '{device.Name}{suffix}' too; add it");
						}
					}
				}
				if (!Timed(table, full, send.At, $"the block sending {name}"))
					return null;
				List<Binding> inputs = send.Message.Sent().Where(i => table.ByName.ContainsKey(i.Local)).Select(i => Bound(i.Local, table.ByName[i.Local].Field)).ToList();
				return new Block(send.Name, send, inputs, [], null, gates);
			}

			private Block Machine(C.MachineBlock block, Table table, string full, HashSet<string> read)
			{
				E.Machine machine = block.Machine;
				if (!Timed(table, full, machine.At, $"machine {machine.Name}"))
					return null;
				List<Binding> inputs = [Time(table)];
				List<Trigger> triggers = [];
				foreach (E.Trigger trigger in machine.Triggers)
				{
					List<Condition> conditions = [];
					foreach (E.Condition condition in trigger.Conditions)
					{
						Field field = Find(table, condition.Field, condition.At, full, $"trigger '{trigger.Name}' reads");
						if (field == null)
							continue;
						if (!field.Type.IsScalar)
						{
							errors.Add(condition.At, $"trigger '{trigger.Name}' reads '{condition.Field}', a {field.Type}; a condition compares one value");
							continue;
						}
						if ((field.Type.IsBool || field.Type.Enum != null) && condition.Op != "==" && condition.Op != "!=")
						{
							errors.Add(condition.At, $"trigger '{trigger.Name}' compares '{condition.Field}', a {field.Type}, by '{condition.Op}'; a bool or an enum compares only by == or !=");
							continue;
						}
						object value = condition.Value.Fit(field.Type, out string error);
						if (value == null)
						{
							errors.Add(condition.At, $"trigger '{trigger.Name}': {error}");
							continue;
						}
						read.Add(field.Name);
						if (!inputs.Any(i => i.Field == field.Name))
							inputs.Add(Bound(field.Name, field));
						conditions.Add(new Condition(field.Name, condition.Op, value, field.Type));
					}
					triggers.Add(new Trigger(trigger.Name, trigger.Command, trigger.Any, conditions));
				}

				List<string> states = machine.StateEnum.Members;
				foreach (E.State state in machine.States)
				{
					foreach (E.Transition transition in state.Transitions.Where(i => !states.Contains(i.Target)))
						errors.Add(transition.At, $"state {state.Name} moves to '{transition.Target}' on {transition.Command}, which is no state of machine {machine.Name}{Spelling.Suggest(transition.Target, states)}");
					foreach (E.Event timeout in state.Events.Where(i => i.Timeout != null && !state.Transitions.Any(j => j.Command == i.Timeout)))
						errors.Add(timeout.At, $"state {state.Name}'s timeout raises {timeout.Timeout}, which the state has no transition for");
					foreach (E.Transition transition in state.Transitions.Where(i => !machine.Triggers.Any(j => j.Command == i.Command) && !state.Events.Any(j => j.Timeout == i.Command)))
						errors.Add(transition.At, $"state {state.Name} moves on {transition.Command}, which no trigger raises and no timeout of its sequence does; a command needs one of them");
				}
				if (machine.States.GroupBy(i => i.Name).Any(i => i.Count() > 1))
					errors.Add(machine.At, $"machine {machine.Name} names a state twice");
				foreach (E.Phase phase in machine.Phases.Where(i => !machine.States.Any(j => j.Phase == i.Name)))
					errors.Add(phase.At, $"machine {machine.Name}'s phase '{phase.Name}' is the phase of no state");
				foreach (E.State state in machine.States.Where(i => i.Phase != null && !machine.Phases.Any(j => j.Name == i.Phase)))
					errors.Add(state.At, $"state {state.Name}'s phase '{state.Phase}' is not one of machine {machine.Name}'s phases{Spelling.Suggest(state.Phase, machine.Phases.Select(i => i.Name))}");

				List<Binding> outputs = block.Outputs.Select(i => new Binding(i.Local, i.Type, i.Field, [], null, null)).ToList();
				return new Block(block.Name, block, inputs, outputs, triggers, []);
			}

			private Block Defined(C.DefinedBlock block, int at, Table table, string full, C.Node node, HashSet<string> read)
			{
				E.BlockInstance instance = block.Instance;
				E.BlockDefinition definition = instance.Resolved;

				Binding One(E.Input input, E.DataType type, E.Bind bind, string path, List<int> indices, E.Untyped untyped, P.Source where)
				{
					if (path != null && table.ByName.TryGetValue(path, out (Field Field, int Written, string Peer) found))
					{
						E.DataType read1 = found.Field.Type;
						if (indices.Count > 0)
						{
							if (indices.Count != read1.Extents.Count || indices.Where((n, k) => n >= read1.Extents[k]).Any())
							{
								errors.Add(where, $"block '{definition.Name}' reads '{path}[{string.Join(", ", indices)}]', but '{path}' is a {read1}");
								return null;
							}
							read1 = read1.Element();
						}
						if (!read1.Same(type))
						{
							errors.Add(where, $"block '{definition.Name}' reads '{path}' as a {type}, but it is a {read1} on {full}");
							return null;
						}
						bool later = found.Written >= at;
						if (later && !input.Prev)
						{
							errors.Add(where, $"block '{definition.Name}' reads '{path}', which {found.Field.Writer} writes later in {full}'s cycle, so its input '{input.Name}' holds last cycle's value and says so with prev: true");
							return null;
						}
						if (!later && input.Prev)
						{
							errors.Add(where, $"block '{definition.Name}' marks '{input.Name}' prev, but {found.Field.Writer} writes '{path}' earlier in {full}'s cycle; drop prev");
							return null;
						}
						read.Add(path);
						return new Binding(input.Name, type, path, indices, null, null);
					}
					if (bind == null || (path != null && indices.Count > 0))
					{
						errors.Add(where, $"block '{definition.Name}' reads '{path}', which is not a field of {full}{Spelling.Suggest(path, table.ByName.Keys)}");
						return null;
					}
					object value = untyped.Fit(type, out string error);
					if (value == null)
					{
						errors.Add(where, path != null
							? $"block '{definition.Name}' reads '{path}', which is not a field of {full}{Spelling.Suggest(path, table.ByName.Keys)}"
							: $"block '{definition.Name}' input '{input.Name}': {error}");
						return null;
					}
					return new Binding(input.Name, type, null, [], new E.Value([value]), null);
				}

				List<Binding> inputs = [];
				bool sound = true;
				foreach (E.Input input in definition.Inputs)
				{
					E.Bind bind = instance.Binds.FirstOrDefault(i => i.Local == input.Name);
					if (input.Type.IsList)
					{
						List<E.Bind> items = bind == null ? [] : bind.Items ?? [bind];
						if (items.Count == 0)
						{
							errors.Add(instance.At, $"{full}'s {block.Name} binds no fields to list input '{input.Name}'; name one at least");
							sound = false;
							continue;
						}
						foreach (E.Bind nested in items.Where(i => i.Items != null))
							errors.Add(nested.At, $"block '{definition.Name}' list input '{input.Name}' takes a field or a value in each place, not a list inside its list");
						List<Binding> bound = items.Select(i => i.Items != null ? null : One(input, input.Type.Element(), i, i.Path, i.Indices, i.Value, i.At)).ToList();
						if (bound.Any(i => i == null))
							sound = false;
						else
							inputs.Add(new Binding(input.Name, input.Type, null, [], null, bound));
						continue;
					}
					Binding one;
					if (bind == null)
					{
						one = One(input, input.Type, null, input.Name, [], null, input.At);
					}
					else if (bind.Items != null)
					{
						if (!input.Type.IsArray)
						{
							errors.Add(bind.At, $"block '{definition.Name}' input '{input.Name}' is a {input.Type}, so it takes one field or value, not a list");
							one = null;
						}
						else
						{
							List<object> elements = [];
							bool whole = true;
							foreach (E.Bind item in bind.Items)
							{
								object value = item.Items != null ? null : item.Value.Fit(input.Type.Element(), out _);
								whole &= value != null;
								elements.Add(value);
							}
							if (!whole || elements.Count != input.Type.Count)
							{
								errors.Add(bind.At, $"block '{definition.Name}' input '{input.Name}' is a {input.Type}, so a constant for it lists its {input.Type.Count} values");
								one = null;
							}
							else
							{
								one = new Binding(input.Name, input.Type, null, [], new E.Value(elements), null);
							}
						}
					}
					else
					{
						one = One(input, input.Type, bind, bind.Path, bind.Indices, bind.Value, bind.At);
					}
					if (one == null)
						sound = false;
					else
						inputs.Add(one);
				}

				List<Binding> outputs = block.Outputs.Select(i => new Binding(i.Local, i.Type, i.Field, [], null, null)).ToList();
				return sound ? new Block(block.Name, block, inputs, outputs, null, block.Gates) : null;
			}
		}
	}
}
