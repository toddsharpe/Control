using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//A node's dispatch lists its calc instances and machines in the order each cycle runs them, so a machine runs wherever its node puts it, and an input reads with prev exactly what its dispatch runs later.
[TestClass]
public class DispatchTest
{
	//A machine that writes its state and phase flags each cycle.
	private const string Machine = "name: M\nstates: [{ name: S }]\n";

	//A calc reading M's state as given, input or prev, and writing a field named for it.
	private static (string, string) Reader(string name, bool prev = false) =>
		($"{name}_calc.yaml", $"name: {name}\ninputs: [{{ name: M.current_state, type: a.M_State{(prev ? ", prev: true" : "")} }}]\noutputs: [{{ name: {name}.Seen, type: bool }}]\n");

	[TestMethod]
	public void ANodeRunsItsStepsInItsDispatchsOrder()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ calc: Early }, { machine: M }, { calc: Late }]\n", ("M_sm.yaml", Machine), Reader("Early", true), Reader("Late")));
		Node a = result.Model.Find("a1");
		CollectionAssert.AreEqual(new[] { "Early", "M", "Late", "A" }, a.Dispatch.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/a1/Node.h"], "::t::a1::RunEarly(views, memory, cycle);\n\t\t\t::t::a1::M::Run(views.M_out, now);\n\t\t\t::t::a1::RunLate(views, memory, cycle);\n\t\t\t::t::a1::RunA(views, memory, cycle);");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"dispatch\": \\[\\s*\\{\\s*\"kind\": \"calc\",\\s*\"name\": \"Early\"\\s*\\},\\s*\\{\\s*\"kind\": \"machine\",\\s*\"name\": \"M\""));
	}

	[TestMethod]
	public void AnInputReadsWithPrevWhatItsDispatchRunsLater()
	{
		Harness.Fails("calc 'Early' reads 'M.current_state', which machine M writes later in a1's cycle; read it with prev", Harness.Model("dispatch: [{ calc: Early }, { machine: M }]\n", ("M_sm.yaml", Machine), Reader("Early")));
		Harness.Fails("calc 'Late' reads 'M.current_state' with prev, but on a1 it is written before Late runs", Harness.Model("dispatch: [{ machine: M }, { calc: Late }]\n", ("M_sm.yaml", Machine), Reader("Late", true)));
	}

	[TestMethod]
	public void AManifestsNodeAddsCalcInstancesAfterItsNodesDispatch()
	{
		(string, string)[] files =
		{
			("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    dispatch: [{ calc: Extra }]\n"),
			("a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch:\n  - calc: A\n  - machine: M\n"),
			("A_calc.yaml", "name: A\noutputs: [{ name: Count, type: u8 }]\n"),
			("Extra_calc.yaml", "name: Extra\noutputs: [{ name: More, type: u8 }]\n"),
			("M_sm.yaml", Machine)
		};
		GeneratorResult result = Harness.Clean(files);
		CollectionAssert.AreEqual(new[] { "A", "M", "Extra" }, result.Model.Find("a1").Dispatch.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void EachStepIsAMachineOrACalcInstanceAndTheNodeListsNothingElse()
	{
		Harness.Fails("a dispatch's step is a machine or a calc instance, so it names a machine alone, not with calc", Harness.Model("dispatch: [{ machine: M, calc: A }]\n", ("M_sm.yaml", Machine)));
		Harness.Fails("a dispatch's step is machine: <Machine> or calc: <Calc>, with the calc instance's name and bind", Harness.Model("dispatch: [{ name: Q }]\n"));
		Harness.Fails("'calcs' is not one of a node's properties: name, period, console, isolated, commands, tasks, telemetry, share_tx, share_rx, enums, dispatch", ("a_node.yaml", "name: a\nperiod: 100_000_000\ncalcs: [{ calc: A }]\n"), ("A_calc.yaml", "name: A\n"));
		Harness.Fails("'machines' is not one of a node's properties", Harness.Model("machines: [M]\n", ("M_sm.yaml", Machine)));
		Harness.Fails("'after' is not one of a machine's properties: name, trace, outputs, triggers, states, phases", Harness.Model(("M_sm.yaml", "name: M\nafter: true\nstates: [{ name: S }]\n")));
		Harness.Fails("a1 has two machines named 'M'", Harness.Model("dispatch: [{ machine: M }, { machine: M }]\n", ("M_sm.yaml", Machine)));
	}
}
