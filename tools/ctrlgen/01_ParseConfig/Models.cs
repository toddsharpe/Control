using System.Collections.Generic;

namespace ctrlgen.ParseConfig
{
	/*
	 * Values.
	 */
	public record Source(string File, int Line);
	public record Text(string Value, Source At);
	public record Value(Text Scalar, List<Value> Items, Source At);
	public record Bind(Text Local, Value Value);

	/*
	 * Vehicle Manifest.
	 */
	public record Override(Text Instance, List<Bind> Binds);
	public record Entry(Text Node, Text Name, List<Override> Overrides, Steps Steps, Source At);
	public record Vehicle(Text Name, List<Entry> Nodes, List<Text> Imports, Source At);

	/*
	 * Node.
	 */
	public record TypeArg(Text Name, Text Type);
	public record DefinedBlock(Text Definition, Text Name, List<TypeArg> Types, List<Bind> Binds, Source At);
	public record MachineBlock(Text Machine, Source At);
	public record ShareRx(Text Node, Text Share, Source At);
	public record ShareTx(Text Node, Text Share, Source At);
	public record TelemetryBlock(Text Telemetry, Source At);
	public record CommandsBlock(Text Commands, Source At);
	public record AlarmsBlock(Text Alarms, Source At);
	public record ConsoleBlock(Text Service, Source At);
	public union Block(DefinedBlock, MachineBlock, ShareRx, ShareTx, TelemetryBlock, CommandsBlock, AlarmsBlock, ConsoleBlock);
	public record Steps(List<Block> ShareRx, List<Block> Dispatch, List<Block> ShareTx, List<Block> Telemetry)
	{
		public List<Block> All(Steps added = null) => [.. ShareRx, .. added?.ShareRx ?? [], .. Dispatch, .. added?.Dispatch ?? [], .. ShareTx, .. added?.ShareTx ?? [], .. Telemetry, .. added?.Telemetry ?? []];
	}
	public record Node(Text Name, Text Period, Text Spin, Text Commands, List<Text> Tasks, List<Enumeration> Enums, Steps Steps, List<Text> Imports, Source At);

	/*
	 * Task.
	 */
	public record NodeTask(Text Name, Text Period, List<Enumeration> Enums, Steps Steps, List<Text> Imports, Source At);

	/*
	 * Services.
	 */
	public record Service(Text Name, Text Address, Text Port, Text Max, Text Shared, Text Limit, Source At);
	public record ServicesFile(List<Service> Services, List<Text> Imports, Source At);

	/*
	 * Constants.
	 */
	public record Constant(Text Name, Text Value);
	public record ConstantsFile(List<Constant> Constants, List<Text> Imports, Source At);

	/*
	 * Types.
	 */
	public record Typedef(Text Name, Text Type);
	public record TypesFile(List<Typedef> Types, List<Text> Imports, Source At);

	/*
	 * Enum.
	 */
	public record Enumeration(Text Name, List<Text> Members, List<Text> Imports, Source At);

	/*
	 * Fields.
	 */
	public record Field(Text Name, Text Type, Source At);
	public record Param(Text Name, Text Type, Value Default, Source At);
	public record Input(Text Name, Text Type, Text Prev, Source At);

	/*
	 * Device List.
	 */
	public record Device(Text Name, Text Type, Source At);
	public record DeviceInclude(Text List, Source At);
	public union DeviceItem(Device, DeviceInclude);
	public record DeviceList(Text Name, List<DeviceItem> Devices, List<Text> Imports, Source At);

	/*
	 * Telemetry and Share.
	 */
	public record Telemetry(Text Name, Text Period, Text SamplePeriod, Text Phase, Text Service, Text PackBools, List<Text> Gates, List<DeviceItem> Devices, List<Text> Imports, Source At);
	public record Share(Text Name, Text Period, Text Phase, Text Link, Text PackBools, List<Text> Gates, List<DeviceItem> Devices, List<Text> Imports, Source At);

	/*
	 * Commands.
	 */
	public record CommandSet(Text Name, Text Service, List<Field> Commands, List<Text> Imports, Source At);

	/*
	 * State Machine.
	 */
	public record AlarmCondition(Value Value1, Text Op, Value Value2, Text Persistence, Source At);
	public record Alarm(Text Name, List<AlarmCondition> WhenAll, List<AlarmCondition> When1, Source At);
	public record AlarmSet(Text Name, List<Alarm> Alarms, List<Text> Imports, Source At);
	public record Trigger(Text Name, Text Command, List<Text> WhenAll, List<Text> When1, Source At);
	public record Transition(Text Command, Text State);
	public record Set(Text Output, Value Value);
	public record SequenceEntry(Text Time, List<Set> Sets, Text Timeout, Source At);
	public record State(Text Name, Text Phase, List<Transition> Transitions, List<SequenceEntry> Sequence, Source At);
	public record Phase(Text Name, List<Text> Blocks);
	public record Machine(Text Name, Text Trace, List<Field> Outputs, List<Trigger> Triggers, List<State> States, List<Phase> Phases, List<Text> Imports, Source At);

	/*
	 * Block definition.
	 */
	public record BlockDefinition(Text Name, List<Text> Types, List<Param> Params, List<Input> Inputs, List<Field> Outputs, List<Field> State, List<Text> Imports, Source At);
}
