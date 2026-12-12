using System.Linq;

namespace Ctrlgen.Tests;

//A task runs beside each physical node of the node listing it, on a clock of its own, sharing with it only through shares whose entries name each other, the task its node by its file's name, which go through triple buffers on their periods and keep each field's name on either side.
[TestClass]
public class TaskTest
{
	//What a lists to run Fast beside it and share with it.
	private const string Lists = "tasks: [Fast]\ndispatch: [{ share_rx: { node: Fast, share: Fast_to_a } }, { share_tx: { node: Fast, share: a_to_Fast } }]\n";

	//A task Fast taking what a shares with it, running the steps given then Tc on it, sharing Tc's output back, then any more steps given, and with any more properties.
	private static (string, string) Task(string steps = "", string tx = "", string more = "") =>
		("Fast_task.yaml", $"name: Fast\nperiod: 1_000_000\n{more}dispatch: [{{ share_rx: {{ node: a, share: a_to_Fast }} }}, {steps}{{ calc: Tc }}, {{ share_tx: {{ node: a, share: Fast_to_a }} }}{tx}]\n");

	//A calc reading a's altitude and writing Out.
	private static readonly (string, string) Tc = ("Tc_calc.yaml", "name: Tc\ninputs: [{ name: Baro.Altitude, type: f32 }]\noutputs: [{ name: Out, type: f32 }]\n");

	//A share carrying the devices given, each { name, type }, every period given, with any more properties.
	private static (string, string) Link(string name, string devices, string period = "10_000_000", string more = "") => ($"{name}_share.yaml", $"name: {name}\nperiod: {period}\n{more}devices: [{devices}]\n");

	//The shared-memory services between a1 and a2 and the Fast beside each, each way, a1_to_Fast among them.
	private static readonly (string, string) Shm = ("shm_svc.yaml", "services:\n" + string.Concat(new[] { "a1_to_Fast", "Fast_to_a1", "a2_to_Fast", "Fast_to_a2" }.Select(i => $"  - {{ name: {i}, shared: true }}\n")));

	//The files of a running Fast, a's altitude going to it each of a's cycles and its Out coming back every tenth of Fast's, once each of a's, with any more files, the last given winning.
	private static (string, string)[] Files(params (string, string)[] more) => Harness.Model(Lists, new[]
	{
		Task(),
		Tc,
		Shm,
		Link("a_to_Fast", "{ name: Baro.Altitude, type: f32 }"),
		Link("Fast_to_a", "{ name: Out, type: f32 }")
	}.Concat(more).ToArray());

	[TestMethod]
	public void ATaskRunsBesideEachPhysicalNodeOfItsNodeInItsNamespace()
	{
		GeneratorResult result = Harness.Clean(Files(("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: a\n    name: a1\n  - node: a\n    name: a2\n  - node: b\n    name: b1\n")));
		foreach (string host in new[] { "a1", "a2" })
		{
			Node task = result.Model.Find(host).Tasks.Single();
			Assert.AreEqual($"{host}.Fast", task.Name);
			Assert.IsFalse(task.Fields.Any(i => i.Kind == FieldKind.Cycle));
			Assert.IsFalse(task.Views.Any(i => i.Name == Node.CycleView));
			Assert.AreEqual(1_000_000, task.Period);
			StringAssert.Contains(result.Files[$"t/{host}/Fast/Task.h"], $"namespace t::{host}::Fast\n");
			StringAssert.Contains(result.Files[$"t/{host}/Fast/Task.h"], $"::t::{host}::Fast::RunTc(views, memory, cycle);");
			StringAssert.Contains(result.Files[$"t/{host}/Links.h"], "T_buffer<Control::stamped_t<::t::Message::a_to_Fast::Payload>> a_to_Fast = {};");
			StringAssert.Contains(result.Files[$"t/{host}/Program.h"], $"using tasks_t = Control::TaskList<::t::{host}::Fast::Task>;");
		}
		CollectionAssert.AreEqual(new[] { "a1", "a2", "b1" }, result.Model.Nodes.Select(i => i.Name).ToArray());
		StringAssert.Contains(result.Files["t/b1/Program.h"], "using links_t = Control::NoLinks;");
		StringAssert.Contains(result.Files["t/b1/Program.h"], "using tasks_t = Control::TaskList<>;");
		Assert.IsFalse(result.Files.ContainsKey("t/b1/Links.h"));
		StringAssert.Contains(result.Files["t/model.json"], "\"receiver\": \"a1.Fast\"");
	}

