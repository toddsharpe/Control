using System.Linq;

namespace Ctrlgen.Tests;

//Every rule a model can break is a generator error at its line, so none reaches the C++ compiler or a running node.
[TestClass]
public class AnalyzerTest
{
	//A share from a to b of the fields given, which a's and b's files list.
	private static (string, string)[] Sharing(string period, string devices) => Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", period, devices));

	[TestMethod]
	public void ANodeNameFitsTheHeader()
	{
		Harness.Fails("longer than the 7 characters a frame header carries", ("toolongname_node.yaml", "name: toolongname\nperiod: 100_000_000\n"));
	}

	[TestMethod]
	public void ANodeIsNamedByItsFileAndApartFromEveryOther()
	{
		Harness.Fails("'a' is not its file's name; x_node.yaml defines x, since a file is found by the name it defines", ("x_node.yaml", "name: a\nperiod: 100_000_000\n"));
	}

	[TestMethod]
	public void ANodesPeriodIsAPositiveWholeNumberOfNanoseconds()
	{
		Harness.Fails("node a's period is 0 ns; a period is positive", ("a_node.yaml", "name: a\nperiod: 0\n"));
		Harness.Fails("node a's period is '1.5', which is not a whole number of nanoseconds", ("a_node.yaml", "name: a\nperiod: 1.5\n"));
		Assert.AreEqual(3_000_000L, Harness.Clean(("a_node.yaml", "name: a\nperiod: 3_000_000\n")).Model.Find("a1").Period);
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
		Harness.Fails("starts with node 'b1'", Harness.Lone("outputs: [{ name: b1.X, type: f32 }]\n").Append(("b_node.yaml", "name: b\nperiod: 100_000_000\n")).ToArray());
		Harness.Fails("'rx' holds a1's receive counts", Harness.Lone("outputs: [{ name: rx.Count, type: u32 }]\n"));
		Harness.Fails("'cycle' holds a node's cycle figures", Harness.Lone("outputs: [{ name: cycle.Count, type: u32 }]\n"));
		Harness.Fails("machine 'cycle' would put its fields under a name a1 already uses", Harness.Model("dispatch: [{ machine: cycle }]\n", ("cycle_sm.yaml", "name: cycle\nstates: [{ name: A }]\n")));
		Harness.Fails("is a C++ keyword", Harness.Lone("outputs: [{ name: Baro.int, type: f32 }]\n"));
		Harness.Fails("ends in _t", Harness.Lone("outputs: [{ name: Baro_t, type: f32 }]\n"));
		Harness.Fails("both flatten to x_y_z", Harness.Lone("outputs: [{ name: x_y.z, type: f32 }, { name: x.y_z, type: f32 }]\n"));
		Harness.Fails("is a field and also the group holding 'Baro.X", Harness.Lone("outputs: [{ name: Baro, type: f32 }]\n", "dispatch: [{ calc: V }]\n").Append(("V_calc.yaml", "name: V\noutputs: [{ name: Baro.X, type: f32 }]\n")).ToArray());
	}

