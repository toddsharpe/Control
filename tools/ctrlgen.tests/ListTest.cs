using System.Linq;

namespace Ctrlgen.Tests;

//A calc's list input reads as many fields as each instance names, each by name, so a roll-up of every motor's flag names each motor's.
[TestClass]
public class ListTest
{
	//A calc that is true while every flag it reads is.
	private const string All = "name: All\ninputs: [{ name: Flags, type: \"bool[]\" }]\noutputs: [{ name: Result, type: bool }]\n";

	//A model of f, which rolls up what Flags binds to, by default each m's Ok, between a calc writing Early.Ok and one writing Late.Ok, and as many of m as given, each sending f its Ok, which f takes from each by name, with the calc given as All.
	private static (string, string)[] Rollup(int motors, string flags = null, string all = All, string share = "{ name: Ok, type: bool }") => new[]
	{
		("Test_manifest.yaml", "vehicle: Test\nnodes:\n  - node: f\n    name: f1\n" + string.Concat(Enumerable.Range(1, motors).Select(i => $"  - node: m\n    name: m{i}\n"))),
		("f_node.yaml", $"name: f\nperiod: 100_000_000\ndispatch:\n{string.Concat(Enumerable.Range(1, motors).Select(i => $"  - share_rx: {{ node: m{i}, share: m_to_f }}\n"))}  - calc: Early\n  - calc: All\n    bind:\n      Flags: {flags ?? "[" + string.Join(", ", Enumerable.Range(1, motors).Select(i => $"m{i}.Ok")) + "]"}\n      Result: Healthy\n  - calc: Late\n"),
		("Early_calc.yaml", "name: Early\noutputs: [{ name: Early.Ok, type: bool }]\n"),
		("Late_calc.yaml", "name: Late\noutputs: [{ name: Late.Ok, type: bool }]\n"),
		("m_node.yaml", "name: m\nperiod: 100_000_000\ndispatch: [{ calc: Health }, { share_tx: { node: f1, share: m_to_f } }]\n"),
		("All_calc.yaml", all),
		("Health_calc.yaml", "name: Health\noutputs:\n  - { name: Ok, type: bool }\n  - { name: Level, type: u8 }\n"),
		Harness.Share("m_to_f", "100_000_000", share),
		("net_svc.yaml", Harness.Services + string.Concat(Enumerable.Range(1, motors).Select(i => $"  - {{ name: m{i}_to_f1, address: 239.255.2.1, port: {42000 + i} }}\n")))
	};

	//Checks a node's views hold All's Flags as a table of the addresses of the inputs at the given paths, or of a view's constant, in order.
	private static void Listed(string calcs, string node, params string[] paths)
	{
		static string At(string node, string path)
		{
			string[] parts = path.Split('.');
			return "Control::At<" + string.Join(", ", parts.Select((part, i) => $"&::t::{node}::Inputs{string.Concat(parts.Take(i).Select(j => $"::{j}_t"))}::{part}")) + ">";
		}
		string wires = string.Concat(paths.Select(i => $"Control::AddressOf<{(i.StartsWith("value_") ? $"Control::Fixed<&::t::{node}::Views::{i}>" : At(node, i))}>,\n\t\t\t"));
		StringAssert.Contains(calcs, $"const bool* list_All_Flags[{paths.Length}];\n\t\t::t::Calc::All::Inputs All_in;");
		StringAssert.Contains(calcs, $"{wires}Control::Table<&::t::{node}::Views::list_All_Flags>,");
	}

	[TestMethod]
	public void AListReadsEachFieldItNamesInOrder()
	{
		GeneratorResult result = Harness.Clean(Rollup(3));
		CalcUse use = result.Model.Find("f1").Calcs.Single(i => i.Name == "All");
		CollectionAssert.AreEqual(new[] { "m1.Ok", "m2.Ok", "m3.Ok" }, use.Inputs[0].Select(i => i.Field.Name).ToArray());

		string calcs = result.Files["t/f1/Calcs.h"];
		Listed(calcs, "f1", "m1.Ok", "m2.Ok", "m3.Ok");
		StringAssert.Contains(result.Files["t/f1/Node.h"], "Control::Step<::t::Calc::All, &::t::f1::Views::All_in, &::t::f1::Views::All_out>");
		string header = result.Files["t/calc/All.h"];
		StringAssert.Contains(header, "Control::List<bool> Flags;");
		StringAssert.Contains(header, "#include \"runtime/Calc.h\"");

		Listed(Harness.Clean(Rollup(2)).Files["t/f1/Calcs.h"], "f1", "m1.Ok", "m2.Ok");
	}

	[TestMethod]
	public void AListMixesFieldsOfAnyKindAndMayNameOneTwice()
	{
		GeneratorResult result = Harness.Clean(Rollup(3, "[m2.Ok, Early.Ok, m1.Ok, m2.Ok]"));
		CollectionAssert.AreEqual(new[] { "m2.Ok", "Early.Ok", "m1.Ok", "m2.Ok" }, result.Model.Find("f1").Calcs.Single(i => i.Name == "All").Inputs[0].Select(i => i.Field.Name).ToArray());
		Listed(result.Files["t/f1/Calcs.h"], "f1", "m2.Ok", "Early.Ok", "m1.Ok", "m2.Ok");

		Listed(Harness.Clean(Rollup(1, "[m1.Ok]")).Files["t/f1/Calcs.h"], "f1", "m1.Ok");
		Listed(Harness.Clean(Rollup(1, "m1.Ok")).Files["t/f1/Calcs.h"], "f1", "m1.Ok");
	}

