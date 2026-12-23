using System.Collections.Generic;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.BuildModel
{
	/*
	 * Fields.
	 */
	public record Field(string Name, E.DataType Type, string Writer, P.Source At);
	public record Binding(string Local, E.DataType Type, string Field, List<int> Indices, E.Value Constant, List<Binding> Items);

	/*
	 * State Machine.
	 */
	public record Condition(string Field, string Op, object Value, E.DataType Type);
	public record Trigger(string Name, string Command, bool Any, List<Condition> Conditions);

	/*
	 * Blocks.
	 */
	public record Block(string Name, C.Block Source, List<Binding> Inputs, List<Binding> Outputs, List<Trigger> Triggers, List<string> Gates);

	/*
	 * Node.
	 */
	public record Node(string Name, string Kind, string Host, long Period, List<Field> Fields, List<Block> Blocks, List<Node> Tasks, P.Source At);

	/*
	 * Vehicle.
	 */
	public record Vehicle(string Name, List<E.Service> Services, List<E.Constant> Constants, List<G.EnumType> Enums, List<E.Typedef> Typedefs, List<E.BlockDefinition> Definitions, List<C.Message> Messages, List<E.AlarmSet> Alarms, List<Node> Nodes);
}
