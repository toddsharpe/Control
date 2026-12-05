using System.Collections.Generic;
using System.Linq;

namespace Ctlgen.Tests;

//Runs the generator over in-memory model files, as ctlgen would over a directory of them.
internal static class Harness
{
	//The smallest model a test adds to: two nodes and the ground.
	internal const string Nodes = "node a 100Hz\nf32 Baro.Altitude\nu8 Count = 3\n\nnode b 50Hz\nbool Seen\n\nnode ground 10Hz\n";

	internal static (GeneratorResult Result, Diagnostics Diagnostics) Generate(params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		List<SourceFile> sources = files.Select(i => new SourceFile(i.Name, i.Text)).ToList();
		GeneratorResult result = Generator.Run(sources, "t", Generator.DefaultMtu, diagnostics);
		return (result, diagnostics);
	}

	//Generates, failing the test on any error, and returns the result.
	internal static GeneratorResult Clean(params (string Name, string Text)[] files)
	{
		(GeneratorResult result, Diagnostics diagnostics) = Generate(files);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		return result;
	}

	//Generates and checks some error says what was expected.
	internal static void Fails(string expected, params (string Name, string Text)[] files)
	{
		(GeneratorResult _, Diagnostics diagnostics) = Generate(files);
		string all = string.Join("\n", diagnostics.Errors);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains(expected)), $"expected an error containing \"{expected}\", got:\n{all}");
	}

	//A model of the base nodes and one more file.
	internal static (string, string)[] With(string name, string text) => new[] { ("nodes.node", Nodes), (name, text) };
}
