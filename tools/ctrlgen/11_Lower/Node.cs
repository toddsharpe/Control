using System.Collections.Generic;
using System.Linq;
using ctrlgen.Emit;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private static string Check(string call) => $"{Error.Macro}({call}, false);";

		private void Node(B.Node node, B.Node host)
		{
			string space = host == null ? $"{ns}::{node.Name}" : $"{ns}::{host.Name}::{node.Name}";
			string folder = space.Replace("::", "/");
			string file = $"{folder}/{node.Name}";
			string physical = host?.Name ?? node.Name;
			List<string> includes = ["runtime/Frame.h", "runtime/Time.h", Header(files.ByPath[vehicle.Enums.First(i => i.Owner == null && i.Name == Frame.NodeIds).File])];
			List<Item> members = [];
			List<Item> binds = [];
			List<Item> inits = [];
			List<Item> runs = [];

			foreach (B.Block block in node.Blocks)
			{
				string name = block.Name;
				string type = $"::{space}::{name}";
				string arguments = "";
				switch (block.Source)
				{
					case C.DefinedBlock defined:
						type = $"::{ns}::Block::{defined.Instance.Resolved.Name}";
						if (defined.Instance.Arguments.Count > 0)
							type += $"<{string.Join(", ", defined.Instance.Arguments.Select(Type))}>";
						includes.Add(Header(files.ByPath[defined.Instance.Resolved.File]));
						if (defined.Instance.Resolved.Params.Count > 0)
							arguments = $"<{Params(defined.Instance)}>";
						break;
					case C.MuxBlock mux:
						type = $"::{ns}::Block::{mux.Definition.Name}<{Type(mux.Type)}>";
						includes.Add(Header(files.ByPath[mux.Definition.File]));
						break;
					case C.CommandsBlock commands:
						type = CommandsBlock;
						arguments = $"<{type}::Params{{ ::{space}::NODE_ID, ::{ns}::Service::{commands.Service.Name}, {Burst(commands)} }}>";
						includes.Add("runtime/Command.h");
						includes.Add(Header(files.ByPath[commands.Service.At.File]));
						break;
					case C.ConsoleBlock console:
						type = ConsoleBlock;
						arguments = $"<{type}::Params{{ ::{space}::NODE_ID, ::{ns}::Service::{console.Service.Name}, {console.Max} }}>";
						includes.Add("runtime/Console.h");
						includes.Add(Header(files.ByPath[console.Service.At.File]));
						break;
					case C.ReceiveBlock receive:
					{
						string service = $"::{ns}::Service::{receive.Service.Name}";
						type = $"{Calc(receive.Message)}::Rx";
						arguments = receive.Service.Shared ? $"<{type}::Params{{ {service} }}>" : $"<{type}::Params{{ {NodeId(host != null || node.Tasks.Any(i => i.Name == receive.Peer) ? physical : receive.Peer)}, {service} }}>";
						includes.Add(Header(files.ByPath[receive.Message.File]));
						includes.Add(Header(files.ByPath[receive.Service.At.File]));
						break;
					}
					case C.SendBlock send:
					{
						type = Calc(send.Message);
						arguments = $"<{type}::Params{{ ::{space}::NODE_ID }}>";
						if (send.Peer != null)
						{
							type += "::Tx";
							arguments = $"<{type}::Params{{ ::{space}::NODE_ID, ::{ns}::Service::{send.Service.Name} }}>";
							includes.Add(Header(files.ByPath[send.Service.At.File]));
						}
						includes.Add(Header(files.ByPath[send.Message.File]));
						break;
					}
					case C.MachineBlock machine:
						includes.Add($"{folder}/{name}.h");
						Machine(block, machine, space, folder);
						break;
					case C.AlarmsBlock alarms:
						includes.Add($"{folder}/{name}.h");
						Alarms(block, alarms, space, folder);
						break;
				}

				Tree read = new();
				foreach (B.Binding input in block.Inputs)
				{
					string flat = input.Local.Replace('.', '_');
					if (input.Items != null)
					{
						List<string> items = [];
						for (int i = 0; i < input.Items.Count; i++)
						{
							B.Binding item = input.Items[i];
							if (item.Constant != null)
							{
								members.Add(L($"static constexpr {Type(item.Type)} {name}_{flat}_{i}_value = {Literal(item.Constant, item.Type)};"));
								items.Add($"&Views::{name}_{flat}_{i}_value");
							}
							else
							{
								items.Add($"&state.{item.Field}{string.Concat(item.Indices.Select(j => $"[{j}]"))}");
							}
						}
						members.Add(L($"const {Type(input.Type)}* {name}_{flat}_list[{items.Count}];"));
						binds.Add(L($".{name}_{flat}_list{{ {string.Join(", ", items)} }}"));
						read.Add(input.Local, $"views.{name}_{flat}_list");
					}
					else if (input.Constant != null)
					{
						members.Add(L($"static constexpr {Type(input.Type)} {name}_{flat}_value{Extents(input.Type)} = {Literal(input.Constant, input.Type)};"));
						read.Add(input.Local, $"Views::{name}_{flat}_value");
					}
					else
					{
						read.Add(input.Local, $"state.{input.Field}{string.Concat(input.Indices.Select(i => $"[{i}]"))}");
					}
				}
				Tree written = new();
				IEnumerable<B.Binding> outputs = block.Outputs;
				if (block.Source is C.CommandsBlock taken)
				{
					if (taken.Commands.Count > 0)
					{
						members.Add(L($"::Control::command_t {name}_table[{taken.Commands.Count}];"));
						binds.Add(new Braces($".{name}_table", CommandTable(taken)));
					}
					written.Add("Table", taken.Commands.Count > 0 ? $"views.{name}_table" : "{}");
					outputs = block.Outputs.Skip(taken.Commands.Count);
				}
				foreach (B.Binding output in outputs)
					written.Add(output.Local, $"state.{output.Field}");

				members.Add(L($"{type}::Inputs {name}_in;"));
				members.Add(L($"{type}::Outputs {name}_out;"));
				binds.Add(L(read.Children.Count == 0 ? $".{name}_in{{}}" : $".{name}_in{{ {Braces(read)} }}"));
				binds.Add(L(written.Children.Count == 0 ? $".{name}_out{{}}" : $".{name}_out{{ {Braces(written)} }}"));
				string init = $"{type}::Init{arguments}(views.{name}_in, views.{name}_out)";
				inits.Add(L(Check(arguments.Length > 0 ? $"({init})" : init)));
				Item run = L($"{type}::Run{arguments}(views.{name}_in, views.{name}_out);");
				if (block.Source is C.DefinedBlock gated && block.Gates.Count > 0)
				{
					runs.Add(L($"if ({string.Join(" && ", block.Gates.Select(i => $"state.{i}"))})"));
					runs.Add(new Indent([run]));
				}
				else
				{
					runs.Add(run);
				}
			}

			Tree state = new();
			foreach (B.Field field in node.Fields)
				state.Add(field.Name, Member(field.Type, field.Name.Split('.')[^1]));
			includes.AddRange(TypeIncludes(node.Fields.Select(i => i.Type)));

			List<Item> header =
			[
				L($"inline constexpr const char* NAME = \"{(host == null ? node.Name : $"{host.Name}.{node.Name}")}\";"),
				Gap,
				L($"inline constexpr Control::node_id_t NODE_ID = {NodeId(physical)};"),
				Gap
			];
			if (host == null)
			{
				header.Add(L($"inline constexpr size_t INDEX = {node.Index};"));
				header.Add(Gap);
			}
			header.Add(L($"inline constexpr Control::nano_t PERIOD = {node.Period};"));
			header.Add(Gap);
			header.Add(new Braces("struct State", Struct(state), ";"));
			header.Add(Gap);
			header.Add(new Braces("struct Views", members, ";"));
			header.Add(Gap);
			header.Add(new Braces("struct Node", [L("static State state;"), Gap, L("static const Views views;"), Gap, L("static bool Init();"), Gap, L("static void Dispatch();")], ";"));
			_units.Add(new Unit($"{file}.h", true, Sorted(includes), ["cstddef", "cstdint"], [new Braces($"namespace {space}", header)]));

			List<Item> source =
			[
				L($"constinit {space}::State {space}::Node::state{{}};"),
				Gap,
				L($"constinit const {space}::Views {space}::Node::views ="),
				new Braces("", Listed(binds), ";"),
				Gap,
				new Braces($"bool {space}::Node::Init()", [.. inits, L("return true;")]),
				Gap,
				new Braces($"void {space}::Node::Dispatch()", runs)
			];
			_units.Add(new Unit($"{file}.cpp", false, [$"{file}.h", Error.Header], [], source));
			if (host == null)
				_units.Add(new Unit($"{folder}/Program.h", true, [$"{file}.h", .. node.Tasks.Select(i => $"{folder}/{i.Name}/{i.Name}.h")], ["tuple"],
					[new Braces("namespace Program", [L($"inline constexpr const char* NAME = ::{space}::NAME;"), L($"using node_t = ::{space}::Node;"), L($"using tasks_t = std::tuple<{string.Join(", ", node.Tasks.Select(i => $"::{space}::{i.Name}::Node"))}>;")])]));
		}
	}
}
