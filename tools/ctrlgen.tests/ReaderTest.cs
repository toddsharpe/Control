using System.Linq;

namespace Ctrlgen.Tests;

//YAML files and the scalars in them: what reads, and what says where it went wrong.
[TestClass]
public class ReaderTest
{
	[TestMethod]
	public void CommentsAndBlankLinesAreIgnored()
	{
		GeneratorResult result = Harness.Clean(("a_node.yaml", "# a comment\n\nname: a   # trailing\nperiod: 10_000_000\ndispatch:\n  - calc: W   # indented\n"), ("W_calc.yaml", "name: W\noutputs:\n  - { name: X, type: f32, default: -1.5e2 }   # indented\n"));
		Field field = result.Model.Nodes[0].Own[0];
		Assert.AreEqual(-150.0, (double)field.Default.Elements[0]);
	}

	[TestMethod]
	public void AnErrorNamesItsFileAndLine()
	{
		(GeneratorResult _, Diagnostics diagnostics) = Harness.Generate(Harness.Lone("outputs:\n  - { name: X, type: f32 }\n  - { name: Y, type: f32, default: $1 }\n"));
		Assert.AreEqual("calc/W_calc.yaml:4: error: unexpected character '$'", diagnostics.Errors[0].ToString());
	}

	[TestMethod]
	public void APeriodTakesNoUnitAndARateIsNoProperty()
	{
		Harness.Fails("node a's period: '100Hz' has the unit 'Hz'; a number takes none, a time being a whole number of nanoseconds", ("a_node.yaml", "name: a\nperiod: 100Hz\n"));
		Harness.Fails("'rate' is not one of a node's properties", ("a_node.yaml", "name: a\nrate: 100Hz\n"));
	}

	[TestMethod]
	public void EachFileTakesItsKindsPropertiesAndNeedsTheOnesItMust()
	{
		Harness.Fails("'speed' is not one of a node's properties: name, period, console, isolated, commands, tasks, telemetry, share_tx, share_rx, enums, dispatch", ("a_node.yaml", "name: a\nperiod: 100_000_000\nspeed: 3\n"));
		Harness.Fails("a node needs 'period'", ("a_node.yaml", "name: a\n"));
		Harness.Fails("telemetry 'At' names no service, and a1's manifest line gives it none; name one in its file, or in the line's services, At: <service>", Harness.Model("telemetry: [At]\n", ("At_telem.yaml", "name: At\nperiod: 100_000_000\ndevices: [{ name: Count, type: u8 }]\n")));
		Harness.Fails("a sequence's entry sets outputs at its time, or ends the state with a timeout", Harness.With("M_sm.yaml", "name: M\nstates:\n  - { name: S, sequence: [{ time: 0 }] }\n"));
	}

	[TestMethod]
	public void AFileIsOneYamlDocument()
	{
		(GeneratorResult _, Diagnostics broken) = Harness.Generate(("a_node.yaml", "name: a\nperiod: [10_000_000\n"));
		Assert.IsTrue(broken.Errors.Any(i => i.Message.StartsWith("not YAML: ") && !i.Message.Contains("(Line:")), string.Join("\n", broken.Errors));
		Harness.Fails("a node file holds one document; give the second a file of its own", ("a_node.yaml", "name: a\nperiod: 100_000_000\n---\nname: b\nperiod: 100_000_000\n"));

		//YamlDotNet gives up on a quote left open inside braces, which a later apostrophe closes, without saying where, which is still an error at a line and not a crash.
		(GeneratorResult _, Diagnostics open) = Harness.Generate(("a_node.yaml", "name: a\nperiod: 100_000_000\nshare_rx:\n  - { node: b1,'share: b_to_a }\ndispatch:\n  # b1's own\n  - calc: W\n"));
		Assert.AreEqual("node/a_node.yaml:4: error: not YAML: it cannot be read past here; a quote, a bracket or a brace left open is the likely cause", open.Errors[0].ToString());
		Harness.Fails("a node is a mapping of named properties", ("a_node.yaml", "- a\n"));
	}
}
