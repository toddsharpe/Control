using System.Linq;

namespace Ctrlgen.Tests;

//Services say where frames go, each share and commands block names one, and each node listens on those carrying its frames.
[TestClass]
public class ServiceTest
{
	[TestMethod]
	public void AServiceIsNamedOnceOnAPortOfItsOwn()
	{
		Harness.Fails("service 'S' is declared twice", ("s.svc", "service S 239.255.1.1:40000\nservice S 239.255.1.2:40001\n"));
		Harness.Fails("services 'S' and 'T' share port 40000", ("s.svc", "service S 239.255.1.1:40000\nservice T 239.255.1.2:40000\n"));
		Harness.Fails("expected an IPv4 address such as 239.255.47.1, found '300.1.1.1'", ("s.svc", "service S 300.1.1.1:40000\n"));
		Harness.Fails("port 70000 is not between 1 and 65535", ("s.svc", "service S 239.255.1.1:70000\n"));
		Harness.Fails("which no node can listen on", ("s.svc", "service S 0.0.0.0:40000\n"));
	}

	[TestMethod]
	public void EveryShareAndCommandsBlockNamesAServiceAndTelemetryGoesOnTelemetryUnlessItNamesAnother()
	{
		Harness.Fails("M names no service; end its line with on <Service> (S, Telemetry, C)", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns\n\tu8 Count\n")));
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\n", ("At.telem", "telemetry At 100_000_000ns on S\n\tu8 Count\n")));
		Assert.AreEqual("S", result.Model.Messages.Single().Service.Name);
		CollectionAssert.AreEqual(new[] { "S" }, result.Model.Find("ground1").Listens.Select(i => i.Name).ToArray());
		Harness.Fails("telemetry goes on the service named 'Telemetry' unless it names another, and the model has none; add it to the .svc file", ("nodes.node", Harness.NodesWith("telemetry At\n")), ("net.svc", "service S 239.255.1.1:40000\n"), ("At.telem", "telemetry At 100_000_000ns\n\tu8 Count\n"));
		Harness.Fails("a1's commands names no service", Harness.With("a.cmd", "commands a\nbool Cmd.Go\n"));
	}

	[TestMethod]
	public void AUnicastServiceHasOneListener()
	{
		Harness.Fails("'U' is unicast at 127.0.0.1:40010, so only one node can listen on it, but a1 and b1 receive on it", Harness.Model("share M\n", "share N\n",
			("u.svc", "service U 127.0.0.1:40010\n"), ("M.share", "share M -> b 100_000_000ns on U\n\tu8 Count\n"), ("N.share", "share N -> a 100_000_000ns on U\n\tbool Seen\n")));
		Harness.Clean(Harness.Model("share M\n", ("u.svc", "service U 127.0.0.1:40010\n"), ("M.share", "share M -> b 100_000_000ns on U\n\tu8 Count\n")));
	}

	[TestMethod]
	public void ANodeListensOnEveryServiceCarryingItsFrames()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\nshare M\n",
			("At.telem", "telemetry At 100_000_000ns\n\tf32 Baro.Altitude\n"),
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n"),
			("a.cmd", "commands a on C\nbool Cmd.Go\n")));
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
		GeneratorResult result = Harness.Clean(Harness.Model("share M\n", "share N\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n"),
			("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")));
		string messages = result.Files["t/b1/Messages.h"];
		StringAssert.Contains(messages, "if (Control::Matches(frame, length, N::SPEC))\n\t\t\treturn Control::rx_e::Ignored;");
		StringAssert.Contains(messages, "in.Rx.Rejected++;\n\t\treturn Control::rx_e::Rejected;");
		StringAssert.Contains(messages, "if (!Control::IsFor(frame, NODE_NAME))\n\t\t\t\treturn Control::rx_e::Ignored;");
	}
}
