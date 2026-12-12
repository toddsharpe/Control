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
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }]\n", "dispatch: [{ telemetry: Bt }, { share_tx: { node: a1, share: b_to_a } }]\n",
			Harness.Telem("Bt", "100_000_000", "{ name: rx.rejected, type: u32 }, " + Harness.Overridden("Seen", "bool")), Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }")));
		CollectionAssert.AreEqual(new[] { "b1.Bt", "b1.b_to_a" }, result.Model.Find("b1").Sends.Select(i => i.FullName).ToArray());
		Assert.AreEqual(5L, result.Model.Find("b1").Sends[0].Divider);
	}

	[TestMethod]
	public void ADefinitionTwoNodesListIsEachOnesOwnMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: Health }]\n", "dispatch: [{ telemetry: Health }]\n", Harness.Telem("Health", "100_000_000", "{ name: rx.rejected, type: u32 }")));
		CollectionAssert.AreEqual(new[] { "a1.Health", "b1.Health" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		CollectionAssert.AreEqual(new[] { 10L, 5L }, result.Model.Messages.Select(i => i.Divider).ToArray());
		Assert.AreSame(result.Model.Find("a1").Find("rx.rejected"), result.Model.Messages[0].Fields.Single().Field);
		Assert.AreSame(result.Model.Find("b1").Find("rx.rejected"), result.Model.Messages[1].Fields.Single().Field);
	}

	[TestMethod]
	public void EachDefinitionIsNamedByItsFile()
	{
		Harness.Fails("'a_to_c' is not its file's name; a_to_b_share.yaml defines a_to_b, since a file is found by the name it defines", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
			("a_to_b_share.yaml", "name: a_to_c\nperiod: 100_000_000\nservice: S\ndevices: [" + Count + "]\n")));
	}

	[TestMethod]
	public void EveryDefinitionIsSentAndEveryListingDefined()
	{
		Harness.Fails("share 'a_to_b' is sent by no node; add a share_tx step to its sender's dispatch", Harness.Model("", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("share 'a_to_bx' would be nodes/a/share/a_to_bx_share.yaml or share/a_to_bx_share.yaml or imports/a_to_bx_share.yaml, and there is none of them", Harness.Model("dispatch: [{ share_tx: { node: bx1, share: a_to_bx } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("telemetry 'a_to_b' would be nodes/a/telem/a_to_b_telem.yaml or telem/a_to_b_telem.yaml or imports/a_to_b_telem.yaml, and there is none of them", Harness.Model("dispatch: [{ telemetry: a_to_b }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("a1's share_tx names { node: b1, share: a_to_b } twice", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
	}

	[TestMethod]
	public void AShareGoesToTheNodesItsSendersEntriesNameEachNamingItsSenderBack()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		CollectionAssert.AreEqual(new[] { "b1" }, result.Model.Messages.Single().Receivers.Select(i => i.Name).ToArray());

		GeneratorResult named = Harness.Clean(Harness.Model("dispatch: [{ share_rx: { node: b1, share: Status } }]\n", "dispatch: [{ share_tx: { node: a1, share: Status } }]\n", Harness.Share("Status", "100_000_000", "{ name: Seen, type: bool }")));
		Assert.AreEqual("b1.Status", named.Model.Messages.Single().FullName);
		CollectionAssert.AreEqual(new[] { "a1" }, named.Model.Messages.Single().Receivers.Select(i => i.Name).ToArray());

		Harness.Fails("a1 sends 'a_to_b' to b1, whose dispatch has no share_rx: { node: a1, share: a_to_b }", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("b1 takes 'a_to_b' from a1, whose dispatch has no share_tx sending it to b1", Harness.Model("dispatch: [{ share_tx: { node: a2, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count), ("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    name: a1\n  - node: a\n    name: a2\n  - node: b\n    name: b1\n")));
		Harness.Fails("'a_to_b': a share_tx step names the node it goes to and the share, as share_tx: { node: pad1, share: a_to_b }", Harness.Model("dispatch: [{ share_tx: a_to_b }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("a share_tx step needs 'node'", Harness.Model("dispatch: [{ share_tx: { share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", Count)));
		Harness.Fails("share 'c_to_b' would be nodes/b/share/c_to_b_share.yaml or share/c_to_b_share.yaml or imports/c_to_b_share.yaml, and there is none of them", Harness.Model("", "dispatch: [{ share_rx: { node: c1, share: c_to_b } }]\n"));
	}

	[TestMethod]
	public void TwoSharesGoBetweenTheSameNodesEachOnItsOwnSchedule()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Slow } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Slow } }]\n",
			Harness.Share("a_to_b", "100_000_000", Count), Harness.Share("a_to_b_Slow", "1_000_000_000", "{ name: Baro.Altitude, type: f32 }")));
		CollectionAssert.AreEqual(new[] { "a1.a_to_b", "a1.a_to_b_Slow" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		Assert.IsTrue(result.Model.Messages.All(i => i.Receivers.Single().Name == "b1"));
		Assert.AreEqual(1_000_000_000L, result.Model.Messages[1].Period);
	}

	[TestMethod]
	public void EachFieldIsWrittenOut()
	{
		Harness.Fails("'*': a telemetry or share names each field it carries, so write the fields out", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: \"*\", type: u8 }")));
		Harness.Fails("'Baro.*': a telemetry or share names each field it carries", Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: \"Baro.*\", type: f32 }")));
	}

	[TestMethod]
	public void APeriodIsAWholeNumberOfNanoseconds()
	{
		static (string, string)[] Every(string period, params (string, string)[] more) => Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", more.Append(Harness.Share("a_to_b", period, Count)).ToArray());
		Harness.Fails("a_to_b's period: '10ms' has the unit 'ms'; a number takes none, a time being a whole number of nanoseconds", Every("10ms"));
		Harness.Fails("a_to_b's period: '10Hz' has the unit 'Hz'", Every("10Hz"));
		Harness.Fails("a_to_b's period is '2.5', which is not a whole number of nanoseconds", Every("2.5"));
		Harness.Fails("a_to_b's period is 0 ns; a period is positive", Every("0"));
		Assert.AreEqual(20_000_000L, Harness.Clean(Every("20_000_000")).Model.Messages[0].Period);
		Assert.AreEqual(60_000_000L, Harness.Clean(Every("3 * tick", ("rates_const.yaml", "constants:\n  tick: 20_000_000\n"))).Model.Messages[0].Period);
	}
}
