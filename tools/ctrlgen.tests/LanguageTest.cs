using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Tests;

//A language is an ILanguage: it is handed the checked model and writes what it likes from it, and the model is checked against the keywords of each language a run writes.
[TestClass]
public class LanguageTest
{
	//A language of a few lines, which writes one file per physical node from what the model decided: each view the node binds, and each frame it sends with its size and its devices' offsets.
	private sealed class Sketch : ILanguage
	{
		public string Name => "sketch";

		public string Called => "Sketch";

		//The words it keeps, as a test gives them.
		public IReadOnlySet<string> Keywords { get; init; } = new HashSet<string>();

		public IEnumerable<(string Path, string Text)> Vehicle(Model model) => model.Nodes.Select(node => ($"{model.Namespace}/{node.Name}.sketch", string.Concat(
			node.Views.Select(view => $"view {view.Name}: {string.Join(", ", view.Slots.Zip(view.Wires, (slot, wires) => $"{slot.Name}={string.Join("+", wires.Select(w => w.Path))}"))}\n").Concat(
			node.Sends.Select(message => $"frame {message.Name}: {message.FrameSize} B, {string.Join(", ", message.Definition.Parts(true).Select(part => $"{part.Name}@{part.Offset}"))}\n")))));

		public IEnumerable<(string Path, string Text)> Standalone(Model model) => model.MessageDefinitions.Select(i => ($"{model.Namespace}/{i.Name}.sketch", $"{i.Schema}\n"));
	}

	//a sends b its Count on S, and b keeps a copy of it.
	private static readonly (string, string)[] Model = Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n",
		Harness.Share("a_to_b", "20_000_000", "{ name: Baro.Altitude, type: f32 }, { name: Count, type: u8 }"));

	//Generates the base model in the languages given, as --lang names them.
	private static (GeneratorResult Result, Diagnostics Diagnostics) Generate(params ILanguage[] languages)
	{
		Diagnostics diagnostics = new();
		Dictionary<string, string> files = Harness.Operated(Model).Append(("Test_manifest.yaml", "vehicle: Test\nimports: [net_svc]\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n"))
			.Append(("a_to_b_share.yaml", Model.Single(i => i.Item1 == "a_to_b_share.yaml").Item2 + "imports: [net_svc]\n"))
			.GroupBy(i => Harness.PathOf(i.Item1)).ToDictionary(i => i.Key, i => i.Last().Item2);
		return (Generator.Run(new MemoryFiles(files), "Test_manifest.yaml", "t", Generator.DefaultMtu, diagnostics, languages), diagnostics);
	}

	[TestMethod]
	public void ASecondLanguageWritesFromTheSameModelBesideTheFirst()
	{
		(GeneratorResult result, Diagnostics diagnostics) = Generate(Languages.Find("cpp"), new Sketch());
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));

		//The model has already bound each view and laid out each frame, so the language only spells them.
		StringAssert.Contains(result.Files["t/a1.sketch"], "view a_to_b_in: Baro.Altitude=Baro.Altitude, Count=Count\n");
		StringAssert.Contains(result.Files["t/a1.sketch"], "frame a_to_b: 57 B, Baro.Altitude@52, Count@56\n");
		StringAssert.Contains(result.Files["t/b1.sketch"], "view a1_a_to_b_out: Baro.Altitude=a1.Baro.Altitude, Count=a1.Count, Receipt.count=rx.a1.a_to_b.count, Receipt.time=rx.a1.a_to_b.time, Receipt.stamp=rx.a1.a_to_b.stamp, Receipt.connected=rx.a1.a_to_b.connected\n");

		//The C++ is what it is with no second language, and what every language shares is written once.
		Assert.AreEqual(Generate(Languages.Find("cpp")).Result.Files["t/a1/Messages.h"], result.Files["t/a1/Messages.h"]);
		Assert.IsTrue(result.Files.ContainsKey("t/model.json"));
	}

	[TestMethod]
	public void AModelIsCheckedAgainstTheKeywordsOfEachLanguageARunWrites()
	{
		//B's output Seen is no C++ keyword, so the model is good for C++ alone, and refused once a language that keeps the word is written too.
		Assert.IsFalse(Generate(Languages.Find("cpp")).Diagnostics.Failed);
		(GeneratorResult result, Diagnostics diagnostics) = Generate(Languages.Find("cpp"), new Sketch { Keywords = new HashSet<string> { "Seen" } });
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message == "output name 'Seen' is a Sketch keyword"), string.Join("\n", diagnostics.Errors));
		Assert.AreEqual(0, result.Files.Count);
	}

	[TestMethod]
	public void CppIsTheOneLanguageYetAndTheOneARunWritesWhenItNamesNone()
	{
		CollectionAssert.AreEqual(new[] { "cpp" }, Languages.All.Select(i => i.Name).ToArray());
		Assert.AreSame(Languages.All[0], Languages.Default.Single());
		Assert.IsNull(Languages.Find("rust"));
	}
}
