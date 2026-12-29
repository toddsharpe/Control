using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.EvalExpressions
{
	/*
	 * Expressions.
	 */
	public abstract record Expr;

	public sealed record NumberExpr(string Text) : Expr
	{
		public override string ToString() => Text;
	}

	public sealed record NameExpr(string Name) : Expr
	{
		public override string ToString() => Name;
	}

	public sealed record NegateExpr(Expr Operand) : Expr
	{
		public override string ToString() => $"-{Operand}";
	}

	public sealed record BinaryExpr(string Op, Expr Left, Expr Right) : Expr
	{
		public override string ToString() => $"({Left} {Op} {Right})";
	}

	/*
	 * Types.
	 */
	public enum Primitive { Bool, U8, U16, U32, U64, I8, I16, I32, I64, F32, F64 }

	public record Typedef(string Name, DataType Target, string File);

	public record DataType(Primitive Primitive, EnumType Enum, Typedef Alias, List<int> Extents, bool IsList, string Variable = null, bool IsService = false)
	{
		public const string ServiceName = "service";

		public static DataType Bool => Of(Primitive.Bool);
		public static DataType U32 => Of(Primitive.U32);
		public static DataType I64 => Of(Primitive.I64);
		public static DataType Of(Primitive primitive) => new(primitive, null, null, [], false);
		public static DataType Of(EnumType type) => new(Primitive.U32, type, null, [], false);

		public static DataType OfService => Of(Primitive.U32) with { IsService = true };
		public bool IsArray => Extents.Count > 0;
		public bool IsScalar => !IsArray && !IsList;
		public bool IsBool => IsScalar && Enum == null && Primitive == Primitive.Bool;
		public const int MostElements = 1 << 20;

		public int Count => Extents.Aggregate(1, (i, j) => i * j);
		public int ElementSize => Enum != null ? 4 : Primitives.Size(Primitive);
		public int Size => ElementSize * Count;
		public string ElementSchema => IsService ? ServiceName : Variable ?? Alias?.Name ?? Enum?.SchemaName ?? Primitives.Name(Primitive);
		public string Schema => IsList ? $"{ElementSchema}[]" : IsArray ? $"{ElementSchema}[{string.Join(",", Extents)}]" : ElementSchema;
		public DataType Element() => this with { Extents = [], IsList = false };
		public bool Same(DataType other) => Schema == other.Schema;
		public override string ToString() => Schema;
	}

	public record Value(List<object> Elements);
	public record Untyped(Expr Written, object Value, string Error)
	{
		public object Fit(DataType type, out string error)
		{
			error = Error;
			object value = Value;
			if (value == null)
				return null;
			string text = Written is NumberExpr || value is Name || value is bool ? Written.ToString() : $"{Written} ({Evaluator.Show(value)})";
			error = null;
			if (type.Enum != null)
			{
				int ordinal = value is Name name ? type.Enum.Members.IndexOf(name.Text) : -1;
				if (ordinal < 0)
					error = $"'{text}' is not a member of {type.Enum.SchemaName} ({string.Join(", ", type.Enum.Members)})";
				return ordinal < 0 ? null : ordinal;
			}
			if (value is Name && type.Primitive != Primitive.Bool)
			{
				error = Error;
				return null;
			}
			Primitive primitive = type.Primitive;
			if (primitive == Primitive.Bool)
			{
				if (value is bool b)
					return b;
				error = $"'{text}' is not a bool; write true or false";
				return null;
			}
			if (primitive == Primitive.F32 || primitive == Primitive.F64)
			{
				double number = value switch
				{
					BigInteger i => (double)i,
					double d => d,
					_ => double.NaN
				};
				if (!double.IsFinite(number) || (primitive == Primitive.F32 && !float.IsFinite((float)number)))
				{
					error = $"'{text}' is not a finite {Primitives.Name(primitive)}";
					return null;
				}
				return number;
			}
			if (value is not BigInteger integer)
			{
				error = $"'{text}' is not an integer";
				return null;
			}
			int bits = Primitives.Size(primitive) * 8;
			bool signed = primitive >= Primitive.I8 && primitive <= Primitive.I64;
			BigInteger least = signed ? -(BigInteger.One << (bits - 1)) : BigInteger.Zero;
			BigInteger most = signed ? (BigInteger.One << (bits - 1)) - 1 : (BigInteger.One << bits) - 1;
			if (integer < least || integer > most)
			{
				error = $"{text} does not fit a {Primitives.Name(primitive)}";
				return null;
			}
			return integer;
		}
	}

	/*
	 * Constants.
	 */
	public record Constant(string Name, object Value, string File);

	/*
	 * Services.
	 */
	public record Service(string Name, byte[] Address, int Port, int Max, bool Local, long? Limit, P.Source At);

	/*
	 * Fields.
	 */
	public record Field(string Name, DataType Type, P.Source At);

	/*
	 * Block definition.
	 */
	public record Param(string Name, DataType Type, Value Default, P.Source At);
	public record Input(string Name, DataType Type, bool Prev, P.Source At);
	public record BlockDefinition(string Name, List<string> Types, List<Param> Params, List<Input> Inputs, List<Field> Outputs, List<Field> State, string File, P.Source At);

	/*
	 * Telemetry and Share.
	 */
	public record Message(string Name, bool Telemetry, long Period, long SamplePeriod, long Phase, string Service, string Link, List<P.Text> Gates, List<Field> Devices, string File, P.Source At);

	/*
	 * Commands.
	 */
	public record CommandSet(string Name, string Service, List<Field> Commands, string File, P.Source At)
	{
		public const string Table = "table";

		public static readonly string[] Kept = [Table, .. CreateBlocks.CommandsBlock.Kept.Select(i => i.Local)];
	}

	/*
	 * State Machine.
	 */
	public record Condition(string Field, string Op, Untyped Value, P.Source At);
	public record Comparison(string Field, string Op, object Value, DataType Type, string Written);
	public record Trigger(string Name, string Command, bool Any, List<Comparison> Conditions, P.Source At);
	public record Transition(string Command, string Target, P.Source At);
	public record Event(long? Time, string Output, Value Value, string Timeout, P.Source At)
	{
		public const string EveryCycle = "*";
	}
	public record State(string Name, string Phase, List<Transition> Transitions, List<Event> Events, P.Source At);
	public record Phase(string Name, List<string> Blocks, P.Source At);
	public record Machine(string Name, bool Trace, List<Field> Inputs, List<Field> Outputs, List<Trigger> Triggers, List<State> States, List<Phase> Phases, EnumType StateEnum, EnumType CommandEnum, EnumType PhaseEnum, string File, P.Source At)
	{
		public static readonly string[] Kept = ["current_state", "previous_state", "pending", "state_entry_time", "last_time"];

		public static readonly string[] Phased = ["current_phase", "enabled"];

		public IEnumerable<(string Local, DataType Type)> Read() => Inputs.Select(i => (i.Name, i.Type)).Prepend((global::ctrlgen.Phases.BuildModel.TimePort, DataType.I64));

		public IEnumerable<(string Local, DataType Type)> Written()
		{
			yield return ("current_state", DataType.Of(StateEnum));
			yield return ("previous_state", DataType.Of(StateEnum));
			yield return ("pending", DataType.Of(CommandEnum));
			yield return ("state_entry_time", DataType.I64);
			yield return ("last_time", DataType.I64);
			if (PhaseEnum != null)
			{
				yield return ("current_phase", DataType.Of(PhaseEnum));
				foreach (string enabled in Phases.SelectMany(i => i.Blocks).Distinct())
					yield return ($"enabled.{enabled}", DataType.Bool);
			}
			foreach (Field output in Outputs)
				yield return (output.Name, output.Type);
		}
	}

	/*
	 * Node.
	 */
	public record Bind(string Local, string Path, List<int> Indices, Untyped Value, List<Bind> Items, P.Source At);
	public record BlockInstance(string Name, BlockDefinition Resolved, BlockDefinition Definition, List<DataType> Arguments, List<Value> Params, List<Bind> Binds, P.Source At);
	public record ShareBlock(bool Tx, string Peer, bool Task, Message Share, P.Source At);
	public record TelemetryBlock(Message Telemetry, P.Source At);
	public record AlarmCondition(string Op, DataType Type, Bind Value1, Bind Value2, int Held, object Start, long Persistence, P.Source At);
	public record Alarm(string Name, bool Any, List<AlarmCondition> Conditions, P.Source At);
	public record AlarmsBlock(AlarmSet Set, List<Alarm> Alarms, P.Source At);
	public record AlarmSet(string Name, List<Alarm> Alarms, string File, P.Source At)
	{
		public IEnumerable<(string Path, DataType Type, Bind Channel)> Inputs()
		{
			HashSet<string> seen = [];
			foreach (AlarmCondition condition in Alarms.SelectMany(i => i.Conditions))
			{
				foreach (Bind side in Channels(condition))
				{
					if (seen.Add(side.Path))
						yield return (side.Path, condition.Type, side);
				}
			}
			foreach (Alarm alarm in Alarms)
			{
				foreach (string kept in (string[])[Inhibit(alarm.Name), Reset(alarm.Name)])
				{
					if (seen.Add(kept))
						yield return (kept, DataType.Bool, null);
				}
			}
			foreach ((Alarm alarm, int condition, AlarmCondition held) in Limits())
				yield return (Value(alarm.Name, condition, held.Held), held.Type, null);
		}

		public IEnumerable<(string Field, DataType Type, P.Source At)> Outputs()
		{
			foreach (Alarm alarm in Alarms)
				yield return (Field(alarm.Name), DataType.Bool, alarm.At);
			foreach (Alarm alarm in Alarms)
				yield return (Latch(alarm.Name), DataType.Bool, alarm.At);
			foreach (Alarm alarm in Alarms)
			{
				for (int i = 0; i < alarm.Conditions.Count; i++)
				{
					if (alarm.Conditions[i].Persistence > 1)
						yield return (Count(alarm.Name, i + 1), DataType.U32, alarm.Conditions[i].At);
				}
			}
			foreach (Alarm alarm in Alarms)
				yield return (Previous(alarm.Name), DataType.Bool, alarm.At);
			foreach ((Alarm alarm, int condition, AlarmCondition held) in Limits())
				yield return (Value(alarm.Name, condition, held.Held), held.Type, (held.Held == 1 ? held.Value1 : held.Value2).At);
		}

		//The numbers the conditions compare against, each a field the operator may override. A bool or an enum's member is no limit, and stays in the code.
		public IEnumerable<(Alarm Alarm, int Condition, AlarmCondition Held)> Limits() => Held(Alarms).Where(i => Limit(i.Held));

		public static bool Limit(AlarmCondition condition) => condition.Held != 0 && !condition.Type.IsBool && condition.Type.Enum == null;

		public static IEnumerable<Bind> Channels(AlarmCondition condition)
		{
			if (condition.Held != 1)
				yield return condition.Value1;
			if (condition.Held != 2)
				yield return condition.Value2;
		}

		public static string Key(string alarm, int condition, int value) => $"{alarm}.{condition}.value{value}";

		public static IEnumerable<(Alarm Alarm, int Condition, AlarmCondition Held)> Held(List<Alarm> alarms)
		{
			foreach (Alarm alarm in alarms)
			{
				for (int i = 0; i < alarm.Conditions.Count; i++)
				{
					if (alarm.Conditions[i].Held != 0)
						yield return (alarm, i + 1, alarm.Conditions[i]);
				}
			}
		}

		public static readonly Dictionary<string, string> Operations = new() { ["gt"] = ">", ["gte"] = ">=", ["lt"] = "<", ["lte"] = "<=", ["eq"] = "==", ["ne"] = "!=" };

		public static string Field(string alarm) => $"alarm.{alarm}";

		public static string Inhibit(string alarm) => $"alarm.{alarm}_inhibit";

		public static string Reset(string alarm) => $"alarm.{alarm}_reset";

		public static string Latch(string alarm) => $"alarm.{alarm}_alarmed";

		public static string Previous(string alarm) => $"alarm.{alarm}_reset_previous";

		public static string Count(string alarm, int condition) => $"alarm.{alarm}_{condition}_count";

		public static string Value(string alarm, int condition, int value) => $"alarm.{alarm}_{condition}_value{value}";

		public static string Param(string alarm, int condition) => $"{alarm}_c{condition}";
	}
	public union Block(BlockInstance, Machine, ShareBlock, TelemetryBlock, CommandSet, AlarmsBlock);
	public record Node(string Name, string Kind, string Host, long Period, BlockDefinition Mux, List<Block> Dispatch, List<Node> Tasks, string File, P.Source At);

	/*
	 * Vehicle.
	 */
	public record Vehicle(string Name, List<Service> Services, List<Constant> Constants, List<EnumType> Enums, List<Typedef> Typedefs, List<BlockDefinition> Definitions, List<Message> Messages, List<AlarmSet> Alarms, List<Machine> Machines, List<CommandSet> CommandSets, List<Node> Nodes, Dictionary<string, string> Names);
}
