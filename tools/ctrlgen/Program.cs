using System;
using System.CommandLine;
using ctrlgen;
using ctrlgen.Phases;

public static class Program
{
	public static int Main(string[] args)
	{
		Argument<string> file = new("file")
		{
			Description = "The vehicle's manifest, <vehicle>_manifest.yaml, which names everything else the model holds; or one other file of a model, to render that file alone."
		};
		Option<string> output = new("--out", "-o")
		{
			Description = "The directory the generated code goes in, under a folder named for the namespace and in it one named for the model's folder, what a vehicle takes from its company in it under the namespace's name again; one file rendered alone is printed when this is left out."
		};
		Option<string> ns = new("--namespace", "-n")
		{
			Description = "The namespace the generated code goes in.",
			Required = true
		};
		Option<string> service = new("--service")
		{
			Description = "The service a share file rendered alone rides, <sender>_to_<receiver>, which says whether it goes by socket or through shared memory."
		};

		Option<string> side = new("--side")
		{
			Description = "The end of a share file rendered alone to render, tx for its sender or rx for its receiver; left out, it renders both."
		};
		side.AcceptOnlyFromAmong("tx", "rx");

		RootCommand root = new("Generates a vehicle's code from its model, or one file's.") { file, output, ns, service, side };
		root.SetAction(result => Generate(result.GetValue(file), result.GetValue(output), result.GetValue(ns), result.GetValue(service), result.GetValue(side) switch { "tx" => Side.Tx, "rx" => Side.Rx, _ => null }));
		ParseResult parsed = root.Parse(args);
		int code = parsed.Invoke();
		return parsed.Errors.Count > 0 ? 2 : code;
	}

	private static int Generate(string file, string output, string ns, string service, Side? side)
	{
		if (!Spelling.Identifier(ns))
		{
			Console.Error.WriteLine($"ctrlgen: namespace '{ns}' is not a name: a letter, then letters, digits and underscores");
			return 2;
		}
		if (Spelling.Reserved(ns))
		{
			Console.Error.WriteLine($"ctrlgen: namespace '{ns}': {Spelling.Taken(ns)}");
			return 2;
		}

		Result result = Pipeline.Run(file, ns, service, side, null);
		foreach (Problem problem in result.Problems)
			Console.Error.WriteLine(problem);
		if (result.Failed != null)
		{
			Console.Error.WriteLine($"ctrlgen: {result.Problems.Count} error{(result.Problems.Count == 1 ? "" : "s")} in {file}, found by {result.Failed}");
			return 1;
		}
		if (result.Alone != null && output == null)
		{
			Console.Out.Write(result.Files[result.Alone]);
			return 0;
		}
		if (output == null)
		{
			Console.Error.WriteLine("ctrlgen: a vehicle's code is many files; say where they go with --out");
			return 2;
		}
		(int written, int removed) = Emit.Save(result.Files, output, result.Alone == null ? result.Folder : null);
		Console.WriteLine(result.Alone != null
			? $"ctrlgen: {ns}: {result.Alone}, {(written == 1 ? "written" : "unchanged")}"
			: $"ctrlgen: {ns}: vehicle {result.Vehicle.Name}, {result.Vehicle.Nodes.Count} physical nodes, {result.Files.Count} files, {written} written, {removed} removed");
		return 0;
	}
}
