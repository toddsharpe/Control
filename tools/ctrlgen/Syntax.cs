using System.Collections.Generic;

namespace Ctrlgen;

//A type as written: a name and any array extents, outermost first.
public sealed record TypeSyntax(string Name, IReadOnlyList<int> Extents, Location Location)
{
	public override string ToString() => Extents.Count == 0 ? Name : $"{Name}[{string.Join(",", Extents)}]";
}

//A literal as written: one token, or a braced list of them.
public sealed record ValueSyntax(IReadOnlyList<string> Items, bool IsList, Location Location)
{
	public override string ToString() => IsList ? "{ " + string.Join(", ", Items) + " }" : Items[0];
}

//An enum a node or node type declares, or the model does in a file of its own.
public sealed record EnumSyntax(string Name, IReadOnlyList<string> Members, Location Location);

//A field a calc, machine or command list declares, with its type and optional default.
public sealed record FieldSyntax(TypeSyntax Type, string Name, ValueSyntax Default, Location Location);

//A field pattern a message lists: a field's name, *, or a prefix ending in .*.
public sealed record PatternSyntax(string Text, Location Location);

//A node, or a node type: its name, its rate, its enums, the calcs it instances and what it sends.
public sealed class NodeSyntax
{
	public string Name { get; init; }

	//The node type a node is of, or null for one declared in full.
	public string Type { get; init; }

	//The rate, or 0 for a node of a type that takes its type's, or a type that gives none.
	public int Rate { get; init; }

	public Location Location { get; init; }

	public List<EnumSyntax> Enums { get; } = new();

	//The calcs the node instances, in the order it runs them.
	public List<CalcUseSyntax> Calcs { get; } = new();

	//The telemetry the node sends, by name.
	public List<ReferenceSyntax> Telemetry { get; } = new();

	//The shares the node sends to other nodes, by name.
	public List<ReferenceSyntax> Shares { get; } = new();

	//The lines of a node of a type that replace or add to its type's calc instances' lines.
	public List<OverrideSyntax> Overrides { get; } = new();
}

//A line under a node of a type, <Instance>.<local> = ..., replacing or adding to one of its type's calc instances' lines.
public sealed record OverrideSyntax(string Instance, BindingSyntax Binding);

//A service: a name, and the address and port its frames go to.
public sealed record ServiceSyntax(string Name, byte[] Address, int Port, Location Location);

//A node file's line naming a telemetry or share the node sends.
public sealed record ReferenceSyntax(string Name, Location Location);

//One line of a calc's instance: a local name, then the node's field it is wired to, an element of it, or a param's value.
public sealed record BindingSyntax(string Local, string Path, IReadOnlyList<int> Indices, ValueSyntax Value, Location Location);

//A node file's instance of a calc: the calc, the instance's name, and the lines wiring its ports and setting its params.
public sealed class CalcUseSyntax
{
	public string Calc { get; init; }

	//The instance's name, or null to take the calc's.
	public string Name { get; init; }

	public Location Location { get; init; }

	public List<BindingSyntax> Bindings { get; } = new();
}

//A field a calc reads, Prev when its writer runs later in the cycle so it holds last cycle's value.
public sealed record InputSyntax(TypeSyntax Type, string Name, bool Prev, Location Location);

//A calc, a recipe in a file of its own: the params its instances set, the ports each wires to the node's fields, and what it keeps between cycles.
public sealed class CalcSyntax
{
	public string Name { get; init; }

	public Location Location { get; init; }

	public List<FieldSyntax> Params { get; } = new();

	public List<InputSyntax> Inputs { get; } = new();

	public List<FieldSyntax> Outputs { get; } = new();

	public List<FieldSyntax> State { get; } = new();
}

//A telemetry or share, each in a file of its own: who receives it, its period, the service it goes on and which fields of its sender it carries.
public sealed class MessageSyntax
{
	public string Name { get; init; }

	public string Service { get; init; }

	public List<string> Receivers { get; init; } = new();

	//The time between sends, in nanoseconds.
	public long Period { get; init; }

	public bool Telemetry { get; init; }

	public Location Location { get; init; }

	public List<PatternSyntax> Patterns { get; } = new();
}

//The commands a node takes, on a service: each a channel with a type, which the ground sets by name.
public sealed class CommandsSyntax
{
	public string Node { get; init; }

	public string Service { get; init; }

	public Location Location { get; init; }

	public List<FieldSyntax> Commands { get; } = new();
}

//One comparison of a field against a literal, which a trigger needs to hold.
public sealed record ConditionSyntax(string Field, string Op, string Value, Location Location);

//What raises a command: every condition holding, or none listed.
public sealed record TriggerSyntax(string Name, string Command, IReadOnlyList<ConditionSyntax> Conditions, Location Location);

//A command a state acts on and the state it moves to.
public sealed record TransitionSyntax(string Command, string Target, Location Location);

//A write to an output, or with Timeout set a command raised, on a tick after the state's entry.
public sealed record EventSyntax(int Tick, string Output, ValueSyntax Value, string Timeout, Location Location);

//A phase and what a state in it enables: calcs, each run only then, or flags a calc reads.
public sealed record PhaseSyntax(string Name, IReadOnlyList<string> Blocks, Location Location);

//One state of a machine: its phase, the commands it acts on and its events.
public sealed class StateSyntax
{
	public string Name { get; init; }

	public string Phase { get; init; }

	public Location Location { get; init; }

	public List<TransitionSyntax> Transitions { get; } = new();

	public List<EventSyntax> Events { get; } = new();
}

//A state machine on a node, with the same parts as Orion's: outputs, triggers, states, phases and a trace.
public sealed class MachineSyntax
{
	public string Name { get; init; }

	public string Node { get; init; }

	public bool After { get; init; }

	public bool Trace { get; set; }

	public Location Location { get; init; }

	public List<FieldSyntax> Outputs { get; } = new();

	public List<TriggerSyntax> Triggers { get; } = new();

	public List<StateSyntax> States { get; } = new();

	public List<PhaseSyntax> Phases { get; } = new();
}

//Everything a model's files declare, in file order.
public sealed class ModelSyntax
{
	public List<ServiceSyntax> Services { get; } = new();

	public List<NodeSyntax> Nodes { get; } = new();

	public List<NodeSyntax> Types { get; } = new();

	//The enums the model declares, each in a file of its own, which any node or calc names alone.
	public List<EnumSyntax> Enums { get; } = new();

	public List<CalcSyntax> Calcs { get; } = new();

	public List<MessageSyntax> Messages { get; } = new();

	public List<CommandsSyntax> Commands { get; } = new();

	public List<MachineSyntax> Machines { get; } = new();
}