	[TestMethod]
	public void PeersOfOneNodeNameEachOtherInTheManifestEachReadingItsOwnFieldBesideTheOthers()
	{
		//Each entry takes its peer's share, reads it beside its own field, then shares its own, after the node's dispatch.
		const string first = "  - node: m\n    name: m1\n    dispatch: [{ share_rx: { node: m2, share: m_to_m } }, { calc: All, bind: { Flags: [Ok, m2.Ok], Result: Healthy } }, { share_tx: { node: m2, share: m_to_m } }]\n";
		const string second = "  - node: m\n    name: m2\n    dispatch: [{ share_rx: { node: m1, share: m_to_m } }, { calc: All, bind: { Flags: [m1.Ok, Ok], Result: Healthy } }, { share_tx: { node: m1, share: m_to_m } }]\n";
		(string, string)[] files =
		{
			("Test_manifest.yaml", "vehicle: Test\nnodes:\n" + first + second),
			("m_node.yaml", "name: m\nperiod: 100_000_000\ndispatch: [{ calc: Health }]\n"),
			("All_calc.yaml", All),
			("Health_calc.yaml", "name: Health\noutputs: [{ name: Ok, type: bool }]\n"),
			Harness.Share("m_to_m", "100_000_000", "{ name: Ok, type: bool }"),
			("net_svc.yaml", Harness.Services + Harness.Routes(42000, "m1", "m2"))
		};
		GeneratorResult result = Harness.Clean(files);
		Listed(result.Files["t/m1/Calcs.h"], "m1", "Ok", "m2.Ok");
		Listed(result.Files["t/m2/Calcs.h"], "m2", "m1.Ok", "Ok");

		Harness.Fails("calc 'All' reads 'm2.Ok', which is not a field of m2", files.Select(i => i.Item1 == "Test_manifest.yaml" ? (i.Item1, i.Item2.Replace(second, second.Replace("Flags: [m1.Ok, Ok]", "Flags: [Ok, m2.Ok]"))) : i).ToArray());
		Harness.Fails("m2's share_tx names m2 itself", files.Select(i => i.Item1 == "Test_manifest.yaml" ? (i.Item1, i.Item2.Replace(second, second.Replace("share_tx: { node: m1", "share_tx: { node: m2"))) : i).ToArray());
	}

	[TestMethod]
	public void EachFieldAListReadsIsCheckedAsASingleInputsIs()
	{
		Harness.Fails("calc 'All' reads 'm3.Nope', which is not a field of f1", Rollup(3, "[m1.Ok, m2.Ok, m3.Nope]"));
		Harness.Fails("calc 'All' reads 'm2.Level' as a bool, but f1's is a u8", Rollup(2, "[m1.Ok, m2.Level]", share: "{ name: Ok, type: bool }, { name: Level, type: u8 }"));
		Harness.Fails("calc 'All' reads 'Nope', which is not a field of f1", Rollup(2, "[m1.Ok, Nope]"));
		Harness.Fails("input 'Flags': '3' is not a bool; write true or false", Rollup(2, "[m1.Ok, 3]"));
		string calcs = Harness.Clean(Rollup(2, "[m1.Ok, true]")).Files["t/f1/Calcs.h"];
		StringAssert.Contains(calcs, "static constexpr bool value_All_Flags_1 = true;");
		Listed(calcs, "f1", "m1.Ok", "value_All_Flags_1");
		Harness.Fails("list input 'Flags' is wired to no field; name one or more", Rollup(2, "[]"));
		Harness.Fails("calc 'All' reads 'Late.Ok', which calc Late writes later in f1's cycle; read it with prev", Rollup(2, "[m1.Ok, Late.Ok]"));
		Harness.Fails("calc 'All' reads 'm1.Ok' with prev, but on f1 it is written before All runs", Rollup(2, all: All.Replace("type: \"bool[]\" }", "type: \"bool[]\", prev: true }")));
	}

	[TestMethod]
	public void ANodesNameNamesNoFieldAndOnlyAnInputIsAList()
	{
		Harness.Fails("calc 'All' reads 'm.Ok', which is not a field of f1 (did you mean 'm1.Ok'?)", Rollup(2, "m.Ok"));
		Harness.Fails("calc 'All' reads 'm.Ok', which is not a field of f1", Rollup(2, "[m.Ok]"));
		Harness.Fails("'bool[]': only a calc's input is a list, which each instance wires to as many fields as it names", Rollup(2, all: All.Replace("{ name: Result, type: bool }", "{ name: Result, type: \"bool[]\" }")));
		Harness.Fails("'bool[]': only a calc's input is a list, which each instance wires to as many fields as it names", Rollup(2, share: "{ name: Ok, type: \"bool[]\" }"));
		Harness.Fails("output 'Result' writes a whole field, so it is wired to one by name, with no index", Rollup(2).Select(i => i.Item1 == "f_node.yaml" ? (i.Item1, i.Item2.Replace("Result: Healthy", "Result: [Healthy]")) : i).ToArray());
	}

	[TestMethod]
	public void ACalcWithAListInputRendersAlone()
	{
		(GeneratorResult result, Diagnostics diagnostics) = Harness.Render("All_calc.yaml", ("All_calc.yaml", All));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		StringAssert.Contains(result.Files["t/calc/All.h"], "Control::List<bool> Flags;");
	}
}
