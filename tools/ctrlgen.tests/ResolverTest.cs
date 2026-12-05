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
		Harness.Fails("node 'a' is declared twice, first at x.node:1", ("x.node", "node a 10Hz\n"), ("y.node", "node a 10Hz\n"));
	}

	[TestMethod]
	public void ARateIsAWholeNumberOfNanoseconds()
	{
		Harness.Fails("not a whole number of nanoseconds a cycle", ("a.node", "node a 3Hz\n"));
	}

	[TestMethod]
	public void ATypeIsAPrimitiveOrAnEnum()
	{
		Harness.Fails("'float' is not a type", ("a.node", "node a 10Hz\nfloat X\n"));
	}

	[TestMethod]
	public void ADefaultFitsItsType()
	{
		Harness.Fails("256 does not fit a u8", ("a.node", "node a 10Hz\nu8 X = 256\n"));
		Harness.Fails("so its list needs 3 values, not 2", ("a.node", "node a 10Hz\nf32[3] X = { 1, 2 }\n"));
		Harness.Fails("'Stop' is not a member of a.Mode", ("a.node", "node a 10Hz\nenum Mode { Go Halt }\nMode X = Stop\n"));
	}

	[TestMethod]
	public void AFieldNameStaysClearOfWhatTheGeneratorNames()
	{
		Harness.Fails("starts with node 'b'", ("a.node", "node a 10Hz\nf32 b.X\n\nnode b 10Hz\n"));
		Harness.Fails("'Rx' holds a's receive counts", ("a.node", "node a 10Hz\nu32 Rx.Count\n"));
		Harness.Fails("is a C++ keyword", ("a.node", "node a 10Hz\nf32 Baro.int\n"));
		Harness.Fails("ends in _t", ("a.node", "node a 10Hz\nf32 Baro_t\n"));
		Harness.Fails("both flatten to x_y_z", ("a.node", "node a 10Hz\nf32 x_y.z\nf32 x.y_z\n"));
		Harness.Fails("is a field and also the group holding 'Baro.X'", ("a.node", "node a 10Hz\nf32 Baro\nf32 Baro.X\n"));
	}

	[TestMethod]
	public void AShareGoesBetweenNodesEveryWholeNumberOfItsSendersCycles()
	{
		Harness.Fails("share 'M' goes to 'z', which is not a node", Harness.Model("share M\n", ("M.share", "share M -> z 100_000_000ns on S\n\tCount\n")));
		Harness.Fails("a.M is sent every 15000000 ns, which is not a whole number of a's 10000000 ns cycles", Harness.Model("share M\n", ("M.share", "share M -> b 15_000_000ns on S\n\tCount\n")));
		Harness.Fails("a cannot send 'M' to itself", Harness.Model("share M\n", ("M.share", "share M -> a 100_000_000ns on S\n\tCount\n")));
	}

	[TestMethod]
	public void AFieldIsNamedExactlyAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' is not a field of a, which sends M (did you mean 'Baro.Altitude'?)", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tBaro.Altitde\n")));
		Harness.Fails("M names 'Count' twice", Harness.Model("share M\n", ("M.share", "share M -> b 100_000_000ns on S\n\tCount\n\tCount\n")));
	}

	[TestMethod]
	public void AReceivedFieldHasOneWriter()
	{
		Harness.Fails("b's 'a.Count' would be written by both a.M and a.N", Harness.Model("share M\nshare N\n",
			("M.share", "share M -> b 100_000_000ns on S\n\tCount\n"), ("N.share", "share N -> b 100_000_000ns on S\n\tCount\n\tBaro.Altitude\n")));
	}

	[TestMethod]
	public void TwoMessagesFromOneSenderWithTheSameFieldsAreRefused()
	{
		Harness.Fails("a.N and a.P carry the same fields, so no node can tell their frames apart", Harness.Model("share N\nshare P\n",
			("N.share", "share N -> ground 100_000_000ns on S\n\tBaro.Altitude\n"), ("P.share", "share P -> b 20_000_000ns on S\n\tBaro.Altitude\n")));
	}

	[TestMethod]
	public void TelemetryNeedsAGround()
	{
		Harness.Fails("telemetry goes to the node named 'ground', and the model has none", ("a.node", "node a 10Hz\ntelemetry At\nu8 X\n"), ("net.svc", Harness.Services), ("At.telem", "telemetry At 100_000_000ns\n\tX\n"));
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", ("a.node", "node a 10Hz\ntelemetry Bt\nf64[200] Big\n\nnode ground 10Hz\n"), ("net.svc", Harness.Services), ("Bt.telem", "telemetry Bt 100_000_000ns\n\tBig\n"));
	}

	[TestMethod]
	public void ACommandIsOnePrimitiveDeclaredOnce()
	{
		Harness.Fails("a command is one primitive", Harness.With("a.cmd", "commands a on C\nf32[2] Cmd.Pair\n"));
		Harness.Fails("a's commands are listed twice", Harness.With("a.cmd", "commands a on C\nbool Cmd.Go\ncommands a on C\nbool Cmd.Stop\n"));
		Harness.Fails("commands for 'z', which is not a node", Harness.With("a.cmd", "commands z on C\nbool Cmd.Go\n"));
	}
}
