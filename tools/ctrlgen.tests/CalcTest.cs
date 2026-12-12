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
		Harness.Fails("a1's 'Count' would be written by both calc C and calc A", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\noutputs: [{ name: Count, type: u8 }]\n")));
		Harness.Fails("'fields' is not one of a node's properties", ("a_node.yaml", "name: a\nperiod: 100_000_000\nfields: [X]\n"));
		Harness.Fails("fc1 has two fields named 'Cmd.Go'", ("fc_node.yaml", "name: fc\nperiod: 100_000_000\ncommands: fc\ndispatch: [{ calc: W }]\n"), ("W_calc.yaml", "name: W\noutputs: [{ name: Cmd.Go, type: bool }]\n"), ("net_svc.yaml", Harness.Services), ("fc_cmd.yaml", "name: fc\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n"));
	}

	[TestMethod]
	public void AnInputNamesAFieldOfItsTypeSoARenameFailsWhereItIsRead()
	{
		Harness.Fails("calc 'C' reads 'Cuont', which is not a field of a1 (did you mean 'Count'?)", After(("C_calc.yaml", "name: C\ninputs: [{ name: Cuont, type: u8 }]\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Fails("calc 'C' reads 'Count' as a u16, but a1's is a u8", After(("C_calc.yaml", "name: C\ninputs: [{ name: Count, type: u16 }]\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Fails("calc 'C' reads its own output 'X', which out already holds", After(("C_calc.yaml", "name: C\noutputs: [{ name: X, type: u8 }]\ninputs: [{ name: X, type: u8 }]\n")));
	}

	//The base model with calc C instanced on a after a1's own calc, and more files.
	private static (string, string)[] After(params (string, string)[] files) =>
		Harness.Model(files).Select(i => i.Item1 == "a_node.yaml" ? (i.Item1, i.Item2.Replace("dispatch: [{ calc: A }]", "dispatch: [{ calc: A }, { calc: C }]")) : i).ToArray();

	[TestMethod]
	public void PrevMarksExactlyTheFieldsWrittenLaterInTheCycle()
	{
		Harness.Fails("calc 'C' reads 'Count', which calc A writes later in a1's cycle; read it with prev", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: Count, type: u8 }]\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Clean(Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: Count, type: u8, prev: true }]\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Fails("calc 'C' reads 'Count' with prev, but on a1 it is written before C runs", After(("C_calc.yaml", "name: C\ninputs: [{ name: Count, type: u8, prev: true }]\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Fails("calc 'C' reads 'Cmd.Go' with prev, but on a1 it is written before C runs", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: Cmd.Go, type: bool, prev: true }]\noutputs: [{ name: X, type: bool }]\n"), ("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n")));
		Harness.Fails("calc 'C' reads 'M.current_state', which machine M writes later in a1's cycle", Harness.Model("dispatch: [{ calc: C }, { machine: M }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: M.current_state, type: a.M_State }]\noutputs: [{ name: X, type: bool }]\n"), ("M_sm.yaml", "name: M\nstates: [{ name: S }]\n")));
		Harness.Clean(Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: M.current_state, type: a.M_State }]\noutputs: [{ name: X, type: bool }]\n"), ("M_sm.yaml", "name: M\nstates: [{ name: S }]\n")));
	}

	[TestMethod]
	public void ACalcIsDefinedOnceAndInstancedByTheNodesThatRunIt()
	{
		Harness.Fails("calc 'Q' would be nodes/a/calc/Q_calc.yaml or calc/Q_calc.yaml or imports/Q_calc.yaml, and there is none of them", Harness.Model("dispatch: [{ calc: Q }]\n"));
		Harness.Fails("'A' is not its file's name; D_calc.yaml defines D, since a file is found by the name it defines", Harness.Model("dispatch: [{ calc: D }]\n", ("D_calc.yaml", "name: A\noutputs: [{ name: X, type: bool }]\n")));
		Harness.Fails("a1 has two calc instances named 'A', the first at node/a_node.yaml:3; give this one a name of its own", Harness.Model("dispatch: [{ calc: A }]\n"));
		Harness.Fails("calc 'Run' takes a name its own header declares inside it", Harness.Model("dispatch: [{ calc: Run }]\n", ("Run_calc.yaml", "name: Run\n")));
		Harness.Fails("'take' is not one of a calc's properties: name, params, inputs, outputs, state, imports", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ntake: [{ name: Count, type: u8 }]\n")));
		Harness.Fails("'Count' is read from the field another writer owns, so an input takes no default", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: Count, type: u8, default: 1 }]\n")));
	}

	[TestMethod]
	public void AParamIsAValueEachInstanceSetsUnlessItHasADefault()
	{
		const string calc = "name: C\nparams:\n  - { name: Gain, type: f32 }\n  - { name: Lane, type: u8, default: 2 }\noutputs: [{ name: Level, type: f32, default: Gain }]\n";
		static string Bound(string bind) => $"dispatch:\n  - calc: C\n    bind: {{ {bind} }}\n";
		Harness.Fails("a1's C leaves C's param 'Gain' unset, and it has no default", Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", calc)));
		Harness.Fails("calc 'C' has no port or param 'Gian' (did you mean 'Gain'?)", Harness.Model(Bound("Gian: 1"), ("C_calc.yaml", calc)));
		Harness.Fails("256 does not fit a u8", Harness.Model(Bound("Gain: 1, Lane: 256"), ("C_calc.yaml", calc)));
		Harness.Fails("param 'Gain' is a f32[2], so its list needs 2 values, not 3", Harness.Model(Bound("Gain: [1, 2, 3]"), ("C_calc.yaml", "name: C\nparams: [{ name: Gain, type: \"f32[2]\" }]\n")));
		Harness.Fails("output 'Level' is a u8 but starts at param 'Gain', a f32", Harness.Model(Bound("Gain: 1"), ("C_calc.yaml", "name: C\nparams: [{ name: Gain, type: f32 }]\noutputs: [{ name: Level, type: u8, default: Gain }]\n")));

		GeneratorResult result = Harness.Clean(Harness.Model(Bound("Gain: 1.5"), Bound("Gain: -2"), ("C_calc.yaml", calc)));
		Assert.AreEqual(1.5, (double)result.Model.Find("a1").Find("Level").Default.Elements[0]);
		Assert.AreEqual(-2.0, (double)result.Model.Find("b1").Find("Level").Default.Elements[0]);
		CalcUse use = result.Model.Find("a1").Calcs.Single(i => i.Calc.Name == "C");
		Assert.AreEqual(new BigInteger(2), use.Params[1].Elements[0]);
	}

	[TestMethod]
	public void ACalcTwoNodesInstanceIsEachOnesOwnWithOneHeader()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ calc: C }]\n", "dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: rx.rejected, type: u32 }]\noutputs: [{ name: Level, type: u32 }]\nstate: [{ name: Last, type: u32 }]\n")));
		Calc calc = result.Model.Calcs.Single(i => i.Name == "C");
		CollectionAssert.AreEqual(new[] { "a1", "b1" }, calc.Uses.Select(i => i.Node.Name).ToArray());
		Assert.AreSame(calc.Uses[1], result.Model.Find("b1").Find("Level").Step);
		Assert.AreEqual(1, result.Files.Keys.Count(i => i.StartsWith("t/calc/C")));
		StringAssert.Contains(result.Files["t/b1/Node.h"], "Control::Step<::t::Calc::C, &::t::b1::Views::C_in, &::t::b1::Views::C_out, &::t::b1::Memory::C>");
	}

	[TestMethod]
	public void APhaseGatesTheCalcsItNamesAndAnyOtherNameIsAFlagSomethingReads()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\ninputs: [{ name: M.enabled.slow, type: bool }]\noutputs: [{ name: X, type: bool }]\n"), ("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [A, slow] }\n")));
		Node a = result.Model.Find("a1");
		CalcUse gated = a.Calcs.Single(i => i.Calc.Name == "A");
		Assert.AreEqual("M", gated.Gate.Name);
		Assert.AreEqual("M.enabled.A", gated.Flag.Name);
		Assert.IsNull(a.Calcs.Single(i => i.Calc.Name == "C").Gate);

		Harness.Fails("phase enables 'Aa', which is no calc instance of a1 and which nothing reads (did you mean 'A'?)", Harness.With("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [Aa] }\n"));
		Harness.Clean(Harness.Model("dispatch: [{ calc: C, name: Fast }]\n", ("C_calc.yaml", "name: C\noutputs: [{ name: X, type: bool }]\n"), ("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [Fast] }\n")));
		Harness.Fails("calc 'A' is gated by both machine M and machine N", Harness.Model("dispatch: [{ machine: N }]\n", ("M_sm.yaml", "name: M\nstates: [{ name: S, phase: P }]\nphases: { P: [A] }\n"), ("N_sm.yaml", "name: N\nstates: [{ name: S, phase: P }]\nphases: { P: [A] }\n")));
	}

	//A PID recipe, its ports named for itself.
	private const string Pid = "name: Pid\nparams: [{ name: Kp, type: f32 }]\ninputs:\n  - { name: Setpoint, type: f32 }\n  - { name: Measurement, type: f32 }\noutputs: [{ name: Command, type: f32 }]\nstate: [{ name: Integral, type: f32 }]\n";

	//Two instances of the PID on a, wired to its own fields and each another element of them, as items of a's calcs.
	private const string Loops = "  - calc: Pid\n    name: Pitch\n    bind:\n      Kp: 1.5\n      Setpoint: Target[0]\n      Measurement: Angle[0]\n      Command: Out.Pitch\n  - calc: Pid\n    name: Yaw\n    bind:\n      Kp: 2\n      Setpoint: Target[1]\n      Measurement: Angle[1]\n      Command: Out.Yaw\n";

	//What a1's PID loops read.
	private const string Sensed = "name: Sense\noutputs:\n  - { name: Target, type: \"f32[2]\" }\n  - { name: Angle, type: \"f32[2]\" }\n";

	//The base model with a sensing, then running the loops given, then its own calc, with the PID given.
	private static (string, string)[] Flying(string loops, string pid = Pid) => Harness.Model("dispatch:\n  - calc: Sense\n" + loops, ("Pid_calc.yaml", pid), ("Sense_calc.yaml", Sensed));

	[TestMethod]
	public void ANodeInstancesOneCalcAsOftenAsItLikesEachWiredToItsOwnFields()
	{
		GeneratorResult result = Harness.Clean(Flying(Loops));
		Node a = result.Model.Find("a1");
		CollectionAssert.AreEqual(new[] { "Sense", "Pitch", "Yaw", "A" }, a.Calcs.Select(i => i.Name).ToArray());
		CalcUse yaw = a.Calcs.Single(i => i.Name == "Yaw");
		Assert.AreEqual("Pid", yaw.Calc.Name);
		Assert.AreSame(yaw, a.Find("Out.Yaw").Step);
		CollectionAssert.AreEqual(new[] { 1 }, yaw.Inputs[0][0].Indices.ToArray());
		Assert.AreEqual(2.0, (double)yaw.Params[0].Elements[0]);

		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "::t::Calc::Pid::State Pitch = {};\n\t\t::t::Calc::Pid::State Yaw = {};");
		StringAssert.Contains(calcs, "::t::Calc::Pid::Inputs Yaw_in;\n\t\t::t::Calc::Pid::Outputs Yaw_out;");
		StringAssert.Contains(calcs, "Control::At<&::t::a1::State::Target, 1>,\n\t\t\tControl::At<&::t::a1::State::Angle, 1>,\n\t\t\tControl::At<&::t::a1::State::Out, &::t::a1::State::Out_t::Yaw_ctrl>,");
		StringAssert.Contains(result.Files["t/calc/Pid.h"], "const float& Setpoint;");
		const string pitch = "Control::Step<Control::With<::t::Calc::Pid, ::t::Calc::Pid::Params{ 1.5f }>, &::t::a1::Views::Pitch_in, &::t::a1::Views::Pitch_out, &::t::a1::Memory::Pitch>";
		const string yaw_step = "Control::Step<Control::With<::t::Calc::Pid, ::t::Calc::Pid::Params{ 2.0f }>, &::t::a1::Views::Yaw_in, &::t::a1::Views::Yaw_out, &::t::a1::Memory::Yaw>";
		StringAssert.Contains(result.Files["t/a1/Node.h"], $"{pitch},\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::Pitch_override>,\n\t\t\t{yaw_step},");
	}

	[TestMethod]
	public void ACalcsParamsAreItsInitsAndRunsTemplateArgumentAndEachSetIsInstancedOnce()
	{
		const string roll = "  - calc: Pid\n    name: Roll\n    bind:\n      Kp: 2\n      Setpoint: Target[0]\n      Measurement: Angle[1]\n      Command: Out.Roll\n";
		GeneratorResult result = Harness.Clean(Flying(Loops + roll, Pid));
		string header = result.Files["t/calc/Pid.h"];
		StringAssert.Contains(header, "template <Params param>\n\t\tstatic void Init(const Inputs& in, const Outputs& out, State& self);");
		StringAssert.Contains(header, "template <Params param>\n\t\tstatic void Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle);");
		StringAssert.Contains(header, "@tparam param The values its instance set, constant where it compiles.");

		string instances = result.Files["t/calc/instances/Pid.h"];
		StringAssert.Contains(instances, "#include \"t/calc/Pid.h\"");
		StringAssert.Contains(instances, "template void ::t::Calc::Pid::Init<::t::Calc::Pid::Params{ 1.5f }>(const ::t::Calc::Pid::Inputs&, const ::t::Calc::Pid::Outputs&, ::t::Calc::Pid::State&);");
		StringAssert.Contains(instances, "template void ::t::Calc::Pid::Run<::t::Calc::Pid::Params{ 2.0f }>(const ::t::Calc::Pid::Inputs&, const ::t::Calc::Pid::Outputs&, ::t::Calc::Pid::State&, const Control::cycle_t&);");
		Assert.AreEqual(2, instances.Split("::Run<").Length - 1);
		Assert.AreEqual(2, instances.Split("::Init<").Length - 1);

		//The node's init and its run name the same step, so an instance starts with the params it runs with.
		string node = result.Files["t/a1/Node.h"];
		const string roll_step = "Control::Step<Control::With<::t::Calc::Pid, ::t::Calc::Pid::Params{ 2.0f }>, &::t::a1::Views::Roll_in, &::t::a1::Views::Roll_out, &::t::a1::Memory::Roll>";
		Assert.AreEqual(2, node.Split(roll_step).Length - 1);
		StringAssert.Contains(node[node.IndexOf("using init_t")..node.IndexOf("using run_t")], $"&::t::a1::Memory::Pitch>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::Pitch_override>,\n\t\t\tControl::Step<Control::With<::t::Calc::Pid, ::t::Calc::Pid::Params{{ 2.0f }}>, &::t::a1::Views::Yaw_in, &::t::a1::Views::Yaw_out, &::t::a1::Memory::Yaw>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::Yaw_override>,\n\t\t\t{roll_step},");

		Assert.IsFalse(result.Files.ContainsKey("t/calc/instances/Sense.h"));
		StringAssert.Contains(result.Files["t/calc/Sense.h"], "\t\tstatic void Run(");
	}

	[TestMethod]
	public void EveryCalcHasAnInitWhichEachInstanceRunsBeforeItsFirstCycle()
	{
		GeneratorResult result = Harness.Clean(Harness.Model());
		StringAssert.Contains(result.Files["t/calc/A.h"], "\t\tstatic void Init(const Outputs& out);");
		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node[node.IndexOf("using init_t")..node.IndexOf("using run_t")], "Control::Step<::t::Calc::A, &::t::a1::Views::A_out>");
		Harness.Fails("'init' is not one of a calc's properties: name, params, inputs, outputs, state, imports", Harness.Model(("A_calc.yaml", "name: A\ninit: true\noutputs: [{ name: Count, type: u8 }]\n")));
	}

	[TestMethod]
	public void AnInputTakesAConstantInPlaceOfAField()
	{
		//Count is a constant and a field of a1's, so a lone Count wires the field.
		(string, string)[] Bound(string pitch, string yaw = "Target[1]") => Flying(Loops.Replace("Setpoint: Target[0]", "Setpoint: " + pitch).Replace("Setpoint: Target[1]", "Setpoint: " + yaw)).Append(("k_const.yaml", "constants:\n  Top: 4\n  Count: 1\n")).ToArray();
		GeneratorResult result = Harness.Clean(Bound("3", "Top / 2"));
		Wire pitch = result.Model.Find("a1").Calcs.Single(i => i.Name == "Pitch").Inputs[0].Single();
		Assert.IsNull(pitch.Field);
		Assert.AreEqual(3.0, System.Convert.ToDouble(pitch.Constant.Elements[0]));
		string calcs = result.Files["t/a1/Calcs.h"];
		StringAssert.Contains(calcs, "bound once rather than each cycle, and the constants an input bound to a value reads.");
		StringAssert.Contains(calcs, "static constexpr float value_Pitch_Setpoint = 3.0f;\n\t\tstatic constexpr float value_Yaw_Setpoint = 2.0f;");
		StringAssert.Contains(calcs, "Control::Fixed<&::t::a1::Views::value_Pitch_Setpoint>,\n\t\t\tControl::At<&::t::a1::State::Angle, 0>,");

		Harness.Fails("input 'Setpoint': 'true' is not a finite f32", Bound("true"));
		Harness.Fails("calc 'Pitch' reads 'Count' as a f32, but a1's is a u8", Bound("Count"));
		Harness.Fails("calc 'Pitch' reads 'Nope', which is not a field of a1", Bound("Nope"));
		Harness.Fails("input 'Setpoint' takes one field or value; only a list input takes a list of fields", Bound("[\"Target[0]\", \"Angle[0]\"]"));

		//An enum member, and a list of values for an array.
		const string reader = "inputs:\n  - { name: Level, type: Band }\n  - { name: Gains, type: \"f32[2]\" }\noutputs: [{ name: X, type: f32 }]\n";
		string w = Harness.Clean(Harness.Lone(reader, bind: "Level: High\nGains: [1, 2.5]\nX: X\n").Append(("Band_enum.yaml", "name: Band\nmembers: [Low, High]\n")).ToArray()).Files["t/a1/Calcs.h"];
		StringAssert.Contains(w, "static constexpr ::t::Band value_W_Level = ::t::Band::High;\n\t\tstatic constexpr float value_W_Gains[2] = { 1.0f, 2.5f };");
		StringAssert.Contains(w, "Control::Fixed<&::t::a1::Views::value_W_Level>,\n\t\t\tControl::Fixed<&::t::a1::Views::value_W_Gains>,");
	}

	[TestMethod]
	public void AnInstanceWiresEachPortToAFieldOfItsTypeAndEachOutputToAWholeField()
	{
		Harness.Fails("a1's 'Out.Pitch' would be written by both calc Pitch and calc Yaw", Flying(Loops.Replace("Out.Yaw", "Out.Pitch")));
		Harness.Fails("calc 'Pid' has no port or param 'Setpiont' (did you mean 'Setpoint'?)", Flying(Loops.Replace("Setpoint: Target[0]", "Setpiont: Target[0]")));
		Harness.Fails("calc 'Pid' has no port or param 'Integral'", Flying(Loops.Replace("Kp: 1.5\n", "Kp: 1.5\n      Integral: Target\n")));
		Harness.Fails("output 'Command' writes a whole field, so it is wired to one by name, with no index", Flying(Loops.Replace("Command: Out.Pitch", "Command: Out.Pitch[0]")));
		Harness.Fails("calc 'Yaw' reads 'Angle[2]', which is not an element of a1's f32[2] 'Angle'", Flying(Loops.Replace("Angle[1]", "Angle[2]")));
		Harness.Fails("calc 'Yaw' reads 'Angle' as a f32, but a1's is a f32[2]", Flying(Loops.Replace("Angle[1]", "Angle")));
		Harness.Fails("calc 'Yaw' reads 'Angel', which is not a field of a1 (did you mean 'Angle'?)", Flying(Loops.Replace("Angle[1]", "Angel[1]")));
		Harness.Fails("param 'Kp' takes a value, not a field", Flying(Loops.Replace("Kp: 2", "Kp: Angle[0]")));
		Harness.Fails("a1 has two calc instances named 'Pitch'", Flying(Loops.Replace("name: Yaw", "name: Pitch")));
		Harness.Fails("calc 'Pitch' reads 'Measurement', which is not a field of a1", Flying(Loops.Replace("      Measurement: Angle[0]\n", "")));
		Harness.Fails("'Kp' is not one of a node's properties", Harness.Model("Kp: 1\n"));
	}
}
