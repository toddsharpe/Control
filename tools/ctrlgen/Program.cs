using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Ctrlgen;

//The command line: ctrlgen <file> -o <out-dir> generates a manifest's vehicle or renders a node's or one file's headers; --budget works out link budgets, --schemas writes the JSON Schemas, and --version says which release it is.
public static class Program
{
	//What a command line asks for, once its arguments are read.
	private sealed class Options
	{
		//The file to start from, and with a switch such as --telem before it the kind it must be.
		public string File;
		public FileKind Expected;

		public string OutDir;

		public string Namespace;

		//The languages --lang names, a comma between them, or null for the first.
		public string Languages;

		public bool Budget;

		public int Mtu = Generator.DefaultMtu;
	}

	public static int Main(string[] args)
	{
		if (args.Length == 2 && args[0] == "--schemas")
			return Schemas(args[1]);
		if (args.Length == 1 && args[0] == "--version")
		{
			Console.WriteLine($"ctrlgen {typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}");
			return 0;
		}

		Options options = new();
		string unexpected = Read(args, options);
		if (unexpected != null)
			return Usage($"unexpected '{unexpected}'");
		if (options.Budget && options.File != null)
			return Budgets(options);
		if (options.File == null || options.OutDir == null)
			return Usage("a file and -o are needed");
		return Generate(options);
	}

	//Reads the arguments into options, returning the first one it could not place, or null when it placed them all.
	private static string Read(string[] args, Options options)
	{
		for (int i = 0; i < args.Length; i++)
		{
			string arg = args[i];
			bool more = i + 1 < args.Length;
			FileKind standalone = Kinds.Standalone.FirstOrDefault(k => arg == $"--{k.Suffix}");
			if ((arg == "-o" || arg == "--out") && more)
				options.OutDir = args[++i];
			else if ((arg == "-n" || arg == "--namespace") && more)
				options.Namespace = args[++i];
			else if (arg == "--lang" && more)
				options.Languages = args[++i];
			else if (arg == "--budget")
				options.Budget = true;
			else if (arg == "--mtu" && more && int.TryParse(args[++i], out int bytes))
				options.Mtu = bytes;
			else if (standalone != null && more && options.File == null)
				(options.Expected, options.File) = (standalone, args[++i]);
			else if (!arg.StartsWith('-') && options.File == null)
				options.File = arg;
			else
				return arg;
		}
		return null;
	}

	//Generates a manifest's whole vehicle, or renders a node's or one file's headers, into the out-dir.
	private static int Generate(Options options)
	{
		List<ILanguage> languages = new();
		foreach (string name in (options.Languages ?? Languages.All[0].Name).Split(','))
		{
			ILanguage language = Languages.Find(name);
			if (language == null)
				return Usage($"no language '{name}'; ctrlgen writes {string.Join(", ", Languages.All.Select(i => i.Name))}");
			languages.Add(language);
		}

		Diagnostics diagnostics = new();
		if (!Locate(options, diagnostics, out string configs, out string path, out FileKind kind, out int status))
			return status;
		string ns = options.Namespace ?? (kind == Kinds.Manifest ? Vehicle(Path.Combine(configs, path)) : null);
		if (ns == null)
			return Usage(kind == Kinds.Manifest ? "the manifest names no vehicle, so -n names the namespace" : "a render of one file needs -n, the namespace its headers go in");
		if (ns.Length == 0 || !char.IsAsciiLetterUpper(ns[0]) || !ns.All(char.IsAsciiLetterOrDigit))
			return Usage($"namespace '{ns}' is not PascalCase: a capital letter, then letters and digits");

		//The namespace is PascalCase and its folder lowercase, so -n Demo writes build/gen/demo.
		string root = Path.Combine(options.OutDir, ns.ToLowerInvariant());
		DiskFiles files = new(configs, Path.Combine(root, "configs"));
		if (kind != Kinds.Manifest)
			return Render(files, path, options, ns, languages);

		GeneratorResult result = Generator.Run(files, path, ns, options.Mtu, diagnostics, languages);
		if (diagnostics.Failed)
			return Failed(diagnostics, options.File);

		foreach ((string output, string text) in result.Files)
			Files.WriteIfChanged(Path.Combine(options.OutDir, output), text);
		RemoveStale(root, result.Files.Keys.Select(i => Path.GetFullPath(Path.Combine(options.OutDir, i))).ToHashSet());
		DrawGraphs(result.Files.Keys.Where(i => i.EndsWith(".dot")).Select(i => Path.Combine(options.OutDir, i)));

		Model model = result.Model;
		string vehicle = model.Vehicle == null ? "no vehicle" : $"vehicle {model.Vehicle.Name}";
		Console.WriteLine($"ctrlgen: {ns}: {vehicle}, {model.Nodes.Count} physical nodes of {model.Definitions.Count(i => !i.Task)} nodes, {model.Tasks.Count()} tasks, {model.Calcs.Count} calcs ({model.Runners.Sum(i => i.Calcs.Count)} instances), {model.Messages.Count} messages, {model.Machines.Count()} machines, {model.Nodes.Sum(i => i.Commands.Count)} commands");
		return 0;
	}

