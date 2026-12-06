using System;
using System.IO;
using System.Linq;

namespace Ctrlgen.Tests;

//A model is a configs directory and the calcs directory beside it, and a *.gen file is any program whose output is a model file, which is how a model gets loops.
[TestClass]
public class ExpanderTest
{
	private string _dir;

	[TestInitialize]
	public void Setup()
	{
		_dir = Path.Combine(Path.GetTempPath(), "ctrlgen-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(_dir, "model"));
		Directory.CreateDirectory(Path.Combine(_dir, "calcs"));
	}

	[TestCleanup]
	public void Teardown()
	{
		Directory.Delete(_dir, true);
	}

	//Writes a file under the test's directory: model/ for the configs and calcs/ for the calcs.
	private string Write(string name, string text, bool executable = false)
	{
		string path = Path.Combine(_dir, name);
		File.WriteAllText(path, text);
		if (executable && !OperatingSystem.IsWindows())
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		return path;
	}

	[TestMethod]
	public void AGenFilesOutputIsTheModelFileItsNameSays()
	{
		Write("model/a.node", "node a 10Hz\ncalc W\n");
		Write("model/t.manifest", "vehicle T\nnode a\n");
		Write("calcs/W.calc.gen", "#!/bin/sh\necho 'calc W'\nfor i in 0 1 2; do echo \"output bool Ch$i.Fired\"; done\n", true);
		Diagnostics diagnostics = new();
		var sources = Load(diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "a.node", "t.manifest", "W.calc" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "calcs", "W.calc")));

		GeneratorResult result = Generator.Run(sources, "T", Generator.DefaultMtu, diagnostics);
		CollectionAssert.AreEqual(new[] { "Ch0.Fired", "Ch1.Fired", "Ch2.Fired" }, result.Model.Nodes[0].Own.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void SubfoldersAreReadInPathOrderAndAGenRunsFromItsOwnFolder()
	{
		Directory.CreateDirectory(Path.Combine(_dir, "model", "a"));
		Directory.CreateDirectory(Path.Combine(_dir, "model", "b"));
		Directory.CreateDirectory(Path.Combine(_dir, "calcs", "a"));
		Write("model/services.svc", "service S 239.255.1.1:40000\n");
		Write("model/t.manifest", "vehicle T\nnode a\nnode b\n");
		Write("model/b/b.node", "node b 10Hz\n");
		Write("model/a/a.node", "node a 10Hz\ncalc W\n");
		Write("calcs/a/W.calc.gen", "#!/bin/sh\necho 'calc W'\necho \"output bool In.$(basename \"$PWD\")\"\n", true);

		Diagnostics diagnostics = new();
		var sources = Load(diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "a.node", "b.node", "services.svc", "t.manifest", "W.calc" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "calcs", "a", "W.calc")));

		GeneratorResult result = Generator.Run(sources, "T", Generator.DefaultMtu, diagnostics);
		Assert.AreEqual("In.a", result.Model.Find("a1").Own.Single().Name);
	}

	[TestMethod]
	public void AGenFileThatCannotRunOrFailsIsAnError()
	{
		Write("model/a.node.gen", "#!/bin/sh\necho hi\n");
		Write("model/b.node.gen", "#!/bin/sh\necho broken >&2\nexit 3\n", true);
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("could not run")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("exited with 3: broken")));
	}

	[TestMethod]
	public void AFileThatIsNoModelFileIsAnError()
	{
		Write("model/a.nod", "node a 10Hz\n");
		Write("model/x.gen", "#!/bin/sh\n", true);
		Write("model/README.md", "notes\n");
		Write("calcs/README.md", "notes\n");
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.AreEqual(2, diagnostics.Errors.Count, string.Join("\n", diagnostics.Errors));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'a.nod' is not a model file")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'x.gen' names no model file")));
	}

	[TestMethod]
	public void CalcsGoInTheCalcsDirectoryAndOnlyThere()
	{
		Write("model/W.calc", "calc W\n");
		Write("calcs/a.node", "node a 10Hz\n");
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'W.calc' is a calc, which goes in the calcs directory beside the configs")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'a.node' is not a calc; the calcs directory holds only .calc and .calc.gen files")));
	}

	[TestMethod]
	public void ARenderOfOneFileReadsItAndOnlyTheConfigsDeclaringConstantsAndTypes()
	{
		Write("model/services.svc", "service S 239.255.1.1:40000\n");
		Write("model/t.manifest", "vehicle T\nnode a\n");
		Write("model/a.node", "node a 10Hz\nshare M\n");
		Write("model/k.const", "const Every = 20ms\n");
		Write("model/units.type.gen", "#!/bin/sh\necho 'type Meters = f32'\n", true);
		Write("model/N.share", "share N -> a Every on S\n\tu8 Count\n");
		string rendered = Write("model/M.share", "share M -> a Every on S\n\tMeters Height\n");
		Diagnostics diagnostics = new();
		var sources = Expander.LoadDeclaring(Path.Combine(_dir, "model"), Path.Combine(_dir, "out", "configs"), rendered, diagnostics);
		CollectionAssert.AreEqual(new[] { "a.node", "k.const", "services.svc", "units.type" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());

		sources.Add(Expander.LoadOne(rendered, ".share", Path.Combine(_dir, "out", "configs"), diagnostics));
		GeneratorResult result = Generator.Standalone(sources, "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "t/message/M.h" }, result.Files.Keys.ToArray());

		Diagnostics wrong = new();
		Assert.IsNull(Expander.LoadOne(rendered, ".telem", Path.Combine(_dir, "out", "configs"), wrong));
		StringAssert.Contains(wrong.Errors.Single().Message, "'M.share' is not a .telem file");
	}

	//Loads the test's configs and calcs, as ctrlgen does a model's.
	private System.Collections.Generic.List<SourceFile> Load(Diagnostics diagnostics) =>
		Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out", "configs"), diagnostics, Path.Combine(_dir, "calcs"), Path.Combine(_dir, "out", "calcs"));
}
