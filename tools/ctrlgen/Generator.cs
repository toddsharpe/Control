using System.Collections.Generic;

namespace Ctrlgen;

//What one run made: the resolved model and each file's path and text, none when the model had errors.
public sealed record GeneratorResult(Model Model, Dictionary<string, string> Files);

//Runs the stages over a model's files: load them, read them and resolve them into a checked model, hand it to each language, then write what every language shares, model.json and a diagram per machine.
public static class Generator
{
	//The largest UDP payload an Ethernet frame carries unfragmented, which every frame fits unless --mtu says another.
	public const int DefaultMtu = 1472;

	//Generates the vehicle a manifest lists, every node it names and every file they name in turn, in each language given, or the first.
	public static GeneratorResult Run(ModelFiles sources, string manifest, string ns, int mtu, Diagnostics diagnostics, IReadOnlyList<ILanguage> languages = null)
	{
		languages ??= Languages.Default;
		Model model = Analyzer.Vehicle(Loader.Load(sources, manifest, diagnostics), ns, mtu, languages, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		foreach (ILanguage language in languages)
		{
			foreach ((string path, string text) in language.Vehicle(model))
				files[path] = text;
		}

		string dir = ns.ToLowerInvariant();
		foreach (Machine machine in model.Machines)
			files[$"{dir}/{machine.Node.Path}/{machine.Name}.dot"] = Graph.Dot(machine);
		files[$"{dir}/model.json"] = ModelJson.Write(model);
		return new GeneratorResult(model, files);
	}

	//Renders the files that stand alone, a telemetry, share, commands block or calc, or each one a node names, from their imports alone, with no manifest, in each language given or the first.
	public static GeneratorResult Standalone(ModelFiles sources, string root, string ns, int mtu, Diagnostics diagnostics, IReadOnlyList<ILanguage> languages = null)
	{
		languages ??= Languages.Default;
		Model model = Analyzer.Standalone(Loader.Load(sources, root, diagnostics), ns, mtu, languages, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		foreach (ILanguage language in languages)
		{
			foreach ((string path, string text) in language.Standalone(model))
				files[path] = text;
		}
		return new GeneratorResult(model, files);
	}
}
