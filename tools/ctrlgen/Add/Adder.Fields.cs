using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The fields and figures no file writes: each frame's schema, each machine's own fields, what lets the operator override a written field, each node's cycle figures, and the flag each gated calc instance runs by.
public sealed partial class Adder
{
	//Works out each telemetry's and share's schema from its devices, its hash and the stream a sender fragments it into.
	private void Schemas()
	{
		foreach (MessageDefinition definition in _model.MessageDefinitions)
		{
			definition.Schema = Schema.Text(definition.Devices);
			definition.Hash = Schema.Hash(definition.Schema);
			definition.Stream = Schema.Stream(definition.Schema);
		}
	}

	//Gives each machine the fields it writes under its name: its state, the one it left, when the state began, its phase and each block's flag, its outputs, its tick and its pending command.
	private void MachineFields()
	{
		foreach (Machine machine in _model.Machines)
		{
			machine.CurrentState = AddMachineField(machine, "current_state", new DataType(machine.States), machine.Location);
			machine.PreviousState = AddMachineField(machine, "previous_state", new DataType(machine.States), machine.Location);
			machine.StateEntryTime = AddMachineField(machine, "state_entry_time", DataType.I64, machine.Location);
			if (machine.Phases != null)
				machine.CurrentPhase = AddMachineField(machine, "current_phase", new DataType(machine.Phases), machine.Location);

			foreach (MachineState state in machine.StateList)
			{
				Phase phase = machine.PhaseList.FirstOrDefault(i => i.Name == state.Phase);
				if (phase == null)
					continue;

				foreach (string block in phase.Blocks)
				{
					if (machine.Blocks.Any(i => i.Block == block))
						continue;
					machine.Blocks.Add((block, AddMachineField(machine, $"enabled.{block}", DataType.Bool, phase.Location)));
				}
			}

			machine.Node.Inputs.AddRange(machine.Outputs);
			machine.Tick = AddMachineField(machine, "tick", DataType.U32, machine.Location);
			machine.Pending = AddMachineField(machine, "pending", new DataType(machine.Commands), machine.Location);
		}
	}

	private static Field AddMachineField(Machine machine, string name, DataType type, Location location)
	{
		Field field = new()
		{
			Name = $"{machine.Name}.{name}",
			Type = type,
			Default = Value.Default(type),
			Kind = FieldKind.Machine,
			Location = location,
			Node = machine.Node,
			Machine = machine
		};
		machine.Node.Inputs.Add(field);
		return field;
	}

	//Gates each calc instance a machine's phase names, so it runs only while that phase's flag for it is set, by the first machine to name it.
	private void Gates()
	{
		foreach (Machine machine in _model.Machines)
		{
			foreach ((string block, Field flag) in machine.Blocks)
			{
				CalcUse use = machine.Node.Calcs.FirstOrDefault(i => i.Name == block);
				if (use == null || use.Gate != null)
					continue;

				use.Gate = machine;
				use.Flag = flag;
			}
		}
	}

	//What the fields beside one the operator may override end in: its writer's value, whether the operator overrides it, and the operator's value.
	private const string CtrlSuffix = "_ctrl", OverrideSuffix = "_override", OperatorSuffix = "_operator";

	//Has each physical node that takes commands write each field its calc instances or machines write that the operator may override from its writer's value or the operator's, taking the operator's two commands for it on its commands block's service.
	private void Overrides()
	{
		foreach (Node node in _model.Nodes.Where(i => i.CommandBlock != null))
		{
			List<Field> written = node.Own.Concat(node.Machines.SelectMany(i => i.Outputs)).Where(i => i.Type.IsScalar).ToList();
			foreach (Field field in written)
				Override(node, field);
		}
	}

	//Has a node write a field from its writer's value or the operator's: its writer now writes X_ctrl in its place, a machine's sequences too, and the field is taken from that or, while the command X_override holds, from the command X_operator.
	private void Override(Node node, Field field)
	{
		Field taken = Commanded(node, $"{field.Name}{OverrideSuffix}", DataType.Bool, Value.Default(DataType.Bool), field.Location);
		Field value = Commanded(node, $"{field.Name}{OperatorSuffix}", field.Type, field.Default, field.Location);
		Field ctrl = new() { Name = $"{field.Name}{CtrlSuffix}", Type = field.Type, Default = field.Default, Kind = field.Kind, Location = field.Location, Node = node, Calc = field.Calc, Machine = field.Machine };
		Field mux = new() { Name = field.Name, Type = field.Type, Default = field.Default, Kind = FieldKind.Override, Location = field.Location, Node = node, Ctrl = ctrl, Override = taken, Operator = value };
		ctrl.Overridden = taken.Overridden = value.Overridden = mux;

		if (field.Calc != null)
		{
			field.Calc.Outputs[field.Calc.Outputs.IndexOf(field)] = ctrl;
			node.Own[node.Own.IndexOf(field)] = ctrl;
		}
		else
		{
			field.Machine.Outputs[field.Machine.Outputs.IndexOf(field)] = ctrl;
			node.Inputs[node.Inputs.IndexOf(field)] = ctrl;
			foreach (MachineState state in field.Machine.StateList)
			{
				for (int i = 0; i < state.Events.Count; i++)
				{
					if (state.Events[i].Output == field)
						state.Events[i] = state.Events[i] with { Output = ctrl };
				}
			}
		}
		node.Inputs.Add(mux);
		node.Overrides.Add(mux);
	}

	//One of the operator's commands overriding a field, which the node takes beside those its block lists.
	private static Field Commanded(Node node, string name, DataType type, Value value, Location location)
	{
		Field field = new() { Name = name, Type = type, Default = value, Kind = FieldKind.Command, Location = location, Node = node, Hash = Schema.Crc32(name) };
		node.Commands.Add(field);
		node.Inputs.Add(field);
		return field;
	}

	//Gives each physical node its cycle figures among its inputs, which the runtime writes as each cycle runs.
	private void CycleFields()
	{
		foreach (Node node in _model.Nodes)
		{
			foreach (Slot figure in Node.CycleFigures)
				node.Inputs.Add(new Field { Name = figure.Name, Type = figure.Type, Default = Value.Default(figure.Type), Kind = FieldKind.Cycle, Location = node.Location, Node = node });
		}
	}
}
