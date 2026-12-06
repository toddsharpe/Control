using System.Linq;
using Ctrlgen.Cpp;
using Ctrlgen.Ir;

namespace Ctrlgen.Tests;

//The three stages after resolving: the IR says what each unit holds, Codegen spells it, and the renderer lays it out.
[TestClass]
public class EmitTest
{
	private static (string, string)[] Model => new[]
	{
		("a_node.yaml", "name: a\nrate: 100Hz\ntelemetry: [At]\nshare_tx: [a_to_b]\nenums: [{ name: Mode, members: [Idle, Run] }]\ncalcs:\n  - calc: Sense\n  - calc: Fuse\n    bind: { Gain: 0.5 }\n"),
		("b_node.yaml", "name: b\nrate: 50Hz\nshare_rx: [a_to_b]\ncalcs: [{ calc: B }]\n"),
		("Ground_node.yaml", "name: Ground\nrate: 10Hz\n"),
		("net_svc.yaml", Harness.Services),
		("Sense_calc.yaml", "name: Sense\noutputs:\n  - { name: Mode, type: a.Mode, default: Run }\n  - { name: Imu.Accel, type: \"f32[3]\" }\n"),
		("Fuse_calc.yaml", "name: Fuse\nparams: [{ name: Gain, type: f32, default: 1 }]\ninputs:\n  - { name: Imu.Accel, type: \"f32[3]\" }\n  - { name: Mode, type: a.Mode }\noutputs: [{ name: Fused, type: f32 }]\nstate: [{ name: Sum, type: f32 }]\n"),
		("B_calc.yaml", "name: B\noutputs: [{ name: Seen, type: bool }]\n"),
		("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [Fuse] }\n"),
		Harness.Telem("At", "100_000_000ns", "{ name: Imu.Accel, type: \"f32[3]\" }"),
		Harness.Share("a_to_b", "20_000_000ns", "{ name: Mode, type: a.Mode }, { name: Imu.Accel, type: \"f32[3]\" }"),
		("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Gain, type: f32, default: 1 }]\n")
	};

	[TestMethod]
	public void EachPhysicalNodeLowersToSevenUnitsEachNodeToOneTheModelToFourEachDefinitionToOneAndEachCalcWithParamsToItsInstances()
	{
		GeneratorResult result = Harness.Clean(Model);
		IrProgram program = Lowering.Lower(result.Model);
		Assert.AreEqual(3 * 7 + 3 + 4 + 3 + 2 + 1 + 1, program.Units.Count);
		Unit specs = program.Units.Single(i => i.Node?.Name == "a1" && i.Kind == UnitKind.Specs);
		CollectionAssert.AreEqual(new[] { "INDEX", "NODE_NAME", "LISTENS", "At", "a_to_b", "Command" }, specs.Decls.Select(Name).ToArray());
	}

	private static string Name(Decl decl) => decl switch
	{
		ConstDecl c => c.Name,
		ScopeDecl s => s.Name,
		_ => decl.GetType().Name
	};

	[TestMethod]
	public void TheFilesAreEveryNodesHeadersThenTheModelsIndexRoundTripsAndJson()
	{
		GeneratorResult result = Harness.Clean(Model);
		CollectionAssert.IsSubsetOf(new[] { "t/a/Types.h", "t/a1/State.h", "t/a1/Specs.h", "t/a1/Messages.h", "t/a1/Machines.h", "t/a1/Calcs.h", "t/a1/Node.h", "t/Services.h", "t/Model.h", "t/RoundTrip.h", "t/calc/Fuse.h", "t/calc/Sense.h", "t/message/At.h", "t/message/a_to_b.h", "t/command/a.h", "t/model.json" }, result.Files.Keys.ToArray());
	}

	[TestMethod]
	public void ARecordSpellsEnumsInFullSoAMemberCannotHideItsType()
	{
		string state = Harness.Clean(Model).Files["t/a1/State.h"];
		StringAssert.Contains(state, "::T::A::Mode Mode = ::T::A::Mode::Run;");
		StringAssert.Contains(state, "float Accel[3] = { 0.0f, 0.0f, 0.0f };");
		StringAssert.Contains(state, "{ \"Imu.Accel\", Control::type_code_t::F32, 3, offsetof(State, Imu.Accel), nullptr, 0 },");
	}

