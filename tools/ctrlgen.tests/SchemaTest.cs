using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Ctrlgen.Tests;

//These pin the schema text, its hash and stream, and the command CRC to what decode.py and zlib compute.
[TestClass]
public class SchemaTest
{
	[TestMethod]
	public void TheSchemaDeclaresEnumsFirstThenTypeColonNamePerField()
	{
		GeneratorResult result = Harness.Clean(("a_node.yaml", "name: a\nperiod: 10_000_000\nenums: [{ name: Mode, members: [Idle, Run] }]\ndispatch: [{ calc: S }, { share_tx: { node: b1, share: a_to_b } }]\n"), ("b_node.yaml", "name: b\nperiod: 100_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n"),
			("S_calc.yaml", "name: S\noutputs:\n  - { name: Mode, type: a.Mode, default: Run }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"), ("net_svc.yaml", Harness.Services),
			("a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\ndevices:\n  - { name: Mode, type: a.Mode }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"));

		Message message = result.Model.Messages[0];
		Assert.AreEqual("e:[Idle|Run]:a.Mode;a.Mode:Mode;f32[3]:Imu.Accel", message.Schema);
		Assert.AreEqual("0e2476344b49f67c3e3038071ef5a01a", Convert.ToHexString(message.Hash).ToLowerInvariant());
		Assert.AreEqual(52 + 4 + 12, message.FrameSize);
	}

	[TestMethod]
	public void ABoolTravelsInABitAfterEveryOtherDevice()
	{
		string bools = string.Concat(Enumerable.Range(0, 9).Select(i => $"  - {{ name: Flags.F{i}, type: bool }}\n"));
		const string count = "  - { name: Count, type: u8 }\n";
		(string, string)[] Model(string devices) => new[] { ("a_node.yaml", "name: a\nperiod: 10_000_000\ndispatch: [{ calc: S }, { share_tx: { node: b1, share: a_to_b } }]\n"), ("b_node.yaml", "name: b\nperiod: 100_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n"),
			("S_calc.yaml", "name: S\noutputs:\n" + count + bools), ("net_svc.yaml", Harness.Services), ("a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\ndevices:\n" + devices) };
		Harness.Fails("a_to_b carries 'Count' after the bool 'Flags.F0'; a frame packs its bools in bits after everything else, so list them last", Model(bools + count));

		GeneratorResult result = Harness.Clean(Model(count + bools));
		Message message = result.Model.Messages[0];
		StringAssert.StartsWith(message.Schema, "u8:Count;b:Flags.F0;b:Flags.F1;");
		Assert.AreEqual(52 + 1 + 2, message.FrameSize);
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "static constexpr size_t BOOLS = 9;");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::Part<52, &::t::Message::a_to_b::Payload::Count>,\n\t\t\tControl::Bit<53, 0, &::t::Message::a_to_b::Payload::Flags, &::t::Message::a_to_b::Payload::Flags_t::F0>,");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::Bit<53, 8, &::t::Message::a_to_b::Payload::Flags, &::t::Message::a_to_b::Payload::Flags_t::F8>\n\t\t>;");
	}

	[TestMethod]
	public void TheStreamIsRawDeflatePaddedToWholeFragments()
	{
		string text = "e:[Idle|Run|Halt]:a.Mode;a.Mode:Mode;f32[3]:Imu.Accel;u32:Count";
		byte[] stream = Schema.Stream(text);
		Assert.AreEqual(0, stream.Length % Frame.FragmentSize);

		using MemoryStream input = new(stream);
		using DeflateStream inflate = new(input, CompressionMode.Decompress);
		using StreamReader reader = new(inflate, Encoding.ASCII);
		Assert.AreEqual(text, reader.ReadToEnd());
	}

	[TestMethod]
	public void TheCommandCrcIsZlibs()
	{
		Assert.AreEqual(0xCBF43926u, Schema.Crc32("123456789"));
		Assert.AreEqual(0x2FE844F8u, Schema.Crc32("Cmd.Arm"));
	}
}
