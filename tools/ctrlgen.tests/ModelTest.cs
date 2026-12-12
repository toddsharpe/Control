using System.Linq;

namespace Ctrlgen.Tests;

//What resolving makes of messages: each receiver's copies and counts, forwarding, and the node order.
[TestClass]
public class ModelTest
{
	[TestMethod]
	public void AReceiverGetsTheSendersFieldsUnderItsNameAndACountPerMessage()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: Baro.Altitude, type: f32 }, { name: Count, type: u8 }")));
		Node b = result.Model.Find("b1");
		Field copy = b.Find("a1.Count");
		Assert.AreEqual(FieldKind.Mirror, copy.Kind);
		Assert.AreEqual("u8", copy.Type.Schema);
		Assert.AreEqual(3, (int)(System.Numerics.BigInteger)copy.Default.Elements[0]);
		CollectionAssert.IsSubsetOf(new[] { "rx.rejected", "rx.a1.a_to_b.count", "rx.a1.a_to_b.time", "rx.a1.a_to_b.stamp" }, b.Inputs.Select(i => i.Name).ToArray());
		Assert.AreEqual(10, result.Model.Messages[0].Divider);
	}

	[TestMethod]
	public void ATelemetryCarriesTheFieldsItNamesInOrderOwnAndReceivedAlike()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }, { telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }, { share_tx: { node: a1, share: b_to_a } }]\n",
			Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }, { name: Count_ctrl, type: u8 }, { name: Count_operator, type: u8 }, { name: Baro.Altitude, type: f32 }, { name: Baro.Altitude_ctrl, type: f32 }, { name: Baro.Altitude_operator, type: f32 }, { name: rx.b1.b_to_a.count, type: u32 }, { name: b1.Seen, type: bool }, { name: Count_override, type: bool }, { name: Baro.Altitude_override, type: bool }"),
			Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }"),
			Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }")));
		Message telemetry = result.Model.Messages.Single(i => i.Telemetry);
		CollectionAssert.AreEqual(new[] { "Count", "Count_ctrl", "Count_operator", "Baro.Altitude", "Baro.Altitude_ctrl", "Baro.Altitude_operator", "rx.b1.b_to_a.count", "b1.Seen", "Count_override", "Baro.Altitude_override" }, telemetry.Fields.Select(i => i.Path).ToArray());
	}

	[TestMethod]
	public void AnIsolatedNodeSpinsUntilEachCycleIsDueAndAnyOtherSleeps()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("isolated: true\n", "isolated: false\n"));
		Assert.IsTrue(result.Model.Find("a1").Definition.Isolated);
		StringAssert.Contains(result.Files["t/a1/Node.h"], "static constexpr bool ISOLATED = true;");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "static constexpr bool ISOLATED = false;");
		StringAssert.Contains(result.Files["t/model.json"], "\"isolated\": true");
		StringAssert.Contains(Harness.Clean(Harness.Model()).Files["t/a1/Node.h"], "static constexpr bool ISOLATED = false;");
		Harness.Fails("isolated is true or false, not 'yes'", Harness.Model("isolated: yes\n"));
		Harness.Fails("'isolated' is not one of a task's properties", Harness.Model("tasks: [Fast]\n", ("Fast_task.yaml", "name: Fast\nperiod: 1_000_000\nisolated: true\n")));
	}

	[TestMethod]
	public void EachPhysicalNodeKeepsItsCycleFiguresWhichTheRuntimeWritesThroughAViewOfItsOwn()
	{
		string[] figures = { "cycle.control_time", "cycle.skipped_cycles", "cycle.max_cycle_time" };
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ telemetry: At }]\n", Harness.Telem("At", "100_000_000", "{ name: cycle.control_time, type: i64 }, { name: cycle.skipped_cycles, type: u32 }, { name: cycle.max_cycle_time, type: i64 }")));
		Node a = result.Model.Find("a1");
		CollectionAssert.AreEqual(figures, a.Inputs.Where(i => i.Kind == FieldKind.Cycle).Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "i64", "u32", "i64" }, figures.Select(i => a.Find(i).Type.Schema).ToArray());
		CollectionAssert.AreEqual(figures, result.Model.Messages.Single().Fields.Select(i => i.Path).ToArray());
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "#include \"runtime/Cycle.h\"");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::cycle_view_t Cycle_out;");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Cycle_out{ { in.cycle.control_time, in.cycle.skipped_cycles, in.cycle.max_cycle_time } }");
		StringAssert.Contains(result.Files["t/a1/State.h"], "struct cycle_t\n\t\t{\n\t\t\tint64_t control_time = 0LL;\n\t\t\tuint32_t skipped_cycles = 0u;\n\t\t\tint64_t max_cycle_time = 0LL;\n\t\t} cycle;");
	}

	[TestMethod]
	public void AForwardedFieldSettlesWhateverOrderTheMessagesAreIn()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }, { telemetry: At }]\n", "dispatch: [{ share_tx: { node: a1, share: b_to_a } }]\n",
			Harness.Telem("At", "100_000_000", "{ name: b1.Seen, type: bool }"),
			Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }")));
		CollectionAssert.AreEqual(new[] { "b1.Seen" }, result.Model.Messages.Single(i => i.Name == "At").Fields.Select(i => i.Path).ToArray());
	}

	[TestMethod]
	public void NodesAreIndexedInNameOrder()
	{
		GeneratorResult result = Harness.Clean(("zed_node.yaml", "name: zed\nperiod: 100_000_000\n"), ("alpha_node.yaml", "name: alpha\nperiod: 100_000_000\n"));
		CollectionAssert.AreEqual(new[] { "alpha1", "zed1" }, result.Model.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual(1, result.Model.Find("zed1").Index);
	}

	[TestMethod]
	public void ACommandIsAnInputWithItsNamesCrc()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Arm, type: bool }]\n"));
		Field command = result.Model.Find("a1").Find("Cmd.Arm");
		Assert.AreEqual(FieldKind.Command, command.Kind);
		Assert.AreEqual(0x2FE844F8u, command.Hash);
		Assert.IsNotNull(result.Model.Find("a1").Find("rx.commands.valid"));
	}

	[TestMethod]
	public void ANodeTakesItsCommandsThroughTheirViewCountingEachIn()
	{
		const string block = "name: a\nservice: C\ncommands: [{ name: Cmd.Arm, type: bool }]\n";
		GeneratorResult result = Harness.Clean(Harness.With("a_cmd.yaml", block));
		StringAssert.Contains(result.Files["t/command/a.h"], "struct Outputs\n\t\t{\n\t\t\tstruct Cmd_t\n\t\t\t{\n\t\t\t\tbool& Arm;\n\t\t\t} Cmd;\n\t\t\tstruct Receipt_t\n\t\t\t{\n\t\t\t\tuint32_t& valid;\n\t\t\t\tuint32_t& invalid;\n\t\t\t} Receipt;\n\t\t};");

		string messages = result.Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "inline Control::rx_e ReceiveCommand(const uint8_t* const frame, const Views& views)");
		StringAssert.Contains(messages, "if (Control::TakeCommand(frame, views.a_out.Cmd.Arm))\n\t\t\t\t{\n\t\t\t\t\tviews.a_out.Receipt.valid++;");
		StringAssert.Contains(messages, "if (Control::TakeCommand(frame, views.A_override.Baro.Altitude_override))\n\t\t\t\t{\n\t\t\t\t\tviews.a_out.Receipt.valid++;");
		StringAssert.Contains(messages, "return ReceiveCommand(frame, views);");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "a_out{ { in.Cmd.Arm }, { in.rx.commands.valid, in.rx.commands.invalid } }");
		Harness.Fails("command 'Receipt.count' takes a name its header gives the view a node takes its commands into, Outputs, or that view's Receipt", Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Receipt.count, type: bool }]\n"));
		Harness.Fails("command 'Outputs' takes a name its header gives the view a node takes its commands into, Outputs, or that view's Receipt", Harness.With("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Outputs, type: bool }]\n"));
	}
}
