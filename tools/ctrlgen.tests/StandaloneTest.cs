using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Tests;

//A telemetry, share, commands block or calc stands alone: its file types all it names, so ctrlgen renders its header from the file and the constants and types the configs declare, and checks each node listing it against it.
[TestClass]
public class StandaloneTest
{
	//A model whose a1 sends a telemetry and a share, takes a commands block and runs a machine and a calc, each naming a typedef, a constant or a's enums.
	private static readonly (string, string)[] Model = Harness.Model("enum Mode { Idle Run }\nmachine Seq\ncommands a\ntelemetry At\nshare M\ncalc P\n",
		("units.type", "type Meters = f32\n"),
		("k.const", "const Every = 20ms\n"),
		("a.sm", "machine Seq\nstate Go\n"),
		("P.calc", "calc P\noutput a.Mode Mode = Run\noutput Meters Height\n"),
		("At.telem", "telemetry At Every * 5\n\ta.Mode      Mode\n\tMeters      Height\n\ta.Seq_State Seq.CurrentState\n\tu32         Rx.Rejected\n"),
		("M.share", "share M -> b Every on S\n\tMeters Height\n"),
		("a.cmd", "commands a on C\na.Mode Cmd.Mode = Run\nMeters Cmd.Floor = 2\n"));

	//Renders one file alone, as ctrlgen --telem and its kin do, from it and the files among the others that declare constants and types.
	private static (GeneratorResult Result, Diagnostics Diagnostics) Render(string file, params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		List<SourceFile> sources = files.Where(i => i.Name == file || Expander.Declaring.Any(i.Name.EndsWith)).Select(i => new SourceFile(i.Name, i.Text)).ToList();
		return (Generator.Standalone(sources, "T", Generator.DefaultMtu, diagnostics), diagnostics);
	}

	[TestMethod]
	public void EachDeviceIsTypedSoAFrameIsItsFilesWhicheverNodeSendsIt()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry Health\n", "telemetry Health\n", ("Health.telem", "telemetry Health 100ms\n\tu32 Rx.Rejected\n")));
		MessageDefinition health = result.Model.MessageDefinitions.Single();
		Assert.IsTrue(result.Model.Messages.All(i => i.Definition == health));
		Assert.AreEqual("u32:Rx.Rejected", health.Schema);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct Health : ::T::Message::Health");
		StringAssert.Contains(result.Files["t/b1/Specs.h"], "struct Health : ::T::Message::Health");
		StringAssert.Contains(result.Files["t/message/Health.h"], "uint32_t Rejected = 0u;");
		StringAssert.Contains(result.Files["t/message/Health.h"], "function(self.Rx.Rejected);");