	[TestMethod]
	public void EachSideKeepsAFieldsNameAndTakesItFromATripleBuffer()
	{
		GeneratorResult result = Harness.Clean(Files());
		Node a = result.Model.Find("a1");
		Node fast = a.Tasks.Single();
		Assert.AreEqual(FieldKind.Mirror, fast.Find("Baro.Altitude").Kind);
		Assert.AreEqual(FieldKind.Mirror, a.Find("Out").Kind);

		//Each side counts what it takes in, as a frame's receiver does, calling a task as the entries name it.
		CollectionAssert.AreEqual(new[] { "rx.a1.a_to_Fast.count", "rx.a1.a_to_Fast.time", "rx.a1.a_to_Fast.stamp", "rx.a1.a_to_Fast.connected" }, fast.Fields.Where(i => i.Name.StartsWith("rx.")).Select(i => i.Name).ToArray());
		Assert.AreEqual(FieldKind.Receipt, a.Find("rx.Fast.Fast_to_a.stamp").Kind);

		//Each side publishes from its share's inputs and takes into its outputs, as a calc reads and writes, never the fields themselves.
		string node = result.Files["t/a1/Node.h"];
		StringAssert.Contains(node, "void TakeFast_Fast_to_a(T_links& links, const Views& views, const Control::nano_t now)");
		StringAssert.Contains(node, "if (links.Fast_to_a.Take())\n\t\t{\n\t\t\tconst Control::stamped_t<::t::Message::Fast_to_a::Payload>& slot = links.Fast_to_a.Front();\n\t\t\tControl::Copy(views.Fast_Fast_to_a_out.Out, slot.payload.Out);\n\t\t\tControl::Taken(slot, views.Fast_Fast_to_a_out.Receipt, now);\n\t\t}");
		StringAssert.Contains(node, "void Publisha_to_Fast(T_links& links, const uint64_t cycle, const Control::nano_t now, const Views& views)");
		StringAssert.Contains(node, "Control::stamped_t<::t::Message::a_to_Fast::Payload>& slot = links.a_to_Fast.Back();\n\t\t\tslot.stamp = now;\n\t\t\tControl::Copy(slot.payload.Baro.Altitude, views.a_to_Fast_in.Baro.Altitude);\n\t\t\tlinks.a_to_Fast.Publish();");

		//Each takes and publishes where its dispatch lists the share, a's before its calc and after, Fast's around Tc.
		StringAssert.Contains(node, "::t::a1::TakeFast_Fast_to_a(links, views, now);\n\t\t\t::t::a1::RunA(views, memory, cycle);\n\t\t\t::t::a1::OverrideA(views.A_override);\n\t\t\t::t::a1::Publisha_to_Fast(links, count, now, views);");
		StringAssert.Contains(result.Files["t/a1/Fast/Task.h"], "::t::a1::Fast::Takea1_a_to_Fast(links, views, now);\n\t\t\t::t::a1::Fast::RunTc(views, memory, cycle);\n\t\t\t::t::a1::Fast::PublishFast_to_a(links, count, now, views);");
		StringAssert.Contains(result.Files["t/a1/Fast/Task.h"], "Control::Copy(slot.payload.Out, views.Fast_to_a_in.Out);");
		StringAssert.Contains(node, "Control::Expect(views.Fast_Fast_to_a_out.Receipt, now, ::t::Message::Fast_to_a::PERIOD);");
		StringAssert.Contains(result.Files["t/a1/Fast/Task.h"], "Control::Expect(views.a1_a_to_Fast_out.Receipt, now, ::t::Message::a_to_Fast::PERIOD);");
		StringAssert.Contains(result.Files["t/a1/Fast/Calcs.h"], "a1_a_to_Fast_out{ { in.Baro.Altitude }, { in.rx.a1.a_to_Fast.count, in.rx.a1.a_to_Fast.time, in.rx.a1.a_to_Fast.stamp, in.rx.a1.a_to_Fast.connected } }");

		const string echo = "name: Echo\ninputs: [{ name: Baro.Altitude, type: f32 }]\noutputs: [{ name: Copy, type: f32 }]\n";
		Harness.Fails("message Fast_to_a needs the view Fast_to_a_in in a1.Fast's Views, which is calc instance Fast_to_a's", Files(Task("{ calc: Echo, name: Fast_to_a }, "), ("Echo_calc.yaml", echo)));
	}

