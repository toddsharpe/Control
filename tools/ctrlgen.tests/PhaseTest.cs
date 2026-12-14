using System;
using System.IO;
using System.Linq;
using B = ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;

namespace ctrlgen.tests
{
	[TestClass]
	public class PhaseTest
	{
		private const string Node = "nodes/a/a_node.yaml";
		private const string Definition = "blocks/W_block.yaml";
		private const string Telemetry = "telem/a_tm_telem.yaml";

		private static B.Node A(Result result) => result.Vehicle.Nodes.First(i => i.Name == "a1");

		[TestMethod]
		public void TheBaseModelBuildsAndGenerates()
		{
			Result result = Harness.Clean();
			Assert.IsNull(result.Failed);
			Assert.IsTrue(result.Files.ContainsKey("v/a1/a1.h") && result.Files.ContainsKey("v/a1/a1.cpp") && result.Files.ContainsKey("v/blocks/W_block.h"));
		}

		[TestMethod]
		public void FindDepsStartsAtAnyFileOfAModelWhoseFolderIsTheOneHoldingItsManifest()
		{
			Result result = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1");
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			Assert.AreEqual("v/share/a_to_b_share.h", result.Alone);
			CollectionAssert.AreEqual(new[] { "v/share/a_to_b_share.h" }, result.Files.Keys.ToArray());
			Assert.AreEqual(0, result.Vehicle.Nodes.Count);
			Assert.AreEqual(Harness.Clean().Files["v/share/a_to_b_share.h"], result.Files["v/share/a_to_b_share.h"]);

			Result none = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1", ("v_manifest.yaml", null));
			Assert.AreEqual("FindDeps", none.Failed);
			StringAssert.Contains(string.Join("\n", none.Problems), "sits under no manifest");

			Result other = Harness.Alone("share/notes.yaml", ("share/notes.yaml", "x: 1\n"));
			Assert.AreEqual("FindDeps", other.Failed);
			StringAssert.Contains(string.Join("\n", other.Problems), "'notes.yaml' is not a model's file");
		}

		[TestMethod]
		public void AFileAloneReadsOnlyWhatItReachesSoAnotherFilesMistakeIsNotItsOwn()
		{
			(string, string) broken = (Node, "name: a\nperiod: soon\ndispatch:\n  - block: Cycle\n");
			Harness.Fails("EvalExpressions", "a's period", broken);
			Result result = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1", broken);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
		}

		[TestMethod]
		public void AConstantsFileRendersEachNumberAsAnInt64OrADoubleAndEachFlagAsABool()
		{
			Result result = Harness.Alone("const/k_const.yaml", ("const/k_const.yaml", "constants:\n  Period: 10_000_000\n  Twice: Period * 2\n  Gain: 2.5\n  Half: Period / 4_000_000\n  On: true\n  Most: 18446744073709551615\n  Low: -3\n"));
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			Assert.AreEqual("v/const/k_const.h", result.Alone);
			StringAssert.Contains(result.Files[result.Alone], "namespace v::Constant\n{\n\tinline constexpr int64_t Period = 10000000LL;\n\tinline constexpr int64_t Twice = 20000000LL;\n\tinline constexpr double Gain = 2.5;\n\tinline constexpr double Half = 2.5;\n\tinline constexpr bool On = true;\n\tinline constexpr uint64_t Most = 18446744073709551615ULL;\n\tinline constexpr int64_t Low = -3LL;\n}\n");
		}

		[TestMethod]
		public void ATypesFileRendersItsTypedefsAndIncludesTheFileOfEachTypeTheyName()
		{
			(string, string)[] files =
			[
				("enum/Mode_enum.yaml", "name: Mode\nmembers:\n  - Idle\n  - Busy\n"),
				("type/base_type.yaml", "types:\n  meters: f32\n"),
				("type/u_type.yaml", "imports:\n  - Mode_enum\n  - base_type\ntypes:\n  height: meters\n  mode: Mode\n  count: u16\n")
			];
			Result types = Harness.Alone("type/u_type.yaml", files);
			Assert.AreEqual(0, types.Problems.Count, string.Join("\n", types.Problems));
			Assert.AreEqual("v/type/u_type.h", types.Alone);
			StringAssert.Contains(types.Files[types.Alone], "#include \"v/enum/Mode_enum.h\"\n#include \"v/type/base_type.h\"\n#include <cstdint>\n\nnamespace v\n{\n\tusing height = ::v::meters;\n\tusing mode = ::v::Mode;\n\tusing count = uint16_t;\n}\n");

			Result mode = Harness.Alone("enum/Mode_enum.yaml", files);
			Assert.AreEqual("v/enum/Mode_enum.h", mode.Alone);
			StringAssert.Contains(mode.Files[mode.Alone], "namespace v\n{\n\tenum class Mode : uint32_t\n\t{\n\t\tIdle,\n\t\tBusy\n\t};\n}\n");
		}

		[TestMethod]
		public void AFileOfOneNodesOwnRendersUnderThatNodesFolderAndNamespace()
		{
			string text = Harness.Base.First(i => i.Path == Telemetry).Text;
			Result result = Harness.Clean((Telemetry, null), ("nodes/a/telem/a_tm_telem.yaml", text));
			Assert.IsFalse(result.Files.ContainsKey("v/telem/a_tm_telem.h"));
			StringAssert.Contains(result.Files["v/nodes/a/telem/a_tm_telem.h"], "namespace v::a::Message\n{\n\tstruct a_tm\n");
			StringAssert.Contains(result.Files["v/nodes/a/telem/a_tm_telem.h"], "namespace v::a::Telemetry\n{\n\tstruct a_tm\n");
			StringAssert.Contains(result.Files["v/a1/a1.h"], "#include \"v/nodes/a/telem/a_tm_telem.h\"");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::a::Telemetry::a_tm::Run<::v::a::Telemetry::a_tm::Params{ ::v::a1::NODE_NAME }>(views.Tx_a_tm_in, views.Tx_a_tm_out);");
		}

		[TestMethod]
		public void ATelemetryAloneSendsOnTheServiceItNamesAndTakesOnlyItsSendersName()
		{
			Result result = Harness.Alone(Telemetry);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			string text = result.Files["v/telem/a_tm_telem.h"];
			StringAssert.Contains(text, "#include \"v/svc/s_svc.h\"");
			StringAssert.Contains(text, "\t\tstruct Params\n\t\t{\n\t\t\tControl::node_name_t Sender;\n\t\t};\n");
			StringAssert.Contains(text, "RET_IF_NOT(udp<param>.Init(::v::Service::tm), false);");
			StringAssert.Contains(text, "static constexpr Control::frame_spec_t SPEC = { param.Sender, ::v::Message::a_tm::HASH, ::v::Message::a_tm::SCHEMA, ::v::Message::a_tm::FRAGMENTS, ::v::Message::a_tm::SIZE };");
		}

		[TestMethod]
		public void AShareAloneRendersOneSenderAndOneReceiverForTheKindOfServiceItIsToldItRides()
		{
			const string file = "share/a_to_b_share.yaml";
			(string, string) services = ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_c1, shared: true }\n");

			Result socket = Harness.Rides(file, "a1_to_b1", services);
			Assert.AreEqual(0, socket.Problems.Count, string.Join("\n", socket.Problems));
			string text = socket.Files["v/share/a_to_b_share.h"];
			Assert.AreEqual(1, text.Split("\n\t\tstruct Tx\n").Length - 1);
			Assert.AreEqual(1, text.Split("\n\t\tstruct Rx\n").Length - 1);
			Assert.AreEqual(2, text.Split("\t\t\tstruct Params\n\t\t\t{\n\t\t\t\tControl::node_name_t Sender;\n\t\t\t\tNet::endpoint_t Service;\n\t\t\t};\n").Length - 1);
			StringAssert.Contains(text, "RET_IF_NOT(udp<param>.Init(ENDPOINT), false);");
			StringAssert.Contains(text, "uint32_t& Rejected;");
			Assert.IsFalse(text.Contains("TripleBuffer") || text.Contains("const char* Service"));