	[TestMethod]
	public void MessagesPackAtTheGeneratorsOffsetsWhichTheRuntimeChecks()
	{
		string messages = Harness.Clean(Model).Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "static_assert(Control::WIRE_SIZE<float[3]> == 12, \"ctrlgen and Control::Put disagree on float[3]\");");
		StringAssert.Contains(messages, "Control::Put(&frame[52], state.Mode);");
		StringAssert.Contains(messages, "Control::Put(&frame[56], state.Imu.Accel);");
		StringAssert.Contains(messages, "transport.Send(a_to_b::SERVICE, frame, sizeof(frame));");
		StringAssert.Contains(messages, "case Command::Cmd_Gain::HASH:");
	}

	[TestMethod]
	public void InsideATypeANameIsSpelledInFullSoAMemberCannotShadowIt()
	{
		string node = Harness.Clean(Model).Files["t/a1/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::T::A1::INDEX;");
		StringAssert.Contains(node, "return ::T::A1::Receive(frame, length, in, now);");
		StringAssert.Contains(node, "using memory_t = ::T::A1::Memory;");
	}

	[TestMethod]
	public void ACalcsHeaderGivesItReferencesToWhatItReadsAndWritesAndRunsTakeOnlyWhatItHas()
	{
		string fuse = Harness.Clean(Model).Files["t/calc/Fuse.h"];
		StringAssert.Contains(fuse, "namespace T::Calc\n{");
		StringAssert.Contains(fuse, "\t\t\t\tconst float (&Accel)[3];\n");
		StringAssert.Contains(fuse, "\t\t\tconst ::T::A::Mode& Mode;\n");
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
		StringAssert.Contains(calcs, "::T::Calc::Fuse::State Fuse = {};");
		StringAssert.Contains(calcs, "::T::Calc::Fuse::Inputs inputs = { { state.Imu.Accel }, state.Mode };");
		StringAssert.Contains(calcs, "::T::Calc::Fuse::Outputs outputs = { state.Fused };");
		StringAssert.Contains(calcs, "::T::Calc::Fuse::Run<::T::Calc::Fuse::Params{ 0.5f }>(inputs, outputs, memory.Fuse, cycle);");

		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "Control::cycle_t cycle = { now, PERIOD };\n\t\t\t::T::A1::RunM(state, in, now);\n\t\t\t::T::A1::RunSense(state, in, memory, cycle);\n\t\t\tif (in.M.Enabled.Fuse)\n\t\t\t\t::T::A1::RunFuse(state, in, memory, cycle);\n");
	}

	[TestMethod]
	public void TheModelListsItsNodesForAPlatformsMainToPickFrom()
	{
		string model = Harness.Clean(Model).Files["t/Model.h"];
		StringAssert.Contains(model, "using Nodes = Control::NodeList<::T::A1::Node, ::T::B1::Node, ::T::Ground1::Node>;");
		StringAssert.Contains(model, "#include \"control/NodeList.h\"");
	}

	[TestMethod]
	public void AnUnusedParameterIsMarkedSo()
	{
		string messages = Harness.Clean(Model).Files["t/b1/Messages.h"];
		StringAssert.Contains(messages, "void Send([[maybe_unused]] T_transport& transport");
	}

	[TestMethod]
	public void ALinkIsATypeParameterTheTransportConceptConstrains()
	{
		GeneratorResult result = Harness.Clean(Model);
		FunctionDecl send = Lowering.Lower(result.Model).Units.Single(i => i.Node?.Name == "a1" && i.Kind == UnitKind.Messages).Decls.OfType<FunctionDecl>().Single(i => i.Name == "Send");
		Assert.AreEqual(Interface.Transport, send.TypeParams.Single().Interface);

		string messages = result.Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, " * @tparam T_transport The link's type.\n");
		StringAssert.Contains(messages, "\ttemplate <Control::Transport T_transport>\n\tvoid Send(T_transport& transport, const uint64_t cycle,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "\t\ttemplate <Control::Transport T_transport>\n\t\tstatic void Send(T_transport& transport,");
		Assert.IsFalse(result.Files.Values.Any(i => i.Contains("virtual")));
	}

	[TestMethod]
	public void EveryHeaderIncludesWhatItsSpellingNeeds()
	{
		GeneratorResult result = Harness.Clean(Model);
		CppFile file = Codegen.Generate(Lowering.Lower(result.Model)).Single(i => i.Path == "t/a1/Messages.h");
		CollectionAssert.IsSubsetOf(new[] { "\"control/Command.h\"", "\"control/Frame.h\"", "\"control/Transport.h\"", "\"control/Wire.h\"", "\"t/a1/Specs.h\"", "\"t/a1/State.h\"" }, file.Includes.ToArray());
		CppFile receiver = Codegen.Generate(Lowering.Lower(result.Model)).Single(i => i.Path == "t/b1/Messages.h");
		CollectionAssert.Contains(receiver.Includes.ToArray(), "\"t/a1/Specs.h\"");
	}
}
