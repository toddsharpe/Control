using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Who writes a field: one of the node's calcs, or the generated code that fills its inputs.
public enum FieldKind
{
	//An output of one of the node's calcs, held in State.
	Own,

	//A copy of a peer's field, written by the message that carries it.
	Mirror,

	//A message's receive count and times, written as it arrives.
	Receipt,

	//A command's value, written when the ground sets it.
	Command,

	//A machine's state, phase, flags and outputs, written by the machine.
	Machine
}

//One named, typed value a node holds.
public sealed class Field
{
	public string Name { get; init; }

	public FieldType Type { get; init; }

	public Value Default { get; init; }

	public FieldKind Kind { get; init; }

	public Location Location { get; init; }

	public Node Node { get; init; }

	//The sender's field a mirror copies.
	public Field Source { get; set; }

	//The message that writes a mirror or receipt.
	public Message Writer { get; set; }

	//The machine that writes a machine field.
	public Machine Machine { get; init; }

	//The calc instance whose output an own field is.
	public CalcUse Calc { get; init; }

	//The CRC-32 of a command's name, which a command frame carries in place of the name.
	public uint Hash { get; init; }

	//Whether the field lives in Inputs, which the node's code reads but never writes.
	public bool InInputs => Kind != FieldKind.Own;

	//The field as C++ reaches it from a node's state and inputs.
	public string Access => (InInputs ? "in." : "state.") + Name;

	//The field's name with each dot an underscore, which names its tag.
	public string Flat => Name.Replace('.', '_');

	public override string ToString() => Name;
}

//A service: where frames go, a multicast group any number of nodes join or a unicast address one node listens on.
public sealed class Service
{
	public string Name { get; init; }

	public byte[] Address { get; init; }

	public int Port { get; init; }

	//The most bytes a frame on the service may have, its header's among them, or 0 for no limit past the datagram's.
	public int Max { get; init; }

	//Whether no node of the model hears the service, as a flash log or a radio only something outside the model receives.
	public bool Sink { get; init; }

	public Location Location { get; init; }

	//The service's place in the model, which a transport addresses it by.
	public int Index { get; set; }

	public bool IsMulticast => Address[0] >= 224 && Address[0] <= 239;

	public string Endpoint => $"{string.Join(".", Address)}:{Port}";

	public override string ToString() => Name;
}

//A physical node: its rate, its place among the nodes and every field it holds; or, with IsScope set, the namespace its node's definition declares the enums its physical nodes share in.
public sealed class Node
{
	public string Name { get; init; }

	public int Rate { get; init; }

	public Location Location { get; init; }

	//The node the physical node is one of.
	public NodeDefinition Definition { get; set; }

	//Whether this stands for a node's definition, holding only the enums its physical nodes share.
	public bool IsScope { get; init; }

	//The C++ namespace the node's code is in: its name in PascalCase, as fc1's is Fc1.
	public string Namespace => Pascal(Name);

	//A name in PascalCase, its first letter capitalized, as every generated namespace is.
	public static string Pascal(string name) => char.ToUpperInvariant(name[0]) + name[1..];

	//The node's place in name order, which a transport addresses it by.
	public int Index { get; set; }

	public long Period => 1_000_000_000L / Rate;

	public List<EnumType> Enums { get; } = new();

	//The calc instances the node runs, in the order it runs them.
	public List<CalcUse> Calcs { get; } = new();

	public List<Field> Own { get; } = new();

	public List<Field> Inputs { get; } = new();

	public List<Field> Commands { get; } = new();

	public List<Message> Sends { get; } = new();

	public List<Message> Receives { get; } = new();

	public List<Machine> Machines { get; } = new();

	//The commands block the node takes, or null when it takes none.
	public CommandBlock CommandBlock { get; set; }

	//The service the ground sends the node's commands on, or null when it takes none.
	public Service CommandService { get; set; }

	//The service the node's console frames go on, or null when its console stays on it.
	public Service ConsoleService { get; set; }

