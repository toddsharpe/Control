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
		Write("model/a_node.yaml", "name: a\nrate: 10Hz\ncalcs: [{ calc: W }]\n");
		Write("model/t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }]\n");
		Write("calcs/W_calc.yaml.gen", "#!/bin/sh\necho 'name: W'\necho 'outputs:'\nfor i in 0 1 2; do echo \"  - { name: Ch$i.Fired, type: bool }\"; done\n", true);
		Diagnostics diagnostics = new();
		var sources = Load(diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "a_node.yaml", "t_manifest.yaml", "W_calc.yaml" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "calcs", "W_calc.yaml")));

		GeneratorResult result = Generator.Run(sources, "T", Generator.DefaultMtu, diagnostics);
		CollectionAssert.AreEqual(new[] { "Ch0.Fired", "Ch1.Fired", "Ch2.Fired" }, result.Model.Nodes[0].Own.Select(i => i.Name).ToArray());
	}

	[TestMethod]
	public void SubfoldersAreReadInPathOrderAndAGenRunsFromItsOwnFolder()
	{
		Directory.CreateDirectory(Path.Combine(_dir, "model", "a"));
		Directory.CreateDirectory(Path.Combine(_dir, "model", "b"));
		Directory.CreateDirectory(Path.Combine(_dir, "calcs", "a"));
		Write("model/services_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n");
		Write("model/t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }, { node: b }]\n");
		Write("model/b/b_node.yaml", "name: b\nrate: 10Hz\n");
		Write("model/a/a_node.yaml", "name: a\nrate: 10Hz\ncalcs: [{ calc: W }]\n");
		Write("calcs/a/W_calc.yaml.gen", "#!/bin/sh\necho 'name: W'\necho \"outputs: [{ name: In.$(basename \"$PWD\"), type: bool }]\"\n", true);

		Diagnostics diagnostics = new();
		var sources = Load(diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "a_node.yaml", "b_node.yaml", "services_svc.yaml", "t_manifest.yaml", "W_calc.yaml" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "calcs", "a", "W_calc.yaml")));

		GeneratorResult result = Generator.Run(sources, "T", Generator.DefaultMtu, diagnostics);
		Assert.AreEqual("In.a", result.Model.Find("a1").Own.Single().Name);
	}

	[TestMethod]
	public void AGenFileThatCannotRunOrFailsIsAnError()
	{
		Write("model/a_node.yaml.gen", "#!/bin/sh\necho hi\n");
		Write("model/b_node.yaml.gen", "#!/bin/sh\necho broken >&2\nexit 3\n", true);
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("could not run")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("exited with 3: broken")));
	}

	[TestMethod]
	public void AFileThatIsNoModelFileIsAnError()
	{
		Write("model/a_node.yml", "name: a\nrate: 10Hz\n");
		Write("model/x.gen", "#!/bin/sh\n", true);
		Write("model/README.md", "notes\n");
		Write("calcs/README.md", "notes\n");
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.AreEqual(2, diagnostics.Errors.Count, string.Join("\n", diagnostics.Errors));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'a_node.yml' is not a model file, <name>_<kind>.yaml")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'x.gen' names no model file")));
	}

	[TestMethod]
	public void CalcsGoInTheCalcsDirectoryAndOnlyThere()
	{
		Write("model/W_calc.yaml", "name: W\n");
		Write("calcs/a_node.yaml", "name: a\nrate: 10Hz\n");
		Diagnostics diagnostics = new();
		Load(diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'W_calc.yaml' is a calc, which goes in the calcs directory beside the configs")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("'a_node.yaml' is not a calc; the calcs directory holds only <name>_calc.yaml and <name>_calc.yaml.gen files")));
	}

	[TestMethod]
	public void ARenderOfOneFileReadsItAndOnlyTheConfigsDeclaringConstantsAndTypes()
	{
		Write("model/services_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n");
		Write("model/t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }]\n");
		Write("model/a_node.yaml", "name: a\nrate: 10Hz\nshare_tx: [a_to_a]\n");
		Write("model/k_const.yaml", "constants:\n  Every: 20ms\n");
		Write("model/units_type.yaml.gen", "#!/bin/sh\necho 'types: { Meters: f32 }'\n", true);
		Write("model/b_to_a_share.yaml", "name: b_to_a\nperiod: Every\nservice: S\ndevices: [{ name: Count, type: u8 }]\n");
		string rendered = Write("model/a_to_a_share.yaml", "name: a_to_a\nperiod: Every\nservice: S\ndevices: [{ name: Height, type: Meters }]\n");
		Diagnostics diagnostics = new();
		var sources = Expander.LoadDeclaring(Path.Combine(_dir, "model"), Path.Combine(_dir, "out", "configs"), rendered, diagnostics);
		CollectionAssert.AreEqual(new[] { "a_node.yaml", "k_const.yaml", "services_svc.yaml", "units_type.yaml" }, sources.Select(i => Path.GetFileName(i.Name)).ToArray());

		sources.Add(Expander.LoadOne(rendered, "share", Path.Combine(_dir, "out", "configs"), diagnostics));
		GeneratorResult result = Generator.Standalone(sources, "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "t/message/a_to_a.h" }, result.Files.Keys.ToArray());

		Diagnostics wrong = new();
		Assert.IsNull(Expander.LoadOne(rendered, "telem", Path.Combine(_dir, "out", "configs"), wrong));
		StringAssert.Contains(wrong.Errors.Single().Message, "'a_to_a_share.yaml' is not a telemetry file, <name>_telem.yaml");
	}

	//Loads the test's configs and calcs, as ctrlgen does a model's.
	private System.Collections.Generic.List<SourceFile> Load(Diagnostics diagnostics) =>
		Expander.Load(Path.Combine(_dir, "model"), Path.Combine(_dir, "out", "configs"), diagnostics, Path.Combine(_dir, "calcs"), Path.Combine(_dir, "out", "calcs"));
}
