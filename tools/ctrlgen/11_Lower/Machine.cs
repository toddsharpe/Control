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
		private void Machine(B.Block block, C.MachineBlock source, string space, string folder)
		{
			E.Machine machine = source.Machine;
			string name = block.Name;
			string states = Scoped(machine.StateEnum);
			string commands = Scoped(machine.CommandEnum);

			List<Item> body = Views(Ports(block.Inputs), Ports(block.Outputs));
			body.AddRange(Signatures(null));
			_units.Add(new Unit($"{folder}/{name}.h", true, Sorted(TypeIncludes(block.Inputs.Concat(block.Outputs).Select(i => i.Type))), ["cstdint"],
				[new Braces($"namespace {space}", [new Braces($"struct {name}", body, ";")])]));

			List<Item> Switch(List<Item> cases, bool all) => [new Braces("switch (out.current_state)", all ? cases : [.. cases, L("default:"), new Indent([L("break;")])])];

			List<Item> run =
			[
				L("if (out.tick == 0u)"),
				new Indent([L($"out.state_entry_time = in.{BuildModel.CycleTime};")]),
				Gap
			];
			List<Item> raise = [];
			foreach (E.State state in machine.States)
			{
				List<B.Trigger> applicable = block.Triggers.Where(i => state.Transitions.Any(j => j.Command == i.Command)).ToList();
				if (applicable.Count == 0)
					continue;
				List<Item> lines = [];
				foreach (B.Trigger trigger in applicable)
				{
					List<string> tests = trigger.Conditions.Select(i => $"in.{i.Field} {i.Op} {Literal(i.Value, i.Type)}").ToList();
					string conditions = trigger.Any && tests.Count > 1 ? $" && ({string.Join(" || ", tests)})" : string.Concat(tests.Select(i => $" && {i}"));
					lines.Add(L($"if (out.pending == {commands}::NoCmd{conditions})"));
					lines.Add(new Indent([L($"out.pending = {commands}::{trigger.Command};")]));
				}
				lines.Add(L("break;"));
				raise.Add(L($"case {states}::{state.Name}:"));
				raise.Add(new Indent(lines));
			}
			if (raise.Count > 0)
			{
				run.AddRange(Switch(raise, false));
				run.Add(Gap);
			}

			List<Item> move = [];
			foreach (E.State state in machine.States.Where(i => i.Transitions.Count > 0))
			{
				List<Item> lines = [];
				foreach (E.Transition transition in state.Transitions)
				{
					lines.Add(L($"if (out.pending == {commands}::{transition.Command})"));
					lines.Add(new Braces("",
					[
						L("out.previous_state = out.current_state;"),
						L($"out.current_state = {states}::{transition.Target};"),
						L("out.tick = 0u;"),
						L($"out.state_entry_time = in.{BuildModel.CycleTime};")
					]));
				}
				lines.Add(L("break;"));
				move.Add(L($"case {states}::{state.Name}:"));
				move.Add(new Indent(lines));
			}
			if (move.Count > 0)
				run.AddRange(Switch(move, false));
			run.Add(L($"out.pending = {commands}::NoCmd;"));
			run.Add(Gap);

			if (machine.PhaseEnum != null)
			{
				string phases = Scoped(machine.PhaseEnum);
				List<string> blocks = machine.Phases.SelectMany(i => i.Blocks).Distinct().ToList();
				List<Item> enable = [];
				foreach (E.State state in machine.States)
				{
					E.Phase phase = machine.Phases.FirstOrDefault(i => i.Name == state.Phase);
					List<Item> lines = blocks.Select(i => (Item)L($"out.enabled.{i} = {(phase != null && phase.Blocks.Contains(i) ? "true" : "false")};")).ToList();
					lines.Add(L($"out.current_phase = {phases}::{state.Phase ?? "None"};"));
					lines.Add(L("break;"));
					enable.Add(L($"case {states}::{state.Name}:"));
					enable.Add(new Indent(lines));
				}
				run.AddRange(Switch(enable, true));
				run.Add(Gap);
			}

			List<Item> apply = [];
			foreach (E.State state in machine.States.Where(i => i.Events.Count > 0))
			{
				List<Item> lines = [];
				foreach (IGrouping<long?, E.Event> due in state.Events.GroupBy(i => i.Tick))
				{
					List<Item> statements = [];
					foreach (E.Event e in due)
					{
						if (e.Timeout != null)
						{
							statements.Add(L($"out.pending = {commands}::{e.Timeout};"));
							continue;
						}
						E.DataType type = machine.Outputs.First(i => i.Name == e.Output).Type;
						if (!type.IsArray)
						{
							statements.Add(L($"out.{e.Output} = {Literal(e.Value.Elements[0], type)};"));
							continue;
						}
						for (int i = 0; i < type.Count; i++)
						{
							string index = "";
							int rest = i;
							for (int k = type.Extents.Count - 1; k >= 0; k--)
							{
								index = $"[{rest % type.Extents[k]}]" + index;
								rest /= type.Extents[k];
							}
							statements.Add(L($"out.{e.Output}{index} = {Literal(e.Value.Elements[i], type.Element())};"));
						}
					}
					if (due.Key == null)
					{
						lines.AddRange(statements);
						continue;
					}
					lines.Add(L($"if (out.tick == {due.Key}u)"));
					lines.Add(statements.Count == 1 ? new Indent(statements) : new Braces("", statements));
				}
				lines.Add(L("break;"));
				apply.Add(L($"case {states}::{state.Name}:"));
				apply.Add(new Indent(lines));
			}
			if (apply.Count > 0)
			{
				run.AddRange(Switch(apply, false));
				run.Add(Gap);
			}
			run.Add(L("if (out.tick < UINT32_MAX)"));
			run.Add(new Indent([L("out.tick++;")]));

			List<Item> text =
			[
				new Braces($"bool {space}::{name}::Init(const Inputs&, const Outputs&)", [L("return true;")]),
				Gap,
				new Braces($"void {space}::{name}::Run(const Inputs& in, const Outputs& out)", run)
			];
			_units.Add(new Unit($"{folder}/{name}.cpp", false, [$"{folder}/{name}.h"], [], text));
		}
	}
}
