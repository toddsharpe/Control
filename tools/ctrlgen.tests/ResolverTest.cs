using System.Linq;

namespace Ctrlgen.Tests;

//Every rule a model can break is a generator error at its line, so none reaches the C++ compiler or a running node.
[TestClass]
public class ResolverTest
{
	//A share from a to b of the fields given, which a's and b's files list.
	private static (string, string)[] Sharing(string period, string devices) => Harness.Model("share_tx: [a_to_b]\n", "share_rx: [a_to_b]\n", Harness.Share("a_to_b", period, devices));

	[TestMethod]
	public void ANodeNameFitsTheHeader()
	{
		Harness.Fails("longer than the 7 characters a frame header carries", ("a_node.yaml", "name: toolongname\nrate: 10Hz\n"));
	}

	[TestMethod]
	public void ANodeIsDeclaredOnce()
	{
		Harness.Fails("node 'a' is defined twice, first at x_node.yaml:1", ("x_node.yaml", "name: a\nrate: 10Hz\n"), ("y_node.yaml", "name: a\nrate: 10Hz\n"));
		Harness.Fails("nodes 'a' and 'A' would share the namespace A", ("x_node.yaml", "name: a\nrate: 10Hz\n"), ("y_node.yaml", "name: A\nrate: 10Hz\n"));
	}

	[TestMethod]
	public void ARateIsAWholeNumberOfNanoseconds()
	{
		Harness.Fails("not a whole number of nanoseconds a cycle", ("a_node.yaml", "name: a\nrate: 3Hz\n"));
	}

	[TestMethod]
	public void ATypeIsAPrimitiveOrAnEnum()
	{
		Harness.Fails("'float' is not a type", Harness.Lone("outputs: [{ name: X, type: float }]\n"));
		Harness.Fails("'Mode' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, a typedef or struct of the model's, an enum of the model's, or <Node>.<Enum>, the way a calc names a node's", Harness.Lone("outputs: [{ name: X, type: Mode }]\n", "enums: [{ name: Mode, members: [Go, Halt] }]\n"));
	}

	[TestMethod]
	public void ADefaultFitsItsType()
	{
		Harness.Fails("256 does not fit a u8", Harness.Lone("outputs: [{ name: X, type: u8, default: 256 }]\n"));
		Harness.Fails("so its list needs 3 values, not 2", Harness.Lone("state: [{ name: X, type: \"f32[3]\", default: [1, 2] }]\n"));
		Harness.Fails("'Stop' is not a member of a.Mode", Harness.Lone("outputs: [{ name: X, type: a.Mode, default: Stop }]\n", "enums: [{ name: Mode, members: [Go, Halt] }]\n"));
	}

	[TestMethod]
	public void AFieldNameStaysClearOfWhatTheGeneratorNames()
	{
		Harness.Fails("starts with node 'b1'", Harness.Lone("outputs: [{ name: b1.X, type: f32 }]\n").Append(("b_node.yaml", "name: b\nrate: 10Hz\n")).ToArray());
		Harness.Fails("'Rx' holds a1's receive counts", Harness.Lone("outputs: [{ name: Rx.Count, type: u32 }]\n"));
		Harness.Fails("is a C++ keyword", Harness.Lone("outputs: [{ name: Baro.int, type: f32 }]\n"));
		Harness.Fails("ends in _t", Harness.Lone("outputs: [{ name: Baro_t, type: f32 }]\n"));
		Harness.Fails("both flatten to x_y_z", Harness.Lone("outputs: [{ name: x_y.z, type: f32 }, { name: x.y_z, type: f32 }]\n"));
		Harness.Fails("is a field and also the group holding 'Baro.X'", Harness.Lone("outputs: [{ name: Baro, type: f32 }]\n", "calcs: [{ calc: V }]\n").Append(("V_calc.yaml", "name: V\noutputs: [{ name: Baro.X, type: f32 }]\n")).ToArray());
	}

