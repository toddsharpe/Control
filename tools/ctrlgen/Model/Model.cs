using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//--- The checked model: what the vehicle is, with everything about it decided, which each language only spells ---

//Who writes a field: one of the node's calc instances, or the generated code that fills its inputs.
public enum FieldKind
{
	//An output of one of the node's calc instances.
	Own,

	//A copy of a peer's field, written by the message that carries it.
	Mirror,

	//A message's receive count and times, written as it arrives.
	Receipt,

	//A command's value, written when the operator sets it.
	Command,

	//A machine's state, phase, flags and outputs, written by the machine.
	Machine,

	//A physical node's cycle figures, written by the runtime as each cycle runs.
	Cycle,

	//A field the operator may override: its writer's value, or the operator's while they override it, written right after its writer's step.
	Override
}

//One named, typed value a node holds.
public sealed class Field
{
	public string Name { get; init; }

	public DataType Type { get; init; }

	public Value Default { get; init; }

	public FieldKind Kind { get; init; }

	public Location Location { get; init; }

	public Node Node { get; init; }

	//The sender's field a mirror copies.
	public Field Source { get; set; }

	//The message that writes a receipt, or the first of its sender's messages that writes a mirror, each of which may.
	public Message Writer { get; set; }

	//The machine that writes a machine field.
	public Machine Machine { get; init; }

	//The calc instance whose output an own field is.
	public CalcUse Calc { get; init; }

	//The CRC-32 of a command's name, which a command frame carries in place of the name.
	public uint Hash { get; init; }

	//For a field the operator may override, what it takes: the value its writer wrote, X_ctrl, whether the operator overrides it, X_override, and the operator's value, X_operator.
	public Field Ctrl { get; init; }

	public Field Override { get; init; }

	public Field Operator { get; init; }

	//For a field beside one the operator may override, what its writer writes in its place or one of the operator's two commands for it, that field.
	public Field Overridden { get; set; }

	//The calc instance or machine whose step writes the field, or null when something else does.
	public IStep Step => Kind == FieldKind.Override ? Ctrl.Step : (IStep)Calc ?? Machine;

	//Whether generated code writes the field, so the node's calcs only read it.
	public bool InInputs => Kind != FieldKind.Own;

	//The field's name with each dot an underscore, which names its tag.
	public string Flat => Name.Replace('.', '_');

	public override string ToString() => Name;
}

//A service: where frames go, a multicast group any number of nodes join, a unicast address one node listens on, or shared memory one node writes and another reads.
public sealed class Service
{
	public string Name { get; init; }

	public byte[] Address { get; init; }

	public int Port { get; init; }

	//The most bytes a frame on the service may have, its header's among them, or 0 for no limit past the datagram's.
	public int Max { get; init; }

	//Whether the service is shared memory between two nodes of one machine, a triple buffer holding the newest frame of the one share it carries, with no address or port.
	public bool Shared { get; init; }

	//The longest frame anything sends on it, in bytes, which sizes a socket listening on it, or 0 when nothing does.
	public int Longest { get; set; }

	//Its link budget's limit: null for none, 0 to show it, else the bits per second it carries at most.
	public long? Limit { get; init; }

	public Location Location { get; init; }

	//The service's place in the model, which a transport addresses it by.
	public int Index { get; init; }

	public bool IsMulticast => !Shared && Address[0] >= 224 && Address[0] <= 239;

	public string Endpoint => Shared ? "shared memory" : $"{string.Join(".", Address)}:{Port}";

	public override string ToString() => Name;
}

//A node or task as its file defines it: what each of its physical nodes gets, and the enums, its machines' among them, that every one of them shares.
public sealed class NodeDefinition
{
	public string Name { get; init; }

	public Location Location { get; init; }

	//Whether this is a task, which runs beside each physical node of the node listing it rather than as a physical node of its own.
	public bool Task { get; init; }

	//The node listing a task, or null for a node or a task no node lists.
	public NodeDefinition Host { get; set; }

	//A cycle of each of its physical nodes or tasks, in nanoseconds, or 0 once its error is reported.
	public long Period { get; init; }

	//Whether the loop running each physical node spins until each cycle is due, on a core of its own, rather than sleeping.
	public bool Isolated { get; init; }

	//The enums the definition declares, which a field names as <node>.<Enum>, as motor.drive_State.
	public List<EnumType> Enums { get; } = new();

