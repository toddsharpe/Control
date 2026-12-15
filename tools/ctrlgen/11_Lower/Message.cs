using System;
using System.Collections.Generic;
using System.Linq;
using ctrlgen.Emit;
using ctrlgen.Lower;
using C = ctrlgen.CreateBlocks;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private const string Template = "template <Params param>";

		private string Calc(C.Message message) => $"::{Space(files.ByPath[message.File])}::{(message.Telemetry ? "Telemetry" : "Share")}::{message.Name}";

		private static List<Item> Constants(C.Definition frame)
		{
			string Bytes(IEnumerable<byte> bytes) => string.Join(", ", bytes.Select(i => $"0x{i:x2}"));
			return
			[
				L($"static constexpr const char* NAME = \"{frame.Name}\";"),
				L($"static constexpr const char* SCHEMA_TEXT = \"{frame.Schema}\";"),
				L("static constexpr uint8_t SCHEMA[] = {"),
				new Indent(frame.Stream.Chunk(16).Select(i => (Item)L(Bytes(i) + ",")).ToList()),
				L("};"),
				L($"static constexpr Control::hash_t HASH = {{ {Bytes(frame.Hash)} }};"),
				L($"static constexpr uint16_t FRAGMENTS = {frame.Fragments};"),
				L($"static constexpr size_t SIZE = {frame.Size};"),
				L($"static constexpr Control::nano_t PERIOD = {frame.Period};"),
				L($"static constexpr Control::nano_t PHASE = {frame.Phase};")
			];
		}

		private static List<Item> Layout(C.Definition frame, bool put)
		{
			List<Item> lines = [];
			foreach (C.Device device in frame.Devices)
			{
				string field = (put ? "in." : "out.") + device.Name;
				lines.Add(L(device.Bit < 0
					? $"Control::{(put ? "Put" : "Get")}(&frame[{device.Offset}], {field});"
					: $"Control::{(put ? "PutBit" : "GetBit")}(&frame[{device.Offset}], {device.Bit}, {field});"));
			}
			return lines;
		}

		private static Item Spec(string frame) => L($"static constexpr Control::frame_spec_t SPEC = {{ param.Sender, {frame}::HASH, {frame}::SCHEMA, {frame}::FRAGMENTS, {frame}::SIZE }};");

		private static List<Item> Function(string signature, List<Item> body) => [L(Template), new Braces($"static {signature}", body)];

		private static List<Item> Due(C.Message message, string frame)
		{
			List<Item> lines =
			[
				L($"if (in.{BuildModel.CycleTime} % {frame}::PERIOD != {frame}::PHASE)"),
				new Indent([L("return;")])
			];
			if (message.Gates.Count > 0)
			{
				lines.Add(L($"if (!({string.Join(" && ", message.Gates.Select(i => $"in.{i.Value}"))}))"));
				lines.Add(new Indent([L("return;")]));
			}
			lines.Add(Gap);
			return lines;
		}

		private static List<Item> Members(List<Item> views, List<Item> parameters, List<Item> init, List<Item> run, bool writes) =>
		[
			.. views,
			new Braces("struct Params", parameters, ";"),
			Gap,
			.. Function("bool Init(const Inputs&, const Outputs&)", init),
			Gap,
			.. Function($"void Run(const Inputs& in, const Outputs&{(writes ? " out" : "")})", run)
		];

		private void Message(C.Message message)
		{
			if (message.Service == null)
				return;
			D.File file = files.ByPath[message.File];
			string space = Space(file);
			List<Item> frames = [];
			foreach (C.Definition frame in message.Frames)
			{
				if (frames.Count > 0)
					frames.Add(Gap);
				frames.Add(new Braces($"struct {frame.Name}", Constants(frame), ";"));
			}

			List<string> includes = [.. TypeIncludes(message.Devices.Select(i => i.Type)), Error.Header, "runtime/Frame.h", "runtime/Platform.h", "runtime/Time.h", "runtime/Wire.h"];
			List<string> system = ["cstddef", "cstdint"];
			List<Item> calc;
			if (message.Telemetry)
			{
				includes.Add(Header(files.ByPath[message.Service.At.File]));
				calc = Telemetry(message, $"::{space}::Message");
			}
			else if (message.Shared)
			{
				system.Insert(0, "array");
				calc = Shared(message, $"::{space}::Message::{message.Name}");
			}
			else
			{
				includes.Add("runtime/Net.h");
				calc = Share(message, $"::{space}::Message::{message.Name}");
			}
			_units.Add(new Unit(Header(file), true, Sorted(includes), system,
			[
				new Braces($"namespace {space}::Message", frames),
				Gap,
				new Braces($"namespace {space}::{(message.Telemetry ? "Telemetry" : "Share")}", [new Braces($"struct {message.Name}", calc, ";")])
			]));
		}

		private List<Item> Telemetry(C.Message message, string scope)
		{
			List<Item> run = Due(message, $"{scope}::{message.Frames[0].Name}");
			foreach (C.Definition frame in message.Frames)
			{
				string name = $"{scope}::{frame.Name}";
				List<Item> one =
				[
					Spec(name),
					L($"uint8_t frame[{name}::SIZE];"),
					L($"Control::WriteHeader(frame, SPEC, in.{BuildModel.CycleTime}, in.{BuildModel.CycleTime} / {name}::PERIOD);"),
					.. Layout(frame, true),
					L("udp<param>.Write(frame, sizeof(frame));")
				];
				if (message.Frames.Count == 1)
					run.AddRange(one);
				else
					run.Add(new Braces("", one));
			}
			return
			[
				.. Members(Views(message.Sent(), []), [L("Control::node_name_t Sender;")], [L(Check($"udp<param>.Init(::{ns}::Service::{message.Service.Name})")), L("return true;")], run, false),
				Gap,
				new Label("private:"),
				L(Template),
				L("static inline Control::Platform::UdpTx udp;")
			];
		}

		private static List<Item> Taken(string time) =>
		[
			L("out.Receipt.count++;"),
			L($"out.Receipt.time = in.{time};"),
			L("out.Receipt.connected = true;")
		];

		private static List<Item> Stale(string time, string frame) =>
		[
			L($"if (in.{time} - out.Receipt.time >= {frame}::PERIOD)"),
			new Indent([L("out.Receipt.connected = false;")])
		];

		private List<Item> Share(C.Message message, string frame)
		{
			C.Definition layout = message.Frames[0];
			string time = BuildModel.CycleTime;
			List<Item> endpoint = [L("Control::node_name_t Sender;"), L("Net::endpoint_t Service;")];
			List<Item> open = [L("static constexpr Net::endpoint_t ENDPOINT = param.Service;")];
			List<C.Definition> arriving = Arriving(message);
			int largest = arriving.Select(i => i.Size).Append(layout.Size).Max();
			string held = largest > layout.Size ? $"{largest}" : $"{frame}::SIZE";

			List<Item> send =
			[
				.. Due(message, frame),
				Spec(frame),
				L($"uint8_t frame[{frame}::SIZE];"),
				L($"Control::WriteHeader(frame, SPEC, in.{time}, in.{time} / {frame}::PERIOD);"),
				.. Layout(layout, true),
				L("udp<param>.Write(frame, sizeof(frame));")
			];
			List<Item> tx =
			[
				.. Members(Views(message.Sent(), []), endpoint, [.. open, L(Check("udp<param>.Init(ENDPOINT)")), L("return true;")], send, false),
				Gap,
				new Label("private:"),
				L(Template),
				L("static inline Control::Platform::UdpTx udp;")
			];

			List<Item> receive =
			[
				Spec(frame),
				L("uint8_t frame[Control::MAX_FRAME];"),
				L("bool taken = false;"),
				new Braces("for (size_t i = 0; i < FRAMES; i++)",
				[
					L("const size_t length = udp<param>.Read(frame, sizeof(frame));"),
					L("if (length == 0)"),
					new Indent([L("break;")]),
					L("if (!Control::Matches(frame, length, SPEC))"),
					new Braces("", [L("out.Rejected++;"), L("continue;")]),
					.. Layout(layout, false),
					L("out.Receipt.stamp = Control::GetStamp(frame);"),
					L("taken = true;")
				]),
				Gap,
				L("if (taken)"),
				new Braces("", Taken(time)),
				.. Stale(time, frame)
			];
			List<Item> rx =
			[
				.. Members(Views([(time, E.DataType.I64)], message.Taken(false)), endpoint, [.. open, L(Check($"udp<param>.Init(ENDPOINT, FRAMES, {held})")), L("return true;")], receive, true),
				Gap,
				new Label("private:"),
				L($"static constexpr size_t FRAMES = {Frames * Math.Max(1, arriving.Count)};"),
				Gap,
				L(Template),
				L("static inline Control::Platform::UdpRx udp;")
			];
			return [new Braces("struct Tx", tx, ";"), Gap, new Braces("struct Rx", rx, ";")];
		}

		private List<Item> Shared(C.Message message, string frame)
		{
			C.Definition layout = message.Frames[0];
			string time = BuildModel.CycleTime;
			const string link = "link<param.Service>";

			List<Item> publish =
			[
				.. Due(message, frame),
				Spec(frame),
				L($"uint8_t* const frame = {link}.Back().data();"),
				L($"Control::WriteHeader(frame, SPEC, in.{time}, in.{time} / {frame}::PERIOD);"),
				.. Layout(layout, true),
				L($"{link}.Publish();")
			];
			List<Item> tx = Members(Views(message.Sent(), []), [L("Control::node_name_t Sender;"), L("const char* Service;")],
				[L(Check($"{link}.Init(param.Service)")), L("return true;")], publish, false);

			List<Item> take =
			[
				L($"if ({link}.Take())"),
				new Braces("", [L($"const uint8_t* const frame = {link}.Front().data();"), .. Layout(layout, false), L("out.Receipt.stamp = Control::GetStamp(frame);"), .. Taken(time)]),
				.. Stale(time, frame)
			];
			List<Item> rx = Members(Views([(time, E.DataType.I64)], message.Taken(true)), [L("const char* Service;")],
				[L(Check($"{link}.Init(param.Service)")), L($"{link}.Take();"), L("return true;")], take, true);

			return
			[
				new Braces("struct Tx", tx, ";"),
				Gap,
				new Braces("struct Rx", rx, ";"),
				Gap,
				new Label("private:"),
				L("template <const char* service>"),
				L($"static inline Control::Platform::TripleBuffer<std::array<uint8_t, {frame}::SIZE>> link;")
			];
		}
	}
}
