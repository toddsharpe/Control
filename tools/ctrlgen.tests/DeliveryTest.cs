using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//Where and when a frame goes: a struct's members as devices of their own, a phase into each period and gates, a telemetry's own service, which no node of the model hears, a service's frame limit, and a node's console as console frames.
[TestClass]
public class DeliveryTest
{
	//The base model with the properties a test adds to a's and b's files, a1 also writing a Pair and two bools, and more files.
	private static (string, string)[] With(string a, string b, params (string, string)[] more) =>
		Harness.Model(Harness.First(a, "{ calc: P }"), b, new[]
		{
			("Pair_struct.yaml", "name: Pair\nmembers:\n  - { name: Low, type: u8, default: 1 }\n  - { name: Count, type: i32, default: -3 }\n"),
			("P_calc.yaml", "name: P\noutputs:\n  - { name: Signal, type: Pair }\n  - { name: Open, type: bool }\n  - { name: Armed, type: bool }\n")
		}.Concat(more).ToArray());

	//The base model with a1 sending b1 a share of the devices given every period given, with any more of its properties.
	private static (string, string)[] Sharing(string devices, string period = "20_000_000", string more = "") =>
		With("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", period, devices, more: more));

	//A service of its own, as a flash log's.
	private static readonly (string, string) Flash = ("f_svc.yaml", "services: [{ name: Flash, address: 239.255.1.9, port: 40009 }]\n");

	[TestMethod]
	public void AStructsMemberIsADeviceOfItsOwn()
	{
		GeneratorResult result = Harness.Clean(Sharing("{ name: Signal.Count, type: i32 }, { name: Signal.Low, type: u8 }"));
		CollectionAssert.AreEqual(new[] { "Signal.Count", "Signal.Low" }, result.Model.Messages.Single().Fields.Select(i => i.Path).ToArray());
		Field copy = result.Model.Find("b1").Find("a1.Signal.Count");
		Assert.AreEqual("i32", copy.Type.Schema);
		Assert.AreEqual(new BigInteger(-3), copy.Default.Elements.Single());
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "Control::Put(&frame[52], in.Signal.Count);");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "a_to_b_in{ { state.Signal.Count, state.Signal.Low } }");
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "Control::Get(&frame[56], held.payload.Signal.Low);");
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "a1_a_to_b_out{ { in.a1.Signal.Count, in.a1.Signal.Low }, { in.rx.a1.a_to_b.count, in.rx.a1.a_to_b.time, in.rx.a1.a_to_b.stamp, in.rx.a1.a_to_b.connected } }");

		Harness.Fails("'Signal.High' is not a field of a1, or a member of one, which sends a_to_b", Sharing("{ name: Signal.High, type: u8 }"));
		Harness.Fails("a_to_b carries 'Signal.Low' as a i32, but a1's is a u8", Sharing("{ name: Signal.Low, type: i32 }"));
	}

	[TestMethod]
	public void AFrameGoesAtItsPhaseInEachPeriodWhileEachOfItsGatesHolds()
	{
		const string count = "{ name: Count, type: u8 }";
		GeneratorResult result = Harness.Clean(Sharing(count, "40_000_000", "phase: 20_000_000\ngates: [Open, Armed]\n"));
		Message m = result.Model.Messages.Single();
		Assert.AreEqual(4L, m.Divider);
		Assert.AreEqual(2L, m.Slot);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr uint64_t SLOT = 2;");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "if (cycle % a_to_b::DIVIDER == a_to_b::SLOT && views.a_to_b_in.Open && views.a_to_b_in.Armed)");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "static constexpr Control::nano_t PHASE = 20000000;");
		StringAssert.Contains(result.Files["t/model.json"], "\"phase\": 20000000,");

		Harness.Fails("a_to_b's phase is 40000000 ns, which is not within its 40000000 ns period", Sharing(count, "40_000_000", "phase: 40_000_000\n"));
		Harness.Fails("a_to_b's phase: '3ms' has the unit 'ms'", Sharing(count, "40_000_000", "phase: 3ms\n"));
		Harness.Fails("a1.a_to_b's phase is 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Sharing(count, "40_000_000", "phase: 15_000_000\n"));
		Harness.Fails("a1.a_to_b goes only while 'Shut', which is not a field of a1", Sharing(count, "40_000_000", "gates: [Open, Shut]\n"));
		Harness.Fails("a1.a_to_b goes only while 'Count', a u8; a gate is a bool", Sharing(count, "40_000_000", "gates: [Count]\n"));
	}

	[TestMethod]
	public void ATelemetryGoesToWhateverOutsideTheModelListensAndToNoNodeOfIt()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: Log }]\n", Harness.Telem("Log", "100_000_000", "{ name: Count, type: u8 }", "Flash"), Flash));
		Message log = result.Model.Messages.Single();
		Assert.AreEqual(0, log.Receivers.Count);
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any(j => j.Name == "Flash")));
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "The Log frame a1 sends to whatever outside the model listens on Flash, every 100000000 ns.");
		Assert.IsFalse(result.Files["t/model.json"].Contains("\"sink\""));

		//A share may go on the service a telemetry goes on, and a lone node may send one.
		Harness.Clean(Harness.Model("dispatch: [{ telemetry: Log }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Telem("Log", "100_000_000", "{ name: Count, type: u8 }", "Flash"), Harness.Share("a_to_b", "100_000_000", "{ name: Baro.Altitude, type: f32 }", "Flash"), Flash));
		Harness.Clean(Harness.Lone("outputs: [{ name: X, type: u8 }]\n", "dispatch: [{ telemetry: Log }]\n").Append(Flash).Append(Harness.Telem("Log", "100_000_000", "{ name: X, type: u8 }", "Flash")).ToArray());
		Harness.Fails("'sink' is not one of a service's properties", Harness.Model(("s_svc.yaml", "services: [{ name: Log, address: 239.255.1.9, port: 40009, sink: true }]\n")));
		Harness.Fails("'ground' is not one of a node's properties", Harness.Model("ground: true\n"));
	}

	[TestMethod]
	public void AServicesLimitHoldsEveryFrameOnIt()
	{
		const string small = "services: [{ name: Small, address: 239.255.1.9, port: 40009, max: 56 }]\n";
		(string Name, string Text) share = Harness.Share("a_to_b", "20_000_000", "{ name: Baro.Altitude, type: f32 }, { name: Count, type: u8 }", "Small");
		Harness.Fails("a_to_b is a 57-byte frame, past the 56 bytes 'Small' carries", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", share, ("s_svc.yaml", small)));
		Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", share, ("s_svc.yaml", small.Replace("56", "57"))));
		Harness.Fails("a frame of 40 bytes at most: a service's frames hold the 52-byte header", ("s_svc.yaml", "services: [{ name: Tiny, address: 239.255.1.9, port: 40009, max: 40 }]\n"));

		(_, Diagnostics alone) = Harness.Render(share.Name, ("s_svc.yaml", small), share);
		Assert.IsTrue(alone.Errors.Any(i => i.Message == "a_to_b is a 57-byte frame, past the 56 bytes 'Small' carries"), string.Join("\n", alone.Errors));
	}

	[TestMethod]
	public void ANodesConsoleGoesOutAsAConsoleFrameToNoNodeOfTheModel()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("console: true\n"));
		Node a1 = result.Model.Find("a1");
		Assert.AreEqual("Telemetry", a1.ConsoleService.Name);
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any(j => j.Name == "Telemetry")));
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct Console\n\t{\n\t\tstatic constexpr size_t SERVICE = ::t::Service::Telemetry;");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "to whatever outside the model listens on Telemetry.");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::SendConsole<::t::a1::Console>(transport, now);");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr bool CONSOLE = true;");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "static constexpr bool CONSOLE = false;");

		GeneratorResult heard = Harness.Clean(Harness.Model("console: true\ndispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }", "Telemetry")));
		StringAssert.Contains(heard.Files["t/b1/Messages.h"], "if (Control::IsFor(frame, ::t::a1::NODE_NAME))\n\t\t\t\treturn Control::rx_e::Ignored;");

		Assert.AreEqual("Flash", Harness.Clean(Harness.Model("console: Flash\n", Flash)).Model.Find("a1").ConsoleService.Name);
		Assert.IsNull(Harness.Clean(Harness.Model("console: false\n")).Model.Find("a1").ConsoleService);
		Harness.Fails("a console frame is 1423 bytes, past the 223 bytes 'Radio' carries", Harness.Model("console: Radio\n", ("r_svc.yaml", "services: [{ name: Radio, address: 239.255.1.9, port: 40009, max: 223 }]\n")));
		Harness.Fails("'console' is not one of a manifest's node's properties", Harness.Model(("t_manifest.yaml", "vehicle: T\nnodes:\n  - { node: a, name: a1, console: true }\n  - node: b\n    name: b1\n")));
	}
}
