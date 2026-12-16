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
	public record Device(string Name, E.DataType Type, int Offset, int Bit, P.Source At);

	public record Part(List<Device> Devices, int Size);

	public record Message(string Name, bool Telemetry, long Period, long Phase, long SamplePeriod, int Samples, List<Part> Parts, string Schema, byte[] Hash, byte[] Stream, int Size, E.Service Service, List<P.Text> Gates, string File, P.Source At)
	{
		public const string Rejected = "Rejected";

		public static readonly (string Local, E.DataType Type)[] Receipt =
		[
			("Receipt.count", E.DataType.U32),
			("Receipt.time", E.DataType.I64),
			("Receipt.stamp", E.DataType.I64),
			("Receipt.connected", E.DataType.Bool)
		];

		public bool Shared => !Telemetry && Service != null && Service.Shared;

		public bool Multi => SamplePeriod > 0;

		public long Batch => Multi ? Period / SamplePeriod : 1;

		public long Frames => Multi ? Batch / Samples + (Batch % Samples > 0 ? 1 : 0) : Parts.Count;

		public BigInteger Bytes => Multi ? (BigInteger)Frames * Frame.HeaderSize + (BigInteger)Batch * (Size - Frame.HeaderSize) : Parts.Sum(i => i.Size);

		public double Bits => (double)Bytes * 8.0 * 1e9 / Period;

		public IEnumerable<int> Burst => Multi ? [Frame.HeaderSize + Samples * (Size - Frame.HeaderSize)] : Parts.Select(i => i.Size);

		public int Fragments => Stream.Length / Frame.FragmentSize;

		public IEnumerable<Device> Devices => Parts.SelectMany(i => i.Devices);

		public IEnumerable<(string Local, E.DataType Type)> Sent()
		{
			if (!Devices.Any(i => i.Name == Phases.BuildModel.CycleTime))
				yield return (Phases.BuildModel.CycleTime, E.DataType.I64);
			foreach (Device device in Devices)
				yield return (device.Name, device.Type);
			foreach (string gate in Gates.Select(i => i.Value).Distinct().Where(i => i != Phases.BuildModel.CycleTime && !Devices.Any(j => j.Name == i)))
				yield return (gate, E.DataType.Bool);
		}

		public IEnumerable<(string Local, E.DataType Type)> Taken(bool shared)
		{
			foreach (Device device in Devices)
				yield return (device.Name, device.Type);
			foreach ((string Local, E.DataType Type) receipt in Receipt)
				yield return receipt;
			if (!shared)
				yield return (Rejected, E.DataType.U32);
		}
	}

	/*
	 * Blocks.
	 */
	public record Port(string Local, string Field, E.DataType Type, List<Port> Companions, P.Source At);
	public record Command(string Field, E.DataType Type, ulong Hash, P.Source At);
	public record CommandsBlock(string Name, E.Service Service, List<Command> Commands, List<Port> Outputs)
	{
		public static readonly string[] Counts = ["rx_valid", "rx_invalid", "rx_rejected"];

		public static int At(List<Block> blocks) => Enumerable.Range(0, blocks.Count).Single(i => blocks[i] is CommandsBlock);
	}
	public record ReceiveBlock(string Name, string Peer, Message Message, E.Service Service, List<Port> Outputs, P.Source At);
	public record MachineBlock(string Name, E.Machine Machine, List<Port> Outputs)
	{
		public const int Own = 5;
	}
	public record DefinedBlock(string Name, E.BlockInstance Instance, List<Port> Outputs, List<string> Gates);
	public record MuxBlock(string Name, string Field, E.DataType Type, E.BlockDefinition Definition);
	public record SendBlock(string Name, string Peer, Message Message, E.Service Service, P.Source At);
	public record AlarmValue(string Input, string Output, string Field, E.DataType Type, E.Untyped Value, P.Source At);
	public record AlarmsBlock(string Name, E.AlarmSet Alarms, List<Port> Outputs, bool Commanded, List<AlarmValue> Values);
	public record ConsoleBlock(string Name, E.Service Service, int Max, List<Port> Outputs, P.Source At);
	public union Block(CommandsBlock, ReceiveBlock, MachineBlock, DefinedBlock, MuxBlock, SendBlock, AlarmsBlock, ConsoleBlock);

	/*
	 * Node.
	 */
	public record Node(string Name, string Kind, string Host, long Period, E.BlockDefinition Mux, List<Block> Blocks, List<Node> Tasks, string File, P.Source At);

	/*
	 * Vehicle.
	 */
	public record Vehicle(string Name, List<E.Service> Services, List<E.Constant> Constants, List<G.EnumType> Enums, List<E.Typedef> Typedefs, List<E.BlockDefinition> Definitions, List<Message> Messages, List<Node> Nodes);
}
