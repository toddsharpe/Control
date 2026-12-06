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
		("nodes.node", "node a 100Hz\ntelemetry At\nshare M\nenum Mode { Idle Run }\ncalc Sense\ncalc Fuse\n\tGain = 0.5\n\nnode b 50Hz\ncalc B\n\nnode Ground 10Hz\n"),
		("net.svc", Harness.Services),
		("Sense.calc", "calc Sense\noutput a.Mode Mode = Run\noutput f32[3] Imu.Accel\n"),
		("Fuse.calc", "calc Fuse\nparam f32 Gain = 1\ninput f32[3] Imu.Accel\ninput a.Mode Mode\noutput f32 Fused\nstate f32 Sum\n"),
		("B.calc", "calc B\noutput bool Seen\n"),
		("a.sm", "machine M a\nstate S phase P\nphase P: Fuse\n"),
		("At.telem", "telemetry At 100_000_000ns\n\tImu.Accel\n"),
		("M.share", "share M -> b 20_000_000ns on S\n\tMode\n\tImu.Accel\n"),
		("a.cmd", "commands a on C\nf32 Cmd.Gain = 1\n")
	};

	[TestMethod]
	public void EachPhysicalNodeLowersToSevenUnitsEachNodeToOneTheModelToFourAndEachCalcToOne()
	{
		GeneratorResult result = Harness.Clean(Model);
		IrProgram program = Lowering.Lower(result.Model);
		Assert.AreEqual(3 * 7 + 3 + 4 + 3, program.Units.Count);
		Unit specs = program.Units.Single(i => i.Node?.Name == "a1" && i.Kind == UnitKind.Specs);
		CollectionAssert.AreEqual(new[] { "INDEX", "NODE_NAME", "LISTENS", "At", "M", "command" }, specs.Decls.Select(Name).ToArray());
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
		CollectionAssert.IsSubsetOf(new[] { "t/a/Types.h", "t/a1/State.h", "t/a1/Specs.h", "t/a1/Messages.h", "t/a1/Machines.h", "t/a1/Calcs.h", "t/a1/Node.h", "t/Services.h", "t/Model.h", "t/RoundTrip.h", "t/calc/Fuse.h", "t/calc/Sense.h", "t/model.json" }, result.Files.Keys.ToArray());
	}

	[TestMethod]
	public void ARecordSpellsEnumsInFullSoAMemberCannotHideItsType()
	{
		string state = Harness.Clean(Model).Files["t/a1/State.h"];
		StringAssert.Contains(state, "::t::a::Mode Mode = ::t::a::Mode::Run;");
		StringAssert.Contains(state, "float Accel[3] = { 0.0f, 0.0f, 0.0f };");
		StringAssert.Contains(state, "{ \"Imu.Accel\", control::type_code_t::F32, 3, offsetof(State, Imu.Accel), nullptr, 0 },");
	}

	[TestMethod]
	public void MessagesPackAtTheGeneratorsOffsetsWhichTheRuntimeChecks()
	{
		string messages = Harness.Clean(Model).Files["t/a1/Messages.h"];
		StringAssert.Contains(messages, "static_assert(control::WIRE_SIZE<float[3]> == 12, \"ctrlgen and control::Put disagree on float[3]\");");
		StringAssert.Contains(messages, "control::Put(&frame[52], state.Mode);");
		StringAssert.Contains(messages, "control::Put(&frame[56], state.Imu.Accel);");
		StringAssert.Contains(messages, "transport.Send(M::SERVICE, frame, sizeof(frame));");
		StringAssert.Contains(messages, "case command::Cmd_Gain::HASH:");
	}

	[TestMethod]
	public void InsideATypeANameIsSpelledInFullSoAMemberCannotShadowIt()
	{
		string node = Harness.Clean(Model).Files["t/a1/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::t::a1::INDEX;");
		StringAssert.Contains(node, "return ::t::a1::Receive(frame, length, in, now);");
		StringAssert.Contains(node, "using memory_t = ::t::a1::Memory;");
	}

	[TestMethod]
	public void ACalcsHeaderGivesItReferencesToWhatItReadsAndWritesAndRunsTakeOnlyWhatItHas()
	{
		string fuse = Harness.Clean(Model).Files["t/calc/Fuse.h"];
		StringAssert.Contains(fuse, "namespace t::calc\n{");
		StringAssert.Contains(fuse, "\t\t\t\tconst float (&Accel)[3];\n");
		StringAssert.Contains(fuse, "\t\t\tconst ::t::a::Mode& Mode;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat& Fused;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat Sum = 0.0f;\n");
		StringAssert.Contains(fuse, "\t\t\tfloat Gain = 1.0f;\n");
		StringAssert.Contains(fuse, "static void Run(const Inputs& in, const Outputs& out, State& self, const Params& param, const control::cycle_t& cycle);");
		StringAssert.Contains(fuse, "#include \"t/a/Types.h\"");
		StringAssert.Contains(Harness.Clean(Model).Files["t/calc/Sense.h"], "static void Run(const Outputs& out, const control::cycle_t& cycle);");
	}

	[TestMethod]
	public void ANodeBindsEachCalcToItsFieldsAndRunsAGatedOneOnlyWhileItsPhaseEnablesIt()
	{
		GeneratorResult result = Harness.Clean(Model);
		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "::t::calc::Fuse::State Fuse = {};");
		StringAssert.Contains(calcs, "::t::calc::Fuse::Inputs inputs = { { state.Imu.Accel }, state.Mode };");
		StringAssert.Contains(calcs, "::t::calc::Fuse::Outputs outputs = { state.Fused };");
		StringAssert.Contains(calcs, "::t::calc::Fuse::Params params = { 0.5f };");
		StringAssert.Contains(calcs, "::t::calc::Fuse::Run(inputs, outputs, memory.Fuse, params, cycle);");

		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "control::cycle_t cycle = { now, PERIOD };\n\t\t\t::t::a1::RunM(state, in, now);\n\t\t\t::t::a1::RunSense(state, in, memory, cycle);\n\t\t\tif (in.M.Enabled.Fuse)\n\t\t\t\t::t::a1::RunFuse(state, in, memory, cycle);\n");
	}

	[TestMethod]
	public void TheModelListsItsNodesForAPlatformsMainToPickFrom()
	{
		string model = Harness.Clean(Model).Files["t/Model.h"];
		StringAssert.Contains(model, "using Nodes = control::NodeList<::t::a1::Node, ::t::b1::Node, ::t::ground1::Node>;");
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
		StringAssert.Contains(messages, "\ttemplate <control::Transport T_transport>\n\tvoid Send(T_transport& transport, const uint64_t cycle,");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "\t\ttemplate <control::Transport T_transport>\n\t\tstatic void Send(T_transport& transport,");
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
