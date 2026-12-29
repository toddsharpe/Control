using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ctrlgen.Lower;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private void Alarms(E.AlarmSet set)
		{
			D.File file = files.ByPath[set.File];
			Ident input = Id("in");
			Ident output = Id("out");
			Tree<Item> reading = new();
			foreach ((string path, E.DataType type, E.Bind channel) in set.Inputs())
				reading.Add(path, channel != null && channel.Indices.Count > 0 ? new Variable(Spec.None, new Pointer(new Const(TypeOf(type))), N(path.Split('.')[^1])) : Reference(type, path.Split('.')[^1], true));
			Tree<Item> writing = new();
			foreach ((string path, E.DataType type, _) in set.Outputs())
				writing.Add(path, Reference(type, path.Split('.')[^1], false));
			IEnumerable<(string, string)> read = set.Inputs().Select(i => (i.Path, i.Channel != null && i.Channel.Indices.Count > 0 ? $"{i.Type}[]" : i.Type.ToString()));
			List<Item> body = [.. Listing(read), new Struct("Inputs", Members(reading.Sorted())), Gap, .. Listing(set.Outputs().Select(i => (i.Field, i.Type.ToString()))), new Struct("Outputs", Members(writing.Sorted())), Gap];
			List<(string Name, E.DataType Type)> needed = [];
			List<Item> start = [];
			foreach ((E.Alarm alarm, int number, E.AlarmCondition held) in set.Limits())
				start.Add(new Assign(Path(output, E.AlarmSet.Value(alarm.Name, number, held.Held)), Written((held.Held == 1 ? held.Value1 : held.Value2).Value.Written, held.Type, needed)));
			body.Add(new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs", start.Count > 0 ? "out" : null)], [.. start, new Return(new Bool(true))]));
			body.Add(Gap);

			List<Item> run = [];
			foreach (E.Alarm alarm in set.Alarms)
			{
				run.AddRange(Heading(alarm, run.Count > 0));
				List<Expr> terms = [];
				List<Item> immediate = [];
				for (int i = 0; i < alarm.Conditions.Count; i++)
				{
					E.AlarmCondition condition = alarm.Conditions[i];
					string limit = E.AlarmSet.Value(alarm.Name, i + 1, condition.Held);
					Expr Read(int value, E.Bind side) => condition.Held == value ? E.AlarmSet.Limit(condition) ? Path(input, limit) : Written(side.Value.Written, condition.Type, needed) : Path(input, side.Path, side.Indices);
					Expr test = new Binary(Compare(condition.Op), Read(1, condition.Value1), Read(2, condition.Value2));
					if (condition.Persistence == 1)
					{
						immediate.Add(Said(condition, i + 1));
						terms.Add(test);
						continue;
					}
					Expr count = Path(output, E.AlarmSet.Count(alarm.Name, i + 1));
					Number persistence = new(condition.Persistence, NumberKind.Unsigned);
					run.Add(Said(condition, i + 1));
					run.Add(new Assign(count, new Call(Id("Control", "Alarm", "Count"), [test, count])));
					terms.Add(new Binary(Op.GreaterEqual, count, persistence));
				}
				run.AddRange(immediate);
				Expr holds = All(alarm.Any ? Op.Or : Op.And, terms);
				Expr alarmed = Path(output, E.AlarmSet.Field(alarm.Name));
				run.Add(new Assign(alarmed, new Binary(Op.And, new Not(Path(input, E.AlarmSet.Inhibit(alarm.Name))), alarm.Any && terms.Count > 1 ? new Paren(holds) : holds)));
				run.Add(new Do(new Call(Id("Control", "Alarm", "Latch"), [alarmed, Path(input, E.AlarmSet.Reset(alarm.Name)), Path(output, E.AlarmSet.Previous(alarm.Name)), Path(output, E.AlarmSet.Latch(alarm.Name))])));
			}
			body.Add(new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs", "in"), In("Outputs", "out")], run));
			if (needed.Count > 0)
				body.InsertRange(0, [.. needed.Select(i => i.Name).Distinct().OrderBy(i => i, Alphabetical).Select(i => Defined(set.File, i, [.. needed.Where(j => j.Name == i).Select(j => j.Type)])), Gap]);

			List<string> includes = [CtrlRt.Header("Alarms.h"), .. TypeIncludes(set.Alarms.SelectMany(i => i.Conditions).Select(i => i.Type))];
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstdint"], [Space(set.Name, body)]));
		}

		private Expr Written(E.Expr written, E.DataType type, List<(string Name, E.DataType Type)> needed)
		{
			Expr Inner(E.Expr part) => part is E.BinaryExpr ? new Paren(Written(part, type, needed)) : Written(part, type, needed);
			switch (written)
			{
				case E.NumberExpr number:
					string text = number.Text.Replace("_", "");
					return text.Contains('.') || text.Contains('e') || text.Contains('E') ? new Real(double.Parse(text, CultureInfo.InvariantCulture), false) : new Number(BigInteger.Parse(text, CultureInfo.InvariantCulture));
				case E.NameExpr { Name: "true" or "false" } flag:
					return new Bool(flag.Name == "true");
				case E.NameExpr member when type.Enum != null && type.Enum.Members.Contains(member.Name):
					return Id(Then(Scoped(type.Enum), member.Name));
				case E.NameExpr name:
					needed.Add((name.Name, type));
					return Id(name.Name);
				case E.NegateExpr negate:
					return new Negate(Inner(negate.Operand));
				default:
					E.BinaryExpr binary = (E.BinaryExpr)written;
					return new Binary(binary.Op switch { "+" => Op.Add, "-" => Op.Sub, "*" => Op.Mul, "/" => Op.Div, _ => Op.Mod }, Inner(binary.Left), Inner(binary.Right));
			}
		}

		private Variable Defined(string file, string name, List<E.DataType> uses)
		{
			List<string> seen = [];
			Queue<string> next = new([file]);
			E.Constant constant = null;
			while (constant == null && next.Count > 0)
			{
				string at = next.Dequeue();
				if (seen.Contains(at))
					continue;
				seen.Add(at);
				constant = vehicle.Constants.FirstOrDefault(i => i.Name == name && i.File == at);
				foreach (string import in files.ByPath.GetValueOrDefault(at)?.Imports ?? [])
					next.Enqueue(import);
			}
			E.DataType used = uses[0];
			object fitted = uses.All(i => (i with { Alias = null }).Same(used with { Alias = null })) ? new E.Untyped(null, constant.Value, null).Fit(used, out _) : null;
			if (fitted != null)
				return new Variable(Spec.Static | Spec.Constexpr, TypeOf(used), N(name), Literal(fitted, used));
			E.DataType type = constant.Value switch
			{
				bool => E.DataType.Bool,
				double => E.DataType.Of(E.Primitive.F64),
				BigInteger whole when whole >= long.MinValue && whole <= long.MaxValue => E.DataType.I64,
				_ => E.DataType.Of(E.Primitive.U64)
			};
			return new Variable(Spec.Static | Spec.Constexpr, TypeOf(type), N(name), Literal(constant.Value, type));
		}

		private static IEnumerable<Item> Heading(E.Alarm alarm, bool gap)
		{
			if (gap)
				yield return Gap;
			yield return new Comment($"{alarm.Name}: alarmed while {(alarm.Any ? "any one of its conditions holds" : "every one of its conditions holds")}, unless inhibited", true);
		}

		private static Comment Said(E.AlarmCondition condition, int number)
		{
			static string Side(E.Bind side) =>
				side.Path != null ? side.Path + string.Concat(side.Indices.Select(i => $"[{i}]")) : side.Value.Written is E.BinaryExpr binary ? $"{binary.Left} {binary.Op} {binary.Right}" : side.Value.Written.ToString();
			string held = condition.Persistence > 1 ? $", for {condition.Persistence} cycles" : "";
			return new Comment($"{number}: {Side(condition.Value1)} {E.AlarmSet.Operations[condition.Op]} {Side(condition.Value2)}{held}");
		}
	}
}
