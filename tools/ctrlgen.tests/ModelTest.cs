using System.Linq;

namespace Ctrlgen.Tests;

//What resolving makes of messages: each receiver's copies and counts, the wildcards, forwarding, and the node order.
[TestClass]
public class ModelTest
{
	[TestMethod]
	public void AReceiverGetsTheSendersFieldsUnderItsNameAndACountPerMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tf32 Baro.Altitude\n\tu8 Count\n")));
		Node b = result.Model.Find("b1");
		Field copy = b.Find("a1.Count");
		Assert.AreEqual(FieldKind.Mirror, copy.Kind);
		Assert.AreEqual("u8", copy.Type.Schema);
		Assert.AreEqual(3, (int)(System.Numerics.BigInteger)copy.Default.Elements[0]);
		CollectionAssert.IsSubsetOf(new[] { "Rx.Rejected", "Rx.a1.M.Count", "Rx.a1.M.Time", "Rx.a1.M.Stamp" }, b.Inputs.Select(i => i.Name).ToArray());
		Assert.AreEqual(10, result.Model.Messages[0].Divider);
	}

	[TestMethod]
	public void ATelemetryCarriesTheFieldsItNamesInOrderOwnAndReceivedAlike()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\nshare M\n", "share N\n",
			("At.telem", "telemetry At 100_000_000ns\n\tu8 Count\n\tf32 Baro.Altitude\n\tbool b1.Seen\n\tu32 Rx.b1.N.Count\n"),
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n"),
			("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")));
		Message telemetry = result.Model.Messages.Single(i => i.Telemetry);
		CollectionAssert.AreEqual(new[] { "Count", "Baro.Altitude", "b1.Seen", "Rx.b1.N.Count" }, telemetry.Fields.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void AForwardedFieldSettlesWhateverOrderTheMessagesAreIn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\n", "share N\n",
			("At.telem", "telemetry At 100_000_000ns\n\tbool b1.Seen\n"),
			("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")));
		Assert.IsNotNull(result.Model.Find("ground1").Find("a1.b1.Seen"));
	}

	[TestMethod]
	public void NodesAreIndexedInNameOrder()
	{
		GeneratorResult result = Harness.Clean(("z.node", "node zed 10Hz\n"), ("a.node", "node alpha 10Hz\n"));
		CollectionAssert.AreEqual(new[] { "alpha1", "zed1" }, result.Model.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual(1, result.Model.Find("zed1").Index);
	}

	[TestMethod]
	public void ACommandIsAnInputWithItsNamesCrc()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a.cmd", "commands a on C\nbool Cmd.Arm\n"));
		Field command = result.Model.Find("a1").Find("Cmd.Arm");
		Assert.AreEqual(FieldKind.Command, command.Kind);
		Assert.AreEqual(0x2FE844F8u, command.Hash);
		Assert.IsNotNull(result.Model.Find("a1").Find("Rx.Commands.Valid"));
	}
}
