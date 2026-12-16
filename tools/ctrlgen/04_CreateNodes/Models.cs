using System.Collections.Generic;
using ctrlgen.FindDeps;
using ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.CreateNodes
{
	/*
	 * Blocks.
	 */
	public record BlockInstance(string Name, File Definition, List<P.Bind> Binds, P.DefinedBlock Source);
	public record MachineInstance(string Name, File Machine, P.MachineBlock Source);
	public record ShareBlock(bool Tx, string Peer, bool Task, File Share, P.Source At);
	public record TelemetryBlock(File Telemetry, P.Source At);
	public record CommandsBlock(File Commands, P.Source At);
	public record AlarmsBlock(string Name, File Alarms, List<P.Bind> Overrides, P.Source At);
	public record ConsoleBlock(P.Text Service, P.Source At);
	public union Block(BlockInstance, MachineInstance, ShareBlock, TelemetryBlock, CommandsBlock, AlarmsBlock, ConsoleBlock);

	/*
	 * Node.
	 */
	public record Node(string Name, string Kind, string Host, File Definition, P.Text Period, File Mux, List<Block> Dispatch, List<Node> Tasks, P.Source At);

	/*
	 * Vehicle.
	 */
	public record Vehicle(string Name, Symbols Symbols, List<Node> Nodes);
}
