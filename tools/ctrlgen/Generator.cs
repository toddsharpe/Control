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

	public static GeneratorResult Run(IReadOnlyList<SourceFile> sources, string ns, int mtu, Diagnostics diagnostics)
	{
		Parser parser = new(diagnostics);
		foreach (SourceFile source in sources)
			parser.Parse(source);

		Model model = Resolver.Resolve(parser.Model, ns, mtu, diagnostics);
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

	//Renders the header of each file among the sources that stands alone, a telemetry, share, commands block or calc, from the constants and types the rest declare, with no node or manifest in view.
	public static GeneratorResult Standalone(IReadOnlyList<SourceFile> sources, string ns, int mtu, Diagnostics diagnostics)
	{
		Parser parser = new(diagnostics);
		foreach (SourceFile source in sources)
			parser.Parse(source);

		Model model = Resolver.Standalone(parser.Model, ns, mtu, diagnostics);
		Dictionary<string, string> files = new();
		if (diagnostics.Failed)
			return new GeneratorResult(model, files);

		foreach (CppFile file in Codegen.Generate(Lowering.Standalone(model)))
			files[file.Path] = CppRenderer.Render(file);
		return new GeneratorResult(model, files);
	}
}
