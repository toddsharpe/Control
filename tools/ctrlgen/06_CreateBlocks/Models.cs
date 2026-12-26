using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.CreateBlocks
{
	/*
	 * Messages.
	 */
	public record Device(string Name, E.DataType Type, int Offset, P.Source At);

	public record Message(string Name, bool Telemetry, long Period, long Phase, long SamplePeriod, int Samples, List<Device> Devices, string Schema, byte[] Hash, byte[] Stream, int Size, E.Service Service, List<P.Text> Gates, string File, P.Source At)
	{
		public const string Rejected = "rx_rejected";

		public static readonly (string Local, E.DataType Type)[] Health =
		[
			("rx_count", E.DataType.U32),
			("rx_time", E.DataType.I64),
			("rx_stamp", E.DataType.I64),
			("rx_node_id", NodeId.Type),
			("rx_connected", E.DataType.Bool)
		];

		public bool Local => !Telemetry && Service != null && Service.Local;

		public bool Multi => SamplePeriod > 0;

		public long Batch => Multi ? Period / SamplePeriod : 1;

		public long Frames => Multi ? Batch / Samples + (Batch % Samples > 0 ? 1 : 0) : 1;

		public BigInteger Bytes => Multi ? (BigInteger)Frames * Frame.HeaderSize + (BigInteger)Batch * (Size - Frame.HeaderSize) : Size;

		public double Bits => (double)Bytes * 8.0 * 1e9 / Period;

		public IEnumerable<int> Burst => [Multi ? Frame.HeaderSize + Samples * (Size - Frame.HeaderSize) : Size];

		public int Fragments => Stream.Length / Frame.FragmentSize;

		public IEnumerable<(string Local, E.DataType Type)> Sent()
		{
			yield return (Phases.BuildModel.TimePort, E.DataType.I64);
			foreach (Device device in Devices)
				yield return (device.Name, device.Type);
			foreach (string gate in Gates.Select(i => i.Value).Distinct().Where(i => !Devices.Any(j => j.Name == i)))
				yield return (gate, E.DataType.Bool);
		}

		public IEnumerable<(string Local, E.DataType Type)> Taken()
		{
			foreach (Device device in Devices)
				yield return (device.Name, device.Type);
			foreach ((string Local, E.DataType Type) health in Health)
				yield return health;
			yield return (Rejected, E.DataType.U32);
		}
	}

	/*
	 * Senders.
	 */
	public static class NodeId
	{
		public const string Local = "node_id";

		public static E.DataType Type => E.DataType.Of(E.Primitive.U16);
	}

	/*
	 * Blocks.
	 */
	public record Port(string Local, string Field, E.DataType Type, List<Port> Companions, P.Source At);
	public record Command(string Field, E.DataType Type, ulong Hash, P.Source At);
	public record CommandsBlock(string Name, E.Service Service, List<Command> Commands, List<Port> Outputs, E.CommandSet Set)
	{
		public static readonly string[] Counts = ["rx_valid", "rx_invalid", "rx_rejected"];

		public static readonly (string Local, E.DataType Type)[] Kept = [.. Counts.Select(i => (i, E.DataType.U32)), (NodeId.Local, NodeId.Type)];

		public static int At(List<Block> blocks) => Enumerable.Range(0, blocks.Count).Single(i => blocks[i] is CommandsBlock);
	}
	public record ReceiveBlock(string Name, string Peer, Message Message, E.Service Service, List<Port> Outputs, P.Source At);
	public record MachineBlock(string Name, E.Machine Machine, List<Port> Outputs)
	{
		public static readonly int Own = E.Machine.Kept.Length;
	}
	public record DefinedBlock(string Name, E.BlockInstance Instance, List<Port> Outputs, List<string> Gates);
	public record MuxBlock(string Name, string Field, E.DataType Type, E.BlockDefinition Definition);
	public record SendBlock(string Name, string Peer, Message Message, E.Service Service, List<Port> Outputs, P.Source At);
	public record AlarmsBlock(string Name, E.AlarmsBlock Alarms, List<Port> Outputs, bool Commanded);
	public union Block(CommandsBlock, ReceiveBlock, MachineBlock, DefinedBlock, MuxBlock, SendBlock, AlarmsBlock);

	/*
	 * Node.
	 */
	public record Node(string Name, string Kind, string Host, long Period, E.BlockDefinition Mux, List<Block> Blocks, List<Node> Tasks, string File, P.Source At);

	/*
	 * Vehicle.
	 */
	public record Vehicle(string Name, List<E.Service> Services, List<E.Constant> Constants, List<G.EnumType> Enums, List<E.Typedef> Typedefs, List<E.BlockDefinition> Definitions, List<Message> Messages, List<E.AlarmSet> Alarms, List<E.Machine> Machines, List<E.CommandSet> CommandSets, List<Node> Nodes);
}
