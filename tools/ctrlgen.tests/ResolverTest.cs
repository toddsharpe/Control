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
		Harness.Fails("'Mode' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, an enum of the model's, or <Node>.<Enum>, the way a calc names a node's", Harness.Lone("output Mode X\n", "enum Mode { Go Halt }\n"));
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
		Harness.Fails("share 'M' goes to 'z', which names no node and no physical node", Harness.Model("share M\n", ("M.share", "share M -> z 100_000_000ns on S\n\tCount\n")));
		Harness.Fails("a1.M is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model("share M\n", ("M.share", "share M -> b 15_000_000ns on S\n\tCount\n")));
		Harness.Fails("a1 cannot send 'M' to itself", Harness.Model("share M\n", ("M.share", "share M -> a1 100_000_000ns on S\n\tCount\n")));
		Harness.Fails("share 'M' from a1 goes to no node", Harness.Model("share M\n", ("M.share", "share M -> a 100_000_000ns on S\n\tCount\n")));
	}

	[TestMethod]
	public void AFieldIsNamedExactlyAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' is not a field of a1, which sends M (did you mean 'Baro.Altitude'?)", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tBaro.Altitde\n")));
		Harness.Fails("M names 'Count' twice", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tCount\n\tCount\n")));
	}

	[TestMethod]
	public void AReceivedFieldHasOneWriter()
	{
		Harness.Fails("b1's 'a1.Count' would be written by both a1.M and a1.N", Harness.Model("share M\nshare N\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tCount\n"), ("N.share", "share N -> b 100_000_000ns on S\n\tCount\n\tBaro.Altitude\n")));
	}

	[TestMethod]
	public void TwoMessagesFromOneSenderWithTheSameFieldsAreRefused()
	{
		Harness.Fails("a1.N and a1.P carry the same fields, so no node can tell their frames apart", Harness.Model("share N\nshare P\n",
			("N.share", "share N -> Ground 100_000_000ns on S\n\tBaro.Altitude\n"), ("P.share", "share P -> b 20_000_000ns on S\n\tBaro.Altitude\n")));
	}

	[TestMethod]
	public void TelemetryNeedsAGround()
	{
		Harness.Fails("telemetry goes to the physical nodes of the node named 'Ground', and the manifest lists none", Harness.Lone("output u8 X\n", "telemetry At\n").Append(("net.svc", Harness.Services)).Append(("At.telem", "telemetry At 100_000_000ns\n\tX\n")).ToArray());
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", Harness.Lone("output f64[200] Big\n", "telemetry Bt\n\nnode Ground 10Hz\n").Append(("net.svc", Harness.Services)).Append(("Bt.telem", "telemetry Bt 100_000_000ns\n\tBig\n")).ToArray());
	}

	[TestMethod]
	public void ACommandIsOnePrimitiveDeclaredOnce()
	{
		Harness.Fails("a command is one value, a primitive or an enum", Harness.With("a.cmd", "commands a on C\nf32[2] Cmd.Pair\n"));
		Harness.Fails("a1's commands are listed twice", Harness.With("a.cmd", "commands a on C\nbool Cmd.Go\ncommands a on C\nbool Cmd.Stop\n"));
		Harness.Fails("commands for 'z', which names no node and no physical node", Harness.With("a.cmd", "commands z on C\nbool Cmd.Go\n"));
	}
}
