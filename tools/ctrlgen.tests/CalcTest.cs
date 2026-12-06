using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//A node's fields are its calcs' outputs, so each has one writer, and a calc reads a field by its exact name and type, in an order the generator checks.
[TestClass]
public class CalcTest
{
	[TestMethod]
	public void AFieldHasOneWriter()
	{
		Harness.Fails("a's 'Count' would be written by both calc C and calc A", Harness.Model("calc C\n", ("C.calc", "calc C\noutput u8 Count\n")));
		Harness.Fails("is not a node statement; a node lists enums, calcs, telemetry and shares, and its fields are its calcs' outputs", ("a.node", "node a 10Hz\nf32 X\n"));
		Harness.Fails("fc has two fields named 'Cmd.Go'", ("a.node", "node fc 10Hz\ncalc W\n"), ("W.calc", "calc W\noutput bool Cmd.Go\n"), ("net.svc", Harness.Services), ("a.cmd", "commands fc on C\nbool Cmd.Go\n"));
	}

	[TestMethod]
	public void AnInputNamesAFieldOfItsTypeSoARenameFailsWhereItIsRead()
	{
		Harness.Fails("calc 'C' reads 'Cuont', which is not a field of a (did you mean 'Count'?)", Harness.Model("", "", ("C.calc", "calc C\ninput u8 Cuont\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads 'Count' as a u16, but a's is a u8", Harness.Model("", "", ("C.calc", "calc C\ninput u16 Count\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads its own output 'X', which out already holds", Harness.Model("", "", ("C.calc", "calc C\noutput u8 X\ninput u8 X\n")).Select(Listed).ToArray());
	}

	//The base model with calc C listed on a after a's own calc.
	private static (string, string) Listed((string Name, string Text) file) => file.Name == "nodes.node" ? (file.Name, file.Text.Replace("calc A\n", "calc A\ncalc C\n")) : file;

	[TestMethod]
	public void PrevMarksExactlyTheFieldsWrittenLaterInTheCycle()
	{
		Harness.Fails("calc 'C' reads 'Count', which calc A writes later in a's cycle; read it with prev", Harness.Model("calc C\n", ("C.calc", "calc C\ninput u8 Count\noutput bool X\n")));
		Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\nprev u8 Count\noutput bool X\n")));
		Harness.Fails("calc 'C' reads 'Count' with prev, but on a it is written before C runs", Harness.Model("", "", ("C.calc", "calc C\nprev u8 Count\noutput bool X\n")).Select(Listed).ToArray());
		Harness.Fails("calc 'C' reads 'Cmd.Go' with prev, but on a it is written before C runs", Harness.Model("calc C\n", ("C.calc", "calc C\nprev bool Cmd.Go\noutput bool X\n"), ("a.cmd", "commands a on C\nbool Cmd.Go\n")));
		Harness.Fails("calc 'C' reads 'M.CurrentState', which machine M writes later in a's cycle", Harness.Model("calc C\n", ("C.calc", "calc C\ninput a.M_State M.CurrentState\noutput bool X\n"), ("a.sm", "machine M a after\nstate S\n")));
		Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\ninput a.M_State M.CurrentState\noutput bool X\n"), ("a.sm", "machine M a\nstate S\n")));
	}

	[TestMethod]
	public void ACalcIsDefinedOnceInAFileOfItsOwnAndListedByTheNodesThatRunIt()
	{
		Harness.Fails("a lists calc 'Q', which no .calc file defines", Harness.Model("calc Q\n"));
		Harness.Fails("calc 'C' is listed by no node; add `calc C` to the node file of each node that runs it", Harness.Model(("C.calc", "calc C\noutput bool X\n")));
		Harness.Fails("calc 'A' is defined twice, first at A.calc:1", Harness.Model(("D.calc", "calc A\noutput bool X\n")));
		Harness.Fails("a lists calc 'A' twice", Harness.Model("calc A\n"));
		Harness.Fails("a calc goes in a .calc file of its own", Harness.Model(("C.node", "calc C\n")));
		Harness.Fails("a .calc file holds one calc; give this one a file of its own", Harness.Model(("C.calc", "calc C\noutput bool X\ncalc D\noutput bool Y\n")));
		Harness.Fails("calc 'Run' takes a name its own header declares inside it", Harness.Model(("Run.calc", "calc Run\n")));
		Harness.Fails("'take' is not a calc statement; expected param, input, prev, output or state", Harness.Model(("C.calc", "calc C\ntake u8 Count\n")));
		Harness.Fails("an input line takes no default", Harness.Model(("C.calc", "calc C\ninput u8 Count = 1\n")));
	}

	[TestMethod]
	public void AParamIsOneValueEachListingSetsUnlessItHasADefault()
	{
		const string calc = "calc C\nparam f32 Gain\nparam u8 Lane = 2\noutput f32 Level = Gain\n";
		Harness.Fails("a lists calc 'C' without setting its param 'Gain', which has no default", Harness.Model("calc C\n", ("C.calc", calc)));
		Harness.Fails("calc 'C' has no param 'Gian' (did you mean 'Gain'?)", Harness.Model("calc C Gian=1\n", ("C.calc", calc)));
		Harness.Fails("a sets C's param 'Gain' twice", Harness.Model("calc C Gain=1 Gain=2\n", ("C.calc", calc)));
		Harness.Fails("256 does not fit a u8", Harness.Model("calc C Gain=1 Lane=256\n", ("C.calc", calc)));
		Harness.Fails("param 'Gain' is a f32[2]; a param is one value", Harness.Model(("C.calc", "calc C\nparam f32[2] Gain\n")));
		Harness.Fails("output 'Level' is a u8 but starts at param 'Gain', a f32", Harness.Model(("C.calc", "calc C\nparam f32 Gain\noutput u8 Level = Gain\n")));

		GeneratorResult result = Harness.Clean(Harness.Model("calc C Gain=1.5\n", "calc C Gain=-2\n", ("C.calc", calc)));
		Assert.AreEqual(1.5, (double)result.Model.Find("a").Find("Level").Default.Elements[0]);
		Assert.AreEqual(-2.0, (double)result.Model.Find("b").Find("Level").Default.Elements[0]);
		CalcUse use = result.Model.Find("a").Calcs.Single(i => i.Calc.Name == "C");
		Assert.AreEqual(new BigInteger(2), use.Params[1].Elements[0]);
	}

	[TestMethod]
	public void ACalcTwoNodesListIsEachOnesOwnWithOneHeader()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("calc C\n", "calc C\n", ("C.calc", "calc C\ninput u32 Rx.Rejected\noutput u32 Level\nstate u32 Last\n")));
		Calc calc = result.Model.Calcs.Single(i => i.Name == "C");
		CollectionAssert.AreEqual(new[] { "a", "b" }, calc.Uses.Select(i => i.Node.Name).ToArray());
		Assert.AreSame(calc.Uses[1], result.Model.Find("b").Find("Level").Calc);
		Assert.AreEqual(1, result.Files.Keys.Count(i => i.StartsWith("t/calc/C")));
		StringAssert.Contains(result.Files["t/b/Calcs.h"], "::t::calc::C::Run(inputs, outputs, memory.C, cycle);");
	}

	[TestMethod]
	public void APhaseGatesTheCalcsItNamesAndAnyOtherNameIsAFlagSomethingReads()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("calc C\n", ("C.calc", "calc C\ninput bool M.Enabled.slow\noutput bool X\n"), ("a.sm", "machine M a\nstate S phase P\nphase P: A slow\n")));
		Node a = result.Model.Find("a");
		CalcUse gated = a.Calcs.Single(i => i.Calc.Name == "A");
		Assert.AreEqual("M", gated.Gate.Name);
		Assert.AreEqual("M.Enabled.A", gated.Flag.Name);
		Assert.IsNull(a.Calcs.Single(i => i.Calc.Name == "C").Gate);

		Harness.Fails("phase enables 'Aa', which is no calc of a and which nothing reads (did you mean 'A'?)", Harness.With("a.sm", "machine M a\nstate S phase P\nphase P: Aa\n"));
		Harness.Fails("calc 'A' is gated by both machine M and machine N", Harness.Model(("a.sm", "machine M a\nstate S phase P\nphase P: A\n"), ("n.sm", "machine N a\nstate S phase P\nphase P: A\n")));
	}
}
