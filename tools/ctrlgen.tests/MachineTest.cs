using System.Linq;

namespace Ctrlgen.Tests;

//Orion's state machine checks, each reported where the machine says it, and the vocabularies the machine generates.
[TestClass]
public class MachineTest
{
	private const string Good = "machine M a\noutput i32 Gear\ntrigger go -> GO\ntrigger low -> LOW when Count <= 1 and M.Enabled.nav == true\nstate Start phase Fly\n\tGO -> Down\nstate Down phase Fly\n\tLOW -> Safe\n\tat 0 Gear = 1\nstate Safe\n\tat 2 Gear = 0\nphase Fly: A nav\n";

	[TestMethod]
	public void AMachineGeneratesItsEnumsAndFields()
	{
		GeneratorResult result = Harness.Clean(Harness.With("a.sm", Good));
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
		Harness.Fails("machine 'M' has no states", Harness.With("a.sm", "machine M a\n"));
		Harness.Fails("moves to 'Nowhere' on GO, which is not a state", Harness.With("a.sm", "machine M a\ntrigger go -> GO\nstate A\n\tGO -> Nowhere\n"));
		Harness.Fails("times out on DONE before the end of its event list", Harness.With("a.sm", "machine M a\noutput i32 X\nstate A\n\tDONE -> B\n\tat 1 timeout DONE\n\tat 2 X = 1\nstate B\n"));
		Harness.Fails("times out on DONE, which it does not act on", Harness.With("a.sm", "machine M a\nstate A\n\tat 1 timeout DONE\n"));
		Harness.Fails("command GO is raised in machine 'M' but no state acts on it", Harness.With("a.sm", "machine M a\ntrigger go -> GO\nstate A\n"));
		Harness.Fails("command GO is acted on in machine 'M' but no trigger or timeout raises it", Harness.With("a.sm", "machine M a\nstate A\n\tGO -> B\nstate B\n"));
		Harness.Fails("state 'B' is unreachable from 'A'", Harness.With("a.sm", "machine M a\nstate A\nstate B\n"));
	}

	[TestMethod]
	public void PhasesAreCheckedBothWays()
	{
		Harness.Fails("is in phase 'Fyl', which no phase line declares", Harness.With("a.sm", "machine M a\nstate A phase Fyl\nphase Fly: alt\n"));
		Harness.Fails("phase 'Fly' is declared but no state is in it", Harness.With("a.sm", "machine M a\nstate A\nphase Fly: alt\n"));
		Harness.Fails("phase enables 'B', which is no calc instance of a1 and which nothing reads (did you mean 'A'?)", Harness.With("a.sm", "machine M a\nstate A phase Fly\nphase Fly: B\n"));
		Harness.Clean(Harness.With("a.sm", "machine M a\nstate A phase Fly\nphase Fly:\n"));
	}

	[TestMethod]
	public void ATriggerReadsAScalarFieldAgainstALiteralOfItsType()
	{
		Harness.Fails("trigger 'go' reads 'Cuont', which is not a field of a1 (did you mean 'Count'?)", Harness.With("a.sm", "machine M a\ntrigger go -> GO when Cuont > 1\nstate A\n\tGO -> A\n"));
		Harness.Fails("'yes' is not a bool", Harness.Model("", "share N\n", ("a.sm", "machine M a\ntrigger go -> GO when b1.Seen == yes\nstate A\n\tGO -> A\n"), ("N.share", "share N -> a 100_000_000ns on S\n\tSeen\n")));
		Harness.Fails("a f32[3]; compare one value", Harness.Lone("output f32[3] V\n").Append(("a.sm", "machine M a\ntrigger go -> GO when V > 1\nstate A\n\tGO -> A\n")).ToArray());
	}

	[TestMethod]
	public void AnEventWritesAnOutputOfTheMachine()
	{
		Harness.Fails("writes 'Gaer', which is not an output of machine 'M'", Harness.With("a.sm", "machine M a\noutput i32 Gear\nstate A\n\tat 0 Gaer = 1\n"));
		Harness.Fails("output 'Tick' takes a name the machine uses for its own fields", Harness.With("a.sm", "machine M a\noutput u32 Tick\nstate A\n"));
	}

	[TestMethod]
	public void AnotherNodesMachineTypesAField()
	{
		GeneratorResult result = Harness.Clean(Harness.Model(("c.node", "node c 10Hz\ncalc S\n"), ("S.calc", "calc S\noutput a.M_State Shown\n"), ("a.sm", Good)));
		Assert.AreEqual("a.M_State", result.Model.Find("c1").Own.Single().Type.Schema);
	}
}
