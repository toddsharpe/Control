using System.Collections.Generic;

namespace Ctrlgen;

//A type as written: a name and any array extents, outermost first, each an expression.
public sealed record TypeSyntax(string Name, IReadOnlyList<ExprSyntax> Extents, Location Location)
{
	public override string ToString() => Extents.Count == 0 ? Name : $"{Name}[{string.Join(",", Extents)}]";
}

//An expression as written: a number, a name, or an operator over others.
public abstract record ExprSyntax(Location Location);

//A number as written, with any unit it carries, as 0xff, 1.5 or 20ms.
public sealed record NumberSyntax(string Text, Location Location) : ExprSyntax(Location)
{
	public override string ToString() => Text;
}

//A name in an expression: a constant, a param, an enum member, true or false.
public sealed record NameSyntax(string Name, Location Location) : ExprSyntax(Location)
{
	public override string ToString() => Name;
}

//A minus before an expression.
public sealed record UnarySyntax(string Op, ExprSyntax Operand, Location Location) : ExprSyntax(Location)
{
	public override string ToString() => $"{Op}{Operand}";
}

//An operator between two expressions: + - * / or %.
public sealed record BinarySyntax(string Op, ExprSyntax Left, ExprSyntax Right, Location Location) : ExprSyntax(Location)
{
	public override string ToString() => $"({Left} {Op} {Right})";
}

//A value as written: one expression, or a list of values, which may nest.
public sealed record ValueSyntax(IReadOnlyList<ValueSyntax> Items, ExprSyntax Expr, Location Location)
{
	public bool IsList => Items != null;

	public override string ToString() => IsList ? "[" + string.Join(", ", Items) + "]" : Expr.ToString();
}

//A constant, in a _const.yaml file: its name and the expression it is, which takes a type only where it is used.
public sealed record ConstantSyntax(string Name, ExprSyntax Value, Location Location);

//A typedef, in a _type.yaml file: another name for a primitive, an enum or a struct of the model's.
public sealed record AliasSyntax(string Name, TypeSyntax Target, Location Location);

//A struct the model declares in a file of its own: its members, in the order a frame packs them.
public sealed class StructSyntax
{
	public string Name { get; init; }

	public List<FieldSyntax> Members { get; } = new();

	public Location Location { get; init; }
}

//An enum a node declares, or the model does in a file of its own.
public sealed record EnumSyntax(string Name, IReadOnlyList<string> Members, Location Location);

//A field a calc, machine or command list declares, with its type and optional default.
public sealed record FieldSyntax(TypeSyntax Type, string Name, ValueSyntax Default, Location Location);

//A device a telemetry or share carries: its type, and its name, which its sender's field has.
public sealed record DeviceSyntax(TypeSyntax Type, string Name, Location Location);

//A node as its file defines it, or a manifest's entry listing physical nodes of one: a name, a rate, enums, calc instances and what it sends and receives.
public sealed class NodeSyntax
{
	//The node's name, or a physical node's, which ctrlgen gives it.
	public string Name { get; init; }

	//The node a manifest's entry lists physical nodes of.
	public string Definition { get; init; }

	public int Rate { get; init; }

	//How many physical nodes a manifest's entry stands for, each named by its node and its place among that node's.
	public int Count { get; init; } = 1;

	//Whether this is a manifest's entry, listing physical nodes, rather than a node's definition.
	public bool Manifest { get; init; }

	public Location Location { get; init; }

	public List<EnumSyntax> Enums { get; } = new();

	//The calcs the node instances, in the order it runs them.
	public List<CalcUseSyntax> Calcs { get; } = new();

	//The telemetry the node sends, by name.
	public List<ReferenceSyntax> Telemetry { get; } = new();

	//The shares the node sends, by name, each named for its route, <Sender>_to_<Receiver>.
	public List<ReferenceSyntax> ShareTx { get; } = new();

	//The shares the node receives, by name.
	public List<ReferenceSyntax> ShareRx { get; } = new();

	//The machines the node runs, by name.
	public List<ReferenceSyntax> Machines { get; } = new();

	//The commands the node takes, by the name of the block declaring them.
	public List<ReferenceSyntax> Commands { get; } = new();

	//A manifest entry's overrides, which replace or add to its node's calc instances' bindings.
	public List<OverrideSyntax> Overrides { get; } = new();

	//Where the node's console text goes, or null when it stays on the node.
	public ConsoleSyntax Console { get; set; }
}

//A vehicle's manifest: its name, which names its build, and the line it starts on; its nodes are its entries.
public sealed record VehicleSyntax(string Name, Location Location);

//One of a manifest entry's overrides, <Instance>: { <local>: ... }, replacing or adding to one of its node's calc instances' bindings.
public sealed record OverrideSyntax(string Instance, BindingSyntax Binding);

//A service: a name, the address and port its frames go to, the most bytes a frame on it may have (0 for no limit of its own) and whether no node of the model hears it.
public sealed record ServiceSyntax(string Name, byte[] Address, int Port, int Max, bool Sink, Location Location);

