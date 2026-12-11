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
	public void EveryTelemetryShareAndCommandsBlockNamesItsServiceOrEachManifestLineDoes()
	{
		Harness.Fails("share 'a_to_b' names no service, and a1's manifest line gives it none; name one in its file, or in the line's services, a_to_b: <service>", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", ("a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\ndevices: [{ name: Count, type: u8 }]\n")));
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: At }]\n", Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }", "S")));
		Assert.AreEqual("S", result.Model.Messages.Single().Service.Name);
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any()));
		Harness.Fails("At goes on 'Telemetry', which is not a service (S)", Harness.Nodes("dispatch: [{ telemetry: At }]\n").Concat(Harness.Calcs).Append(("net_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n")).Append(Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }")).ToArray());
		Harness.Fails("commands 'a' name no service, and a1's manifest line gives them none; name one in their file, or in the line's services, a: <service>", Harness.With("a_cmd.yaml", "name: a\ncommands: [{ name: Cmd.Go, type: bool }]\n"));
	}

	[TestMethod]
	public void AUnicastServiceHasOneListener()
	{
		const string unicast = "services: [{ name: U, address: 127.0.0.1, port: 40010 }]\n";
		Harness.Fails("'U' is unicast at 127.0.0.1:40010, so only one node can listen on it, but a1 and b1 receive on it", Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_tx: { node: a1, share: b_to_a } }]\n",
			("u_svc.yaml", unicast), Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }", "U"), Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }", "U")));
		Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", ("u_svc.yaml", unicast), Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }", "U")));
	}

	[TestMethod]
	public void ANodeListensOnEveryServiceCarryingItsFramesAndSendsOnEveryOneItPutsAFrameOn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
			Harness.Telem("At", "100_000_000", "{ name: Baro.Altitude, type: f32 }"),
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"),
			("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
		CollectionAssert.AreEqual(new[] { "C" }, result.Model.Find("a1").Listens.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "S" }, result.Model.Find("b1").Listens.Select(i => i.Name).ToArray());
		Assert.IsFalse(result.Model.Nodes.Any(i => i.Listens.Any(j => j.Name == "Telemetry")));
		CollectionAssert.AreEqual(new[] { "S", "Telemetry" }, result.Model.Find("a1").SendsOn.Select(i => i.Name).ToArray());
		Assert.AreEqual(0, result.Model.Find("b1").SendsOn.Count);

		string services = result.Files["t/Services.h"];
		StringAssert.Contains(services, "inline constexpr std::array<Control::service_t, 3> SERVICES = { { { \"S\", { 239, 255, 1, 1 }, 40000, false, 53 }, { \"Telemetry\", { 239, 255, 1, 2 }, 40001, false, 56 }, { \"C\", { 239, 255, 1, 3 }, 40002, false, 32 } } };");
		StringAssert.Contains(services, "inline constexpr size_t Telemetry = 1;");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "inline constexpr std::array<size_t, 1> LISTENS = { { ::t::Service::C } };");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "inline constexpr std::array<size_t, 2> SENDS = { { ::t::Service::S, ::t::Service::Telemetry } };");
		StringAssert.Contains(result.Files["t/b1/Specs.h"], "inline constexpr std::array<size_t, 0> SENDS = {};");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr std::span<const size_t> SENDS = ::t::a1::SENDS;");
	}

	[TestMethod]
	public void AFrameForAnotherNodeOnAListenedServiceIsIgnoredAndAnythingElseRejected()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_tx: { node: a1, share: b_to_a } }]\n",
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"),
			Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }")));
		string messages = result.Files["t/b1/Messages.h"];
		StringAssert.Contains(messages, "if (Control::Matches(frame, length, b_to_a::SPEC))\n\t\t\treturn Control::rx_e::Ignored;");
		StringAssert.Contains(messages, "views.Receiver_out.rx.rejected++;\n\t\treturn Control::rx_e::Rejected;");
		Assert.IsFalse(messages.Contains("IsCommand"), "no commands travel on S, so b1's handler for it takes none");
	}

	//A model where each of two b's sends b_to_a, whose file names no service, on a group its manifest line chooses, a takes its commands on the group its line chooses, and a1 receives each b's on a socket of its own.
	private static (string, string)[] Chosen(string a = "    services: { a: C1 }\n", string b1 = "    services: { b_to_a: S1 }\n", string b2 = "    services: { b_to_a: S2 }\n") => new[]
	{
		("Test_manifest.yaml", $"vehicle: Test\nnodes:\n  - node: a\n{a}  - node: b\n{b1}  - node: b\n{b2}"),
		("a_node.yaml", Harness.Node("a", "10_000_000", "A", "commands: a\ndispatch: [{ share_rx: { node: b1, share: b_to_a } }, { share_rx: { node: b2, share: b_to_a } }]\n")),
		("b_node.yaml", Harness.Node("b", "20_000_000", "B", "dispatch: [{ share_tx: { node: a1, share: b_to_a } }]\n")),
		("net_svc.yaml", "services:\n  - { name: S1, address: 239.255.1.1, port: 40000 }\n  - { name: S2, address: 239.255.1.2, port: 40001 }\n  - { name: C1, address: 239.255.1.3, port: 40002 }\n  - { name: radio, address: 239.255.1.4, port: 40003, max: 60 }\n"),
		("a_cmd.yaml", "name: a\ncommands: [{ name: Cmd.Go, type: bool }]\n"),
		("b_to_a_share.yaml", "name: b_to_a\nperiod: 100_000_000\ndevices: [{ name: Seen, type: bool }]\n")
	}.Concat(Harness.Calcs).ToArray();

	[TestMethod]
	public void AManifestLineChoosesTheServiceEachOfItsPhysicalNodesSendsAndTakesCommandsOn()
	{
		GeneratorResult result = Harness.Clean(Chosen());
		Assert.AreEqual("S1", result.Model.Messages.Single(i => i.FullName == "b1.b_to_a").Service.Name);
		Assert.AreEqual("S2", result.Model.Messages.Single(i => i.FullName == "b2.b_to_a").Service.Name);
		Assert.AreEqual("C1", result.Model.Find("a1").CommandService.Name);
		CollectionAssert.AreEqual(new[] { "S1", "S2", "C1" }, result.Model.Find("a1").Listens.Select(i => i.Name).ToArray());

		Harness.Fails("share 'b_to_a' names no service, and b2's manifest line gives it none", Chosen(b2: ""));
		Harness.Fails("'b_to_c' is no telemetry or share b sends, nor the commands it takes, so it has no service to choose (did you mean 'b_to_a'?)", Chosen(b2: "    services: { b_to_c: S2 }\n"));
		Harness.Fails("b2's b_to_a goes on 'S3', which is not a service (S1, S2, C1, radio)", Chosen(b2: "    services: { b_to_a: S3 }\n"));
		Harness.Fails("commands 'a' name no service, and a1's manifest line gives them none", Chosen(a: ""));
	}

	[TestMethod]
	public void EachServiceANodeListensOnHasAHandlerOfItsOwn()
	{
		string messages = Harness.Clean(Chosen()).Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "switch (service)\n\t\t{\n\t\t\tcase ::t::Service::S1:\n\t\t\t\treturn Receive_S1(frame, length, inbox, views);\n\t\t\tcase ::t::Service::S2:\n\t\t\t\treturn Receive_S2(frame, length, inbox, views);\n\t\t\tcase ::t::Service::C1:\n\t\t\t\treturn Receive_C1(frame, length, inbox, views);");
		StringAssert.Contains(messages, "inline Control::rx_e Receive_S1(const uint8_t* const frame, const size_t length, Inbox& inbox, const Views& views)\n\t{\n\t\t// Step 1: Hold each message this node receives on it until the step taking it.\n\t\tif (Control::Matches(frame, length, ::t::b1::b_to_a::SPEC))");
		Assert.IsFalse(messages[messages.IndexOf("Receive_S2(const")..messages.IndexOf("Receive_C1(const")].Contains("B1::b_to_a"), "S2's handler takes only b2's frames");
		StringAssert.Contains(messages, "inline Control::rx_e Receive_C1(const uint8_t* const frame, const size_t length, [[maybe_unused]] Inbox& inbox, const Views& views)\n\t{\n\t\t// Step 1: Take a command addressed to this node, and leave one addressed to another.");
	}

	//Two shared-memory services, M and N, beside the base services.
	private static readonly (string, string) Shared = ("m_svc.yaml", "services:\n  - { name: M, shared: true }\n  - { name: N, shared: true }\n");

	[TestMethod]
	public void ASharedServiceCarriesOneShareFromOneNodeToAnother()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Shared, Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }", "M")));
		Service m = result.Model.Services.Single(i => i.Name == "M");
		Assert.IsTrue(m.Shared && !m.IsMulticast);
		CollectionAssert.AreEqual(new[] { "M" }, result.Model.Find("b1").Listens.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/Services.h"], "{ \"M\", { 0, 0, 0, 0 }, 0, true, 53 }");
		StringAssert.Contains(result.Files["t/Services.h"], "The M service, in shared memory.");
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "inline Control::rx_e Receive_M(const uint8_t* const frame");
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "transport.Send(a_to_b::SERVICE, frame, sizeof(frame));");
		StringAssert.Contains(result.Files["t/model.json"], "\"shared\": true");
	}

	[TestMethod]
	public void ASharedServiceHasNoAddressAndCarriesNothingATripleBufferWouldLoseOrShare()
	{
		Harness.Fails("service 'M' is shared memory, so it has no address or port", Harness.Model(("m_svc.yaml", "services: [{ name: M, shared: true, port: 41000 }]\n")));
		Harness.Fails("telemetry 'At' goes on 'M', shared memory between two nodes of one machine; telemetry goes out on a socket, to whatever outside the model listens", Harness.Model("dispatch: [{ telemetry: At }]\n", Shared, Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }", "M")));
		Harness.Fails("'M' is shared memory, a triple buffer with one writer and one reader, but carries both a1.a_to_b and a1.a_to_b_Two", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Two } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Two } }]\n", Shared,
			Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }", "M"), Harness.Share("a_to_b_Two", "20_000_000", "{ name: Baro.Altitude, type: f32 }", "M")));
		Harness.Fails("'M' is shared memory, a triple buffer with one reader, but a1.a_to_b goes to b1 and b2", Harness.Model("dispatch: [{ share_tx: { node: [b1, b2], share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Shared, Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }", "M"),
			("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n  - node: b\n    count: 2\n")));
		Harness.Fails("a1's commands go on 'M', shared memory, which keeps only the newest frame, so one could be lost", Harness.Model(Shared, ("a_cmd.yaml", "name: a\nservice: M\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
	}
}
