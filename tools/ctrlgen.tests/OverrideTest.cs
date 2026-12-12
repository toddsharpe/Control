using System.Linq;

namespace Ctrlgen.Tests;

//The operator may override each field a physical node's calc instances and machines write, one primitive or enum: the writer writes X_ctrl, and the field is taken from it or, while the command X_override holds, from the command X_operator.
[TestClass]
public class OverrideTest
{
	[TestMethod]
	public void AFieldIsItsWritersValueOrWhileTheOperatorOverridesItTheirs()
	{
		GeneratorResult result = Harness.Clean(Harness.Model());
		Node a = result.Model.Find("a1");
		Field count = a.Find("Count");
		Assert.AreEqual(FieldKind.Override, count.Kind);
		Assert.AreSame(a.Find("Count_ctrl"), count.Ctrl);
		Assert.AreSame(a.Calcs.Single(i => i.Name == "A"), count.Ctrl.Calc);
		Assert.AreEqual(new System.Numerics.BigInteger(3), count.Operator.Default.Elements[0]);
		CollectionAssert.AreEqual(new[] { "Baro.Altitude_override", "Baro.Altitude_operator", "Count_override", "Count_operator" }, a.Commands.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "bool", "u8" }, new[] { count.Override, count.Operator }.Select(i => i.Type.Schema).ToArray());

		//A's view holds four per field: the field, what A wrote in its place, whether the operator overrides it and the operator's value.
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "using A = Control::Writes<Control::Types<float, float, bool, float, uint8_t, uint8_t, bool, uint8_t>>;");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::Inputs::Count>,\n\t\t\tControl::At<&::t::a1::State::Count_ctrl>,\n\t\t\tControl::At<&::t::a1::Inputs::Count_override>,\n\t\t\tControl::At<&::t::a1::Inputs::Count_operator>,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<::t::Calc::A, &::t::a1::Views::A_out>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::A_override>");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Command<::t::a1::Command::Count_operator, &::t::a1::Views::A_override, 7>");
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "static constexpr const char* NAME = \"Count_operator\";");
		StringAssert.Contains(result.Files["t/model.json"], "\"name\": \"Count_override\"");
	}

	[TestMethod]
	public void AMachinesOutputIsOverriddenAndTheMachineWritesItByItsOwnName()
	{
		const string machine = "name: M\noutputs: [{ name: Gear, type: i32 }]\nstates: [{ name: S, sequence: [{ time: 0, set: { Gear: 1 } }] }]\n";
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ machine: M }]\n", ("M_sm.yaml", machine)));
		Node a = result.Model.Find("a1");
		Assert.AreSame(a.Machines.Single(), a.Find("M.Gear").Step);
		Assert.IsNotNull(a.Find("M.Gear_operator"));
		Assert.AreEqual(FieldKind.Machine, a.Find("M.current_state").Kind, "a machine's state is its own to move");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::On<0u, Control::Set<5, 1>>");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::state_entry_time>,\n\t\t\tControl::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::Gear_ctrl>,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Machine<::t::a1::M>, &::t::a1::Views::M_out>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::M_override>,");
	}

	[TestMethod]
	public void AStructOrArrayFieldIsNotOverridden()
	{
		GeneratorResult result = Harness.Clean(Harness.Lone("outputs: [{ name: Accel, type: \"f32[3]\" }]\n"));
		Node a = result.Model.Find("a1");
		Assert.AreEqual(FieldKind.Own, a.Find("Accel").Kind);
		Assert.IsNull(a.Find("Accel_ctrl"));
		Assert.AreEqual(0, a.Commands.Count);
	}

	[TestMethod]
	public void ANodeWritingAFieldTakesCommands()
	{
		Diagnostics diagnostics = new();
		(string, string)[] files = Harness.Model().Append(("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n")).ToArray();
		Generator.Run(Harness.Tree(files), "Test_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message == "a writes 'Baro.Altitude', which the operator may override, so it takes commands; name its commands block in its file"), string.Join("\n", diagnostics.Errors));
	}

	[TestMethod]
	public void ATelemetryCarryingAFieldCarriesWhatItIsTakenFromToo()
	{
		static (string, string)[] Carrying(string devices) => Harness.Model("dispatch: [{ telemetry: At }]\n", Harness.Telem("At", "100_000_000", devices));
		Harness.Fails("At carries 'Count', which the operator may override, so it carries 'Count_ctrl', 'Count_override', 'Count_operator' too; add them", Carrying("{ name: Count, type: u8 }"));
		Harness.Fails("At carries 'Count', which the operator may override, so it carries 'Count_override' too; add it", Carrying("{ name: Count, type: u8 }, { name: Count_ctrl, type: u8 }, { name: Count_operator, type: u8 }"));
		Harness.Clean(Carrying(Harness.Overridden("Count", "u8")));
		Harness.Clean(Carrying("{ name: Count_ctrl, type: u8 }"));
	}
}
