using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ctrlgen;

//A machine as a Graphviz diagram, as Orion draws one: a node per state, the first as the entry, a box per shared phase, and an edge per command.
public static class Graph
{
	public static string Dot(Machine machine)
	{
		StringBuilder sb = new();
		sb.Append($"digraph {machine.Name}\n{{\n");
		sb.Append("\trankdir=LR;\n");
		sb.Append("\tnode [shape=box, style=rounded];\n");
		sb.Append("\t__entry [shape=point];\n");
		if (machine.StateList.Count > 0)
			sb.Append($"\t__entry -> {machine.StateList[0].Name};\n");

		foreach (Phase phase in machine.PhaseList)
		{
			List<string> members = machine.StateList.Where(i => i.Phase == phase.Name).Select(i => i.Name).ToList();

			//A box around one state named for itself says nothing the state does not.
			if (members.Count > 1 || (members.Count == 1 && members[0] != phase.Name))
				sb.Append($"\tsubgraph cluster_{phase.Name} {{ label=\"{phase.Name}\"; {string.Join("; ", members)}; }}\n");
		}

		foreach (MachineState state in machine.StateList)
		{
			foreach (Transition transition in state.Transitions)
			{
				bool timeout = state.Events.Any(i => i.Timeout == transition.Command);
				sb.Append($"\t{state.Name} -> {transition.Target} [label=\"{Label(machine, transition.Command)}\"{(timeout ? ", style=dashed" : "")}];\n");
			}
		}

		sb.Append("}\n");
		return sb.ToString();
	}

	//The command, then each condition of each trigger raising it, a line apiece.
	private static string Label(Machine machine, string command)
	{
		StringBuilder label = new(command);
		foreach (Condition condition in machine.Triggers.Where(i => i.Command == command).SelectMany(i => i.Conditions))
			label.Append($"\\n{condition.Path} {condition.Op} {Text(condition)}");
		return label.ToString();
	}

	//A condition's value as the machine's file would write it.
	private static string Text(Condition condition)
	{
		if (condition.Type.Enum != null)
			return condition.Type.Enum.Members[(int)condition.Threshold];
		return condition.Threshold is bool b ? (b ? "true" : "false") : System.Convert.ToString(condition.Threshold, CultureInfo.InvariantCulture);
	}
}
