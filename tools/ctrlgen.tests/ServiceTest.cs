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
	public void EveryTelemetryShareAndCommandsBlockNamesItsService()
	{
		Harness.Fails("a share needs 'service'", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", ("a_to_b_share.yaml", "name: a_to_b\nperiod: 100ms\ndevices: [{ name: Count, type: u8 }]\n")));
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [At]\n", Harness.Telem("At", "100ms", "{ name: Count, type: u8 }", "S")));
		Assert.AreEqual("S", result.Model.Messages.Single().Service.Name);
		CollectionAssert.AreEqual(new[] { "S" }, result.Model.Find("ground1").Listens.Select(i => i.Name).ToArray());
		Harness.Fails("At goes on 'Telemetry', which is not a service (S)", Harness.Nodes("telemetry: [At]\n").Concat(Harness.Calcs).Append(("net_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n")).Append(Harness.Telem("At", "100ms", "{ name: Count, type: u8 }")).ToArray());
		Harness.Fails("a1's commands names no service; give it one (S, Telemetry, C)", Harness.With("a_cmd.yaml", "name: a\ncommands: [{ name: Cmd.Go, type: bool }]\n"));
	}

	[TestMethod]
	public void AUnicastServiceHasOneListener()
	{
		const string unicast = "services: [{ name: U, address: 127.0.0.1, port: 40010 }]\n";
		Harness.Fails("'U' is unicast at 127.0.0.1:40010, so only one node can listen on it, but a1 and b1 receive on it", Harness.Model("share_tx: [a_to_b]\nshare_rx: [b_to_a]\n", "share_tx: [b_to_a]\nshare_rx: [a_to_b]\n",
			("u_svc.yaml", unicast), Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }", "U"), Harness.Share("b_to_a", "100ms", "{ name: Seen, type: bool }", "U")));
		Harness.Clean(Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", ("u_svc.yaml", unicast), Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }", "U")));
	}

	[TestMethod]
	public void ANodeListensOnEveryServiceCarryingItsFrames()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [At]\nshare_tx: [a_to_b]\n", "share_rx: [a_to_b]\n",
			Harness.Telem("At", "100ms", "{ name: Baro.Altitude, type: f32 }"),
			Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }"),
			("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
		CollectionAssert.AreEqual(new[] { "C" }, result.Model.Find("a1").Listens.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "S" }, result.Model.Find("b1").Listens.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "Telemetry" }, result.Model.Find("ground1").Listens.Select(i => i.Name).ToArray());

		string services = result.Files["t/Services.h"];
		StringAssert.Contains(services, "inline constexpr std::array<Control::service_t, 3> SERVICES = { { { \"S\", { 239, 255, 1, 1 }, 40000 }, { \"Telemetry\", { 239, 255, 1, 2 }, 40001 }, { \"C\", { 239, 255, 1, 3 }, 40002 } } };");
		StringAssert.Contains(services, "inline constexpr size_t Telemetry = 1;");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "inline constexpr std::array<size_t, 1> LISTENS = { { ::T::Service::C } };");
	}

	[TestMethod]
	public void AFrameForAnotherNodeOnAListenedServiceIsIgnoredAndAnythingElseRejected()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share_tx: [a_to_b]\nshare_rx: [b_to_a]\n", "share_tx: [b_to_a]\nshare_rx: [a_to_b]\n",
			Harness.Share("a_to_b", "100ms", "{ name: Count, type: u8 }"),
			Harness.Share("b_to_a", "100ms", "{ name: Seen, type: bool }")));
		string messages = result.Files["t/b1/Messages.h"];
		StringAssert.Contains(messages, "if (Control::Matches(frame, length, b_to_a::SPEC))\n\t\t\treturn Control::rx_e::Ignored;");
		StringAssert.Contains(messages, "in.Rx.Rejected++;\n\t\treturn Control::rx_e::Rejected;");
		StringAssert.Contains(messages, "if (!Control::IsFor(frame, NODE_NAME))\n\t\t\t\treturn Control::rx_e::Ignored;");
	}
}