	//Each physical node of a node, or each task beside one of its host's.
	public List<Node> Instances { get; } = new();

	public EnumType FindEnum(string name) => Enums.FirstOrDefault(i => i.Name == name);

	public override string ToString() => Name;
}

//A physical node, or with Host set a task beside one: what runs a dispatch on fields of its own.
public sealed class Node
{
	//A physical node's name, as fc1, and a task's with its host's, as fc1.fc_ctrl.
	public string Name { get; init; }

	//A cycle, in nanoseconds.
	public long Period { get; init; }

	public Location Location { get; init; }

	//The node the physical node is one of, or the task this is.
	public NodeDefinition Definition { get; init; }

	//The physical node a task runs beside, or null for a physical node.
	public Node Host { get; init; }

	//The folder the node's generated files go in: its name, and a task's its task's name in its host's, as fc1/fc_ctrl.
	public string Path => Host == null ? Name : $"{Host.Name}/{Definition.Name}";

	//What another node's entries call it, and a share's service names it by: a physical node its own name, a task its file's, as fc_ctrl.
	public string Callsign => Host == null ? Name : Definition.Name;

	//A physical node's place in name order, which a transport addresses it by.
	public int Index { get; set; }

	//The calc instances the node runs, in its dispatch's order.
	public List<CalcUse> Calcs { get; } = new();

	public List<Machine> Machines { get; } = new();

	//The messages the node sends and takes where its dispatch lists them.
	public List<MessageStep> MessageSteps { get; } = new();

	//The calc instances, machines and message steps the node runs each cycle, in the order its dispatch lists them.
	public IEnumerable<IStep> Dispatch => Calcs.Cast<IStep>().Concat(Machines).Concat(MessageSteps).OrderBy(i => i.Order);

	//Where in its cycle the node takes a message, or -1 for one it does not take.
	public int TakeOrder(Message message) => MessageSteps.FirstOrDefault(i => !i.Sends && i.Message == message)?.Order ?? -1;

	//The fields the node's calc instances write.
	public List<Field> Own { get; } = new();

	//The fields generated code writes: commands, machines' fields, copies of what peers send, and receipts.
	public List<Field> Inputs { get; } = new();

	public IEnumerable<Field> Fields => Own.Concat(Inputs);

	public Field Find(string name) => Fields.FirstOrDefault(i => i.Name == name);

	//The commands the node takes, each a field of its inputs.
	public List<Field> Commands { get; } = new();

	//The commands block the node takes, or null when it takes none.
	public CommandBlock CommandBlock { get; set; }

	//The service the operator sends the node's commands on, or null when it takes none.
	public Service CommandService { get; set; }

	//Where the node counts the commands it takes in: valid and invalid.
	public const string CommandReceipt = "rx.commands";

	//Where a physical node counts the frames nothing in the model sends, and the view of its own its receiver counts them through.
	public const string Rejected = "rx.rejected";
	public const string ReceiverView = "Receiver_out";

	//Where a physical node keeps its cycle figures, which the runtime writes as each cycle runs: the time the cycle runs at, its wakeup quantized to the period, the periods skipped since the first, and the longest a cycle has taken from its wakeup; and the view of its own the runtime writes them through.
	public const string CycleGroup = "cycle";
	public static readonly IReadOnlyList<Slot> CycleFigures = new[] { new Slot("cycle.control_time", DataType.I64), new Slot("cycle.skipped_cycles", DataType.U32), new Slot("cycle.max_cycle_time", DataType.I64) };
	public const string CycleView = "Cycle_out";

	//The frames the node sends and the ones it receives.
	public List<Message> Sends { get; } = new();

	public List<Message> Receives { get; } = new();

	//The tasks running beside a physical node, each sharing with it through triple buffers.
	public List<Node> Tasks { get; } = new();

	//The shares the node puts in a triple buffer for its host or one of its tasks.
	public List<Message> Publishes { get; } = new();

	//The shares the node takes from a triple buffer its host or one of its tasks fills.
	public List<Message> Takes { get; } = new();

	//Every service carrying a frame for the node, in the model's order, which it listens on.
	public List<Service> Listens { get; } = new();

	//Every service the node puts a frame on, in the model's order, which it sends on.
	public List<Service> SendsOn { get; } = new();

	//What the node does with a frame on each service it listens on, in Listens' order.
	public List<Handler> Handlers { get; } = new();

