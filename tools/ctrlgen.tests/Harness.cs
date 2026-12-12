using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//Runs the generator over in-memory model files, as ctrlgen would over a directory of them.
internal static class Harness
{
	//The base nodes a test adds to, each in a file of its own: a and b, each running a calc, whose physical nodes are a1 and b1, with the properties a test adds to each.
	internal static (string, string)[] Nodes(string a = "", string b = "") => new[] { ("a_node.yaml", Node("a", "10_000_000", "A", a)), ("b_node.yaml", Node("b", "20_000_000", "B", b)) };

	//A node's file: its name and period, the properties a test adds in YAML, and its own calc, which its dispatch runs after any steps those list but before the first telemetry or share it sends.
	internal static string Node(string name, string period, string calc, string more = "")
	{
		string own = $"{{ calc: {calc} }}";
		string text = $"name: {name}\nperiod: {period}\n{more}";
		Match block = Regex.Match(text, @"(?m)^dispatch:\n((?:[ \t].*\n?)*)");
		if (block.Success)
		{
			Match send = Regex.Match(block.Groups[1].Value, @"(?m)^  - (telemetry|share_tx):");
			int at = send.Success ? block.Groups[1].Index + send.Index : block.Index + block.Length;
			return text.Insert(at, (text[at - 1] == '\n' ? "" : "\n") + $"  - {own}\n");
		}
		Match inline = Regex.Match(text, @"(?m)^dispatch: \[(.*)\]$");
		if (inline.Success)
		{
			string steps = inline.Groups[1].Value;
			Match send = Regex.Match(steps, @"\{ (telemetry|share_tx):");
			steps = send.Success ? steps.Insert(send.Index, $"{own}, ") : $"{steps}, {own}";
			return text.Remove(inline.Index, inline.Length).Insert(inline.Index, $"dispatch: [{steps}]");
		}
		return text + $"dispatch: [{own}]\n";
	}

	//A node's properties with a step first in their dispatch, which they are given when they list none.
	internal static string First(string more, string step) =>
		Regex.IsMatch(more, @"(?m)^dispatch: \[") ? Regex.Replace(more, @"(?m)^dispatch: \[", $"dispatch: [{step}, ") : more + $"dispatch: [{step}]\n";

	//The base nodes' calcs: a's writes Baro.Altitude and Count, and b's writes Seen.
	internal static readonly (string, string)[] Calcs =
	{
		("A_calc.yaml", "name: A\noutputs:\n  - { name: Baro.Altitude, type: f32 }\n  - { name: Count, type: u8, default: 3 }\n"),
		("B_calc.yaml", "name: B\noutputs:\n  - { name: Seen, type: bool }\n")
	};

	//A node a of its own running one calc W, with any more properties in a's file and what W binds, and the calc's properties.
	internal static (string, string)[] Lone(string calc, string more = "", string bind = "")
	{
		string own = bind.Length == 0 ? "" : "dispatch:\n  - calc: W\n    bind:\n" + string.Concat(bind.Split('\n', System.StringSplitOptions.RemoveEmptyEntries).Select(i => $"      {i}\n"));
		string node = own.Length == 0 ? Node("a", "100_000_000", "W", more) : $"name: a\nperiod: 100_000_000\n{more}{own}";
		return new[] { ("a_node.yaml", node), ("W_calc.yaml", "name: W\n" + calc) };
	}

	//A model of the base nodes, the services and more files.
	internal static (string, string)[] Model(params (string, string)[] files) => Model("", "", files);

	//A model of the base nodes with properties added to a's file, the services and more files.
	internal static (string, string)[] Model(string a, params (string, string)[] files) => Model(a, "", files);

	//A model of the base nodes with properties added to a's and b's files, the services and more files.
	internal static (string, string)[] Model(string a, string b, params (string, string)[] files) =>
		Nodes(a, b).Append(("net_svc.yaml", Services)).Concat(Calcs).Concat(files).ToArray();