			Result memory = Harness.Rides(file, "a1_to_c1", services);
			Assert.AreEqual(0, memory.Problems.Count, string.Join("\n", memory.Problems));
			text = memory.Files["v/share/a_to_b_share.h"];
			Assert.AreEqual(1, text.Split("\n\t\tstruct Tx\n").Length - 1);
			Assert.AreEqual(1, text.Split("\n\t\tstruct Rx\n").Length - 1);
			StringAssert.Contains(text, "\t\t\tstruct Params\n\t\t\t{\n\t\t\t\tControl::node_name_t Sender;\n\t\t\t\tconst char* Service;\n\t\t\t};\n");
			StringAssert.Contains(text, "\t\t\tstruct Params\n\t\t\t{\n\t\t\t\tconst char* Service;\n\t\t\t};\n");
			StringAssert.Contains(text, "\tprivate:\n\t\ttemplate <const char* service>\n\t\tstatic inline Control::Platform::TripleBuffer<std::array<uint8_t, ::v::Message::a_to_b::SIZE>> link;\n");
			Assert.IsFalse(text.Contains("Udp") || text.Contains("endpoint_t") || text.Contains("Rejected"));
		}

		[TestMethod]
		public void AShareAloneIsRefusedWithoutAServiceOrWithOneThatCannotCarryIt()
		{
			const string file = "share/a_to_b_share.yaml";
			Result none = Harness.Alone(file);
			Assert.AreEqual("FindDeps", none.Failed);
			StringAssert.Contains(string.Join("\n", none.Problems), "a_to_b rides a service named for its two ends, which says whether it goes by socket or through shared memory; name one with --service");

			Result unknown = Harness.Rides(file, "a1_to_b9");
			Assert.AreEqual("CreateBlocks", unknown.Failed);
			StringAssert.Contains(string.Join("\n", unknown.Problems), "a_to_b is to ride 'a1_to_b9', which the model's services do not declare (did you mean 'a1_to_b1'?)");

			Result shape = Harness.Rides(file, "tm");
			Assert.AreEqual("CreateBlocks", shape.Failed);
			StringAssert.Contains(string.Join("\n", shape.Problems), "a_to_b rides a service named for its two ends, <sender>_to_<receiver>, which 'tm' is not");

			Result link = Harness.Rides(file, "a1_to_b1", (file, Harness.Replace(file, "period: 10_000_000\n", "period: 10_000_000\nlink: radio\n")));
			Assert.AreEqual("CreateBlocks", link.Failed);
			StringAssert.Contains(string.Join("\n", link.Problems), "<sender>_to_<receiver>_radio, which 'a1_to_b1' is not");

			Result small = Harness.Rides(file, "a1_to_b1", ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5003 }", "port: 5003, max: 52 }")));
			Assert.AreEqual("CreateBlocks", small.Failed);
			StringAssert.Contains(string.Join("\n", small.Problems), "past the 52 bytes its service carries");

