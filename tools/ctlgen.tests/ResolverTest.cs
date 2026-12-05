namespace Ctlgen.Tests;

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
	public void AMessageGoesBetweenNodesAtARateItsSenderRuns()
	{
		Harness.Fails("goes to 'z', which is not a node", Harness.With("m.msg", "message M a -> z 10Hz\n\tCount\n"));
		Harness.Fails("which does not divide a's 100 Hz", Harness.With("m.msg", "message M a -> b 30Hz\n\tCount\n"));
		Harness.Fails("a sends two messages named 'M'", Harness.With("m.msg", "message M a -> b 10Hz\n\tCount\nmessage M a -> b 10Hz\n\tBaro.Altitude\n"));
	}

	[TestMethod]
	public void APatternMatchesAFieldAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' matches no field of a (did you mean 'Baro.Altitude'?)", Harness.With("m.msg", "message M a -> b 10Hz\n\tBaro.Altitde\n"));
		Harness.Fails("a wildcard is * alone", Harness.With("m.msg", "message M a -> b 10Hz\n\tBa*\n"));
	}

	[TestMethod]
	public void AReceivedFieldHasOneWriter()
	{
		Harness.Fails("b's 'a.Count' would be written by both a.M and a.N", Harness.With("m.msg", "message M a -> b 10Hz\n\tCount\nmessage N a -> b 10Hz\n\tCount\n\tBaro.Altitude\n"));
	}

	[TestMethod]
	public void TwoMessagesAReceiverCannotTellApartAreRefused()
	{
		Harness.Fails("carry the same fields, so b cannot tell their frames apart", Harness.With("m.msg", "message M a -> b 10Hz\n\tCount\nmessage N a -> b, ground 10Hz\n\tBaro.Altitude\nmessage P a -> b 50Hz\n\tBaro.Altitude\n"));
	}

	[TestMethod]
	public void TelemetryNeedsAGround()
	{
		Harness.Fails("telemetry goes to the node named 'ground', and the model has none", ("a.node", "node a 10Hz\nu8 X\n"), ("a.telem", "telemetry a 10Hz\n\tX\n"));
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", ("a.node", "node a 10Hz\nf64[200] Big\n\nnode ground 10Hz\n"), ("a.telem", "telemetry a 10Hz\n\tBig\n"));
	}

	[TestMethod]
	public void ACommandIsOnePrimitiveDeclaredOnce()
	{
		Harness.Fails("a command is one primitive", Harness.With("a.cmd", "commands a\nf32[2] Cmd.Pair\n"));
		Harness.Fails("a's commands are listed twice", Harness.With("a.cmd", "commands a\nbool Cmd.Go\ncommands a\nbool Cmd.Stop\n"));
		Harness.Fails("commands for 'z', which is not a node", Harness.With("a.cmd", "commands z\nbool Cmd.Go\n"));
	}
}
