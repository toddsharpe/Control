using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Ctrlgen.Tests;

//The frame format is Nighthawk's telemetry: these pin the schema text, its hash and stream, and the command CRC to what decode.py and zlib compute.
[TestClass]
public class SchemaTest
{
	[TestMethod]
	public void TheSchemaDeclaresEnumsFirstThenTypeColonNamePerField()
	{
		GeneratorResult result = Harness.Clean(("a_node.yaml", "name: a\nperiod: 10_000_000\nshare_tx: [{ node: b1, share: a_to_b }]\nenums: [{ name: Mode, members: [Idle, Run] }]\ndispatch: [{ calc: S }]\n"), ("b_node.yaml", "name: b\nperiod: 100_000_000\nshare_rx: [{ node: a1, share: a_to_b }]\n"),
			("S_calc.yaml", "name: S\noutputs:\n  - { name: Mode, type: a.Mode, default: Run }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"), ("net_svc.yaml", Harness.Services),
			("a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\nservice: S\ndevices:\n  - { name: Mode, type: a.Mode }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"));

		Message message = result.Model.Messages[0];
		Assert.AreEqual("e:[Idle|Run]:a.Mode;a.Mode:Mode;f32[3]:Imu.Accel", message.Schema);
		Assert.AreEqual("0e2476344b49f67c3e3038071ef5a01a", Convert.ToHexString(message.Hash).ToLowerInvariant());
		Assert.AreEqual(52 + 4 + 12, message.FrameSize);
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