	[TestMethod]
	public void AShareGoesBetweenNodesEveryWholeNumberOfItsSendersCycles()
	{
		Harness.Clean(Sharing("100_000_000ns", "{ name: Count, type: u8 }"));
		Harness.Fails("a1.a_to_b is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Sharing("15_000_000ns", "{ name: Count, type: u8 }"));
		Harness.Fails("share 'a_to_a' from a1 goes to no node", Harness.Model("share_tx: [a_to_a]\nshare_rx: [a_to_a]\n", Harness.Share("a_to_a", "100_000_000ns", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void AFieldIsNamedExactlyAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' is not a field of a1, or a member of one, which sends a_to_b (did you mean 'Baro.Altitude'?)", Sharing("100_000_000ns", "{ name: Baro.Altitde, type: f32 }"));
		Harness.Fails("a_to_b names 'Count' twice", Sharing("100_000_000ns", "{ name: Count, type: u8 }, { name: Count, type: u8 }"));
	}

	[TestMethod]
	public void AReceivedFieldHasOneWriter()
	{
		Harness.Fails("ground1's 'a1.Count' would be written by both a1.At and a1.a_to_Ground", Harness.Model("telemetry: [At]\nshare_tx: [a_to_Ground]\n",
			Harness.Telem("At", "100_000_000ns", "{ name: Count, type: u8 }"), Harness.Share("a_to_Ground", "100_000_000ns", "{ name: Count, type: u8 }, { name: Baro.Altitude, type: f32 }"))
			.Select(i => i.Item1 == "Ground_node.yaml" ? (i.Item1, i.Item2 + "share_rx: [a_to_Ground]\n") : i).ToArray());
	}

	[TestMethod]
	public void TwoMessagesFromOneSenderWithTheSameFieldsAreRefused()
	{
		Harness.Fails("a1.At and a1.a_to_b carry the same fields, so no node can tell their frames apart", Harness.Model("telemetry: [At]\nshare_tx: [a_to_b]\n", "share_rx: [a_to_b]\n",
			Harness.Telem("At", "100_000_000ns", "{ name: Baro.Altitude, type: f32 }"), Harness.Share("a_to_b", "20_000_000ns", "{ name: Baro.Altitude, type: f32 }")));
	}

	[TestMethod]
	public void TelemetryNeedsAGround()
	{
		Harness.Fails("telemetry goes to the physical nodes of the node named 'Ground', and the manifest lists none", Harness.Lone("outputs: [{ name: X, type: u8 }]\n", "telemetry: [At]\n").Append(("net_svc.yaml", Harness.Services)).Append(Harness.Telem("At", "100_000_000ns", "{ name: X, type: u8 }")).ToArray());
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", Harness.Lone("outputs: [{ name: Big, type: \"f64[200]\" }]\n", "telemetry: [Bt]\n").Append(("Ground_node.yaml", "name: Ground\nrate: 10Hz\n")).Append(("net_svc.yaml", Harness.Services)).Append(Harness.Telem("Bt", "100_000_000ns", "{ name: Big, type: \"f64[200]\" }")).ToArray());
	}

	[TestMethod]
	public void ACommandIsOnePrimitiveDeclaredOnce()
	{
		Harness.Fails("a command is one value, a primitive or an enum", Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Pair, type: \"f32[2]\" }]\n"));
		Harness.Fails("a commands file holds one document; give the second a file of its own", Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n---\nname: b\nservice: C\ncommands: [{ name: Cmd.Stop, type: bool }]\n"));
	}

	[TestMethod]
	public void ANodeListsTheMachinesItRunsAndTheCommandsItTakesEachDefinedOnceInAFileOfItsOwn()
	{
		const string machine = "name: M\ntriggers: [{ name: go, command: GO }]\nstates: [{ name: S, transitions: { GO: T } }, { name: T }]\n";
		const string commands = "name: Cmds\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n";
		GeneratorResult result = Harness.Clean(Harness.Model("machines: [M]\ncommands: Cmds\n", ("M_sm.yaml", machine), ("Cmds_cmd.yaml", commands)));
		Assert.AreEqual("M", result.Model.Find("a1").Machines.Single().Name);
		Assert.IsNotNull(result.Model.Find("a1").Find("Cmd.Go"));
		Assert.IsFalse(result.Model.Find("b1").Machines.Any());

		Harness.Fails("a lists machine 'Q', which no _sm.yaml file defines", Harness.Model("machines: [Q]\n"));
		Harness.Fails("machine 'M' is listed by no node; add it to the machines of each node that runs it", Harness.Model(("M_sm.yaml", machine)));
		Harness.Fails("machine 'M' is defined twice, first at M_sm.yaml:1", Harness.Model("machines: [M]\n", ("M_sm.yaml", machine), ("N_sm.yaml", machine)));
		Harness.Fails("a machine file holds one document; give the second a file of its own", Harness.Model("machines: [M]\n", ("M_sm.yaml", machine + "---\nname: N\nstates: [{ name: S }]\n")));
		Harness.Fails("a lists commands 'Q', which no _cmd.yaml file defines", Harness.Model("commands: Q\n"));
		Harness.Fails("commands 'Cmds' are listed by no node; name it as the commands of each node that takes them", Harness.Model(("Cmds_cmd.yaml", commands)));
		Harness.Fails("expected the commands block the node takes, one at most", Harness.Model("commands: [X, Y]\n", ("X_cmd.yaml", "name: X\nservice: C\ncommands: [{ name: Cmd.A, type: bool }]\n"), ("Y_cmd.yaml", "name: Y\nservice: C\ncommands: [{ name: Cmd.B, type: bool }]\n")));
	}
}