	//The physical nodes the node's console frames go to.
	public List<Node> ConsoleReceivers { get; } = new();

	//The physical nodes whose console frames the node takes and shows.
	public List<Node> Consoles { get; } = new();

	//Every service carrying a frame for the node, in the model's order, which it listens on.
	public List<Service> Listens { get; } = new();

	public IEnumerable<Field> Fields => Own.Concat(Inputs);

	public Field Find(string name) => Fields.FirstOrDefault(i => i.Name == name);

	//An enum the physical node's node declares.
	public EnumType FindEnum(string name) => Enums.FirstOrDefault(i => i.Name == name) ?? Definition?.Scope.FindEnum(name);
}

//A node as its file defines it: what each of its physical nodes gets, and the enums, its machines' among them, that every one of them shares.
public sealed class NodeDefinition
{
	public string Name { get; init; }

	public Location Location { get; init; }

	//The namespace the shared enums are declared in, which a field names them by, as Motor.Drive_State.
	public Node Scope { get; init; }

	public List<Node> Instances { get; } = new();

	public override string ToString() => Name;
}

//What a calc's line declares: a param its instances set, a port each wires to a field it reads or writes, or a value it keeps.
public enum PortRole
{
	Param,
	Input,
	Output,
	State
}

//One line of a calc: its role, its local name and type, and its default or, for an output, the param that sets it.
public sealed class Port
{
	public PortRole Role { get; init; }

	public string Name { get; init; }

	public FieldType Type { get; init; }

	//The starting value, or null for an input, a param its listings must set, or an output whose param sets it.
	public Value Default { get; init; }

	//The param whose value an output starts at, set by each instance.
	public string Param { get; init; }

	//Whether an input reads a field written later in the cycle, so it holds last cycle's value.
	public bool Prev { get; init; }

	public Location Location { get; init; }

	public override string ToString() => Name;
}

//A calc: a recipe of params, ports and what it keeps, which a node instances as often as it likes, each instance wired to its own fields and keeping its own state.
public sealed class Calc
{
	public string Name { get; init; }

	public Location Location { get; init; }

	public List<Port> Params { get; } = new();

	public List<Port> Inputs { get; } = new();

	public List<Port> Outputs { get; } = new();

	public List<Port> State { get; } = new();

	//Whether the calc has an Init, which each instance runs once before its first cycle.
	public bool Init { get; init; }

	//Every node's instances of the calc.
	public List<CalcUse> Uses { get; } = new();

	public IEnumerable<Port> Ports => Params.Concat(Inputs).Concat(Outputs).Concat(State);

	public override string ToString() => Name;
}

//The node's field a calc instance's input reads, a member of it or one element of either, and the line that wired it.
public sealed record Wire(Field Field, string Member, IReadOnlyList<int> Indices, Location Location)
{
	//The field, and the member of it when the wire reads one, as a line names it.
	public string Path => Member == null ? Field.Name : $"{Field.Name}.{Member}";

	//The type the wire reads: the field's, its member's, and an element's when it gives indices.
	public FieldType Type
	{
		get
		{
			FieldType type = Field.Type;
			foreach (string part in Member?.Split('.') ?? System.Array.Empty<string>())
				type = type.Struct.Members.First(i => i.Name == part).Type;
			return Indices.Count == 0 ? type : type.Element;
		}
	}

	//What the wire's member holds while its field is at its default: the member's slice of the field's default.
	public Value Default => Value.Part(Field.Type, Field.Default, Member);
}

//A node's instance of a calc: its name, where it runs in the node's cycle, its params' values, the fields its ports are wired to and the flag that gates it.
public sealed class CalcUse
{
	//The instance's name, which its run function, its memory and its phase flag take.
	public string Name { get; init; }

	public Calc Calc { get; init; }

	public Node Node { get; init; }

	public Location Location { get; init; }

	//The calc's place in the node's cycle.
	public int Order { get; init; }