//console: true or <Service> in a node's file: the node's console text goes to the ground as Nighthawk's console frame, on the service named or Telemetry.
public sealed record ConsoleSyntax(string Service, Location Location);

//A node file's name for a telemetry or share the node sends or receives, a machine it runs or the commands it takes.
public sealed record ReferenceSyntax(string Name, Location Location);

//One binding of a calc's instance: a local name, then the node's field it is wired to, an element of it, or a param's value.
public sealed record BindingSyntax(string Local, string Path, IReadOnlyList<int> Indices, ValueSyntax Value, Location Location);

//A node file's instance of a calc: the calc, the instance's name, and the bindings wiring its ports and setting its params.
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

	//Whether the calc has an Init, which each instance runs once before its first cycle.
	public bool Init { get; set; }

	public List<FieldSyntax> Params { get; } = new();

	public List<InputSyntax> Inputs { get; } = new();

	public List<FieldSyntax> Outputs { get; } = new();

	public List<FieldSyntax> State { get; } = new();
}

//A telemetry or share, each in a file of its own: its period, the service it goes on and the devices it carries, each typed so the file stands alone; a share's nodes list it to send or receive.
public sealed class MessageSyntax
{
	public string Name { get; init; }

	//The service it goes on, or null for a telemetry on the service named Telemetry.
	public string Service { get; init; }

	//The time between sends, an expression that must come to a time, such as 20ms.
	public ExprSyntax Period { get; init; }

	//How far into each period it goes, a time such as 3ms, or null for at its start.
	public ExprSyntax Phase { get; init; }

	//The sender's bool fields it goes only while all are true.
	public List<string> Gates { get; } = new();

	public bool Telemetry { get; init; }

	public Location Location { get; init; }

	public List<DeviceSyntax> Devices { get; } = new();
}

//A commands block, in a file of its own, which each node listing it takes, on a service: each a channel with a type, which the ground sets by name.
public sealed class CommandsSyntax
{
	public string Name { get; init; }

	public string Service { get; init; }

	public Location Location { get; init; }

	public List<FieldSyntax> Commands { get; } = new();
}

//One comparison of a field, or a member of one, against a value, which a trigger needs to hold.
public sealed record ConditionSyntax(string Field, string Op, ExprSyntax Value, Location Location);

//What raises a command: every condition holding, or none listed.
public sealed record TriggerSyntax(string Name, string Command, IReadOnlyList<ConditionSyntax> Conditions, Location Location);

//A command a state acts on and the state it moves to.
public sealed record TransitionSyntax(string Command, string Target, Location Location);

//A write to an output, or with Timeout set a command raised, on a tick after the state's entry.
public sealed record EventSyntax(ExprSyntax Tick, string Output, ValueSyntax Value, string Timeout, Location Location);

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

//A state machine, in a file of its own, which each node listing it runs, with the same parts as Orion's: outputs, triggers, states, phases and a trace.
public sealed class MachineSyntax
{
	public string Name { get; init; }

	public bool After { get; init; }

	public bool Trace { get; set; }

	public Location Location { get; init; }

	public List<FieldSyntax> Outputs { get; } = new();

	public List<TriggerSyntax> Triggers { get; } = new();

	public List<StateSyntax> States { get; } = new();

	public List<PhaseSyntax> Phases { get; } = new();
}

//Everything a model's files declare, in file order.
//A model file one file names: the kind and name that fix its path, where it is named, whether it is an import, and whether it is read even when the file naming it is read only for what it declares.
public sealed record FileReference(string Kind, string Name, Location Location, bool Import, bool Declaring);

public sealed class ModelSyntax
{
	//The files each file imports, each by the name diagnostics call it.
	public Dictionary<string, List<string>> Imports { get; } = new();

	public List<ServiceSyntax> Services { get; } = new();

	//The nodes the node files define.
	public List<NodeSyntax> Definitions { get; } = new();

	//The manifest's entries, each listing physical nodes of a node.
	public List<NodeSyntax> Nodes { get; } = new();

	//The vehicle's manifest, the root a whole build reads, of which a model has one at most.
	public List<VehicleSyntax> Vehicles { get; } = new();

	//The enums the model declares, each in a file of its own, which a file importing it names alone.
	public List<EnumSyntax> Enums { get; } = new();

	//The constants the model declares, which an expression in a file importing them names alone.
	public List<ConstantSyntax> Constants { get; } = new();

	//The typedefs the model declares, which a file importing them names alone.
	public List<AliasSyntax> Aliases { get; } = new();

	//The structs the model declares, each in a file of its own, which a file importing it names alone.
	public List<StructSyntax> Structs { get; } = new();

	public List<CalcSyntax> Calcs { get; } = new();

	public List<MessageSyntax> Messages { get; } = new();

	public List<CommandsSyntax> Commands { get; } = new();

	public List<MachineSyntax> Machines { get; } = new();
}
