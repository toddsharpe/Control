using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//Where and when a frame goes: a struct's members as devices of their own, a phase into each period and gates, a telemetry's own service, sinks no node hears, a service's frame limit, and a node's console as Nighthawk's console frames.
[TestClass]
public class DeliveryTest
{
	//The base model with the properties a test adds to a's and b's files, a1 also writing a Pair and two bools, and more files.
	private static (string, string)[] With(string a, string b, params (string, string)[] more) =>
		Harness.Model(a + "calcs: [{ calc: P }]\n", b, new[]
		{
			("Pair_struct.yaml", "name: Pair\nmembers:\n  - { name: Low, type: u8, default: 1 }\n  - { name: Count, type: i32, default: -3 }\n"),
			("P_calc.yaml", "name: P\noutputs:\n  - { name: Signal, type: Pair }\n  - { name: Open, type: bool }\n  - { name: Armed, type: bool }\n")
		}.Concat(more).ToArray());

	//The base model with a1 sending b1 a share of the devices given every period given, with any more of its properties.
	private static (string, string)[] Sharing(string devices, string period = "20ms", string more = "") =>
		With("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", period, devices, more: more));

	//A sink no node hears.
	private static readonly (string, string) Flash = ("f_svc.yaml", "services: [{ name: Flash, address: 239.255.1.9, port: 40009, sink: true }]\n");

	[TestMethod]
	public void AStructsMemberIsADeviceOfItsOwn()
	{
		GeneratorResult result = Harness.Clean(Sharing("{ name: Signal.Count, type: i32 }, { name: Signal.Low, type: u8 }"));
		CollectionAssert.AreEqual(new[] { "Signal.Count", "Signal.Low" }, result.Model.Messages.Single().Fields.Select(i => i.Path).ToArray());
		Field copy = result.Model.Find("b1").Find("a1.Signal.Count");
		Assert.AreEqual("i32", copy.Type.Schema);
		Assert.AreEqual(new BigInteger(-3), copy.Default.Elements.Single());
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "Control::Put(&frame[52], state.Signal.Count);");
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "Control::Get(&frame[56], in.a1.Signal.Low);");

		Harness.Fails("'Signal.High' is not a field of a1, or a member of one, which sends a_to_b", Sharing("{ name: Signal.High, type: u8 }"));
		Harness.Fails("a_to_b carries 'Signal.Low' as a i32, but a1's is a u8", Sharing("{ name: Signal.Low, type: i32 }"));
	}

	[TestMethod]
	public void AFrameGoesAtItsPhaseInEachPeriodWhileEachOfItsGatesHolds()
	{
		const string count = "{ name: Count, type: u8 }";
		GeneratorResult result = Harness.Clean(Sharing(count, "40ms", "phase: 20ms\ngates: [Open, Armed]\n"));
		Message m = result.Model.Messages.Single();
		Assert.AreEqual(4L, m.Divider);
		Assert.AreEqual(2L, m.Slot);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr uint64_t SLOT = 2;");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "if (cycle % a_to_b::DIVIDER == a_to_b::SLOT && state.Open && state.Armed)");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "static constexpr Control::nano_t PHASE = 20000000;");
		StringAssert.Contains(result.Files["t/model.json"], "\"phase\": 20000000,");

		Harness.Fails("a_to_b's phase is 40000000 ns, which is not within its 40000000 ns period", Sharing(count, "40ms", "phase: 40ms\n"));
		Harness.Fails("a_to_b's phase is '3', which is not a time; give it a unit, such as 3ms", Sharing(count, "40ms", "phase: 3\n"));
		Harness.Fails("a1.a_to_b's phase is 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Sharing(count, "40ms", "phase: 15ms\n"));
		Harness.Fails("a1.a_to_b goes only while 'Shut', which is not a field of a1", Sharing(count, "40ms", "gates: [Open, Shut]\n"));
		Harness.Fails("a1.a_to_b goes only while 'Count', a u8; a gate is a bool", Sharing(count, "40ms", "gates: [Count]\n"));
	}

	[TestMethod]
	public void ATelemetryMayGoOnASinkWhichNoNodeHears()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [Log]\n", Harness.Telem("Log", "100ms", "{ name: Count, type: u8 }", "Flash"), Flash));
		Message log = result.Model.Messages.Single();
		Assert.AreEqual(0, log.Receivers.Count);
		Assert.IsFalse(result.Model.Find("ground1").Listens.Any(i => i.Name == "Flash"));
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "The Log frame a1 sends to no node on Flash, every 100000000 ns.");
		StringAssert.Contains(result.Files["t/model.json"], "\"sink\": true");

		Harness.Clean(Harness.Lone("outputs: [{ name: X, type: u8 }]\n", "telemetry: [Log]\n").Append(Flash).Append(Harness.Telem("Log", "100ms", "{ name: X, type: u8 }", "Flash")).ToArray());
		Harness.Fails("share 'a_to_b' goes on 'Flash', a sink no node hears; a frame for no node goes as telemetry", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }", "Flash"), Flash));
	}

	[TestMethod]
	public void AServicesLimitHoldsEveryFrameOnIt()
	{
		const string small = "services: [{ name: Small, address: 239.255.1.9, port: 40009, max: 56 }]\n";
		(string Name, string Text) share = Harness.Share("a_to_b", "20ms", "{ name: Baro.Altitude, type: f32 }, { name: Count, type: u8 }", "Small");
		Harness.Fails("a_to_b is a 57-byte frame, past the 56 bytes 'Small' carries", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", share, ("s_svc.yaml", small)));
		Harness.Clean(Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", share, ("s_svc.yaml", small.Replace("56", "57"))));
		Harness.Fails("a frame of 40 bytes at most: a service's frames hold the 52-byte header", ("s_svc.yaml", "services: [{ name: Tiny, address: 239.255.1.9, port: 40009, max: 40 }]\n"));

		Diagnostics alone = new();
		Generator.Standalone(new List<SourceFile> { new("s_svc.yaml", small), new(share.Name, share.Text) }, "T", Generator.DefaultMtu, alone);
		Assert.IsTrue(alone.Errors.Any(i => i.Message == "a_to_b is a 57-byte frame, past the 56 bytes 'Small' carries"), string.Join("\n", alone.Errors));
	}

	[TestMethod]
	public void ANodesConsoleGoesToTheGroundAsNighthawksConsoleFrame()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("console: true\n"));
		Node a1 = result.Model.Find("a1");
		Assert.AreEqual("Telemetry", a1.ConsoleService.Name);
		CollectionAssert.AreEqual(new[] { "ground1" }, a1.ConsoleReceivers.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct Console\n\t{\n\t\tstatic constexpr size_t SERVICE = ::T::Service::Telemetry;");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "Control::SendConsole<Console>(transport, now);");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr bool CONSOLE = true;");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "static constexpr bool CONSOLE = false;");
		StringAssert.Contains(result.Files["t/ground1/Messages.h"], "if (Control::IsFor(frame, ::T::A1::NODE_NAME))\n\t\t\t{\n\t\t\t\tControl::ShowConsole(frame);\n\t\t\t\treturn Control::rx_e::Accepted;");

		GeneratorResult heard = Harness.Clean(Harness.Model("console: true\nshare_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }", "Telemetry")));
		StringAssert.Contains(heard.Files["t/b1/Messages.h"], "if (Control::IsFor(frame, ::T::A1::NODE_NAME))\n\t\t\t\treturn Control::rx_e::Ignored;");

		Assert.AreEqual(0, Harness.Clean(Harness.Model("console: Flash\n", Flash)).Model.Find("a1").ConsoleReceivers.Count);
		Assert.IsNull(Harness.Clean(Harness.Model("console: false\n")).Model.Find("a1").ConsoleService);
		Harness.Fails("a console frame is 1423 bytes, past the 223 bytes 'Radio' carries", Harness.Model("console: Radio\n", ("r_svc.yaml", "services: [{ name: Radio, address: 239.255.1.9, port: 40009, max: 223, sink: true }]\n")));
		Harness.Fails("'console' is not one of a manifest's node's properties", Harness.Model(("t_manifest.yaml", "vehicle: T\nnodes:\n  - { node: a, console: true }\n  - node: b\n  - node: Ground\n")));
	}
}
