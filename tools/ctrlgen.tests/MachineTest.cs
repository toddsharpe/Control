using System.Linq;

namespace Ctrlgen.Tests;

//Orion's state machine checks, each reported where the machine says it, and the vocabularies the machine generates.
[TestClass]
public class MachineTest
{
	private const string Good = "name: M\noutputs: [{ name: Gear, type: i32 }]\ntriggers:\n  - { name: go, command: GO }\n  - { name: low, command: LOW, when: [Count <= 1, M.Enabled.nav == true] }\nstates:\n  - { name: Start, phase: Fly, transitions: { GO: Down } }\n  - { name: Down, phase: Fly, transitions: { LOW: Safe }, sequence: [{ time: 0, set: { Gear: 1 } }] }\n  - { name: Safe, sequence: [{ time: 2, set: { Gear: 0 } }] }\nphases: { Fly: [A, nav] }\n";

	//The base model with a running the machine given.
	private static (string, string)[] Running(string machine) => Harness.With("a_sm.yaml", "name: M\n" + machine);

	[TestMethod]
	public void AMachineGeneratesItsEnumsAndFields()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a_sm.yaml", Good));
		Machine machine = result.Model.Machines.Single();
		CollectionAssert.AreEqual(new[] { "Start", "Down", "Safe" }, machine.States.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "NoCmd", "GO", "LOW" }, machine.Commands.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "None", "Fly" }, machine.Phases.Members.ToArray());
		CollectionAssert.AreEqual(new[] { "A", "nav" }, machine.Blocks.Select(i => i.Block).ToArray());

		string[] names = result.Model.Find("a1").Inputs.Select(i => i.Name).ToArray();
		CollectionAssert.IsSubsetOf(new[] { "M.CurrentState", "M.StateEntryTime", "M.CurrentPhase", "M.Enabled.A", "M.Enabled.nav", "M.Gear", "M.Tick", "M.Pending" }, names);
	}

	[TestMethod]
	public void AStateMachineIsCheckedAsOrionChecksOne()
	{
		Harness.Fails("machine 'M' has no states", Running(""));
		Harness.Fails("moves to 'Nowhere' on GO, which is not a state", Running("triggers: [{ name: go, command: GO }]\nstates: [{ name: A, transitions: { GO: Nowhere } }]\n"));
		Harness.Fails("times out on DONE before the end of its sequence", Running("outputs: [{ name: X, type: i32 }]\nstates:\n  - { name: A, transitions: { DONE: B }, sequence: [{ time: 1, timeout: DONE }, { time: 2, set: { X: 1 } }] }\n  - { name: B }\n"));
		Harness.Fails("times out on DONE, which it does not act on", Running("states: [{ name: A, sequence: [{ time: 1, timeout: DONE }] }]\n"));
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
		Harness.Fails("'yes' is not a bool", Harness.Model("share_rx: [b_to_a]\n", "share_tx: [b_to_a]\n", ("a_sm.yaml", "name: M\ntriggers: [{ name: go, command: GO, when: [b1.Seen == yes] }]\nstates: [{ name: A, transitions: { GO: A } }]\n"), Harness.Share("b_to_a", "100_000_000ns", "{ name: Seen, type: bool }")));
		Harness.Fails("a f32[3]; compare one value", Harness.Lone("outputs: [{ name: V, type: \"f32[3]\" }]\n").Append(("a_sm.yaml", "name: M\ntriggers: [{ name: go, command: GO, when: [V > 1] }]\nstates: [{ name: A, transitions: { GO: A } }]\n")).ToArray());
	}

	[TestMethod]
	public void ASequenceSetsAnOutputOfTheMachine()
	{
		Harness.Fails("writes 'Gaer', which is not an output of machine 'M'", Running("outputs: [{ name: Gear, type: i32 }]\nstates: [{ name: A, sequence: [{ time: 0, set: { Gaer: 1 } }] }]\n"));
		Harness.Fails("output 'Tick' takes a name the machine uses for its own fields", Running("outputs: [{ name: Tick, type: u32 }]\nstates: [{ name: A }]\n"));
	}

	[TestMethod]
	public void AnotherNodesMachineTypesAField()
	{
		GeneratorResult result = Harness.Clean(Harness.Model(("c_node.yaml", "name: c\nrate: 10Hz\ncalcs: [{ calc: S }]\n"), ("S_calc.yaml", "name: S\noutputs: [{ name: Shown, type: a.M_State }]\n"), ("a_sm.yaml", Good)));
		Assert.AreEqual("a.M_State", result.Model.Find("c1").Own.Single().Type.Schema);
	}
}