	[TestMethod]
	public void AFieldOrCommandMayStartWithANodesName()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("commands: a\nenums: [{ name: Mode, members: [Go, Halt] }]\ndispatch: [{ calc: V }]\n",
			("V_calc.yaml", "name: V\noutputs:\n  - { name: a.Mode, type: a.Mode, default: Halt }\n  - { name: b.Seen, type: bool }\n"),
			("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: a.Go, type: bool }]\n")));
		Node a = result.Model.Find("a1");
		Assert.IsNotNull(a.Find("b.Seen"));
		Assert.IsNotNull(a.Find("a.Go"));
		StringAssert.Contains(result.Files["t/a1/State.h"], "struct a_t\n\t\t{\n\t\t\t::t::a::Mode Mode_ctrl = ::t::a::Mode::Halt;\n\t\t} a;");
	}

	[TestMethod]
	public void AShareGoesBetweenNodesEveryWholeNumberOfItsSendersCycles()
	{
		Harness.Clean(Sharing("100_000_000", "{ name: Count, type: u8 }"));
		Harness.Fails("a1.a_to_b is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Sharing("15_000_000", "{ name: Count, type: u8 }"));
		Harness.Fails("a1's share_tx names a1 itself", Harness.Model("dispatch: [{ share_rx: { node: a1, share: a_to_a } }, { share_tx: { node: a1, share: a_to_a } }]\n", Harness.Share("a_to_a", "100_000_000", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void AMessagesRateIsAHarmonicOfEachNodesItPassesBetweenAndNoFaster()
	{
		Harness.Clean(Sharing("20_000_000", "{ name: Count, type: u8 }"));
		Harness.Clean(Sharing("60_000_000", "{ name: Count, type: u8 }"));
		Harness.Fails("b1 takes a1.a_to_b every 10000000 ns, which is not a whole number of b1's 20000000 ns cycles", Sharing("10_000_000", "{ name: Count, type: u8 }"));
		Harness.Fails("b1 takes a1.a_to_b every 30000000 ns, which is not a whole number of b1's 20000000 ns cycles", Sharing("30_000_000", "{ name: Count, type: u8 }"));
		Harness.Fails("a1.At is sent every 5000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model("dispatch: [{ telemetry: At }]\n", Harness.Telem("At", "5_000_000", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void AFieldIsNamedExactlyAndAMisspellingIsSuggested()
	{
		Harness.Fails("'Baro.Altitde' is not a field of a1, or a member of one, which sends a_to_b (did you mean 'Baro.Altitude'?)", Sharing("100_000_000", "{ name: Baro.Altitde, type: f32 }"));
		Harness.Fails("a_to_b names 'Count' twice", Sharing("100_000_000", "{ name: Count, type: u8 }, { name: Count, type: u8 }"));
	}

	[TestMethod]
	public void OneSendersFramesCarryingAFieldFeedTheReceiversOneCopy()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Two } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Two } }]\n",
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"), Harness.Share("a_to_b_Two", "100_000_000", "{ name: Count, type: u8 }, { name: Baro.Altitude, type: f32 }")));
		Node b1 = result.Model.Find("b1");
		Assert.AreEqual(1, b1.Fields.Count(i => i.Name == "a1.Count"));
		Assert.IsNotNull(b1.Find("rx.a1.a_to_b.count"));
		Assert.IsNotNull(b1.Find("rx.a1.a_to_b_Two.count"));
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::Part<52, &::t::Message::a_to_b::Payload::Count>");
		StringAssert.Contains(result.Files["t/message/a_to_b_Two.h"], "Control::Part<52, &::t::Message::a_to_b_Two::Payload::Count>,\n\t\t\tControl::Part<53, &::t::Message::a_to_b_Two::Payload::Baro, &::t::Message::a_to_b_Two::Payload::Baro_t::Altitude>");
		string calcs = result.Files["t/b1/Calcs.h"];
		Assert.AreEqual(2, calcs.Split("Control::At<&::t::b1::Inputs::a1, &::t::b1::Inputs::a1_t::Count>,").Length - 1);
	}

	[TestMethod]
	public void AMemberOneFrameCarriesFillsTheWholeFieldAnotherBrings()
	{
		(string, string)[] files = Harness.Model("dispatch: [{ calc: Pc }, { share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b1, share: a_to_b_Two } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_rx: { node: a1, share: a_to_b_Two } }]\n",
			("P_struct.yaml", "name: P\nmembers:\n  - { name: x, type: f32 }\n  - { name: y, type: f32 }\n"),
			("Pc_calc.yaml", "name: Pc\noutputs: [{ name: Pose, type: P }]\n"),
			Harness.Share("a_to_b", "100_000_000", "{ name: Pose, type: P }"), Harness.Share("a_to_b_Two", "100_000_000", "{ name: Pose.x, type: f32 }"));
		GeneratorResult result = Harness.Clean(files);
		Node b1 = result.Model.Find("b1");
		Assert.IsNotNull(b1.Find("a1.Pose"));
		Assert.IsNull(b1.Find("a1.Pose.x"));
		StringAssert.Contains(result.Files["t/message/a_to_b_Two.h"], "Control::Part<52, &::t::Message::a_to_b_Two::Payload::Pose, &::t::Message::a_to_b_Two::Payload::Pose_t::x>");
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "Control::At<&::t::b1::Inputs::a1, &::t::b1::Inputs::a1_t::Pose, &::t::P::x>,");
	}

	[TestMethod]
	public void TwoMessagesFromOneSenderOnOneServiceWithTheSameFieldsAreRefused()
	{
		(string, string)[] Same(string service) => Harness.Model("dispatch: [{ telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
			Harness.Telem("At", "100_000_000", Harness.Overridden("Baro.Altitude", "f32"), service), Harness.Share("a_to_b", "20_000_000", Harness.Overridden("Baro.Altitude", "f32")));
		Harness.Fails("a1.At and a1.a_to_b carry the same fields, so no node can tell their frames apart", Same("a1_to_b1"));
		Harness.Clean(Same("Telemetry"));
	}

	[TestMethod]
	public void AFrameFitsADatagram()
	{
		Harness.Fails("past the 1472 bytes a datagram carries", Harness.Lone("outputs: [{ name: Big, type: \"f64[200]\" }]\n", "dispatch: [{ telemetry: Bt }]\n").Append(("net_svc.yaml", Harness.Services)).Append(Harness.Telem("Bt", "100_000_000", "{ name: Big, type: \"f64[200]\" }")).ToArray());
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
		GeneratorResult result = Harness.Clean(Harness.Model("commands: Cmds\n", ("M_sm.yaml", machine), ("Cmds_cmd.yaml", commands)));
		Assert.AreEqual("M", result.Model.Find("a1").Machines.Single().Name);
		Assert.IsNotNull(result.Model.Find("a1").Find("Cmd.Go"));
		Assert.IsFalse(result.Model.Find("b1").Machines.Any());

		Harness.Fails("machine 'Q' would be nodes/a/sm/Q_sm.yaml or sm/Q_sm.yaml or imports/Q_sm.yaml, and there is none of them", Harness.Model("dispatch: [{ machine: Q }]\n"));
		Harness.Fails("'M' is not its file's name; N_sm.yaml defines N, since a file is found by the name it defines", Harness.Model("dispatch: [{ machine: M }, { machine: N }]\n", ("M_sm.yaml", machine), ("N_sm.yaml", machine)));
		Harness.Fails("a machine file holds one document; give the second a file of its own", Harness.Model("dispatch: [{ machine: M }]\n", ("M_sm.yaml", machine + "---\nname: N\nstates: [{ name: S }]\n")));
		Harness.Fails("commands 'Q' would be nodes/a/cmd/Q_cmd.yaml or cmd/Q_cmd.yaml or imports/Q_cmd.yaml, and there is none of them", Harness.Model("commands: Q\n"));
		Harness.Fails("expected the commands block the node takes, one at most", Harness.Model("commands: [X, Y]\n", ("X_cmd.yaml", "name: X\nservice: C\ncommands: [{ name: Cmd.A, type: bool }]\n"), ("Y_cmd.yaml", "name: Y\nservice: C\ncommands: [{ name: Cmd.B, type: bool }]\n")));
	}
}