	//Every view the node binds to its fields, through which everything generated for it reads and writes them, in the order a language declares them.
	public List<View> Views { get; } = new();

	//The fields the operator may override, each written right after its writer's step.
	public List<Field> Overrides { get; } = new();

	//The steps writing a field the operator may override, in the dispatch's order, each with those fields.
	public IEnumerable<IGrouping<IStep, Field>> Overridden => Overrides.GroupBy(i => i.Step).OrderBy(i => i.Key.Order);

	//The view a step's overrides are written through.
	public static string OverrideView(IStep step) => $"{step.Name}_override";

	public override string ToString() => Name;
}

//What a physical node does with a frame on one service it listens on: takes its own commands and the messages it receives, and leaves the messages that go to no node of the model or to another.
public sealed class Handler
{
	public Service Service { get; init; }

	//Whether any node's commands come on the service, so a command there addressed to another node is left.
	public bool CarriesCommands { get; init; }

	//Whether the node takes its own commands on the service.
	public bool TakesCommands { get; init; }

	//The messages the node receives on the service.
	public List<Message> Taken { get; } = new();

	//The messages the model sends other nodes on the service, the node's own among them, which the node leaves.
	public List<Message> Left { get; } = new();
}

//What a calc's port declares: a param its instances set, a port each wires to a field it reads or writes, or a value it keeps.
public enum PortRole
{
	Param,
	Input,
	Output,
	State
}

//One port of a calc: its role, its local name and type, and its default or, for an output, the param that sets it.
public sealed class Port
{
	public PortRole Role { get; init; }

	public string Name { get; init; }

	public DataType Type { get; init; }

	//The starting value, or null for an input, a param its instances must set, or an output a param sets.
	public Value Default { get; init; }

	//The param whose value an output starts at, set by each instance.
	public string Param { get; init; }

	//Whether an input reads a field written later in the cycle, so it holds last cycle's value.
	public bool Prev { get; init; }

	public Location Location { get; init; }

	//The port as a slot of a view or record, at its default.
	public Slot Slot => new(Name, Type, Default ?? Value.Default(Type));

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

	//Every node's instances of the calc.
	public List<CalcUse> Uses { get; } = new();

	public IEnumerable<Port> Ports => Params.Concat(Inputs).Concat(Outputs).Concat(State);

	//The sets of params the model's instances give, each once however many instances share it, in the instances' order: what a language that compiles a calc per set instantiates.
	public IEnumerable<CalcUse> DistinctParams()
	{
		HashSet<string> seen = new();
		return Uses.Where(i => seen.Add(i.ParamsKey)).ToList();
	}

	public override string ToString() => Name;
}

//What a view's slot is bound to: a node's field, a member of it or one element of either, at the line that wired it; or, with no field, a constant of the type given.
public sealed record Wire(Field Field, string Member, IReadOnlyList<int> Indices, Location Location, Value Constant = null, DataType Of = null)
{
	//A whole field, as generated code reaches one.
	public Wire(Field field)
		: this(field, null, Array.Empty<int>(), field.Location)
	{
	}

	//A constant in place of a field, as a bind gives an input.
	public static Wire Fixed(Value value, DataType type, Location location) => new(null, null, Array.Empty<int>(), location, value, type);

	public bool IsConstant => Field == null;

	//The field, and the member of it when the wire reads one, as a line names it.
	public string Path => Member == null ? Field.Name : $"{Field.Name}.{Member}";

	//The type the wire reads: the field's, its member's, and an element's when it gives indices; a constant's own.
	public DataType Type
	{
		get
		{
			if (Field == null)
				return Of;
			DataType type = Field.Type;
			foreach (string part in Member?.Split('.') ?? Array.Empty<string>())
				type = type.Struct.Members.First(i => i.Name == part).Type;
			return Indices.Count == 0 ? type : type.Element;
		}
	}

	//What the wire holds while its field is at its default: the member's slice of the field's default; a constant itself.
	public Value Default => Field == null ? Constant : Value.Part(Field.Type, Field.Default, Member);

	//The wire reaching one member deeper.
	public Wire Into(string member) => this with { Member = Member == null ? member : $"{Member}.{member}" };
}

//A calc instance, machine or message step, which its node runs where its dispatch lists it.
public interface IStep
{
	string Name { get; }

	//Its place in its node's dispatch.
	int Order { get; }
}

