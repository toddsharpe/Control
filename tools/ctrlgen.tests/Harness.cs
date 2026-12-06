using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//Runs the generator over in-memory model files, as ctrlgen would over a directory of them.
internal static class Harness
{
	//The base nodes a test adds to, each in a file of its own: a and b, each running a calc, and the ground, whose physical nodes are a1, b1 and ground1, with the properties a test adds to a's and b's.
	internal static (string, string)[] Nodes(string a = "", string b = "") => new[] { ("a_node.yaml", Node("a", "100Hz", "A", a)), ("b_node.yaml", Node("b", "50Hz", "B", b)), ("Ground_node.yaml", "name: Ground\nrate: 10Hz\n") };

	//A node's file: its name and rate, the properties a test adds in YAML, and its own calc, which runs after any calcs those list.
	internal static string Node(string name, string rate, string calc, string more = "")
	{
		string own = $"{{ calc: {calc} }}";
		string text = $"name: {name}\nrate: {rate}\n{more}";
		Match block = Regex.Match(text, @"(?m)^calcs:\n((?:[ \t].*\n?)*)");
		if (block.Success)
			return text.Insert(block.Index + block.Length, (text[block.Index + block.Length - 1] == '\n' ? "" : "\n") + $"  - {own}\n");
		Match inline = Regex.Match(text, @"(?m)^calcs: \[(.*)\]$");
		if (inline.Success)
			return text.Remove(inline.Index, inline.Length).Insert(inline.Index, $"calcs: [{inline.Groups[1].Value}, {own}]");
		return text + $"calcs: [{own}]\n";
	}

	//The base nodes' calcs: a's writes Baro.Altitude and Count, and b's writes Seen.
	internal static readonly (string, string)[] Calcs =
	{
		("A_calc.yaml", "name: A\noutputs:\n  - { name: Baro.Altitude, type: f32 }\n  - { name: Count, type: u8, default: 3 }\n"),
		("B_calc.yaml", "name: B\noutputs:\n  - { name: Seen, type: bool }\n")
	};

	//A node a of its own running one calc W, with any more properties in a's file and what W binds, and the calc's properties.
	internal static (string, string)[] Lone(string calc, string more = "", string bind = "")
	{
		string own = bind.Length == 0 ? "" : "calcs:\n  - calc: W\n    bind:\n" + string.Concat(bind.Split('\n', System.StringSplitOptions.RemoveEmptyEntries).Select(i => $"      {i}\n"));
		string node = own.Length == 0 ? Node("a", "10Hz", "W", more) : $"name: a\nrate: 10Hz\n{more}{own}";
		return new[] { ("a_node.yaml", node), ("W_calc.yaml", "name: W\n" + calc) };
	}

	//A model of the base nodes, the services and more files.
	internal static (string, string)[] Model(params (string, string)[] files) => Model("", "", files);

	//A model of the base nodes with properties added to a's file, the services and more files.
	internal static (string, string)[] Model(string a, params (string, string)[] files) => Model(a, "", files);

	//A model of the base nodes with properties added to a's and b's files, the services and more files.
	internal static (string, string)[] Model(string a, string b, params (string, string)[] files) =>
		Nodes(a, b).Append(("net_svc.yaml", Services)).Concat(Calcs).Concat(files).ToArray();

	//A share's file: its name, which says its route, its period, its devices in YAML, each { name, type }, its service and any more properties.
	internal static (string, string) Share(string name, string period, string devices, string service = "S", string more = "") =>
		($"{name}_share.yaml", $"name: {name}\nperiod: {period}\nservice: {service}\n{more}devices: [{devices}]\n");

	//A telemetry's file, alike a share's but on the Telemetry service unless it names another.
	internal static (string, string) Telem(string name, string period, string devices, string service = "Telemetry", string more = "") =>
		($"{name}_telem.yaml", $"name: {name}\nperiod: {period}\nservice: {service}\n{more}devices: [{devices}]\n");

	//Three multicast services a test's shares and commands go on.
	internal const string Services = "services:\n  - { name: S, address: 239.255.1.1, port: 40000 }\n  - { name: Telemetry, address: 239.255.1.2, port: 40001 }\n  - { name: C, address: 239.255.1.3, port: 40002 }\n";

