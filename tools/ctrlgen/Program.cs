using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//The command line: ctrlgen <configs-dir> [--calcs <calcs-dir>] -o <out-dir> -n <namespace> [--mtu <bytes>], or with --telem, --share, --cmd or --calc <file> a render of that one file, the configs directory then optional.
public static class Program
{
	//The switch that renders one file that stands alone, by the extension its file carries.
	private static readonly Dictionary<string, string> Standalone = new()
	{
		["--telem"] = ".telem",
		["--share"] = ".share",
		["--cmd"] = ".cmd",
		["--calc"] = Expander.CalcExtension
	};

	public static int Main(string[] args)
	{
		string modelDir = null;
		string calcsDir = null;
		string outDir = null;
		string ns = null;
		string single = null;
		string extension = null;
		int mtu = Generator.DefaultMtu;
		for (int i = 0; i < args.Length; i++)
		{
			string arg = args[i];
			bool more = i + 1 < args.Length;
			if ((arg == "-o" || arg == "--out") && more)
				outDir = args[++i];
			else if ((arg == "-n" || arg == "--namespace") && more)
				ns = args[++i];
			else if ((arg == "-c" || arg == "--calcs") && more)
				calcsDir = args[++i];
			else if (arg == "--mtu" && more && int.TryParse(args[++i], out int bytes))
				mtu = bytes;
			else if (Standalone.TryGetValue(arg, out string kind) && more && single == null)
				(extension, single) = (kind, args[++i]);
			else if (!arg.StartsWith('-') && modelDir == null)
				modelDir = arg;
			else
				return Usage($"unexpected '{arg}'");
		}

		if (single != null && calcsDir != null)
			return Usage($"{single} renders alone, so it reads no calcs directory");
		if ((modelDir == null && single == null) || outDir == null || ns == null)
			return Usage("a configs directory, -o and -n are all needed");
		if (!Regex.IsMatch(ns, "^[A-Z][A-Za-z0-9]*$"))
			return Usage($"namespace '{ns}' is not PascalCase: a capital letter, then letters and digits");
		if (single != null)
			return Render(single, extension, modelDir, outDir, ns, mtu);

		//The calcs sit beside the configs by default, so a model needs no option to find its own.
		if (calcsDir == null)
		{
			string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelDir).TrimEnd(Path.DirectorySeparatorChar)) ?? ".", "calcs");
			calcsDir = Directory.Exists(sibling) ? Path.GetRelativePath(Environment.CurrentDirectory, sibling) : null;
		}

		Diagnostics diagnostics = new();
		//The namespace is PascalCase and its folder lowercase, so -n Demo writes build/gen/demo.
		string root = Path.Combine(outDir, ns.ToLowerInvariant());
		List<SourceFile> sources = Expander.Load(modelDir, Path.Combine(root, "configs"), diagnostics, calcsDir, Path.Combine(root, "calcs"));
		GeneratorResult result = Generator.Run(sources, ns, mtu, diagnostics);
		if (diagnostics.Failed)
		{
			foreach (Diagnostic diagnostic in diagnostics.Errors)
				Console.Error.WriteLine(diagnostic);
			Console.Error.WriteLine($"ctrlgen: {diagnostics.Errors.Count} error{(diagnostics.Errors.Count == 1 ? "" : "s")} in {modelDir}");
			return 1;
		}

		foreach ((string path, string text) in result.Files)
			Files.WriteIfChanged(Path.Combine(outDir, path), text);
		RemoveStale(root, result.Files.Keys.Select(i => Path.GetFullPath(Path.Combine(outDir, i))).ToHashSet());
		RenderGraphs(result.Files.Keys.Where(i => i.EndsWith(".dot")).Select(i => Path.Combine(outDir, i)));

		Model model = result.Model;
		string vehicle = model.Vehicle == null ? "no vehicle" : $"vehicle {model.Vehicle.Name}";
		Console.WriteLine($"ctrlgen: {ns}: {vehicle}, {model.Nodes.Count} physical nodes of {model.Definitions.Count} nodes, {model.Calcs.Count} calcs ({model.Nodes.Sum(i => i.Calcs.Count)} instances), {model.Messages.Count} messages, {model.Machines.Count()} machines, {model.Nodes.Sum(i => i.Commands.Count)} commands");
		return 0;
	}

	//Renders one file that stands alone, a telemetry, share, commands block or calc, to the header the whole model writes for it, reading from the configs directory, when one is given, only what declares the constants and types it may name.
	private static int Render(string file, string extension, string modelDir, string outDir, string ns, int mtu)
	{
		Diagnostics diagnostics = new();
		string root = Path.Combine(outDir, ns.ToLowerInvariant());
		List<SourceFile> sources = modelDir == null ? new List<SourceFile>() : Expander.LoadDeclaring(modelDir, Path.Combine(root, "configs"), file, diagnostics);
		SourceFile source = Expander.LoadOne(file, extension, Path.Combine(root, extension == Expander.CalcExtension ? "calcs" : "configs"), diagnostics);
		if (source != null)
			sources.Add(source);

		GeneratorResult result = Generator.Standalone(sources, ns, mtu, diagnostics);
		if (!diagnostics.Failed && result.Files.Count == 0)
			diagnostics.Error(new Location(source.Name, 1), $"'{Path.GetFileName(file)}' defines nothing to render");
		if (diagnostics.Failed)
		{
			foreach (Diagnostic diagnostic in diagnostics.Errors)
				Console.Error.WriteLine(diagnostic);
			Console.Error.WriteLine($"ctrlgen: {diagnostics.Errors.Count} error{(diagnostics.Errors.Count == 1 ? "" : "s")} in {file}");
			if (modelDir == null)
				Console.Error.WriteLine("ctrlgen: a file rendered alone finds the constants and types it names in the configs directory given after it");
			return 1;
		}

		foreach ((string path, string text) in result.Files)
		{
			Files.WriteIfChanged(Path.Combine(outDir, path), text);
			Console.WriteLine($"ctrlgen: {ns}: {path}");
		}
		return 0;
	}

	private static int Usage(string problem)
	{
		Console.Error.WriteLine($"ctrlgen: {problem}");
		Console.Error.WriteLine("usage: ctrlgen <configs-dir> [--calcs <calcs-dir>] -o <out-dir> -n <namespace> [--mtu <bytes>]");
		Console.Error.WriteLine("       ctrlgen --telem|--share|--cmd|--calc <file> [<configs-dir>] -o <out-dir> -n <namespace> [--mtu <bytes>]");
		return 2;
	}

	//Deletes what an earlier run generated and this one did not, such as a renamed node's headers, keeping the expanded configs and calcs.
	private static void RemoveStale(string root, HashSet<string> keep)
	{
		string configs = Path.GetFullPath(Path.Combine(root, "configs")) + Path.DirectorySeparatorChar;
		string calcs = Path.GetFullPath(Path.Combine(root, "calcs")) + Path.DirectorySeparatorChar;
		foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
		{
			string full = Path.GetFullPath(file);
			if (keep.Contains(full) || full.StartsWith(configs) || full.StartsWith(calcs) || full.EndsWith(".pdf"))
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
