using System.Linq;

namespace Ctrlgen.Tests;

//Every rule a model can break is a generator error at its line, so none reaches the C++ compiler or a running node.
[TestClass]
public class ResolverTest
{
	[TestMethod]
	public void ANodeNameFitsTheHeader()
	{
		Harness.Fails("longer than the 7 characters a frame header carries", ("a.node", "node toolongname 10Hz\n"));
	}

	[TestMethod]
	public void ANodeIsDeclaredOnce()
	{
		Harness.Fails("node 'a' is defined twice, first at x.node:1", ("x.node", "node a 10Hz\n"), ("y.node", "node a 10Hz\n"));
		Harness.Fails("nodes 'a' and 'A' would share the namespace A", ("x.node", "node a 10Hz\n"), ("y.node", "node A 10Hz\n"));
	}

	[TestMethod]
	public void ARateIsAWholeNumberOfNanoseconds()
	{
		Harness.Fails("not a whole number of nanoseconds a cycle", ("a.node", "node a 3Hz\n"));
	}

	[TestMethod]
	public void ATypeIsAPrimitiveOrAnEnum()
	{
		Harness.Fails("'float' is not a type", Harness.Lone("output float X\n"));
		Harness.Fails("'Mode' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, a typedef or struct of the model's, an enum of the model's, or <Node>.<Enum>, the way a calc names a node's", Harness.Lone("output Mode X\n", "enum Mode { Go Halt }\n"));
	}

	[TestMethod]
	public void ADefaultFitsItsType()
	{
		Harness.Fails("256 does not fit a u8", Harness.Lone("output u8 X = 256\n"));
		Harness.Fails("so its list needs 3 values, not 2", Harness.Lone("state f32[3] X = { 1, 2 }\n"));
		Harness.Fails("'Stop' is not a member of a.Mode", Harness.Lone("output a.Mode X = Stop\n", "enum Mode { Go Halt }\n"));
	}

	[TestMethod]
	public void AFieldNameStaysClearOfWhatTheGeneratorNames()
	{
		Harness.Fails("starts with node 'b1'", Harness.Lone("output f32 b1.X\n", "\nnode b 10Hz\n"));
		Harness.Fails("'Rx' holds a1's receive counts", Harness.Lone("output u32 Rx.Count\n"));
		Harness.Fails("is a C++ keyword", Harness.Lone("output f32 Baro.int\n"));
		Harness.Fails("ends in _t", Harness.Lone("output f32 Baro_t\n"));
		Harness.Fails("both flatten to x_y_z", Harness.Lone("output f32 x_y.z\noutput f32 x.y_z\n"));
		Harness.Fails("is a field and also the group holding 'Baro.X'", Harness.Lone("output f32 Baro\n", "calc V\n").Append(("V.calc", "calc V\noutput f32 Baro.X\n")).ToArray());
	}

