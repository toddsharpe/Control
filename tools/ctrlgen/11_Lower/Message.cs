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
		private Name Calc(C.Message message) => Ns(message.Name);

		private static Name Runtime(C.Message message) => message.Telemetry
			? new Name([new Part("Control"), new Part(message.Multi ? "Sampled" : "Telemetry", [Of(Lower.Frame)])])
			: new Name([new Part("Control"), new Part("Share", [Of(Lower.Frame), Of("Control", message.Local ? "Memory" : "Socket")])]);

		private static List<Item> Ends(C.Message message, bool sends, bool takes)
		{
			if (message.Telemetry)
				return [new Alias("Tx", Of(Runtime(message)))];
			List<Item> ends = [];
			if (sends)
				ends.Add(new Alias("Tx", Of(Then(Runtime(message), "Tx"))));
			if (takes)
				ends.Add(new Alias("Rx", Of(Then(Runtime(message), "Rx"))));
			return ends;
		}

		private List<Item> Constants(C.Message frame, bool takes)
		{
			const Spec constant = Spec.Static | Spec.Constexpr;
			static List<Expr> Bytes(IEnumerable<byte> bytes) => [.. bytes.Select(i => (Expr)new Number(i, NumberKind.HexByte))];
			List<Item> lines =
			[
				new Comment(string.Join('\n', frame.Schema.Split(';')), true),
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
				lines.Add(new Variable(constant, Of("Net", "endpoint_t"), N("SERVICE"), Id(Ns(frame.Service.Name))));
			else if (!frame.Local && takes)
				lines.Add(new Variable(constant, Of("size_t"), N("RX_SIZE"), new Number(Largest(frame))));
			return lines;
		}

		private List<Item> Fields(IEnumerable<(string Local, E.DataType Type)> fields, bool constant)
		{
			Tree<Item> tree = new();
			foreach ((string local, E.DataType type) in fields)
				tree.Add(local, Reference(type, local.Split('.')[^1], constant));
			return Members(tree.Sorted());
		}

		private static List<Item> Packing(IEnumerable<C.Device> devices, bool put) =>
			[.. devices.Select(i => (Item)new Do(new Call(Id("Control", put ? "Put" : "Get"), [new AddressOf(new Index(Id("payload"), i.Offset - Frame.HeaderSize)), Path(Id(put ? "in" : "out"), i.Name)])))];

		private List<Item> Codec(C.Message message, bool sends, bool takes)
		{
			Type bytes = new Primitive(E.Primitive.U8);
			takes &= !message.Telemetry;
			List<Item> items = [];
			if (sends)
				items.AddRange([Gap, .. Listing(message.Sent().Select(i => (i.Local, i.Type.ToString()))), new Struct("Inputs", Fields(message.Sent(), true))]);
			if (takes)
				items.AddRange([Gap, .. Listing(message.Taken().Select(i => (i.Local, i.Type.ToString()))), new Struct("Outputs", Fields(message.Taken(), false))]);
			else if (message.Telemetry)
				items.AddRange([Gap, .. Listing([(C.NodeId.Local, C.NodeId.Type.ToString())]), new Struct("Outputs", Fields([(C.NodeId.Local, C.NodeId.Type)], false))]);
			if (sends && message.Gates.Count > 0)
				items.AddRange([Gap, new Function(Spec.Static, new Primitive(E.Primitive.Bool), N("Gate"), [In("Inputs", "in")], [new Return(All(Op.And, message.Gates.Select(i => Path(Id("in"), i.Value))))])]);
			if (sends)
				items.AddRange([Gap, new Function(Spec.Static, Of("void"), N("Pack"), [new Param(new Pointer(bytes, true), "payload"), In("Inputs", "in")], Packing(message.Devices, true))]);
			if (takes)
				items.AddRange([Gap, new Function(Spec.Static, Of("void"), N("Unpack"), [new Param(new Pointer(new Const(bytes), true), "payload"), In("Outputs", "out")], Packing(message.Devices, false))]);
			return items;
		}

		private void Message(List<C.Message> messages)
		{
			C.Message first = messages[0];
			if (first.Service == null)
				return;
			D.File file = files.ByPath[first.File];
			bool sends = first.Telemetry || side != Side.Rx;
			bool takes = !first.Telemetry && side != Side.Tx;
			List<string> includes = [.. TypeIncludes(messages.SelectMany(i => i.Devices).Select(i => i.Type)), CtrlRt.Header("Frame.h"), CtrlRt.Header(first.Telemetry ? "Telemetry.h" : "Share.h"), CtrlRt.Header("Time.h")];
			if (first.Telemetry)
				includes.AddRange([CtrlRt.Header("Net.h"), Header(files.ByPath[first.Service.At.File])]);
			List<Item> structs = [];
			foreach (C.Message message in messages)
			{
				if (structs.Count > 0)
					structs.Add(Gap);
				structs.Add(Space(message.Name, [new Struct(Lower.Frame, [.. Constants(message, takes), .. Codec(message, sends, takes)]), Gap, .. Ends(message, sends, takes)]));
			}
			_units.Add(new Unit(first.Telemetry ? Header(file) : Lower.Header(file, Root, side), true, Sorted(includes), ["cstddef", "cstdint"], structs));
		}
	}
}
