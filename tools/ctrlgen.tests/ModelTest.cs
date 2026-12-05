using System.Linq;

namespace Ctrlgen.Tests;

//What resolving makes of messages: each receiver's copies and counts, the wildcards, forwarding, and the node order.
[TestClass]
public class ModelTest
{
	[TestMethod]
	public void AReceiverGetsTheSendersFieldsUnderItsNameAndACountPerMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tBaro.Altitude\n\tCount\n")));
		Node b = result.Model.Find("b");
		Field copy = b.Find("a.Count");
		Assert.AreEqual(FieldKind.Mirror, copy.Kind);
		Assert.AreEqual("u8", copy.Type.Schema);
		Assert.AreEqual(3, (int)(System.Numerics.BigInteger)copy.Default.Elements[0]);
		CollectionAssert.IsSubsetOf(new[] { "Rx.Rejected", "Rx.a.M.Count", "Rx.a.M.Time", "Rx.a.M.Stamp" }, b.Inputs.Select(i => i.Name).ToArray());
		Assert.AreEqual(10, result.Model.Messages[0].Divider);
	}

	[TestMethod]
	public void ATelemetryCarriesTheFieldsItNamesInOrderOwnAndReceivedAlike()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\nshare M\n", "share N\n",
			("At.telem", "telemetry At 100_000_000ns\n\tCount\n\tBaro.Altitude\n\tb.Seen\n\tRx.b.N.Count\n"),
			("M.share", "share M -> b 100_000_000ns on S\n\tCount\n"),
			("N.share", "share N -> a 100_000_000ns on S\n\tSeen\n")));
		Message telemetry = result.Model.Messages.Single(i => i.Telemetry);
		CollectionAssert.AreEqual(new[] { "Count", "Baro.Altitude", "b.Seen", "Rx.b.N.Count" }, telemetry.Fields.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void AForwardedFieldSettlesWhateverOrderTheMessagesAreIn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\n", "share N\n",
			("At.telem", "telemetry At 100_000_000ns\n\tb.Seen\n"),
			("N.share", "share N -> a 100_000_000ns on S\n\tSeen\n")));
		Assert.IsNotNull(result.Model.Find("ground").Find("a.b.Seen"));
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
		GeneratorResult result = Harness.Clean(Harness.With("a.cmd", "commands a on C\nbool Cmd.Arm\n"));
		Field command = result.Model.Find("a").Find("Cmd.Arm");
		Assert.AreEqual(FieldKind.Command, command.Kind);
		Assert.AreEqual(0x2FE844F8u, command.Hash);
		Assert.IsNotNull(result.Model.Find("a").Find("Rx.Commands.Valid"));
	}
}
