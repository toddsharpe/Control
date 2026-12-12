using System.Linq;

namespace Ctrlgen.Tests;

//Services: each a name on an address and port of its own, which every telemetry, share and commands block names, and which each node listens on as its frames need.
[TestClass]
public class ServiceTest
{
	[TestMethod]
	public void AServiceIsNamedOnceOnAPortOfItsOwn()
	{
		Harness.Fails("service 'S' is declared twice", ("s_svc.yaml", "services:\n  - { name: S, address: 239.255.1.1, port: 40000 }\n  - { name: S, address: 239.255.1.2, port: 40001 }\n"));
		Harness.Fails("services 'S' and 'T' share port 40000", ("s_svc.yaml", "services:\n  - { name: S, address: 239.255.1.1, port: 40000 }\n  - { name: T, address: 239.255.1.2, port: 40000 }\n"));
		Harness.Fails("expected an IPv4 address such as 239.255.47.1, found '300.1.1.1'", ("s_svc.yaml", "services: [{ name: S, address: 300.1.1.1, port: 40000 }]\n"));
		Harness.Fails("port 70000 is not between 1 and 65535", ("s_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 70000 }]\n"));
		Harness.Fails("which no node can listen on", ("s_svc.yaml", "services: [{ name: S, address: 0.0.0.0, port: 40000 }]\n"));
	}

