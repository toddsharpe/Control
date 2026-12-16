using System.Collections.Generic;
using System.Linq;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private void Alarms(B.Block block, C.AlarmsBlock source, string space, string folder)
		{
			string name = block.Name;
			List<Item> body = Views(Ports(block.Inputs), Ports(block.Outputs));
			body.AddRange(Signatures(null));
			_units.Add(new Unit($"{folder}/{name}.h", true, Sorted(TypeIncludes(block.Inputs.Concat(block.Outputs).Select(i => i.Type))), ["cstdint"],
				[new Braces($"namespace {space}", [new Braces($"struct {name}", body, ";")])]));

			List<Item> run = [];
			foreach (E.Alarm alarm in source.Alarms.Alarms)
			{
				List<string> terms = [];
				for (int i = 0; i < alarm.Conditions.Count; i++)
				{
					E.AlarmCondition condition = alarm.Conditions[i];
					string test = $"in.{E.AlarmSet.ValueLocal(alarm.Name, i + 1, 1)} {E.AlarmSet.Operations[condition.Op]} in.{E.AlarmSet.ValueLocal(alarm.Name, i + 1, 2)}";
					if (condition.Persistence == 1)
					{
						terms.Add(test);
						continue;
					}
					string count = $"out.{E.AlarmSet.CountLocal(alarm.Name, i + 1)}";
					run.Add(L($"{count} = Control::Alarm::Count({test}, {count}, {condition.Persistence}u);"));
					terms.Add($"{count} >= {condition.Persistence}u");
				}
				string held = string.Join(alarm.Any ? " || " : " && ", terms);
				if (source.Commanded)
					held = $"!in.{E.AlarmSet.InhibitLocal(alarm.Name)} && {(alarm.Any && terms.Count > 1 ? $"({held})" : held)}";
				run.Add(L($"out.{E.AlarmSet.Field(alarm.Name)} = {held};"));
				string reset = source.Commanded ? $"in.{E.AlarmSet.ResetLocal(alarm.Name)}, out.{E.AlarmSet.PreviousLocal(alarm.Name)}, " : "";
				run.Add(L($"Control::Alarm::Latch(out.{E.AlarmSet.Field(alarm.Name)}, {reset}out.{E.AlarmSet.LatchLocal(alarm.Name)});"));
			}

			List<Item> start = block.Outputs.Where(i => i.Constant != null).Select(i => (Item)L($"out.{i.Local} = {Literal(i.Constant, i.Type)};")).ToList();
			List<Item> text =
			[
				new Braces($"bool {space}::{name}::Init(const Inputs&, const Outputs&{(start.Count > 0 ? " out" : "")})", [.. start, L("return true;")]),
				Gap,
				new Braces($"void {space}::{name}::Run(const Inputs&{(block.Inputs.Count > 0 ? " in" : "")}, const Outputs& out)", run)
			];
			_units.Add(new Unit($"{folder}/{name}.cpp", false, [$"{folder}/{name}.h", "runtime/Alarm.h"], [], text));
		}
	}
}