	//Finds the configs the file is under, its path there and its kind, which a switch before it may have said it must be; false with the status to exit with after saying why not.
	private static bool Locate(Options options, Diagnostics diagnostics, out string configs, out string path, out FileKind kind, out int status)
	{
		kind = null;
		status = 0;
		if (!Layout.Locate(options.File, out configs, out path, diagnostics))
		{
			status = Failed(diagnostics, options.File);
			return false;
		}
		kind = Kinds.Of(Path.GetFileName(path));
		if (options.Expected != null && kind != options.Expected)
		{
			status = Usage($"'{options.File}' is not a {options.Expected.Called} file, <name>_{options.Expected.Suffix}.yaml");
			return false;
		}
		return true;
	}

	//Renders a file that stands alone, a telemetry, share, commands block or calc, or each one a node names, to the header the whole vehicle writes for it, from what their imports declare.
	private static int Render(DiskFiles files, string path, Options options, string ns, IReadOnlyList<ILanguage> languages)
	{
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(files, path, ns, options.Mtu, diagnostics, languages);
		if (!diagnostics.Failed && result.Files.Count == 0)
			diagnostics.Error(null, $"'{options.File}' names nothing to render: a telemetry, share, commands block or calc renders, and a node renders those it names");
		if (diagnostics.Failed)
			return Failed(diagnostics, options.File);

		foreach ((string output, string text) in result.Files)
		{
			Files.WriteIfChanged(Path.Combine(options.OutDir, output), text);
			Console.WriteLine($"ctrlgen: {ns}: {output}");
		}
		return 0;
	}

	//Works out each limited service's link budget, every physical node's frames from a manifest and each frame once from any other file, failing past a limit; *.gen files expand into a folder it removes.
	private static int Budgets(Options options)
	{
		Diagnostics diagnostics = new();
		if (!Locate(options, diagnostics, out string configs, out string path, out FileKind kind, out int status))
			return status;

		string expand = Path.Combine(Path.GetTempPath(), $"ctrlgen-budget-{Guid.NewGuid():N}");
		try
		{
			Declarations declarations = Loader.Load(new DiskFiles(configs, expand), path, diagnostics);
			string ns = options.Namespace ?? "Budget";
			Model model = kind == Kinds.Manifest
				? Analyzer.Vehicle(declarations, ns, options.Mtu, Languages.Default, diagnostics)
				: Analyzer.Standalone(declarations, ns, options.Mtu, Languages.Default, diagnostics);
			if (diagnostics.Failed)
				return Failed(diagnostics, options.File);

			List<string> over = new();
			Console.Write(Budget.Report(model, kind == Kinds.Manifest, over));
			foreach (string line in over)
				Console.Error.WriteLine($"ctrlgen: {line}");
			return over.Count == 0 ? 0 : 1;
		}
		finally
		{
			if (Directory.Exists(expand))
				Directory.Delete(expand, true);
		}
	}

	//Writes <kind>.schema.json per kind of model file, which an editor's YAML support checks and completes <name>_<kind>.yaml against.
	private static int Schemas(string dir)
	{
		foreach (FileKind kind in Kinds.All)
			Files.WriteIfChanged(Path.Combine(dir, $"{kind.Suffix}.schema.json"), Shapes.Schema(kind));
		Console.WriteLine($"ctrlgen: a JSON Schema per kind of file in {dir}");
		return 0;
	}

	//The vehicle a manifest on disk names, in PascalCase, as the namespace a run without -n writes; null when it is a *.gen or names none.
	private static string Vehicle(string manifest)
	{
		if (!File.Exists(manifest))
			return null;
		Reader reader = new(new Diagnostics());
		reader.Read(new SourceFile(manifest, File.ReadAllText(manifest)));
		string vehicle = reader.Declarations.Vehicles.FirstOrDefault()?.Name;
		return string.IsNullOrEmpty(vehicle) ? null : Node.Pascal(vehicle);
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
		Console.Error.WriteLine($"usage: ctrlgen [{string.Join("|", Kinds.Standalone.Select(i => $"--{i.Suffix}"))}] <file> -o <out-dir> [-n <namespace>] [--lang {string.Join("|", Languages.All.Select(i => i.Name))}] [--mtu <bytes>]");
		Console.Error.WriteLine("       ctrlgen --budget [--telem|--share] <file>");
		Console.Error.WriteLine("       ctrlgen --schemas <dir>");
		Console.Error.WriteLine("       ctrlgen --version");
		return 2;
	}

	//Deletes what an earlier run generated and this one did not, such as a renamed node's headers, keeping the expanded configs and each diagram's PDF.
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
	private static void DrawGraphs(IEnumerable<string> dots)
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