	[TestMethod]
	public void AShareGoesBetweenNodesEveryWholeNumberOfItsSendersCycles()
	{
		Harness.Fails("share 'M' goes to 'z', which names no node and no physical node", Harness.Model("share M\n", ("M.share", "share M -> z 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("a1.M is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model("share M\n", ("M.share", "share M -> b 15_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("a1 cannot send 'M' to itself", Harness.Model("share M\n", ("M.share", "share M -> a1 100_000_000ns on S\n\tu8 Count\n")));
		Harness.Fails("share 'M' from a1 goes to no node", Harness.Model("share M\n", ("M.share", "share M -> a 100_000_000ns on S\n\tu8 Count\n")));
	}

	[TestMethod]
	public void AFieldIsNamedExactlyAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' is not a field of a1, or a member of one, which sends M (did you mean 'Baro.Altitude'?)", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tf32 Baro.Altitde\n")));
		Harness.Fails("M names 'Count' twice", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n\tu8 Count\n")));
	}

	[TestMethod]
	public void AReceivedFieldHasOneWriter()
	{
		Harness.Fails("b1's 'a1.Count' would be written by both a1.M and a1.N", Harness.Model("share M\nshare N\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tu8 Count\n"), ("N.share", "share N -> b 100_000_000ns on S\n\tu8 Count\n\tf32 Baro.Altitude\n")));
	}

	[TestMethod]
	public void TwoMessagesFromOneSenderWithTheSameFieldsAreRefused()
	{
		Harness.Fails("a1.N and a1.P carry the same fields, so no node can tell their frames apart", Harness.Model("share N\nshare P\n",
			("N.share", "share N -> Ground 100_000_000ns on S\n\tf32 Baro.Altitude\n"), ("P.share", "share P -> b 20_000_000ns on S\n\tf32 Baro.Altitude\n")));
	}

	[TestMethod]
	public void TelemetryNeedsAGround()
	{
		Harness.Fails("telemetry goes to the physical nodes of the node named 'Ground', and the manifest lists none", Harness.Lone("output u8 X\n", "telemetry At\n").Append(("net.svc", Harness.Services)).Append(("At.telem", "telemetry At 100_000_000ns\n\tu8 X\n")).ToArray());
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", Harness.Lone("output f64[200] Big\n", "telemetry Bt\n\nnode Ground 10Hz\n").Append(("net.svc", Harness.Services)).Append(("Bt.telem", "telemetry Bt 100_000_000ns\n\tf64[200] Big\n")).ToArray());
	}

	[TestMethod]
	public void ACommandIsOnePrimitiveDeclaredOnce()
	{
		Harness.Fails("a command is one value, a primitive or an enum", Harness.With("a.cmd", "commands a on C\nf32[2] Cmd.Pair\n"));
		Harness.Fails("a .cmd file holds one commands block; give this one a file of its own", Harness.With("a.cmd", "commands a on C\nbool Cmd.Go\ncommands b on C\nbool Cmd.Stop\n"));
	}

	[TestMethod]
	public void ANodeListsTheMachinesItRunsAndTheCommandsItTakesEachDefinedOnceInAFileOfItsOwn()
	{
		const string machine = "machine M\ntrigger go -> GO\nstate S\n\tGO -> T\nstate T\n";
		GeneratorResult result = Harness.Clean(Harness.Model("machine M\ncommands Cmds\n", ("M.sm", machine), ("Cmds.cmd", "commands Cmds on C\nbool Cmd.Go\n")));
		Assert.AreEqual("M", result.Model.Find("a1").Machines.Single().Name);
		Assert.IsNotNull(result.Model.Find("a1").Find("Cmd.Go"));
		Assert.IsFalse(result.Model.Find("b1").Machines.Any());

		Harness.Fails("a lists machine 'Q', which no .sm file defines", Harness.Model("machine Q\n"));
		Harness.Fails("machine 'M' is listed by no node; add `machine M` to the node file of each node that runs it", Harness.Model(("M.sm", machine)));
		Harness.Fails("machine 'M' is defined twice, first at M.sm:1", Harness.Model("machine M\n", ("M.sm", machine), ("N.sm", machine)));
		Harness.Fails("'a': a machine file defines a machine, and each node that runs it lists it, as machine M in its .node file", Harness.Model(("M.sm", "machine M a\nstate S\n")));
		Harness.Fails("a machine goes in a .sm file of its own", Harness.Model(("M.node", machine)));
		Harness.Fails("a .sm file holds one machine; give this one a file of its own", Harness.Model("machine M\n", ("M.sm", machine + "machine N\nstate S\n")));
		Harness.Fails("a lists commands 'Q', which no .cmd file defines", Harness.Model("commands Q\n"));
		Harness.Fails("commands 'Cmds' are listed by no node; add `commands Cmds` to the node file of each node that takes them", Harness.Model(("Cmds.cmd", "commands Cmds on C\nbool Cmd.Go\n")));
		Harness.Fails("a lists commands 'X' and 'Y'; a node takes one commands block", Harness.Model("commands X\ncommands Y\n", ("X.cmd", "commands X on C\nbool Cmd.A\n"), ("Y.cmd", "commands Y on C\nbool Cmd.B\n")));
	}
}
