using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//An enum is a type like any other: the model's own in a _enum.yaml file of its own, named alone anywhere; a command, a calc's param or a machine's output; compared for equality; and named in every schema and in model.json.
[TestClass]
public class EnumTest
{
	//A model enum, which a1's calc writes and a1's commands take, with properties added to a's and b's files and more files.
	private static (string, string)[] Model(string a, string b, params (string, string)[] more) => Harness.Model(Harness.First(a, "{ calc: C }"), b, new[]
	{
		("Band_enum.yaml", "name: Band\nmembers: [Low, Mid, High]\n"),
		("C_calc.yaml", "name: C\nparams: [{ name: Start, type: Band, default: Mid }]\noutputs: [{ name: Level, type: Band, default: Start }]\n"),
		("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Band, type: Band, default: High }]\n")
	}.Concat(more).ToArray());

	private static (string, string)[] Model(params (string, string)[] more) => Model("", "", more);

	[TestMethod]
	public void AModelEnumIsNamedAloneByAnyNodeOrCalcAndTravelsByItsOwnName()
	{
		GeneratorResult result = Harness.Clean(Model(Harness.Telem("At", "100_000_000", Harness.Overridden("Level", "Band")), ("x_node.yaml", "name: x\nperiod: 100_000_000\ndispatch:\n  - calc: C\n    bind: { Start: Low }\n  - telemetry: At\n")));
		EnumType band = result.Model.Enums.Single();
		Assert.IsNull(band.Owner);
		Assert.AreSame(band, result.Model.Find("a1").Find("Level").Type.Enum);
		Assert.AreSame(band, result.Model.Find("a1").Find("Cmd.Band").Type.Enum);
		Assert.AreEqual(0, (int)result.Model.Find("x1").Find("Level").Default.Elements[0]);
		Assert.AreEqual("e:[Low|Mid|High]:Band;Band:Level;Band:Level_ctrl;Band:Level_operator;b:Level_override", result.Model.Messages.Single(i => i.FullName == "x1.At").Schema);
		StringAssert.Contains(result.Files["t/Types.h"], "namespace t\n{");
		StringAssert.Contains(result.Files["t/Types.h"], "enum class Band : uint32_t");
		StringAssert.Contains(result.Files["t/Types.h"], "template <>\n\tstruct Enum<::t::Band>\n\t{\n\t\tstatic constexpr const char* NAMES[] = { \"Low\", \"Mid\", \"High\" };\n\t};");
		Assert.IsFalse(result.Files["t/Types.h"].Contains("Band_NAMES"));
		StringAssert.Contains(result.Files["t/a1/Fields.h"], "offsetof(State, Level_ctrl), Control::OrdinalName<::t::Band> }");
		StringAssert.Contains(result.Files["t/calc/C.h"], "::t::Band& Level;");
		StringAssert.Contains(result.Files["t/calc/C.h"], "::t::Band Start = ::t::Band::Mid;");
		StringAssert.Contains(result.Files["t/x1/Node.h"], "Control::Step<Control::With<::t::Calc::C, ::t::Calc::C::Params{ ::t::Band::Low }>, &::t::x1::Views::C_out>");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"enums\": \\[\\s*\\{\\s*\"name\": \"Band\",\\s*\"members\": \\[\\s*\"Low\""));
	}

	[TestMethod]
	public void AModelEnumIsDefinedOnceAndHiddenByNoNodesEnum()
	{
		Harness.Fails("'Band' is not its file's name; Two_enum.yaml defines Two, since a file is found by the name it defines", Model(("Two_enum.yaml", "name: Band\nmembers: [A, B]\n")));
		Harness.Fails("enum 'SERVICES' takes a name the model's namespace already holds", Model(("SERVICES_enum.yaml", "name: SERVICES\nmembers: [A, B]\n")));
		Harness.Fails("enum 'to_str' takes a name the model's namespace already holds", Model(("to_str_enum.yaml", "name: to_str\nmembers: [A, B]\n")));
		Harness.Fails("enum 'b' takes a name the model's namespace already holds", Model(("b_enum.yaml", "name: b\nmembers: [X, Y]\n")));
		Harness.Fails("a's enum 'Band' would hide the model's, at enum/Band_enum.yaml:1, wherever a names it alone", Model("enums: [{ name: Band, members: [X, Y] }]\n", ""));
		Harness.Fails("enum 'Band' lists 'Mid' twice", Model().Select(i => i.Item1 == "Band_enum.yaml" ? (i.Item1, "name: Band\nmembers: [Low, Mid, Mid]\n") : i).ToArray());
	}

	[TestMethod]
	public void AnEnumCommandTravelsAsItsOrdinalAndAnOrdinalNoMemberHasIsRefused()
	{
		GeneratorResult result = Harness.Clean(Model());
		Field command = result.Model.Find("a1").Commands.Single(i => i.Name == "Cmd.Band");
		Assert.AreEqual(2, (int)command.Default.Elements[0]);
		StringAssert.Contains(result.Files["t/command/a.h"], "using Outputs = Control::Writes<Control::Types<::t::Band, uint32_t, uint32_t>>;");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Command<::t::a1::Command::Cmd_Band, &::t::a1::Views::a_out, 0>");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"code\": 3,\\s*\"members\": \\[\\s*\"Low\""));
		Harness.Fails("command 'Cmd.Bands' is a Band[2]; a command is one value, a primitive or an enum", Model("", "commands: b\n", ("b_cmd.yaml", "name: b\nservice: C\ncommands: [{ name: Cmd.Bands, type: \"Band[2]\" }]\n")));
		Harness.Fails("'Top' is not a member of Band (Low, Mid, High)", Model("", "commands: b\n", ("b_cmd.yaml", "name: b\nservice: C\ncommands: [{ name: Cmd.Band, type: Band, default: Top }]\n")));
	}

	[TestMethod]
	public void AMachineWritesAnEnumAndATriggerComparesOneOrABoolOnlyForEquality()
	{
		const string machine = "name: M\noutputs: [{ name: Gear, type: Band, default: Low }]\ntriggers: [{ name: up, command: UP, when: [Level != Low, b1.Seen == true] }]\nstates:\n  - { name: Down, transitions: { UP: Up } }\n  - { name: Up, sequence: [{ time: 0, set: { Gear: High } }] }\n";
		static (string, string)[] Sharing(string text) => Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }]\n", "dispatch: [{ share_tx: { node: a1, share: b_to_a } }]\n", ("M_sm.yaml", text), Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }"));
		GeneratorResult result = Harness.Clean(Sharing(machine));
		Assert.AreSame(result.Model.Enums.Single(), result.Model.Find("a1").Find("M.Gear").Type.Enum);
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::On<0u, Control::Set<5, ::t::Band::High>>");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "using Inputs = Control::Reads<Control::Types<::t::Band, bool>>;");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::Trigger<::t::a::M_Command::UP, Control::Ne<0, ::t::Band::Low>, Control::Eq<1, true>>");

		Harness.Fails("trigger 'up' compares 'Level', a Band, by >; an enum or a bool compares only by == or !=", Sharing(machine.Replace("Level != Low", "Level > Low")));
		Harness.Fails("trigger 'up' compares 'b1.Seen', a bool, by <=", Sharing(machine.Replace("b1.Seen == true", "b1.Seen <= true")));
	}
}
