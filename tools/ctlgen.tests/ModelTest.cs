using System.Linq;

namespace Ctlgen.Tests;

//What resolving makes of messages: each receiver's copies and counts, the wildcards, forwarding, and the node order.
[TestClass]
public class ModelTest
{
	[TestMethod]
	public void AReceiverGetsTheSendersFieldsUnderItsNameAndACountPerMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.With("m.msg", "message M a -> b 10Hz\n\tBaro.Altitude\n\tCount\n"));
		Node b = result.Model.Find("b");
		Field copy = b.Find("a.Count");
		Assert.AreEqual(FieldKind.Mirror, copy.Kind);
		Assert.AreEqual("u8", copy.Type.Schema);
		Assert.AreEqual(3, (int)(System.Numerics.BigInteger)copy.Default.Elements[0]);
		CollectionAssert.IsSubsetOf(new[] { "Rx.Rejected", "Rx.a.M.Count", "Rx.a.M.Time", "Rx.a.M.Stamp" }, b.Inputs.Select(i => i.Name).ToArray());
		Assert.AreEqual(10, result.Model.Messages[0].Divider);
	}

	[TestMethod]
	public void StarIsTheNodesOwnFieldsAndADotStarPrefixReachesInputsToo()
	{
		GeneratorResult result = Harness.Clean(("nodes.node", Harness.Nodes),
			("m.msg", "message M a -> b 10Hz\n\tCount\nmessage S b -> a 10Hz\n\tSeen\n"),
			("t.telem", "telemetry a 10Hz\n\t*\n\tb.*\n\tRx.b.*\n"));
		Message telemetry = result.Model.Messages.Single(i => i.Telemetry);
		CollectionAssert.AreEqual(new[] { "Baro.Altitude", "Count", "b.Seen", "Rx.b.S.Count", "Rx.b.S.Time", "Rx.b.S.Stamp" }, telemetry.Fields.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void AForwardedFieldSettlesWhateverOrderTheMessagesAreIn()
	{
		GeneratorResult result = Harness.Clean(("nodes.node", Harness.Nodes),
			("t.telem", "telemetry b 10Hz\n\ta.*\n"),
			("m.msg", "message M a -> b 10Hz\n\tCount\n"));
		Assert.IsNotNull(result.Model.Find("ground").Find("b.a.Count"));
	}

	[TestMethod]
	public void NodesAreIndexedInNameOrder()
	{
		GeneratorResult result = Harness.Clean(("z.node", "node zed 10Hz\n"), ("a.node", "node alpha 10Hz\n"));
		CollectionAssert.AreEqual(new[] { "alpha", "zed" }, result.Model.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual(1, result.Model.Find("zed").Index);
	}

	[TestMethod]
	public void ACommandIsAnInputWithItsNamesCrc()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a.cmd", "commands a\nbool Cmd.Arm\n"));
		Field command = result.Model.Find("a").Find("Cmd.Arm");
		Assert.AreEqual(FieldKind.Command, command.Kind);
		Assert.AreEqual(0x2FE844F8u, command.Hash);
		Assert.IsNotNull(result.Model.Find("a").Find("Rx.Commands.Valid"));
	}
}