	//Each param's value, in the calc's order.
	public List<Value> Params { get; } = new();

	//What each input reads, in the calc's order.
	public List<Wire> Inputs { get; } = new();

	//The node's field each output writes, in the calc's order.
	public List<Field> Outputs { get; } = new();

	//The machine whose phases gate the instance, or null when it runs every cycle.
	public Machine Gate { get; set; }

	//The flag the instance runs while, which its gate's phases set.
	public Field Flag { get; set; }

	public override string ToString() => Name;
}

//A vehicle: its name, and its physical nodes in its manifest's order, each built as an exe of its own.
public sealed class Vehicle
{
	public string Name { get; init; }

	public Location Location { get; init; }

	public List<Node> Nodes { get; } = new();
}

//A device a telemetry or share carries: the name its sender's field has, and the type the file gives it.
public sealed record Device(string Name, FieldType Type, Location Location);

//A telemetry or share as its file defines it: its devices, period and receivers, which fix its frame's schema whatever node sends it.
public sealed class MessageDefinition
{
	public string Name { get; init; }

	public bool Telemetry { get; init; }

	public List<Device> Devices { get; } = new();

	//The time between sends, in nanoseconds.
	public long Period { get; init; }

	//How far into each period it goes, in nanoseconds.
	public long Offset { get; init; }

	//The sender's bool field it goes only while, by name, or null for always, which a model resolves on each sender.
	public string Gate { get; init; }

	//The nodes and physical nodes a share goes to, by name, which a model resolves.
	public IReadOnlyList<string> Receivers { get; init; }

	//The service it goes on, by name: a share's, or a telemetry's, Telemetry unless it names another; a model resolves it.
	public string Service { get; init; }

	public Location Location { get; init; }

	public string Schema { get; set; }

	public byte[] Hash { get; set; }

	public byte[] Stream { get; set; }

	public int Fragments => Stream.Length / Frame.FragmentSize;

	public int PayloadSize => Devices.Sum(i => i.Type.Size);

	public int FrameSize => Frame.HeaderSize + PayloadSize;

	public override string ToString() => Name;
}

//A message, or a node's telemetry: a frame of the sender's fields, sent to its receivers on a schedule.
public sealed class Message
{
	public MessageDefinition Definition { get; init; }

	public string Name => Definition.Name;

	public Node Sender { get; init; }

	public List<Node> Receivers { get; init; }

	//The time between sends, in nanoseconds, a whole number of the sender's cycles.
	public long Period => Definition.Period;

	public bool Telemetry => Definition.Telemetry;

	public Service Service { get; init; }

	public Location Location => Definition.Location;

	//The sender's cycles per send.
	public long Divider => Period / Sender.Period;

	//The cycle within each period it goes on, its offset in the sender's cycles.
	public long Slot => Definition.Offset / Sender.Period;

	//The sender's bool field it goes only while, or null for always.
	public Wire Gate { get; set; }

	//The sender's field, or member of one, each device is, in the definition's order.
	public List<Wire> Fields { get; set; } = new();

	public string Schema => Definition.Schema;

	public byte[] Hash => Definition.Hash;

	public byte[] Stream => Definition.Stream;

	public int Fragments => Definition.Fragments;

	public int FrameSize => Definition.FrameSize;

	public string FullName => $"{Sender.Name}.{Name}";

	public override string ToString() => FullName;
}

//A command a commands block defines: its name and type, the value it starts at, and the CRC-32 of its name, which a command frame carries in its place.
public sealed record Command(string Name, FieldType Type, Value Default, uint Hash, Location Location)
{
	//The command's name with each dot an underscore, which names its tag.
	public string Flat => Name.Replace('.', '_');
}

//A commands block as its file defines it: the service the ground sends them on, by name, and each command.
public sealed class CommandBlock
{
	public string Name { get; init; }

	public string Service { get; init; }

	public Location Location { get; init; }

	public List<Command> Commands { get; } = new();