	//A manifest listing one physical node of each node the files define, in their order, for a test that brings none of its own.
	private static IEnumerable<(string Name, string Text)> Manifest((string Name, string Text)[] files)
	{
		if (files.Any(i => i.Name.EndsWith("_manifest.yaml")))
			return Enumerable.Empty<(string Name, string Text)>();
		IEnumerable<string> nodes = files.Where(i => i.Name.EndsWith("_node.yaml")).Select(i => i.Name[..^"_node.yaml".Length]).Distinct();
		return new[] { ("Test_manifest.yaml", "vehicle: Test\nnodes:\n" + string.Concat(nodes.Select(i => $"  - node: {i}\n"))) };
	}

	//The files with each machine or commands file no node lists listed by a, as a test means by giving it.
	private static (string Name, string Text)[] Listed((string Name, string Text)[] files)
	{
		List<(string Name, string Text)> listed = files.ToList();
		int at = listed.FindIndex(i => i.Name == "a_node.yaml");
		foreach ((string name, _) in files.Where(i => i.Name.EndsWith("_sm.yaml") || i.Name.EndsWith("_cmd.yaml")))
		{
			bool machine = name.EndsWith("_sm.yaml");
			string defined = name[..name.LastIndexOf('_')];
			string key = machine ? "machines" : "commands";
			if (at < 0 || files.Any(i => i.Name.EndsWith("_node.yaml") && Regex.IsMatch(i.Text, $@"(?m)^{key}: .*\b{defined}\b")))
				continue;

			string file = listed[at].Text;
			Match existing = Regex.Match(file, $@"(?m)^{key}: (.*)$");
			Match rate = Regex.Match(file, @"(?m)^rate: .*\n");
			if (!existing.Success)
				file = file.Insert(rate.Index + rate.Length, machine ? $"machines: [{defined}]\n" : $"commands: {defined}\n");
			else if (machine)
				file = file.Remove(existing.Index, existing.Length).Insert(existing.Index, $"machines: [{existing.Groups[1].Value.Trim('[', ']')}, {defined}]");
			listed[at] = (listed[at].Name, file);
		}
		return listed.ToArray();
	}

	//The files with each that lists no imports importing every services, constants, types, enum, struct and node file the test gives, so a test names what it likes; one that lists its own tests them.
	private static (string Name, string Text)[] Imported((string Name, string Text)[] files)
	{
		string[] declaring = files.Select(i => i.Name).Where(i => Expander.Importable.Contains(Expander.KindOf(Path.GetFileName(i)))).Select(i => Path.GetFileName(i)[..^5]).Distinct().ToArray();
		return files.Select(i =>
		{
			string own = Path.GetFileName(i.Name)[..^5];
			string[] imports = declaring.Where(j => j != own).ToArray();
			if (imports.Length == 0 || Regex.IsMatch(i.Text, "(?m)^imports:") || !Regex.IsMatch(i.Text, "(?m)^[a-z_]+:"))
				return i;
			return (i.Name, (i.Text.EndsWith('\n') ? i.Text : i.Text + "\n") + $"imports: [{string.Join(", ", imports)}]\n");
		}).ToArray();
	}

	//Where a test's file goes under the configs: in its kind's folder, but a manifest at the top and a path the test gives as it is.
	internal static string PathOf(string name)
	{
		string kind = Expander.KindOf(Path.GetFileName(name));
		return name.Contains('/') || kind == null || kind == "manifest" ? name : $"{kind}/{name}";
	}

	//A test's files as a load reads them, each at its path under the configs, the last given winning.
	internal static MemoryFiles Tree(IEnumerable<(string Name, string Text)> files)
	{
		Dictionary<string, string> tree = new();
		foreach ((string name, string text) in files)
			tree[PathOf(name)] = text;
		return new MemoryFiles(tree);
	}

	internal static (GeneratorResult Result, Diagnostics Diagnostics) Generate(params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		files = Imported(Listed(files).Concat(Manifest(files)).ToArray());
		string manifest = files.First(i => i.Name.EndsWith("_manifest.yaml")).Name;
		GeneratorResult result = Generator.Run(Tree(files), PathOf(manifest), "T", Generator.DefaultMtu, diagnostics);
		return (result, diagnostics);
	}

	//Renders one of the files alone, as ctrlgen does a file that is not a manifest, reading only what it names.
	internal static (GeneratorResult Result, Diagnostics Diagnostics) Render(string file, params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(Tree(Imported(files)), PathOf(file), "T", Generator.DefaultMtu, diagnostics);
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
	internal static (string, string)[] With(string name, string text) => Nodes().Append(("net_svc.yaml", Services)).Concat(Calcs).Append((name, text)).ToArray();
}