//A message a node sends or takes where its dispatch lists it: sent from its fields on the cycles it is due, or the newest of what came taken into its copies.
public sealed class MessageStep : IStep
{
	public Message Message { get; init; }

	//Whether the step sends the message, rather than takes it.
	public bool Sends { get; init; }

	//The way a step sending it sends it: to the one node it names, or a telemetry's to none.
	public Route Route { get; init; }

	public string Name => Message.Name;

	public int Order { get; init; }

	//The step's line in its node's file.
	public Location Location { get; init; }
}

//A node's instance of a calc: its name, where it runs in the node's cycle, its params' values, the fields its ports are wired to and the flag that gates it.
public sealed class CalcUse : IStep
{
	//The instance's name, which its run function, its memory and its phase flag take.
	public string Name { get; init; }

	public Calc Calc { get; init; }

	public Node Node { get; init; }

	public Location Location { get; init; }

	public int Order { get; init; }

	//Each param's value, in the calc's order.
	public List<Value> Params { get; } = new();

	//What each input reads, in the calc's order: one wire, or one per field a list input reads.
	public List<IReadOnlyList<Wire>> Inputs { get; } = new();

	//The node's field each output writes, in the calc's order.
	public List<Field> Outputs { get; } = new();

	//The machine whose phases gate the instance, or null when it runs every cycle.
	public Machine Gate { get; set; }

	//The flag the instance runs while, which its gate's phases set.
	public Field Flag { get; set; }

	//What tells two instances' params apart where a calc compiles per set: each scalar as its type holds it, so two that round to one f32 are one.
	public string ParamsKey => string.Join("|", Calc.Params.SelectMany((p, i) => p.Type.Leaves().Zip(Params[i].Elements, (leaf, value) =>
		leaf.Type.Primitive == Primitive.F32 && leaf.Type.Enum == null
			? ((float)(double)value).ToString("R", System.Globalization.CultureInfo.InvariantCulture)
			: Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))));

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
public sealed record Device(string Name, DataType Type, Location Location);

//A device as a message's views reach it, at its offset in the frame: whole, or one member of a struct that has a name beside its members, which no one reference could hold; a bool at the offset of the frame's bools and its bit among them.
public sealed record Part(string Name, DataType Type, int Device, string Member, int Offset, int Bit = -1);

//A telemetry or share as its file defines it: its devices and period, which fix its frame's schema whatever node sends it.
public sealed class MessageDefinition
{
	//The group of a message's Outputs holding the receipt a receiver counts it in by, which no device may start with.
	public const string Receipt = "Receipt";

	//The receipt's members: one more received, when it arrived and when it was sent, and whether the one due by this cycle came.
	public static readonly IReadOnlyList<(string Name, DataType Type)> ReceiptMembers = new[] { ("count", DataType.U32), ("time", DataType.I64), ("stamp", DataType.I64), ("connected", DataType.Bool) };

	public string Name { get; init; }

	public bool Telemetry { get; init; }

	public List<Device> Devices { get; } = new();

	//The time between sends, in nanoseconds.
	public long Period { get; init; }

	//How far into each period it goes, in nanoseconds.
	public long Phase { get; init; }

	//Whether it is a share between a node and one of its tasks, which goes through a triple buffer in the node's memory, as the nodes' entries say.
	public bool Link { get; set; }

	//The sender's bool fields it goes only while all are true, by name, which each sender resolves.
	public IReadOnlyList<string> Gates { get; init; }

	//The service a telemetry goes on, by name, or null for a share, which goes to each receiver on the service named for its sender and that receiver.
	public string Service { get; init; }

	//The link a share goes over when not the usual one, as radio, which ends the name of each service it goes on, or null.
	public string LinkName { get; init; }

	public Location Location { get; init; }

	public string Schema { get; set; }

	public byte[] Hash { get; set; }

	public byte[] Stream { get; set; }

	public int Fragments => Stream.Length / Frame.FragmentSize;

	//The bools it carries, after every other device, which its frame packs eight to a byte.
	public int Bools => Devices.Count(i => i.Type.IsBool);

	public int PayloadSize => Devices.Where(i => !i.Type.IsBool).Sum(i => i.Type.Size) + (Bools + 7) / 8;

	public int FrameSize => Frame.HeaderSize + PayloadSize;

