using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Tests;

//Runs the generator over in-memory model files, as ctrlgen would over a directory of them.
internal static class Harness
{
	//The smallest model a test adds to: two nodes and the ground.
	internal const string Nodes = "node a 100Hz\nf32 Baro.Altitude\nu8 Count = 3\n\nnode b 50Hz\nbool Seen\n\nnode ground 10Hz\n";

	//The base nodes with lines added to a's and b's blocks, such as the telemetry and shares each lists.
	internal static string NodesWith(string a = "", string b = "") => $"node a 100Hz\n{a}f32 Baro.Altitude\nu8 Count = 3\n\nnode b 50Hz\n{b}bool Seen\n\nnode ground 10Hz\n";

	//A model of the base nodes, the services and more files.
	internal static (string, string)[] Model(params (string, string)[] files) => Model("", "", files);

	//A model of the base nodes with lines added to a's block, the services and more files.
	internal static (string, string)[] Model(string a, params (string, string)[] files) => Model(a, "", files);

	//A model of the base nodes with lines added to a's and b's blocks, the services and more files.
	internal static (string, string)[] Model(string a, string b, params (string, string)[] files) =>
		new[] { ("nodes.node", NodesWith(a, b)), ("net.svc", Services) }.Concat(files).ToArray();

	//Three multicast services a test's shares and commands go on.
	internal const string Services = "service S 239.255.1.1:40000\nservice Telemetry 239.255.1.2:40001\nservice C 239.255.1.3:40002\n";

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

	//A model of the base nodes and services and one more file.
	internal static (string, string)[] With(string name, string text) => new[] { ("nodes.node", Nodes), ("net.svc", Services), (name, text) };
}
