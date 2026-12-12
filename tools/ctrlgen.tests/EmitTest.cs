using System.Linq;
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
		StringAssert.Contains(messages, "Control::Put(&frame[52], in.Mode);");
		StringAssert.Contains(messages, "Control::Put(&frame[56], in.Imu.Accel);");
		StringAssert.Contains(messages, "transport.Send(service, frame, sizeof(frame));");
		StringAssert.Contains(messages, "case Command::Cmd_Gain::HASH:");
	}

	[TestMethod]
	public void InsideATypeANameIsSpelledInFullSoAMemberCannotShadowIt()
	{
		string node = Harness.Clean(Model).Files["t/a1/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::t::a1::INDEX;");
		StringAssert.Contains(node, "return ::t::a1::Receive(frame, length, service, inbox, views);");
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
		StringAssert.Contains(calcs, "constexpr Views(::t::a1::State& state, ::t::a1::Inputs& in) :\n\t\t\tSense_out{ state.Mode_ctrl, { state.Imu.Accel } },\n\t\t\tFuse_in{ { state.Imu.Accel }, in.Mode },\n\t\t\tFuse_out{ state.Fused_ctrl },\n\t\t\tAt_in{ { state.Imu.Accel } },\n\t\t\ta_to_b_in{ in.Mode, { state.Imu.Accel } },\n\t\t\tM_out{ in.M.current_state, in.M.previous_state, in.M.pending, in.M.tick, in.M.state_entry_time, in.M.current_phase, { in.M.enabled.Fuse } },\n\t\t\tSense_override{ in.Mode, state.Mode_ctrl, in.Mode_override, in.Mode_operator },\n\t\t\tFuse_override{ in.Fused, state.Fused_ctrl, in.Fused_override, in.Fused_operator },\n\t\t\ta_out{ { in.Cmd.Gain }, { in.rx.commands.valid, in.rx.commands.invalid } },\n\t\t\tReceiver_out{ { in.rx.rejected } },\n\t\t\tCycle_out{ { in.cycle.control_time, in.cycle.skipped_cycles, in.cycle.max_cycle_time } }\n\t\t{\n\t\t}");
		StringAssert.Contains(calcs, "inline void RunFuse(const Views& views, Memory& memory, const Control::cycle_t& cycle)\n\t{\n\t\t::t::Calc::Fuse::Run<::t::Calc::Fuse::Params{ 0.5f }>(views.Fuse_in, views.Fuse_out, memory.Fuse, cycle);\n\t}");

		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "Control::cycle_t cycle = { now, PERIOD };\n\t\t\t::t::a1::M::Run(views.M_out, now);\n\t\t\t::t::a1::RunSense(views, memory, cycle);\n\t\t\t::t::a1::OverrideSense(views.Sense_override);\n\t\t\tif (views.M_out.enabled.Fuse)\n\t\t\t\t::t::a1::RunFuse(views, memory, cycle);\n\t\t\t::t::a1::OverrideFuse(views.Fuse_override);\n");
	}

	[TestMethod]
	public void AMessageIsSentFromAViewOfItsSendersFieldsAndTakenIntoAViewOfItsReceiversWhichEachNodeBindsOnce()
	{
		GeneratorResult result = Harness.Clean(Model);
		string header = result.Files["t/message/a_to_b.h"];
		StringAssert.Contains(header, "struct Inputs\n\t\t{\n\t\t\tconst ::t::a::Mode& Mode;\n\t\t\tstruct Imu_t\n\t\t\t{\n\t\t\t\tconst float (&Accel)[3];\n\t\t\t} Imu;\n\t\t};");
		StringAssert.Contains(header, "struct Receipt_t\n\t\t\t{\n\t\t\t\tuint32_t& count;\n\t\t\t\tint64_t& time;\n\t\t\t\tint64_t& stamp;\n\t\t\t\tbool& connected;\n\t\t\t} Receipt;");

		string sender = result.Files["t/a1/Messages.h"];
		StringAssert.Contains(sender, "inline void Packa_to_b(uint8_t (&frame)[a_to_b::SIZE], const ::t::Message::a_to_b::Inputs& in, const Control::nano_t now, const uint64_t sequence)");
		StringAssert.Contains(sender, "void Senda_to_b(T_transport& transport, const size_t service, const uint64_t cycle, const Control::nano_t now, const Views& views)");
		StringAssert.Contains(sender, "Packa_to_b(frame, views.a_to_b_in, now, cycle / a_to_b::DIVIDER);");

		string receiver = result.Files["t/b1/Messages.h"];
		StringAssert.Contains(receiver, "inline void Unpacka_to_b(const uint8_t* const frame, Control::held_t<::t::Message::a_to_b::Payload>& held)\n\t{\n\t\tControl::Get(&frame[52], held.payload.Mode);\n\t\tControl::Get(&frame[56], held.payload.Imu.Accel);\n\t\tControl::Hold(frame, held);\n\t}");
		StringAssert.Contains(receiver, "Unpacka_to_b(frame, inbox.a1_a_to_b);\n\t\t\treturn Control::rx_e::Accepted;");
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "constexpr Views(::t::b1::State& state, ::t::b1::Inputs& in) :");
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "a1_a_to_b_out{ in.a1.Mode, { in.a1.Imu.Accel }, { in.rx.a1.a_to_b.count, in.rx.a1.a_to_b.time, in.rx.a1.a_to_b.stamp, in.rx.a1.a_to_b.connected } }");

		//Its step takes the newest frame held into the copies and counts it in, then clears the receipt's connected when one was due and did not come; a node taking nothing holds nothing.
		StringAssert.Contains(receiver, "inline void Takea1_a_to_b(Inbox& inbox, const Views& views, const Control::nano_t now)\n\t{\n\t\tif (Control::Take(inbox.a1_a_to_b))\n\t\t{\n\t\t\tControl::Copy(views.a1_a_to_b_out.Mode, inbox.a1_a_to_b.payload.Mode);\n\t\t\tControl::Copy(views.a1_a_to_b_out.Imu.Accel, inbox.a1_a_to_b.payload.Imu.Accel);\n\t\t\tControl::Taken(inbox.a1_a_to_b, views.a1_a_to_b_out.Receipt, now);\n\t\t}\n\t\tControl::Expect(views.a1_a_to_b_out.Receipt, now, ::t::Message::a_to_b::PERIOD);\n\t}");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "::t::b1::Takea1_a_to_b(inbox, views, now);\n\t\t\t::t::b1::RunB(views, memory, cycle);");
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
	public void AnUnusedParameterIsMarkedSo()
	{
		string node = Harness.Clean(Model).Files["t/b1/Node.h"];
		StringAssert.Contains(node, "static void Run([[maybe_unused]] T_transport& transport, [[maybe_unused]] T_links& links,");
	}

	[TestMethod]
	public void ALinkIsATypeParameterTheTransportConceptConstrains()
	{
		GeneratorResult result = Harness.Clean(Model);
		string messages = result.Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, " * @tparam T_transport The link's type.\n");
		StringAssert.Contains(messages, "\ttemplate <Control::Transport T_transport>\n\tvoid SendAt(T_transport& transport, const size_t service, const uint64_t cycle,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "\t\ttemplate <Control::Transport T_transport, typename T_links>\n\t\tstatic void Run(T_transport& transport, [[maybe_unused]] T_links& links,");
		Assert.IsFalse(result.Files.Values.Any(i => i.Contains("virtual")));
	}

	[TestMethod]
	public void EveryHeaderIncludesWhatItsSpellingNeeds()
	{
		GeneratorResult result = Harness.Clean(Model);
		string[] includes = Includes(result.Files["t/a1/Messages.h"]);
		CollectionAssert.IsSubsetOf(new[] { "\"runtime/Command.h\"", "\"runtime/Frame.h\"", "\"runtime/Transport.h\"", "\"runtime/Wire.h\"", "\"t/a1/Specs.h\"", "\"t/a1/State.h\"" }, includes);
		CollectionAssert.Contains(Includes(result.Files["t/b1/Messages.h"]), "\"t/a1/Specs.h\"");

		//A header that names nothing of a runtime header's leaves it out: b1's fields take no command.
		CollectionAssert.DoesNotContain(Includes(result.Files["t/b1/State.h"]), "\"runtime/Command.h\"");
	}

	//What a header includes, as its #include lines name them.
	private static string[] Includes(string header) => header.Split('\n').Where(i => i.StartsWith("#include ")).Select(i => i["#include ".Length..]).ToArray();
}
