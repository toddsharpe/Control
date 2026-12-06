using System.Linq;

namespace Ctrlgen.Tests;

//What resolving makes of messages: each receiver's copies and counts, forwarding, and the node order.
[TestClass]
public class ModelTest
{
	[TestMethod]
	public void AReceiverGetsTheSendersFieldsUnderItsNameAndACountPerMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", "100_000_000ns", "{ name: Baro.Altitude, type: f32 }, { name: Count, type: u8 }")));
		Node b = result.Model.Find("b1");
		Field copy = b.Find("a1.Count");
		Assert.AreEqual(FieldKind.Mirror, copy.Kind);
		Assert.AreEqual("u8", copy.Type.Schema);
		Assert.AreEqual(3, (int)(System.Numerics.BigInteger)copy.Default.Elements[0]);
		CollectionAssert.IsSubsetOf(new[] { "Rx.Rejected", "Rx.a1.a_to_b.Count", "Rx.a1.a_to_b.Time", "Rx.a1.a_to_b.Stamp" }, b.Inputs.Select(i => i.Name).ToArray());
		Assert.AreEqual(10, result.Model.Messages[0].Divider);
	}

	[TestMethod]
	public void ATelemetryCarriesTheFieldsItNamesInOrderOwnAndReceivedAlike()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [At]\nshare_tx: [a_to_b]\nshare_rx: [b_to_a]\n", "share_tx: [b_to_a]\nshare_rx: [a_to_b]\n",
			Harness.Telem("At", "100_000_000ns", "{ name: Count, type: u8 }, { name: Baro.Altitude, type: f32 }, { name: b1.Seen, type: bool }, { name: Rx.b1.b_to_a.Count, type: u32 }"),
			Harness.Share("a_to_b", "100_000_000ns", "{ name: Count, type: u8 }"),
			Harness.Share("b_to_a", "100_000_000ns", "{ name: Seen, type: bool }")));
		Message telemetry = result.Model.Messages.Single(i => i.Telemetry);
		CollectionAssert.AreEqual(new[] { "Count", "Baro.Altitude", "b1.Seen", "Rx.b1.b_to_a.Count" }, telemetry.Fields.Select(i => i.Path).ToArray());
	}

	[TestMethod]
	public void AForwardedFieldSettlesWhateverOrderTheMessagesAreIn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry: [At]\nshare_rx: [b_to_a]\n", "share_tx: [b_to_a]\n",
			Harness.Telem("At", "100_000_000ns", "{ name: b1.Seen, type: bool }"),
			Harness.Share("b_to_a", "100_000_000ns", "{ name: Seen, type: bool }")));
		Assert.IsNotNull(result.Model.Find("ground1").Find("a1.b1.Seen"));
	}

	[TestMethod]
	public void NodesAreIndexedInNameOrder()
	{
		GeneratorResult result = Harness.Clean(("zed_node.yaml", "name: zed\nrate: 10Hz\n"), ("alpha_node.yaml", "name: alpha\nrate: 10Hz\n"));
		CollectionAssert.AreEqual(new[] { "alpha1", "zed1" }, result.Model.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual(1, result.Model.Find("zed1").Index);
	}

	[TestMethod]
	public void ACommandIsAnInputWithItsNamesCrc()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Arm, type: bool }]\n"));
		Field command = result.Model.Find("a1").Find("Cmd.Arm");
		Assert.AreEqual(FieldKind.Command, command.Kind);
		Assert.AreEqual(0x2FE844F8u, command.Hash);
		Assert.IsNotNull(result.Model.Find("a1").Find("Rx.Commands.Valid"));
	}
}
