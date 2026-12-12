using System.Linq;

namespace Ctrlgen.Tests;

//Orion's state machine checks, each reported where the machine says it, and the vocabularies the machine generates.
[TestClass]
public class MachineTest
{
	private const string Good = "name: M\noutputs: [{ name: Gear, type: i32 }]\ntriggers:\n  - { name: go, command: GO }\n  - { name: low, command: LOW, when: [Count <= 1, M.enabled.nav == true] }\nstates:\n  - { name: Start, phase: Fly, transitions: { GO: Down } }\n  - { name: Down, phase: Fly, transitions: { LOW: Safe }, sequence: [{ time: 0, set: { Gear: 1 } }] }\n  - { name: Safe, sequence: [{ time: 20_000_000, set: { Gear: 0 } }] }\nphases: { Fly: [A, nav] }\n";

	//The base model with a running the machine given.
	private static (string, string)[] Running(string machine) => Harness.With("M_sm.yaml", "name: M\n" + machine);

	[TestMethod]
	public void AMachineGeneratesItsEnumsAndFields()
	{
		GeneratorResult result = Harness.Clean(Harness.With("M_sm.yaml", Good));
		Machine machine = result.Model.Machines.Single();
		CollectionAssert.AreEqual(new[] { "Start", "Down", "Safe" }, machine.States.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "NoCmd", "GO", "LOW" }, machine.Commands.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "None", "Fly" }, machine.Phases.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "A", "nav" }, machine.Blocks.Select(i => i.Block).ToArray());

		string[] names = result.Model.Find("a1").Inputs.Select(i => i.Name).ToArray();
		CollectionAssert.IsSubsetOf(new[] { "M.current_state", "M.previous_state", "M.state_entry_time", "M.current_phase", "M.enabled.A", "M.enabled.nav", "M.Gear", "M.tick", "M.pending" }, names);

		//A transition keeps the state it leaves; until one is taken it holds the initial state.
		Field previous = result.Model.Find("a1").Find("M.previous_state");
		Assert.AreEqual(machine.States, previous.Type.Enum);
		Assert.AreEqual(0, System.Convert.ToInt32(previous.Default.Elements[0]));
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "using Outputs = Control::Writes<Control::Types<::t::a::M_State, ::t::a::M_State, ");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::Moves<Control::Move<::t::a::M_Command::GO, ::t::a::M_State::Down>>");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::current_state>,\n\t\t\tControl::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::previous_state>,");
	}

	[TestMethod]
	public void AMachinesOutputsAreItsOwnAndACalcReadsOneByBindingAnInputToIt()
	{
		const string machine = "name: M\noutputs: [{ name: Gear, type: i32 }]\nstates: [{ name: S, sequence: [{ time: 0, set: { Gear: 1 } }] }]\n";
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch:\n  - machine: M\n  - calc: W\n    bind:\n      Lowered: M.Gear\n", ("M_sm.yaml", machine), ("W_calc.yaml", "name: W\ninputs: [{ name: Lowered, type: i32 }]\n")));
		Node a = result.Model.Find("a1");
		Assert.AreSame(a.Find("M.Gear"), a.Calcs.Single(i => i.Name == "W").Inputs.Single().Single().Field);
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::On<0u, Control::Set<5, 1>>");
		const string m = "Control::At<&::t::a1::Inputs::M, &::t::a1::Inputs::M_t::";
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], $"{m}Gear>,\n\t\t\tControl::At<&::t::a1::State::Baro, &::t::a1::State::Baro_t::Altitude_ctrl>,");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], $"{m}current_state>,\n\t\t\t{m}previous_state>,\n\t\t\t{m}pending>,\n\t\t\t{m}tick>,\n\t\t\t{m}state_entry_time>,\n\t\t\t{m}Gear_ctrl>,");

		Harness.Fails("machine M's outputs are its own fields, M.<output>, so its step binds nothing; a calc reads one by binding an input to it", Harness.Model("dispatch:\n  - machine: M\n    bind: { Gear: Lander.Gear }\n", ("M_sm.yaml", machine)));
	}

	[TestMethod]
	public void AStateMachineIsCheckedAsOrionChecksOne()
	{
		Harness.Fails("machine 'M' has no states", Running(""));
		Harness.Fails("moves to 'Nowhere' on GO, which is not a state", Running("triggers: [{ name: go, command: GO }]\nstates: [{ name: A, transitions: { GO: Nowhere } }]\n"));
		Harness.Fails("times out on DONE before the end of its sequence", Running("outputs: [{ name: X, type: i32 }]\nstates:\n  - { name: A, transitions: { DONE: B }, sequence: [{ time: 10_000_000, timeout: DONE }, { time: 20_000_000, set: { X: 1 } }] }\n  - { name: B }\n"));
		Harness.Fails("times out on DONE, which it does not act on", Running("states: [{ name: A, sequence: [{ time: 10_000_000, timeout: DONE }] }]\n"));
		Harness.Fails("command GO is raised in machine 'M' but no state acts on it", Running("triggers: [{ name: go, command: GO }]\nstates: [{ name: A }]\n"));
		Harness.Fails("command GO is acted on in machine 'M' but no trigger or timeout raises it", Running("states: [{ name: A, transitions: { GO: B } }, { name: B }]\n"));
		Harness.Fails("state 'B' is unreachable from 'A'", Running("states: [{ name: A }, { name: B }]\n"));
	}

	[TestMethod]
	public void PhasesAreCheckedBothWays()
	{
		Harness.Fails("is in phase 'Fyl', which the machine's phases do not declare", Running("states: [{ name: A, phase: Fyl }]\nphases: { Fly: [alt] }\n"));
		Harness.Fails("phase 'Fly' is declared but no state is in it", Running("states: [{ name: A }]\nphases: { Fly: [alt] }\n"));
		Harness.Fails("phase enables 'B', which is no calc instance of a1 and which nothing reads (did you mean 'A'?)", Running("states: [{ name: A, phase: Fly }]\nphases: { Fly: [B] }\n"));
		Harness.Clean(Running("states: [{ name: A, phase: Fly }]\nphases: { Fly: [] }\n"));
	}

	[TestMethod]
	public void ATriggerReadsAScalarFieldAgainstALiteralOfItsType()
	{
		Harness.Fails("trigger 'go' reads 'Cuont', which is not a field of a1 (did you mean 'Count'?)", Running("triggers: [{ name: go, command: GO, when: [Cuont > 1] }]\nstates: [{ name: A, transitions: { GO: A } }]\n"));
		Harness.Fails("'yes' is not a bool", Harness.Model("dispatch: [{ share_rx: { node: b1, share: b_to_a } }]\n", "dispatch: [{ share_tx: { node: a1, share: b_to_a } }]\n", ("M_sm.yaml", "name: M\ntriggers: [{ name: go, command: GO, when: [b1.Seen == yes] }]\nstates: [{ name: A, transitions: { GO: A } }]\n"), Harness.Share("b_to_a", "100_000_000", "{ name: Seen, type: bool }")));
		Harness.Fails("a f32[3]; compare one value", Harness.Lone("outputs: [{ name: V, type: \"f32[3]\" }]\n").Append(("M_sm.yaml", "name: M\ntriggers: [{ name: go, command: GO, when: [V > 1] }]\nstates: [{ name: A, transitions: { GO: A } }]\n")).ToArray());
	}

	[TestMethod]
	public void ATriggersNameOnlyLabelsItSoAKeywordWillDo()
	{
		Machine machine = Harness.Clean(Running("triggers: [{ name: auto, command: AUTO }]\nstates: [{ name: A, transitions: { AUTO: A } }]\n")).Model.Machines.Single();
		Assert.AreEqual("auto", machine.Triggers.Single().Name);
		Harness.Fails("trigger name '1go' is not an identifier", Running("triggers: [{ name: 1go, command: GO }]\nstates: [{ name: A, transitions: { GO: A } }]\n"));
		Harness.Fails("command name 'auto' is a C++ keyword", Running("triggers: [{ name: go, command: auto }]\nstates: [{ name: A, transitions: { auto: A } }]\n"));
		Harness.Fails("state name 'auto' is a C++ keyword", Running("triggers: [{ name: go, command: GO }]\nstates: [{ name: auto, transitions: { GO: auto } }]\n"));
	}

	[TestMethod]
	public void ASequenceSetsAnOutputOfTheMachine()
	{
		Harness.Fails("writes 'Gaer', which is not an output of machine 'M'", Running("outputs: [{ name: Gear, type: i32 }]\nstates: [{ name: A, sequence: [{ time: 0, set: { Gaer: 1 } }] }]\n"));
		Harness.Fails("output 'tick' takes a name the machine uses for its own fields", Running("outputs: [{ name: tick, type: u32 }]\nstates: [{ name: A }]\n"));
		Harness.Fails("output 'previous_state' takes a name the machine uses for its own fields", Running("outputs: [{ name: previous_state, type: u32 }]\nstates: [{ name: A }]\n"));
	}

	[TestMethod]
	public void AMachineInANodesFolderIsThatNodesAlone()
	{
		//Two nodes each keep a machine of one name in their own folders, each with its own states and enums.
		const string other = "name: M\ntriggers:\n  - { name: go, command: GO }\nstates:\n  - { name: Wait, transitions: { GO: Run } }\n  - { name: Run }\n";
		const string lists = "dispatch: [{ machine: M }]\n";
		GeneratorResult result = Harness.Clean(Harness.Model(lists, lists, ("nodes/a/sm/M_sm.yaml", Good), ("nodes/b/sm/M_sm.yaml", other)));
		CollectionAssert.AreEqual(new[] { "Start", "Down", "Safe" }, result.Model.Find("a1").Machines.Single().States.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "Wait", "Run" }, result.Model.Find("b1").Machines.Single().States.Members.ToArray());
		Assert.AreEqual("a.M_State", result.Model.Find("a1").Machines.Single().CurrentState.Type.Schema);
		Assert.AreEqual("b.M_State", result.Model.Find("b1").Machines.Single().CurrentState.Type.Schema);

		//One at the top is every node's that keeps none of its own, and a node's own comes first.
		result = Harness.Clean(Harness.Model(lists, lists, ("nodes/a/sm/M_sm.yaml", Good), ("M_sm.yaml", other)));
		CollectionAssert.AreEqual(new[] { "Start", "Down", "Safe" }, result.Model.Find("a1").Machines.Single().States.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "Wait", "Run" }, result.Model.Find("b1").Machines.Single().States.Members.ToArray());

		//Another node's folder is never looked in, so its machine is no one else's.
		Harness.Fails("machine 'M' would be nodes/a/sm/M_sm.yaml or sm/M_sm.yaml or imports/M_sm.yaml, and there is none of them", Harness.Model(lists, lists, ("nodes/b/sm/M_sm.yaml", other)));
	}

	[TestMethod]
	public void AnotherNodesMachineTypesAField()
	{
		GeneratorResult result = Harness.Clean(Harness.Model(("c_node.yaml", "name: c\nperiod: 100_000_000\ndispatch: [{ calc: S }]\n"), ("S_calc.yaml", "name: S\noutputs: [{ name: Shown, type: a.M_State }]\n"), ("M_sm.yaml", Good)));
		Assert.AreEqual("a.M_State", result.Model.Find("c1").Own.Single().Type.Schema);
	}
}
