using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//Each node's machines: their enums, a machine on every physical node of a node listing it, the fields they write, the calc instances their phases gate, and their logic, checked as Orion checks a machine.
public sealed partial class Analyzer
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

				EnumType states = AddEnum(definition, $"{m.Name}_State", m.States.Select(i => i.Name).Distinct().ToList(), m.Location);
				EnumType raised = AddEnum(definition, $"{m.Name}_Command", commands, m.Location);
				EnumType phases = null;
				if (m.Phases.Count > 0)
				{
					List<string> named = new() { "None" };
					foreach (StateDecl s in m.States)
					{
						if (s.Phase != null && !named.Contains(s.Phase))
							named.Add(s.Phase);
					}
					phases = AddEnum(definition, $"{m.Name}_Phase", named, m.Location);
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
						_d.Error(m.Location, $"{node.Name} has two machines named '{m.Name}'");
					else if (_model.Find(m.Name) != null || m.Name == "rx" || m.Name == Node.CycleGroup)
						_d.Error(m.Location, $"machine '{m.Name}' would put its fields under a name {node.Name} already uses for a node's");
					else if (m.Trace && node.Host != null)
						_d.Error(m.Location, $"machine '{m.Name}' traces, printing each cycle, but {node.Name} is a task, which may run in an interrupt where nothing prints; trace it on a node");
					else
					{
						Machine machine = new() { Name = m.Name, Node = node, Order = order, Trace = m.Trace, Location = m.Location, States = enums.States, Commands = enums.Commands, Phases = enums.Phases };
						node.Machines.Add(machine);
						_running.Add((m, machine));
					}
				}
			}
		}

		foreach (MachineDecl m in _machines.Values.Where(i => !listed.Contains(i)))
			_d.Error(m.Location, $"machine '{m.Name}' is listed by no node; add it to the dispatch of each node that runs it");
	}

	//Gives each machine the fields it writes under its name: its state, the one it left, when the state began, its phase and each block's flag, its outputs, its tick and its pending command.
	private void MachineFields()
	{
		foreach ((MachineDecl m, Machine machine) in _running)
		{
			machine.CurrentState = AddMachineField(machine, "current_state", new DataType(machine.States), m.Location);
			machine.PreviousState = AddMachineField(machine, "previous_state", new DataType(machine.States), m.Location);
			machine.StateEntryTime = AddMachineField(machine, "state_entry_time", DataType.I64, m.Location);
			if (machine.Phases != null)
				machine.CurrentPhase = AddMachineField(machine, "current_phase", new DataType(machine.Phases), m.Location);

			foreach (StateDecl s in m.States)
			{
				PhaseDecl phase = m.Phases.FirstOrDefault(i => i.Name == s.Phase);
				if (phase == null)
					continue;

				foreach (string block in phase.Blocks)
				{
					if (machine.Blocks.Any(i => i.Block == block) || !CheckIdentifier(block, phase.Location, "block name"))
						continue;
					machine.Blocks.Add((block, AddMachineField(machine, $"enabled.{block}", DataType.Bool, phase.Location)));
				}
			}

			foreach (FieldDecl f in m.Outputs)
			{
				if (!CheckPath(f.Name, f.Location, "output name"))
					continue;
				if (MachineReserved.Contains(f.Name.Split('.')[0]))
				{
					_d.Error(f.Location, $"output '{f.Name}' takes a name the machine uses for its own fields");
					continue;
				}

				DataType type = ResolveType(f.Type, machine.Node);
				if (type == null)
					continue;

				Value value = ValueOrDefault(f.Default, type, f.Name);
				if (value != null)
					machine.Outputs.Add(AddMachineField(machine, f.Name, type, f.Location, value));
			}

			machine.Tick = AddMachineField(machine, "tick", DataType.U32, m.Location);
			machine.Pending = AddMachineField(machine, "pending", new DataType(machine.Commands), m.Location);
		}
	}

	private static Field AddMachineField(Machine machine, string name, DataType type, Location location, Value value = null)
	{
		Field field = new()
		{
			Name = $"{machine.Name}.{name}",
			Type = type,
			Default = value ?? Value.Default(type),
			Kind = FieldKind.Machine,
			Location = location,
			Node = machine.Node,
			Machine = machine
		};
		machine.Node.Inputs.Add(field);
		return field;
	}

	//Gates each calc instance a machine's phase names, so it runs only while that phase's flag for it is set.
	private void Gates()
	{
		foreach (Machine machine in _model.Machines)
		{
			foreach ((string block, Field flag) in machine.Blocks)
			{
				CalcUse use = machine.Node.Calcs.FirstOrDefault(i => i.Name == block);
				if (use == null)
					continue;
				if (use.Gate != null)
				{
					_d.Error(flag.Location, $"calc '{block}' is gated by both machine {use.Gate.Name} and machine {machine.Name}; one machine's phases gate a calc");
					continue;
				}

				use.Gate = machine;
				use.Flag = flag;
			}
		}
	}

	//Refuses a phase's flag that gates no calc instance and that nothing reads, which is most likely an instance's name misspelled.
	private void Flags()
	{
		foreach (Machine machine in _model.Machines)
		{
			Node node = machine.Node;
			foreach ((string block, Field flag) in machine.Blocks)
			{
				if (node.Calcs.Any(i => i.Name == block))
					continue;

				bool read = node.Calcs.Any(i => i.Inputs.Any(w => w.Any(j => j.Field == flag)))
					|| node.Machines.Any(m => m.Triggers.Any(t => t.Conditions.Any(c => c.Field == flag)))
					|| node.Sends.Concat(node.Publishes).Any(m => m.Fields.Any(w => w.Field == flag) || m.Gates.Any(w => w.Field == flag));
				if (!read)
					_d.Error(flag.Location, $"phase enables '{block}', which is no calc instance of {node.Name} and which nothing reads{Spelling.Suggest(block, node.Calcs.Select(i => i.Name))}");
			}
		}
	}

	//Resolves each machine's triggers, states, sequences and phases, checking them as Orion's sm_validate does.
	private void MachineLogic()
	{
		foreach ((MachineDecl m, Machine machine) in _running)
		{
			Node node = machine.Node;
			if (m.States.Count == 0)
			{
				_d.Error(m.Location, $"machine '{m.Name}' has no states");
				continue;
			}

			HashSet<string> states = new();
			foreach (StateDecl s in m.States)
			{
				CheckIdentifier(s.Name, s.Location, "state name");
				if (!states.Add(s.Name))
					_d.Error(s.Location, $"machine '{m.Name}' declares state '{s.Name}' twice");
			}

			List<string> raised = Triggers(m, machine);
			List<string> consumed = new();
			foreach (StateDecl s in m.States)
				machine.StateList.Add(State(m, machine, s, states, raised, consumed));

			foreach (string c in raised.Where(i => !consumed.Contains(i)))
				_d.Error(m.Location, $"command {c} is raised in machine '{m.Name}' but no state acts on it");
			foreach (string c in consumed.Where(i => !raised.Contains(i)))
				_d.Error(m.Location, $"command {c} is acted on in machine '{m.Name}' but no trigger or timeout raises it");

			HashSet<string> phases = new();
			foreach (PhaseDecl p in m.Phases)
			{
				if (CheckIdentifier(p.Name, p.Location, "phase name") && p.Name == "None")
					_d.Error(p.Location, "'None' is the phase of a state with none");
				if (!phases.Add(p.Name))
					_d.Error(p.Location, $"machine '{m.Name}' declares phase '{p.Name}' twice");
				if (!m.States.Any(s => s.Phase == p.Name))
					_d.Error(p.Location, $"phase '{p.Name}' is declared but no state is in it");
				machine.PhaseList.Add(new Phase(p.Name, p.Blocks, p.Location));
			}

			List<string> reached = new() { m.States[0].Name };
			for (int i = 0; i < reached.Count; i++)
			{
				foreach (TransitionDecl t in m.States.Where(s => s.Name == reached[i]).SelectMany(s => s.Transitions))
				{
					if (states.Contains(t.Target) && !reached.Contains(t.Target))
						reached.Add(t.Target);
				}
			}
			foreach (StateDecl s in m.States.Where(s => !reached.Contains(s.Name)))
				_d.Error(s.Location, $"state '{s.Name}' is unreachable from '{m.States[0].Name}'");
		}
	}

	//A machine's triggers, each condition a scalar field of its node against a value of its type; returns the commands they raise, in order.
	private List<string> Triggers(MachineDecl m, Machine machine)
	{
		Node node = machine.Node;
		HashSet<string> names = new();
		List<string> raised = new();
		foreach (TriggerDecl t in m.Triggers)
		{
			//A trigger's name only labels it, reaching no generated code, so a keyword will do.
			if (CheckName(t.Name, t.Location, "trigger name") && !names.Add(t.Name))
				_d.Error(t.Location, $"machine '{m.Name}' declares trigger '{t.Name}' twice");
			if (!CheckCommand(t.Command, t.Location))
				continue;

			List<Condition> conditions = new();
			foreach (ConditionDecl c in t.Conditions)
			{
				Field field = Reach(node, c.Field, out string member, out DataType type);
				if (field == null)
				{
					_d.Error(c.Location, $"trigger '{t.Name}' reads '{c.Field}', which is not a field of {node.Name}{Suggest(c.Field, node)}");
					continue;
				}
				if (!type.IsScalar)
				{
					_d.Error(c.Location, $"trigger '{t.Name}' reads '{c.Field}', a {type}; compare one value");
					continue;
				}
				if ((type.Enum != null || type.Primitive == Primitive.Bool) && c.Op is not "==" and not "!=")
				{
					_d.Error(c.Location, $"trigger '{t.Name}' compares '{c.Field}', a {type}, by {c.Op}; an enum or a bool compares only by == or !=");
					continue;
				}

				object threshold = _evaluator.Element(c.Value, type, out string error);
				if (threshold == null)
				{
					_d.Error(c.Location, $"trigger '{t.Name}': {error}");
					continue;
				}
				conditions.Add(new Condition(field, member, type, c.Op, threshold, c.Location));
			}

			machine.Triggers.Add(new Trigger(t.Name, t.Command, conditions, t.Location));
			if (!raised.Contains(t.Command))
				raised.Add(t.Command);
		}
		return raised;
	}

	//One state of a machine: the commands it acts on and its sequence's events, adding what it raises and what it acts on to the machine's.
	private MachineState State(MachineDecl m, Machine machine, StateDecl s, HashSet<string> states, List<string> raised, List<string> consumed)
	{
		MachineState state = new() { Name = s.Name, Phase = s.Phase, Location = s.Location };
		HashSet<string> commands = new();
		foreach (TransitionDecl t in s.Transitions)
		{
			if (!CheckCommand(t.Command, t.Location))
				continue;
			if (!commands.Add(t.Command))
				_d.Error(t.Location, $"state '{s.Name}' acts on {t.Command} twice");
			if (!states.Contains(t.Target))
				_d.Error(t.Location, $"state '{s.Name}' moves to '{t.Target}' on {t.Command}, which is not a state");

			state.Transitions.Add(new Transition(t.Command, t.Target, t.Location));
			if (!consumed.Contains(t.Command))
				consumed.Add(t.Command);
		}

		for (int i = 0; i < s.Events.Count; i++)
		{
			EventDecl e = s.Events[i];
			int tick = Tick(e, machine.Node);
			if (tick < 0)
				continue;
			if (e.Timeout != null)
			{
				if (i != s.Events.Count - 1)
					_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout} before the end of its sequence");
				if (!commands.Contains(e.Timeout))
					_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout}, which it does not act on");
				if (!raised.Contains(e.Timeout))
					raised.Add(e.Timeout);
				state.Events.Add(new Event(tick, null, null, e.Timeout, e.Location));
				continue;
			}

			Field output = machine.Outputs.FirstOrDefault(o => o.Name == $"{m.Name}.{e.Output}");
			if (output == null)
			{
				_d.Error(e.Location, $"state '{s.Name}' writes '{e.Output}', which is not an output of machine '{m.Name}'");
				continue;
			}

			Value value = _evaluator.Value(e.Value, output.Type, $"'{e.Output}'");
			if (value != null)
				state.Events.Add(new Event(tick, output, value, null, e.Location));
		}

		if (s.Phase != null && !m.Phases.Any(p => p.Name == s.Phase))
			_d.Error(s.Location, $"state '{s.Name}' is in phase '{s.Phase}', which the machine's phases do not declare");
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

	private bool CheckCommand(string command, Location location)
	{
		if (!CheckIdentifier(command, location, "command name"))
			return false;
		if (command == "NoCmd")
		{
			_d.Error(location, "'NoCmd' is a machine's idle command; name the command something else");
			return false;
		}
		return true;
	}
}
