using System.Collections.Generic;
using Ctrlgen.Cpp;
using Ctrlgen.Ir;
using Ctrlgen.Render;

namespace Ctrlgen;

//What one run made: the resolved model and each file's path and text, empty when the model had errors.
public sealed record GeneratorResult(Model Model, Dictionary<string, string> Files);

//Runs the stages over a model's sources: parse, resolve and check, lower to the IR, spell it as C++, then render.
public static class Generator
{
	//The largest UDP payload an Ethernet frame carries unfragmented.
	public const int DefaultMtu = 1472;

	//Generates the vehicle a manifest lists: every node it names and every file they name in turn.
	public static GeneratorResult Run(ModelFiles sources, string manifest, string ns, int mtu, Diagnostics diagnostics)
	{
		Model model = Resolver.Resolve(Expander.Load(sources, manifest, diagnostics), ns, mtu, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		IrProgram program = Lowering.Lower(model);
		foreach (CppFile file in Codegen.Generate(program))
			files[file.Path] = CppRenderer.Render(file);

		string dir = ns.ToLowerInvariant();
		foreach (Machine machine in model.Machines)
			files[$"{dir}/{machine.Node.Name}/{machine.Name}.dot"] = Graph.Dot(machine);
		files[$"{dir}/model.json"] = ModelJson.Write(model);
		return new GeneratorResult(model, files);
	}

	//Renders the header of a file that stands alone, a telemetry, share, commands block or calc, or of each such file a node names, from what their imports declare, with no manifest in view.
	public static GeneratorResult Standalone(ModelFiles sources, string root, string ns, int mtu, Diagnostics diagnostics)
	{
		Model model = Resolver.Standalone(Expander.Load(sources, root, diagnostics), ns, mtu, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		foreach (CppFile file in Codegen.Generate(Lowering.Standalone(model)))
			files[file.Path] = CppRenderer.Render(file);
		return new GeneratorResult(model, files);
	}
}
