using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Tests;

//A telemetry, share, commands block or calc stands alone: its file types all it names, so ctrlgen renders its header from the file and the constants and types the configs declare, and checks each node listing it against it.
[TestClass]
public class StandaloneTest
{
	//A model whose a1 sends a telemetry and a share, takes a commands block and runs a machine and a calc, each naming a typedef, a constant or a's enums.
	private static readonly (string, string)[] Model = Harness.Model("enums: [{ name: Mode, members: [Idle, Run] }]\ncommands: a\ndispatch: [{ machine: Seq }, { calc: P }, { telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
		("units_type.yaml", "types:\n  Meters: f32\n"),
		("k_const.yaml", "constants:\n  Every: 20_000_000\n"),
		("Seq_sm.yaml", "name: Seq\nstates: [{ name: Go }]\n"),
		("P_calc.yaml", "name: P\noutputs:\n  - { name: Mode, type: a.Mode, default: Run }\n  - { name: Height, type: Meters }\n"),
		Harness.Telem("At", "Every * 5", "{ name: Mode, type: a.Mode }, { name: Mode_ctrl, type: a.Mode }, { name: Mode_operator, type: a.Mode }, { name: Height, type: Meters }, { name: Height_ctrl, type: Meters }, { name: Height_operator, type: Meters }, { name: Seq.current_state, type: a.Seq_State }, { name: rx.rejected, type: u32 }, { name: Mode_override, type: bool }, { name: Height_override, type: bool }"),
		Harness.Share("a_to_b", "Every", "{ name: Height, type: Meters }"),
		("a_cmd.yaml", "name: a\nservice: C\ncommands:\n  - { name: Cmd.Mode, type: a.Mode, default: Run }\n  - { name: Cmd.Floor, type: Meters, default: 2 }\n"));

	//Renders one file alone, as ctrlgen does a file that is not a manifest, from it and what it imports.
	private static (GeneratorResult Result, Diagnostics Diagnostics) Render(string file, params (string Name, string Text)[] files) => Harness.Render(file, files);

	//The base model with a1 sending b1 a share of the devices given, and more files.
	private static (string, string)[] Sharing(string devices, params (string, string)[] more) =>
		Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", more.Prepend(Harness.Share("a_to_b", "20_000_000", devices)).ToArray());

