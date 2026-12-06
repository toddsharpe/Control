using System.Linq;

namespace Ctrlgen.Tests;

//A telemetry or share is defined once in a file of its own, names each field it carries with its type, and is sent by each node whose file lists it.
[TestClass]
public class DefinitionTest
{
	[TestMethod]
	public void ANodeSendsWhatItsFileLists()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("", "telemetry Bt\nshare N\n",
			("Bt.telem", "telemetry Bt 100_000_000ns\n\tbool Seen\n\tu32 Rx.Rejected\n"), ("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")));
		CollectionAssert.AreEqual(new[] { "b1.Bt", "b1.N" }, result.Model.Find("b1").Sends.Select(i => i.FullName).ToArray());
		Assert.AreEqual(5L, result.Model.Find("b1").Sends[0].Divider);
	}

	[TestMethod]
	public void ADefinitionTwoNodesListIsEachOnesOwnMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry Health\n", "telemetry Health\n", ("Health.telem", "telemetry Health 100_000_000ns\n\tu32 Rx.Rejected\n")));
		CollectionAssert.AreEqual(new[] { "a1.Health", "b1.Health" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		CollectionAssert.AreEqual(new[] { 10L, 5L }, result.Model.Messages.Select(i => i.Divider).ToArray());
		Assert.IsNotNull(result.Model.Find("ground1").Find("a1.Rx.Rejected"));
		Assert.IsNotNull(result.Model.Find("ground1").Find("b1.Rx.Rejected"));
	}

	[TestMethod]
	public void EachDefinitionHasAFileOfItsOwn()
	{
		Harness.Fails("a .share file holds one share; give this one a file of its own", Harness.Model("share M\nshare N\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\nshare N -> b 100_000_000ns on S\n\tf32 Baro.Altitude\n")));
		Harness.Fails("a share goes in a .share file of its own", Harness.Model("share M\n", ("M.telem", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("'M' is defined twice, first at M.share:1", Harness.Model("share M\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n"), ("N.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
	}

	[TestMethod]
	public void EveryDefinitionIsListedAndEveryListingDefined()
	{
		Harness.Fails("share 'M' is listed by no node; add `share M` to its sender's node file", Harness.Model(("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("a1 lists share 'Mx', which no .share file defines (did you mean 'M'?)", Harness.Model("share Mx\n", ("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("a1 lists telemetry 'M', which no .telem file defines", Harness.Model("telemetry M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("a1 lists 'M' twice", Harness.Model("share M\nshare M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n")));
	}

	[TestMethod]
	public void EachFieldIsWrittenOut()
	{
		Harness.Fails("'*': a telemetry or share names each field it carries, so write the fields out", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\t*\n")));
		Harness.Fails("'Baro.*': a telemetry or share names each field it carries", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tBaro.*\n")));
	}

	[TestMethod]
	public void APeriodIsATime()
	{
		Harness.Fails("M's period: '10Hz' has the unit 'Hz'; a time takes ns, us, ms or s", Harness.Model("share M\n", ("M.share", "share M -> b 10Hz on S\n\tu8 Count\n")));
		Harness.Fails("M is sent every '20', which is not a time; give it a unit, such as 20ms", Harness.Model("share M\n", ("M.share", "share M -> b 20 on S\n\tu8 Count\n")));
		Assert.AreEqual(20_000_000L, Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b 20ms on S\n\tu8 Count\n"))).Model.Messages[0].Period);
		Assert.AreEqual(30_000_000L, Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b 3 * Tick on S\n\tu8 Count\n"), ("rates.const", "const Tick = 0.01s\n"))).Model.Messages[0].Period);
		GeneratorResult result = Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b 20_000_000ns on S\n\tu8 Count\n")));
		Assert.AreEqual(20_000_000L, result.Model.Messages[0].Period);
	}
}
