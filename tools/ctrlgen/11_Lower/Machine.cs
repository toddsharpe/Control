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
		private void Machine(B.Block block, C.MachineBlock source, List<string> space, string folder)
		{
			E.Machine machine = source.Machine;
			string name = block.Name;
			Name states = Scoped(machine.StateEnum);
			Name commands = Scoped(machine.CommandEnum);
			Ident input = Id("in");
			Ident output = Id("out");
			Expr pending = new Member(output, "pending");
			Expr State(string state) => Id(Then(states, state));
			Expr Command(string command) => Id(Then(commands, command));

			List<Item> body = Views(Ports(block.Inputs), Ports(block.Outputs));
			body.AddRange(Signatures(false));
			_units.Add(new Unit($"{folder}/{name}.h", true, Sorted(TypeIncludes(block.Inputs.Concat(block.Outputs).Select(i => i.Type))), ["cstdint"],
				[new Namespace(N(space), [new Struct(name, body)])]));

			Switch Branch(List<Case> cases) => new(new Member(output, "current_state"), [.. cases, new Case(null, [new Break()])]);

			List<Item> run = [new Do(new Call(Id("Control", "Machine", "Enter"), [input, output])), Gap];
			List<Case> raise = [];
			foreach (E.State state in machine.States)
			{
				List<B.Trigger> applicable = block.Triggers.Where(i => state.Transitions.Any(j => j.Command == i.Command)).ToList();
				if (applicable.Count == 0)
					continue;
				List<Item> lines = [];
				foreach (B.Trigger trigger in applicable)
				{
					List<Expr> tests = trigger.Conditions.Select(i => (Expr)new Binary(Compare(i.Op), Path(input, i.Field), Literal(i.Value, i.Type))).ToList();
					Expr idle = new Binary(Op.Equal, pending, Command("NoCmd"));
					Expr condition = trigger.Any && tests.Count > 1 ? new Binary(Op.And, idle, new Paren(All(Op.Or, tests))) : All(Op.And, [idle, .. tests]);
					lines.Add(new If(condition, [new Assign(pending, Command(trigger.Command))]));
				}
				lines.Add(new Break());
				raise.Add(new Case(State(state.Name), lines));
			}
			if (raise.Count > 0)
			{
				run.Add(Branch(raise));
				run.Add(Gap);
			}

			string who = string.Join(".", space.Skip(1));
			List<Case> move = [];
			foreach (E.State state in machine.States.Where(i => i.Transitions.Count > 0))
			{
				List<Item> lines = [];
				foreach (E.Transition transition in state.Transitions)
				{
					List<Item> moved = [new Do(new Call(Id("Control", "Machine", "Move"), [input, output, State(transition.Target)]))];
					if (machine.Trace)
						moved.Add(new Do(new Call(Id("printf"), [new Text($"{who} {name}: {state.Name} -> {transition.Target} on {transition.Command}\n")])));
					lines.Add(new If(new Binary(Op.Equal, pending, Command(transition.Command)), moved));
				}
				lines.Add(new Break());
				move.Add(new Case(State(state.Name), lines));
			}
			if (move.Count > 0)
				run.Add(Branch(move));
			run.Add(new Assign(pending, Command("NoCmd")));
			run.Add(Gap);

			if (machine.PhaseEnum != null)
			{
				Name phases = Scoped(machine.PhaseEnum);
				List<string> blocks = machine.Phases.SelectMany(i => i.Blocks).Distinct().ToList();
				List<Case> enable = [];
				foreach (E.State state in machine.States)
				{
					E.Phase phase = machine.Phases.FirstOrDefault(i => i.Name == state.Phase);
					List<Item> lines = blocks.Select(i => (Item)new Assign(new Member(new Member(output, "enabled"), i), new Bool(phase != null && phase.Blocks.Contains(i)))).ToList();
					lines.Add(new Assign(new Member(output, "current_phase"), Id(Then(phases, state.Phase ?? "None"))));
					lines.Add(new Break());
					enable.Add(new Case(State(state.Name), lines));
				}
				run.Add(Branch(enable));
				run.Add(Gap);
			}

			List<Case> apply = [];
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
							statements.Add(new Assign(pending, Command(e.Timeout)));
							continue;
						}
						E.DataType type = machine.Outputs.First(i => i.Name == e.Output).Type;
						if (!type.IsArray)
						{
							statements.Add(new Assign(Path(output, e.Output), Literal(e.Value.Elements[0], type)));
							continue;
						}
						for (int i = 0; i < type.Count; i++)
						{
							List<int> index = [];
							int rest = i;
							for (int k = type.Extents.Count - 1; k >= 0; k--)
							{
								index.Insert(0, rest % type.Extents[k]);
								rest /= type.Extents[k];
							}
							statements.Add(new Assign(Path(output, e.Output, index), Literal(e.Value.Elements[i], type.Element())));
						}
					}
					if (due.Key == null)
					{
						lines.AddRange(statements);
						continue;
					}
					lines.Add(new If(new Binary(Op.Equal, new Member(output, "tick"), new Number(due.Key.Value, NumberKind.Unsigned)), statements));
				}
				lines.Add(new Break());
				apply.Add(new Case(State(state.Name), lines));
			}
			if (apply.Count > 0)
			{
				run.Add(Branch(apply));
				run.Add(Gap);
			}
			run.Add(new Do(new Call(Id("Control", "Machine", "Tick"), [output])));

			List<Item> text =
			[
				new Function(Spec.None, new Primitive(E.Primitive.Bool), Then(N(space), name, "Init"), [In("Inputs"), In("Outputs")], [new Return(new Bool(true))]),
				Gap,
				new Function(Spec.None, Of("void"), Then(N(space), name, "Run"), [In("Inputs", "in"), In("Outputs", "out")], run)
			];
			_units.Add(new Unit($"{folder}/{name}.cpp", false, [$"{folder}/{name}.h", CtrlRt.Header("Machine.h")], machine.Trace ? ["cstdio"] : [], text));
		}
	}
}
