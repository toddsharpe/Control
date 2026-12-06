namespace Ctrlgen.Tests;

//YAML files and the scalars in them: what reads, and what says where it went wrong.
[TestClass]
public class ParserTest
{
	[TestMethod]
	public void CommentsAndBlankLinesAreIgnored()
	{
		GeneratorResult result = Harness.Clean(("a_node.yaml", "# a comment\n\nname: a   # trailing\nrate: 100Hz\ncalcs:\n  - calc: W   # indented\n"), ("W_calc.yaml", "name: W\noutputs:\n  - { name: X, type: f32, default: -1.5e2 }   # indented\n"));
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
	public void ARateNeedsHz()
	{
		Harness.Fails("expected a rate such as 100Hz, found '100'", ("a_node.yaml", "name: a\nrate: 100\n"));
	}

	[TestMethod]
	public void EachFileTakesItsKindsPropertiesAndNeedsTheOnesItMust()
	{
		Harness.Fails("'speed' is not one of a node's properties: name, rate, console, commands, machines, telemetry, share_tx, share_rx, enums, calcs", ("a_node.yaml", "name: a\nrate: 10Hz\nspeed: 3\n"));
		Harness.Fails("a node needs 'rate'", ("a_node.yaml", "name: a\n"));
		Harness.Fails("a telemetry needs 'service'", Harness.Model("telemetry: [At]\n", ("At_telem.yaml", "name: At\nperiod: 100ms\ndevices: [{ name: Count, type: u8 }]\n")));
		Harness.Fails("a sequence's entry sets outputs at its time, or ends the state with a timeout", Harness.With("M_sm.yaml", "name: M\nstates:\n  - { name: S, sequence: [{ time: 1 }] }\n"));
	}

	[TestMethod]
	public void AFileIsOneYamlDocument()
	{
		Harness.Fails("not YAML", ("a_node.yaml", "name: a\nrate: [10Hz\n"));
		Harness.Fails("a node file holds one document; give the second a file of its own", ("a_node.yaml", "name: a\nrate: 10Hz\n---\nname: b\nrate: 10Hz\n"));
		Harness.Fails("a node is a mapping of named properties", ("a_node.yaml", "- a\n"));
	}
}
