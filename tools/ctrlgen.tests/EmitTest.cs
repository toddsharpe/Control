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
		("nodes.node", "node a 100Hz\ntelemetry At\nshare M\nenum Mode { Idle Run }\nMode Mode = Run\nf32[3] Imu.Accel\n\nnode b 50Hz\nbool Seen\n\nnode ground 10Hz\n"),
		("net.svc", Harness.Services),
		("At.telem", "telemetry At 100_000_000ns\n\tImu.Accel\n"),
		("M.share", "share M -> b 20_000_000ns on S\n\tMode\n\tImu.Accel\n"),
		("a.cmd", "commands a on C\nf32 Cmd.Gain = 1\n")
	};

	[TestMethod]
	public void EachNodeLowersToItsSixUnitsAndTheModelToThree()
	{
		GeneratorResult result = Harness.Clean(Model);
		IrProgram program = Lowering.Lower(result.Model);
		Assert.AreEqual(3 * 6 + 3, program.Units.Count);
		Unit specs = program.Units.Single(i => i.Node?.Name == "a" && i.Kind == UnitKind.Specs);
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
		CollectionAssert.IsSubsetOf(new[] { "t/a/Types.h", "t/a/State.h", "t/a/Specs.h", "t/a/Messages.h", "t/a/Machines.h", "t/a/Node.h", "t/Services.h", "t/Model.h", "t/RoundTrip.h", "t/model.json" }, result.Files.Keys.ToArray());
	}

	[TestMethod]
	public void ARecordSpellsEnumsInFullSoAMemberCannotHideItsType()
	{
		string state = Harness.Clean(Model).Files["t/a/State.h"];
		StringAssert.Contains(state, "::t::a::Mode Mode = ::t::a::Mode::Run;");
		StringAssert.Contains(state, "float Accel[3] = { 0.0f, 0.0f, 0.0f };");
		StringAssert.Contains(state, "{ \"Imu.Accel\", control::type_code_t::F32, 3, offsetof(State, Imu.Accel), nullptr, 0 },");
	}

	[TestMethod]
	public void MessagesPackAtTheGeneratorsOffsetsWhichTheRuntimeChecks()
	{
		string messages = Harness.Clean(Model).Files["t/a/Messages.h"];
		StringAssert.Contains(messages, "static_assert(control::WIRE_SIZE<float[3]> == 12, \"ctrlgen and control::Put disagree on float[3]\");");
		StringAssert.Contains(messages, "control::Put(&frame[52], state.Mode);");
		StringAssert.Contains(messages, "control::Put(&frame[56], state.Imu.Accel);");
		StringAssert.Contains(messages, "transport.Send(M::SERVICE, frame, sizeof(frame));");
		StringAssert.Contains(messages, "case command::Cmd_Gain::HASH:");
	}

	[TestMethod]
	public void InsideATypeANameIsSpelledInFullSoAMemberCannotShadowIt()
	{
		string node = Harness.Clean(Model).Files["t/a/Node.h"];
		StringAssert.Contains(node, "static constexpr size_t INDEX = ::t::a::INDEX;");
		StringAssert.Contains(node, "return ::t::a::Receive(frame, length, in, now);");
		StringAssert.Contains(node, "void Step(const Inputs& in, State& state, const control::nano_t now);");
	}

	[TestMethod]
	public void TheModelListsItsNodesForAPlatformsMainToPickFrom()
	{
		string model = Harness.Clean(Model).Files["t/Model.h"];
		StringAssert.Contains(model, "using Nodes = control::NodeList<::t::a::Node, ::t::b::Node, ::t::ground::Node>;");
		StringAssert.Contains(model, "#include \"control/NodeList.h\"");
	}

	[TestMethod]
	public void AnUnusedParameterIsMarkedSo()
	{
		string messages = Harness.Clean(Model).Files["t/b/Messages.h"];
		StringAssert.Contains(messages, "void Send([[maybe_unused]] T_transport& transport");
	}

	[TestMethod]
	public void ALinkIsATypeParameterTheTransportConceptConstrains()
	{
		GeneratorResult result = Harness.Clean(Model);
		FunctionDecl send = Lowering.Lower(result.Model).Units.Single(i => i.Node?.Name == "a" && i.Kind == UnitKind.Messages).Decls.OfType<FunctionDecl>().Single(i => i.Name == "Send");
		Assert.AreEqual(Interface.Transport, send.TypeParams.Single().Interface);

		string messages = result.Files["t/a/Messages.h"];
		StringAssert.Contains(messages, " * @tparam T_transport The link's type.\n");
		StringAssert.Contains(messages, "\ttemplate <control::Transport T_transport>\n\tvoid Send(T_transport& transport, const uint64_t cycle,");
		StringAssert.Contains(result.Files["t/a/Node.h"], "\t\ttemplate <control::Transport T_transport>\n\t\tstatic void Send(T_transport& transport,");
		Assert.IsFalse(result.Files.Values.Any(i => i.Contains("virtual")));
	}

	[TestMethod]
	public void EveryHeaderIncludesWhatItsSpellingNeeds()
	{
		GeneratorResult result = Harness.Clean(Model);
		CppFile file = Codegen.Generate(Lowering.Lower(result.Model)).Single(i => i.Path == "t/a/Messages.h");
		CollectionAssert.IsSubsetOf(new[] { "\"control/Command.h\"", "\"control/Frame.h\"", "\"control/Transport.h\"", "\"control/Wire.h\"", "\"t/a/Specs.h\"", "\"t/a/State.h\"" }, file.Includes.ToArray());
		CppFile receiver = Codegen.Generate(Lowering.Lower(result.Model)).Single(i => i.Path == "t/b/Messages.h");
		CollectionAssert.Contains(receiver.Includes.ToArray(), "\"t/a/Specs.h\"");
	}
}
