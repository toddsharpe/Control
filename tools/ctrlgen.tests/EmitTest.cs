using System.Linq;
using System.Text.RegularExpressions;
using Ctrlgen.Cpp;

namespace Ctrlgen.Tests;

//What the C++ language writes from a checked model: which headers there are, and how each spells what the model already decided.
[TestClass]
public class EmitTest
{
	private static (string, string)[] Model => new[]
	{
		("a_node.yaml", "name: a\nperiod: 10_000_000\nenums: [{ name: Mode, members: [Idle, Run] }]\ndispatch:\n  - calc: Sense\n  - calc: Fuse\n    bind: { Gain: 0.5 }\n  - telemetry: At\n  - share_tx: { node: b1, share: a_to_b }\n"),
		("b_node.yaml", "name: b\nperiod: 20_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }, { calc: B }]\n"),
		("net_svc.yaml", Harness.Services),
		("Sense_calc.yaml", "name: Sense\noutputs:\n  - { name: Mode, type: a.Mode, default: Run }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"),
		("Fuse_calc.yaml", "name: Fuse\nparams: [{ name: Gain, type: f32, default: 1 }]\ninputs:\n  - { name: Imu.Accel, type: \"f32[3]\" }\n  - { name: Mode, type: a.Mode }\noutputs: [{ name: Fused, type: f32 }]\nstate: [{ name: Sum, type: f32 }]\n"),
		("B_calc.yaml", "name: B\noutputs: [{ name: Seen, type: bool }]\n"),
		("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [Fuse] }\n"),
		Harness.Telem("At", "100_000_000", "{ name: Imu.Accel, type: \"f32[3]\" }"),
		Harness.Share("a_to_b", "20_000_000", "{ name: Mode, type: a.Mode }, { name: Imu.Accel, type: \"f32[3]\" }"),
		("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Gain, type: f32, default: 1 }]\n")
	};

	[TestMethod]
	public void EachPhysicalNodeWritesEightHeadersEachNodeOneTheModelFourEachDefinitionOneAndEachCalcWithParamsItsInstances()
	{
		GeneratorResult result = Harness.Clean(Model);
		(string Path, string Text)[] headers = new CppLanguage().Vehicle(result.Model).ToArray();
		Assert.AreEqual(2 * 8 + 2 + 4 + 3 + 2 + 2 + 1, headers.Length);
		CollectionAssert.AreEqual(headers.Select(i => i.Path).ToArray(), headers.Select(i => i.Path).Distinct().ToArray());

		string specs = headers.Single(i => i.Path == "t/a1/Specs.h").Text;
		string[] declared = { "inline constexpr size_t INDEX", "inline constexpr Control::node_name_t NODE_NAME", "> LISTENS", "struct At :", "struct a_to_b :", "namespace Command" };
		int[] at = declared.Select(i => specs.IndexOf(i, System.StringComparison.Ordinal)).ToArray();
		Assert.IsTrue(at.All(i => i >= 0), specs);
		CollectionAssert.AreEqual(at.OrderBy(i => i).ToArray(), at);
	}

	[TestMethod]
	public void TheFilesAreEveryNodesHeadersThenTheModelsIndexRoundTripsAndJson()
	{
		GeneratorResult result = Harness.Clean(Model);
		CollectionAssert.IsSubsetOf(new[] { "t/a/Types.h", "t/a1/State.h", "t/a1/Fields.h", "t/a1/Specs.h", "t/a1/Messages.h", "t/a1/Machines.h", "t/a1/Calcs.h", "t/a1/Node.h", "t/Services.h", "t/Model.h", "t/RoundTrip.h", "t/calc/Fuse.h", "t/calc/Sense.h", "t/message/At.h", "t/message/a_to_b.h", "t/command/a.h", "t/model.json" }, result.Files.Keys.ToArray());
	}

