using System.Collections.Generic;
using System.Linq;
using ctrlgen.Lower;
using C = ctrlgen.CreateBlocks;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private const int Frames = 2;

		private const string Udp = "udp";

		private IEnumerable<C.Block> Blocks => vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source);

		private static bool Same(E.Service one, E.Service other) => !one.Local && !other.Local && one.Port == other.Port && one.Address.SequenceEqual(other.Address);

		private int Burst(C.CommandsBlock commands) =>
			System.Math.Max(Frames, Blocks.Sum(i => i is C.CommandsBlock other && Same(other.Service, commands.Service) ? other.Commands.Count : 0));

		private int Largest(C.Message message)
		{
			List<E.Service> services = [.. Blocks.Select(i => i is C.ReceiveBlock receive && receive.Message.File == message.File ? receive.Service : null).Where(i => i != null)];
			return Blocks.SelectMany(i => i is C.SendBlock send && services.Any(j => Same(send.Service, j)) ? send.Message.Burst : []).Append(message.Size).Max();
		}

		private static Init Endpoint(E.Service service) =>
			new(null, [new Call(Id("Net", "ipv4_addr_t"), [.. service.Address.Select(i => (Expr)new Number(i))]), new Number(service.Port)]);

		//A set alone, whose block takes the commands its file lists; a node's takes every command of the node, those its blocks and alarms add among them.
		private void CommandSet(E.CommandSet set) =>
			CommandSet(set, [.. set.Commands.Select(i => new C.Command(i.Name, i.Type, C.Schema.CommandHash(i.Name), i.At))], N(ns, set.Name), Header(files.ByPath[set.File]));

		private void CommandSet(E.CommandSet set, List<C.Command> commands, Name space, string header)
		{
			static List<Item> Nest(List<(string[] Parts, ulong Hash)> commands, int at)
			{
				List<Item> items = [];
				foreach (IGrouping<string, (string[] Parts, ulong Hash)> named in commands.GroupBy(i => i.Parts[at]))
				{
					(string[] parts, ulong hash) = named.First();
					Item item = parts.Length == at + 1
						? new Variable(Spec.Static | Spec.Constexpr, new Primitive(E.Primitive.U64), N(named.Key), new Number(hash, NumberKind.HexUnsigned))
						: new Struct(named.Key, Nest([.. named], at + 1));
					if (items.Count > 0 && (item is Struct || items[^1] is Struct))
						items.Add(Gap);
					items.Add(item);
				}
				return items;
			}

			E.Service service = vehicle.Services.First(i => i.Name == set.Service);
			Ident output = Id("out");
			Ident command = Id("command");
			Ident param = Id("param");
			Ident udp = Id(new Name([new Part(Udp, [param])]));
			Name read = N("Control", "command_read_e");
			Type frame = Of("Control", "command_frame_t");
			List<Param> template = [new Param(Of("Params"), "param")];

			List<Item> body = [new Variable(Spec.Static | Spec.Constexpr, Of("Net", "endpoint_t"), N(Lower.Service), Id(Ns(service.Name))), Gap];
			if (commands.Count > 0)
				body.AddRange([new Struct(Lower.Hash, Nest([.. commands.Select(i => (i.Field.Split('.'), i.Hash))], 0)), Gap]);

			Tree<Item> written = new();
			List<(string Path, E.DataType Type)> outputs = [.. commands.Select(i => (i.Field, i.Type)), .. C.CommandsBlock.Kept];
			foreach ((string path, E.DataType type) in outputs)
				written.Add(path, Reference(type, path.Split('.')[^1], false));
			body.AddRange([new Struct("Inputs", []), Gap, .. Listing(outputs.Select(i => (i.Path, i.Type.ToString()))), new Struct("Outputs", Members(written.Sorted())), Gap]);
			body.AddRange([new Struct("Params", [new Variable(Spec.None, Of("size_t"), N("Frames"))]), Gap]);
			body.AddRange([new Variable(Spec.Static | Spec.Inline, Of("Platform", "UdpRx"), N(Udp), Template: template), Gap]);

			Expr open = new Call(new Member(udp, "Init"), [Id(Lower.Service), new Member(param, "Frames"), Id("Control", "COMMAND_SIZE")]);
			Item stamp = new Assign(new Member(output, C.NodeId.Local), new Call(Id("Platform", "GetNodeId"), []));
			body.Add(new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs", "out")], [stamp, Check(open), new Return(new Bool(true))], template));
			body.Add(Gap);

			Return refused = new(new Bool(false));
			List<Case> cases = [.. commands.Select(i => new Case(Id(Then(N(Lower.Hash), i.Field.Split('.'))), [new Return(new Call(Id("Control", "TakeCommand"),
				[command, Path(output, i.Field), .. i.Type.Enum == null ? [] : (Expr[])[Id(Then(Scoped(i.Type.Enum), $"last_{i.Type.Enum.Name}"))]]))]))];
			bool any = cases.Count > 0;
			body.Add(new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Take"), [new Param(new Ref(new Const(frame)), any ? "command" : null), In("Outputs", any ? "out" : null)],
				any ? [new Switch(new Member(command, "hash"), [.. cases, new Case(null, [refused])])] : [refused]));
			body.Add(Gap);

			Ident got = Id("read");
			List<Item> loop =
			[
				new Comment("Step 1: read the next frame that arrived, stopping when none did, and count one that is no command", true),
				new Variable(Spec.None, frame, N("command")),
				new Variable(Spec.None, new Const(Of(read)), N("read"), new Call(Id("Control", "ReadCommand"), [udp, command])),
				new If(new Binary(Op.Equal, got, Id(Then(read, "None"))), [new Break()]),
				new If(new Binary(Op.Equal, got, Id(Then(read, "Rejected"))), [new Do(new Increment(new Member(output, C.Message.Rejected))), new Continue()]),
				Gap,
				new Comment("Step 2: leave a command for another node", true),
				new If(new Binary(Op.NotEqual, new Member(command, "node"), new Member(output, C.NodeId.Local)), [new Continue()]),
				Gap,
				new Comment("Step 3: set the output the command's hash names, when its type code matches, and count the command taken or refused", true),
				new If(new Call(Id("Take"), [command, output]), [new Do(new Increment(new Member(output, C.CommandsBlock.Counts[0])))], [new Do(new Increment(new Member(output, C.CommandsBlock.Counts[1])))])
			];
			Variable counter = new(Spec.None, Of("size_t"), N("i"), new Number(0));
			body.Add(new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs"), In("Outputs", "out")],
				[new For(counter, new Binary(Op.Less, Id("i"), new Member(param, "Frames")), new Increment(Id("i")), loop)], template));

			List<string> includes = [CtrlRt.Header("Commanding.h"), CtrlRt.Header("Frame.h"), CtrlRt.Header("Net.h"), CtrlRt.Header("Platform.h"), Error.Header, Header(files.ByPath[service.At.File]), .. TypeIncludes(commands.Select(i => i.Type))];
			_units.Add(new Unit(header, true, Sorted(includes), ["cstddef", "cstdint"], [Space(space, body)]));
		}
	}
}
