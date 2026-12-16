using System;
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
		private const string Inline = "[[gnu::always_inline]]";

		private string Calc(C.Message message) => $"::{Space(files.ByPath[message.File])}::{(message.Telemetry ? "Telemetry" : "Share")}::{message.Name}";

		private static string Runtime(C.Message message) => message.Multi ? "Sampled" : message.Telemetry ? "Telemetry" : message.Shared ? "Shared" : "Share";

		private List<Item> Constants(C.Message frame)
		{
			string Bytes(IEnumerable<byte> bytes) => string.Join(", ", bytes.Select(i => $"0x{i:x2}"));
			List<Item> lines =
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
			if (frame.Multi)
			{
				lines.Add(L($"static constexpr uint32_t SAMPLE_PERIOD = {frame.SamplePeriod};"));
				lines.Add(L($"static constexpr size_t SAMPLES = {frame.Samples};"));
				lines.Add(L($"static constexpr uint16_t WIDTHS[] = {{ {string.Join(", ", Widths(frame.Parts[0]))} }};"));
			}
			else if (frame.Parts.Count > 1)
			{
				lines.Add(L($"static constexpr size_t PARTS[] = {{ {string.Join(", ", frame.Parts.Select(i => i.Size))} }};"));
			}
			if (frame.Telemetry)
			{
				lines.Add(L($"static constexpr Net::endpoint_t SERVICE = ::{ns}::Service::{frame.Service.Name};"));
			}
			else if (!frame.Shared)
			{
				List<int> arriving = Arriving(frame);
				lines.Add(L($"static constexpr size_t RX_FRAMES = {Frames * Math.Max(1, arriving.Count)};"));
				lines.Add(L($"static constexpr size_t RX_SIZE = {arriving.Append(frame.Size).Max()};"));
			}
			return lines;
		}

		private static IEnumerable<int> Widths(C.Part sample)
		{
			int bits = sample.Devices.Count(i => i.Bit >= 0);
			return sample.Devices.Where(i => i.Bit < 0).Select(i => i.Type.Size).Concat(Enumerable.Repeat(1, (bits + 7) / 8));
		}

		private List<Item> Fields(IEnumerable<(string Local, E.DataType Type)> fields, bool constant)
		{
			Tree tree = new();
			foreach ((string local, E.DataType type) in fields)
				tree.Add(local, Reference(type, local.Split('.')[^1], constant));
			return Struct(tree);
		}

		private static List<Item> Layout(C.Part frame, bool put)
		{
			List<Item> lines = [];
			foreach (C.Device device in frame.Devices)
			{
				string field = (put ? "in." : "out.") + device.Name;
				lines.Add(L(device.Bit < 0
					? $"Control::{(put ? "Put" : "Get")}(&payload[{device.Offset - Frame.HeaderSize}], {field});"
					: $"Control::{(put ? "PutBit" : "GetBit")}(&payload[{device.Offset - Frame.HeaderSize}], {device.Bit}, {field});"));
			}
			return lines;
		}

		private List<Item> Codec(C.Message message)
		{
			bool split = !message.Multi && message.Parts.Count > 1;
			List<Item> items = [Gap, new Braces("struct Sent", Fields(message.Sent(), true), ";")];
			if (!message.Telemetry)
			{
				List<Item> taken = Fields(message.Devices.Select(i => (i.Name, i.Type)), false);
				taken.Add(L("Control::receipt_t Receipt;"));
				if (!message.Shared)
					taken.Add(L($"uint32_t& {C.Message.Rejected};"));
				items.AddRange([Gap, new Braces("struct Taken", taken, ";")]);
			}
			if (message.Gates.Count > 0)
				items.AddRange([Gap, new Braces($"{Inline} static bool Gate(const Sent& in)", [L($"return {string.Join(" && ", message.Gates.Select(i => $"in.{i.Value}"))};")])]);
			for (int i = 0; i < message.Parts.Count; i++)
				items.AddRange([Gap, new Braces($"{Inline} static void Pack({(split ? $"Control::part_t<{i}>, " : "")}uint8_t* const payload, const Sent& in)", Layout(message.Parts[i], true))]);
			if (!message.Telemetry)
				items.AddRange([Gap, new Braces($"{Inline} static void Unpack(const uint8_t* const payload, const Taken& out)", Layout(message.Parts[0], false))]);
			return items;
		}

		private void Message(C.Message message)
		{
			if (message.Service == null)
				return;
			D.File file = files.ByPath[message.File];
			string space = Space(file);
			string runtime = message.Multi ? "runtime/Multi.h" : message.Telemetry ? "runtime/Telemetry.h" : "runtime/Share.h";
			List<string> includes = [.. TypeIncludes(message.Devices.Select(i => i.Type)), "runtime/Frame.h", runtime, "runtime/Time.h", "runtime/Wire.h"];
			if (message.Telemetry)
			{
				includes.Add("runtime/Net.h");
				includes.Add(Header(files.ByPath[message.Service.At.File]));
			}
			_units.Add(new Unit(Header(file), true, Sorted(includes), ["cstddef", "cstdint"],
			[
				new Braces($"namespace {space}::Message", [new Braces($"struct {message.Name}", [.. Constants(message), .. Codec(message)], ";")]),
				Gap,
				new Braces($"namespace {space}::{(message.Telemetry ? "Telemetry" : "Share")}", [L($"using {message.Name} = Control::{Runtime(message)}<::{space}::Message::{message.Name}>;")])
			]));
		}
	}
}