			Result other = Harness.Rides(Telemetry, "a1_to_b1");
			Assert.AreEqual("FindDeps", other.Failed);
			StringAssert.Contains(string.Join("\n", other.Problems), "--service names the service a share file rides when it renders alone");
			Assert.AreEqual("FindDeps", Harness.Rides("v_manifest.yaml", "a1_to_b1").Failed);
		}

		[TestMethod]
		public void CreateBlocksRefusesAShareThatGoesBySocketToOneNodeAndThroughSharedMemoryToAnother()
		{
			Harness.Fails("CreateBlocks", "a_to_b goes by socket on 'a1_to_b1' and through shared memory on 'a1_to_b2'; a share's file renders one sender and one receiver, for one kind of service",
				("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n  - node: b\n    name: b2\n"),
				(Node, Harness.Replace(Node, "  - share_tx: { node: b1, share: a_to_b }\n", "  - share_tx: { node: b1, share: a_to_b }\n  - share_tx: { node: b2, share: a_to_b }\n")),
				("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, shared: true }\n"));
		}

		[TestMethod]
		public void CreateBlocksChecksAShareAgainstEachServiceThatCarriesIt()
		{
			(string, string)[] second =
			[
				("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n  - node: b\n    name: b2\n"),
				(Node, Harness.Replace(Node, "  - share_tx: { node: b1, share: a_to_b }\n", "  - share_tx: { node: b1, share: a_to_b }\n  - share_tx: { node: b2, share: a_to_b }\n"))
			];
			Harness.Clean([.. second, ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, address: 239.1.1.4, port: 5004 }\n")]);
			Harness.Fails("CreateBlocks", "a_to_b's device 'x' alone makes a 53-byte frame, past the 52 bytes its service carries",
				[.. second, ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, address: 239.1.1.4, port: 5004, max: 52 }\n")]);
		}

		[TestMethod]
		public void ParseConfigNamesTheFileAndLineOfAPropertyItsKindDoesNotTake()
		{
			Harness.Fails("FindDeps", "W_block.yaml:4: error: 'colour' is not one of a block's properties", (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\ncolour: red\n"));
		}

		[TestMethod]
		public void ParseConfigRefusesADefaultOnAFieldSinceAFieldStartsAtZero()
		{
			Harness.Fails("FindDeps", "'x' takes no default", (Definition, "name: W\noutputs:\n  - { name: x, type: u8, default: 3 }\n"));
		}

		[TestMethod]
		public void ParseConfigKeepsAParamsDefault()
		{
			Result result = Harness.Clean((Definition, "name: W\nparams:\n  - { name: Gain, type: f32, default: 2.5 }\noutputs:\n  - { name: x, type: u8 }\n"));
			Assert.IsTrue(result.Files["v/a1/a1.cpp"].Contains("::v::Block::W::Params{ 2.5f }"));
		}

		[TestMethod]
		public void ParseConfigRefusesAStructImportSinceTheModelHasNoStructs()
		{
			Harness.Fails("FindDeps", "'pair_struct' is no file to import", (Definition, "name: W\nimports:\n  - pair_struct\noutputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void ParseConfigRefusesABlockThatDoesTwoThings()
		{
			Harness.Fails("FindDeps", "a dispatch's block does one thing, so a telemetry block names telemetry alone, not with block", (Node, Harness.Replace(Node, "  - telemetry: a_tm\n", "  - telemetry: a_tm\n    block: W\n")));
		}

		[TestMethod]
		public void ParseConfigRefusesATelemetryInATaskSinceItsNodeSendsIt()
		{
			Harness.Fails("FindDeps", "a task sends no telemetry; its node does",
				(Node, Harness.Replace(Node, "period: 10_000_000\n", "period: 10_000_000\ntasks:\n  - t\n")),
				("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ndispatch:\n  - telemetry: a_tm\n"));
		}

		[TestMethod]
		public void ParseConfigTakesANodesCommandsAsABlockOfItsDispatchOnly()
		{
			Harness.Fails("FindDeps", "'commands' is not one of a node's properties", (Node, Harness.Replace(Node, "period: 10_000_000\n", "period: 10_000_000\ncommands: a_commands\n")));
			Harness.Fails("FindDeps", "a task takes no commands",
				(Node, Harness.Replace(Node, "period: 10_000_000\n", "period: 10_000_000\ntasks:\n  - t\n")),
				("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ndispatch:\n  - commands: a_commands\n"));
		}

		[TestMethod]
		public void CreateNodesRefusesASecondCommandsBlock()
		{
			Harness.Fails("CreateNodes", "a1 takes one command set, so its dispatch has one commands block", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - commands: a_commands\n")));
		}

		[TestMethod]
		public void ParseConfigHasNoIsolatedSinceACyclesSpinParamSaysIt()
		{
			Harness.Fails("FindDeps", "'isolated' is not one of a node's properties", (Node, Harness.Replace(Node, "period: 10_000_000\n", "period: 10_000_000\nisolated: true\n")));
		}

		[TestMethod]
		public void EvalExpressionsGivesANodesBindsItsPeriodByName()
		{
			Result result = Harness.Clean(
				("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Spin, type: bool, default: false }\n  - { name: Period, type: i64 }\noutputs:\n  - { name: CycleTime, type: i64 }\n"),
				(Node, Harness.Replace(Node, "  - block: Cycle\n", "  - block: Cycle\n    bind:\n      Period: period\n")),
				("nodes/b/b_node.yaml", "name: b\nperiod: 20_000_000\ndispatch:\n  - block: Cycle\n    bind:\n      Spin: true\n      Period: period / 2\n  - share_rx: { node: a1, share: a_to_b }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 20_000_000\ndevices:\n  - { name: x, type: u8 }\n"));
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::Cycle::Params{ false, 10000000LL }");
			StringAssert.Contains(result.Files["v/b1/b1.cpp"], "::v::Block::Cycle::Params{ true, 10000000LL }");
		}

		[TestMethod]
		public void FindDepsListsWhereAMissingFileWouldBe()
		{
			Harness.Fails("FindDeps", "block 'Q' would be", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: Q\n")));
		}

		[TestMethod]
		public void GatherTypesRefusesAConstantDeclaredTwice()
		{
			Harness.Fails("GatherTypes", "constant 'K' is declared twice",
				("const/k_const.yaml", "constants:\n  K: 1\n"), ("const/j_const.yaml", "constants:\n  K: 2\n"),
				(Definition, "name: W\nimports:\n  - k_const\n  - j_const\noutputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void CreateNodesRefusesAPhysicalNamePastSevenCharacters()
		{
			Harness.Fails("CreateNodes", "'a_long_name' is not a physical node's name", ("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a_long_name\n  - node: b\n    name: b1\n"));
		}

		[TestMethod]
		public void CreateNodesSuggestsTheInstanceAnOverrideMisspells()
		{
			Harness.Fails("CreateNodes", "a1 has no block 'V' (did you mean 'W'?)",
				("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n    overrides:\n      V:\n        Gain: 1\n  - node: b\n    name: b1\n"));
		}

		[TestMethod]
		public void EvalExpressionsRefusesAConstantItsFileDoesNotImport()
		{
			Harness.Fails("EvalExpressions", "which this file does not import; add k_const to its imports",
				("const/k_const.yaml", "constants:\n  K: 4\n"),
				(Node, Harness.Replace(Node, "name: a\n", "name: a\nimports:\n  - k_const\n")),
				(Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: y, type: \"u8[K]\" }\n"));
		}

		[TestMethod]
		public void EvalExpressionsKeepsArithmeticExactSoAQuotientThatIsNotWholeNeverRounds()
		{
			Harness.Fails("EvalExpressions", "is not an integer", (Definition, "name: W\nparams:\n  - { name: Count, type: u8, default: 10 / 4 }\noutputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void EvalExpressionsRefusesATypeTheModelHasNot()
		{
			Harness.Fails("EvalExpressions", "'pair' is not a type", (Definition, "name: W\noutputs:\n  - { name: x, type: pair }\n"));
		}

		[TestMethod]
		public void CreateBlocksSplitsATelemetryPastItsServicesMostBytesIntoSectionsOfTheirOwn()
		{
			string devices = string.Concat(Enumerable.Range(0, 20).Select(i => $"  - {{ name: f{i}, type: u64 }}\n"));
			Result result = Harness.Clean(
				("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5001 }", "port: 5001, max: 100 }")),
				(Definition, "name: W\noutputs:\n" + string.Concat(Enumerable.Range(0, 20).Select(i => $"  - {{ name: f{i}, type: \"u64[1]\" }}\n")) + "  - { name: x, type: \"u8[1]\" }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u8[1]\" }\n"),
				(Telemetry, "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n" + devices.Replace("u64 }", "\"u64[1]\" }")));
			C.Definition[] sections = result.Vehicle.Messages.Single(i => i.Name == "a_tm").Frames.ToArray();
			CollectionAssert.AreEqual(new[] { "a_tm_1", "a_tm_2", "a_tm_3", "a_tm_4" }, sections.Select(i => i.Name).ToArray());
			Assert.IsTrue(sections.All(i => i.Size <= 100));
			Assert.AreEqual(20, sections.Sum(i => i.Devices.Count));
			Assert.AreEqual(4, sections.Select(i => System.Convert.ToHexString(i.Hash)).Distinct().Count());
			Assert.AreEqual(1, A(result).Blocks.Count(i => i.Name.StartsWith("Tx_a_tm")));
			foreach (C.Definition section in sections)
				StringAssert.Contains(result.Files["v/telem/a_tm_telem.h"], $"uint8_t frame[::v::Message::{section.Name}::SIZE];");
		}

		[TestMethod]
		public void CreateBlocksRefusesAShareTooBigForItsServiceSinceAShareGoesWhole()
		{
			Harness.Fails("CreateBlocks", "a share goes whole, so only a telemetry is split",
				("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5003 }", "port: 5003, max: 60 }")),
				(Definition, "name: W\noutputs:\n  - { name: x, type: \"u32[1]\" }\n  - { name: y, type: \"u32[1]\" }\n  - { name: z, type: \"u32[1]\" }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u32[1]\" }\n  - { name: y, type: \"u32[1]\" }\n  - { name: z, type: \"u32[1]\" }\n"),
				(Telemetry, null), (Node, Harness.Replace(Node, "  - telemetry: a_tm\n", "")));
		}

		[TestMethod]
		public void CreateBlocksRefusesAShareWhoseRouteHasNoService()
		{
			Harness.Fails("CreateBlocks", "on service 'a1_to_b1', which the model's services do not declare", ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "a1_to_b1", "a1_to_c1")));
		}

		[TestMethod]
		public void TransformInputsGivesEachScalarOutputItsOverrideAndAMuxAfterItsWriter()
		{
			B.Node a = A(Harness.Clean());
			CollectionAssert.IsSubsetOf(new[] { "x_ctrl", "x_override", "x_operator", "x" }, a.Fields.Select(i => i.Name).ToArray());
			string[] blocks = a.Blocks.Select(i => i.Name).ToArray();
			Assert.AreEqual(System.Array.IndexOf(blocks, "W") + 1, System.Array.IndexOf(blocks, "x_mux"));
			C.CommandsBlock commands = a.Blocks.Select(i => i.Source is C.CommandsBlock c ? c : null).First(i => i != null);
			CollectionAssert.IsSubsetOf(new[] { "cmd.go", "x_override", "x_operator" }, commands.Commands.Select(i => i.Field).ToArray());
		}

		[TestMethod]
		public void ANodesCommandsAreOneTableTheRuntimesBlockTakesAndAListingOfThem()
		{
			Result result = Harness.Clean();
			Assert.IsFalse(result.Files.Keys.Any(i => i.Contains("Commands")));
			StringAssert.Contains(result.Files["v/a1/a1.h"], "\t\t::Control::command_t Commands_table[5];\n\t\t::Control::Commands::Inputs Commands_in;\n\t\t::Control::Commands::Outputs Commands_out;\n");
			string source = result.Files["v/a1/a1.cpp"];
			StringAssert.Contains(source, "\t.Commands_table\n\t{\n\t\t{ 791078332u, state.cmd.go },\n");
			StringAssert.Contains(source, "\t\t{ " + C.Schema.Crc32("x_operator") + "u, state.x_operator }\n\t},\n\t.Commands_in{},\n\t.Commands_out{ views.Commands_table, { state.rx.commands.valid, state.rx.commands.invalid }, state.rx.rejected },\n");
			StringAssert.Contains(source, "\t::Control::Commands::Run<::Control::Commands::Params{ ::v::a1::NODE_NAME, ::v::Service::cmd_a, 2 }>(views.Commands_in, views.Commands_out);\n");
			StringAssert.Contains(source, "RET_IF_NOT((::Control::Commands::Init<::Control::Commands::Params{ ::v::a1::NODE_NAME, ::v::Service::cmd_a, 2 }>(views.Commands_in, views.Commands_out)), false);");
			StringAssert.Matches(result.Files["v/a1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"^" + System.Text.RegularExpressions.Regex.Escape(Phases.Emit.Banner) + @"\ncmd_a 239\.1\.1\.2:5002\ncmd\.go +bool\nCycleTime_override +bool\nCycleTime_operator +i64\nx_override +bool\nx_operator +u8\n$"));
			Assert.IsFalse(result.Files.ContainsKey("v/b1/node_commands.txt"));
		}

		[TestMethod]
		public void ANodesStateIsOneStaticObjectAndItsViewsAConstantBoundToItAsItCompiles()
		{
			(string, string)[] model =
			[
				("blocks/Sum_block.yaml", "name: Sum\ninputs:\n  - { name: Terms, type: \"u8[]\" }\n  - { name: Bias, type: u8 }\noutputs:\n  - { name: Total, type: u8 }\n"),
				("nodes/a/a_node.yaml", "name: a\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n  - block: W\n  - block: Sum\n    bind:\n      Terms: [x, 5]\n      Bias: 3\n      Total: total\n"),
				("nodes/b/b_node.yaml", "name: b\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n"),
				("share/a_to_b_share.yaml", null), ("telem/a_tm_telem.yaml", null), ("commands/a_commands.yaml", null)
			];
			Result result = Harness.Clean(model);
			string header = result.Files["v/a1/a1.h"];
			StringAssert.Contains(header, "\tstruct Node\n\t{\n\t\tstatic State state;\n\n\t\tstatic const Views views;\n\n\t\tstatic bool Init();\n\n\t\tstatic void Dispatch();\n\t};\n");
			Assert.IsFalse(header.Contains("Views("));
			string source = result.Files["v/a1/a1.cpp"];
			StringAssert.Contains(source, "constinit v::a1::State v::a1::Node::state{};\n\nconstinit const v::a1::Views v::a1::Node::views =\n{\n\t.Cycle_in{},\n");
			StringAssert.Contains(source, "\t.Sum_Terms_list{ &state.x, &Views::Sum_Terms_1_value },\n\t.Sum_in{ views.Sum_Terms_list, Views::Sum_Bias_value },\n\t.Sum_out{ state.total }\n};\n");

			if (!Harness.Has("g++") || !Harness.Has("nm"))
				Assert.Inconclusive("no g++ or no nm");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, true);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/a1/a1.h"
					#include <cstdio>

					bool v::Block::Cycle::Init(const Inputs&, const Outputs&) { return true; }
					void v::Block::Cycle::Run(const Inputs&, const Outputs& out) { out.CycleTime++; }
					bool v::Block::W::Init(const Inputs&, const Outputs&) { return true; }
					void v::Block::W::Run(const Inputs&, const Outputs& out) { out.x = 4; }
					bool v::Block::Sum::Init(const Inputs&, const Outputs&) { return true; }
					void v::Block::Sum::Run(const Inputs& in, const Outputs& out)
					{
						uint8_t total = in.Bias;
						for (const uint8_t term : in.Terms)
							total = static_cast<uint8_t>(total + term);
						out.Total = total;
					}

					int main()
					{
						const bool started = v::a1::Node::Init();
						v::a1::Node::Dispatch();
						const v::a1::State& state = v::a1::Node::state;
						const bool ok = started && state.CycleTime == 1 && state.x == 4 && state.total == 12 && &v::a1::Node::views.Sum_out.Total == &state.total;
						printf(ok ? "0 failed\n" : "1 failed\n");
						return ok ? 0 : 1;
					}
					""");
				string tests = Path.Combine(Harness.Root, "tools", "ctrlgen.tests");
				string node = Path.Combine("v", "a1", "a1.cpp");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -I \"{tests}\" -I \"{folder}\" main.cpp \"{node}\" -o node", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "node"), "", folder);
				Assert.AreEqual(0, exit, output);
				(int compiled, string failed) = Harness.Shell("g++", $"-std=c++20 -fno-pie -I \"{tests}\" -I \"{folder}\" -c \"{node}\" -o a1.o", folder);
				Assert.AreEqual(0, compiled, failed);
				string symbols = Harness.Shell("nm", "-C a1.o", folder).Output;
				StringAssert.Matches(symbols, new System.Text.RegularExpressions.Regex(@" R v::a1::Node::views\n"));
				StringAssert.Matches(symbols, new System.Text.RegularExpressions.Regex(@" B v::a1::Node::state\n"));
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void ACommandSetWithNoCommandsOnANodeThatAddsNoneGivesTheRuntimesBlockAnEmptyTable()
		{
			Result result = Harness.Clean(("nodes/a/a_node.yaml", "name: a\nperiod: 10_000_000\ndispatch:\n  - commands: a_commands\n"),
				("nodes/b/b_node.yaml", "name: b\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n"),
				("commands/a_commands.yaml", "name: a_commands\nimports:\n  - s_svc\nservice: cmd_a\n"),
				("share/a_to_b_share.yaml", null), ("telem/a_tm_telem.yaml", null));
			Assert.IsFalse(result.Files["v/a1/a1.h"].Contains("Commands_table"));
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "\t.Commands_out{ {}, { state.rx.commands.valid, state.rx.commands.invalid }, state.rx.rejected }\n");
			Assert.AreEqual(Phases.Emit.Banner + "\ncmd_a 239.1.1.2:5002\n", result.Files["v/a1/node_commands.txt"]);
		}

		[TestMethod]
		public void BuildModelRefusesTwoCommandsOfOneHashSinceAFrameCouldMeanEither()
		{
			Assert.AreEqual(C.Schema.Crc32("plumless"), C.Schema.Crc32("buckeroo"));
			Harness.Fails("BuildModel", "a1's commands 'plumless' and 'buckeroo' have the same hash, so a frame could mean either; rename one",
				("commands/a_commands.yaml", "name: a_commands\nimports:\n  - s_svc\nservice: cmd_a\ncommands:\n  - { name: plumless, type: bool }\n  - { name: buckeroo, type: bool }\n"));
		}

		[TestMethod]
		public void TransformInputsMuxesThroughTheModelsOwnMuxBlockOfTheFieldsType()
		{
			Result result = Harness.Clean();
			StringAssert.Contains(result.Files["v/blocks/Mux_block.h"], "template <typename T>\n\tstruct Mux");
			StringAssert.Contains(result.Files["v/blocks/instances/Mux_block.h"], "template struct ::v::Block::Mux<uint8_t>;");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::Mux<uint8_t>::Run(views.x_mux_in, views.x_mux_out);");
			Harness.Fails("TransformInputs", "the model has no Mux_block.yaml", ("blocks/Mux_block.yaml", null));
			Harness.Fails("TransformInputs", "so it has one type, T, the inputs Value1: T, Value2: T and Select: bool, and one output, Value: T",
				("blocks/Mux_block.yaml", "name: Mux\ntypes:\n  - T\ninputs:\n  - { name: Value1, type: T }\noutputs:\n  - { name: Value, type: T }\n"));
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "x_mux_in{ state.x_ctrl, state.x_operator, state.x_override }");
		}

		[TestMethod]
		public void EvalExpressionsInstancesADefinitionWithTypesWhenItsBlockGivesThem()
		{
			string block = "  - block: W\n  - block: Mux\n    name: Safe\n    types: { T: f32 }\n    bind:\n      Value1: 2.5\n      Value2: 0\n      Select: cmd.go\n      Value: safe\n";
			Result result = Harness.Clean((Node, Harness.Replace(Node, "  - block: W\n", block)));
			string node = result.Files["v/a1/a1.h"];
			StringAssert.Contains(node, "static constexpr float Safe_Value1_value = 2.5f;");
			StringAssert.Contains(node, "static constexpr float Safe_Value2_value = 0.0f;");
			StringAssert.Contains(node, "::v::Block::Mux<float>::Inputs Safe_in;");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "Safe_in{ Views::Safe_Value1_value, Views::Safe_Value2_value, state.cmd.go }");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::Mux<float>::Run(views.Safe_in, views.Safe_out);");
			StringAssert.Contains(result.Files["v/blocks/instances/Mux_block.h"], "template struct ::v::Block::Mux<float>;");
			StringAssert.Contains(result.Files["v/blocks/instances/Mux_block.h"], "template struct ::v::Block::Mux<uint8_t>;");
		}

		[TestMethod]
		public void EvalExpressionsRefusesADefinitionWithTypesWhoseBlockGivesNoneOrOneItHasNot()
		{
			Harness.Fails("EvalExpressions", "block Mux takes a type, T, so a1's Mux gives it, as types: { T: f32 }", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: Mux\n")));
			Harness.Fails("EvalExpressions", "block W has no type 'T'", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    types: { T: f32 }\n")));
			Harness.Fails("EvalExpressions", "a type given to a block is one primitive, enum or typedef", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: Mux\n    types: { T: \"f32[2]\" }\n")));
		}

		[TestMethod]
		public void TransformInputsLeavesAnArrayAndANodeWithNoCommandsAlone()
		{
			Result result = Harness.Clean(
				(Definition, "name: W\noutputs:\n  - { name: x, type: \"u8[2]\" }\n  - { name: y, type: \"u8[2]\" }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u8[2]\" }\n"),
				(Telemetry, "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - { name: x, type: \"u8[2]\" }\n  - { name: y, type: \"u8[2]\" }\n"));
			Assert.IsFalse(A(result).Fields.Any(i => i.Name == "x_ctrl"));
			Assert.IsFalse(result.Vehicle.Nodes.First(i => i.Name == "b1").Fields.Any(i => i.Name.EndsWith("_ctrl")));
		}

		[TestMethod]
		public void BuildModelRefusesAnInputOnAFieldWrittenLaterWithoutPrev()
		{
			(string, string) reader = ("blocks/R_block.yaml", "name: R\ninputs:\n  - { name: x, type: u8 }\n");
			Harness.Fails("BuildModel", "says so with prev: true", reader, (Node, Harness.Replace(Node, "  - block: W\n", "  - block: R\n  - block: W\n")));
			Harness.Clean(("blocks/R_block.yaml", "name: R\ninputs:\n  - { name: x, type: u8, prev: true }\n"), (Node, Harness.Replace(Node, "  - block: W\n", "  - block: R\n  - block: W\n")));
			Harness.Fails("BuildModel", "drop prev", ("blocks/R_block.yaml", "name: R\ninputs:\n  - { name: x, type: u8, prev: true }\n"), (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: R\n")));
		}

		[TestMethod]
		public void BuildModelSuggestsTheFieldAWireMisspells()
		{
			Harness.Fails("BuildModel", "(did you mean 'x'?)", ("blocks/R_block.yaml", "name: R\ninputs:\n  - { name: In, type: u8 }\n"),
				(Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: R\n    bind:\n      In: xx\n")));
		}

		[TestMethod]
		public void BuildModelFailsABlockThatReadsTheCyclesTimeWhenNothingWritesIt()
		{
			Harness.Fails("BuildModel", "reads b1's field CycleTime, the cycle's time, an i64, which no block writes", ("nodes/b/b_node.yaml", Harness.Replace("nodes/b/b_node.yaml", "  - block: Cycle\n", "")));
		}

		[TestMethod]
		public void BuildModelNeverAddsTheCycleBlockItself()
		{
			B.Node a = A(Harness.Clean());
			Assert.AreEqual(1, a.Blocks.Count(i => i.Name == "Cycle"));
			Assert.AreEqual(0, Harness.Clean(("nodes/b/b_node.yaml", "name: b\nperiod: 10_000_000\ndispatch: []\n"), (Node, Harness.Replace(Node, "  - share_tx: { node: b1, share: a_to_b }\n", "")))
				.Vehicle.Nodes.First(i => i.Name == "b1").Blocks.Count);
		}

		[TestMethod]
		public void BuildModelRefusesATelemetryCarryingAnOverriddenFieldWithoutItsCompanions()
		{
			Harness.Fails("BuildModel", "so it carries 'x_override' too; add it", (Telemetry, Harness.Replace(Telemetry, "  - { name: x_override, type: bool }\n", "")));
		}

		[TestMethod]
		public void BuildModelRunsEachBlockWhereTheDispatchPutsIt()
		{
			CollectionAssert.AreEqual(new[] { "Cycle", "CycleTime_mux", "Commands", "W", "x_mux", "Tx_b1_a_to_b", "Tx_a_tm" }, A(Harness.Clean()).Blocks.Select(i => i.Name).ToArray());

			Result result = Harness.Clean(("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "a1_to_b1", "b1_to_a1")),
				(Node, "name: a\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n  - block: W\n  - commands: a_commands\n  - share_rx: { node: b1, share: a_to_b }\n  - telemetry: a_tm\n"),
				("blocks/V_block.yaml", "name: V\noutputs:\n  - { name: v, type: u8 }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: v, type: u8 }\n"),
				("nodes/b/b_node.yaml", "name: b\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n  - block: V\n  - share_tx: { node: a1, share: a_to_b }\n"));
			CollectionAssert.AreEqual(new[] { "Cycle", "CycleTime_mux", "W", "x_mux", "Commands", "Rx_b1_a_to_b", "Tx_a_tm" }, A(result).Blocks.Select(i => i.Name).ToArray());
		}

		[TestMethod]
		public void BuildModelRefusesASendBeforeItsFieldsWriter()
		{
			Harness.Fails("BuildModel", "a1 sends a_to_b before the override of x writes 'x' in its cycle; send it after its writer",
				(Node, "name: a\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n  - commands: a_commands\n  - share_tx: { node: b1, share: a_to_b }\n  - block: W\n  - telemetry: a_tm\n"));
		}

		[TestMethod]
		public void PackBoolsIsEachFilesOwnAndOffWhenLeftOut()
		{
			const string telemetry = "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\nKEYdevices:\n  - { name: x, type: u8 }\n  - { name: x_ctrl, type: u8 }\n  - { name: x_operator, type: u8 }\n  - { name: x_override, type: bool }\n  - { name: cmd.go, type: bool }\n";
			const string share = "name: a_to_b\nperiod: 10_000_000\nKEYdevices:\n  - { name: x, type: u8 }\n  - { name: cmd.go, type: bool }\n";
			const string bytes = "Control::Put(&frame[55], in.x_override);\n\t\t\tControl::Put(&frame[56], in.cmd.go);";
			const string bits = "Control::PutBit(&frame[55], 0, in.x_override);\n\t\t\tControl::PutBit(&frame[55], 1, in.cmd.go);";
			const string tm = "v/telem/a_tm_telem.h";
			const string ab = "v/share/a_to_b_share.h";

			Result plain = Harness.Clean((Telemetry, telemetry.Replace("KEY", "")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
			StringAssert.Contains(plain.Files[tm], ";bool:x_override;bool:cmd.go\"");
			StringAssert.Contains(plain.Files[tm], "static constexpr size_t SIZE = 57;");
			StringAssert.Contains(plain.Files[tm], bytes);
			StringAssert.Contains(plain.Files[ab], "Control::Put(&frame[53], in.cmd.go);");
			StringAssert.Contains(plain.Files[ab], "Control::Get(&frame[53], out.cmd.go);");

			Result off = Harness.Clean((Telemetry, telemetry.Replace("KEY", "pack_bools: false\n")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
			Assert.AreEqual(plain.Files[tm], off.Files[tm]);

			Result packed = Harness.Clean((Telemetry, telemetry.Replace("KEY", "pack_bools: true\n")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
			StringAssert.Contains(packed.Files[tm], ";b:x_override;b:cmd.go\"");
			StringAssert.Contains(packed.Files[tm], "static constexpr size_t SIZE = 56;");
			StringAssert.Contains(packed.Files[tm], bits);
			Assert.AreEqual(plain.Files[ab], packed.Files[ab]);

			Result shared = Harness.Clean((Telemetry, telemetry.Replace("KEY", "")), ("share/a_to_b_share.yaml", share.Replace("KEY", "pack_bools: true\n")));
			StringAssert.Contains(shared.Files[ab], "Control::PutBit(&frame[53], 0, in.cmd.go);");
			StringAssert.Contains(shared.Files[ab], "Control::GetBit(&frame[53], 0, out.cmd.go);");
			Assert.AreEqual(plain.Files[tm], shared.Files[tm]);

			Harness.Fails("EvalExpressions", "a_tm's pack_bools is true or false, not 'maybe'", (Telemetry, telemetry.Replace("KEY", "pack_bools: maybe\n")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
		}

		[TestMethod]
		public void CheckModelRefusesAShareTheOtherSideDoesNotTake()
		{
			Harness.Fails("CheckModel", "a1 sends a_to_b to b1, which does not take it", ("nodes/b/b_node.yaml", "name: b\nperiod: 10_000_000\ndispatch:\n  - block: Cycle\n"));
		}

		private const string Served = "name: W\nparams:\n  - { name: Service, type: service }\noutputs:\n  - { name: x, type: u8 }\n";

		private static (string, string) Serving(string service, string imports = "imports:\n  - s_svc\n") =>
			(Node, Harness.Replace(Node, "  - block: W\n", $"  - block: W\n    bind:\n      Service: {service}\n").Replace("name: a\n", "name: a\n" + imports));

		[TestMethod]
		public void TransformInputsGivesAServiceParamTheEndpointOfTheServiceItNames()
		{
			Result result = Harness.Clean((Definition, Served), Serving("tm"));
			StringAssert.Contains(result.Files["v/blocks/W_block.h"], "#include \"runtime/Net.h\"");
			StringAssert.Contains(result.Files["v/blocks/W_block.h"], "Net::endpoint_t Service;");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::W::Params{ { Net::ipv4_addr_t(239, 1, 1, 1), 5001 } }");
			StringAssert.Contains(result.Files["v/blocks/instances/W_block.h"], "::v::Block::W::Params{ { Net::ipv4_addr_t(239, 1, 1, 1), 5001 } }");
		}

		[TestMethod]
		public void TransformInputsGivesAServiceParamItsDefaultWhenItsBlockNamesNone()
		{
			string defaulted = "name: W\nimports:\n  - s_svc\nparams:\n  - { name: Service, type: service, default: cmd_a }\noutputs:\n  - { name: x, type: u8 }\n";
			Result result = Harness.Clean((Definition, defaulted));
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::W::Params{ { Net::ipv4_addr_t(239, 1, 1, 2), 5002 } }");
		}

		[TestMethod]
		public void TransformInputsRefusesAServiceParamNamingNoServiceASharedOneOrOneItsFileDoesNotImport()
		{
			Harness.Fails("TransformInputs", "a_node.yaml:10: error: a1's W gives 'tn' for param 'Service', which is not a service (did you mean 'tm'?)", (Definition, Served), Serving("tn"));
			Harness.Fails("TransformInputs", "which is shared memory and has no address", (Definition, Served), Serving("mem"),
				("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: mem, shared: true }\n"));
			Harness.Fails("TransformInputs", "add s_svc to its imports", (Definition, Served), Serving("tm", ""));
		}

		[TestMethod]
		public void EvalExpressionsRefusesServiceAsAnythingButAParamsTypeAndAListForAServiceParam()
		{
			Harness.Fails("EvalExpressions", "'service' is the type of a block's param alone", (Definition, "name: W\ninputs:\n  - { name: Where, type: service }\noutputs:\n  - { name: x, type: u8 }\n"));
			Harness.Fails("EvalExpressions", "param 'Service' is a service, so it is given one service's name", (Definition, Served), Serving("[tm, cmd_a]"));
		}

		[TestMethod]
		public void ABlockReadsItsServiceParamAsAnEndpointWhereItCompiles()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean((Definition, Served), Serving("tm"));
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, true);
				File.WriteAllText(Path.Combine(folder, "W.cpp"), """
					#include "v/blocks/W_block.h"

					template <v::Block::W::Params param>
					bool v::Block::W::Init(const Inputs&, const Outputs&)
					{
						static_assert(param.Service.port == 5001);
						static_assert(param.Service.addr.bytes[3] == 239 && param.Service.addr.bytes[0] == 1);
						return true;
					}

					template <v::Block::W::Params param>
					void v::Block::W::Run(const Inputs&, const Outputs& out)
					{
						out.x = static_cast<uint8_t>(param.Service.port);
					}

					#include "v/blocks/instances/W_block.h"
					""");
				string tests = Path.Combine(Harness.Root, "tools", "ctrlgen.tests");
				foreach (string source in new[] { "W.cpp", Path.Combine("v", "a1", "a1.cpp") })
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only -I \"{tests}\" -I \"{folder}\" \"{source}\"", folder);
					Assert.AreEqual(0, exit, $"{source}:\n{output}");
				}
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void FindDepsFindsABlockInAnyFolderUnderBlocksSharedOrItsNodesOwn()
		{
			string w = Harness.Base.First(i => i.Path == Definition).Text;
			Harness.Clean((Definition, null), ("blocks/control/loops/W_block.yaml", w));
			Harness.Clean((Definition, null), ("nodes/a/blocks/own/W_block.yaml", w));
			Harness.Fails("FindDeps", "block 'W' would be W_block.yaml in", (Definition, null), ("nodes/b/blocks/W_block.yaml", w));
		}

		[TestMethod]
		public void FindDepsLooksInImportsOnlyForTheKindsAFileImports()
		{
			const string share = "share/a_to_b_share.yaml";
			string text = Harness.Base.First(i => i.Path == share).Text;
			Harness.Fails("FindDeps", "share 'a_to_b' would be", (share, null), ("imports/a_to_b_share.yaml", text));
			Harness.Clean(("svc/s_svc.yaml", null), ("imports/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text));
		}

		[TestMethod]
		public void FindDepsRefusesTwoBlocksOfOneNameWhereverTheirFilesSit()
		{
			string w = Harness.Base.First(i => i.Path == Definition).Text;
			Harness.Fails("FindDeps", "W_block.yaml:1: error: block 'W' is defined here and in", ("blocks/deep/down/W_block.yaml", w));
			Harness.Fails("FindDeps", "no two blocks share a name", ("nodes/b/blocks/W_block.yaml", w));
		}

		private const string MachineFile = "nodes/a/sm/m_sm.yaml";

		private const string MachineText = "name: m\noutputs:\n  - { name: lamp, type: bool }\n  - { name: beat, type: u8 }\ntriggers:\n  - name: either\n    command: LEAVE\n    when_1:\n      - cmd.go == true\n      - x >= 9\n"
			+ "states:\n  - name: Boot\n    transitions: { GO: Idle }\n    sequence:\n      - { time: 0, timeout: GO }\n  - name: Idle\n    transitions: { LEAVE: Done }\n    sequence:\n      - { time: \"*\", set: { lamp: true } }\n      - { time: 0, set: { beat: 1 } }\n"
			+ "  - name: Done\n    sequence:\n      - { time: 0, set: { lamp: false } }\n";

		private static (string, string)[] Machine(string from = null, string to = null)
		{
			if (from != null)
				Assert.IsTrue(MachineText.Contains(from), $"the machine has no '{from}'");
			return [(MachineFile, from == null ? MachineText : MachineText.Replace(from, to)), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m\n  - block: W\n"))];
		}

		[TestMethod]
		public void ANodesOwnCodeSitsInItsFolderSoABlockThereMayNotTakeTheNodesName()
		{
			Result result = Harness.Clean(Machine());
			Assert.IsTrue(result.Files.ContainsKey("v/a1/a1.h") && result.Files.ContainsKey("v/a1/a1.cpp") && result.Files.ContainsKey("v/a1/m.h"));
			Assert.IsFalse(result.Files.ContainsKey("v/a1.h") || result.Files.ContainsKey("v/a1.cpp"));
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "#include \"v/a1/a1.h\"");
			StringAssert.Contains(result.Files["v/a1/Program.h"], "#include \"v/a1/a1.h\"");
			Harness.Fails("CreateNodes", "a1's block 'a1' takes the node's own name, and with it the name of the node's generated file",
				("nodes/a/sm/a1_sm.yaml", MachineText.Replace("name: m\n", "name: a1\n")), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: a1\n  - block: W\n")));
		}

		[TestMethod]
		public void ATriggerRaisesItsCommandWhenAllOfWhenAllHoldOrAnyOfWhen1()
		{
			StringAssert.Contains(Harness.Clean(Machine()).Files["v/a1/m.cpp"], "if (out.pending == ::v::a::m_Command::NoCmd && (in.cmd.go == true || in.x >= 9u))");
			StringAssert.Contains(Harness.Clean(Machine("when_1:", "when_all:")).Files["v/a1/m.cpp"], "if (out.pending == ::v::a::m_Command::NoCmd && in.cmd.go == true && in.x >= 9u)");
			StringAssert.Contains(Harness.Clean(Machine()).Files["v/a1/m.dot"], "cmd.go == true\\nor x >= 9");
		}

		[TestMethod]
		public void ParseConfigRefusesWhenAndATriggerWithBothListsOrNoConditions()
		{
			Harness.Fails("FindDeps", "trigger either's conditions are when_all, every one holding, or when_1, any one holding; 'when' is neither", Machine("when_1:", "when:"));
			Harness.Fails("FindDeps", "trigger either has when_all and when_1 both", Machine("    when_1:\n", "    when_all:\n      - cmd.go == false\n    when_1:\n"));
			Harness.Fails("FindDeps", "trigger either has no conditions; a command nothing waits for is a timeout of its state's sequence, as { time: 0, timeout: LEAVE }",
				Machine("    when_1:\n      - cmd.go == true\n      - x >= 9\n", ""));
		}

		[TestMethod]
		public void ASequenceEntryAtStarSetsItsOutputsEveryCycleOfItsState()
		{
			StringAssert.Contains(Harness.Clean(Machine()).Files["v/a1/m.cpp"], "case ::v::a::m_State::Idle:\n\t\t\tout.lamp = true;\n\t\t\tif (out.tick == 0u)\n\t\t\t\tout.beat = 1u;\n\t\t\tbreak;");
			Harness.Fails("EvalExpressions", "state Boot's timeout GO has the time *, every cycle; a timeout raises its command at one time", Machine("{ time: 0, timeout: GO }", "{ time: \"*\", timeout: GO }"));
			Harness.Fails("FindDeps", "m_sm.yaml:19: error: not YAML: a bare * begins a YAML alias, so quote it, as time: \"*\"", Machine("time: \"*\"", "time: *"));
		}

		[TestMethod]
		public void BuildModelRefusesATransitionWhoseCommandNoTriggerOrTimeoutRaises()
		{
			Harness.Fails("BuildModel", "state Boot moves on GO, which no trigger raises and no timeout of its sequence does; a command needs one of them", Machine("    sequence:\n      - { time: 0, timeout: GO }\n", ""));
		}

		[TestMethod]
		public void AMachineStartsByItsFirstStatesTimeoutAndRunsItsSequencesAsWritten()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean(Machine());
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, true);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/a1/m.h"
					#include <cstdio>

					int main()
					{
						int64_t time = 0;
						bool go = false;
						uint8_t x = 0;
						v::a::m_State state = {};
						v::a::m_State previous = {};
						v::a::m_Command pending = {};
						uint32_t tick = 0;
						int64_t entry = 0;
						bool lamp = false;
						uint8_t beat = 0;
						const v::a1::m::Inputs in = { time, { go }, x };
						const v::a1::m::Outputs out = { state, previous, pending, tick, entry, lamp, beat };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};

						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Boot && pending == v::a::m_Command::GO, "the first cycle stays in Boot and holds its time 0 timeout's command");
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Idle && pending == v::a::m_Command::NoCmd && lamp && beat == 1, "the next cycle moves on it and runs the new state's time 0 entry");
						lamp = false;
						beat = 0;
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Idle && lamp && beat == 0, "a * entry sets its output every cycle, a time 0 entry once");
						x = 9;
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Done && !lamp, "when_1 raises its command on its second condition alone");

						state = {};
						tick = 0;
						x = 0;
						v::a1::m::Run(in, out);
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Idle, "a second start reaches Idle the same way");
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Idle, "and stays while neither condition holds");
						go = true;
						v::a1::m::Run(in, out);
						check(state == v::a::m_State::Done, "when_1 raises its command on its first condition alone");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -I \"{folder}\" main.cpp \"{Path.Combine("v", "a1", "m.cpp")}\" -o machine", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "machine"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		private const string AlarmFile = "nodes/a/alarms/a_alarms.yaml";

		private const string AlarmText = "name: a_alarms\nalarms:\n  - name: hot\n    when_all:\n      - { value1: x, op: gte, value2: 9, persistence: 3 }\n"
			+ "  - name: either\n    when_1:\n      - { value1: cmd.go, op: eq, value2: true, persistence: 1 }\n      - { value1: 200, op: lt, value2: x, persistence: 1 }\n";

		private static (string, string)[] Alarms(string from = null, string to = null)
		{
			if (from != null)
				Assert.IsTrue(AlarmText.Contains(from), $"the alarm file has no '{from}'");
			return [(AlarmFile, from == null ? AlarmText : AlarmText.Replace(from, to)), (Node, Harness.Replace(Node, "  - block: W\n", "  - alarms: a_alarms\n  - block: W\n"))];
		}

		[TestMethod]
		public void AnAlarmIsTrueWhileItsConditionsHoldTheirPersistenceAndItIsNotInhibited()
		{
			Result result = Harness.Clean(Alarms());
			string run = result.Files["v/a1/a_alarms.cpp"];
			StringAssert.Contains(run, "out.counts.hot.c1 = in.hot.c1.value1 >= in.hot.c1.value2 ? std::min(out.counts.hot.c1 + 1u, 3u) : 0u;");
			StringAssert.Contains(run, "out.alarm.hot = !in.hot.inhibit && out.counts.hot.c1 >= 3u;");
			StringAssert.Contains(run, "out.alarmed.hot = out.alarmed.hot || out.alarm.hot;");
			StringAssert.Contains(run, "out.alarm.either = !in.either.inhibit && (in.either.c1.value1 == in.either.c1.value2 || in.either.c2.value1 < in.either.c2.value2);");
			StringAssert.Contains(result.Files["v/a1/a1.h"], "uint32_t hot_1_count;");
			StringAssert.Contains(result.Files["v/a1/node_commands.txt"], "\nalarm.hot_inhibit ");
			StringAssert.Contains(result.Files["v/a1/node_commands.txt"], "\nalarm.hot_alarmed ");
			Assert.IsFalse(result.Files["v/a1/a1.h"].Contains("hot_alarmed_ctrl") || result.Files["v/a1/a1.h"].Contains("bool hot_ctrl;") || result.Files["v/a1/node_commands.txt"].Contains("alarm.hot_override"));
		}

		[TestMethod]
		public void AnAlarmsConstantIsAStateElementTheOperatorMayOverride()
		{
			Result result = Harness.Clean(Alarms());
			string start = result.Files["v/a1/a_alarms.cpp"];
			StringAssert.Contains(start, "out.values.hot.c1 = 9u;");
			StringAssert.Contains(start, "out.values.either.c1 = true;");
			StringAssert.Contains(start, "out.values.either.c2 = 200u;");
			string node = result.Files["v/a1/a1.h"];
			foreach (string field in new[] { "uint8_t hot_1_value2_ctrl;", "bool hot_1_value2_override;", "uint8_t hot_1_value2_operator;", "uint8_t hot_1_value2;", "bool either_1_value2;", "uint8_t either_2_value1;" })
				StringAssert.Contains(node, field);
			Assert.IsFalse(node.Contains("a_alarms_hot_c1_value2_value"));
			StringAssert.Contains(result.Files["v/a1/node_commands.txt"], "\nalarm.hot_1_value2_override ");
			StringAssert.Contains(result.Files["v/a1/node_commands.txt"], "\nalarm.hot_1_value2_operator ");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "::v::Block::Mux<uint8_t>::Run(views.alarm_hot_1_value2_mux_in, views.alarm_hot_1_value2_mux_out);");
			StringAssert.Contains(result.Files["v/a1/a1.cpp"], "a_alarms_in{ { state.alarm.hot_inhibit, { state.x, state.alarm.hot_1_value2 } }");
		}

		[TestMethod]
		public void AManifestOverrideReplacesAnAlarmsValueAsItDoesABlocksInput()
		{
			string manifest = Harness.Base.First(i => i.Path == "v_manifest.yaml").Text;
			(string, string) Overriding(string key) => ("v_manifest.yaml", manifest.Replace("    name: a1\n", $"    name: a1\n    overrides:\n      a_alarms:\n        {key}: 7\n"));
			StringAssert.Contains(Harness.Clean([.. Alarms(), Overriding("hot.1.value2")]).Files["v/a1/a_alarms.cpp"], "out.values.hot.c1 = 7u;");
			Harness.Fails("EvalExpressions", "a1's a_alarms has no value 'hot.2.value2'; an alarm's value is <alarm>.<condition>.value1 or value2, counting conditions from 1 (did you mean 'hot.1.value2'?)",
				[.. Alarms(), Overriding("hot.2.value2")]);
		}

		[TestMethod]
		public void AnAlarmOnANodeWithNoCommandsHasNoInhibitAndItsConstantStaysOne()
		{
			string b = "nodes/b/b_node.yaml";
			Result result = Harness.Clean(("nodes/b/alarms/b_alarms.yaml", "name: b_alarms\nalarms:\n  - name: far\n    when_all:\n      - { value1: a1.x, op: gt, value2: 5, persistence: 1 }\n"),
				(b, Harness.Base.First(i => i.Path == b).Text + "  - alarms: b_alarms\n"));
			StringAssert.Contains(result.Files["v/b1/b_alarms.cpp"], "out.alarm.far = in.far.c1.value1 > in.far.c1.value2;");
			StringAssert.Contains(result.Files["v/b1/b1.h"], "static constexpr uint8_t b_alarms_far_c1_value2_value = 5u;");
			Assert.IsFalse(result.Files["v/b1/b1.h"].Contains("far_inhibit") || result.Files["v/b1/b1.h"].Contains("far_1_value2"));
		}

		[TestMethod]
		public void AnAlarmsConditionIsCheckedForItsChannelItsTypesAndItsOperation()
		{
			const string hot = "{ value1: x, op: gte, value2: 9, persistence: 3 }";
			Harness.Fails("BuildModel", "alarm hot's condition 1 compares two values; one of the two is a channel, a field of a1", Alarms(hot, "{ value1: 1, op: lt, value2: 2, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1 reads 'y', which is not a field of a1 (did you mean 'x'?)", Alarms(hot, "{ value1: y, op: lt, value2: 2, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1 compares a bool by 'gt'; a bool or an enum compares only by eq or ne", Alarms(hot, "{ value1: cmd.go, op: gt, value2: true, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1 compares 'x', a u8, with 'cmd.go', a bool; two channels compare when they are of one type", Alarms(hot, "{ value1: x, op: eq, value2: cmd.go, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1: 300 does not fit a u8", Alarms(hot, "{ value1: x, op: lt, value2: 300, persistence: 1 }"));
			Harness.Fails("EvalExpressions", "'above' is not an operation; a condition compares by gt, gte, lt, lte, eq, ne", Alarms("op: gte", "op: above"));
			Harness.Fails("EvalExpressions", "alarm hot's persistence is 0; it is the cycles its condition holds before it counts, 1 or more", Alarms("persistence: 3", "persistence: 0"));
			Harness.Fails("FindDeps", "alarm hot has no conditions; it takes when_all, every one holding, or when_1, any one holding", Alarms("    when_all:\n      - " + hot + "\n", ""));
			Harness.Fails("FindDeps", "an alarm's condition compares value1 with value2, each a channel or a value; it has no value2", Alarms(hot, "{ value1: x, op: gte, persistence: 1 }"));
			Harness.Fails("FindDeps", "an alarm's condition needs 'persistence'", Alarms(hot, "{ value1: x, op: gte, value2: 9 }"));
		}

		[TestMethod]
		public void AnAlarmBlockCountsPersistenceAndObeysInhibitWhereItRuns()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean(Alarms());
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, true);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/a1/a_alarms.h"
					#include <cstdio>

					int main()
					{
						bool hot_inhibit = false;
						bool either_inhibit = false;
						bool go = false;
						uint8_t x = 0;
						uint8_t nine = 9;
						const uint8_t two_hundred = 200;
						const bool yes = true;
						bool hot = false;
						bool either = false;
						bool hot_alarmed = false;
						bool either_alarmed = false;
						uint32_t count = 0;
						uint8_t nine_start = 0;
						bool yes_start = false;
						uint8_t two_hundred_start = 0;
						const v::a1::a_alarms::Inputs in = { { hot_inhibit, { x, nine } }, { either_inhibit, { go, yes }, { two_hundred, x } } };
						const v::a1::a_alarms::Outputs out = { { hot, either }, { hot_alarmed, either_alarmed }, { { count } }, { { nine_start }, { yes_start, two_hundred_start } } };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};

						check(v::a1::a_alarms::Init(in, out) && nine_start == 9 && yes_start && two_hundred_start == 200, "Init gives each constant's element its value");
						v::a1::a_alarms::Run(in, out);
						check(!hot && !either && count == 0, "nothing holds at first");
						x = 9;
						v::a1::a_alarms::Run(in, out);
						v::a1::a_alarms::Run(in, out);
						check(!hot && !hot_alarmed && count == 2, "a condition true for two cycles of a persistence of three is not yet active");
						v::a1::a_alarms::Run(in, out);
						check(hot && hot_alarmed && count == 3, "and is on the third, which latches its alarmed flag");
						v::a1::a_alarms::Run(in, out);
						check(hot && count == 3, "its count stops at its persistence");
						hot_inhibit = true;
						v::a1::a_alarms::Run(in, out);
						check(!hot && hot_alarmed, "an inhibited alarm is false while its conditions hold, its alarmed flag still latched");
						hot_alarmed = false;
						v::a1::a_alarms::Run(in, out);
						check(!hot && !hot_alarmed, "an operator's reset of the flag holds while the alarm is not active");
						hot_inhibit = false;
						v::a1::a_alarms::Run(in, out);
						check(hot && hot_alarmed, "and true again once the inhibit is lifted, latching again");
						hot_alarmed = false;
						v::a1::a_alarms::Run(in, out);
						check(hot_alarmed, "a reset while the alarm is active does not hold");
						x = 8;
						v::a1::a_alarms::Run(in, out);
						check(!hot && hot_alarmed && count == 0, "a cycle of the condition false starts the count again, and the flag stays latched");

						go = true;
						v::a1::a_alarms::Run(in, out);
						check(either, "when_1 holds on its first condition alone");
						either_inhibit = true;
						v::a1::a_alarms::Run(in, out);
						check(!either, "and is inhibited like any alarm");
						either_inhibit = false;
						go = false;
						x = 201;
						v::a1::a_alarms::Run(in, out);
						check(either, "when_1 holds on its second condition alone, a value compared with a channel");
						x = 200;
						v::a1::a_alarms::Run(in, out);
						check(!either, "and on neither it is false");

						x = 5;
						hot_alarmed = false;
						for (int i = 0; i < 3; i++)
							v::a1::a_alarms::Run(in, out);
						check(!hot, "a value under the element's does not raise the alarm");
						nine = 4;
						for (int i = 0; i < 3; i++)
							v::a1::a_alarms::Run(in, out);
						check(hot, "and does once the operator's value replaces the element's");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -I \"{folder}\" main.cpp \"{Path.Combine("v", "a1", "a_alarms.cpp")}\" -o alarms", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "alarms"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void OutputArtifactsWritesEachNodesStateItsBlocksAndItsDataGraph()
		{
			Result result = Harness.Clean();
			string state = result.Files["v/a1/node_state.txt"];
			StringAssert.StartsWith(state, Phases.Emit.Banner + "\n");
			StringAssert.Matches(state, new System.Text.RegularExpressions.Regex(@"\nx_ctrl +u8\nx_override +bool\nx_operator +u8\nx +u8\n"));

			string blocks = result.Files["v/a1/node_blocks.txt"];
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nW: block W\n\tinputs\n\tstate\n\toutputs\n\t\tx_ctrl +u8 +x\n"));
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nx_mux: block Mux\n\tinputs\n\t\tx_ctrl +u8 +Value1\n\t\tx_operator +u8 +Value2\n\t\tx_override +bool +Select\n\tstate\n\toutputs\n\t\tx +u8 +Value\n"));
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nCommands: commands\n\tinputs\n\tstate\n\t\trx\.commands\.valid +u32 +Receipt\.valid\n"));
			StringAssert.Contains(blocks, "\nTx_b1_a_to_b: share_tx a_to_b to b1\n\tinputs\n");

			string graph = result.Files["v/a1/node_graph.dot"];
			StringAssert.Contains(graph, "digraph a1\n{\n\trankdir=LR;\n\tnode [shape=box];\n\tCycle;\n\tCycleTime_mux [shape=ellipse];\n");
			StringAssert.Contains(graph, "\tW -> x_mux [label=\"x_ctrl\"];\n");
			StringAssert.Contains(graph, "\tx_mux -> Tx_b1_a_to_b [label=\"x\"];\n");
			StringAssert.Contains(graph, "\tCommands -> CycleTime_mux [label=\"CycleTime_operator\\nCycleTime_override\", style=dashed];\n");
			StringAssert.Contains(graph, "\tfrom_operator -> Commands [label=\"cmd_a\"];\n");
			StringAssert.Contains(graph, "\tTx_b1_a_to_b -> to_b1 [label=\"a_to_b\"];\n");
			StringAssert.Contains(graph, "\tTx_a_tm -> to_tm [label=\"a_tm\"];\n");
			StringAssert.Contains(result.Files["v/b1/node_graph.dot"], "\tfrom_a1 -> Rx_a1_a_to_b [label=\"a_to_b\"];\n");
		}

		[TestMethod]
		public void ThePipelineStopsAfterThePhaseThatFoundErrorsAndReportsThemAll()
		{
			Result result = Harness.Run((Definition, "name: W\noutputs:\n  - { name: x, type: pair }\n  - { name: y, type: trio }\n"));
			Assert.AreEqual("EvalExpressions", result.Failed);
			Assert.AreEqual(2, result.Problems.Count);
			Assert.IsNull(result.Files);
		}
	}
}