	//Where each device starts in the frame, in bytes, the first right after the header and each after the one before it, with no padding; a bool where the bools start, after the rest, and its bit among them, the first the low bit of the first byte.
	public IReadOnlyList<(int Offset, int Bit)> Offsets
	{
		get
		{
			List<(int, int)> offsets = new();
			int at = Frame.HeaderSize, bit = 0;
			foreach (Device device in Devices)
			{
				if (device.Type.IsBool)
				{
					offsets.Add((at, bit++));
					continue;
				}
				offsets.Add((at, -1));
				at += device.Type.Size;
			}
			return offsets;
		}
	}

	//The parts of the devices a view reaches, a sender's view holding its gates beside them as well: a struct device with a name beside its members goes a member at a time.
	public List<Part> Parts(bool send)
	{
		List<string> names = Devices.Select(i => i.Name).Concat(send ? Gates : Array.Empty<string>()).ToList();
		IReadOnlyList<(int Offset, int Bit)> offsets = Offsets;
		List<Part> parts = new();
		for (int k = 0; k < Devices.Count; k++)
		{
			Device device = Devices[k];
			int offset = offsets[k].Offset;
			if (device.Type.IsArray || device.Type.Struct == null || !names.Any(i => i.StartsWith(device.Name + ".", StringComparison.Ordinal)))
			{
				parts.Add(new Part(device.Name, device.Type, k, null, offset, offsets[k].Bit));
				continue;
			}
			foreach (StructMember member in device.Type.Struct.Members)
			{
				parts.Add(new Part($"{device.Name}.{member.Name}", member.Type, k, member.Name, offset));
				offset += member.Type.Size;
			}
		}
		return parts;
	}

	//The gates a sender's view holds apart from the parts, those no part already reaches.
	public List<string> GatesBeside(IReadOnlyList<Part> parts) => Gates.Where(i => parts.All(j => j.Name != i)).Distinct().ToList();

	//What a sender's view holds: each part, then each gate apart from them.
	public List<Slot> SendSlots()
	{
		List<Part> parts = Parts(true);
		return parts.Select(i => new Slot(i.Name, i.Type)).Concat(GatesBeside(parts).Select(i => new Slot(i, DataType.Bool))).ToList();
	}

	//What a receiver's view holds: each part, then the receipt.
	public List<Slot> TakeSlots() =>
		Parts(false).Select(i => new Slot(i.Name, i.Type)).Concat(ReceiptMembers.Select(i => new Slot($"{Receipt}.{i.Name}", i.Type))).ToList();

	//The devices as the slots of a record, each at its type's default.
	public List<Slot> PayloadSlots() => Devices.Select(i => new Slot(i.Name, i.Type)).ToList();

	public override string ToString() => Name;
}

//A telemetry or share as one node sends it: a frame of the sender's fields, sent to its receivers on a schedule, or put in a triple buffer for its one reader.
public sealed class Message
{
	public MessageDefinition Definition { get; init; }

	public string Name => Definition.Name;

	public Node Sender { get; init; }

	//Where it goes and on what: a share to each node its sender's share_tx steps name, each on the service named for the two; a telemetry to no node, on its file's service.
	public List<Route> Routes { get; init; } = new();

	public IReadOnlyList<Node> Receivers => Routes.Where(i => i.Receiver != null).Select(i => i.Receiver).ToList();

	//The service it goes to a receiver on.
	public Service ServiceTo(Node receiver) => Routes.First(i => i.Receiver == receiver).Service;

	//The time between sends, in nanoseconds, a whole number of the sender's cycles.
	public long Period => Definition.Period;

	public bool Telemetry => Definition.Telemetry;

	//Whether it goes between a node and one of its tasks through a triple buffer in the node's memory, which its shared-memory service names.
	public bool Link => Definition.Link;

	public Location Location => Definition.Location;

	//The sender's cycles per send.
	public long Divider => Period / Sender.Period;

	//The cycle within each period it goes on, its phase in the sender's cycles.
	public long Slot => Definition.Phase / Sender.Period;

	//The sender's bool fields it goes only while all are true.
	public List<Wire> Gates { get; set; } = new();

	//The sender's field, or member of one, each device is, in the definition's order.
	public List<Wire> Fields { get; set; } = new();

	public string Schema => Definition.Schema;

	public byte[] Hash => Definition.Hash;

	public int Fragments => Definition.Fragments;

	public int FrameSize => Definition.FrameSize;

	public string FullName => $"{Sender.Name}.{Name}";