	//A share's file: its name, which says its route, its period, its devices in YAML, each { name, type }, and any more properties.
	internal static (string, string) Share(string name, string period, string devices, string more = "") =>
		($"{name}_share.yaml", $"name: {name}\nperiod: {period}\n{more}devices: [{devices}]\n");

	//A field the operator may override as a frame's devices, in YAML: the field, what its writer wrote and the operator's value, then whether the operator overrides it, a bool, so last.
	internal static string Overridden(string name, string type) =>
		$"{{ name: {name}, type: {type} }}, {{ name: {name}_ctrl, type: {type} }}, {{ name: {name}_operator, type: {type} }}, {{ name: {name}_override, type: bool }}";

	//A telemetry's file, alike a share's but on the Telemetry service unless it names another.
	internal static (string, string) Telem(string name, string period, string devices, string service = "Telemetry", string more = "") =>
		($"{name}_telem.yaml", $"name: {name}\nperiod: {period}\nservice: {service}\n{more}devices: [{devices}]\n");

	//Three multicast services a test's telemetry and commands go on, S, Telemetry and C, and one each way between every two of a1, a2, b1 and b2, which a share between them goes on.
	internal static readonly string Services = "services:\n  - { name: S, address: 239.255.1.1, port: 40000 }\n  - { name: Telemetry, address: 239.255.1.2, port: 40001 }\n  - { name: C, address: 239.255.1.3, port: 40002 }\n" + Routes(41000, "a1", "a2", "b1", "b2");

	//The base services with one's properties replaced by those given, as shared: true for shared memory.
	internal static string ServicesWith(string name, string properties) => Regex.Replace(Services, $@"\{{ name: {name}, [^}}]*\}}", $"{{ name: {name}, {properties} }}");

	//A services file's entries for a share each way between every two of the physical nodes given, <sender>_to_<receiver>, each a multicast group on a port of its own from the one given.
	internal static string Routes(int port, params string[] nodes) =>
		string.Concat(nodes.SelectMany(i => nodes.Where(j => j != i).Select(j => $"{i}_to_{j}")).Select((name, k) => $"  - {{ name: {name}, address: 239.255.2.1, port: {port + k} }}\n"));

	//A manifest listing one physical node of each node the files define, in their order, for a test that brings none of its own.
	private static IEnumerable<(string Name, string Text)> Manifest((string Name, string Text)[] files)
	{
		if (files.Any(i => i.Name.EndsWith("_manifest.yaml")))
			return Enumerable.Empty<(string Name, string Text)>();
		IEnumerable<string> nodes = files.Where(i => i.Name.EndsWith("_node.yaml")).Select(i => i.Name[..^"_node.yaml".Length]).Distinct();
		return new[] { ("Test_manifest.yaml", "vehicle: Test\nnodes:\n" + string.Concat(nodes.Select(i => $"  - node: {i}\n    name: {i}1\n"))) };
	}

	//The files with each machine or commands file no node lists listed by a, as a test means by giving it: a machine first in a's dispatch, in the order given, so it runs before a's calcs.
	private static (string Name, string Text)[] Listed((string Name, string Text)[] files)
	{
		List<(string Name, string Text)> listed = files.ToList();
		int at = listed.FindIndex(i => i.Name == "a_node.yaml");
		if (at < 0)
			return listed.ToArray();

		List<string> machines = new();
		foreach ((string name, _) in files.Where(i => i.Name.EndsWith("_sm.yaml") || i.Name.EndsWith("_cmd.yaml")))
		{
			bool machine = name.EndsWith("_sm.yaml");
			string own = Path.GetFileName(name);
			string defined = own[..own.LastIndexOf('_')];
			string pattern = machine ? $@"\bmachine: {defined}\b" : $@"(?m)^commands: .*\b{defined}\b";
			if (files.Any(i => i.Name.EndsWith("_node.yaml") && Regex.IsMatch(i.Text, pattern)))
				continue;

			if (machine)
			{
				machines.Add(defined);
				continue;
			}
			string file = listed[at].Text;
			Match period = Regex.Match(file, @"(?m)^period: .*\n");
			listed[at] = (listed[at].Name, file.Insert(period.Index + period.Length, $"commands: {defined}\n"));
		}

		if (machines.Count > 0)
		{
			string file = listed[at].Text;
			Match block = Regex.Match(file, @"(?m)^dispatch:\n");
			Match inline = Regex.Match(file, @"(?m)^dispatch: \[");
			file = block.Success
				? file.Insert(block.Index + block.Length, string.Concat(machines.Select(i => $"  - machine: {i}\n")))
				: file.Insert(inline.Index + inline.Length, string.Concat(machines.Select(i => $"{{ machine: {i} }}, ")));
			listed[at] = (listed[at].Name, file);
		}
		return listed.ToArray();
	}

