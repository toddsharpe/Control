using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//The command line: ctrlgen <configs-dir> -o <out-dir> -n <namespace> [--mtu <bytes>].
public static class Program
{
	public static int Main(string[] args)
	{
		string modelDir = null;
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
			else if (!arg.StartsWith('-') && modelDir == null)
				modelDir = arg;
			else
				return Usage($"unexpected '{arg}'");
		}

		if (modelDir == null || outDir == null || ns == null)
			return Usage("a configs directory, -o and -n are all needed");
		if (!Regex.IsMatch(ns, "^[a-z][a-z0-9_]*$"))
			return Usage($"namespace '{ns}' is not lowercase letters, digits and underscores");

		Diagnostics diagnostics = new();
		string root = Path.Combine(outDir, ns);
		List<SourceFile> sources = Expander.Load(modelDir, Path.Combine(root, "configs"), diagnostics);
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
		Console.WriteLine($"ctrlgen: {ns}: {model.Nodes.Count} nodes, {model.Calcs.Count} calcs, {model.Messages.Count} messages, {model.Machines.Count()} machines, {model.Nodes.Sum(i => i.Commands.Count)} commands");
		return 0;
	}

	private static int Usage(string problem)
	{
		Console.Error.WriteLine($"ctrlgen: {problem}");
		Console.Error.WriteLine("usage: ctrlgen <configs-dir> -o <out-dir> -n <namespace> [--mtu <bytes>]");
		return 2;
	}

	//Deletes what an earlier run generated and this one did not, such as a renamed node's headers, keeping the expanded configs.
	private static void RemoveStale(string root, HashSet<string> keep)
	{
		string expanded = Path.GetFullPath(Path.Combine(root, "configs")) + Path.DirectorySeparatorChar;
		foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
		{
			string full = Path.GetFullPath(file);
			if (keep.Contains(full) || full.StartsWith(expanded) || full.EndsWith(".pdf"))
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
