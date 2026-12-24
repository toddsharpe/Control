using System.Collections.Generic;
using System.Linq;
using ctrlgen.Lower;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private void Machine(E.Machine machine)
		{
			D.File file = files.ByPath[machine.File];
			string name = machine.Name;
			Name states = Scoped(machine.StateEnum);
			Name commands = Scoped(machine.CommandEnum);
			Ident input = Id("in");
			Ident output = Id("out");
			Expr pending = new Member(output, "pending");
			Expr State(string state) => Id(Then(states, state));
			Expr Command(string command) => Id(Then(commands, command));

			Switch Branch(List<Case> cases) => new(new Member(output, "current_state"), [.. cases, new Case(null, [new Break()])]);

			int steps = 0;
			Comment Step(string what) => new($"Step {++steps}: {what}", true);

			List<Item> run = [Step("stamp the state's entry time on its first cycle"), new Do(new Call(Id("Control", "Machine", "Enter"), [input, output])), Gap];
			List<Case> raise = [];
			foreach (E.State state in machine.States)
			{
				List<E.Trigger> applicable = machine.Triggers.Where(i => state.Transitions.Any(j => j.Command == i.Command)).ToList();
				if (applicable.Count == 0)
					continue;
				If chain = null;
				foreach (E.Trigger trigger in Enumerable.Reverse(applicable))
				{
					List<Expr> tests = trigger.Conditions.Select(i => (Expr)new Binary(Compare(i.Op), Path(input, i.Field), Literal(i.Value, i.Type))).ToList();
					chain = new If(All(trigger.Any ? Op.Or : Op.And, tests), [new Assign(pending, Command(trigger.Command))], chain == null ? null : [chain]);
				}
				raise.Add(new Case(State(state.Name), [chain, new Break()]));
			}
			if (raise.Count > 0)
			{
				run.Add(Step("raise the command of the first trigger that holds, when none is pending"));
				run.Add(new If(new Binary(Op.Equal, pending, Command(Lower.Noop)), [Branch(raise)]));
				run.Add(Gap);
			}

			List<Case> move = [];
			foreach (E.State state in machine.States.Where(i => i.Transitions.Count > 0))
			{
				List<Item> lines = [];
				foreach (E.Transition transition in state.Transitions)
				{
					List<Item> moved = [new Do(new Call(Id("Control", "Machine", "Move"), [input, output, State(transition.Target)]))];
					if (machine.Trace)
						moved.Add(new Do(new Call(Id("printf"), [new Text($"{name}: {state.Name} -> {transition.Target} on {transition.Command}\n")])));
					lines.Add(new If(new Binary(Op.Equal, pending, Command(transition.Command)), moved));
				}
				lines.Add(new Break());
				move.Add(new Case(State(state.Name), lines));
			}
			run.Add(Step(move.Count > 0 ? "move to the state the pending command leads to, then clear the command" : "clear the pending command"));
			if (move.Count > 0)
				run.Add(Branch(move));
			run.Add(new Assign(pending, Command(Lower.Noop)));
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
				run.Add(Step("enable the blocks of the current state's phase"));
				run.Add(Branch(enable));
				run.Add(Gap);
			}

			List<Case> apply = [];
			foreach (E.State state in machine.States.Where(i => i.Events.Count > 0))
			{
				List<Item> lines = [];
				foreach (IGrouping<long?, E.Event> due in state.Events.GroupBy(i => i.Time))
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
					lines.Add(new If(due.Key.Value == 0 ? new Binary(Op.Equal, new Member(output, "tick"), new Number(0, NumberKind.Unsigned)) : new Call(Id("Control", "Machine", "Due"), [input, output, new Number(due.Key.Value)]), statements));
				}
				lines.Add(new Break());
				apply.Add(new Case(State(state.Name), lines));
			}
			if (apply.Count > 0)
			{
				run.Add(Step("run the current state's sequence entries that are due"));
				run.Add(Branch(apply));
				run.Add(Gap);
			}
			run.Add(Step("count the cycle in the state and record its time"));
			run.Add(new Do(new Call(Id("Control", "Machine", "Tick"), [input, output])));

			List<Item> body = Views(machine.Read(), machine.Written());
			body.Add(new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs")], [new Return(new Bool(true))]));
			body.Add(Gap);
			body.Add(new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs", "in"), In("Outputs", "out")], run));
			List<E.DataType> types = [.. machine.Inputs.Concat(machine.Outputs).Select(i => i.Type)];
			List<string> machines = Sorted(TypeIncludes(types.Where(i => i.Alias == null && i.Enum != null && i.Enum.File != machine.File && files.ByPath[i.Enum.File].Kind == "sm")));
			List<string> includes = Sorted([CtrlRt.Header("Machine.h"), .. TypeIncludes(types).Where(i => i != Header(file) && !machines.Contains(i))]);
			List<string> system = machine.Trace ? ["cstdint", "cstdio", "string_view"] : ["cstdint", "string_view"];
			List<Item> enums = Enums(vehicle.Enums.Where(i => i.File == machine.File));
			List<Item> items = machines.Count == 0
				? [new Namespace(N(Space(file)), [.. enums, Gap, new Struct(name, body)])]
				: [new Namespace(N(Space(file)), enums), Gap, .. machines.Select(i => (Item)new Include(i)), Gap, new Namespace(N(Space(file)), [new Struct(name, body)])];
			_units.Add(new Unit(Header(file), true, includes, system, items));
		}
	}
}
