using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//Runs the generator over in-memory model files, as ctrlgen would over a directory of them.
internal static class Harness
{
	//The smallest model a test adds to: two nodes, each running a calc, and the ground, whose physical nodes are a1, b1 and ground1.
	internal const string Nodes = "node a 100Hz\ncalc A\n\nnode b 50Hz\ncalc B\n\nnode Ground 10Hz\n";

	//The base nodes with lines added to a's and b's blocks, such as the telemetry, shares and calcs each lists, its own calc last.
	internal static string NodesWith(string a = "", string b = "") => $"node a 100Hz\n{a}calc A\n\nnode b 50Hz\n{b}calc B\n\nnode Ground 10Hz\n";

	//The base nodes' calcs: a's writes Baro.Altitude and Count, and b's writes Seen.
	internal static readonly (string, string)[] Calcs = { ("A.calc", "calc A\noutput f32 Baro.Altitude\noutput u8 Count = 3\n"), ("B.calc", "calc B\noutput bool Seen\n") };

	//A node a of its own running one calc W, the calc's lines and any more lines in a's file after its listing.
	internal static (string, string)[] Lone(string calc, string more = "") => new[] { ("a.node", "node a 10Hz\ncalc W\n" + more), ("W.calc", "calc W\n" + calc) };

	//A model of the base nodes, the services and more files.
	internal static (string, string)[] Model(params (string, string)[] files) => Model("", "", files);

	//A model of the base nodes with lines added to a's block, the services and more files.
	internal static (string, string)[] Model(string a, params (string, string)[] files) => Model(a, "", files);

	//A model of the base nodes with lines added to a's and b's blocks, the services and more files.
	internal static (string, string)[] Model(string a, string b, params (string, string)[] files) =>
		new[] { ("nodes.node", NodesWith(a, b)), ("net.svc", Services) }.Concat(Calcs).Concat(files).ToArray();

	//Three multicast services a test's shares and commands go on.
	internal const string Services = "service S 239.255.1.1:40000\nservice Telemetry 239.255.1.2:40001\nservice C 239.255.1.3:40002\n";

	//A manifest listing one physical node of each node the files define, in their order, for a test that brings none of its own.
	private static IEnumerable<(string Name, string Text)> Manifest((string Name, string Text)[] files)
	{
		if (files.Any(i => i.Name.EndsWith(".manifest")))
			return Enumerable.Empty<(string Name, string Text)>();
		IEnumerable<string> nodes = files.SelectMany(i => Regex.Matches(i.Text, @"(?m)^node (\w+) \S*Hz").Select(m => m.Groups[1].Value)).Distinct();
		return new[] { ("test.manifest", "vehicle Test\n" + string.Concat(nodes.Select(i => $"node {i}\n"))) };
	}

	//The files with each node's file listing the machine or commands a file named after the node, as a.sm, defines, as a test means by naming it so.
	private static (string Name, string Text)[] Listed((string Name, string Text)[] files)
	{
		List<(string Name, string Text)> listed = files.ToList();
		foreach ((string name, string text) in files.Where(i => i.Name.EndsWith(".sm") || i.Name.EndsWith(".cmd")))
		{
			Match defined = Regex.Match(text, @"(?m)^(machine|commands) (\w+)");
			if (!defined.Success)
				continue;
			string node = name[..name.LastIndexOf('.')];
			string line = $"{defined.Groups[1].Value} {defined.Groups[2].Value}";
			for (int i = 0; i < listed.Count; i++)
			{
				Match header = Regex.Match(listed[i].Text, $@"(?m)^node {Regex.Escape(node)} \S*Hz\n");
				if (header.Success && !Regex.IsMatch(listed[i].Text, $@"(?m)^{Regex.Escape(line)}$"))
					listed[i] = (listed[i].Name, listed[i].Text.Insert(header.Index + header.Length, line + "\n"));
			}
		}
		return listed.ToArray();
	}

	internal static (GeneratorResult Result, Diagnostics Diagnostics) Generate(params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		files = Listed(files);
		List<SourceFile> sources = files.Concat(Manifest(files)).Select(i => new SourceFile(i.Name, i.Text)).ToList();
		GeneratorResult result = Generator.Run(sources, "T", Generator.DefaultMtu, diagnostics);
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
	internal static (string, string)[] With(string name, string text) => new[] { ("nodes.node", Nodes), ("net.svc", Services) }.Concat(Calcs).Append((name, text)).ToArray();
}
