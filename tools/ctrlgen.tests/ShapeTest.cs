using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Ctrlgen.Tests;

//Each kind of file's properties come from one table, which the reader takes and ctrlgen --schemas writes as JSON Schema; the schemas tools/schemas holds are the ones it writes, and CTRLGEN_GOLDEN=update rewrites them.
[TestClass]
public class ShapeTest
{
	[TestMethod]
	public void EachKindsSchemaTakesTheReadersPropertiesAndNeedsTheOnesItMust()
	{
		JsonNode node = JsonNode.Parse(Shapes.Schema(Kinds.Node));
		CollectionAssert.AreEqual(Shapes.Node.Keys.Append("imports").ToArray(), node["properties"].AsObject().Select(i => i.Key).ToArray());
		CollectionAssert.AreEqual(new[] { "name", "period" }, node["required"].AsArray().Select(i => (string)i).ToArray());
		Assert.AreEqual(false, (bool)node["additionalProperties"]);
		Assert.AreEqual("array", (string)node["properties"]["dispatch"]["type"]);
		CollectionAssert.AreEqual(Shapes.Step.Keys, node["properties"]["dispatch"]["items"]["properties"].AsObject().Select(i => i.Key).ToArray());
		Harness.Fails("'speed' is not one of a node's properties: " + string.Join(", ", Shapes.Node.Keys), ("a_node.yaml", "name: a\nperiod: 100_000_000\nspeed: 3\n"));
	}

	[TestMethod]
	public void TheSchemasToolsHoldsAreTheOnesCtrlgenWrites()
	{
		string dir = Path.Combine(Harness.Root(), "tools", "schemas");
		foreach (FileKind kind in Kinds.All)
		{
			string path = Path.Combine(dir, $"{kind.Suffix}.schema.json");
			if (System.Environment.GetEnvironmentVariable("CTRLGEN_GOLDEN") == "update")
			{
				Directory.CreateDirectory(dir);
				File.WriteAllText(path, Shapes.Schema(kind));
				continue;
			}
			Assert.IsTrue(File.Exists(path), $"no {path}; rerun with CTRLGEN_GOLDEN=update");
			Assert.AreEqual(Shapes.Schema(kind), File.ReadAllText(path), $"{path} is stale; rerun with CTRLGEN_GOLDEN=update");
		}
	}
}
