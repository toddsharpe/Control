using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//Each node's machines: their enums, a machine on every physical node of a node listing it, the outputs each declares, and their triggers, states, sequences and phases.
public sealed partial class Builder
{
	//Makes the enums of each machine a node lists, as the node's own, before any field is typed, so a field, a frame or a calc can be typed by another node's machine.
	private void MachineEnums()
	{
		foreach (MachineDecl m in _declarations.Machines)
		{
			if (!CheckIdentifier(m.Name, m.Location, "machine name"))
				continue;
			(string, string) key = (Layout.OwnerOf(m.Location.File), m.Name);
			if (_machines.TryGetValue(key, out MachineDecl first))
			{
				_d.Error(m.Location, $"machine '{m.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			_machines[key] = m;
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			foreach (NameRef r in _declared[definition].Machines)
			{
				MachineDecl m = FindMachine(definition, r.Name);
				if (m == null || _machineEnums.ContainsKey((definition, m.Name)))
					continue;

				List<string> commands = new() { "NoCmd" };
				foreach (string command in m.Triggers.Select(i => i.Command).Concat(m.States.SelectMany(i => i.Transitions).Select(i => i.Command)))
				{
					if (!commands.Contains(command))
						commands.Add(command);
				}

				EnumType states = AddEnum(definition, $"{m.Name}_State", m.States.Select(i => i.Name).Distinct().ToList(), m.Location, true);
				EnumType raised = AddEnum(definition, $"{m.Name}_Command", commands, m.Location, true);
				EnumType phases = null;
				if (m.Phases.Count > 0)
				{
					List<string> named = new() { "None" };
					foreach (StateDecl s in m.States)
					{
						if (s.Phase != null && !named.Contains(s.Phase))
							named.Add(s.Phase);
					}
					phases = AddEnum(definition, $"{m.Name}_Phase", named, m.Location, true);
				}
				_machineEnums[(definition, m.Name)] = (states, raised, phases);
			}
		}
	}

	//The machine a node's or task's dispatch names: the one in its own node's folder, which is that node's alone, so two nodes may each keep a machine of one name, else the one at the top, which every node listing it runs.
	private MachineDecl FindMachine(NodeDefinition definition, string name)
	{
		string folder = Layout.FolderOf(_declared[definition].Location.File);
		if (folder != null && _machines.TryGetValue((folder, name), out MachineDecl own))
			return own;
		return _machines.GetValueOrDefault((null, name));
	}

	//Makes each machine on every physical node of each node whose dispatch lists it, at its place there, sharing the enums its node holds.
	private void Machines()
	{
		HashSet<MachineDecl> listed = new();
		foreach (NodeDefinition definition in _model.Definitions)
		{
			List<StepDecl> dispatch = _declared[definition].Dispatch;
			foreach (NameRef r in _declared[definition].Machines)
			{
				if (!_machineEnums.TryGetValue((definition, r.Name), out var enums))
					continue;
				MachineDecl m = FindMachine(definition, r.Name);
				listed.Add(m);
				int order = dispatch.FindIndex(i => i.Machine == r);
				foreach (Node node in definition.Instances)
				{
					if (node.Machines.Any(i => i.Name == m.Name))
					{
						_d.Error(m.Location, $"{node.Name} has two machines named '{m.Name}'");
						continue;
					}

					Machine machine = new() { Name = m.Name, Node = node, Order = order, Trace = m.Trace, Location = m.Location, States = enums.States, Commands = enums.Commands, Phases = enums.Phases };
					node.Machines.Add(machine);
					_running.Add((m, machine));
				}
			}
		}

		foreach (MachineDecl m in _machines.Values.Where(i => !listed.Contains(i)))
			_d.Error(m.Location, $"machine '{m.Name}' is listed by no node; add it to the dispatch of each node that runs it");
	}

	//Makes the outputs each machine's file declares, which join its node's fields once the fields the machine writes of itself are added.
	private void MachineOutputs()
	{
		foreach ((MachineDecl m, Machine machine) in _running)
		{
			foreach (FieldDecl f in m.Outputs)
			{
				DataType type = ResolveType(f.Type, machine.Node);
				if (type == null)
					continue;

				Value value = ValueOrDefault(f.Default, type, f.Name);
				if (value != null)
					machine.Outputs.Add(new Field { Name = $"{machine.Name}.{f.Name}", Type = type, Default = value, Kind = FieldKind.Machine, Location = f.Location, Node = machine.Node, Machine = machine });
			}
		}
	}

	//Makes each machine's triggers, states, sequences and phases as its file writes them, each trigger's conditions left waiting for the fields they read.
	private void MachineLogic()
	{
		foreach ((MachineDecl m, Machine machine) in _running)
		{
			foreach (TriggerDecl t in m.Triggers)
			{
				List<Condition> conditions = new();
				machine.Triggers.Add(new Trigger(t.Name, t.Command, conditions, t.Location));
				_draft.Conditions.Add(new Waiting(machine, t.Name, t.Conditions, conditions));
			}

			foreach (StateDecl s in m.States)
				machine.StateList.Add(State(m, machine, s));
			foreach (PhaseDecl p in m.Phases)
				machine.PhaseList.Add(new Phase(p.Name, p.Blocks, p.Location));
		}
	}

	//One state of a machine: the commands it acts on and its sequence's events.
	private MachineState State(MachineDecl m, Machine machine, StateDecl s)
	{
		MachineState state = new() { Name = s.Name, Phase = s.Phase, Location = s.Location };
		foreach (TransitionDecl t in s.Transitions)
			state.Transitions.Add(new Transition(t.Command, t.Target, t.Location));

		foreach (EventDecl e in s.Events)
		{
			int tick = Tick(e, machine.Node);
			if (tick < 0)
				continue;
			if (e.Timeout != null)
			{
				state.Events.Add(new Event(tick, null, null, e.Timeout, e.Location));
				continue;
			}

			Field output = machine.Outputs.FirstOrDefault(o => machine.OwnName(o) == e.Output);
			if (output == null)
			{
				_d.Error(e.Location, $"state '{s.Name}' writes '{e.Output}', which is not an output of machine '{m.Name}'");
				continue;
			}

			Value value = _evaluator.Value(e.Value, output.Type, $"'{e.Output}'");
			if (value != null)
				state.Events.Add(new Event(tick, output, value, null, e.Location));
		}
		return state;
	}

	//An event's tick: its time, in nanoseconds a whole number of the node's cycles, as a count of them; -1 once its error is reported.
	private int Tick(EventDecl e, Node node)
	{
		BigInteger? at = Nanoseconds(e.Time, "a sequence's time", e.Location);
		if (at == null)
			return -1;
		if (at < 0 || at % node.Period != 0 || at / node.Period > int.MaxValue)
		{
			_d.Error(e.Location, $"a sequence's time is {at} ns, which is not a whole number of {node.Name}'s {node.Period} ns cycles");
			return -1;
		}
		return (int)(at / node.Period);
	}
}