	[TestMethod]
	public void AShareBetweenANodeAndItsTaskGoesThroughATripleBufferOnItsPeriod()
	{
		GeneratorResult result = Harness.Clean(Files());
		Assert.IsTrue(result.Model.Find("a1").Publishes.Single().Link);
		StringAssert.Contains(result.Files["t/a1/Specs.h"], "struct a_to_Fast : ::t::Message::a_to_Fast\n\t{\n\t\tstatic constexpr const char* NAME = \"a1.a_to_Fast\";\n\t\tstatic constexpr uint64_t DIVIDER = 1;");
		StringAssert.Contains(result.Files["t/a1/Fast/Specs.h"], "static constexpr uint64_t DIVIDER = 10;");
		StringAssert.Contains(result.Files["t/a1/Fast/Task.h"], "if (cycle % Fast_to_a::DIVIDER == Fast_to_a::SLOT)");
		StringAssert.Contains(result.Files["t/a1/Node.h"], "void Publisha_to_Fast(T_links& links, const uint64_t cycle,");

		Harness.Fails("a1.Fast.Fast_to_a is sent every 1500000 ns, which is not a whole number of a1.Fast's 1000000 ns cycles", Files(Link("Fast_to_a", "{ name: Out, type: f32 }", "1_500_000")));
		Harness.Fails("a1 takes a1.Fast.Fast_to_a every 2000000 ns, which is not a whole number of a1's 10000000 ns cycles", Files(Link("Fast_to_a", "{ name: Out, type: f32 }", "2_000_000")));
		Harness.Fails("share 'a_to_Fast' goes between a node and its task through a triple buffer, but its service, 'a1_to_Fast', is a socket; declare it shared: true", Files(("shm_svc.yaml", Shm.Item2.Replace("{ name: a1_to_Fast, shared: true }", "{ name: a1_to_Fast, address: 239.255.3.1, port: 43000 }"))));
		Harness.Fails("'a1_to_Fast' is shared memory, a triple buffer with one writer and one reader, but carries both a1.a_to_Fast and a1.a_to_Fast_Two; shared memory carries one share each way between two nodes",
			Files(Harness.Nodes(Lists.Replace("a_to_Fast } }]\n", "a_to_Fast } }, { share_tx: { node: Fast, share: a_to_Fast_Two } }]\n"))[0], Task(steps: "{ share_rx: { node: a, share: a_to_Fast_Two } }, "), Link("a_to_Fast_Two", "{ name: Baro.Altitude, type: f32 }")));
		Harness.Fails("'service' is not one of a share's properties", Files(Link("a_to_Fast", "{ name: Baro.Altitude, type: f32 }", more: "service: a1_to_Fast\n")));
	}

