using System;
using System.IO;
using System.Linq;

namespace Ctrlgen.Tests;

//A model is what its root file names, and what those files name in turn, each at the path its kind and name fix; a *.gen file is any program whose output is the model file its name says, which is how a model gets loops.
[TestClass]
public class ExpanderTest
{
	private string _dir;

	[TestInitialize]
	public void Setup()
	{
		_dir = Path.Combine(Path.GetTempPath(), "ctrlgen-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(Path.Combine(_dir, "configs"));
	}

	[TestCleanup]
	public void Teardown()
	{
		Directory.Delete(_dir, true);
	}

	//Writes a file under the test's configs directory.
	private string Write(string name, string text, bool executable = false)
	{
		string path = Path.Combine(_dir, "configs", name);
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		File.WriteAllText(path, text);
		if (executable && !OperatingSystem.IsWindows())
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		return path;
	}

	private DiskFiles Files => new(Path.Combine(_dir, "configs"), Path.Combine(_dir, "out", "configs"));

	//The names of the files a load from a root read.
	private string[] Read(string root, Diagnostics diagnostics) => Expander.Load(Files, root, diagnostics).Imports.Keys.Select(Path.GetFileName).ToArray();

	[TestMethod]
	public void AGenFilesOutputIsTheModelFileItsNameSaysAndItRunsFromItsOwnFolder()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }]\n");
		Write("node/a_node.yaml", "name: a\nrate: 10Hz\ncalcs: [{ calc: W }]\n");
		Write("calc/W_calc.yaml.gen", "#!/bin/sh\necho 'name: W'\necho 'outputs:'\nfor i in 0 1 2; do echo \"  - { name: Ch$i.Fired, type: bool }\"; done\necho \"  - { name: In.$(basename \"$PWD\"), type: bool }\"\n", true);
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Run(Files, "t_manifest.yaml", "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "Ch0.Fired", "Ch1.Fired", "Ch2.Fired", "In.calc" }, result.Model.Nodes[0].Own.Select(i => i.Name).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "configs", "calc", "W_calc.yaml")));
	}

	[TestMethod]
	public void ALoadReadsOnlyTheFilesItsRootNamesAndNeverLooksForOthers()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }]\n");
		Write("node/a_node.yaml", "name: a\nrate: 10Hz\nimports: [k_const]\ncalcs: [{ calc: W }]\n");
		Write("calc/W_calc.yaml", "name: W\noutputs: [{ name: X, type: f32, default: G }]\n");
		Write("const/k_const.yaml", "constants: { G: 9.81 }\n");
		Write("node/b_node.yaml", "not: [yaml\n");
		Write("share/a_to_b_share.yaml", "not: [yaml\n");
		Write("calc/V_calc.yaml.gen", "#!/bin/sh\nexit 1\n", true);
		Write("README.md", "notes\n");
		Write("notes.txt", "notes\n");
		Diagnostics diagnostics = new();
		CollectionAssert.AreEquivalent(new[] { "t_manifest.yaml", "a_node.yaml", "W_calc.yaml", "k_const.yaml" }, Read("t_manifest.yaml", diagnostics));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		Generator.Run(Files, "t_manifest.yaml", "T", Generator.DefaultMtu, diagnostics);
		StringAssert.Contains(diagnostics.Errors.Single().Message, "constant 'G' is declared in");
		StringAssert.Contains(diagnostics.Errors.Single().Message, "k_const.yaml, which this file does not import; add k_const to its imports");

		diagnostics = new();
		Write("calc/W_calc.yaml", "name: W\nimports: [k_const]\noutputs: [{ name: X, type: f32, default: G }]\n");
		Generator.Run(Files, "t_manifest.yaml", "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
	}

	[TestMethod]
	public void AGenFileThatCannotRunOrFailsIsAnError()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }, { node: b }]\n");
		Write("node/a_node.yaml.gen", "#!/bin/sh\necho hi\n");
		Write("node/b_node.yaml.gen", "#!/bin/sh\necho broken >&2\nexit 3\n", true);
		Diagnostics diagnostics = new();
		Read("t_manifest.yaml", diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("could not run")));
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message.Contains("exited with 3: broken")));
	}

	[TestMethod]
	public void AFileNoFileHoldsIsAnErrorWhereItIsNamed()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a }, { node: q }]\n");
		Write("node/a_node.yaml", "name: a\nrate: 10Hz\nimports: [k_const, a_to_a_share]\ncalcs: [{ calc: ../W }]\n");
		Diagnostics diagnostics = new();
		Read("t_manifest.yaml", diagnostics);
		string all = string.Join("\n", diagnostics.Errors);
		Assert.IsTrue(all.Contains("t_manifest.yaml:2: error: node 'q' would be node/q_node.yaml, and there is no such file"), all);
		Assert.IsTrue(all.Contains("a_node.yaml:3: error: import 'k_const' would be const/k_const.yaml, and there is no such file"), all);
		Assert.IsTrue(all.Contains("'a_to_a_share' is no file to import: an import is a services, constants, types, enum, struct or node file"), all);
		Assert.IsTrue(all.Contains("'../W' is not a plain name; a file is named by one, and found at calc/<name>_calc.yaml"), all);

		diagnostics = new();
		Read("nothing_manifest.yaml", diagnostics);
		StringAssert.Contains(diagnostics.Errors.Single().Message, "no file '");
	}

	[TestMethod]
	public void ARootFileIsAManifestAtTheConfigsTopOrAFileInItsKindsFolder()
	{
		Diagnostics diagnostics = new();
		Assert.IsTrue(Expander.Locate(Path.Combine(_dir, "configs", "share", "a_to_b_share.yaml"), out string configs, out string path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("share/a_to_b_share.yaml", path);
		Assert.IsTrue(Expander.Locate(Path.Combine(_dir, "configs", "t_manifest.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual("t_manifest.yaml", path);
		Assert.IsTrue(Expander.Locate(Path.Combine(_dir, "configs", "calc", "W_calc.yaml.gen"), out _, out path, diagnostics));
		Assert.AreEqual("calc/W_calc.yaml", path);
		Assert.IsFalse(diagnostics.Failed);

		Assert.IsFalse(Expander.Locate(Path.Combine(_dir, "configs", "fc", "a_to_b_share.yaml"), out _, out _, diagnostics));
		StringAssert.Contains(diagnostics.Errors.Last().Message, "is not in a share folder; a share file is found at <configs>/share/<name>_share.yaml");
		Assert.IsFalse(Expander.Locate(Path.Combine(_dir, "configs", "a_node.yml"), out _, out _, diagnostics));
		StringAssert.Contains(diagnostics.Errors.Last().Message, "'a_node.yml' is not a model file, <name>_<kind>.yaml");
	}

	[TestMethod]
	public void ARenderOfOneFileReadsItAndWhatItImportsAndANodesEachFileItNames()
	{
		Write("svc/services_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n");
		Write("const/k_const.yaml", "constants:\n  Every: 20ms\n");
		Write("type/units_type.yaml.gen", "#!/bin/sh\necho 'types: { Meters: f32 }'\n", true);
		Write("share/b_to_a_share.yaml", "not: [yaml\n");
		Write("share/a_to_a_share.yaml", "name: a_to_a\nimports: [services_svc, k_const, units_type]\nperiod: Every\nservice: S\ndevices: [{ name: Height, type: Meters }]\n");
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(Files, "share/a_to_a_share.yaml", "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "t/message/a_to_a.h" }, result.Files.Keys.ToArray());
		CollectionAssert.AreEquivalent(new[] { "a_to_a_share.yaml", "services_svc.yaml", "k_const.yaml", "units_type.yaml" }, Read("share/a_to_a_share.yaml", new Diagnostics()));

		Write("node/a_node.yaml", "name: a\nrate: 10Hz\ntelemetry: [At]\ncalcs: [{ calc: W }]\n");
		Write("telem/At_telem.yaml", "name: At\nimports: [services_svc]\nperiod: 100ms\nservice: S\ndevices: [{ name: X, type: f32 }]\n");
		Write("calc/W_calc.yaml", "name: W\noutputs: [{ name: X, type: f32 }]\n");
		diagnostics = new();
		result = Generator.Standalone(Files, "node/a_node.yaml", "T", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEquivalent(new[] { "t/message/At.h", "t/calc/W.h" }, result.Files.Keys.ToArray());
	}
}