	//What a receiver calls the sender: a physical node by its own name, a task as the entries name it, as fc_ctrl.
	public string From => Sender.Callsign;

	//Where each receiver counts it in: one more received, when it arrived and when it was sent, and whether the one due by this cycle came.
	public string Receipt => $"rx.{From}.{Name}";

	//The views a node sends it from and takes it into, as they are named among the node's.
	public string SendView => $"{Name}_in";

	public string TakeView => $"{From}_{Name}_out";

	public override string ToString() => FullName;
}

//One way a message goes: to a node, or to none for a telemetry, on a service.
public sealed record Route(Node Receiver, Service Service);

//A command a commands block defines: its name and type, the value it starts at, and the CRC-32 of its name, which a command frame carries in its place.
public sealed record Command(string Name, DataType Type, Value Default, uint Hash, Location Location)
{
	//The command's name with each dot an underscore, which names its tag.
	public string Flat => Name.Replace('.', '_');
}

//A commands block as its file defines it: the service the operator sends them on, by name, and each command.
public sealed class CommandBlock
{
	//The receipt's members: how many commands a node took, and how many it refused.
	public static readonly IReadOnlyList<string> ReceiptMembers = new[] { "valid", "invalid" };

	public string Name { get; init; }

	public string Service { get; init; }

	public Location Location { get; init; }

	public List<Command> Commands { get; } = new();

	//The view a node takes the block into, as it is named among the node's.
	public string TakeView => $"{Name}_out";

	//What that view holds: each command, then the receipt counting each in, valid or not.
	public List<Slot> Slots() =>
		Commands.Select(i => new Slot(i.Name, i.Type)).Concat(ReceiptMembers.Select(i => new Slot($"{MessageDefinition.Receipt}.{i}", DataType.U32))).ToList();

	public override string ToString() => Name;
}

//One comparison a trigger needs to hold: a field, or a member of one, against a value of its type.
public sealed record Condition(Field Field, string Member, DataType Type, string Op, object Threshold, Location Location)
{
	//The field, and the member of it when the condition reads one, as the trigger names it.
	public string Path => Member == null ? Field.Name : $"{Field.Name}.{Member}";
}

//What raises a command: its conditions all holding, or none listed.
public sealed record Trigger(string Name, string Command, IReadOnlyList<Condition> Conditions, Location Location);

//A command a state acts on and the state it moves to.
public sealed record Transition(string Command, string Target, Location Location);

//A write to an output, or with Timeout set a command raised, on a tick after a state's entry.
public sealed record Event(int Tick, Field Output, Value Value, string Timeout, Location Location);

//A phase and what a state in it enables: calc instances, each run only then, or flags a calc reads.
public sealed record Phase(string Name, IReadOnlyList<string> Blocks, Location Location);

//One state of a machine.
public sealed class MachineState
{
	public string Name { get; init; }

	public string Phase { get; init; }

	public Location Location { get; init; }

	public List<Transition> Transitions { get; } = new();

	public List<Event> Events { get; } = new();
}

//A state machine on a node: its enums, the fields it writes, and its triggers, states and phases.
public sealed class Machine : IStep
{
	public string Name { get; init; }

	public Node Node { get; init; }

	public int Order { get; init; }

	public bool Trace { get; init; }

	public Location Location { get; init; }

	//Its states, its commands, NoCmd first, and with phases its phases, None first, which every physical node of its node shares.
	public EnumType States { get; init; }

	public EnumType Commands { get; init; }

	public EnumType Phases { get; init; }

	public Field CurrentState { get; set; }

	//The state the last transition left, the initial state until one is taken.
	public Field PreviousState { get; set; }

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
	public IReadOnlyList<string> Running(MachineState state) => PhaseList.FirstOrDefault(i => i.Name == state.Phase)?.Blocks ?? Array.Empty<string>();

	//An output's name in the machine's file, its field's past the machine's name, the field it writes in place of one the operator may override named as that one.
	public string OwnName(Field output) => (output.Overridden ?? output).Name[(Name.Length + 1)..];

	//What the machine reads, by the names its triggers give: each field a condition compares, once.
	public List<Condition> Reads() => Triggers.SelectMany(i => i.Conditions).GroupBy(i => i.Path).Select(i => i.First()).ToList();

