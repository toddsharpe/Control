using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//The command line: ctrlgen <file> -o <out-dir> -n <namespace> [--mtu <bytes>], which generates the vehicle a manifest lists, renders the files a node names, or renders one file that stands alone; --telem, --share, --cmd or --calc before the file says which kind it must be.
public static class Program
{
	//The switch that names the kind of the one file a render stands alone on.
	private static readonly Dictionary<string, string> Standalone = new()
	{
		["--telem"] = "telem",
		["--share"] = "share",
		["--cmd"] = "cmd",
		["--calc"] = "calc"
	};

	public static int Main(string[] args)
	{
		string file = null;
		string expected = null;
		string outDir = null;
		string ns = null;
		int mtu = Generator.DefaultMtu;
		for (int i = 0; i < args.Length; i++)
		{
			string arg = args[i];
			bool more = i + 1 < args.Length;
			if ((arg == "-o" || arg == "--out") && more)
				outDir = args[++i];
			else if ((arg == "-n" || arg == "--namespace") && more)
				ns = args[++i];
			else if (arg == "--mtu" && more && int.TryParse(args[++i], out int bytes))
				mtu = bytes;
			else if (Standalone.TryGetValue(arg, out string named) && more && file == null)
				(expected, file) = (named, args[++i]);
			else if (!arg.StartsWith('-') && file == null)
				file = arg;
			else
				return Usage($"unexpected '{arg}'");
		}

		if (file == null || outDir == null || ns == null)
			return Usage("a file, -o and -n are all needed");
		if (!Regex.IsMatch(ns, "^[A-Z][A-Za-z0-9]*$"))
			return Usage($"namespace '{ns}' is not PascalCase: a capital letter, then letters and digits");

		Diagnostics diagnostics = new();
		//The namespace is PascalCase and its folder lowercase, so -n Demo writes build/gen/demo.
		string root = Path.Combine(outDir, ns.ToLowerInvariant());
		if (!Expander.Locate(file, out string configs, out string path, diagnostics))
			return Failed(diagnostics, file);
		string kind = Expander.KindOf(Path.GetFileName(path));
		if (expected != null && kind != expected)
			return Usage($"'{file}' is not a {Expander.Describe(expected)} file, <name>_{expected}.yaml");

		DiskFiles files = new(configs, Path.Combine(root, "configs"));
		if (kind != "manifest")
			return Render(files, path, file, outDir, ns, mtu);

		GeneratorResult result = Generator.Run(files, path, ns, mtu, diagnostics);
		if (diagnostics.Failed)
			return Failed(diagnostics, file);

		foreach ((string output, string text) in result.Files)
			Files.WriteIfChanged(Path.Combine(outDir, output), text);
		RemoveStale(root, result.Files.Keys.Select(i => Path.GetFullPath(Path.Combine(outDir, i))).ToHashSet());
		RenderGraphs(result.Files.Keys.Where(i => i.EndsWith(".dot")).Select(i => Path.Combine(outDir, i)));

		Model model = result.Model;
		string vehicle = model.Vehicle == null ? "no vehicle" : $"vehicle {model.Vehicle.Name}";
		Console.WriteLine($"ctrlgen: {ns}: {vehicle}, {model.Nodes.Count} physical nodes of {model.Definitions.Count} nodes, {model.Calcs.Count} calcs ({model.Nodes.Sum(i => i.Calcs.Count)} instances), {model.Messages.Count} messages, {model.Machines.Count()} machines, {model.Nodes.Sum(i => i.Commands.Count)} commands");
		return 0;
	}

	//Renders a file that stands alone, a telemetry, share, commands block or calc, or each one a node names, to the header the whole vehicle writes for it, from what their imports declare.
	private static int Render(DiskFiles files, string path, string file, string outDir, string ns, int mtu)
	{
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(files, path, ns, mtu, diagnostics);
		if (!diagnostics.Failed && result.Files.Count == 0)
			diagnostics.Error(null, $"'{file}' names nothing to render: a telemetry, share, commands block or calc renders, and a node renders those it names");
		if (diagnostics.Failed)
			return Failed(diagnostics, file);

		foreach ((string output, string text) in result.Files)
		{
			Files.WriteIfChanged(Path.Combine(outDir, output), text);
			Console.WriteLine($"ctrlgen: {ns}: {output}");
		}
		return 0;
	}

	private static int Failed(Diagnostics diagnostics, string file)
	{
		foreach (Diagnostic diagnostic in diagnostics.Errors)
			Console.Error.WriteLine(diagnostic);
		Console.Error.WriteLine($"ctrlgen: {diagnostics.Errors.Count} error{(diagnostics.Errors.Count == 1 ? "" : "s")} in {file}");
		return 1;
	}

	private static int Usage(string problem)
	{
		Console.Error.WriteLine($"ctrlgen: {problem}");
		Console.Error.WriteLine("usage: ctrlgen [--telem|--share|--cmd|--calc] <file> -o <out-dir> -n <namespace> [--mtu <bytes>]");
		return 2;
	}

	//Deletes what an earlier run generated and this one did not, such as a renamed node's headers, keeping the expanded configs.
	private static void RemoveStale(string root, HashSet<string> keep)
	{
		string configs = Path.GetFullPath(Path.Combine(root, "configs")) + Path.DirectorySeparatorChar;
		foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
		{
			string full = Path.GetFullPath(file);
			if (keep.Contains(full) || full.StartsWith(configs) || full.EndsWith(".pdf"))
				continue;
			File.Delete(full);
		}
	}

	//Draws each machine's diagram as a PDF beside its .dot when Graphviz is installed, as Orion does; without it the .dot is enough.
	private static void RenderGraphs(IEnumerable<string> dots)
	{
		string dot = Environment.GetEnvironmentVariable("GRAPHVIZ_DOT") ?? "dot";
		foreach (string path in dots)
		{
			string pdf = Path.ChangeExtension(path, ".pdf");
			if (File.Exists(pdf) && File.GetLastWriteTimeUtc(pdf) >= File.GetLastWriteTimeUtc(path))
				continue;

			try
			{
				using Process process = Process.Start(new ProcessStartInfo(dot, $"-Tpdf \"{path}\" -o \"{pdf}\"") { UseShellExecute = false, RedirectStandardError = true });
				process.WaitForExit();
			}
			catch (System.ComponentModel.Win32Exception)
			{
				return;
			}
		}
	}
}
