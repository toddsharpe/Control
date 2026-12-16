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

		private const string Aligned = "alignas(Control::devices_header_t)";

		private string Calc(C.Message message) => $"::{Space(files.ByPath[message.File])}::{(message.Telemetry ? "Telemetry" : "Share")}::{message.Name}";

		private static List<Item> Constants(C.Message frame)
		{
			string Bytes(IEnumerable<byte> bytes) => string.Join(", ", bytes.Select(i => $"0x{i:x2}"));
			List<Item> sampled = !frame.Multi ? [] :
			[
				L($"static constexpr uint32_t SAMPLE_PERIOD = {frame.SamplePeriod};"),
				L($"static constexpr size_t SAMPLES = {frame.Samples};"),
				L($"static constexpr uint16_t WIDTHS[] = {{ {string.Join(", ", Widths(frame.Parts[0]))} }};")
			];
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
				L($"static constexpr Control::nano_t PHASE = {frame.Phase};"),
				.. sampled
			];
		}

		private static IEnumerable<int> Widths(C.Part sample)
		{
			int bits = sample.Devices.Count(i => i.Bit >= 0);
			return sample.Devices.Where(i => i.Bit < 0).Select(i => i.Type.Size).Concat(Enumerable.Repeat(1, (bits + 7) / 8));
		}

		private static List<Item> Layout(C.Part frame, bool put, string bytes = "frame", int origin = 0)
		{
			List<Item> lines = [];
			foreach (C.Device device in frame.Devices)
			{
				string field = (put ? "in." : "out.") + device.Name;
				lines.Add(L(device.Bit < 0
					? $"Control::{(put ? "Put" : "Get")}(&{bytes}[{device.Offset - origin}], {field});"
					: $"Control::{(put ? "PutBit" : "GetBit")}(&{bytes}[{device.Offset - origin}], {device.Bit}, {field});"));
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
			List<string> includes = [.. TypeIncludes(message.Devices.Select(i => i.Type)), Error.Header, "runtime/Frame.h", "runtime/Platform.h", "runtime/Time.h", "runtime/Wire.h"];
			List<string> system = ["cstddef", "cstdint"];
			List<Item> calc;
			if (message.Telemetry)
			{
				includes.Add(Header(files.ByPath[message.Service.At.File]));
				if (message.Multi)
					includes.Add("runtime/Multi.h");
				calc = message.Multi ? Sampled(message, $"::{space}::Message::{message.Name}") : Telemetry(message, $"::{space}::Message::{message.Name}");
			}
			else if (message.Shared)
			{
				calc = Shared(message, $"::{space}::Message::{message.Name}");
			}
			else
			{
				includes.Add("runtime/Net.h");
				calc = Share(message, $"::{space}::Message::{message.Name}");
			}
			_units.Add(new Unit(Header(file), true, Sorted(includes), system,
			[
				new Braces($"namespace {space}::Message", [new Braces($"struct {message.Name}", Constants(message), ";")]),
				Gap,
				new Braces($"namespace {space}::{(message.Telemetry ? "Telemetry" : "Share")}", [new Braces($"struct {message.Name}", calc, ";")])
			]));
		}

		private List<Item> Telemetry(C.Message message, string frame)
		{
			string time = BuildModel.CycleTime;
			List<Item> run = [.. Due(message, frame), Spec(frame)];
			for (int i = 0; i < message.Parts.Count; i++)
			{
				bool whole = message.Parts.Count == 1;
				List<Item> one =
				[
					L($"{Aligned} uint8_t frame[{(whole ? $"{frame}::SIZE" : $"{message.Parts[i].Size}")}];"),
					L($"Control::WriteHeader(frame, SPEC, in.{time}, in.{time} / {frame}::PERIOD{(whole ? "" : $", {i}, {message.Parts.Count}")});"),
					.. Layout(message.Parts[i], true),
					L("udp<param>.Write(frame, sizeof(frame));")
				];
				if (whole)
					run.AddRange(one);
				else
					run.Add(new Braces("", one));
			}
			return
			[
				.. Members(Views(message.Sent(), []), [L("Control::node_id_t Sender;")], [L(Check($"udp<param>.Init(::{ns}::Service::{message.Service.Name})")), L("return true;")], run, false),
				Gap,
				new Label("private:"),
				L(Template),
				L("static inline Control::Platform::UdpTx udp;")
			];
		}

		private List<Item> Sampled(C.Message message, string frame)
		{
			string time = BuildModel.CycleTime;
			const string held = "samples<param>";
			string send = $"{held}.Send(SPEC, udp<param>);";
			List<Item> run =
			[
				L($"if (in.{time} % {frame}::SAMPLE_PERIOD != {frame}::PHASE % {frame}::SAMPLE_PERIOD)"),
				new Indent([L("return;")]),
				Gap,
				L($"static constexpr Control::multi_spec_t SPEC = {{ param.Sender, {frame}::HASH, {frame}::SCHEMA, {frame}::FRAGMENTS, {frame}::SAMPLE_PERIOD, {frame}::WIDTHS }};")
			];
			if (message.Gates.Count > 0)
			{
				run.Add(L($"if (!({string.Join(" && ", message.Gates.Select(i => $"in.{i.Value}"))}))"));
				run.Add(new Braces("", [L(send), L("return;")]));
			}
			run.AddRange(
			[
				Gap,
				L($"uint8_t sample[{frame}::SIZE - Control::HEADER_SIZE];"),
				.. Layout(message.Parts[0], true, "sample", Frame.HeaderSize),
				L($"{held}.Take(sample, in.{time}, SPEC, udp<param>);"),
				L($"if (in.{time} % {frame}::PERIOD == {frame}::PHASE)"),
				new Indent([L(send)])
			]);
			return
			[
				.. Members(Views(message.Sent(), []), [L("Control::node_id_t Sender;")], [L(Check($"udp<param>.Init(::{ns}::Service::{message.Service.Name})")), L("return true;")], run, false),
				Gap,
				new Label("private:"),
				L(Template),
				L("static inline Control::Platform::UdpTx udp;"),
				Gap,
				L(Template),
				L($"static inline Control::Samples<{frame}::SIZE - Control::HEADER_SIZE, {frame}::SAMPLES> samples;")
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
			C.Part layout = message.Parts[0];
			string time = BuildModel.CycleTime;
			List<Item> endpoint = [L("Control::node_id_t Sender;"), L("Net::endpoint_t Service;")];
			List<Item> open = [L("static constexpr Net::endpoint_t ENDPOINT = param.Service;")];
			List<int> arriving = Arriving(message);
			int largest = arriving.Append(layout.Size).Max();
			string held = largest > layout.Size ? $"{largest}" : $"{frame}::SIZE";

			List<Item> send =
			[
				.. Due(message, frame),
				Spec(frame),
				L($"{Aligned} uint8_t frame[{frame}::SIZE];"),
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
				L($"{Aligned} uint8_t frame[Control::MAX_FRAME];"),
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
			C.Part layout = message.Parts[0];
			string time = BuildModel.CycleTime;
			const string link = "link<param.Service>";

			List<Item> publish =
			[
				.. Due(message, frame),
				Spec(frame),
				L($"uint8_t* const frame = {link}.Back().bytes;"),
				L($"Control::WriteHeader(frame, SPEC, in.{time}, in.{time} / {frame}::PERIOD);"),
				.. Layout(layout, true),
				L($"{link}.Publish();")
			];
			List<Item> tx = Members(Views(message.Sent(), []), [L("Control::node_id_t Sender;"), L("const char* Service;")],
				[L(Check($"{link}.Init(param.Service)")), L("return true;")], publish, false);

			List<Item> take =
			[
				L($"if ({link}.Take())"),
				new Braces("", [L($"const uint8_t* const frame = {link}.Front().bytes;"), .. Layout(layout, false), L("out.Receipt.stamp = Control::GetStamp(frame);"), .. Taken(time)]),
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
				L($"static inline Control::Platform::TripleBuffer<Control::frame_t<{frame}::SIZE>> link;")
			];
		}
	}
}
