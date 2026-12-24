using System.Collections.Generic;
using System.Linq;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private static Do Check(Expr call) => new(new Call(Id(Error.Macro), [call, new Bool(false)], true));

		private void Node(B.Node node, B.Node host)
		{
			List<string> space = host == null ? [ns, node.Name] : [ns, host.Name, node.Name];
			string folder = string.Join("/", space);
			string file = $"{folder}/{node.Name}";
			string physical = host?.Name ?? node.Name;
			Name local = N(space);
			Name global = Global(space);
			Ident state = Id("state");
			Ident views = Id("views");
			List<string> includes = [CtrlRt.Header("Frame.h"), CtrlRt.Header("Time.h"), Header(files.ByPath[vehicle.Enums.First(i => i.Owner == null && i.Name == Frame.NodeIds).File])];
			List<Item> members = [];
			List<Expr> binds = [];
			List<Item> inits = [];
			List<Item> runs = [];

			foreach (B.Block block in node.Blocks)
			{
				string name = block.Name;
				Name type = Then(global, name);
				List<Arg> arguments = null;
				List<Arg> starts = null;
				switch (block.Source)
				{
					case C.DefinedBlock defined:
						type = Then(Ns("Block"), new Part(defined.Instance.Resolved.Name, defined.Instance.Arguments.Count > 0 ? [.. defined.Instance.Arguments.Select(TypeOf)] : null));
						includes.Add(Header(files.ByPath[defined.Instance.Resolved.File]));
						if (defined.Instance.Resolved.Params.Count > 0)
							arguments = [Params(defined.Instance)];
						break;
					case C.MuxBlock mux:
						type = Then(Ns("Block"), new Part(mux.Definition.Name, [TypeOf(mux.Type)]));
						includes.Add(Header(files.ByPath[mux.Definition.File]));
						break;
					case C.CommandsBlock commands:
					{
						D.File listed = files.ByPath[commands.Set.File];
						type = Global([.. Space(listed), commands.Set.Name]);
						arguments = [new Init(Of(Then(type, "Params")), [Id(Then(global, "NODE_ID")), new Number(Burst(commands))])];
						includes.Add(CtrlRt.Header("Command.h"));
						includes.Add(Header(listed));
						break;
					}
					case C.ReceiveBlock receive:
						type = Then(Calc(receive.Message), "Rx");
						arguments = [new Init(Of(Then(type, "Params")), [NodeId(host != null || node.Tasks.Any(i => i.Name == receive.Peer) ? physical : receive.Peer), Id(Ns("Service", receive.Service.Name))])];
						includes.Add(Header(files.ByPath[receive.Message.File]));
						includes.Add(Header(files.ByPath[receive.Service.At.File]));
						break;
					case C.SendBlock send:
						type = Calc(send.Message);
						arguments = [new Init(Of(Then(type, "Params")), [Id(Then(global, "NODE_ID"))])];
						if (send.Peer != null)
						{
							type = Then(type, "Tx");
							arguments = [new Init(Of(Then(type, "Params")), [Id(Then(global, "NODE_ID")), Id(Ns("Service", send.Service.Name))])];
							includes.Add(Header(files.ByPath[send.Service.At.File]));
						}
						includes.Add(Header(files.ByPath[send.Message.File]));
						break;
					case C.MachineBlock machine:
					{
						D.File listed = files.ByPath[machine.Machine.File];
						type = Global([.. Space(listed), machine.Machine.Name]);
						includes.Add(Header(listed));
						break;
					}
					case C.AlarmsBlock alarms:
					{
						D.File listed = files.ByPath[alarms.Alarms.Set.File];
						type = Global([.. Space(listed), alarms.Alarms.Set.Name]);
						includes.Add(Header(listed));
						if (alarms.Values.Count > 0)
							starts = [new Init(Of(Then(type, "Params")), [.. alarms.Values.Select(i => Literal(i.Start, i.Type))])];
						break;
					}
				}

				Tree<Expr> read = new();
				foreach (B.Binding input in block.Inputs)
				{
					string flat = input.Local.Replace('.', '_');
					if (input.Items != null)
					{
						List<Expr> items = [];
						for (int i = 0; i < input.Items.Count; i++)
						{
							B.Binding item = input.Items[i];
							if (item.Constant != null)
							{
								members.Add(new Variable(Spec.Static | Spec.Constexpr, TypeOf(item.Type), N($"{name}_{flat}_{i}_value"), Literal(item.Constant, item.Type)));
								items.Add(new AddressOf(Id("Views", $"{name}_{flat}_{i}_value")));
							}
							else
							{
								items.Add(new AddressOf(Path(state, item.Field, item.Indices)));
							}
						}
						members.Add(new Variable(Spec.None, new Array(new Pointer(new Const(TypeOf(input.Type))), [items.Count]), N($"{name}_{flat}_list")));
						binds.Add(new Designated($"{name}_{flat}_list", new Init(null, items)));
						read.Add(input.Local, new Member(views, $"{name}_{flat}_list"));
					}
					else if (input.Constant != null)
					{
						members.Add(new Variable(Spec.Static | Spec.Constexpr, Shaped(input.Type), N($"{name}_{flat}_value"), Literal(input.Constant, input.Type)));
						read.Add(input.Local, Id("Views", $"{name}_{flat}_value"));
					}
					else
					{
						read.Add(input.Local, Path(state, input.Field, input.Indices));
					}
				}
				Tree<Expr> written = new();
				IEnumerable<B.Binding> outputs = block.Outputs;
				if (block.Source is C.CommandsBlock taken)
				{
					int own = taken.Commands.Count - taken.Set.Commands.Count;
					foreach (B.Binding output in block.Outputs.Take(taken.Set.Commands.Count))
						written.Add(output.Local, Path(state, output.Field));
					if (own > 0)
					{
						members.Add(new Variable(Spec.None, new Array(Of(Global("Control", "command_t")), [own]), N($"{name}_table")));
						binds.Add(new Designated($"{name}_table", new Init(null, CommandTable(taken), Layout.Lines)));
					}
					written.Add(E.CommandSet.Table, own > 0 ? new Member(views, $"{name}_table") : new Init(null, []));
					outputs = block.Outputs.Skip(taken.Commands.Count);
				}
				foreach (B.Binding output in outputs)
					written.Add(output.Local, Path(state, output.Field));

				members.Add(new Variable(Spec.None, Of(Then(type, "Inputs")), N($"{name}_in")));
				members.Add(new Variable(Spec.None, Of(Then(type, "Outputs")), N($"{name}_out")));
				binds.Add(new Designated($"{name}_in", new Init(null, Items(read))));
				binds.Add(new Designated($"{name}_out", new Init(null, Items(written))));
				starts ??= arguments;
				List<Expr> ends = [new Member(views, $"{name}_in"), new Member(views, $"{name}_out")];
				Expr init = new Call(Id(Then(type, new Part("Init", starts))), ends);
				inits.Add(Check(starts != null ? new Paren(init) : init));
				Item run = new Do(new Call(Id(Then(type, new Part("Run", arguments))), ends));
				if (block.Source is C.DefinedBlock && block.Gates.Count > 0)
					runs.Add(new If(All(Op.And, block.Gates.Select(i => Path(state, i))), [run]));
				else
					runs.Add(run);
			}

			Tree<Item> fields = new();
			foreach (B.Field field in node.Fields)
				fields.Add(field.Name, Field(field.Type, field.Name.Split('.')[^1]));
			includes.AddRange(TypeIncludes(node.Fields.Select(i => i.Type)));

			List<Item> header =
			[
				new Variable(Spec.Inline | Spec.Constexpr, Of("Control", "node_id_t"), N("NODE_ID"), NodeId(physical)),
				Gap,
				new Variable(Spec.Inline | Spec.Constexpr, Of("Control", "nano_t"), N("PERIOD"), new Number(node.Period)),
				Gap,
				new Struct("State", Members(fields)),
				Gap,
				new Struct("Views", members),
				Gap,
				new Struct("Node",
				[
					new Variable(Spec.Static, Of("State"), N("state")),
					Gap,
					new Variable(Spec.Static, new Const(Of("Views")), N("views")),
					Gap,
					new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), []),
					Gap,
					new Function(Spec.Static, Of("void"), N("Dispatch"), [])
				])
			];
			_units.Add(new Unit($"{file}.h", true, Sorted(includes), ["cstddef", "cstdint"], [new Namespace(local, header)]));

			List<Item> source =
			[
				new Variable(Spec.Constinit, Of(Then(local, "State")), Then(local, "Node", "state"), new Init(null, []), true),
				Gap,
				new Variable(Spec.Constinit, new Const(Of(Then(local, "Views"))), Then(local, "Node", "views"), new Init(null, binds, Layout.Lines)),
				Gap,
				new Function(Spec.None, new Primitive(E.Primitive.Bool), Then(local, "Node", "Init"), [], [.. inits, new Return(new Bool(true))]),
				Gap,
				new Function(Spec.None, Of("void"), Then(local, "Node", "Dispatch"), [], runs)
			];
			_units.Add(new Unit($"{file}.cpp", false, [$"{file}.h", Error.Header], [], source));
			if (host == null)
				_units.Add(new Unit($"{folder}/Program.h", true, [$"{file}.h", .. node.Tasks.Select(i => $"{folder}/{i.Name}/{i.Name}.h")], ["tuple"],
					[new Namespace(N("Program"), [new Alias("node_t", Of(Then(global, "Node"))), new Alias("tasks_t", Of(new Name([new Part("std"), new Part("tuple", [.. node.Tasks.Select(i => (Arg)Of(Then(global, i.Name, "Node")))])])))])]));
		}
	}
}