	[TestMethod]
	public void ATaskRunsBesideOneNodeAndSharesWithItAlone()
	{
		Harness.Fails("task 'Fast' runs beside a already; a task runs beside one node", Files(Harness.Nodes(Lists, "tasks: [Fast]\n")[1]));
		Harness.Fails("'Fast' is a task of a, which shares only with the node it runs beside", Files(Harness.Nodes(Lists, "dispatch: [{ share_tx: { node: Fast, share: b_to_Fast } }]\n")[1], Link("b_to_Fast", "{ name: Seen, type: bool }")));
		Harness.Fails("task Fast's share_tx names 'Fast', but a task shares only with the node it runs beside, which it names by its file's name, a", Files(Task(tx: ", { share_tx: { node: Fast, share: Fast_to_Fast } }"), Link("Fast_to_Fast", "{ name: Out, type: f32 }")));
		Harness.Fails("task Fast's share_tx names 'a1', but a task shares only with the node it runs beside, which it names by its file's name, a", Files(Task(tx: ", { share_tx: { node: a1, share: Fast_to_a1 } }"), Link("Fast_to_a1", "{ name: Out, type: f32 }")));
		Harness.Fails("share 'a_to_Fast' goes between a node and its task through a triple buffer, so it goes to no other node; give a1's to b1 a share of its own", Files(Harness.Nodes(Lists.Replace("{ share_tx: { node: Fast, share: a_to_Fast } }", "{ share_tx: { node: Fast, share: a_to_Fast } }, { share_tx: { node: b1, share: a_to_Fast } }"), "dispatch: [{ share_rx: { node: a1, share: a_to_Fast } }]\n")));
		Harness.Fails("task 'Fast' is listed by no node; add it to the tasks of the node it runs beside", Harness.Model(Task(), Tc));
		Harness.Fails("a lists task 'Fast' twice", Files(Harness.Nodes("tasks: [Fast, Fast]\ndispatch: [{ share_rx: { node: Fast, share: Fast_to_a } }, { share_tx: { node: Fast, share: a_to_Fast } }]\n")[0]));
	}

	[TestMethod]
	public void ATaskComputesAndNothingElse()
	{
		Harness.Fails("task Fast sends telemetry 'Up', but a task puts nothing on a service; it shares with the node it runs beside alone", Files(Task(tx: ", { telemetry: Up }")));
		Harness.Fails("machine 'M' traces, printing each cycle, but a1.Fast is a task, which may run in an interrupt where nothing prints; trace it on a node", Files(Task("{ machine: M }, "), ("M_sm.yaml", "name: M\ntrace: true\nstates: [{ name: S }]\n")));
	}

	[TestMethod]
	public void ACopyTheReaderAlsoWritesIsAnError()
	{
		(string, string) a = ("A_calc.yaml", "name: A\noutputs:\n  - { name: Baro.Altitude, type: f32 }\n  - { name: Out, type: f32 }\n");
		(string, string)[] files = Files(a, Link("a_to_Fast", "{ name: Baro.Altitude, type: f32 }, { name: Out, type: f32 }"));
		Harness.Fails("a1.Fast's 'Out' would be written by both calc Tc and a1.a_to_Fast", files);
		Harness.Fails("a1's 'Out' would be written by both calc A and a1.Fast.Fast_to_a", files);
	}

	[TestMethod]
	public void AShareStandsAloneWhicheverRouteItGoes()
	{
		(GeneratorResult result, Diagnostics diagnostics) = Harness.Render("a_to_Fast_share.yaml", Link("a_to_Fast", "{ name: Baro.Altitude, type: f32 }"));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		string header = result.Files["t/message/a_to_Fast.h"];
		StringAssert.Contains(header, "The a_to_Fast share, which goes from each sender to each node its share_tx steps name, on the service named for the two, <sender>_to_<receiver>, every 10000000 ns");
		StringAssert.Contains(header, "struct Payload");
		StringAssert.Contains(header, "PERIOD = 10000000;");
	}
}