	public override string ToString() => Name;
}

//One comparison a trigger needs to hold.
public sealed record Condition(Field Field, string Member, FieldType Type, string Op, object Threshold, Location Location)
{
	//The field, and the member of it when the condition reads one, as the trigger names it.
	public string Path => Member == null ? Field.Name : $"{Field.Name}.{Member}";
}

//What raises a command: its conditions all holding, or none listed.
public sealed record Trigger(string Name, string Command, IReadOnlyList<Condition> Conditions, Location Location);

//A write to an output, or with Timeout set a command raised, on a tick after a state's entry.
public sealed record Event(int Tick, Field Output, Value Value, string Timeout, Location Location);

//A phase and what a state in it enables: calcs, each run only then, or flags a calc reads.
public sealed record Phase(string Name, IReadOnlyList<string> Blocks, Location Location);

//One state of a machine.
public sealed class MachineState
{
	public string Name { get; init; }

	public string Phase { get; init; }

	public Location Location { get; init; }

	public List<TransitionSyntax> Transitions { get; } = new();

	public List<Event> Events { get; } = new();
}

//A state machine on a node: its enums, the fields it writes, and its triggers, states and phases.
public sealed class Machine
{
	public string Name { get; init; }

	public Node Node { get; init; }

	public bool After { get; init; }

	public bool Trace { get; init; }

	public Location Location { get; init; }

	public EnumType States { get; set; }

	public EnumType Commands { get; set; }

	public EnumType Phases { get; set; }

	public Field CurrentState { get; set; }

	public Field StateEntryTime { get; set; }

	public Field CurrentPhase { get; set; }

	public Field Tick { get; set; }

	public Field Pending { get; set; }

	public List<Field> Outputs { get; } = new();

	//What any phase enables, in the order states first reach them, and each one's flag.
	public List<(string Block, Field Flag)> Blocks { get; } = new();

	public List<Trigger> Triggers { get; } = new();

	public List<MachineState> StateList { get; } = new();

	public List<Phase> PhaseList { get; } = new();

	//The blocks a state enables: its phase's, or none.
	public IReadOnlyList<string> Running(MachineState state)
	{
		Phase phase = PhaseList.FirstOrDefault(i => i.Name == state.Phase);
		return phase?.Blocks ?? (IReadOnlyList<string>)new List<string>();
	}
}

//A resolved model: its nodes in name order and every message between them.
public sealed class Model
{
	public string Namespace { get; init; }

	public List<Service> Services { get; } = new();

	public List<Node> Nodes { get; } = new();

	//Every node's definition, which the manifest lists physical nodes of.
	public List<NodeDefinition> Definitions { get; } = new();

	//The vehicle the manifest lists, or null for a model without one, which has no physical nodes.
	public Vehicle Vehicle { get; set; }

	//The enums the model declares, which belong to no node.
	public List<EnumType> Enums { get; } = new();

	//The typedefs the model declares, each after any it names.
	public List<AliasType> Aliases { get; } = new();

	//The structs the model declares, each after any its members name.
	public List<StructType> Structs { get; } = new();

	public List<Calc> Calcs { get; } = new();

	public List<Message> Messages { get; } = new();

	//Every telemetry and share as its file defines it, which each node listing it sends as a message of its own.
	public List<MessageDefinition> MessageDefinitions { get; } = new();

	//Every commands block as its file defines it, which each node listing it takes.
	public List<CommandBlock> CommandBlocks { get; } = new();

	public IEnumerable<Machine> Machines => Nodes.SelectMany(i => i.Machines);

	public Node Find(string name) => Nodes.FirstOrDefault(i => i.Name == name);

	public EnumType FindEnum(string name) => Enums.FirstOrDefault(i => i.Name == name);

	public AliasType FindAlias(string name) => Aliases.FirstOrDefault(i => i.Name == name);

	public StructType FindStruct(string name) => Structs.FirstOrDefault(i => i.Name == name);
}