	//The files with each node that runs a calc or machine and names no commands block given one of its own, <node>_ops, on a service of their own, Ops, as a node writing a field the operator may override takes commands; one that names its own keeps it.
	internal static (string Name, string Text)[] Operated((string Name, string Text)[] files)
	{
		List<(string Name, string Text)> operated = new();
		foreach ((string name, string text) in files)
		{
			if (!name.EndsWith("_node.yaml") || !Regex.IsMatch(text, @"(?m)^name: \w+") || !Regex.IsMatch(text, @"\b(calc|machine): ") || Regex.IsMatch(text, "(?m)^commands:"))
			{
				operated.Add((name, text));
				continue;
			}
			string node = Regex.Match(text, @"(?m)^name: (\w+)").Groups[1].Value;
			operated.Add((name, (text.EndsWith('\n') ? text : text + "\n") + $"commands: {node}_ops\n"));
			operated.Add(($"{node}_ops_cmd.yaml", $"name: {node}_ops\nimports: [ops_svc]\nservice: Ops\n"));
		}
		if (operated.Count > files.Length)
			operated.Add(("ops_svc.yaml", "services: [{ name: Ops, address: 239.255.9.1, port: 49001 }]\n"));
		return operated.ToArray();
	}

	//The files with each that lists no imports importing every services, constants, types, enum, struct and node file the test gives, so a test names what it likes; one that lists its own tests them.
	private static (string Name, string Text)[] Imported((string Name, string Text)[] files)
	{
		string[] declaring = files.Select(i => i.Name).Where(i => Kinds.Of(Path.GetFileName(i)) is { Importable: true }).Select(i => Path.GetFileName(i)[..^5]).Distinct().ToArray();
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
		FileKind kind = Kinds.Of(Path.GetFileName(name));
		return name.Contains('/') || kind == null || kind == Kinds.Manifest ? name : $"{kind.Suffix}/{name}";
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
		files = Imported(Operated(Listed(files)).Concat(Manifest(files)).ToArray());
		string manifest = files.First(i => i.Name.EndsWith("_manifest.yaml")).Name;
		GeneratorResult result = Generator.Run(Tree(files), PathOf(manifest), "t", Generator.DefaultMtu, diagnostics);
		return (result, diagnostics);
	}

	//Renders one of the files alone, as ctrlgen does a file that is not a manifest, reading only what it names.
	internal static (GeneratorResult Result, Diagnostics Diagnostics) Render(string file, params (string Name, string Text)[] files)
	{
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(Tree(Imported(files)), PathOf(file), "t", Generator.DefaultMtu, diagnostics);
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

	//The repository's root, the first folder above the tests' that holds test.sh.
	internal static string Root()
	{
		for (DirectoryInfo at = new(System.AppContext.BaseDirectory); at != null; at = at.Parent)
		{
			if (File.Exists(Path.Combine(at.FullName, "test.sh")))
				return at.FullName;
		}
		throw new System.InvalidOperationException("no test.sh above the tests");
	}
}
