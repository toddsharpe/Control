using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The rules over each machine: its name, its outputs, its states, triggers, sequences and phases, and the calc instances its phases gate.
public sealed partial class Validator
{
	//Checks each machine on every physical node or task that runs it, as Orion's sm_validate does.
	private void Machines()
	{
		foreach (Machine machine in _model.Machines)
		{
			Node node = machine.Node;
			if (_model.Find(machine.Name) != null || machine.Name == "rx" || machine.Name == Node.CycleGroup)
				_d.Error(machine.Location, $"machine '{machine.Name}' would put its fields under a name {node.Name} already uses for a node's");
			else if (machine.Trace && node.Host != null)
				_d.Error(machine.Location, $"machine '{machine.Name}' traces, printing each cycle, but {node.Name} is a task, which may run in an interrupt where nothing prints; trace it on a node");

			foreach ((string block, Field flag) in machine.Blocks)
			{
				CheckIdentifier(block, flag.Location, "block name");

				CalcUse use = node.Calcs.FirstOrDefault(i => i.Name == block);
				if (use != null && use.Gate != machine)
					_d.Error(flag.Location, $"calc '{block}' is gated by both machine {use.Gate.Name} and machine {machine.Name}; one machine's phases gate a calc");
			}

			foreach (Field output in machine.Outputs)
			{
				string name = machine.OwnName(output);
				if (CheckPath(name, output.Location, "output name") && MachineReserved.Contains(name.Split('.')[0]))
					_d.Error(output.Location, $"output '{name}' takes a name the machine uses for its own fields");
			}

			Logic(machine);
		}
	}

	//Checks a machine's states, triggers and phases: each named once, every command raised acted on and every one acted on raised, and every state reached from the first.
	private void Logic(Machine machine)
	{
		if (machine.StateList.Count == 0)
		{
			_d.Error(machine.Location, $"machine '{machine.Name}' has no states");
			return;
		}

		HashSet<string> states = new();
		foreach (MachineState s in machine.StateList)
		{
			CheckIdentifier(s.Name, s.Location, "state name");
			if (!states.Add(s.Name))
				_d.Error(s.Location, $"machine '{machine.Name}' declares state '{s.Name}' twice");
		}

		HashSet<string> names = new();
		List<string> raised = new();
		foreach (Trigger t in machine.Triggers)
		{
			//A trigger's name only labels it, reaching no generated code, so a keyword will do.
			if (CheckName(t.Name, t.Location, "trigger name") && !names.Add(t.Name))
				_d.Error(t.Location, $"machine '{machine.Name}' declares trigger '{t.Name}' twice");
			if (CheckCommand(t.Command, t.Location) && !raised.Contains(t.Command))
				raised.Add(t.Command);
		}

		List<string> consumed = new();
		foreach (MachineState s in machine.StateList)
			State(machine, s, states, raised, consumed);

		foreach (string c in raised.Where(i => !consumed.Contains(i)))
			_d.Error(machine.Location, $"command {c} is raised in machine '{machine.Name}' but no state acts on it");
		foreach (string c in consumed.Where(i => !raised.Contains(i)))
			_d.Error(machine.Location, $"command {c} is acted on in machine '{machine.Name}' but no trigger or timeout raises it");

		HashSet<string> phases = new();
		foreach (Phase p in machine.PhaseList)
		{
			if (CheckIdentifier(p.Name, p.Location, "phase name") && p.Name == "None")
				_d.Error(p.Location, "'None' is the phase of a state with none");
			if (!phases.Add(p.Name))
				_d.Error(p.Location, $"machine '{machine.Name}' declares phase '{p.Name}' twice");
			if (!machine.StateList.Any(s => s.Phase == p.Name))
				_d.Error(p.Location, $"phase '{p.Name}' is declared but no state is in it");
		}

		string first = machine.StateList[0].Name;
		List<string> reached = new() { first };
		for (int i = 0; i < reached.Count; i++)
		{
			foreach (Transition t in machine.StateList.Where(s => s.Name == reached[i]).SelectMany(s => s.Transitions))
			{
				if (states.Contains(t.Target) && !reached.Contains(t.Target))
					reached.Add(t.Target);
			}
		}
		foreach (MachineState s in machine.StateList.Where(s => !reached.Contains(s.Name)))
			_d.Error(s.Location, $"state '{s.Name}' is unreachable from '{first}'");
	}

	//Checks one state of a machine: the commands it acts on and its sequence's timeouts, adding what it raises and what it acts on to the machine's.
	private void State(Machine machine, MachineState s, HashSet<string> states, List<string> raised, List<string> consumed)
	{
		HashSet<string> commands = new();
		foreach (Transition t in s.Transitions)
		{
			if (!CheckCommand(t.Command, t.Location))
				continue;
			if (!commands.Add(t.Command))
				_d.Error(t.Location, $"state '{s.Name}' acts on {t.Command} twice");
			if (!states.Contains(t.Target))
				_d.Error(t.Location, $"state '{s.Name}' moves to '{t.Target}' on {t.Command}, which is not a state");
			if (!consumed.Contains(t.Command))
				consumed.Add(t.Command);
		}

		for (int i = 0; i < s.Events.Count; i++)
		{
			Event e = s.Events[i];
			if (e.Timeout == null)
				continue;
			if (i != s.Events.Count - 1)
				_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout} before the end of its sequence");
			if (!commands.Contains(e.Timeout))
				_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout}, which it does not act on");
			if (!raised.Contains(e.Timeout))
				raised.Add(e.Timeout);
		}

		if (s.Phase != null && !machine.PhaseList.Any(p => p.Name == s.Phase))
			_d.Error(s.Location, $"state '{s.Name}' is in phase '{s.Phase}', which the machine's phases do not declare");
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
}
