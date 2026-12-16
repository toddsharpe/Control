using System.Collections.Generic;
using System.Linq;
using ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class TransformInputs
	{
		public static Vehicle Run(Vehicle vehicle, G.Symbols symbols, Errors errors) =>
			vehicle with { Nodes = vehicle.Nodes.Select(i => Overrides(Services(i, vehicle.Services, symbols, errors), errors)).ToList() };

		public const string Mux = "Mux";
		public const string Value1 = "Value1";
		public const string Value2 = "Value2";
		public const string Select = "Select";
		public const string Value = "Value";

		private static bool Muxes(E.BlockDefinition definition)
		{
			bool Is(E.DataType type, string name) => type.IsScalar && type.Variable == name;
			if (definition.Types.Count != 1 || definition.Params.Count > 0 || definition.State.Count > 0 || definition.Inputs.Count != 3 || definition.Outputs.Count != 1)
				return false;
			string t = definition.Types[0];
			E.Input first = definition.Inputs.FirstOrDefault(i => i.Name == Value1);
			E.Input second = definition.Inputs.FirstOrDefault(i => i.Name == Value2);
			E.Input select = definition.Inputs.FirstOrDefault(i => i.Name == Select);
			return first != null && second != null && select != null && Is(first.Type, t) && Is(second.Type, t) && select.Type.IsBool && select.Type.Variable == null && definition.Outputs[0].Name == Value && Is(definition.Outputs[0].Type, t);
		}

		private static Node Services(Node node, List<E.Service> services, G.Symbols symbols, Errors errors) => node with
		{
			Blocks = node.Blocks.Select(i => i is DefinedBlock defined ? (Block)(defined with { Instance = Services(defined.Instance, node, services, symbols, errors) }) : i).ToList(),
			Tasks = node.Tasks.Select(i => Services(i, services, symbols, errors)).ToList()
		};

		private static E.BlockInstance Services(E.BlockInstance instance, Node node, List<E.Service> services, G.Symbols symbols, Errors errors)
		{
			if (!instance.Resolved.Params.Any(i => i.Type.IsService))
				return instance;

			string holder = node.Host == null ? node.Name : $"{node.Host}.{node.Name}";
			List<E.Value> values = [];
			for (int i = 0; i < instance.Params.Count; i++)
			{
				E.Param param = instance.Resolved.Params[i];
				E.Value value = instance.Params[i];
				if (param.Type.IsService && value.Elements[0] is P.Text name)
				{
					E.Service service = services.FirstOrDefault(j => j.Name == name.Value);
					if (service == null)
						errors.Add(name.At, $"{holder}'s {instance.Name} gives '{name.Value}' for param '{param.Name}', which is not a service{Spelling.Suggest(name.Value, services.Select(j => j.Name))}");
					else if (!symbols.Sees(name.At.File, service.At.File))
						errors.Add(name.At, G.Symbols.Hidden($"service '{name.Value}'", service.At.File));
					else if (service.Shared)
						errors.Add(name.At, $"{holder}'s {instance.Name} gives '{name.Value}' for param '{param.Name}', which is shared memory and has no address; a service param takes a service with an address and a port");
					else
						value = new E.Value([service]);
				}
				values.Add(value);
			}
			return instance with { Params = values };
		}

		private static AlarmsBlock Held(AlarmsBlock block, Dictionary<string, E.DataType> fields)
		{
			E.DataType Channel(E.Bind side)
			{
				if (side.Path == null || !fields.TryGetValue(side.Path, out E.DataType type))
					return null;
				return side.Indices.Count == 0 ? type : side.Indices.Count == type.Extents.Count ? type.Element() : null;
			}

			List<Port> outputs = block.Outputs.ToList();
			outputs.AddRange(block.Alarms.Alarms.Select(i => new Port(E.AlarmSet.PreviousLocal(i.Name), E.AlarmSet.Previous(i.Name), E.DataType.Bool, [], i.At)));
			List<AlarmValue> values = [];
			foreach (E.Alarm alarm in block.Alarms.Alarms)
			{
				for (int i = 0; i < alarm.Conditions.Count; i++)
				{
					E.Bind[] sides = [alarm.Conditions[i].Value1, alarm.Conditions[i].Value2];
					for (int k = 0; k < 2; k++)
					{
						E.DataType compared = Channel(sides[1 - k]);
						if (Channel(sides[k]) != null || compared == null || !compared.IsScalar || sides[k].Indices.Count > 0)
							continue;
						string field = $"alarm.{alarm.Name}_{i + 1}_value{k + 1}";
						values.Add(new AlarmValue(E.AlarmSet.ValueLocal(alarm.Name, i + 1, k + 1), E.AlarmSet.HeldLocal(alarm.Name, i + 1), field, compared, sides[k].Value, sides[k].At));
						outputs.Add(new Port(E.AlarmSet.HeldLocal(alarm.Name, i + 1), field, compared, [], sides[k].At));
					}
				}
			}
			return block with { Outputs = outputs, Values = values };
		}

		private static Node Overrides(Node node, Errors errors)
		{
			if (!node.Blocks.Any(i => i is CommandsBlock))
				return node;

			Dictionary<string, E.DataType> fields = [];
			foreach (Block block in node.Blocks)
			{
				List<Port> ports = block switch
				{
					CommandsBlock s => s.Outputs,
					ReceiveBlock s => s.Outputs,
					MachineBlock s => s.Outputs,
					DefinedBlock s => s.Outputs,
					AlarmsBlock s => s.Outputs,
					ConsoleBlock s => s.Outputs,
					_ => []
				};
				foreach (Port port in ports)
					fields.TryAdd(port.Field, port.Type);
			}

			List<Block> blocks = [];
			List<Command> added = [];
			List<Command> owned = [];
			foreach (Block listed in node.Blocks)
			{
				Block block = listed is AlarmsBlock held ? Held(held, fields) : listed;
				(string name, List<Port> outputs, int skip, int state) = block switch
				{
					MachineBlock m => (m.Name, m.Outputs, m.Outputs.Count - m.Machine.Outputs.Count, 0),
					DefinedBlock c => (c.Name, c.Outputs, 0, c.Instance.Resolved.State.Count),
					AlarmsBlock a => (a.Name, a.Outputs, a.Outputs.Count - a.Values.Count, 0),
					_ => (null, null, 0, 0)
				};
				if (name == null)
				{
					blocks.Add(block);
					continue;
				}

				List<Port> written = [];
				List<MuxBlock> muxes = [];
				for (int i = 0; i < outputs.Count; i++)
				{
					Port output = outputs[i];
					if (i < skip || i >= outputs.Count - state || !output.Type.IsScalar)
					{
						written.Add(output);
						continue;
					}
					string field = output.Field;
					written.Add(output with
					{
						Field = $"{field}_ctrl",
						Companions =
						[
							new Port(null, $"{field}_override", E.DataType.Bool, [], output.At),
							new Port(null, $"{field}_operator", output.Type, [], output.At),
							new Port(null, field, output.Type, [], output.At)
						]
					});
					added.Add(new Command($"{field}_override", E.DataType.Bool, Schema.CommandHash($"{field}_override"), output.At));
					added.Add(new Command($"{field}_operator", output.Type, Schema.CommandHash($"{field}_operator"), output.At));
					muxes.Add(new MuxBlock($"{field.Replace('.', '_')}_mux", field, output.Type, node.Mux));
				}
				blocks.Add(block switch
				{
					MachineBlock m => m with { Outputs = written },
					DefinedBlock c => c with { Outputs = written },
					AlarmsBlock a => a with { Outputs = written, Commanded = true },
					_ => block
				});
				if (block is AlarmsBlock alarms)
				{
					foreach (E.Alarm alarm in alarms.Alarms.Alarms)
					{
						owned.Add(new Command(E.AlarmSet.Inhibit(alarm.Name), E.DataType.Bool, Schema.CommandHash(E.AlarmSet.Inhibit(alarm.Name)), alarm.At));
						owned.Add(new Command(E.AlarmSet.Reset(alarm.Name), E.DataType.Bool, Schema.CommandHash(E.AlarmSet.Reset(alarm.Name)), alarm.At));
					}
				}
				blocks.AddRange(muxes.Select(i => (Block)i));
			}

			if (added.Count > 0 && node.Mux == null)
			{
				errors.Add(node.At, $"{node.Name} writes fields the operator may override, each through the model's {Mux} block, and the model has no {Mux}_block.yaml");
				return node;
			}
			if (added.Count > 0 && !Muxes(node.Mux))
			{
				errors.Add(node.Mux.At, $"block {Mux} gives each overridden field its value, so it has one type, T, the inputs {Value1}: T, {Value2}: T and {Select}: bool, and one output, {Value}: T");
				return node;
			}
			if (added.Count + owned.Count > 0)
			{
				int at = blocks.FindIndex(i => i is CommandsBlock);
				CommandsBlock commands = blocks[at] is CommandsBlock c ? c : null;
				List<Port> ports = commands.Outputs.ToList();
				ports.InsertRange(ports.Count - CommandsBlock.Receipts, owned.Select(i => new Port(i.Field, i.Field, i.Type, [], i.At)));
				blocks[at] = commands with { Commands = [.. commands.Commands, .. owned, .. added], Outputs = ports };
			}
			return node with { Blocks = blocks };
		}
	}
}
