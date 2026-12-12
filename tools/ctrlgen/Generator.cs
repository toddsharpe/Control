using System.Collections.Generic;

namespace Ctrlgen;

//What one run made: the resolved model and each file's path and text, none when the model had errors.
public sealed record GeneratorResult(Model Model, Dictionary<string, string> Files);

//Runs the five phases over a model's files: parse them into what they declare, build the model from that, add what no file writes, validate the finished model, then generate, each language its files and then what every language shares, model.json and a diagram per machine.
public static class Generator
{
	//The largest UDP payload an Ethernet frame carries unfragmented, which every frame fits unless --mtu says another.
	public const int DefaultMtu = 1472;

	//Generates the vehicle a manifest lists, every node it names and every file they name in turn, in each language given, or the first.
	public static GeneratorResult Run(ModelFiles sources, string manifest, string ns, int mtu, Diagnostics diagnostics, IReadOnlyList<ILanguage> languages = null)
	{
		languages ??= Languages.Default;

		//Phase 1, parse: the files into what they declare.
		Declarations declarations = Loader.Load(sources, manifest, diagnostics);

		//Phases 2 to 4, build, add and validate: the model, each phase in turn below.
		Model model = Vehicle(declarations, ns, mtu, languages, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		//Phase 5, generate: each language's files, then what every language shares.
		foreach (ILanguage language in languages)
		{
			foreach ((string path, string text) in language.Vehicle(model))
				files[path] = text;
		}

		string dir = ns;
		foreach (Machine machine in model.Machines)
			files[$"{dir}/{machine.Node.Path}/{machine.Name}.dot"] = Graph.Dot(machine);
		files[$"{dir}/model.json"] = ModelJson.Write(model);
		return new GeneratorResult(model, files);
	}

	//Renders the files that stand alone, a telemetry, share, commands block or calc, or each one a node names, from their imports alone, with no manifest, in each language given or the first.
	public static GeneratorResult Standalone(ModelFiles sources, string root, string ns, int mtu, Diagnostics diagnostics, IReadOnlyList<ILanguage> languages = null)
	{
		languages ??= Languages.Default;

		//Phase 1, parse: the files into what they declare.
		Declarations declarations = Loader.Load(sources, root, diagnostics);

		//Phases 2 to 4, build, add and validate: the model, each phase in turn below.
		Model model = Standalone(declarations, ns, mtu, languages, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		//Phase 5, generate: each language's files, then what every language shares.
		foreach (ILanguage language in languages)
		{
			foreach ((string path, string text) in language.Standalone(model))
				files[path] = text;
		}
		return new GeneratorResult(model, files);
	}

	//A whole vehicle's model from what its files declare: built, added to, then validated; it is only fit to generate from when the diagnostics hold no errors.
	public static Model Vehicle(Declarations declarations, string ns, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		//Phase 2, build: the model as the files declare it.
		Draft draft = Builder.Vehicle(declarations, ns, languages, diagnostics);

		//Phase 3, add: everything the model holds that no file writes.
		Adder.Vehicle(draft, diagnostics);

		//Phase 4, validate: every rule over the finished model, which it only reads.
		Validator.Vehicle(draft.Model, mtu, languages, diagnostics);
		return draft.Model;
	}

	//The model of the files a render reads, with no manifest in view, through the same phases, each doing only what needs no physical node.
	public static Model Standalone(Declarations declarations, string ns, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		//Phase 2, build: the model as the files declare it.
		Draft draft = Builder.Standalone(declarations, ns, languages, diagnostics);

		//Phase 3, add: everything the model holds that no file writes.
		Adder.Standalone(draft, diagnostics);

		//Phase 4, validate: every rule over the finished model, which it only reads.
		Validator.Standalone(draft.Model, mtu, languages, diagnostics);
		return draft.Model;
	}
}
