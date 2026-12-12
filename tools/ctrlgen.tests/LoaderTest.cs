using System;
using System.IO;
using System.Linq;

namespace Ctrlgen.Tests;

//A model is what its root file names, and what those files name in turn, each at a path its kind and name fix, in its node's folder first when a node names it; a *.gen file is any program whose output is the model file its name says, which is how a model gets loops.
[TestClass]
public class LoaderTest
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
	private string[] Read(string root, Diagnostics diagnostics) => Loader.Load(Files, root, diagnostics).Imports.Keys.Select(Path.GetFileName).ToArray();

	[TestMethod]
	public void AGenFilesOutputIsTheModelFileItsNameSaysAndItRunsFromItsOwnFolder()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a, name: a1 }]\n");
		Write("node/a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch: [{ calc: W }]\n");
		Write("calc/W_calc.yaml.gen", "#!/bin/sh\necho 'name: W'\necho 'outputs:'\nfor i in 0 1 2; do echo \"  - { name: Ch$i.Fired, type: \\\"bool[1]\\\" }\"; done\necho \"  - { name: In.$(basename \"$PWD\"), type: \\\"bool[1]\\\" }\"\n", true);
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Run(Files, "t_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "Ch0.Fired", "Ch1.Fired", "Ch2.Fired", "In.calc" }, result.Model.Nodes[0].Own.Select(i => i.Name).ToArray());
		Assert.IsTrue(File.Exists(Path.Combine(_dir, "out", "configs", "calc", "W_calc.yaml")));
	}

	[TestMethod]
	public void ALoadReadsOnlyTheFilesItsRootNamesAndNeverLooksForOthers()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a, name: a1 }]\n");
		Write("node/a_node.yaml", "name: a\nperiod: 100_000_000\nimports: [k_const]\ndispatch: [{ calc: W }]\n");
		Write("calc/W_calc.yaml", "name: W\nparams: [{ name: X, type: f32, default: G }]\n");
		Write("const/k_const.yaml", "constants: { G: 9.81 }\n");
		Write("node/b_node.yaml", "not: [yaml\n");
		Write("share/a_to_b_share.yaml", "not: [yaml\n");
		Write("calc/V_calc.yaml.gen", "#!/bin/sh\nexit 1\n", true);
		Write("README.md", "notes\n");
		Write("notes.txt", "notes\n");
		Diagnostics diagnostics = new();
		CollectionAssert.AreEquivalent(new[] { "t_manifest.yaml", "a_node.yaml", "W_calc.yaml", "k_const.yaml" }, Read("t_manifest.yaml", diagnostics));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		Generator.Run(Files, "t_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		StringAssert.Contains(diagnostics.Errors.Single().Message, "constant 'G' is declared in");
		StringAssert.Contains(diagnostics.Errors.Single().Message, "k_const.yaml, which this file does not import; add k_const to its imports");

		diagnostics = new();
		Write("calc/W_calc.yaml", "name: W\nimports: [k_const]\nparams: [{ name: X, type: f32, default: G }]\n");
		Generator.Run(Files, "t_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
	}

	[TestMethod]
	public void AGenFileThatCannotRunOrFailsIsAnError()
	{
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a, name: a1 }, { node: b, name: b1 }]\n");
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
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a, name: a1 }, { node: q, name: q1 }]\n");
		Write("nodes/a/a_node.yaml", "name: a\nperiod: 100_000_000\nimports: [k_const, a_to_a_share]\ndispatch: [{ calc: ../W }]\n");
		Diagnostics diagnostics = new();
		Read("t_manifest.yaml", diagnostics);
		string all = string.Join("\n", diagnostics.Errors);
		Assert.IsTrue(all.Contains("t_manifest.yaml:2: error: node 'q' would be nodes/q/q_node.yaml or node/q_node.yaml, and there is neither"), all);
		Assert.IsTrue(all.Contains("a_node.yaml:3: error: import 'k_const' would be nodes/a/const/k_const.yaml or const/k_const.yaml or imports/k_const.yaml, and there is none of them"), all);
		Assert.IsTrue(all.Contains("'a_to_a_share' is no file to import: an import is a services, constants, types, enum, struct, node or task file"), all);
		Assert.IsTrue(all.Contains("'../W' is not a plain name; a file is named by one, and found at calc/<name>_calc.yaml"), all);

		diagnostics = new();
		Read("nothing_manifest.yaml", diagnostics);
		StringAssert.Contains(diagnostics.Errors.Single().Message, "no file '");
	}

	[TestMethod]
	public void ARootFileIsAManifestAtTheConfigsTopOrAFileInItsKindsFolderOrImportsAtTheTopOrInItsNodes()
	{
		Diagnostics diagnostics = new();
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "share", "a_to_b_share.yaml"), out string configs, out string path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("share/a_to_b_share.yaml", path);
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "imports", "a_to_b_share.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("imports/a_to_b_share.yaml", path);
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "t_manifest.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual("t_manifest.yaml", path);
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "calc", "W_calc.yaml.gen"), out _, out path, diagnostics));
		Assert.AreEqual("calc/W_calc.yaml", path);
		Assert.IsFalse(diagnostics.Failed);

		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "nodes", "fc", "Fc_node.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("nodes/fc/Fc_node.yaml", path);
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "node", "Fc_node.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("node/Fc_node.yaml", path);
		Assert.IsTrue(Layout.Locate(Path.Combine(_dir, "configs", "nodes", "fc", "telem", "FcTelemetry_telem.yaml"), out configs, out path, diagnostics));
		Assert.AreEqual(Path.Combine(_dir, "configs"), configs);
		Assert.AreEqual("nodes/fc/telem/FcTelemetry_telem.yaml", path);
		Assert.IsFalse(diagnostics.Failed);

		Assert.IsFalse(Layout.Locate(Path.Combine(_dir, "configs", "nodes", "fc", "FcLog_telem.yaml"), out _, out _, diagnostics));
		StringAssert.Contains(diagnostics.Errors.Last().Message, "'FcLog_telem.yaml' is in fc/, but a telemetry file is in telem/ or imports/ at the configs' top, or in telem/ in its node's folder");
		Assert.IsFalse(Layout.Locate(Path.Combine(_dir, "configs", "Fc", "Fc_node.yaml"), out _, out _, diagnostics));
		StringAssert.Contains(diagnostics.Errors.Last().Message, "'Fc_node.yaml' is in Fc/, but a node's file is in its node's folder, nodes/<node>/, or in node/");

		Assert.IsFalse(Layout.Locate(Path.Combine(_dir, "configs", "a_node.yml"), out _, out _, diagnostics));
		StringAssert.Contains(diagnostics.Errors.Last().Message, "'a_node.yml' is not a model file, <name>_<kind>.yaml");
	}

	[TestMethod]
	public void AFileANodeNamesIsLookedForInItsKindsFolderInTheNodesFolderFirstThenAtTheTopThenInImports()
	{
		Write("svc/services_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }, { name: a1_to_b1, address: 239.255.1.2, port: 40001 }]\n");
		Write("nodes/a/a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch: [{ calc: W }, { telemetry: At }, { share_tx: { node: b1, share: a_to_b } }]\n");
		Write("nodes/a/telem/At_telem.yaml", "name: At\nimports: [services_svc]\nperiod: 100_000_000\nservice: S\ndevices: [{ name: X, type: \"f32[1]\" }]\n");
		Write("nodes/a/calc/W_calc.yaml", "name: W\noutputs: [{ name: X, type: \"f32[1]\" }, { name: Z, type: \"u8[1]\" }]\n");
		Write("calc/W_calc.yaml", "name: W\noutputs: [{ name: Y, type: f32 }]\n");
		Write("imports/a_to_b_share.yaml", "name: a_to_b\nperiod: 100_000_000\ndevices: [{ name: Z, type: \"u8[1]\" }]\n");
		Write("node/b_node.yaml", "name: b\nperiod: 100_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n");
		Write("t_manifest.yaml", "vehicle: T\nnodes: [{ node: a, name: a1 }, { node: b, name: b1 }]\n");
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Run(Files, "t_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "X", "Z" }, result.Model.Find("a1").Own.Select(i => i.Name).ToArray());
		CollectionAssert.AreEqual(new[] { "a1.At", "a1.a_to_b" }, result.Model.Messages.Select(i => i.FullName).ToArray());
		string[] read = Loader.Load(Files, "t_manifest.yaml", new Diagnostics()).Imports.Keys.Select(i => i.Replace('\\', '/')).ToArray();
		Assert.IsTrue(read.Any(i => i.EndsWith("configs/nodes/a/calc/W_calc.yaml")) && read.Any(i => i.EndsWith("configs/imports/a_to_b_share.yaml")) && !read.Any(i => i.EndsWith("configs/calc/W_calc.yaml")), string.Join("\n", read));

		Write("node/b_node.yaml", "name: b\nperiod: 100_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }, { telemetry: At }]\n");
		diagnostics = new();
		Generator.Run(Files, "t_manifest.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsTrue(diagnostics.Errors.Any(i => i.Message == "telemetry 'At' would be nodes/b/telem/At_telem.yaml or telem/At_telem.yaml or imports/At_telem.yaml, and there is none of them"), string.Join("\n", diagnostics.Errors));

		diagnostics = new();
		result = Generator.Standalone(Files, "nodes/a/a_node.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEquivalent(new[] { "t/message/At.h", "t/message/a_to_b.h", "t/calc/W.h" }, result.Files.Keys.ToArray());
		StringAssert.Contains(result.Files["t/calc/W.h"], "float (&X)[1];");
	}

	[TestMethod]
	public void ARenderOfOneFileReadsItAndWhatItImportsAndANodesEachFileItNames()
	{
		Write("svc/services_svc.yaml", "services: [{ name: S, address: 239.255.1.1, port: 40000 }]\n");
		Write("const/k_const.yaml", "constants:\n  Every: 20_000_000\n");
		Write("type/units_type.yaml.gen", "#!/bin/sh\necho 'types: { Meters: f32 }'\n", true);
		Write("share/b_to_a_share.yaml", "not: [yaml\n");
		Write("share/a_to_a_share.yaml", "name: a_to_a\nimports: [k_const, units_type]\nperiod: Every\ndevices: [{ name: Height, type: Meters }]\n");
		Diagnostics diagnostics = new();
		GeneratorResult result = Generator.Standalone(Files, "share/a_to_a_share.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEqual(new[] { "t/message/a_to_a.h" }, result.Files.Keys.ToArray());
		CollectionAssert.AreEquivalent(new[] { "a_to_a_share.yaml", "k_const.yaml", "units_type.yaml" }, Read("share/a_to_a_share.yaml", new Diagnostics()));

		Write("node/a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch: [{ calc: W }, { telemetry: At }]\n");
		Write("telem/At_telem.yaml", "name: At\nimports: [services_svc]\nperiod: 100_000_000\nservice: S\ndevices: [{ name: X, type: f32 }]\n");
		Write("calc/W_calc.yaml", "name: W\noutputs: [{ name: X, type: f32 }]\n");
		diagnostics = new();
		result = Generator.Standalone(Files, "node/a_node.yaml", "t", Generator.DefaultMtu, diagnostics);
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		CollectionAssert.AreEquivalent(new[] { "t/message/At.h", "t/calc/W.h" }, result.Files.Keys.ToArray());
	}
}