	[TestMethod]
	public void ARecordSpellsEnumsInFullSoAMemberCannotHideItsType()
	{
		string state = Harness.Clean(Model).Files["t/a1/State.h"];
		StringAssert.Contains(state, "::t::a::Mode Mode = ::t::a::Mode::Run;");
		StringAssert.Contains(state, "float Accel[3] = { 0.0f, 0.0f, 0.0f };");
		Assert.IsFalse(state.Contains("_FIELDS") || state.Contains("sim/Field.h"));

		//Only a simulation walks a record's fields by name, so their tables are apart, in a header no node's own code includes.
		string fields = Harness.Clean(Model).Files["t/a1/Fields.h"];
		StringAssert.Contains(fields, "#include \"sim/Field.h\"");
		StringAssert.Contains(fields, "{ \"Imu.Accel\", Control::type_code_t::F32, 3, offsetof(State, Imu.Accel), nullptr },");
	}

	[TestMethod]
	public void MessagesPackAtTheGeneratorsOffsetsWhichTheRuntimeChecks()
	{
		string messages = Harness.Clean(Model).Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "static_assert(Control::WIRE_SIZE<float[3]> == 12, \"ctrlgen and Control::Put disagree on float[3]\");");
		string message = Harness.Clean(Model).Files["t/message/a_to_b.h"];
		StringAssert.Contains(message, "Control::Part<52, &::t::Message::a_to_b::Payload::Mode>,\n\t\t\tControl::Part<56, &::t::Message::a_to_b::Payload::Imu, &::t::Message::a_to_b::Payload::Imu_t::Accel>");
		StringAssert.Contains(message, "static constexpr size_t SIZE = 68;");
		StringAssert.Contains(message, "static_assert(Control::WIRE_SIZE<a_to_b::Payload> == 16, \"ctrlgen and Control::Put disagree on a_to_b::Payload\");");
	}

	[TestMethod]
	public void InsideATypeANameIsSpelledInFullSoAMemberCannotShadowIt()
	{
		string node = Harness.Clean(Model).Files["t/a1/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::t::a1::INDEX;");
		StringAssert.Contains(node, "using views_t = ::t::a1::Views;");
		StringAssert.Contains(node, "using memory_t = ::t::a1::Memory;");
	}

	[TestMethod]
	public void ACalcsHeaderGivesItReferencesToWhatItReadsAndWritesAndRunsTakeOnlyWhatItHas()
	{
		string fuse = Harness.Clean(Model).Files["t/calc/Fuse.h"];
		StringAssert.Contains(fuse, "namespace t::Calc\n{");
		StringAssert.Contains(fuse, "\t\t\t\tconst float (&Accel)[3];\n");
		StringAssert.Contains(fuse, "\t\t\tconst ::t::a::Mode& Mode;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat& Fused;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat Sum = 0.0f;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat Gain = 1.0f;\n");
		StringAssert.Contains(fuse, "template <Params param>\n\t\tstatic void Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle);");
		StringAssert.Contains(fuse, "#include \"t/a/Types.h\"");
		StringAssert.Contains(Harness.Clean(Model).Files["t/calc/Sense.h"], "static void Run(const Outputs& out, const Control::cycle_t& cycle);");
	}

	[TestMethod]
	public void ANodeBindsEachCalcToItsFieldsAndRunsAGatedOneOnlyWhileItsPhaseEnablesIt()
	{
		GeneratorResult result = Harness.Clean(Model);
		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "::t::Calc::Fuse::State Fuse = {};");
		StringAssert.Contains(calcs, "struct Views\n\t{\n\t\t::t::Calc::Sense::Outputs Sense_out;\n\t\t::t::Calc::Fuse::Inputs Fuse_in;\n\t\t::t::Calc::Fuse::Outputs Fuse_out;\n\t\t::t::Message::At::Inputs At_in;\n\t\t::t::Message::a_to_b::Inputs a_to_b_in;\n\t\t::t::a1::M::Outputs M_out;\n\t\t::t::a1::Overrides::Sense Sense_override;\n\t\t::t::a1::Overrides::Fuse Fuse_override;\n\t\t::t::Command::a::Outputs a_out;\n\t\t::t::a1::Receiver::Outputs Receiver_out;\n\t\tControl::cycle_view_t Cycle_out;\n");

		//A wire per reference the views hold, in their order: Sense's two outputs, Fuse's two inputs and its output, then At's device.
		const string accel = "Control::At<&::t::a1::State::Imu, &::t::a1::State::Imu_t::Accel>";
		StringAssert.Contains(calcs, $"using wires_t = Control::Wires<\n\t\t\tControl::At<&::t::a1::State::Mode_ctrl>,\n\t\t\t{accel},\n\t\t\t{accel},\n\t\t\tControl::At<&::t::a1::Inputs::Mode>,\n\t\t\tControl::At<&::t::a1::State::Fused_ctrl>,\n\t\t\t{accel},\n");
		StringAssert.Contains(calcs, "Control::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::enabled, &::t::a1::Inputs::M_t::enabled_t::Fuse>,\n\t\t\tControl::At<&::t::a1::Inputs::Mode>,\n\t\t\tControl::At<&::t::a1::State::Mode_ctrl>,\n\t\t\tControl::At<&::t::a1::Inputs::Mode_override>,\n\t\t\tControl::At<&::t::a1::Inputs::Mode_operator>,");
		StringAssert.Contains(calcs, "Control::At<&::t::a1::Inputs::cycle, &::t::a1::Inputs::cycle_t::max_cycle_time>\n\t\t>;");

		string node = result.Files["t/a1/Node.h"];
		const string fuse = "Control::Step<Control::With<::t::Calc::Fuse, ::t::Calc::Fuse::Params{ 0.5f }>, &::t::a1::Views::Fuse_in, &::t::a1::Views::Fuse_out, &::t::a1::Memory::Fuse>";
		StringAssert.Contains(node, $"using run_t = Control::Steps<\n\t\t\tControl::Step<Control::Machine<::t::a1::M>, &::t::a1::Views::M_out>,\n\t\t\tControl::Step<::t::Calc::Sense, &::t::a1::Views::Sense_out>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::Sense_override>,\n\t\t\tControl::Gated<&::t::a1::Views::M_out, 6, {fuse}>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::Fuse_override>,\n");
	}

	[TestMethod]
	public void AMessageIsSentFromAViewOfItsSendersFieldsAndTakenIntoAViewOfItsReceiversWhichEachNodeBindsOnce()
	{
		GeneratorResult result = Harness.Clean(Model);
		string header = result.Files["t/message/a_to_b.h"];
		StringAssert.Contains(header, "using Inputs = Control::Reads<Control::Types<::t::a::Mode, float[3]>>;");
		StringAssert.Contains(header, "using Outputs = Control::Writes<Control::Types<::t::a::Mode, float[3], uint32_t, int64_t, int64_t, bool>>;");
		StringAssert.Contains(header, "using send_t = Control::Parts<\n\t\t\tControl::Part<52, &::t::Message::a_to_b::Payload::Mode>,\n\t\t\tControl::Part<56, &::t::Message::a_to_b::Payload::Imu, &::t::Message::a_to_b::Payload::Imu_t::Accel>\n\t\t>;");
		StringAssert.Contains(header, "using take_t = send_t;");

		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "::t::Message::a_to_b::Inputs a_to_b_in;");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b1>>");

		string receiver = result.Files["t/b1/Node.h"];
		StringAssert.Contains(receiver, "Control::Held<::t::a1::a_to_b, &::t::b1::Inbox::a1_a_to_b>");
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "::t::Message::a_to_b::Outputs a1_a_to_b_out;");
		const string receipt = "Control::At<&::t::b1::Inputs::rx, &::t::b1::Inputs::rx_t::a1, &::t::b1::Inputs::rx_t::a1_t::a_to_b, &::t::b1::Inputs::rx_t::a1_t::a_to_b_t::";
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], $"Control::At<&::t::b1::Inputs::a1, &::t::b1::Inputs::a1_t::Mode>,\n\t\t\tControl::At<&::t::b1::Inputs::a1, &::t::b1::Inputs::a1_t::Imu, &::t::b1::Inputs::a1_t::Imu_t::Accel>,\n\t\t\t{receipt}count>,\n\t\t\t{receipt}time>,\n\t\t\t{receipt}stamp>,\n\t\t\t{receipt}connected>,");

		//Its step takes the newest frame held into the copies and counts it in, then clears the receipt's connected when one was due and did not come; a node taking nothing holds nothing.
		StringAssert.Contains(result.Files["t/b1/Messages.h"], "struct Inbox\n\t{\n\t\tControl::held_t<::t::Message::a_to_b::Payload> a1_a_to_b;\n\t};");
		StringAssert.Contains(receiver, "Control::Step<Control::Take<::t::Message::a_to_b>, &::t::b1::Views::a1_a_to_b_out, &::t::b1::Inbox::a1_a_to_b>,\n\t\t\tControl::Step<::t::Calc::B, &::t::b1::Views::B_out>,");
		Assert.IsFalse(result.Files["t/a1/Messages.h"].Contains("held_t"));
	}

	[TestMethod]
	public void TheModelListsItsNodesByCountAndName()
	{
		string model = Harness.Clean(Model).Files["t/Model.h"];
		StringAssert.Contains(model, "inline constexpr size_t NODE_COUNT = 2;");
		StringAssert.Contains(model, "inline constexpr const char* NODE_NAMES[] = { \"a1\", \"b1\" };");
		Assert.IsFalse(model.Contains("Nodes"));
	}

	[TestMethod]
	public void EveryHeaderIsDataTheRuntimeRunsSoNoneHoldsAStatement()
	{
		GeneratorResult result = Harness.Clean(Model);
		foreach (string statement in new[] { "return", "if (", "for (", "while (", "switch (", "virtual" })
			Assert.IsFalse(result.Files.Any(i => i.Key.EndsWith(".h") && i.Value.Contains(statement)), statement);

		//The only functions a header declares are a calc's Init and Run, which its author writes.
		Assert.IsFalse(result.Files.Any(i => i.Key.EndsWith(".h") && !i.Key.StartsWith("t/calc/") && Regex.IsMatch(i.Value, @"\b(void|bool|auto) \w+\(")));
		StringAssert.Contains(result.Files["t/calc/Sense.h"], "static void Run(const Outputs& out, const Control::cycle_t& cycle);");
	}

	[TestMethod]
	public void EveryHeaderIncludesWhatItsSpellingNeeds()
	{
		GeneratorResult result = Harness.Clean(Model);
		string[] includes = Includes(result.Files["t/a1/Node.h"]);
		CollectionAssert.IsSubsetOf(new[] { "\"runtime/Dispatch.h\"", "\"runtime/Machine.h\"", "\"runtime/Message.h\"", "\"runtime/Receive.h\"", "\"t/a1/Calcs.h\"", "\"t/a1/Specs.h\"", "\"t/a1/State.h\"" }, includes);
		CollectionAssert.IsSubsetOf(new[] { "\"runtime/Receipt.h\"", "\"t/a1/Specs.h\"" }, Includes(result.Files["t/b1/Messages.h"]));

		//A header that names nothing of a runtime header's leaves it out: b1's fields take no command.
		CollectionAssert.DoesNotContain(Includes(result.Files["t/b1/State.h"]), "\"runtime/Command.h\"");
	}

	//What a header includes, as its #include lines name them.
	private static string[] Includes(string header) => header.Split('\n').Where(i => i.StartsWith("#include ")).Select(i => i["#include ".Length..]).ToArray();
}
