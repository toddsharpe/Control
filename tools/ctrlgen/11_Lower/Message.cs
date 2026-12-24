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
		private Name Calc(C.Message message) => Global([.. Space(files.ByPath[message.File]), message.Telemetry ? "Telemetry" : "Share", message.Name]);

		private static string Runtime(C.Message message) => message.Multi ? "Sampled" : "Telemetry";

		private List<Item> Constants(C.Message frame, bool takes)
		{
			const Spec constant = Spec.Static | Spec.Constexpr;
			static List<Expr> Bytes(IEnumerable<byte> bytes) => [.. bytes.Select(i => (Expr)new Number(i, NumberKind.HexByte))];
			List<Item> lines =
			[
				new Comment(frame.Schema),
				new Variable(constant, new Array(new Primitive(E.Primitive.U8), []), N("SCHEMA"), new Init(null, Bytes(frame.Stream), Layout.Rows, 16)),
				new Variable(constant, Of("Control", "hash_t"), N("HASH"), new Init(null, Bytes(frame.Hash))),
				new Variable(constant, new Primitive(E.Primitive.U16), N("FRAGMENTS"), new Number(frame.Fragments)),
				new Variable(constant, Of("size_t"), N("SIZE"), new Number(frame.Size)),
				new Variable(constant, Of("Control", "nano_t"), N("PERIOD"), new Number(frame.Period)),
				new Variable(constant, Of("Control", "nano_t"), N("PHASE"), new Number(frame.Phase))
			];
			if (frame.Multi)
			{
				lines.Add(new Variable(constant, new Primitive(E.Primitive.U32), N("SAMPLE_PERIOD"), new Number(frame.SamplePeriod)));
				lines.Add(new Variable(constant, Of("size_t"), N("SAMPLES"), new Number(frame.Samples)));
				lines.Add(new Variable(constant, new Array(new Primitive(E.Primitive.U16), []), N("WIDTHS"), new Init(null, [.. frame.Devices.Select(i => (Expr)new Number(i.Type.Size))])));
			}
			if (frame.Telemetry)
			{
				lines.Add(new Variable(constant, Of("Net", "endpoint_t"), N("SERVICE"), Id(Ns("Service", frame.Service.Name))));
			}
			else if (!frame.Local && takes)
			{
				lines.Add(new Variable(constant, Of("size_t"), N("RX_FRAMES"), new Number(Frames)));
				lines.Add(new Variable(constant, Of("size_t"), N("RX_SIZE"), new Number(Largest(frame))));
			}
			return lines;
		}

		private List<Item> Fields(IEnumerable<(string Local, E.DataType Type)> fields, bool constant)
		{
			Tree<Item> tree = new();
			foreach ((string local, E.DataType type) in fields)
				tree.Add(local, Reference(type, local.Split('.')[^1], constant));
			return Members(tree);
		}

		private static List<Item> Packing(IEnumerable<C.Device> devices, bool put) =>
			[.. devices.Select(i => (Item)new Do(new Call(Id("Control", put ? "Put" : "Get"), [new AddressOf(new Index(Id("payload"), i.Offset - Frame.HeaderSize)), Path(Id(put ? "in" : "out"), i.Name)])))];

		private List<Item> Codec(C.Message message, bool sends, bool takes)
		{
			Type bytes = new Primitive(E.Primitive.U8);
			takes &= !message.Telemetry;
			List<Item> items = [];
			if (sends)
				items.AddRange([Gap, new Struct("Sent", Fields(message.Sent(), true))]);
			if (takes)
				items.AddRange([Gap, new Struct("Taken", Fields(message.Taken(), false))]);
			if (sends && message.Gates.Count > 0)
				items.AddRange([Gap, new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Gate"), [In("Sent", "in")], [new Return(All(Op.And, message.Gates.Select(i => Path(Id("in"), i.Value))))])]);
			if (sends)
				items.AddRange([Gap, new Function(Spec.Static, Of("void"), N("Pack"), [new Param(new Pointer(bytes, true), "payload"), In("Sent", "in")], Packing(message.Devices, true))]);
			if (takes)
				items.AddRange([Gap, new Function(Spec.Static, Of("void"), N("Unpack"), [new Param(new Pointer(new Const(bytes), true), "payload"), In("Taken", "out")], Packing(message.Devices, false))]);
			return items;
		}

		private void Message(List<C.Message> messages)
		{
			C.Message first = messages[0];
			if (first.Service == null)
				return;
			if (!first.Telemetry)
			{
				Share(first);
				return;
			}
			D.File file = files.ByPath[first.File];
			List<string> space = Space(file);
			string runtime = first.Multi ? CtrlRt.Header("Multi.h") : CtrlRt.Header("Telemetry.h");
			List<string> includes = [.. TypeIncludes(messages.SelectMany(i => i.Devices).Select(i => i.Type)), CtrlRt.Header("Frame.h"), runtime, CtrlRt.Header("Time.h"), CtrlRt.Header("Net.h"), Header(files.ByPath[first.Service.At.File])];
			List<Item> structs = [];
			foreach (C.Message message in messages)
			{
				if (structs.Count > 0)
					structs.Add(Gap);
				structs.Add(new Struct(message.Name, [.. Constants(message, false), .. Codec(message, true, false)]));
			}
			List<Item> aliases = [.. messages.Select(i => (Item)new Alias(i.Name, Of(new Name([new Part("Control"), new Part(Runtime(i), [Of(Global([.. space, "Message", i.Name]))])]))))];
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstddef", "cstdint"],
			[
				new Namespace(N([.. space, "Message"]), structs),
				Gap,
				new Namespace(N([.. space, "Telemetry"]), aliases)
			]));
		}

		private void Share(C.Message share)
		{
			D.File file = files.ByPath[share.File];
			bool memory = share.Local;
			bool sends = side != Side.Rx;
			bool takes = side != Side.Tx;
			Ident input = Id("in");
			Ident output = Id("out");
			Ident param = Id("param");
			Ident frame = Id("frame");
			Ident taken = Id("taken");
			Expr bytes = new Member(frame, "bytes");
			Expr time = new Member(input, "cycle_time");
			Ident link = Id(new Name([new Part(memory ? Buffer : Udp, [param])]));
			Ident spec = Id(new Name([new Part(FrameSpec, [param])]));
			List<Param> template = [new Param(Of("Params"), "param")];
			Type Frame(string size) => Of(new Name([new Part("Control"), new Part("frame_t", [Id(size)])]));
			Expr Payload() => new AddressOf(new Subscript(bytes, Id("Control", "HEADER_SIZE")));
			Expr Counted(string field) => new Member(output, field);
			Struct Params() => new("Params", [new Variable(Spec.None, Of("Control", "node_id_t"), N("Sender")), new Variable(Spec.None, memory ? new Pointer(new Const(Of("char"))) : Of("Net", "endpoint_t"), N("Service"))]);
			Variable Specified() => new(Spec.Static | Spec.Constexpr, Of("Control", "frame_spec_t"), N(FrameSpec), new Init(null, [new Member(param, "Sender"), Id("HASH"), Id("SCHEMA"), Id("FRAGMENTS"), Id("SIZE")]), Template: template);
			Variable Linked(string end) => new(Spec.Static | Spec.Inline, memory ? Of(new Name([new Part("Control"), new Part("Platform"), new Part("TripleBuffer", [Frame("SIZE")])])) : Of("Control", "Platform", end), N(memory ? Buffer : Udp), Template: template);
			Expr Open(params List<Expr> sizes) => new Call(new Member(link, "Init"), [new Member(param, "Service"), .. sizes]);

			Expr idle = new Binary(Op.NotEqual, new Binary(Op.Mod, time, Id("PERIOD")), Id("PHASE"));
			if (share.Gates.Count > 0)
				idle = new Binary(Op.Or, idle, new Not(new Call(Id("Gate"), [input])));
			List<Item> send =
			[
				new Comment(share.Gates.Count > 0 ? "Step 1: send only in the cycle the share's phase picks in each of its periods, and only while its gates hold" : "Step 1: send only in the cycle the share's phase picks in each of its periods", true),
				new If(idle, [new Return(null)]),
				Gap,
				new Comment(memory ? "Step 2: write the frame's header into the buffer's back slot, and pack the sender's fields after it" : "Step 2: write the frame's header, and pack the sender's fields after it", true),
				memory ? new Variable(Spec.None, new Ref(Frame("SIZE")), N("frame"), new Call(new Member(link, "Back"), [])) : new Variable(Spec.None, Frame("SIZE"), N("frame")),
				new Do(new Call(Id("Control", "WriteHeader"), [bytes, spec, time, new Binary(Op.Div, time, Id("PERIOD"))])),
				new Do(new Call(Id("Pack"), [Payload(), input])),
				Gap,
				new Comment(memory ? "Step 3: publish the slot to the receiver" : "Step 3: send the frame", true),
				new Do(memory ? new Call(new Member(link, "Publish"), []) : new Call(new Member(link, "Write"), [bytes, Id("SIZE")]))
			];
			List<Item> tx =
			[
				new Alias("Inputs", Of("Sent")),
				Gap,
				new Struct("Outputs", []),
				Gap,
				Params(),
				Gap,
				new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs")], [Check(Open()), new Return(new Bool(true))], template),
				Gap,
				new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs", "in"), In("Outputs")], send, template),
				Gap,
				Specified(),
				Gap,
				Linked("UdpTx")
			];

			List<Item> keep =
			[
				new Do(new Call(Id("Unpack"), [Payload(), output])),
				new Assign(Counted("rx_stamp"), new Call(Id("Control", "Stamp"), [bytes])),
				new Assign(taken, new Bool(true))
			];
			Expr matches = new Call(Id("Control", "Matches"), [bytes, memory ? Id("SIZE") : Id("length"), spec]);
			Item reject = new Do(new Increment(Counted(C.Message.Rejected)));
			List<Item> receive = [new Variable(Spec.None, new Primitive(E.Primitive.Bool), N("taken"), new Bool(false))];
			if (memory)
			{
				receive.Add(Gap);
				receive.Add(new Comment("Step 1: take the frame the sender published last, when it published one since the last cycle, and unpack it into the receiver's fields, counting it rejected when it is not this share from its sender", true));
				receive.Add(new If(new Call(new Member(link, "Take"), []),
				[
					new Variable(Spec.None, new Ref(new Const(Frame("SIZE"))), N("frame"), new Call(new Member(link, "Front"), [])),
					new If(matches, keep, [reject])
				]));
			}
			else
			{
				List<Item> loop =
				[
					new Comment("Step 1: read the next frame that arrived, at most RX_FRAMES a cycle, stopping when none did, and count one that is not this share from its sender rejected", true),
					new Variable(Spec.None, Frame("RX_SIZE"), N("frame")),
					new Variable(Spec.None, new Const(Of("size_t")), N("length"), new Call(new Member(link, "Read"), [bytes, Id("RX_SIZE")])),
					new If(new Binary(Op.Equal, Id("length"), new Number(0)), [new Break()]),
					new If(new Not(matches), [reject, new Continue()]),
					Gap,
					new Comment("Step 2: unpack the frame into the receiver's fields and keep its stamp, a later frame of the cycle over an earlier one", true),
					.. keep
				];
				receive.Add(new For(new Variable(Spec.None, Of("size_t"), N("i"), new Number(0)), new Binary(Op.Less, Id("i"), Id("RX_FRAMES")), new Increment(Id("i")), loop));
			}
			receive.Add(Gap);
			receive.Add(new Comment($"Step {(memory ? 2 : 3)}: count the cycle a frame was taken in, and call the share disconnected once a period passes without one", true));
			receive.Add(new If(taken, [new Do(new Increment(Counted("rx_count"))), new Assign(Counted("rx_time"), time), new Assign(Counted("rx_connected"), new Bool(true))]));
			receive.Add(new If(new Binary(Op.GreaterEqual, new Binary(Op.Sub, time, Counted("rx_time")), Id("PERIOD")), [new Assign(Counted("rx_connected"), new Bool(false))]));

			List<Item> opened = [Check(memory ? Open() : Open(Id("RX_FRAMES"), Id("RX_SIZE")))];
			if (memory)
				opened.Add(new Do(new Call(new Member(link, "Take"), [])));
			List<Item> rx =
			[
				new Struct("Inputs", [new Variable(Spec.None, new Ref(new Const(Of("Control", "nano_t"))), N("cycle_time"))]),
				Gap,
				new Alias("Outputs", Of("Taken")),
				Gap,
				Params(),
				Gap,
				new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Init"), [In("Inputs"), In("Outputs")], [.. opened, new Return(new Bool(true))], template),
				Gap,
				new Function(Spec.Static, Of("void"), N("Run"), [In("Inputs", "in"), In("Outputs", "out")], receive, template),
				Gap,
				Specified(),
				Gap,
				Linked("UdpRx")
			];

			List<string> includes = [.. TypeIncludes(share.Devices.Select(i => i.Type)), CtrlRt.Header("Error.h"), CtrlRt.Header("Frame.h"), CtrlRt.Header("Platform.h"), CtrlRt.Header("Time.h")];
			if (!memory)
				includes.Add(CtrlRt.Header("Net.h"));
			List<Item> body = [.. Constants(share, takes), .. Codec(share, sends, takes)];
			if (sends)
				body.AddRange([Gap, new Struct("Tx", tx)]);
			if (takes)
				body.AddRange([Gap, new Struct("Rx", rx)]);
			_units.Add(new Unit(Lower.Header(file, ns, side), true, Sorted(includes), ["cstddef", "cstdint"], [new Namespace(N([.. Space(file), "Share"]), [new Struct(share.Name, body)])]));
		}
	}
}
