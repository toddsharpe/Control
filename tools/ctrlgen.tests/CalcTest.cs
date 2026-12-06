using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//A calc is a recipe a node instances as often as it likes, wiring each port's local name to a field; the fields are the instances' outputs, so each has one writer, and an input reads a field by its exact name and type, in an order the generator checks.
[TestClass]
public class CalcTest
{
	[TestMethod]
	public void AFieldHasOneWriter()
	{
		Harness.Fails("a1's 'Count' would be written by both calc C and calc A", Harness.Model("calc C\n", ("C.calc", "calc C\noutput u8 Count\n")));
		Harness.Fails("is not a node statement; a node lists enums, calcs, telemetry and shares, and its fields are its calcs' outputs", ("a.node", "node a 10Hz\nf32 X\n"));
		Harness.Fails("fc1 has two fields named 'Cmd.Go'", ("a.node", "node fc 10Hz\ncalc W\n"), ("W.calc", "calc W\noutput bool Cmd.Go\n"), ("net.svc", Harness.Services), ("fc.cmd", "commands fc on C\nbool Cmd.Go\n"));
	}

	[TestMethod]
	public void AnInputNamesAFieldOfItsTypeSoARenameFailsWhereItIsRead()
	{
		Harness.Fails("calc 'C' reads 'Cuont', which is not a field of a1 (did you mean 'Count'?)", Harness.Model("", "", ("C.calc", "calc C\ninput u8 Cuont\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads 'Count' as a u16, but a1's is a u8", Harness.Model("", "", ("C.calc", "calc C\ninput u16 Count\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads its own output 'X', which out already holds", Harness.Model("", "", ("C.calc", "calc C\noutput u8 X\ninput u8 X\n")).Select(Listed).ToArray());
	}

	//The base model with calc C instanced on a after a1's own calc.
	private static (string, string) Listed((string Name, string Text) file) => file.Name == "nodes.node" ? (file.Name, file.Text.Replace("calc A\n", "calc A\ncalc C\n")) : file;

	[TestMethod]
	public void PrevMarksExactlyTheFieldsWrittenLaterInTheCycle()
	{
		Harness.Fails("calc 'C' reads 'Count', which calc A writes later in a1's cycle; read it with prev", Harness.Model("calc C\n", ("C.calc", "calc C\ninput u8 Count\noutput bool X\n")));
		Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\nprev u8 Count\noutput bool X\n")));
		Harness.Fails("calc 'C' reads 'Count' with prev, but on a1 it is written before C runs", Harness.Model("", "", ("C.calc", "calc C\nprev u8 Count\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads 'Cmd.Go' with prev, but on a1 it is written before C runs", Harness.Model("calc C\n", ("C.calc", "calc C\nprev bool Cmd.Go\noutput bool X\n"), ("a.cmd", "commands a on C\nbool Cmd.Go\n")));
		Harness.Fails("calc 'C' reads 'M.CurrentState', which machine M writes later in a1's cycle", Harness.Model("calc C\n", ("C.calc", "calc C\ninput a.M_State M.CurrentState\noutput bool X\n"), ("a.sm", "machine M after\nstate S\n")));
		Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\ninput a.M_State M.CurrentState\noutput bool X\n"), ("a.sm", "machine M\nstate S\n")));
	}

	[TestMethod]
	public void ACalcIsDefinedOnceInAFileOfItsOwnAndInstancedByTheNodesThatRunIt()
	{
		Harness.Fails("a1 instances calc 'Q', which no .calc file defines", Harness.Model("calc Q\n"));
		Harness.Fails("calc 'C' is instanced by no node; add `calc C` to the node file of each node that runs it", Harness.Model(("C.calc", "calc C\noutput bool X\n")));
		Harness.Fails("calc 'A' is defined twice, first at A.calc:1", Harness.Model(("D.calc", "calc A\noutput bool X\n")));
		Harness.Fails("a1 has two calc instances named 'A', the first at nodes.node:2; name this one, as calc A <Name>", Harness.Model("calc A\n"));
		Harness.Fails("a calc goes in a .calc file of its own", Harness.Model(("C.node", "calc C\n")));
		Harness.Fails("a .calc file holds one calc; give this one a file of its own", Harness.Model(("C.calc", "calc C\noutput bool X\ncalc D\noutput bool Y\n")));
		Harness.Fails("calc 'Run' takes a name its own header declares inside it", Harness.Model(("Run.calc", "calc Run\n")));
		Harness.Fails("'take' is not a calc statement; expected param, input, prev, output, state or init", Harness.Model(("C.calc", "calc C\ntake u8 Count\n")));
		Harness.Fails("an input line takes no default", Harness.Model(("C.calc", "calc C\ninput u8 Count = 1\n")));
	}

	[TestMethod]
	public void AParamIsAValueEachInstanceSetsUnlessItHasADefault()
	{
		const string calc = "calc C\nparam f32 Gain\nparam u8 Lane = 2\noutput f32 Level = Gain\n";
		Harness.Fails("a1's C leaves C's param 'Gain' unset, and it has no default", Harness.Model("calc C\n", ("C.calc", calc)));
		Harness.Fails("calc 'C' has no port or param 'Gian' (did you mean 'Gain'?)", Harness.Model("calc C\n\tGian = 1\n", ("C.calc", calc)));
		Harness.Fails("a1's C sets 'Gain' twice", Harness.Model("calc C\n\tGain = 1\n\tGain = 2\n", ("C.calc", calc)));
		Harness.Fails("256 does not fit a u8", Harness.Model("calc C\n\tGain = 1\n\tLane = 256\n", ("C.calc", calc)));
		Harness.Fails("param 'Gain' is a f32[2], so its list needs 2 values, not 3", Harness.Model("calc C\n\tGain = { 1, 2, 3 }\n", ("C.calc", "calc C\nparam f32[2] Gain\n")));
		Harness.Fails("output 'Level' is a u8 but starts at param 'Gain', a f32", Harness.Model(("C.calc", "calc C\nparam f32 Gain\noutput u8 Level = Gain\n")));

		GeneratorResult result = Harness.Clean(Harness.Model("calc C\n\tGain = 1.5\n", "calc C\n\tGain = -2\n", ("C.calc", calc)));
		Assert.AreEqual(1.5, (double)result.Model.Find("a1").Find("Level").Default.Elements[0]);
		Assert.AreEqual(-2.0, (double)result.Model.Find("b1").Find("Level").Default.Elements[0]);
		CalcUse use = result.Model.Find("a1").Calcs.Single(i => i.Calc.Name == "C");
		Assert.AreEqual(new BigInteger(2), use.Params[1].Elements[0]);
	}

	[TestMethod]
	public void ACalcTwoNodesInstanceIsEachOnesOwnWithOneHeader()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("calc C\n", "calc C\n", ("C.calc", "calc C\ninput u32 Rx.Rejected\noutput u32 Level\nstate u32 Last\n")));
		Calc calc = result.Model.Calcs.Single(i => i.Name == "C");
		CollectionAssert.AreEqual(new[] { "a1", "b1" }, calc.Uses.Select(i => i.Node.Name).ToArray());
		Assert.AreSame(calc.Uses[1], result.Model.Find("b1").Find("Level").Calc);
		Assert.AreEqual(1, result.Files.Keys.Count(i => i.StartsWith("t/calc/C")));
		StringAssert.Contains(result.Files["t/b1/Calcs.h"], "::T::Calc::C::Run(inputs, outputs, memory.C, cycle);");
	}

	[TestMethod]
	public void APhaseGatesTheCalcsItNamesAndAnyOtherNameIsAFlagSomethingReads()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\ninput bool M.Enabled.slow\noutput bool X\n"), ("a.sm", "machine M\nstate S phase P\nphase P: A slow\n")));
		Node a = result.Model.Find("a1");
		CalcUse gated = a.Calcs.Single(i => i.Calc.Name == "A");
		Assert.AreEqual("M", gated.Gate.Name);
		Assert.AreEqual("M.Enabled.A", gated.Flag.Name);
		Assert.IsNull(a.Calcs.Single(i => i.Calc.Name == "C").Gate);

		Harness.Fails("phase enables 'Aa', which is no calc instance of a1 and which nothing reads (did you mean 'A'?)", Harness.With("a.sm", "machine M\nstate S phase P\nphase P: Aa\n"));
		Harness.Clean(Harness.Model("calc C Fast\n", ("C.calc", "calc C\noutput bool X\n"), ("a.sm", "machine M\nstate S phase P\nphase P: Fast\n")));
		Harness.Fails("calc 'A' is gated by both machine M and machine N", Harness.Model("machine N\n", ("a.sm", "machine M\nstate S phase P\nphase P: A\n"), ("n.sm", "machine N\nstate S phase P\nphase P: A\n")));
	}

	//A PID recipe, its ports named for itself.
	private const string Pid = "calc Pid\nparam f32 Kp\ninput f32 Setpoint\ninput f32 Measurement\noutput f32 Command\nstate f32 Integral\n";

	//Two instances of the PID on a, wired to its own fields and each another element of them.
	private const string Loops = "calc Pid Pitch\n\tKp = 1.5\n\tSetpoint = Target[0]\n\tMeasurement = Angle[0]\n\tCommand = Out.Pitch\ncalc Pid Yaw\n\tKp = 2\n\tSetpoint = Target[1]\n\tMeasurement = Angle[1]\n\tCommand = Out.Yaw\n";

	//What a1's PID loops read.
	private const string Sensed = "calc Sense\noutput f32[2] Target\noutput f32[2] Angle\n";

	[TestMethod]
	public void ANodeInstancesOneCalcAsOftenAsItLikesEachWiredToItsOwnFields()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("calc Sense\n" + Loops, ("Pid.calc", Pid), ("Sense.calc", Sensed)));
		Node a = result.Model.Find("a1");
		CollectionAssert.AreEqual(new[] { "Sense", "Pitch", "Yaw", "A" }, a.Calcs.Select(i => i.Name).ToArray());
		CalcUse yaw = a.Calcs.Single(i => i.Name == "Yaw");
		Assert.AreEqual("Pid", yaw.Calc.Name);
		Assert.AreSame(yaw, a.Find("Out.Yaw").Calc);
		CollectionAssert.AreEqual(new[] { 1 }, yaw.Inputs[0].Indices.ToArray());
		Assert.AreEqual(2.0, (double)yaw.Params[0].Elements[0]);

		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "::T::Calc::Pid::State Pitch = {};\n\t\t::T::Calc::Pid::State Yaw = {};");
		StringAssert.Contains(calcs, "inline void RunYaw(State& state, [[maybe_unused]] const Inputs& in, Memory& memory, const Control::cycle_t& cycle)");
		StringAssert.Contains(calcs, "::T::Calc::Pid::Inputs inputs = { state.Target[1], state.Angle[1] };");
		StringAssert.Contains(calcs, "::T::Calc::Pid::Outputs outputs = { state.Out.Yaw };");
		StringAssert.Contains(calcs, "::T::Calc::Pid::Run<::T::Calc::Pid::Params{ 2.0f }>(inputs, outputs, memory.Yaw, cycle);");
		StringAssert.Contains(result.Files["t/calc/Pid.h"], "const float& Setpoint;");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "::T::A1::RunPitch(state, in, memory, cycle);\n\t\t\t::T::A1::RunYaw(state, in, memory, cycle);");
	}

	[TestMethod]
	public void ACalcsParamsAreItsInitsAndRunsTemplateArgumentAndEachSetIsInstancedOnce()
	{
		const string roll = "calc Pid Roll\n\tKp = 2\n\tSetpoint = Target[0]\n\tMeasurement = Angle[1]\n\tCommand = Out.Roll\n";
		GeneratorResult result = Harness.Clean(Harness.Model("calc Sense\n" + Loops + roll, ("Pid.calc", Pid + "init\n"), ("Sense.calc", Sensed)));
		string header = result.Files["t/calc/Pid.h"];
		StringAssert.Contains(header, "template <Params param>\n\t\tstatic void Init(const Inputs& in, const Outputs& out, State& self);");
		StringAssert.Contains(header, "template <Params param>\n\t\tstatic void Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle);");
		StringAssert.Contains(header, "@tparam param The values its instance set, constant where it compiles.");

		string instances = result.Files["t/calc/instances/Pid.h"];
		StringAssert.Contains(instances, "#include \"t/calc/Pid.h\"");
		StringAssert.Contains(instances, "template void ::T::Calc::Pid::Init<::T::Calc::Pid::Params{ 1.5f }>(const ::T::Calc::Pid::Inputs&, const ::T::Calc::Pid::Outputs&, ::T::Calc::Pid::State&);");
		StringAssert.Contains(instances, "template void ::T::Calc::Pid::Run<::T::Calc::Pid::Params{ 2.0f }>(const ::T::Calc::Pid::Inputs&, const ::T::Calc::Pid::Outputs&, ::T::Calc::Pid::State&, const Control::cycle_t&);");
		Assert.AreEqual(2, instances.Split("::Run<").Length - 1);
		Assert.AreEqual(2, instances.Split("::Init<").Length - 1);

		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "inline void InitRoll(State& state, [[maybe_unused]] const Inputs& in, Memory& memory)");
		StringAssert.Contains(calcs, "::T::Calc::Pid::Init<::T::Calc::Pid::Params{ 2.0f }>(inputs, outputs, memory.Roll);");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "::T::A1::InitPitch(state, in, memory);\n\t\t\t::T::A1::InitYaw(state, in, memory);\n\t\t\t::T::A1::InitRoll(state, in, memory);");

		Assert.IsFalse(result.Files.ContainsKey("t/calc/instances/Sense.h"));
		StringAssert.Contains(result.Files["t/calc/Sense.h"], "\t\tstatic void Run(");
		Harness.Fails("calc 'Pid' says init twice", Harness.Model("calc Sense\n" + Loops, ("Pid.calc", Pid + "init\ninit\n"), ("Sense.calc", Sensed)));
	}

	[TestMethod]
	public void AnInstanceWiresEachPortToAFieldOfItsTypeAndEachOutputToAWholeField()
	{
		(string, string)[] model(string loops) => Harness.Model("calc Sense\n" + loops, ("Pid.calc", Pid), ("Sense.calc", Sensed));
		Harness.Fails("a1's 'Out.Pitch' would be written by both calc Pitch and calc Yaw", model(Loops.Replace("Out.Yaw", "Out.Pitch")));
		Harness.Fails("calc 'Pid' has no port or param 'Setpiont' (did you mean 'Setpoint'?)", model(Loops.Replace("\tSetpoint = Target[0]", "\tSetpiont = Target[0]")));
		Harness.Fails("calc 'Pid' has no port or param 'Integral'", model(Loops.Replace("\tKp = 1.5\n", "\tKp = 1.5\n\tIntegral = Target\n")));
		Harness.Fails("output 'Command' writes a whole field, so it is wired to one by name, with no index", model(Loops.Replace("Command = Out.Pitch", "Command = Out.Pitch[0]")));
		Harness.Fails("input 'Setpoint' is wired to a field, such as Nav.Altitude, not given a value", model(Loops.Replace("Setpoint = Target[0]", "Setpoint = 3")));
		Harness.Fails("calc 'Yaw' reads 'Angle[2]', which is not an element of a1's f32[2] 'Angle'", model(Loops.Replace("Angle[1]", "Angle[2]")));
		Harness.Fails("calc 'Yaw' reads 'Angle' as a f32, but a1's is a f32[2]", model(Loops.Replace("Angle[1]", "Angle")));
		Harness.Fails("calc 'Yaw' reads 'Angel', which is not a field of a1 (did you mean 'Angle'?)", model(Loops.Replace("Angle[1]", "Angel[1]")));
		Harness.Fails("param 'Kp' takes a value, not a field", model(Loops.Replace("Kp = 2", "Kp = Angle[0]")));
		Harness.Fails("a1 has two calc instances named 'Pitch'", model(Loops.Replace("calc Pid Yaw", "calc Pid Pitch")));
		Harness.Fails("calc 'Pitch' reads 'Measurement', which is not a field of a1", model(Loops.Replace("\tMeasurement = Angle[0]\n", "")));
		Harness.Fails("'Kp' is not a node statement", Harness.Model("\tKp = 1\n"));
	}
}
