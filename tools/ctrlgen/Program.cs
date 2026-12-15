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
			Description = "The directory the generated code goes in, under a folder named for the namespace; one file rendered alone is printed when this is left out."
		};
		Option<string> ns = new("--namespace", "-n")
		{
			Description = "The namespace the generated code goes in.",
			Required = true
		};
		Option<int> mtu = new("--mtu")
		{
			Description = "The most bytes a frame may have on a service that sets no max of its own.",
			DefaultValueFactory = _ => Frame.DefaultMtu
		};

		Option<string> service = new("--service")
		{
			Description = "The service a share file rendered alone rides, <sender>_to_<receiver>, which says whether it goes by socket or through shared memory."
		};

		RootCommand root = new("Generates a vehicle's code from its model, or one file's.") { file, output, ns, mtu, service };
		root.SetAction(result => Generate(result.GetValue(file), result.GetValue(output), result.GetValue(ns), result.GetValue(mtu), result.GetValue(service)));
		ParseResult parsed = root.Parse(args);
		int code = parsed.Invoke();
		return parsed.Errors.Count > 0 ? 2 : code;
	}

	private static int Generate(string file, string output, string ns, int mtu, string service)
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
		if (mtu < Frame.HeaderSize || mtu > Frame.DefaultMtu)
		{
			Console.Error.WriteLine($"ctrlgen: --mtu {mtu} is not between {Frame.HeaderSize}, a frame's header, and {Frame.DefaultMtu}, the most a receiver holds");
			return 2;
		}

		Result result = Pipeline.Run(file, ns, mtu, service, null);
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
		(int written, int removed) = Emit.Save(result.Files, output, result.Alone == null);
		Console.WriteLine(result.Alone != null
			? $"ctrlgen: {ns}: {result.Alone}, {(written == 1 ? "written" : "unchanged")}"
			: $"ctrlgen: {ns}: vehicle {result.Vehicle.Name}, {result.Vehicle.Nodes.Count} physical nodes, {result.Files.Count} files, {written} written, {removed} removed");
		return 0;
	}
}
