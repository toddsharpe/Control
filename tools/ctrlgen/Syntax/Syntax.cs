using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//--- What the files say, as written: every name still a name and every value still an expression, each with the line it is on ---

//An expression as written: a number, a name, or an operator over others.
public abstract record Expr(Location Location);

//A number as written, with any unit it carries, as 0xff, 1.5 or 20ms.
public sealed record NumberExpr(string Text, Location Location) : Expr(Location)
{
	public override string ToString() => Text;
}

//A name in an expression: a constant, a param, an enum member, true or false.
public sealed record NameExpr(string Name, Location Location) : Expr(Location)
{
	public override string ToString() => Name;
}

//A minus before an expression.
public sealed record NegateExpr(Expr Operand, Location Location) : Expr(Location)
{
	public override string ToString() => $"-{Operand}";
}

//An operator between two expressions: + - * / or %.
public sealed record BinaryExpr(string Op, Expr Left, Expr Right, Location Location) : Expr(Location)
{
	public override string ToString() => $"({Left} {Op} {Right})";
}

//A type as written: a name and any array extents, outermost first, each an expression, or a list of the name's type with none, bool[].
public sealed record TypeRef(string Name, IReadOnlyList<Expr> Extents, Location Location, bool List = false)
{
	public override string ToString() => List ? $"{Name}[]" : Extents.Count == 0 ? Name : $"{Name}[{string.Join(",", Extents)}]";
}

//A value as written: one expression, or a list of values, which may nest.
public sealed record ValueRef(IReadOnlyList<ValueRef> Items, Expr Expr, Location Location)
{
	public bool IsList => Items != null;

	public override string ToString() => IsList ? "[" + string.Join(", ", Items) + "]" : Expr.ToString();
}

//A name a file gives for something another file defines: a telemetry, a machine, a commands block or a task.
public sealed record NameRef(string Name, Location Location);

//A service: a name, its address and port, its frames' most bytes (0 for none), whether it is shared memory, with no address, and its limit: null, 0 to show, or bit/s.
public sealed record ServiceDecl(string Name, byte[] Address, int Port, int Max, Location Location, bool Shared = false, long? Limit = null);

//A constant, in a _const.yaml file: its name and the expression it is, which takes a type only where it is used.
public sealed record ConstantDecl(string Name, Expr Value, Location Location);

//A typedef, in a _type.yaml file: another name for a primitive, an enum or a struct of the model's.
public sealed record TypedefDecl(string Name, TypeRef Target, Location Location);

//An enum a node declares in its file, or the model does in a file of its own.
public sealed record EnumDecl(string Name, IReadOnlyList<string> Members, Location Location);

//A field a struct, calc, machine or commands block declares, with its type and optional default.
public sealed record FieldDecl(TypeRef Type, string Name, ValueRef Default, Location Location);

//A struct the model declares in a file of its own: its members, in the order a frame packs them.
public sealed record StructDecl(string Name, IReadOnlyList<FieldDecl> Members, Location Location);

//One entry of a frame's or list's devices: a device, its type and the name its sender's field has, or with Include set a device list whose devices go in its place.
public sealed record DeviceDecl(TypeRef Type, string Name, Location Location, string Include = null);

//A device list as its file defines it: devices a telemetry, share or list includes in place.
public sealed record DeviceListDecl(string Name, IReadOnlyList<DeviceDecl> Devices, Location Location);

//A telemetry or share as its file defines it: its period and phase, each an expression that must come to a time, the service it goes on or null when each sender's manifest line names it, its gates and its devices.
public sealed record MessageDecl(string Name, bool Telemetry, Expr Period, Expr Phase, string Service, IReadOnlyList<string> Gates, IReadOnlyList<DeviceDecl> Devices, Location Location);

//A commands block as its file defines it: the service the operator sends them on, or null when each node's manifest line names it, and each command.
public sealed record CommandsDecl(string Name, string Service, IReadOnlyList<FieldDecl> Commands, Location Location);

//A field a calc reads, Prev when its writer runs later in the cycle so it holds last cycle's value.
public sealed record InputDecl(TypeRef Type, string Name, bool Prev, Location Location);

//A calc as its file defines it: the params its instances set, the ports each wires and what it keeps between cycles.
public sealed record CalcDecl(string Name, IReadOnlyList<FieldDecl> Params, IReadOnlyList<InputDecl> Inputs, IReadOnlyList<FieldDecl> Outputs, IReadOnlyList<FieldDecl> State, Location Location);

//One line of a calc instance's bind, or of a manifest entry's overrides: a local name, then the field it wires, perhaps one element of it, or a value; a sequence's items are a list input's lines, Value null when one of them names an element.
public sealed record BindDecl(string Local, string Path, IReadOnlyList<int> Indices, ValueRef Value, Location Location, IReadOnlyList<BindDecl> Items = null);

//A step of a dispatch that instances a calc: the calc, the instance's name, or null to take the calc's, and its bind.
public sealed record InstanceDecl(string Calc, string Name, IReadOnlyList<BindDecl> Binds, Location Location)
{
	//The name the instance goes by, its own or its calc's.
	public string Called => Name ?? Calc;
}

