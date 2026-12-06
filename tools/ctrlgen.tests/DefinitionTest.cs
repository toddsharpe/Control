using System.Linq;

namespace Ctrlgen.Tests;

//A telemetry or share is defined once in a file of its own, names each field it carries with its type, and is sent by each node whose file lists it; a share's name says its route, which its nodes' files agree with.
[TestClass]
public class DefinitionTest
{
	private const string Count = "{ name: Count, type: u8 }";

	[TestMethod]
	public void ANodeSendsWhatItsFileLists()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share_rx: [b_to_a]\n", "telemetry: [Bt]\nshare_tx: [b_to_a]\n",
			Harness.Telem("Bt", "100_000_000ns", "{ name: Seen, type: bool }, { name: Rx.Rejected, type: u32 }"), Harness.Share("b_to_a", "100_000_000ns", "{ name: Seen, type: bool }")));
		CollectionAssert.AreEqual(new[] { "b1.Bt", "b1.b_to_a" }, result.Model.Find("b1").Sends.Select(i => i.FullName).ToArray());
		Assert.AreEqual(5L, result.Model.Find("b1").Sends[0].Divider);
	}

	[TestMethod]
	public void ADefinitionTwoNodesListIsEachOnesOwnMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [Health]\n", "telemetry: [Health]\n", Harness.Telem("Health", "100_000_000ns", "{ name: Rx.Rejected, type: u32 }")));
		CollectionAssert.AreEqual(new[] { "a1.Health", "b1.Health" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		CollectionAssert.AreEqual(new[] { 10L, 5L }, result.Model.Messages.Select(i => i.Divider).ToArray());
		Assert.IsNotNull(result.Model.Find("ground1").Find("a1.Rx.Rejected"));
		Assert.IsNotNull(result.Model.Find("ground1").Find("b1.Rx.Rejected"));
	}

	[TestMethod]
	public void EachDefinitionIsNamedByItsFile()
	{
		Harness.Fails("'a_to_c' is not its file's name; a_to_b_share.yaml defines a_to_b, since a file is found by the name it defines", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n",
			("a_to_b_share.yaml", "name: a_to_c\nperiod: 100ms\nservice: S\ndevices: [" + Count + "]\n")));
	}

	[TestMethod]
	public void EveryDefinitionIsSentAndEveryListingDefined()
	{
		Harness.Fails("share 'a_to_b' is sent by no node; add it to its sender's share_tx", Harness.Model("", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("share 'a_to_bx' would be a/a_to_bx_share.yaml or share/a_to_bx_share.yaml, and there is neither", Harness.Model("share_tx: [a_to_bx]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("telemetry 'a_to_b' would be a/a_to_b_telem.yaml or telem/a_to_b_telem.yaml, and there is neither", Harness.Model("telemetry: [a_to_b]\nshare_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("a1 lists 'a_to_b' twice", Harness.Model("share_tx: [a_to_b, a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
	}

	[TestMethod]
	public void AShareIsNamedForItsRouteWhichItsNodesFilesAgreeWith()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		CollectionAssert.AreEqual(new[] { "b1" }, result.Model.Messages.Single().Receivers.Select(i => i.Name).ToArray());

		Harness.Fails("share 'Status' is named for no route; name it <Sender>_to_<Receiver> after the nodes it goes between, as a_to_b, or <Sender>_to_<Receiver>_<Label> for another share on the route, as a_to_b_Status", Harness.Model("share_tx: [Status]\n", "share_rx: [Status]\n", Harness.Share("Status", "100ms", Count)));
		Harness.Fails("b lists 'a_to_b' in its share_tx, which by its name a sends", Harness.Model("share_rx: [a_to_b]\n", "share_tx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("a lists 'a_to_b' in its share_rx, which by its name goes to b", Harness.Model("share_tx: [a_to_b]\nshare_rx: [a_to_b]\n", "", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("share 'a_to_b' goes to b, whose node file lists it in no share_rx", Harness.Model("share_tx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", Count)));
		Harness.Fails("share 'c_to_b' would be b/c_to_b_share.yaml or share/c_to_b_share.yaml, and there is neither", Harness.Model("", "share_rx: [c_to_b]\n"));
	}

	[TestMethod]
	public void ARouteCarriesAnotherShareUnderALabelAfterItsReceiver()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share_tx: [a_to_b, a_to_b_Slow]\n", "share_rx: [a_to_b, a_to_b_Slow]\n",
			Harness.Share("a_to_b", "100ms", Count), Harness.Share("a_to_b_Slow", "1s", "{ name: Baro.Altitude, type: f32 }")));
		CollectionAssert.AreEqual(new[] { "a1.a_to_b", "a1.a_to_b_Slow" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		Assert.IsTrue(result.Model.Messages.All(i => i.Receivers.Single().Name == "b1"));
		Assert.AreEqual(1_000_000_000L, result.Model.Messages[1].Period);

		Harness.Fails("share 'a_to_b_x' could go from a to b or from a to b_x; name it so only one route reads from it",
			Harness.Model("share_tx: [a_to_b_x]\n", "", Harness.Share("a_to_b_x", "100ms", Count), ("b_x_node.yaml", "name: b_x\nrate: 10Hz\nshare_rx: [a_to_b_x]\n")));
	}

	[TestMethod]
	public void EachFieldIsWrittenOut()
	{
		Harness.Fails("'*': a telemetry or share names each field it carries, so write the fields out", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", "{ name: \"*\", type: u8 }")));
		Harness.Fails("'Baro.*': a telemetry or share names each field it carries", Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100ms", "{ name: \"Baro.*\", type: f32 }")));
	}

	[TestMethod]
	public void APeriodIsATime()
	{
		static (string, string)[] Every(string period, params (string, string)[] more) => Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", more.Append(Harness.Share("a_to_b", period, Count)).ToArray());
		Harness.Fails("a_to_b's period: '10Hz' has the unit 'Hz'; a time takes ns, us, ms or s", Every("10Hz"));
		Harness.Fails("a_to_b is sent every '20', which is not a time; give it a unit, such as 20ms", Every("20"));
		Assert.AreEqual(20_000_000L, Harness.Clean(Every("20ms")).Model.Messages[0].Period);
		Assert.AreEqual(30_000_000L, Harness.Clean(Every("3 * Tick", ("rates_const.yaml", "constants:\n  Tick: 0.01s\n"))).Model.Messages[0].Period);
		Assert.AreEqual(20_000_000L, Harness.Clean(Every("20_000_000ns")).Model.Messages[0].Period);
	}
}
