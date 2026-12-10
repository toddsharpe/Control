using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//A language ctrlgen writes a model in, which --lang names. It spells what the checked model already decided, each node's fields, views and wires, each frame's layout, each handler, dispatch and machine, and decides nothing itself, so every language says the same thing.
public interface ILanguage
{
	//The name --lang takes, as cpp.
	string Name { get; }

	//What an error calls the language, as C++.
	string Called { get; }

	//The words the language keeps, which no name its code spells as written may be.
	IReadOnlySet<string> Keywords { get; }

	//Every file a whole vehicle generates in the language, each by its path under the out-dir and its text.
	IEnumerable<(string Path, string Text)> Vehicle(Model model);

	//The files a render of one file that stands alone writes, or of each such file a node names, the same as the whole vehicle writes for them.
	IEnumerable<(string Path, string Text)> Standalone(Model model);
}

//Every language ctrlgen writes. A new one is a folder beside Cpp/ holding an ILanguage, and a line here.
public static class Languages
{
	//Each language, the first the one a run writes when it names none.
	public static readonly IReadOnlyList<ILanguage> All = new ILanguage[] { new Cpp.CppLanguage() };

	//The languages a run writes when --lang names none.
	public static readonly IReadOnlyList<ILanguage> Default = All.Take(1).ToList();

	public static ILanguage Find(string name) => All.FirstOrDefault(i => i.Name == name);
}