//One step of a dispatch: a calc instance, a machine by name, a telemetry it sends by name, a share it sends, an entry per node it goes to, or a share it takes.
public sealed record StepDecl(InstanceDecl Instance, NameRef Machine, NameRef Telemetry = null, IReadOnlyList<ShareDecl> ShareTx = null, ShareDecl ShareRx = null);

//A share step's entry: the share by name, and one node on the other end, a physical node's name, as pad1, or between a node and its task the other's file's name.
public sealed record ShareDecl(string Share, string Node, Location Location);

//console: true or <Service> in a node's file: the service its console frames go on, null for the one named Telemetry.
public sealed record ConsoleDecl(string Service, Location Location);

//What a node's file, a task's file and a manifest's entry may each list: a dispatch, the telemetry and shares among its steps.
public abstract class ListsDecl
{
	public List<StepDecl> Dispatch { get; } = new();

	public Location Location { get; init; }

	//The calc instances the dispatch runs, in its order.
	public IEnumerable<InstanceDecl> Instances => Dispatch.Select(i => i.Instance).Where(i => i != null);

	//The machines the dispatch runs, by name, in its order.
	public IEnumerable<NameRef> Machines => Dispatch.Select(i => i.Machine).Where(i => i != null);
}

//A node or task as its file defines it: its name and period, its enums, and for a node its console, the commands block it takes and the tasks it runs beside it.
public sealed class NodeDecl : ListsDecl
{
	public string Name { get; init; }

	//How long each cycle is, in nanoseconds.
	public Expr Period { get; init; }

	//Whether the file is a task's, which runs beside each physical node of the node listing it.
	public bool Task { get; init; }

	public List<EnumDecl> Enums { get; } = new();

	public List<NameRef> Commands { get; } = new();

	public List<NameRef> Tasks { get; } = new();

	public ConsoleDecl Console { get; set; }

	//Whether the loop running the node spins until each cycle is due rather than sleeping.
	public bool Isolated { get; set; }
}

//One of a manifest entry's services, <Name>: <Service>: the service a telemetry, share or commands block its physical nodes use goes on for them.
public sealed record ServiceChoice(string Of, string Service, Location Location);

//One of a manifest entry's overrides, <Instance>: { <local>: ... }, replacing or adding to one line of that calc instance's bind.
public sealed record OverrideDecl(string Instance, BindDecl Bind);

//One entry of a manifest's nodes: the node its physical nodes are, how many of them, and what the entry gives them beside their node's own.
public sealed class EntryDecl : ListsDecl
{
	public string Node { get; init; }

	public int Count { get; init; } = 1;

	public List<OverrideDecl> Overrides { get; } = new();

	public List<ServiceChoice> Services { get; } = new();
}

//A vehicle as a manifest names it, and the line it does.
public sealed record VehicleDecl(string Name, Location Location);

//One comparison of a field, or a member of one, against a value, which a trigger needs to hold.
public sealed record ConditionDecl(string Field, string Op, Expr Value, Location Location);

//What raises a command: every condition holding, or none listed.
public sealed record TriggerDecl(string Name, string Command, IReadOnlyList<ConditionDecl> Conditions, Location Location);

//A command a state acts on and the state it moves to.
public sealed record TransitionDecl(string Command, string Target, Location Location);

//A write to an output, or with Timeout set a command raised, at a time after a state's entry.
public sealed record EventDecl(Expr Time, string Output, ValueRef Value, string Timeout, Location Location);

//A phase and what a state in it enables: calc instances, each run only then, or flags a calc reads.
public sealed record PhaseDecl(string Name, IReadOnlyList<string> Blocks, Location Location);

//One state of a machine: its phase, the commands it acts on and its sequence's events.
public sealed record StateDecl(string Name, string Phase, IReadOnlyList<TransitionDecl> Transitions, IReadOnlyList<EventDecl> Events, Location Location);

//A state machine as its file defines it, with the same parts as Orion's: outputs, triggers, states, phases and a trace.
public sealed record MachineDecl(string Name, bool Trace, IReadOnlyList<FieldDecl> Outputs, IReadOnlyList<TriggerDecl> Triggers, IReadOnlyList<StateDecl> States, IReadOnlyList<PhaseDecl> Phases, Location Location);

//Everything the files a load read declare, in the order it read them.
public sealed class Declarations
{
	//The files each file imports, each by the name an error calls it.
	public Dictionary<string, List<string>> Imports { get; } = new();

	public List<ServiceDecl> Services { get; } = new();

	//The nodes and tasks the node and task files define.
	public List<NodeDecl> Nodes { get; } = new();

	//The manifest's entries, each listing physical nodes of a node.
	public List<EntryDecl> Entries { get; } = new();

	//The vehicle each manifest read names, of which a model has one at most.
	public List<VehicleDecl> Vehicles { get; } = new();

	public List<EnumDecl> Enums { get; } = new();

	public List<ConstantDecl> Constants { get; } = new();

	public List<TypedefDecl> Typedefs { get; } = new();

	public List<StructDecl> Structs { get; } = new();

	public List<CalcDecl> Calcs { get; } = new();

	public List<MessageDecl> Messages { get; } = new();

	public List<DeviceListDecl> DeviceLists { get; } = new();

	public List<CommandsDecl> Commands { get; } = new();

	public List<MachineDecl> Machines { get; } = new();
}
