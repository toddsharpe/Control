using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Tests;

//A link budget is worked out for each service whose entry names a limit: what it carries each second, each frame with its datagram's IPv4 and UDP headers, from a manifest every physical node's frames and from one file each frame once, failing past a limit given in bits per second.
[TestClass]
public class BudgetTest
{
	//The base services, S with the limit given.
	private static (string, string) Services(string limit) =>
		("net_svc.yaml", $"services:\n  - {{ name: S, address: 239.255.1.1, port: 40000, limit: {limit} }}\n  - {{ name: Telemetry, address: 239.255.1.2, port: 40001 }}\n  - {{ name: C, address: 239.255.1.3, port: 40002 }}\n");

	//a's Count every 20 ms on S, a 53-byte frame, 81 bytes as a datagram, 32400 bit/s from each sender.
	private static readonly (string, string) Share = Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }");

	//Two physical nodes of a, each sending a_to_b on S, which is limited as given.
	private static (string, string)[] TwoSenders(string limit) => Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a2, share: a_to_b } }]\n", Services(limit), Share,
		("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    count: 2\n  - node: b\n"));

	//The budget of a model, from a manifest or from one file, and what it found past a limit.
	private static (string Text, List<string> Over) Report(Model model, bool vehicle)
	{
		List<string> over = new();
		return (Budget.Report(model, vehicle, over), over);
	}

	[TestMethod]
	public void AVehiclesBudgetCountsEveryPhysicalNodesFramesWithTheirDatagramsHeaders()
	{
		(string text, List<string> over) = Report(Harness.Clean(TwoSenders("show")).Model, true);
		StringAssert.Contains(text, "S, 239.255.1.1:40000, limit show\n");
		StringAssert.Contains(text, "  a1.a_to_b  every 20 ms       53 B     50/s   32.4 kbit/s\n");
		StringAssert.Contains(text, "  a2.a_to_b  every 20 ms       53 B     50/s   32.4 kbit/s\n");
		StringAssert.Contains(text, "  total                                100/s   64.8 kbit/s\n");
		Assert.IsFalse(text.Contains("Telemetry,"), "a service with no limit has no budget");
		Assert.AreEqual(0, over.Count);
	}

	[TestMethod]
	public void EveryServicesColumnsLineUpWithAFramesGatesLast()
	{
		(string, string) services = ("net_svc.yaml", "services:\n  - { name: S, address: 239.255.1.1, port: 40000, limit: show }\n  - { name: Telemetry, address: 239.255.1.2, port: 40001, limit: show }\n  - { name: C, address: 239.255.1.3, port: 40002 }\n");
		(string, string) gated = Harness.Telem("Bt", "100_000_000", "{ name: Seen, type: bool }", more: "gates: [Seen]\n");
		(string text, _) = Report(Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { telemetry: Bt }]\n", services, Share, gated)).Model, true);
		StringAssert.Contains(text, "  a1.a_to_b  every 20 ms       53 B     50/s   32.4 kbit/s\n");
		StringAssert.Contains(text, "  b1.Bt      every 100 ms      53 B     10/s    6.5 kbit/s  while Seen\n");
	}

	[TestMethod]
	public void ALimitInBitsPerSecondFailsABudgetPastIt()
	{
		(string text, List<string> over) = Report(Harness.Clean(TwoSenders("64800")).Model, true);
		StringAssert.Contains(text, "64.8 kbit/s  100% of its limit\n");
		Assert.AreEqual(0, over.Count);

		(text, over) = Report(Harness.Clean(TwoSenders("64_799")).Model, true);
		StringAssert.Contains(text, "  100% of its limit, past it\n");
		CollectionAssert.AreEqual(new[] { "S carries 64800 bit/s, past its limit of 64799" }, over);
	}

	[TestMethod]
	public void OneFileAloneCountsEachOfItsFramesOnce()
	{
		(GeneratorResult result, Diagnostics diagnostics) = Harness.Render("a_to_b_share.yaml", Services("show"), Share);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		(string text, List<string> over) = Report(result.Model, false);
		StringAssert.Contains(text, "link budget of each frame once, as one sender sends it");
		StringAssert.Contains(text, "  a_to_b  every 20 ms       53 B     50/s   32.4 kbit/s\n");

		(result, diagnostics) = Harness.Render("Up_telem.yaml", Services("show"), ("Up_telem.yaml", "name: Up\nperiod: 100_000_000\ndevices: [{ name: Count, type: u8 }]\n"));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		(text, _) = Report(result.Model, false);
		StringAssert.Contains(text, "not budgeted here, naming no service in their files: Up\n");
		Assert.IsFalse(text.Contains("S, 239"), "a file alone budgets only the limited services it names");
	}

	[TestMethod]
	public void ConsolesAndCommandsGoWhenTheyGoSoTheyAreNotedNotCounted()
	{
		(string text, _) = Report(Harness.Clean(Harness.Model("console: S\n", Services("show"), ("a_cmd.yaml", "name: a\nservice: S\ncommands: [{ name: Cmd.Go, type: bool }]\n"))).Model, true);
		StringAssert.Contains(text, "  a1's console   a frame of up to 1423 B each cycle it prints, not counted\n");
		StringAssert.Contains(text, "  a1's commands  a frame each time the operator sends one, not counted\n");
		StringAssert.Contains(text, "0/s       0 bit/s\n");
	}

	[TestMethod]
	public void ALimitIsShowOrBitsPerSecond()
	{
		Harness.Fails("service 'S' has limit 'fast': a limit is show, to report its link budget, or the bits per second it carries at most, as 10000000 for 10 Mbit/s", Harness.Model(Services("fast")));
		Harness.Fails("service 'S' has limit '0'", Harness.Model(Services("0")));
		StringAssert.Contains(Harness.Clean(TwoSenders("show")).Files["t/model.json"], "\"limit\": \"show\"");
		StringAssert.Contains(Harness.Clean(TwoSenders("10000000")).Files["t/model.json"], "\"limit\": 10000000");

		(string text, _) = Report(Harness.Clean(Harness.Model()).Model, true);
		StringAssert.StartsWith(text, "no service names a limit");
	}
}