	[TestMethod]
	public void EachDeviceIsTypedSoAFrameIsItsFilesWhicheverNodeSendsIt()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: Health }]\n", "dispatch: [{ telemetry: Health }]\n", Harness.Telem("Health", "100_000_000", "{ name: rx.rejected, type: u32 }")));
		MessageDefinition health = result.Model.MessageDefinitions.Single();
		Assert.IsTrue(result.Model.Messages.All(i => i.Definition == health));
		Assert.AreEqual("u32:rx.rejected", health.Schema);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct Health : ::t::Message::Health");
		StringAssert.Contains(result.Files["t/b1/Specs.h"], "struct Health : ::t::Message::Health");
		StringAssert.Contains(result.Files["t/message/Health.h"], "uint32_t rejected = 0u;");
		StringAssert.Contains(result.Files["t/message/Health.h"], "Control::At<&::t::Message::Health::Payload::rx, &::t::Message::Health::Payload::rx_t::rejected>\n\t\t\t>;");
		StringAssert.Contains(result.Files["t/message/Health.h"], "using Inputs = Control::Reads<Control::Types<uint32_t>>;");

		Harness.Fails("device 'Count' has no type; a telemetry or share gives each device its type and name, so the file stands alone", Sharing("{ name: Count }"));
		Harness.Fails("'default' is not one of a device's properties: name, type", Sharing("{ name: Count, type: u8, default: 3 }"));
	}

	[TestMethod]
	public void EachNodeListingAFileHoldsEachDeviceWithTheTypeTheFileGivesIt()
	{
		Harness.Fails("a_to_b carries 'Count' as a f32, but a1's is a u8", Sharing("{ name: Count, type: f32 }"));
		Harness.Fails("a_to_b carries 'Baro.Altitude' as a Meters, but a1's is a f32", Sharing("{ name: Baro.Altitude, type: Meters }", ("units_type.yaml", "types:\n  Meters: f32\n")));
		Harness.Fails("T carries 'Count' as a u8, but b1's is a u16", Harness.Model("dispatch: [{ telemetry: T }]\n", "dispatch: [{ calc: K }, { telemetry: T }]\n", ("K_calc.yaml", "name: K\noutputs: [{ name: Count, type: u16 }]\n"), Harness.Telem("T", "100_000_000", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void AFileThatStandsAloneNamesANodesEnumByItsNode()
	{
		const string mode = "enums: [{ name: Mode, members: [Idle, Run] }]\n";
		Harness.Clean(Harness.Model(mode, ("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Mode, type: a.Mode }]\n")));
		Harness.Fails("'Mode' is not a type", Harness.Model(mode, ("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Mode, type: Mode }]\n")));
		Harness.Fails("'a1.Mode': a commands block names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model(mode, ("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Mode, type: a1.Mode }]\n")));
		Harness.Fails("'a1.Mode': a share names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model(mode + "dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "20_000_000", "{ name: Mode, type: a1.Mode }")));
		Harness.Fails("'a1.Mode': a calc names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model(mode + "dispatch: [{ calc: P }]\n", ("P_calc.yaml", "name: P\noutputs: [{ name: Mode, type: a1.Mode }]\n")));
	}

	[TestMethod]
	public void AFileThatStandsAloneHasNamesItsHeaderCanHold()
	{
		Harness.Fails("device 'Each.Count' starts with Each, which its header names the function walking the devices", Sharing("{ name: Each.Count, type: u8 }"));
		Harness.Fails("telemetry 'Payload' takes the name its header gives the struct of its devices", Harness.Model("dispatch: [{ telemetry: Payload }]\n", Harness.Telem("Payload", "20_000_000", "{ name: Count, type: u8 }")));
		Harness.Fails("device 'Receipt.count' starts with Receipt, which its header's Outputs names the receipt a receiver counts it in by", Sharing("{ name: Receipt.count, type: u8 }"));
		Harness.Fails("telemetry 'Inputs' takes the name its header gives a view of it", Harness.Model("dispatch: [{ telemetry: Inputs }]\n", Harness.Telem("Inputs", "20_000_000", "{ name: Count, type: u8 }")));
		Harness.Fails("a_to_b carries 'Baro' and 'Baro.Altitude', so one is a field and also the group holding the other", Sharing("{ name: Baro.Altitude, type: f32 }, { name: Baro, type: f32 }"));
		Harness.Fails("commands 'a' list 'Cmd.Go' twice", Harness.Model(("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }, { name: Cmd.Go, type: bool }]\n")));
		Harness.Fails("'Cmd_Go' and 'Cmd.Go' both flatten to Cmd_Go, which names a command's tag", Harness.Model(("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }, { name: Cmd_Go, type: bool }]\n")));
	}

	[TestMethod]
	public void EachFileThatStandsAloneRendersAloneToTheHeaderTheWholeModelWrites()
	{
		GeneratorResult whole = Harness.Clean(Model);
		foreach ((string file, string header) in new[] { ("At_telem.yaml", "t/message/At.h"), ("a_to_b_share.yaml", "t/message/a_to_b.h"), ("a_cmd.yaml", "t/command/a.h"), ("P_calc.yaml", "t/calc/P.h") })
		{
			(GeneratorResult alone, Diagnostics diagnostics) = Render(file, Model);
			Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
			CollectionAssert.AreEqual(new[] { header }, alone.Files.Keys.ToArray());
			Assert.AreEqual(whole.Files[header], alone.Files[header]);
		}

		string at = whole.Files["t/message/At.h"];
		StringAssert.Contains(at, "#include \"t/Types.h\"\n#include \"t/a/Types.h\"");
		StringAssert.Contains(at, "static constexpr Control::nano_t PERIOD = 100000000;");
		StringAssert.Contains(at, "::t::a::Seq_State current_state = ::t::a::Seq_State::Go;");
		StringAssert.Contains(at, "static_assert(Control::WIRE_SIZE<At::Payload> == 33, \"ctrlgen and Control::Put disagree on At::Payload\");");
		StringAssert.Contains(whole.Files["t/a1/Specs.h"], "struct Cmd_Floor : ::t::Command::a::Cmd_Floor");
		StringAssert.Contains(whole.Files["t/command/a.h"], "using type = ::t::Meters;");
	}

	[TestMethod]
	public void AFileNamingOnlyPrimitivesAndNumbersRendersWithNoConfigsAtAll()
	{
		(string Name, string Text) share = Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }, { name: Imu.Accel, type: \"f32[3]\" }");
		(GeneratorResult alone, Diagnostics diagnostics) = Render(share.Name, share);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		StringAssert.Contains(alone.Files["t/message/a_to_b.h"], "static constexpr size_t SIZE = 65;");
		StringAssert.Contains(alone.Files["t/message/a_to_b.h"], "float Accel[3] = { 0.0f, 0.0f, 0.0f };");

		(_, diagnostics) = Render(share.Name, Harness.Share("a_to_b", "Every", "{ name: Height, type: Meters }"));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message == "a_to_b's period: 'Every' names no constant"));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.StartsWith("'Meters' is not a type")));
	}
}
