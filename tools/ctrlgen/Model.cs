using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Who writes a field: the node's own code, or the generated code that fills its inputs.
public enum FieldKind
{
	//Written by the node's Step, held in State.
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

	public Location Location { get; init; }

	//The service's place in the model, which a transport addresses it by.
	public int Index { get; set; }

	public bool IsMulticast => Address[0] >= 224 && Address[0] <= 239;

	public string Endpoint => $"{string.Join(".", Address)}:{Port}";

	public override string ToString() => Name;
}

//A node: its rate, its place among the nodes and every field it holds.
public sealed class Node
{
	public string Name { get; init; }

	public int Rate { get; init; }

	public Location Location { get; init; }

	//The node's place in name order, which a transport addresses it by.
	public int Index { get; set; }

	public long Period => 1_000_000_000L / Rate;

	public List<EnumType> Enums { get; } = new();

	public List<Field> Own { get; } = new();

	public List<Field> Inputs { get; } = new();

	public List<Field> Commands { get; } = new();

	public List<Message> Sends { get; } = new();

	public List<Message> Receives { get; } = new();

	public List<Machine> Machines { get; } = new();

	//The service the ground sends the node's commands on, or null when it takes none.
	public Service CommandService { get; set; }

	//Every service carrying a frame for the node, in the model's order, which it listens on.
	public List<Service> Listens { get; } = new();

	public IEnumerable<Field> Fields => Own.Concat(Inputs);

	public Field Find(string name) => Fields.FirstOrDefault(i => i.Name == name);

	public EnumType FindEnum(string name) => Enums.FirstOrDefault(i => i.Name == name);
}

//A message, or a node's telemetry: a frame of the sender's fields, sent to its receivers on a schedule.
public sealed class Message
{
	public string Name { get; init; }

	public Node Sender { get; init; }

	public List<Node> Receivers { get; init; }

	//The time between sends, in nanoseconds, a whole number of the sender's cycles.
	public long Period { get; init; }

	public bool Telemetry { get; init; }

	public Service Service { get; init; }

	public Location Location { get; init; }

	public IReadOnlyList<PatternSyntax> Patterns { get; init; }

	//The sender's cycles per send.
	public long Divider => Period / Sender.Period;

	public List<Field> Fields { get; set; } = new();

	public string Schema { get; set; }

	public byte[] Hash { get; set; }

	public byte[] Stream { get; set; }

	public int Fragments => Stream.Length / Frame.FragmentSize;

	public int PayloadSize => Fields.Sum(i => i.Type.Size);

	public int FrameSize => Frame.HeaderSize + PayloadSize;

	public string FullName => $"{Sender.Name}.{Name}";

	public override string ToString() => FullName;
}

//One comparison a trigger needs to hold.
public sealed record Condition(Field Field, string Op, object Threshold, Location Location);

//What raises a command: its conditions all holding, or none listed.
public sealed record Trigger(string Name, string Command, IReadOnlyList<Condition> Conditions, Location Location);

//A write to an output, or with Timeout set a command raised, on a tick after a state's entry.
public sealed record Event(int Tick, Field Output, Value Value, string Timeout, Location Location);

//A phase and the blocks a state in it enables.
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

	//The blocks any phase enables, in the order states first reach them, and each one's flag.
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

	public List<Message> Messages { get; } = new();

	public IEnumerable<Machine> Machines => Nodes.SelectMany(i => i.Machines);

	public Node Find(string name) => Nodes.FirstOrDefault(i => i.Name == name);
}
