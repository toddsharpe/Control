using System.Linq;

namespace Ctrlgen.Tests;

//A file sees what it declares and what its imports declare, through any number of them, so every file that stands alone renders from its imports alone.
[TestClass]
public class ImportTest
{
	private const string Units = "types:\n  Meters: f32\n";

	//The base model with a1 running calc C, which names a typedef, a constant and a's enum and imports the files given, each of which imports nothing.
	private static (string, string)[] Naming(string imports) => Harness.Model("imports: []\nenums: [{ name: Mode, members: [Idle, Run] }]\ndispatch: [{ calc: C }]\n",
		("C_calc.yaml", $"name: C\nimports: [{imports}]\noutputs:\n  - {{ name: Height, type: Meters, default: Top }}\n  - {{ name: Mode, type: a.Mode }}\n"),
		("units_type.yaml", Units + "imports: []\n"), ("k_const.yaml", "constants:\n  Top: 4\nimports: []\n"));

	[TestMethod]
	public void AFileNamesOnlyWhatItOrItsImportsDeclare()
	{
		Harness.Clean(Naming("units_type, k_const, a_node"));
		Harness.Fails("type 'Meters' is declared in type/units_type.yaml, which this file does not import; add units_type to its imports", Naming("k_const, a_node"));
		Harness.Fails("constant 'Top' is declared in const/k_const.yaml, which this file does not import; add k_const to its imports", Naming("units_type, a_node"));
		Harness.Fails("node a's enum 'a.Mode' is declared in node/a_node.yaml, which this file does not import; add a_node to its imports", Naming("units_type, k_const"));
	}

	[TestMethod]
	public void AnImportsImportsAreSeenToo()
	{
		Harness.Clean(Harness.Model("dispatch: [{ calc: C }]\n", ("C_calc.yaml", "name: C\nimports: [Pose_struct]\noutputs: [{ name: Height, type: Meters }]\n"),
			("Pose_struct.yaml", "name: Pose\nimports: [units_type]\nmembers: [{ name: Height, type: Meters }]\n"), ("units_type.yaml", Units)));
	}

	[TestMethod]
	public void AServiceIsSeenThroughTheServicesFileItsNamerImports()
	{
		Harness.Fails("service 'S' is declared in svc/net_svc.yaml, which this file does not import; add net_svc to its imports",
			Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Harness.Share("a_to_b", "100_000_000", "{ name: Count, type: u8 }", more: "imports: []\n")));
		Harness.Fails("service 'Telemetry', which a console goes on unless it names another, is declared in svc/net_svc.yaml, which this file does not import", Harness.Model("console: true\nimports: []\n"));
	}

	[TestMethod]
	public void ALoneRenderReadsOnlyWhatTheFileImports()
	{
		(string, string)[] Files(string imports) => new[] { ("units_type.yaml", Units + "imports: []\n"), ("net_svc.yaml", Harness.Services + "imports: []\n"), Harness.Share("a_to_b", "100_000_000", "{ name: Height, type: Meters }", more: $"imports: [{imports}]\n") };
		(_, Diagnostics diagnostics) = Harness.Render("a_to_b_share.yaml", Files("net_svc"));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.StartsWith("'Meters' is not a type")), string.Join("\n", diagnostics.Errors));

		(GeneratorResult result, diagnostics) = Harness.Render("a_to_b_share.yaml", Files("net_svc, units_type"));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "t/message/a_to_b.h" }, result.Files.Keys.ToArray());
	}
}
