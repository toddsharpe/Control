using System.Collections.Generic;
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
			foreach (TransitionSyntax transition in state.Transitions)
			{
				bool timeout = state.Events.Any(i => i.Timeout == transition.Command);
				string label = Label(machine, transition.Command);
				sb.Append($"\t{state.Name} -> {transition.Target} [label=\"{label}\"{(timeout ? ", style=dashed" : "")}];\n");
			}
		}

		sb.Append("}\n");
		return sb.ToString();
	}

	//The command, then each condition of each trigger raising it, a line apiece.
	private static string Label(Machine machine, string command)
	{
		StringBuilder label = new(command);
		foreach (Trigger trigger in machine.Triggers.Where(i => i.Command == command))
		{
			foreach (Condition condition in trigger.Conditions)
				label.Append($"\\n{condition.Field.Name} {condition.Op} {Text(condition)}");
		}
		return label.ToString();
	}

	private static string Text(Condition condition)
	{
		if (condition.Field.Type.Enum != null)
			return condition.Field.Type.Enum.Members[(int)condition.Threshold];
		return condition.Threshold is bool b ? (b ? "true" : "false") : System.Convert.ToString(condition.Threshold, System.Globalization.CultureInfo.InvariantCulture);
	}
}