	[TestMethod]
	public void EveryTelemetryAndCommandsBlockNamesItsServiceAndAShareGoesOnTheOneNamedForItsRoute()
	{
		Harness.Fails("'service' is not one of a share's properties", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", ("a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\nservice: S\ndevices: [{ name: Count, type: u8 }]\n")));
		Harness.Fails("share 'a_to_b' goes from a1 to b1 on the service named for the two, 'a1_to_b1', which the model has not; add it to a _svc.yaml file", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"), ("net_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n")));
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: At }]\n", Harness.Telem("At", "100_000_000", Harness.Overridden("Count", "u8"), "S")));
		Assert.AreEqual("S", result.Model.Messages.Single().Routes.Single().Service.Name);
		Assert.IsNull(result.Model.Messages.Single().Routes.Single().Receiver);
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any(j => j.Name == "S")));
		Harness.Fails("At goes on 'Telemetry', which is not a service (S, Ops)", Harness.Nodes("dispatch: [{ telemetry: At }]\n").Concat(Harness.Calcs).Append(("net_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n")).Append(Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }")).ToArray());
		Harness.Fails("a commands block needs 'service'", Harness.With("a_cmd.yaml", "name: a\ncommands: [{ name: Cmd.Go, type: bool }]\n"));
	}

	[TestMethod]
	public void AShareNamingALinkGoesOnTheServiceNamedForItsRouteAndLink()
	{
		const string a = "dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Radio } }]\n", b = "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Radio } }]\n";
		(string, string) share = Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"), radio = Harness.Share("a_to_b_Radio", "100_000_000", "{ name: Baro.Altitude, type: f32 }", "link: radio\n");
		Harness.Fails("share 'a_to_b_Radio' goes from a1 to b1 over its link, radio, on the service named for the three, 'a1_to_b1_radio', which the model has not; add it to a _svc.yaml file", Harness.Model(a, b, share, radio));

		GeneratorResult result = Harness.Clean(Harness.Model(a, b, share, radio, ("radio_svc.yaml", "services: [{ name: a1_to_b1_radio, address: 239.255.3.1, port: 42000, max: 223 }]\n")));
		Node b1 = result.Model.Find("b1");
		Assert.AreEqual("a1_to_b1", result.Model.Messages.Single(i => i.FullName == "a1.a_to_b").ServiceTo(b1).Name);
		Assert.AreEqual("a1_to_b1_radio", result.Model.Messages.Single(i => i.FullName == "a1.a_to_b_Radio").ServiceTo(b1).Name);
		CollectionAssert.AreEqual(new[] { "a1_to_b1", "a1_to_b1_radio", "Ops" }, b1.Listens.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Send<::t::a1::a_to_b_Radio>, &::t::a1::Views::a_to_b_Radio_in, Control::FRAME<::t::Service::a1_to_b1_radio>>");
	}

	[TestMethod]
	public void AUnicastServiceHasOneListener()
	{
		const string commands = "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n";
		Harness.Fails("'C' is unicast at 127.0.0.1:40002, so only one node can listen on it, but a1 and b1 receive on it", Harness.Model("commands: a\n", "commands: a\n", ("net_svc.yaml", Harness.ServicesWith("C", "address: 127.0.0.1, port: 40002")), ("a_cmd.yaml", commands)));
		Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", ("net_svc.yaml", Harness.ServicesWith("a1_to_b1", "address: 127.0.0.1, port: 41001")), Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void ANodeListensOnEveryServiceCarryingItsFramesAndSendsOnEveryOneItPutsAFrameOn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
			Harness.Telem("At", "100_000_000", Harness.Overridden("Baro.Altitude", "f32")),
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"),
			("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
		CollectionAssert.AreEqual(new[] { "C" }, result.Model.Find("a1").Listens.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "a1_to_b1", "Ops" }, result.Model.Find("b1").Listens.Select(i => i.Name).ToArray());
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any(j => j.Name == "Telemetry")));
		CollectionAssert.AreEqual(new[] { "Telemetry", "a1_to_b1" }, result.Model.Find("a1").SendsOn.Select(i => i.Name).ToArray());
		Assert.AreEqual(0, result.Model.Find("b1").SendsOn.Count);

		string services = result.Files["t/Services.h"];
		StringAssert.Contains(services, "inline constexpr std::array<Control::service_t, 16> SERVICES = { { { \"S\", { 239, 255, 1, 1 }, 40000, false, 0 }, { \"Telemetry\", { 239, 255, 1, 2 }, 40001, false, 65 }, { \"C\", { 239, 255, 1, 3 }, 40002, false, 32 }, { \"a1_to_a2\", { 239, 255, 2, 1 }, 41000, false, 0 }, { \"a1_to_b1\", { 239, 255, 2, 1 }, 41001, false, 53 },");
		StringAssert.Contains(services, "inline constexpr size_t Telemetry = 1;");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "inline constexpr std::array<size_t, 1> LISTENS = { { ::t::Service::C } };");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "inline constexpr std::array<size_t, 2> SENDS = { { ::t::Service::Telemetry, ::t::Service::a1_to_b1 } };");
		StringAssert.Contains(result.Files["t/b1/Specs.h"], "inline constexpr std::array<size_t, 0> SENDS = {};");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr std::span<const size_t> SENDS = ::t::a1::SENDS;");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b1>>");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Send<::t::a1::At>, &::t::a1::Views::At_in, Control::FRAME<::t::Service::Telemetry>>");
	}

	[TestMethod]
	public void AFrameForAnotherNodeOnAListenedServiceIsIgnoredAndAnythingElseRejected()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { telemetry: At }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"),
			Harness.Telem("At", "100_000_000", Harness.Overridden("Baro.Altitude", "f32"), "a1_to_b1")));
		string node = result.Files["t/b1/Node.h"];
		StringAssert.Contains(node, "Control::Handler<\n\t\t\t\t::t::Service::a1_to_b1,\n\t\t\t\tControl::Held<::t::a1::a_to_b, &::t::b1::Inbox::a1_a_to_b>,\n\t\t\t\tControl::Left<::t::a1::At>\n\t\t\t>,");
		string handler = node[node.IndexOf("::t::Service::a1_to_b1,")..node.IndexOf("::t::Service::Ops,")];
		Assert.IsFalse(handler.Contains("Control::Command"), "no commands travel on a1_to_b1, so b1's handler for it takes none");
	}

	//A model where each of two b's sends b_to_a to a1, each on the service named for the two, and a takes its commands on C1, with more given to a's manifest line.
	private static (string, string)[] Pair(string a = "") => new[]
	{
		("Test_manifest.yaml", $"vehicle: Test\nnodes:\n  - node: a\n    name: a1\n{a}  - node: b\n    name: b1\n  - node: b\n    name: b2\n"),
		("a_node.yaml", Harness.Node("a", "10_000_000", "A", "commands: a\ndispatch: [{ share_rx: { node: b1, share: b_to_a } }, { share_rx: { node: b2, share: b_to_a } }]\n")),
		("b_node.yaml", Harness.Node("b", "20_000_000", "B", "dispatch: [{ share_tx: { node: a1, share: b_to_a } }]\n")),
		("net_svc.yaml", "services:\n  - { name: b1_to_a1, address: 239.255.1.1, port: 40000 }\n  - { name: b2_to_a1, address: 239.255.1.2, port: 40001 }\n  - { name: C1, address: 239.255.1.3, port: 40002 }\n"),
		("a_cmd.yaml", "name: a\nservice: C1\ncommands: [{ name: Cmd.Go, type: bool }]\n"),
		("b_to_a_share.yaml", "name: b_to_a\nperiod: 100_000_000\ndevices: [{ name: Seen, type: bool }]\n")
	}.Concat(Harness.Calcs).ToArray();

	[TestMethod]
	public void EachPhysicalNodeSendsAShareOnTheServiceNamedForItAndTheReceiver()
	{
		GeneratorResult result = Harness.Clean(Pair());
		Assert.AreEqual("b1_to_a1", result.Model.Messages.Single(i => i.FullName == "b1.b_to_a").ServiceTo(result.Model.Find("a1")).Name);
		Assert.AreEqual("b2_to_a1", result.Model.Messages.Single(i => i.FullName == "b2.b_to_a").ServiceTo(result.Model.Find("a1")).Name);
		Assert.AreEqual("C1", result.Model.Find("a1").CommandService.Name);
		CollectionAssert.AreEqual(new[] { "b1_to_a1", "b2_to_a1", "C1" }, result.Model.Find("a1").Listens.Select(i => i.Name).ToArray());

		Harness.Fails("'services' is not one of a manifest's node's properties: node, name, overrides, dispatch", Pair("    services: { b_to_a: S1 }\n"));
	}

	[TestMethod]
	public void EachServiceANodeListensOnHasAHandlerOfItsOwn()
	{
		string node = Harness.Clean(Pair()).Files["t/a1/Node.h"];
		StringAssert.Contains(node, "using receive_t = Control::Handlers<\n\t\t\tControl::Handler<\n\t\t\t\t::t::Service::b1_to_a1,\n\t\t\t\tControl::Held<::t::b1::b_to_a, &::t::a1::Inbox::b1_b_to_a>\n\t\t\t>,\n\t\t\tControl::Handler<\n\t\t\t\t::t::Service::b2_to_a1,\n\t\t\t\tControl::Held<::t::b2::b_to_a, &::t::a1::Inbox::b2_b_to_a>\n\t\t\t>,\n\t\t\tControl::Handler<\n\t\t\t\t::t::Service::C1,\n\t\t\t\tControl::Commands<\n\t\t\t\t\t&::t::a1::NODE_NAME,\n\t\t\t\t\t&::t::a1::Views::a_out,\n\t\t\t\t\tControl::Command<::t::a1::Command::Cmd_Go, &::t::a1::Views::a_out, 0>,");
	}

	//The base services with a1's share to b1 in shared memory.
	private static readonly (string, string) Shared = ("net_svc.yaml", Harness.ServicesWith("a1_to_b1", "shared: true"));

	[TestMethod]
	public void ASharedServiceCarriesOneShareFromOneNodeToAnother()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Shared, Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }")));
		Service shared = result.Model.Services.Single(i => i.Name == "a1_to_b1");
		Assert.IsTrue(shared.Shared && !shared.IsMulticast);
		CollectionAssert.AreEqual(new[] { "a1_to_b1", "Ops" }, result.Model.Find("b1").Listens.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/Services.h"], "{ \"a1_to_b1\", { 0, 0, 0, 0 }, 0, true, 53 }");
		StringAssert.Contains(result.Files["t/Services.h"], "The a1_to_b1 service, in shared memory.");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "Control::Handler<\n\t\t\t\t::t::Service::a1_to_b1,\n\t\t\t\tControl::Held<::t::a1::a_to_b, &::t::b1::Inbox::a1_a_to_b>\n\t\t\t>,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b1>>");
		StringAssert.Contains(result.Files["t/model.json"], "\"shared\": true");
	}

	[TestMethod]
	public void ASharedServiceHasNoAddressAndCarriesNothingATripleBufferWouldLoseOrShare()
	{
		Harness.Fails("service 'M' is shared memory, so it has no address or port", Harness.Model(("m_svc.yaml", "services: [{ name: M, shared: true, port: 41000 }]\n")));
		Harness.Fails("telemetry 'At' goes on 'a1_to_b1', shared memory between two nodes of one machine; telemetry goes out on a socket, to whatever outside the model listens", Harness.Model("dispatch: [{ telemetry: At }]\n", Shared, Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }", "a1_to_b1")));
		Harness.Fails("'a1_to_b1' is shared memory, a triple buffer with one writer and one reader, but carries both a1.a_to_b and a1.a_to_b_Two; shared memory carries one share each way between two nodes", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Two } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Two } }]\n", Shared,
			Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }"), Harness.Share("a_to_b_Two", "20_000_000", "{ name: Baro.Altitude, type: f32 }")));
		Harness.Fails("a1's commands go on 'a1_to_b1', shared memory, which keeps only the newest frame, so one could be lost", Harness.Model(Shared, ("a_cmd.yaml", "name: a\nservice: a1_to_b1\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
	}
}