		Harness.Fails("'Count' has no type; a telemetry or share gives each device its type and name, as f32 Count, so the file stands alone", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tCount\n")));
		Harness.Fails("'Count' is its sender's field, so a telemetry or share line takes no default", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tu8 Count = 3\n")));
	}

	[TestMethod]
	public void EachNodeListingAFileHoldsEachDeviceWithTheTypeTheFileGivesIt()
	{
		Harness.Fails("M carries 'Count' as a f32, but a1's is a u8", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tf32 Count\n")));
		Harness.Fails("M carries 'Baro.Altitude' as a Meters, but a1's is a f32", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tMeters Baro.Altitude\n"), ("units.type", "type Meters = f32\n")));
		Harness.Fails("T carries 'Count' as a u8, but b1's is a u16", Harness.Model("telemetry T\n", "telemetry T\ncalc K\n", ("K.calc", "calc K\noutput u16 Count\n"), ("T.telem", "telemetry T 100ms\n\tu8 Count\n")));
	}

	[TestMethod]
	public void AFileThatStandsAloneNamesANodesEnumByItsNode()
	{
		Harness.Clean(Harness.Model("enum Mode { Idle Run }\n", ("a.cmd", "commands a on C\na.Mode Cmd.Mode\n")));
		Harness.Fails("'Mode' is not a type", Harness.Model("enum Mode { Idle Run }\n", ("a.cmd", "commands a on C\nMode Cmd.Mode\n")));
		Harness.Fails("'a1.Mode': a commands block names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model("enum Mode { Idle Run }\n", ("a.cmd", "commands a on C\na1.Mode Cmd.Mode\n")));
		Harness.Fails("'a1.Mode': a share names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model("enum Mode { Idle Run }\nshare M\n", ("M.share", "share M -> b 20ms on S\n\ta1.Mode Mode\n")));
		Harness.Fails("'a1.Mode': a calc names a node's enum by its node, as a.Mode, so it stands alone", Harness.Model("enum Mode { Idle Run }\ncalc P\n", ("P.calc", "calc P\noutput a1.Mode Mode\n")));
	}

	[TestMethod]
	public void AFileThatStandsAloneHasNamesItsHeaderCanHold()
	{
		Harness.Fails("device 'Each.Count' starts with Each, which its header names the function walking the devices", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tu8 Each.Count\n")));
		Harness.Fails("share 'Payload' takes the name its header gives the struct of its devices", Harness.Model("share Payload\n", ("Payload.share", "share Payload -> b 20ms on S\n\tu8 Count\n")));
		Harness.Fails("M carries 'Baro' and 'Baro.Altitude', so one is a field and also the group holding the other", Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tf32 Baro.Altitude\n\tf32 Baro\n")));
		Harness.Fails("commands 'a' list 'Cmd.Go' twice", Harness.Model(("a.cmd", "commands a on C\nbool Cmd.Go\nbool Cmd.Go\n")));
		Harness.Fails("'Cmd_Go' and 'Cmd.Go' both flatten to Cmd_Go, which names a command's tag", Harness.Model(("a.cmd", "commands a on C\nbool Cmd.Go\nbool Cmd_Go\n")));
	}

	[TestMethod]
	public void EachFileThatStandsAloneRendersAloneToTheHeaderTheWholeModelWrites()
	{
		GeneratorResult whole = Harness.Clean(Model);
		foreach ((string file, string header) in new[] { ("At.telem", "t/message/At.h"), ("M.share", "t/message/M.h"), ("a.cmd", "t/command/a.h"), ("P.calc", "t/calc/P.h") })
		{
			(GeneratorResult alone, Diagnostics diagnostics) = Render(file, Model);
			Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
			CollectionAssert.AreEqual(new[] { header }, alone.Files.Keys.ToArray());
			Assert.AreEqual(whole.Files[header], alone.Files[header]);
		}

		string at = whole.Files["t/message/At.h"];
		StringAssert.Contains(at, "#include \"t/Types.h\"\n#include \"t/a/Types.h\"");
		StringAssert.Contains(at, "static constexpr Control::nano_t PERIOD = 100000000;");
		StringAssert.Contains(at, "::T::A::Seq_State CurrentState = ::T::A::Seq_State::Go;");
		StringAssert.Contains(at, "static_assert(Control::WIRE_SIZE<At::Payload> == 16, \"ctrlgen and Control::Put disagree on At::Payload\");");
		StringAssert.Contains(whole.Files["t/a1/Specs.h"], "struct Cmd_Floor : ::T::Command::a::Cmd_Floor");
		StringAssert.Contains(whole.Files["t/command/a.h"], "using type = ::T::Meters;");
	}

	[TestMethod]
	public void AFileNamingOnlyPrimitivesAndNumbersRendersWithNoConfigsAtAll()
	{
		(GeneratorResult alone, Diagnostics diagnostics) = Render("M.share", ("M.share", "share M -> b 20ms on S\n\tu8 Count\n\tf32[3] Imu.Accel\n"));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		StringAssert.Contains(alone.Files["t/message/M.h"], "static constexpr size_t SIZE = 65;");
		StringAssert.Contains(alone.Files["t/message/M.h"], "float Accel[3] = { 0.0f, 0.0f, 0.0f };");

		(_, diagnostics) = Render("M.share", ("M.share", "share M -> b Every on S\n\tMeters Height\n"));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message == "M's period: 'Every' names no constant"));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.StartsWith("'Meters' is not a type")));
	}
}
