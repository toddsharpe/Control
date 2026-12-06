using System;
using System.IO;
using System.Linq;

namespace Ctrlgen.Tests;

//A *.gen file is any program whose output is a model file, which is how a model gets loops.
[TestClass]
public class ExpanderTest
{
	private string _dir;

	[TestInitialize]
	public void Setup()
	{
		_dir = Path.Combine(Path.GetTempPath(), "ctrlgen-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(_dir, "model"));
	}

	[TestCleanup]
	public void Teardown()
	{
		Directory.Delete(_dir, true);
	}

	private string Write(string name, string text, bool executable = false)
	{
		string path = Path.Combine(_dir, "model", name);
		File.WriteAllText(path, text);
		if (executable && !OperatingSystem.IsWindows())
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		return path;
	}

	[TestMethod]
	public void AGenFilesOutputIsTheModelFileItsNameSays()
	{
		Write("a.node", "node a 10Hz\ncalc W\n");
		Write("W.calc.gen", "#!/bin/sh\necho 'calc W'\nfor i in 0 1 2; do echo \"output bool Ch$i.Fired\"; done\n", true);
		Diagnostics diagnostics = new();
		var sources = Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out"), diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "W.calc", "a.node" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "W.calc")));

		GeneratorResult result = Generator.Run(sources, "t", Generator.DefaultMtu, diagnostics);
		CollectionAssert.AreEqual(new[] { "Ch0.Fired", "Ch1.Fired", "Ch2.Fired" }, result.Model.Nodes[0].Own.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void SubfoldersAreReadInPathOrderAndAGenRunsFromItsOwnFolder()
	{
		Directory.CreateDirectory(Path.Combine(_dir, "model", "a"));
		Directory.CreateDirectory(Path.Combine(_dir, "model", "b"));
		Write("services.svc", "service S 239.255.1.1:40000\n");
		Write("b/b.node", "node b 10Hz\n");
		Write("a/a.node", "node a 10Hz\ncalc W\n");
		Write("a/W.calc.gen", "#!/bin/sh\necho 'calc W'\necho \"output bool In.$(basename \"$PWD\")\"\n", true);

		Diagnostics diagnostics = new();
		var sources = Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out"), diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "W.calc", "a.node", "b.node", "services.svc" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "a", "W.calc")));

		GeneratorResult result = Generator.Run(sources, "t", Generator.DefaultMtu, diagnostics);
		Assert.AreEqual("In.a", result.Model.Find("a").Own.Single().Name);
	}

	[TestMethod]
	public void AGenFileThatCannotRunOrFailsIsAnError()
	{
		Write("a.node.gen", "#!/bin/sh\necho hi\n");
		Write("b.node.gen", "#!/bin/sh\necho broken >&2\nexit 3\n", true);
		Diagnostics diagnostics = new();
		Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out"), diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("could not run")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("exited with 3: broken")));
	}

	[TestMethod]
	public void AFileThatIsNoModelFileIsAnError()
	{
		Write("a.nod", "node a 10Hz\n");
		Write("x.gen", "#!/bin/sh\n", true);
		Write("README.md", "notes\n");
		Diagnostics diagnostics = new();
		Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out"), diagnostics);
		Assert.AreEqual(2, diagnostics.Errors.Count, string.Join("\n", diagnostics.Errors));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'a.nod' is not a model file")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'x.gen' names no model file")));
	}
}
