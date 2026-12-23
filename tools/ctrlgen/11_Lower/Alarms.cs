using System.Collections.Generic;
using System.Linq;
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
			List<Item> body = Views(set.Inputs(), set.Outputs().Select(i => (i.Local, i.Type)));
			List<(E.Alarm Alarm, int Condition, E.AlarmCondition Held)> held = E.AlarmSet.Held(set.Alarms).ToList();
			if (held.Count > 0)
			{
				body.Add(new Struct("Params", held.Select(i => (Item)Field(i.Held.Type, E.AlarmSet.Param(i.Alarm.Name, i.Condition))).ToList()));
				body.Add(Gap);
			}
			List<Item> start = [];
			foreach (IGrouping<E.Alarm, (E.Alarm Alarm, int Condition, E.AlarmCondition Held)> alarm in held.GroupBy(i => i.Alarm))
			{
				start.AddRange(Heading(alarm.Key, start.Count > 0));
				foreach ((E.Alarm _, int condition, E.AlarmCondition value) in alarm)
				{
					start.Add(Said(value, condition));
					start.Add(new Assign(Path(output, E.AlarmSet.HeldLocal(alarm.Key.Name, condition)), new Member(Id("param"), E.AlarmSet.Param(alarm.Key.Name, condition))));
				}
			}
			if (start.Count > 0)
				start.Add(Gap);
			List<Param> template = held.Count > 0 ? [new Param(Of("Params"), "param")] : null;
			body.Add(new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs", held.Count > 0 ? "out" : null)], [.. start, new Return(new Bool(true))], template));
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
					Expr test = new Binary(Compare(condition.Op), Path(input, E.AlarmSet.ValueLocal(alarm.Name, i + 1, 1)), Path(input, E.AlarmSet.ValueLocal(alarm.Name, i + 1, 2)));
					if (condition.Persistence == 1)
					{
						immediate.Add(Said(condition, i + 1));
						terms.Add(test);
						continue;
					}
					Expr count = Path(output, E.AlarmSet.CountLocal(alarm.Name, i + 1));
					Number persistence = new(condition.Persistence, NumberKind.Unsigned);
					run.Add(Said(condition, i + 1));
					run.Add(new Assign(count, new Call(Id("Control", "Alarm", "Count"), [test, count, persistence])));
					terms.Add(new Binary(Op.GreaterEqual, count, persistence));
				}
				run.AddRange(immediate);
				Expr holds = All(alarm.Any ? Op.Or : Op.And, terms);
				Expr alarmed = Path(output, E.AlarmSet.Field(alarm.Name));
				run.Add(new Assign(alarmed, new Binary(Op.And, new Not(Path(input, E.AlarmSet.InhibitLocal(alarm.Name))), alarm.Any && terms.Count > 1 ? new Paren(holds) : holds)));
				run.Add(new Do(new Call(Id("Control", "Alarm", "Latch"), [alarmed, Path(input, E.AlarmSet.ResetLocal(alarm.Name)), Path(output, E.AlarmSet.PreviousLocal(alarm.Name)), Path(output, E.AlarmSet.LatchLocal(alarm.Name))])));
			}
			body.Add(new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs", "in"), In("Outputs", "out")], run));

			List<string> includes = [CtrlRt.Header("Alarm.h"), .. TypeIncludes(set.Alarms.SelectMany(i => i.Conditions).Select(i => i.Type))];
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstdint"], [new Namespace(N(Space(file)), [new Struct(set.Name, body)])]));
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
