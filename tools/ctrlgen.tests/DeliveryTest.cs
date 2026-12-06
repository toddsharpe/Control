using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//Where and when a frame goes: a struct's members as devices of their own, an offset into each period and a gate, a telemetry's own service, sinks no node hears, a service's frame limit, and a node's console as Nighthawk's console frames.
[TestClass]
public class DeliveryTest
{
	//The base model with the lines a test adds to a's file, a1 also writing a Pair and a bool, and more files.
	private static (string, string)[] With(string a, params (string, string)[] more) =>
		Harness.Model(a + "calc P\n", new[] { ("Pair.struct", "struct Pair\n\tu8 Low = 1\n\ti32 Count = -3\n"), ("P.calc", "calc P\noutput Pair Signal\noutput bool Open\n") }.Concat(more).ToArray());

	//A sink no node hears.
	private static readonly (string, string) Flash = ("f.svc", "service Flash 239.255.1.9:40009 sink\n");

	[TestMethod]
	public void AStructsMemberIsADeviceOfItsOwn()
	{
		GeneratorResult result = Harness.Clean(With("share M\n", ("M.share", "share M -> b 20ms on S\n\ti32 Signal.Count\n\tu8  Signal.Low\n")));
		CollectionAssert.AreEqual(new[] { "Signal.Count", "Signal.Low" }, result.Model.Messages.Single().Fields.Select(i => i.Path).ToArray());
		Field copy = result.Model.Find("b1").Find("a1.Signal.Count");
		Assert.AreEqual("i32", copy.Type.Schema);
		Assert.AreEqual(new BigInteger(-3), copy.Default.Elements.Single());
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "Control::Put(&frame[52], state.Signal.Count);");
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "Control::Get(&frame[56], in.a1.Signal.Low);");

		Harness.Fails("'Signal.High' is not a field of a1, or a member of one, which sends M", With("share M\n", ("M.share", "share M -> b 20ms on S\n\tu8 Signal.High\n")));
		Harness.Fails("M carries 'Signal.Low' as a i32, but a1's is a u8", With("share M\n", ("M.share", "share M -> b 20ms on S\n\ti32 Signal.Low\n")));
	}

	[TestMethod]
	public void AFrameGoesInItsSlotOfEachPeriodWhileItsGateHolds()
	{
		GeneratorResult result = Harness.Clean(With("share M\n", ("M.share", "share M -> b 40ms at 20ms on S when Open\n\tu8 Count\n")));
		Message m = result.Model.Messages.Single();
		Assert.AreEqual(4L, m.Divider);
		Assert.AreEqual(2L, m.Slot);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr uint64_t SLOT = 2;");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "if (cycle % M::DIVIDER == M::SLOT && state.Open)");
		StringAssert.Contains(result.Files["t/message/M.h"], "static constexpr Control::nano_t OFFSET = 20000000;");

		Harness.Fails("M goes 40000000 ns into each period, which is not within its 40000000 ns period", With("share M\n", ("M.share", "share M -> b 40ms at 40ms on S\n\tu8 Count\n")));
		Harness.Fails("M goes '3' into each period, which is not a time; give it a unit, such as 3ms", With("share M\n", ("M.share", "share M -> b 40ms at 3 on S\n\tu8 Count\n")));
		Harness.Fails("a1.M goes 15000000 ns into each period, which is not a whole number of a1's 10000000 ns cycles", With("share M\n", ("M.share", "share M -> b 40ms at 15ms on S\n\tu8 Count\n")));
		Harness.Fails("a1.M goes only while 'Shut', which is not a field of a1", With("share M\n", ("M.share", "share M -> b 40ms on S when Shut\n\tu8 Count\n")));
		Harness.Fails("a1.M goes only while 'Count', a u8; a gate is a bool", With("share M\n", ("M.share", "share M -> b 40ms on S when Count\n\tu8 Count\n")));
	}

	[TestMethod]
	public void ATelemetryMayGoOnASinkWhichNoNodeHears()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry Log\n", ("Log.telem", "telemetry Log 100ms on Flash\n\tu8 Count\n"), Flash));
		Message log = result.Model.Messages.Single();
		Assert.AreEqual(0, log.Receivers.Count);
		Assert.IsFalse(result.Model.Find("ground1").Listens.Any(i => i.Name == "Flash"));
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "The Log frame a1 sends to no node on Flash, every 100000000 ns.");
		StringAssert.Contains(result.Files["t/model.json"], "\"sink\": true");

		Harness.Clean(Harness.Lone("output u8 X\n", "telemetry Log\n").Append(Flash).Append(("Log.telem", "telemetry Log 100ms on Flash\n\tu8 X\n")).ToArray());
		Harness.Fails("share 'M' goes on 'Flash', a sink no node hears; a frame for no node goes as telemetry", Harness.Model("share M\n", ("M.share", "share M -> b 100ms on Flash\n\tu8 Count\n"), Flash));
	}

	[TestMethod]
	public void AServicesLimitHoldsEveryFrameOnIt()
	{
		const string small = "service Small 239.255.1.9:40009 max 56\n";
		const string share = "share M -> b 20ms on Small\n\tf32 Baro.Altitude\n\tu8  Count\n";
		Harness.Fails("M is a 57-byte frame, past the 56 bytes 'Small' carries", Harness.Model("share M\n", ("M.share", share), ("s.svc", small)));
		Harness.Clean(Harness.Model("share M\n", ("M.share", share), ("s.svc", small.Replace("56", "57"))));
		Harness.Fails("a frame of 40 bytes at most: a service's frames hold the 52-byte header", ("s.svc", "service Tiny 239.255.1.9:40009 max 40\n"));

		Diagnostics alone = new();
		Generator.Standalone(new List<SourceFile> { new("s.svc", small), new("M.share", share) }, "T", Generator.DefaultMtu, alone);
		Assert.IsTrue(alone.Errors.Any(i => i.Message == "M is a 57-byte frame, past the 56 bytes 'Small' carries"), string.Join("\n", alone.Errors));
	}

	[TestMethod]
	public void ANodesConsoleGoesToTheGroundAsNighthawksConsoleFrame()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("console\n"));
		Node a1 = result.Model.Find("a1");
		Assert.AreEqual("Telemetry", a1.ConsoleService.Name);
		CollectionAssert.AreEqual(new[] { "ground1" }, a1.ConsoleReceivers.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct Console\n\t{\n\t\tstatic constexpr size_t SERVICE = ::T::Service::Telemetry;");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "Control::SendConsole<Console>(transport, now);");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr bool CONSOLE = true;");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "static constexpr bool CONSOLE = false;");
		StringAssert.Contains(result.Files["t/ground1/Messages.h"], "if (Control::IsFor(frame, ::T::A1::NODE_NAME))\n\t\t\t{\n\t\t\t\tControl::ShowConsole(frame);\n\t\t\t\treturn Control::rx_e::Accepted;");

		GeneratorResult heard = Harness.Clean(Harness.Model("console\nshare M\n", ("M.share", "share M -> b 100ms on Telemetry\n\tu8 Count\n")));
		StringAssert.Contains(heard.Files["t/b1/Messages.h"], "if (Control::IsFor(frame, ::T::A1::NODE_NAME))\n\t\t\t\treturn Control::rx_e::Ignored;");

		Assert.AreEqual(0, Harness.Clean(Harness.Model("console on Flash\n", Flash)).Model.Find("a1").ConsoleReceivers.Count);
		Harness.Fails("a console frame is 1423 bytes, past the 223 bytes 'Radio' carries", Harness.Model("console on Radio\n", ("r.svc", "service Radio 239.255.1.9:40009 max 223 sink\n")));
		Harness.Fails("a lists its console twice", Harness.Model("console\nconsole\n"));
		Harness.Fails("a console goes in its node's file, which every physical node of it shares", Harness.Model(("t.manifest", "vehicle T\nnode a\n\tconsole\nnode b\nnode Ground\n")));
	}
}
