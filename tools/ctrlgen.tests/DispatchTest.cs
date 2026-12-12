using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//A node's dispatch lists its calc instances, machines, telemetry and shares in the order each cycle runs them, so a machine runs wherever its node puts it, a message is taken or sent where its step stands, and an input reads with prev exactly what its dispatch runs later.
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
		string[] steps =
		{
			"Control::Step<::t::Calc::Early, &::t::a1::Views::Early_in, &::t::a1::Views::Early_out>",
			"Control::Step<Control::Override, &::t::a1::Views::Early_override>",
			"Control::Step<Control::Machine<::t::a1::M>, &::t::a1::Views::M_out>",
			"Control::Step<::t::Calc::Late, &::t::a1::Views::Late_in, &::t::a1::Views::Late_out>",
			"Control::Step<Control::Override, &::t::a1::Views::Late_override>",
			"Control::Step<::t::Calc::A, &::t::a1::Views::A_out>",
			"Control::Step<Control::Override, &::t::a1::Views::A_override>"
		};
		StringAssert.Contains(result.Files["t/a1/Node.h"], "using run_t = Control::Steps<\n\t\t\t" + string.Join(",\n\t\t\t", steps) + "\n\t\t>;");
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
			("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    name: a1\n    dispatch: [{ calc: Extra }]\n"),
			("a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch:\n  - calc: A\n  - machine: M\n"),
			("A_calc.yaml", "name: A\noutputs: [{ name: Count, type: u8 }]\n"),
			("Extra_calc.yaml", "name: Extra\noutputs: [{ name: More, type: u8 }]\n"),
			("M_sm.yaml", Machine)
		};
		GeneratorResult result = Harness.Clean(files);
		CollectionAssert.AreEqual(new[] { "A", "M", "Extra" }, result.Model.Find("a1").Dispatch.Select(i => i.Name).ToArray());
	}

	//A share from a to b carrying a's Count, sent and taken where the given dispatches list it, with any more files, the last given winning.
	private static (string, string)[] Sharing(string a, string b, params (string, string)[] more) =>
		Harness.Model(new[] { ("a_node.yaml", $"name: a\nperiod: 10_000_000\ndispatch: [{a}]\n"), ("b_node.yaml", $"name: b\nperiod: 20_000_000\ndispatch: [{b}]\n"), Harness.Share("a_to_b", "20_000_000", "{ name: Count, type: u8 }") }.Concat(more).ToArray());

	private const string Tx = "{ share_tx: { node: b1, share: a_to_b } }";
	private const string Rx = "{ share_rx: { node: a1, share: a_to_b } }";

	[TestMethod]
	public void AMessageIsTakenAndSentWhereItsStepStands()
	{
		GeneratorResult result = Harness.Clean(Sharing($"{{ calc: A }}, {Tx}", $"{Rx}, {{ calc: Copied }}", ("Copied_calc.yaml", "name: Copied\ninputs: [{ name: a1.Count, type: u8 }]\noutputs: [{ name: Copy, type: u8 }]\n")));
		Node a = result.Model.Find("a1"), b = result.Model.Find("b1");
		CollectionAssert.AreEqual(new[] { "A", "a_to_b" }, a.Dispatch.Select(i => i.Name).ToArray());
		Assert.IsTrue(a.Dispatch.Last() is MessageStep { Sends: true });
		Assert.IsTrue(b.Dispatch.First() is MessageStep { Sends: false });
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<::t::Calc::A, &::t::a1::Views::A_out>,\n\t\t\tControl::Step<Control::Override, &::t::a1::Views::A_override>,\n\t\t\tControl::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b1>>");
		StringAssert.Contains(result.Files["t/b1/Node.h"], "Control::Step<Control::Take<::t::Message::a_to_b>, &::t::b1::Views::a1_a_to_b_out, &::t::b1::Inbox::a1_a_to_b>,\n\t\t\tControl::Step<::t::Calc::Copied, &::t::b1::Views::Copied_in, &::t::b1::Views::Copied_out>,");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"dispatch\": \\[\\s*\\{\\s*\"kind\": \"share_rx\",\\s*\"name\": \"a1.a_to_b\"\\s*\\},\\s*\\{\\s*\"kind\": \"calc\",\\s*\"name\": \"Copied\""));

		//A calc before the step taking a copy reads last cycle's, so it says so with prev.
		const string prev = "name: Copied\ninputs: [{ name: a1.Count, type: u8, prev: true }]\noutputs: [{ name: Copy, type: u8 }]\n";
		Harness.Clean(Sharing($"{{ calc: A }}, {Tx}", $"{{ calc: Copied }}, {Rx}", ("Copied_calc.yaml", prev)));
		Harness.Fails("calc 'Copied' reads 'a1.Count', which the share_rx step taking a1.a_to_b writes later in b1's cycle; read it with prev", Sharing($"{{ calc: A }}, {Tx}", $"{{ calc: Copied }}, {Rx}", ("Copied_calc.yaml", prev.Replace(", prev: true", ""))));
		Harness.Fails("calc 'Copied' reads 'rx.a1.a_to_b.count' with prev, but on b1 it is written before Copied runs", Sharing($"{{ calc: A }}, {Tx}", $"{Rx}, {{ calc: Copied }}", ("Copied_calc.yaml", prev.Replace("a1.Count, type: u8", "rx.a1.a_to_b.count, type: u32"))));
	}

	[TestMethod]
	public void AStepSendsNothingALaterStepWrites()
	{
		Harness.Fails("a1.a_to_b sends 'Count', which calc A writes later in a1's cycle; send it after", Sharing($"{Tx}, {{ calc: A }}", Rx));
		Harness.Fails("a1.At sends 'Count', which calc A writes later in a1's cycle; send it after", Sharing("{ telemetry: At }, { calc: A }", Rx, Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }")));
		Harness.Fails("b1.b_to_a goes only while 'Seen', which calc B writes later in b1's cycle; send it after",
			Sharing($"{{ calc: A }}, {Tx}, {{ share_rx: {{ node: b1, share: b_to_a }} }}", $"{Rx}, {{ share_tx: {{ node: a1, share: b_to_a }} }}, {{ calc: B }}", Harness.Share("b_to_a", "20_000_000", "{ name: Count, type: u8 }", more: "gates: [Seen]\n"), ("B_calc.yaml", "name: B\noutputs: [{ name: Seen, type: bool }, { name: Count, type: u8 }]\n")));
	}

	[TestMethod]
	public void AShareStepSendsToOneNodeOnTheServiceNamedForTheTwoAndTakesFromOne()
	{
		(string, string)[] three = { ("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n  - node: b\n    name: b2\n") };
		GeneratorResult result = Harness.Clean(Sharing("{ calc: A }, { share_tx: { node: b1, share: a_to_b } }, { share_tx: { node: b2, share: a_to_b } }", Rx, three));
		Message message = result.Model.Messages.Single();
		CollectionAssert.AreEqual(new[] { "b1", "b2" }, message.Receivers.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "a1_to_b1", "a1_to_b2" }, message.Routes.Select(i => i.Service.Name).ToArray());
		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "Control::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b1>>,\n\t\t\tControl::Step<Control::Send<::t::a1::a_to_b>, &::t::a1::Views::a_to_b_in, Control::FRAME<::t::Service::a1_to_b2>>");

		Harness.Fails("a1's share_tx names { node: b1, share: a_to_b } twice", Sharing($"{{ calc: A }}, {Tx}, {Tx}", Rx, three));
		Harness.Fails("a1 sends telemetry 'At' in two steps; one step sends it", Sharing("{ calc: A }, { telemetry: At }, { telemetry: At }", "", Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }")));
		Harness.Fails("a share_rx step takes a_to_b from one node, so it names one; take it from another in a step of its own", Sharing($"{{ calc: A }}, {Tx}", "{ share_rx: { node: [a1, a2], share: a_to_b } }"));
		Harness.Fails("a share_tx step sends a_to_b to one node, so it names one; send it to another in a step of its own", Sharing("{ calc: A }, { share_tx: { node: [b1, b2], share: a_to_b } }", Rx, three));
		Harness.Fails("a dispatch's step does one thing, so a telemetry step names telemetry alone, not with calc", Sharing("{ calc: A, telemetry: At }", Rx, Harness.Telem("At", "100_000_000", "{ name: Count, type: u8 }")));
	}

	[TestMethod]
	public void EachStepIsAMachineOrACalcInstanceAndTheNodeListsNothingElse()
	{
		Harness.Fails("a dispatch's step does one thing, so a machine step names machine alone, not with calc", Harness.Model("dispatch: [{ machine: M, calc: A }]\n", ("M_sm.yaml", Machine)));
		Harness.Fails("a dispatch's step is machine: <Machine>, calc: <Calc> with the instance's name and bind, telemetry: <Telemetry>, share_tx: { node, share } or share_rx: { node, share }", Harness.Model("dispatch: [{ name: Q }]\n"));
		Harness.Fails("'calcs' is not one of a node's properties: name, period, isolated, commands, tasks, enums, dispatch", ("a_node.yaml", "name: a\nperiod: 100_000_000\ncalcs: [{ calc: A }]\n"), ("A_calc.yaml", "name: A\n"));
		Harness.Fails("'machines' is not one of a node's properties", Harness.Model("machines: [M]\n", ("M_sm.yaml", Machine)));
		Harness.Fails("'after' is not one of a machine's properties: name, trace, outputs, triggers, states, phases", Harness.Model(("M_sm.yaml", "name: M\nafter: true\nstates: [{ name: S }]\n")));
		Harness.Fails("a1 has two machines named 'M'", Harness.Model("dispatch: [{ machine: M }, { machine: M }]\n", ("M_sm.yaml", Machine)));
	}
}
