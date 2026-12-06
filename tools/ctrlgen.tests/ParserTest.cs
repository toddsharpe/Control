namespace Ctrlgen.Tests;

//Lines and tokens: what reads, and what says where it went wrong.
[TestClass]
public class ParserTest
{
	[TestMethod]
	public void CommentsAndBlankLinesAreIgnored()
	{
		GeneratorResult result = Harness.Clean(("a.node", "# a comment\n\nnode a 100Hz   # trailing\n\tcalc W   # indented\n"), ("W.calc", "calc W\n\toutput f32 X = -1.5e2   # indented\n"));
		Field field = result.Model.Nodes[0].Own[0];
		Assert.AreEqual(-150.0, (double)field.Default.Elements[0]);
	}

	[TestMethod]
	public void AnErrorNamesItsFileAndLine()
	{
		(GeneratorResult _, Diagnostics diagnostics) = Harness.Generate(Harness.Lone("output f32 X\noutput f32 $Y\n"));
		Assert.AreEqual("W.calc:3: error: unexpected character '$'", diagnostics.Errors[0].ToString());
	}

	[TestMethod]
	public void ARateNeedsHz()
	{
		Harness.Fails("expected a rate such as 100Hz, found '100'", ("a.node", "node a 100\n"));
	}

	[TestMethod]
	public void AFieldOutsideABlockIsRefused()
	{
		Harness.Fails("is not a statement here", ("a.node", "f32 X\n"));
	}

	[TestMethod]
	public void AStateLineNeedsAState()
	{
		Harness.Fails("is not a machine statement", Harness.With("a.sm", "machine M a\nGO -> X\n"));
	}
}