	//What the machine writes, by its own names: its state, the one it left, its pending command, its tick and when its state began, its phase and each block's flag, then each output.
	public List<(string Name, Field Field)> Writes()
	{
		List<(string, Field)> writes = new() { ("current_state", CurrentState), ("previous_state", PreviousState), ("pending", Pending), ("tick", Tick), ("state_entry_time", StateEntryTime) };
		if (Phases != null)
			writes.Add(("current_phase", CurrentPhase));
		writes.AddRange(Blocks.Select(i => ($"enabled.{i.Block}", i.Flag)));
		writes.AddRange(Outputs.Select(i => (OwnName(i), i)));
		return writes;
	}

	//The views a node runs it on, as they are named among the node's.
	public string ReadView => $"{Name}_in";

	public string WriteView => $"{Name}_out";
}

//One name a view or record gives a value, the type it has there and, in a record, the value it starts at.
public sealed record Slot(string Name, DataType Type, Value Default = null);

//Whether a view reads its fields or writes them.
public enum ViewRole
{
	Inputs,
	Outputs
}

//One view a node binds once to its fields: a calc instance's inputs or outputs, a machine's, a message's as it sends or takes it, its commands', or its own receiver's; each slot bound to a wire, a list input's to one per field it names.
public sealed class View
{
	//The view's name among the node's, as PitchPid_in or fc1_fc_to_pyro_out.
	public string Name { get; init; }

	public ViewRole Role { get; init; }

	//What the view is of, one of these, or none for the node's own receiver or cycle figures.
	public CalcUse Use { get; init; }

	public Message Message { get; init; }

	public Machine Machine { get; init; }

	public CommandBlock Commands { get; init; }

	//The step whose fields the operator may override, which the view writes each of.
	public IStep Override { get; init; }

	public IReadOnlyList<Slot> Slots { get; init; }

	//What each slot is bound to, in the slots' order.
	public IReadOnlyList<IReadOnlyList<Wire>> Wires { get; init; }
}

//A constant the model declares, which holds no value here since every value naming it is already evaluated.
public sealed record Constant(string Name, Location Location);

//A resolved model: its nodes in name order and every message between them.
public sealed class Model
{
	public string Namespace { get; init; }

	public List<Service> Services { get; } = new();

	//The constants the model declares, each once.
	public List<Constant> Constants { get; } = new();

	//Every physical node, in name order.
	public List<Node> Nodes { get; } = new();

	//Every node's and task's definition.
	public List<NodeDefinition> Definitions { get; } = new();

	//The vehicle the manifest lists, or null for a model without one, which has no physical nodes.
	public Vehicle Vehicle { get; set; }

	//The enums the model declares, which belong to no node.
	public List<EnumType> Enums { get; } = new();

	//The typedefs the model declares, each after any it names.
	public List<Typedef> Typedefs { get; } = new();

	//The structs the model declares, each after any its members name.
	public List<StructType> Structs { get; } = new();

	public List<Calc> Calcs { get; } = new();

	//Every frame a node sends, as that node sends it.
	public List<Message> Messages { get; } = new();

	//Every share between a node and one of its tasks, each through a triple buffer.
	public List<Message> Links { get; } = new();

	//Whether what each message carries settled, which it does not when messages forward one another's fields in a loop.
	public bool Settled { get; set; } = true;

	//Every task running beside a physical node, in the nodes' order.
	public IEnumerable<Node> Tasks => Nodes.SelectMany(i => i.Tasks);

	//Every physical node, then every task, each running calcs and machines of its own.
	public IEnumerable<Node> Runners => Nodes.Concat(Tasks);

	//Every telemetry and share as its file defines it, which each node listing it sends as a message of its own.
	public List<MessageDefinition> MessageDefinitions { get; } = new();

	//Every commands block as its file defines it, which each node listing it takes.
	public List<CommandBlock> CommandBlocks { get; } = new();

	public IEnumerable<Machine> Machines => Runners.SelectMany(i => i.Machines);

	//Every enum there is: the model's, then each definition's.
	public IEnumerable<EnumType> AllEnums => Enums.Concat(Definitions.SelectMany(i => i.Enums));

	public Node Find(string name) => Nodes.FirstOrDefault(i => i.Name == name);

	public EnumType FindEnum(string name) => Enums.FirstOrDefault(i => i.Name == name);

	public Typedef FindTypedef(string name) => Typedefs.FirstOrDefault(i => i.Name == name);

	public StructType FindStruct(string name) => Structs.FirstOrDefault(i => i.Name == name);
}
