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
			Assert.IsTrue(result.Files.ContainsKey("v/model/a1/a1.h") && result.Files.ContainsKey("v/model/a1/a1.cpp") && result.Files.ContainsKey("v/model/blocks/W_block.h"));
		}

		[TestMethod]
		public void FindDepsStartsAtAnyFileOfAModelWhoseFolderIsTheOneHoldingItsManifest()
		{
			Result result = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1");
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			Assert.AreEqual("v/model/share/a_to_b_share.h", result.Alone);
			CollectionAssert.AreEqual(new[] { "v/model/share/a_to_b_share.h" }, result.Files.Keys.ToArray());
			Assert.AreEqual(0, result.Vehicle.Nodes.Count);
			Assert.AreEqual(Harness.Clean().Files["v/model/share/a_to_b_share.h"], result.Files["v/model/share/a_to_b_share.h"]);

			Result none = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1", ("v_manifest.yaml", null));
			Assert.AreEqual("CreateBlocks", none.Failed);
			StringAssert.Contains(string.Join("\n", none.Problems), "a_to_b is to ride 'a1_to_b1', which the services files it imports do not declare");

			Result other = Harness.Alone("share/notes.yaml", ("share/notes.yaml", "x: 1\n"));
			Assert.AreEqual("FindDeps", other.Failed);
			StringAssert.Contains(string.Join("\n", other.Problems), "'notes.yaml' is not a model's file");
		}

		[TestMethod]
		public void AFileAloneReadsOnlyWhatItReachesSoAnotherFilesMistakeIsNotItsOwn()
		{
			(string, string) broken = (Node, "name: a\ncycle: { period: soon }\ncommands: a_commands\n");
			Harness.Fails("EvalExpressions", "a's period", broken);
			Result result = Harness.Rides("share/a_to_b_share.yaml", "a1_to_b1", broken);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
		}

		[TestMethod]
		public void AConstantsFileRendersEachNumberAsAnInt64OrADoubleAndEachFlagAsABool()
		{
			Result result = Harness.Alone("const/k_const.yaml", ("const/k_const.yaml", "constants:\n  Period: 10_000_000\n  Twice: Period * 2\n  Gain: 2.5\n  Half: Period / 4_000_000\n  On: true\n  Most: 18446744073709551615\n  Low: -3\n"));
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			Assert.AreEqual("v/model/const/k_const.h", result.Alone);
			StringAssert.Contains(result.Files[result.Alone], "namespace v::k\n{\n\tinline constexpr int64_t Period = 10000000LL;\n\tinline constexpr int64_t Twice = 20000000LL;\n\tinline constexpr double Gain = 2.5;\n\tinline constexpr double Half = 2.5;\n\tinline constexpr bool On = true;\n\tinline constexpr uint64_t Most = 18446744073709551615ULL;\n\tinline constexpr int64_t Low = -3LL;\n}\n");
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
			Assert.AreEqual("v/model/type/u_type.h", types.Alone);
			StringAssert.Contains(types.Files[types.Alone], "#include \"v/model/enum/Mode_enum.h\"\n#include \"v/model/type/base_type.h\"\n#include <cstdint>\n\nnamespace v\n{\n\tusing height = meters;\n\tusing mode = Mode_t;\n\tusing count = uint16_t;\n}\n");

			Result mode = Harness.Alone("enum/Mode_enum.yaml", files);
			Assert.AreEqual("v/model/enum/Mode_enum.h", mode.Alone);
			StringAssert.Contains(mode.Files[mode.Alone], "namespace v\n{\n\tenum class Mode_t : uint32_t\n\t{\n\t\tIdle,\n\t\tBusy,\n\t\tlast_Mode\n\t};\n");
		}

		[TestMethod]
		public void AnEnumEndsInAValuePastItsMembersAndHasAnIsValidAndAToStr()
		{
			const string file = "enum/Mode_enum.yaml";
			Result mode = Harness.Alone(file, (file, "name: Mode\nmembers:\n  - Idle\n  - Busy\n"));
			Assert.AreEqual(0, mode.Problems.Count, string.Join("\n", mode.Problems));
			string text = mode.Files[mode.Alone];
			StringAssert.Contains(text, "#include <cstdint>\n#include <string_view>\n");
			StringAssert.Contains(text, "\tenum class Mode_t : uint32_t\n\t{\n\t\tIdle,\n\t\tBusy,\n\t\tlast_Mode\n\t};\n\n"
				+ "\tinline constexpr bool is_valid(const Mode_t value)\n\t{\n\t\treturn static_cast<uint32_t>(value) < static_cast<uint32_t>(Mode_t::last_Mode);\n\t}\n\n"
				+ "\tinline constexpr std::string_view to_str(const Mode_t value)\n\t{\n\t\tswitch (value)\n\t\t{\n\t\t\tcase Mode_t::Idle:\n\t\t\t\treturn \"Idle\";\n"
				+ "\t\t\tcase Mode_t::Busy:\n\t\t\t\treturn \"Busy\";\n\t\t\tdefault:\n\t\t\t\treturn \"\";\n\t\t}\n\t}\n");

			(string, string) Named(string enumName, string members) => (file, $"name: {enumName}\nmembers:\n{members}");
			Result last = Harness.Alone(file, Named("Mode", "  - Idle\n  - last_Mode\n"));
			Assert.AreEqual("GatherTypes", last.Failed);
			StringAssert.Contains(string.Join("\n", last.Problems), "enum 'Mode' lists 'last_Mode', the name ctrlgen gives the value past its last member; name it apart");
			Result function = Harness.Alone("enum/to_str_enum.yaml", ("enum/to_str_enum.yaml", "name: to_str\nmembers:\n  - Idle\n"));
			Assert.AreEqual(0, function.Problems.Count, string.Join("\n", function.Problems));
			StringAssert.Contains(function.Files[function.Alone], "\tenum class to_str_t : uint32_t\n");
			StringAssert.Contains(function.Files[function.Alone], "\tinline constexpr std::string_view to_str(const to_str_t value)\n");
			Result typedef = Harness.Alone("type/t_type.yaml", ("type/t_type.yaml", "types:\n  is_valid: u8\n"));
			Assert.AreEqual("GatherTypes", typedef.Failed);
			StringAssert.Contains(string.Join("\n", typedef.Problems), "typedef 'is_valid' takes the name of is_valid, a function ctrlgen gives every enum, and the generated code declares both in the one namespace");

			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(mode.Files, folder, mode.Folder);
				File.WriteAllText(Path.Combine(folder, "check.cpp"), """
					#include "v/model/enum/Mode_enum.h"

					static_assert(v::is_valid(v::Mode_t::Idle) && v::is_valid(v::Mode_t::Busy));
					static_assert(!v::is_valid(v::Mode_t::last_Mode) && !v::is_valid(static_cast<v::Mode_t>(7)));
					static_assert(v::to_str(v::Mode_t::Idle) == "Idle" && v::to_str(v::Mode_t::Busy) == "Busy");
					static_assert(v::to_str(v::Mode_t::last_Mode).empty() && v::to_str(static_cast<v::Mode_t>(7)).empty());
					""");
				(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only -I \"{folder}\" check.cpp", folder);
				Assert.AreEqual(0, exit, output);
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void AFileOfOneNodesOwnRendersUnderThatNodesFolderAndNamespace()
		{
			string text = Harness.Base.First(i => i.Path == Telemetry).Text;
			Result result = Harness.Clean((Telemetry, null), ("nodes/a/telem/a_tm_telem.yaml", text));
			Assert.IsFalse(result.Files.ContainsKey("v/model/telem/a_tm_telem.h"));
			StringAssert.Contains(result.Files["v/model/nodes/a/telem/a_tm_telem.h"], "namespace v::a_tm\n{\n\tstruct Frame\n");
			StringAssert.Contains(result.Files["v/model/nodes/a/telem/a_tm_telem.h"], "\n\tusing Tx = Control::Telemetry<Frame>;\n}\n");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "#include \"v/model/nodes/a/telem/a_tm_telem.h\"");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "a_tm::Tx::Run(views.Tx_a_tm_in, views.Tx_a_tm_out);");
		}

		[TestMethod]
		public void ATelemetryAloneSendsOnTheServiceItNamesAndTakesNoParamsSinceThePlatformGivesItsNodesId()
		{
			Result result = Harness.Alone(Telemetry);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			string text = result.Files["v/model/telem/a_tm_telem.h"];
			StringAssert.Contains(text, "#include \"v/model/svc/s_svc.h\"");
			StringAssert.Contains(text, "#include \"ctrl_rt/Telemetry.h\"\n");
			StringAssert.Contains(text, "\t\tstatic constexpr Net::endpoint_t SERVICE = tm;\n");
			StringAssert.Contains(text, "\n\tusing Tx = Control::Telemetry<Frame>;\n}\n");
			StringAssert.Contains(Harness.Clean().Files["v/model/a1/a1.cpp"], "a_tm::Tx::Init(views.Tx_a_tm_in, views.Tx_a_tm_out)");
		}

		[TestMethod]
		public void AShareAloneIsOnePacketWhicheverKindOfServiceItIsToldItRidesAndNamesTheRuntimesSenderAndReceiverForIt()
		{
			const string file = "share/a_to_b_share.yaml";
			(string, string) services = ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_c1, local: true }\n");

			Result socket = Harness.Rides(file, "a1_to_b1", services);
			Assert.AreEqual(0, socket.Problems.Count, string.Join("\n", socket.Problems));
			string text = socket.Files["v/model/share/a_to_b_share.h"];
			StringAssert.Contains(text, "#include \"ctrl_rt/Frame.h\"\n#include \"ctrl_rt/Share.h\"\n#include \"ctrl_rt/Time.h\"\n");
			StringAssert.Contains(text, "namespace v::a_to_b\n{\n\tstruct Frame\n\t{\n");
			StringAssert.Contains(text, "\n\tusing Tx = Control::Share<Frame, Control::Socket>::Tx;\n\tusing Rx = Control::Share<Frame, Control::Socket>::Rx;\n}\n");
			StringAssert.Contains(text, "\t\tstatic constexpr Control::nano_t PHASE = 0;\n\t\tstatic constexpr size_t RX_SIZE = 65;\n");
			StringAssert.Contains(text, "\t\t\tbool& rx_connected;\n\t\t\tuint32_t& rx_count;\n\t\t\tuint32_t& rx_rejected;\n\t\t\tint64_t& rx_stamp;\n\t\t\tint64_t& rx_time;\n\t\t\tuint8_t& x;\n\t\t};\n");
			Assert.IsFalse(text.Contains("Control::Memory") || text.Contains("Control::Shared") || text.Contains("RX_FRAMES") || text.Contains("struct Tx") || text.Contains("struct Rx"), text);

			Result memory = Harness.Rides(file, "a1_to_c1", services);
			Assert.AreEqual(0, memory.Problems.Count, string.Join("\n", memory.Problems));
			string shared = memory.Files["v/model/share/a_to_b_share.h"];
			StringAssert.Contains(shared, "\n\tusing Tx = Control::Share<Frame, Control::Memory>::Tx;\n\tusing Rx = Control::Share<Frame, Control::Memory>::Rx;\n}\n");
			Assert.AreEqual(text.Replace("\t\tstatic constexpr size_t RX_SIZE = 65;\n", "").Replace("Control::Socket>", "Control::Memory>"), shared, "a share's header is the same packet and the same receiver's counts whichever kind of service carries it, but for the size a socket's receiver reads");
		}

		[TestMethod]
		public void AShareAloneToldItsSideRendersThatEndsHalfOfThePacketInAFileNamedForItWhichTheRuntimesEndTakes()
		{
			const string file = "share/a_to_b_share.yaml";
			(string, string) gated = (file, Harness.Replace(file, "period: 10_000_000\n", "period: 10_000_000\ngates:\n  - enabled\n"));
			(string, string) services = ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_c1, local: true }\n");
			static string Part(string header, string name)
			{
				int start = header.IndexOf($"\t\tstruct {name}\n", StringComparison.Ordinal);
				Assert.IsTrue(start >= 0, $"no {name} in\n{header}");
				return header[start..header.IndexOf("\n\t\t};\n", start, StringComparison.Ordinal)];
			}

			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-sides-" + Guid.NewGuid().ToString("N"));
			try
			{
				foreach (string service in (string[])["a1_to_b1", "a1_to_c1"])
				{
					bool socket = service == "a1_to_b1";
					Result both = Harness.Rides(file, service, gated, services);
					Result tx = Harness.Rides(file, service, Side.Tx, gated, services);
					Result rx = Harness.Rides(file, service, Side.Rx, gated, services);
					Assert.AreEqual(0, both.Problems.Count + tx.Problems.Count + rx.Problems.Count, string.Join("\n", [.. both.Problems, .. tx.Problems, .. rx.Problems]));
					Assert.AreEqual("v/model/share/a_to_b_share.h", both.Alone);
					Assert.AreEqual("v/model/share/a_to_b_share_tx.h", tx.Alone);
					Assert.AreEqual("v/model/share/a_to_b_share_rx.h", rx.Alone);
					string whole = both.Files[both.Alone];
					string sender = tx.Files[tx.Alone];
					string receiver = rx.Files[rx.Alone];
					Assert.AreEqual(Part(whole, "Inputs"), Part(sender, "Inputs"), $"{service}: the sender's fields are the whole share's");
					Assert.AreEqual(Part(whole, "Outputs"), Part(receiver, "Outputs"), $"{service}: the receiver's fields are the whole share's");
					string link = $"Control::Share<Frame, Control::{(socket ? "Socket" : "Memory")}>";
					StringAssert.Contains(sender, $"\n\tusing Tx = {link}::Tx;\n}}\n");
					StringAssert.Contains(receiver, $"\n\tusing Rx = {link}::Rx;\n}}\n");
					StringAssert.Contains(sender, "\t\tstatic bool Gate(const Inputs& in)\n");
					StringAssert.Contains(sender, "\t\tstatic void Pack(uint8_t* const payload, const Inputs& in)\n");
					Assert.IsFalse(sender.Contains("struct Outputs") || sender.Contains("Unpack") || sender.Contains("RX_") || sender.Contains("using Rx"), sender);
					StringAssert.Contains(receiver, "\t\tstatic void Unpack(const uint8_t* const payload, const Outputs& out)\n");
					Assert.IsFalse(receiver.Contains("struct Inputs") || receiver.Contains("Pack(") || receiver.Contains("Gate") || receiver.Contains("using Tx"), receiver);
					Assert.AreEqual(socket, receiver.Contains("\t\tstatic constexpr size_t RX_SIZE = 65;\n"));
					Assert.AreEqual(whole.Contains("RX_SIZE"), receiver.Contains("RX_SIZE"));
					Phases.Emit.Save(tx.Files, Path.Combine(folder, service), null);
					Phases.Emit.Save(rx.Files, Path.Combine(folder, service), null);
				}

				if (!Harness.Has("g++"))
					Assert.Inconclusive("no g++");
				const string preamble = """
					#ifdef MEMORY
					inline constexpr char SERVICE[] = "v.a1_to_c1";
					#else
					constexpr Net::endpoint_t SERVICE = { Net::ipv4_addr_t(239, 1, 1, 3), 5003 };
					#endif
					namespace Link = v::a_to_b;

					""";
				File.WriteAllText(Path.Combine(folder, "tx.cpp"), "#include \"v/model/share/a_to_b_share_tx.h\"\n" + preamble + """
					bool Send(const Link::Tx::Inputs& in, const Link::Tx::Outputs& out)
					{
						constexpr Link::Tx::Params param = { SERVICE };
						Link::Tx::Run<param>(in, out);
						return Link::Tx::Init<param>(in, out);
					}
					""");
				File.WriteAllText(Path.Combine(folder, "rx.cpp"), "#include \"v/model/share/a_to_b_share_rx.h\"\n" + preamble + """
					bool Take(const Link::Rx::Inputs& in, const Link::Rx::Outputs& out)
					{
						constexpr Link::Rx::Params param = { SERVICE };
						Link::Rx::Run<param>(in, out);
						return Link::Rx::Init<param>(in, out);
					}
					""");
				foreach ((string service, string define) kind in new[] { ("a1_to_b1", ""), ("a1_to_c1", "-DMEMORY") })
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -c {kind.define} {Harness.Includes} -I \"{Path.Combine(folder, kind.service)}\" tx.cpp rx.cpp", folder);
					Assert.AreEqual(0, exit, $"{kind.service}: {output}");
				}
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}

			Result other = Harness.Rides(Telemetry, null, Side.Tx);
			Assert.AreEqual("FindDeps", other.Failed);
			StringAssert.Contains(string.Join("\n", other.Problems), "--side names the end of a share file it renders alone, and this is not a share");
			Assert.AreEqual("FindDeps", Harness.Rides("v_manifest.yaml", null, Side.Rx).Failed);
			Result unserved = Harness.Rides(file, null, Side.Rx);
			Assert.AreEqual("FindDeps", unserved.Failed);
			StringAssert.Contains(string.Join("\n", unserved.Problems), "name one with --service");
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

			Result small = Harness.Rides(file, "a1_to_b1", ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5003 }", "port: 5003, max: 64 }")));
			Assert.AreEqual("CreateBlocks", small.Failed);
			StringAssert.Contains(string.Join("\n", small.Problems), "past the 64 bytes its service carries");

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
				(Node, Harness.Replace(Node, "  - { node: b1, share: a_to_b }\n", "  - { node: b1, share: a_to_b }\n  - { node: b2, share: a_to_b }\n")),
				("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, local: true }\n"));
		}

		[TestMethod]
		public void CreateBlocksChecksAShareAgainstEachServiceThatCarriesIt()
		{
			(string, string)[] second =
			[
				("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n  - node: b\n    name: b1\n  - node: b\n    name: b2\n"),
				(Node, Harness.Replace(Node, "  - { node: b1, share: a_to_b }\n", "  - { node: b1, share: a_to_b }\n  - { node: b2, share: a_to_b }\n"))
			];
			Harness.Clean([.. second, ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, address: 239.1.1.4, port: 5004 }\n")]);
			Harness.Fails("CreateBlocks", "a_to_b's device 'x' alone makes a 65-byte frame, past the 64 bytes its service carries",
				[.. second, ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_b2, address: 239.1.1.4, port: 5004, max: 64 }\n")]);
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
			Assert.IsTrue(result.Files["v/model/a1/a1.cpp"].Contains("W::Params{ 2.5f }"));
		}

		[TestMethod]
		public void ParseConfigRefusesAStructImportSinceTheModelHasNoStructs()
		{
			Harness.Fails("FindDeps", "'pair_struct' is no file to import", (Definition, "name: W\nimports:\n  - pair_struct\noutputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void ParseConfigRefusesABlockThatDoesTwoThings()
		{
			Harness.Fails("FindDeps", "a dispatch's block does one thing, so a machine block names machine alone, not with block", (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m\n    block: W\n")));
		}

		[TestMethod]
		public void ParseConfigRefusesATelemetryInATaskSinceItsNodeSendsIt()
		{
			(string, string) node = (Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", "cycle: { period: 10_000_000 }\ntasks:\n  - t\n"));
			Harness.Fails("FindDeps", "t_task.yaml:3: error: a task sends no telemetry; its node does", node, ("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ntelemetry:\n  - a_tm\n"));
			Harness.Fails("FindDeps", "t_task.yaml:4: error: a task sends no telemetry; its node does", node, ("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ndispatch:\n  - telemetry: a_tm\n"));
		}

		[TestMethod]
		public void ParseConfigTakesANodesOneCommandSetAsAKeyOfItsFileNotAsABlockOfADispatch()
		{
			Harness.Fails("FindDeps", "a_node.yaml:1: error: a node needs 'commands', as commands: a_commands; every node takes exactly one command set", (Node, Harness.Replace(Node, "commands: a_commands\n", "")));
			Harness.Fails("FindDeps", "a_node.yaml:3: error: expected the name of the one command set it takes", (Node, Harness.Replace(Node, "commands: a_commands\n", "commands: [a_commands, b_commands]\n")));
			Harness.Fails("FindDeps", "a_node.yaml:3: error: 'nope' is not the name of commands; one ends in _commands and is its file's name", (Node, Harness.Replace(Node, "commands: a_commands\n", "commands: nope\n")));
			Harness.Fails("FindDeps", "a_node.yaml:5: error: 'commands' is no block of a dispatch; the one command set a node takes is a key of its file beside its dispatch, as commands: a_commands",
				(Node, Harness.Replace(Node, "dispatch:\n", "dispatch:\n  - commands: a_commands\n")));
			Harness.Fails("FindDeps", "'commands' is no block of a dispatch; the one command set a node takes is a key of its file beside its dispatch, as commands: a_commands",
				("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "    name: a1\n", "    name: a1\n    dispatch:\n      - commands: a_commands\n")));
			Harness.Fails("FindDeps", "'commands' is not one of a manifest's node's properties", ("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "    name: a1\n", "    name: a1\n    commands: a_commands\n")));
		}

		[TestMethod]
		public void ParseConfigRefusesCommandsInATaskSinceItsNodeTakesThem()
		{
			(string, string) node = (Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", "cycle: { period: 10_000_000 }\ntasks:\n  - t\n"));
			Harness.Fails("FindDeps", "t_task.yaml:3: error: a task takes no commands; its node does", node, ("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ncommands: a_commands\n"));
			Harness.Fails("FindDeps", "t_task.yaml:4: error: a task takes no commands; its node does", node, ("nodes/a/task/t_task.yaml", "name: t\nperiod: 1_000_000\ndispatch:\n  - commands: a_commands\n"));
		}

		[TestMethod]
		public void ParseConfigHasNoIsolatedSinceACyclesSpinSaysIt()
		{
			Harness.Fails("FindDeps", "'isolated' is not one of a node's properties", (Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", "cycle: { period: 10_000_000 }\nisolated: true\n")));
		}

		[TestMethod]
		public void ANodeTakesItsPeriodFromAConstantItImportsAsAnyOtherValue()
		{
			(string, string) half = ("blocks/W_block.yaml", "name: W\nparams:\n  - { name: Half, type: i64 }\noutputs:\n  - { name: x, type: u8 }\n");
			(string, string) own = ("nodes/a/imports/a_const.yaml", "constants:\n  Period: 10_000_000\n");
			string node = Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", "imports:\n  - a_const\ncycle: { period: Period }\n").Replace("  - block: W\n", "  - block: W\n    bind:\n      Half: Period / 2\n");
			Result result = Harness.Clean(half, own, (Node, node));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "W::Params{ 5000000LL }");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "inline constexpr Control::nano_t PERIOD = 10000000;");
			StringAssert.Contains(result.Files["v/model/nodes/a/imports/a_const.h"], "namespace v::a\n{\n\tinline constexpr int64_t Period = 10000000LL;\n}\n");
			Harness.Fails("EvalExpressions", "param 'Half': '(period / 2)': 'period' names no constant", half, (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    bind:\n      Half: period / 2\n")));
		}

		[TestMethod]
		public void ParseConfigReadsANodesCycleAsItsPeriodAndWhetherItSpinsOrSleeps()
		{
			(string, string) Cycle(string written) => (Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", written));
			Result result = Harness.Clean(
				("nodes/b/b_node.yaml", "name: b\ncycle:\n  period: 20_000_000\n  spin: true\ncommands: b_commands\nshare_rx:\n  - { node: a1, share: a_to_b }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 20_000_000\ndevices:\n  - { name: x, type: u8 }\n"));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "Cycle::Params{ 10000000LL, false }");
			StringAssert.Contains(result.Files["v/model/b1/b1.cpp"], "Cycle::Params{ 20000000LL, true }");
			StringAssert.Contains(Harness.Clean(Cycle("cycle: { period: 10_000_000, spin: false }\n")).Files["v/model/a1/a1.cpp"], "Cycle::Params{ 10000000LL, false }");
			Result one = Harness.Clean(("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a1\n    overrides:\n      Cycle:\n        Spin: true\n  - node: b\n    name: b1\n"));
			StringAssert.Contains(one.Files["v/model/a1/a1.cpp"], "Cycle::Params{ 10000000LL, true }");
			StringAssert.Contains(one.Files["v/model/b1/b1.cpp"], "Cycle::Params{ 10000000LL, false }");
			Harness.Fails("FindDeps", "a_node.yaml:2: error: a node's period goes under its cycle, as cycle: { period: 10_000_000 }", Cycle("period: 10_000_000\n"));
			Harness.Fails("FindDeps", "a_node.yaml:1: error: a node needs 'cycle'", Cycle(""));
			Harness.Fails("FindDeps", "a_node.yaml:2: error: a node's cycle is a mapping of named properties: period, spin", Cycle("cycle: 10_000_000\n"));
			Harness.Fails("FindDeps", "a_node.yaml:3: error: a node's cycle needs 'period'", Cycle("cycle:\n  spin: true\n"));
			Harness.Fails("FindDeps", "a_node.yaml:3: error: 'Spin' is not one of a node's cycle's properties: period, spin", Cycle("cycle:\n  Spin: true\n  period: 10_000_000\n"));
			Harness.Fails("FindDeps", "a_node.yaml:2: error: expected true to spin until each cycle starts, or false to sleep", Cycle("cycle: { period: 10_000_000, spin: [true] }\n"));
			Harness.Fails("CreateNodes", "a_node.yaml:2: error: a's spin is true or false, not 'yes'", Cycle("cycle: { period: 10_000_000, spin: yes }\n"));
		}

		[TestMethod]
		public void FindDepsListsWhereAMissingFileWouldBe()
		{
			Harness.Fails("FindDeps", "block 'Q' would be", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: Q\n")));
		}

		[TestMethod]
		public void AConstantIsSeenOnlyByTheFilesThatImportItSoEachNodeMayHaveItsOwn()
		{
			string Importing(string path, string imports) => Harness.Replace(path, "cycle: { period: 10_000_000 }\n", $"imports:\n{imports}cycle: {{ period: Period }}\n");
			(string, string)[] each =
			[
				("nodes/a/imports/a_const.yaml", "constants:\n  Period: 10_000_000\n"), ("nodes/b/imports/b_const.yaml", "constants:\n  Period: 5_000_000\n"),
				(Node, Importing(Node, "  - a_const\n")), ("nodes/b/b_node.yaml", Importing("nodes/b/b_node.yaml", "  - b_const\n"))
			];
			Result result = Harness.Clean(each);
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "PERIOD = 10000000;");
			StringAssert.Contains(result.Files["v/model/b1/b1.h"], "PERIOD = 5000000;");
			StringAssert.Contains(result.Files["v/model/nodes/a/imports/a_const.h"], "namespace v::a\n");
			StringAssert.Contains(result.Files["v/model/nodes/b/imports/b_const.h"], "namespace v::b\n");

			Harness.Fails("EvalExpressions", "a's period: constant 'Period' is declared in", [.. each, (Node, Importing(Node, "  - s_svc\n"))]);
			Harness.Fails("EvalExpressions", "which this file does not import; add b_const to its imports", [.. each, (Node, Importing(Node, "  - s_svc\n"))]);
			Harness.Fails("FindDeps", "import 'b_const' would be", [.. each, (Node, Importing(Node, "  - b_const\n"))]);
			Harness.Fails("EvalExpressions", "and this file imports both; a name it uses is declared once among its imports",
				[.. each, ("imports/k_const.yaml", "constants:\n  Period: 5\n"), (Node, Importing(Node, "  - a_const\n  - k_const\n"))]);
			Harness.Clean([.. each, ("imports/k_const.yaml", "constants:\n  Period: 5\n"), ("nodes/b/b_node.yaml", Importing("nodes/b/b_node.yaml", "  - b_const\n  - s_svc\n"))]);
		}

		[TestMethod]
		public void CreateNodesRefusesAPhysicalNodeThatIsNoMemberOfTheNodeIdEnum()
		{
			Harness.Fails("CreateNodes", "physical node 'a_long_name' is no member of enum node_id", ("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: a\n    name: a_long_name\n  - node: b\n    name: b1\n"));
			Harness.Fails("CreateNodes", "physical node 'a1' is no member of enum node_id (did you mean 'a11'?)", ("imports/node_id_enum.yaml", "name: node_id\nmembers:\n  - a11\n  - b1\n"));
		}

		[TestMethod]
		public void FindDepsRefusesAManifestWhoseModelHasNoNodeIdEnum()
		{
			Harness.Fails("FindDeps", "and there is none; a node's id, which its frames carry, is the place of its name among that enum's members", ("imports/node_id_enum.yaml", null));
		}

		[TestMethod]
		public void ANodesIdIsThePlaceOfItsNameInTheNodeIdEnumWhichTheGeneratedCodeNeverWritesSinceEachSenderTakesItFromThePlatformAtInit()
		{
			Result result = Harness.Clean([.. Task("t"), ("imports/node_id_enum.yaml", "name: node_id\nmembers:\n  - spare\n  - b1\n  - a1\n")]);
			Assert.AreEqual(Phases.Emit.Banner + "\n0 spare\n1 b1\n2 a1\n", result.Files["v/model/node_ids.txt"]);
			foreach (string file in new[] { "v/model/a1/a1.h", "v/model/a1/a1.cpp", "v/model/a1/t/t.h", "v/model/a1/t/t.cpp", "v/model/b1/b1.h", "v/model/b1/b1.cpp" })
				Assert.IsFalse(result.Files[file].Contains("NODE_ID") || result.Files[file].Contains("node_id_t") || result.Files[file].Contains("node_id_enum") || result.Files[file].Contains("GetNodeId"), $"{file} names a node's id");
			string header = result.Files["v/model/a1/a1.h"];
			foreach (string field in new[] { "a_tm.node_id", "b1.a_to_b.node_id", "commands.node_id" })
				StringAssert.Matches(header, new System.Text.RegularExpressions.Regex($@"\n\t \* {System.Text.RegularExpressions.Regex.Escape(field)} +u16\n"), $"a1 keeps {field}, the id its sender takes at Init");
			string source = result.Files["v/model/a1/a1.cpp"];
			StringAssert.Contains(source, "\t\t.Tx_b1_a_to_b_out{ state.b1.a_to_b.node_id },\n");
			StringAssert.Contains(source, "\t\t.Tx_a_tm_out{ state.a_tm.node_id }");
			StringAssert.Contains(source, "state.commands.node_id, state.commands.rx_invalid");
			Assert.IsFalse(result.Files["v/model/b1/b1.h"].Contains("a_to_b.node_id"), "a share's receiver keeps no id, taking its share's frames from whichever node");
			StringAssert.Contains(result.Files["v/model/b1/b1.cpp"], "a_to_b::Rx::Params{ a1_to_b1 }");
			StringAssert.Contains(source, "a_to_b::Tx::Params{ a1_to_b1 }");
			StringAssert.Contains(source, "a_commands::Params{ 5 }");
			string commands = result.Files["v/model/a1/a_commands.h"];
			StringAssert.Contains(commands, "\tinline bool Init(const Inputs&, const Outputs& out)\n\t{\n\t\tout.node_id = Platform::GetNodeId();\n\t\tRET_IF_NOT(");
			StringAssert.Contains(commands, "\t\t\tif (command.node != out.node_id)\n\t\t\t\tcontinue;\n");
			StringAssert.Contains(result.Files["v/model/telem/a_tm_telem.h"], "\t\tstruct Outputs\n\t\t{\n\t\t\tuint16_t& node_id;\n\t\t};\n");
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
		public void CreateBlocksSplitsATelemetryPastItsServicesMostBytesIntoTelemetriesOfTheirOwn()
		{
			string devices = string.Concat(Enumerable.Range(0, 20).Select(i => $"  - {{ name: f{i}, type: \"u64[1]\" }}\n"));
			(string, string)[] big =
			[
				("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5001 }", "port: 5001, max: 100 }")),
				(Definition, "name: W\noutputs:\n" + devices + "  - { name: x, type: \"u8[1]\" }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u8[1]\" }\n"),
				(Telemetry, "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n" + devices)
			];
			Result result = Harness.Clean(big);
			Harness.Fails("CreateBlocks", "a_tm takes 5 frames, each named for it and its place, and its frame a_tm_1 takes the name of typedef 'a_tm_1' at ",
				[.. big, ("type/t_type.yaml", "types:\n  a_tm_1: u8\n"), (Node, Harness.Replace(Node, "cycle:", "imports:\n  - t_type\ncycle:"))]);
			string[] names = ["a_tm_0", "a_tm_1", "a_tm_2", "a_tm_3", "a_tm_4"];
			C.Message[] split = result.Vehicle.Messages.Where(i => i.Telemetry).ToArray();
			CollectionAssert.AreEqual(names, split.Select(i => i.Name).ToArray());
			Assert.IsTrue(split.All(i => i.Size == 96 && i.Devices.Count == 4), "each is one frame of four devices");
			Assert.AreEqual(5, split.Select(i => Convert.ToHexString(i.Hash)).Distinct().Count());
			CollectionAssert.AreEqual(names.Select(i => $"Tx_{i}").ToArray(), A(result).Blocks.Where(i => i.Name.StartsWith("Tx_a_tm")).Select(i => i.Name).ToArray());
			string text = result.Files["v/model/telem/a_tm_telem.h"];
			Assert.AreEqual(5, text.Split("static constexpr Control::hash_t HASH").Length - 1);
			Assert.IsFalse(text.Contains("PARTS") || text.Contains("part_t"));
			for (int i = 0; i < 5; i++)
			{
				StringAssert.StartsWith(split[i].Schema, $"u64[1]:f{4 * i};");
				StringAssert.Contains(text, $"namespace v::a_tm_{i}\n{{\n");
			}
			Assert.AreEqual(5, text.Split("\n\tusing Tx = Control::Telemetry<Frame>;\n}\n").Length - 1);
			StringAssert.Contains(text, "static void Pack(uint8_t* const payload, const Inputs& in)\n\t\t{\n\t\t\tControl::Put(&payload[0], in.f16);");
			foreach (string name in names)
				StringAssert.Contains(result.Files["v/model/telemetry.txt"], $" {name}\n");
		}

		[TestMethod]
		public void TelemetryTxtNamesEachTelemetryByTheHashItsFramesCarry()
		{
			Result result = Harness.Clean();
			C.Message message = result.Vehicle.Messages.Single(i => i.Name == "a_tm");
			string hash = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.ASCII.GetBytes(message.Schema)));
			Assert.AreEqual(Phases.Emit.Banner + $"\n{hash} a_tm\n", result.Files["v/model/telemetry.txt"]);
			static string Said(string schema) => "\t\t/*\n" + string.Concat(schema.Split(';').Select(i => $"\t\t * {i}\n")) + "\t\t */\n\t\tstatic constexpr uint8_t SCHEMA[] = {\n";
			Assert.IsTrue(message.Schema.Contains(';'));
			StringAssert.Contains(result.Files["v/model/telem/a_tm_telem.h"], Said(message.Schema));
			StringAssert.Contains(result.Files["v/model/share/a_to_b_share.h"], Said(result.Vehicle.Messages.Single(i => i.Name == "a_to_b").Schema));
			StringAssert.Contains(result.Files["v/model/telem/a_tm_telem.h"], "static constexpr Control::hash_t HASH = { 0x" + string.Join(", 0x", Enumerable.Range(0, 16).Select(i => hash.Substring(2 * i, 2))) + " };");
		}

		[TestMethod]
		public void CreateBlocksHoldsAServiceThatSetsNoMostBytesTo1400()
		{
			int[] Frames(int wide) => Harness.Clean(
				(Definition, $"name: W\noutputs:\n  - {{ name: x, type: u8 }}\n  - {{ name: wide, type: \"u8[{wide}]\" }}\n  - {{ name: more, type: \"u8[1]\" }}\n"),
				("telem/big_telem.yaml", $"name: big\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - {{ name: wide, type: \"u8[{wide}]\" }}\n  - {{ name: more, type: \"u8[1]\" }}\n"),
				(Node, Harness.Base.First(i => i.Path == Node).Text + "  - big\n")).Vehicle.Messages.Where(i => i.File.EndsWith("big_telem.yaml")).Select(i => i.Size).ToArray();
			CollectionAssert.AreEqual(new[] { 1400 }, Frames(1335));
			CollectionAssert.AreEqual(new[] { 1400, 65 }, Frames(1336));
		}

		private static (string, string) Sampled(string timing, string rest = "") =>
			(Telemetry, Harness.Replace(Telemetry, "period: 20_000_000\n", timing + rest));

		[TestMethod]
		public void ATelemetryWithASamplePeriodSendsFramesOfTheSamplesItTookInItsPeriod()
		{
			Result result = Harness.Clean(Sampled("period: 40_000_000\nsample_period: 10_000_000\nphase: 10_000_000\n"));
			C.Message message = result.Vehicle.Messages.Single(i => i.Name == "a_tm");
			C.Message whole = Harness.Clean().Vehicle.Messages.Single(i => i.Name == "a_tm");
			Assert.AreEqual((10_000_000L, 4, 1L, 68), (message.SamplePeriod, message.Samples, message.Frames, message.Size));
			Assert.AreEqual(whole.Schema, message.Schema);
			CollectionAssert.AreEqual(whole.Hash, message.Hash);
			Assert.AreEqual((0L, 0), (whole.SamplePeriod, whole.Samples));

			string text = result.Files["v/model/telem/a_tm_telem.h"];
			StringAssert.Contains(text, "#include \"ctrl_rt/Telemetry.h\"\n");
			StringAssert.Contains(text, "\t\tstatic constexpr Control::nano_t PERIOD = 40000000;\n\t\tstatic constexpr Control::nano_t PHASE = 10000000;\n\t\tstatic constexpr uint32_t SAMPLE_PERIOD = 10000000;\n\t\tstatic constexpr size_t SAMPLES = 4;\n\t\tstatic constexpr uint16_t WIDTHS[] = { 1, 1, 1, 1 };\n\t\tstatic constexpr Net::endpoint_t SERVICE = tm;\n");
			StringAssert.Contains(text, "\t\tstatic void Pack(uint8_t* const payload, const Inputs& in)\n\t\t{\n\t\t\tControl::Put(&payload[0], in.x);\n\t\t\tControl::Put(&payload[1], in.x_ctrl);\n\t\t\tControl::Put(&payload[2], in.x_operator);\n\t\t\tControl::Put(&payload[3], in.x_override);\n\t\t}\n");
			StringAssert.Contains(text, "\n\tusing Tx = Control::Sampled<Frame>;\n}\n");
			Assert.IsFalse(text.Contains("Gate(") || text.Contains("PARTS") || text.Contains("Control::Telemetry<"));

			string plain = Harness.Clean().Files["v/model/telem/a_tm_telem.h"];
			Assert.IsFalse(plain.Contains("SAMPLE") || plain.Contains("WIDTHS"));
			StringAssert.Contains(plain, "\n\tusing Tx = Control::Telemetry<Frame>;\n}\n");
			Assert.AreEqual(text, Harness.Alone(Telemetry, Sampled("period: 40_000_000\nsample_period: 10_000_000\nphase: 10_000_000\n")).Files["v/model/telem/a_tm_telem.h"]);
		}

		[TestMethod]
		public void ATelemetryWithASamplePeriodRendersItsGatesForTheRuntimeToAsk()
		{
			Result result = Harness.Clean(Sampled("period: 20_000_000\nsample_period: 10_000_000\n", "gates:\n  - x_override\n"));
			string text = result.Files["v/model/telem/a_tm_telem.h"];
			StringAssert.Contains(text, "static constexpr size_t SIZE = 68;");
			StringAssert.Contains(text, "static constexpr size_t SAMPLES = 2;\n\t\tstatic constexpr uint16_t WIDTHS[] = { 1, 1, 1, 1 };\n");
			StringAssert.Contains(text, "\t\tstatic bool Gate(const Inputs& in)\n\t\t{\n\t\t\treturn in.x_override;\n\t\t}\n");
			StringAssert.Contains(text, "Control::Put(&payload[2], in.x_operator);\n\t\t\tControl::Put(&payload[3], in.x_override);\n\t\t}\n");
		}

		[TestMethod]
		public void AMessageWithTwoGatesIsOpenOnlyWhileBothAreTrue()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean((Telemetry, Harness.Replace(Telemetry, "devices:\n", "gates:\n  - x_override\n  - cmd.go\ndevices:\n")));
			string text = result.Files["v/model/telem/a_tm_telem.h"];
			StringAssert.Contains(text, "\t\tstruct Inputs\n\t\t{\n\t\t\tstruct cmd_t\n\t\t\t{\n\t\t\t\tconst bool& go;\n\t\t\t} cmd;\n\t\t\tconst int64_t& cycle_time;\n");
			StringAssert.Contains(text, "\t\t\tconst bool& x_override;\n\t\t};\n");
			StringAssert.Contains(text, "\t\tstatic bool Gate(const Inputs& in)\n\t\t{\n\t\t\treturn in.x_override && in.cmd.go;\n\t\t}\n");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/telem/a_tm_telem.h"
					#include <cstdio>

					int main()
					{
						const int64_t time = 0;
						const uint8_t x = 0;
						bool x_override = false;
						bool go = false;
						const v::a_tm::Frame::Inputs in = { { go }, time, x, x, x, x_override };
						int failures = 0;
						for (int i = 0; i < 4; i++)
						{
							x_override = (i & 1) != 0;
							go = (i & 2) != 0;
							if (Control::Gate<v::a_tm::Frame>(in) != (x_override && go))
							{
								printf("FAIL x_override %d, cmd.go %d\n", x_override, go);
								failures++;
							}
						}
						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o gates", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "gates"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void ATelemetryWithASamplePeriodSendsFewerSamplesAFrameWhenItsServiceCarriesFewerBytes()
		{
			(string, string) Service(string more) => ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5001 }", $"port: 5001{more} }}"));
			(string, string) sampled = Sampled("period: 40_000_000\nsample_period: 10_000_000\n");

			Result whole = Harness.Clean(Service(", limit: show"), sampled);
			Assert.AreEqual(4, whole.Vehicle.Messages.Single(i => i.Name == "a_tm").Samples);
			StringAssert.Contains(whole.Files["v/model/budget.txt"], "tm: 16000 bit/s\n\ta1.a_tm: 4 samples, 80 bytes every 40000000 ns, 16000 bit/s\n");

			Result fewer = Harness.Clean(Service(", max: 74, limit: show"), sampled);
			Assert.AreEqual(2, fewer.Vehicle.Messages.Single(i => i.Name == "a_tm").Samples);
			StringAssert.Contains(fewer.Files["v/model/telem/a_tm_telem.h"], "static constexpr size_t SAMPLES = 2;");
			StringAssert.Contains(fewer.Files["v/model/budget.txt"], "tm: 28800 bit/s\n\ta1.a_tm: 4 samples, 144 bytes in 2 frames every 40000000 ns, 28800 bit/s\n");

			Result odd = Harness.Clean(Service(", max: 79, limit: show"), sampled);
			Assert.AreEqual(3, odd.Vehicle.Messages.Single(i => i.Name == "a_tm").Samples);
			StringAssert.Contains(odd.Files["v/model/budget.txt"], "\ta1.a_tm: 4 samples, 144 bytes in 2 frames every 40000000 ns, 28800 bit/s\n");

			Harness.Clean(Service(", max: 74, limit: 28800"), sampled);
			Harness.Fails("CheckModel", "service 'tm' carries 28800 bit/s, past its limit of 28799", Service(", max: 74, limit: 28799"), sampled);
			Harness.Fails("CreateBlocks", "one sample of a_tm makes a 68-byte frame, past the 67 bytes its service carries; a frame carries whole samples, so only a telemetry with no sample_period is split", Service(", max: 67"), sampled);
		}

		[TestMethod]
		public void ASamplePeriodIsATimeThatDividesItsTelemetrysPeriodAndIsAWholeNumberOfItsNodesCycles()
		{
			Harness.Fails("EvalExpressions", "a_tm's sample_period is 0; it is the time between two samples in nanoseconds, more than none and at most the 4294967295 a frame's header holds", Sampled("period: 20_000_000\nsample_period: 0\n"));
			Harness.Fails("EvalExpressions", "a_tm's sample_period is 4294967296;", Sampled("period: 8_589_934_592\nsample_period: 4_294_967_296\n"));
			Harness.Fails("EvalExpressions", "a_tm's sample_period", Sampled("period: 20_000_000\nsample_period: soon\n"));
			Harness.Fails("EvalExpressions", "a_tm's period of 20000000 ns is not a whole number of its sample_period of 15000000 ns", Sampled("period: 20_000_000\nsample_period: 15_000_000\n"));
			Harness.Fails("CreateBlocks", "a_tm takes a sample every 5000000 ns, which is not a whole number of a1's cycles of 10000000 ns", Sampled("period: 20_000_000\nsample_period: 5_000_000\n"));
			Harness.Fails("FindDeps", "'sample_period' is not one of a share's properties", ("share/a_to_b_share.yaml", Harness.Replace("share/a_to_b_share.yaml", "period: 10_000_000\n", "period: 10_000_000\nsample_period: 10_000_000\n")));
		}

		private static (string, string)[] Whole(string max) =>
		[
			("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5003 }", $"port: 5003, {max} }}")),
			(Definition, "name: W\noutputs:\n  - { name: x, type: \"u32[1]\" }\n  - { name: y, type: \"u32[1]\" }\n  - { name: z, type: \"u32[1]\" }\n"),
			("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u32[1]\" }\n  - { name: y, type: \"u32[1]\" }\n  - { name: z, type: \"u32[1]\" }\n"),
			(Telemetry, null), (Node, Harness.Replace(Node, "telemetry:\n  - a_tm\n", ""))
		];

		[TestMethod]
		public void AShareBehavesTheSameOverASocketAndThroughSharedMemory()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			const string file = "share/a_to_b_share.yaml";
			(string, string) services = ("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: a1_to_c1, local: true }\n");
			Result socket = Harness.Clean();
			Result memory = Harness.Rides(file, "a1_to_c1", services);
			Assert.AreEqual(0, memory.Problems.Count, string.Join("\n", memory.Problems));
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(socket.Files, Path.Combine(folder, "socket"), socket.Folder);
				Phases.Emit.Save(memory.Files, Path.Combine(folder, "memory"), memory.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/share/a_to_b_share.h"
					#include <cstdio>
					#include <cstring>
					#include <deque>
					#include <vector>

					namespace
					{
						std::deque<std::vector<uint8_t>> wire;
						Control::node_id_t id = 3;
						Control::node_id_t node_id = 0;
					#ifdef MEMORY
						inline constexpr char SERVICE[] = "v.a1_to_c1";
						const char* const LINK = "memory";
					#else
						constexpr Net::endpoint_t SERVICE = { Net::ipv4_addr_t(239, 1, 1, 3), 5003 };
						const char* const LINK = "socket";
					#endif
					}

					Control::node_id_t Platform::GetNodeId()
					{
						return id;
					}

					bool Platform::UdpRx::Init(const Net::endpoint_t&, size_t, size_t)
					{
						wire.clear();
						return true;
					}

					size_t Platform::UdpRx::Read(uint8_t* buffer, size_t length)
					{
						if (wire.empty())
							return 0;
						const std::vector<uint8_t> frame = wire.front();
						wire.pop_front();
						const size_t size = frame.size() < length ? frame.size() : length;
						memcpy(buffer, frame.data(), size);
						return size;
					}

					bool Platform::UdpTx::Init(const Net::endpoint_t&) { return true; }

					bool Platform::UdpTx::Write(const uint8_t* frame, size_t length)
					{
						wire.emplace_back(frame, frame + length);
						return true;
					}

					int main()
					{
						namespace Link = v::a_to_b;
						constexpr Link::Tx::Params TX = { SERVICE };
						constexpr Link::Rx::Params RX = { SERVICE };
						int64_t now = 0;
						uint8_t sent = 11;
						uint8_t x = 0;
						uint32_t count = 0;
						uint32_t rejected = 0;
						int64_t time = 0;
						int64_t stamp = 0;
						bool connected = false;
						const Link::Tx::Inputs in{ now, sent };
						const Link::Tx::Outputs stamp_out{ node_id };
						const Link::Rx::Inputs clock{ now };
						const Link::Rx::Outputs out{ connected, count, rejected, stamp, time, x };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							printf("%s  %s: %s\n", ok ? "ok  " : "FAIL", LINK, what);
							failures += ok ? 0 : 1;
						};

						check(Link::Tx::Init<TX>(in, stamp_out) && node_id == 3, "the sender opens and takes the node id the platform gives into its node_id");
						now = 10000000;
						Link::Tx::Run<TX>(in, stamp_out);
						check(Link::Rx::Init<RX>(clock, out), "the receiver opens");
						Link::Rx::Run<RX>(clock, out);
						check(count == 0 && x == 0, "what was sent before the receiver opened is not taken");
						now = 20000000;
						sent = 22;
						Link::Tx::Run<TX>(in, stamp_out);
						Link::Rx::Run<RX>(clock, out);
						check(x == 22 && count == 1 && time == 20000000 && stamp == 20000000 && connected && rejected == 0, "the share's next frame is taken");
						now = 30000000;
						sent = 33;
						id = 9;
						node_id = 7;
						Link::Tx::Run<TX>(in, stamp_out);
					#ifndef MEMORY
						check(wire.size() == 1 && wire.back()[6] == 7 && wire.back()[7] == 0, "a frame goes under the id in the sender's node_id, which the platform's id changing after Init leaves alone");
					#endif
						Link::Rx::Run<RX>(clock, out);
						check(x == 33 && count == 2 && rejected == 0, "the receiver takes its share's frame whichever node's id it carries");
						id = 3;
						node_id = 3;
						now = 35000000;
						sent = 44;
						Link::Tx::Run<TX>(in, stamp_out);
						Link::Rx::Run<RX>(clock, out);
						check(x == 33 && count == 2, "a sender sends nothing in a cycle its phase does not pick");
						now = 50000000;
						Link::Rx::Run<RX>(clock, out);
						check(!connected, "a share that stops arriving is disconnected");
					#ifndef MEMORY
						now = 60000000;
						const uint32_t before = rejected;
						for (int i = 0; i < 3; i++)
							wire.emplace_back(Link::Frame::SIZE, uint8_t{ 0 });
						Link::Rx::Run<RX>(clock, out);
						check(x == 33 && count == 2 && rejected - before == 2 && wire.size() == 1, "a frame that is not its share's is rejected and changes nothing, and a receiver reads at most two frames a cycle and leaves the rest for the next");
					#endif
						printf("%d failed\n", failures);
						return failures;
					}
					""");
				int oks = 0;
				foreach ((string link, string define) in new[] { ("socket", ""), ("memory", "-DMEMORY") })
				{
					(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {define} {Harness.Includes} -I \"{Path.Combine(folder, link)}\" main.cpp -o {link}_links", folder);
					Assert.AreEqual(0, built, errors);
					(int exit, string output) = Harness.Shell(Path.Combine(folder, $"{link}_links"), "", folder);
					Assert.AreEqual(0, exit, output);
					StringAssert.Contains(output, "0 failed");
					oks += output.Split('\n').Count(i => i.StartsWith("ok ") && i.Contains($"{link}: "));
				}
				Assert.AreEqual(16, oks);
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void CreateBlocksRefusesAShareTooBigForItsServiceSinceAShareGoesWhole()
		{
			Harness.Fails("CreateBlocks", "a_to_b is a 76-byte frame, past the 72 bytes its service carries; a share goes whole, so only a telemetry is split", Whole("max: 72"));
			Harness.Fails("CreateBlocks", "a_to_b's device 'x' alone makes a 68-byte frame, past the 67 bytes its service carries", Whole("max: 67"));
			Result fits = Harness.Clean(Whole("max: 76"));
			Assert.AreEqual(76, fits.Vehicle.Messages.Single(i => i.Name == "a_to_b").Size);
			Assert.IsFalse(fits.Files["v/model/share/a_to_b_share.h"].Contains("PARTS"));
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
		public void AnEnumsOverrideTakesAnOrdinalBelowItsMembersAndItsListingNamesThem()
		{
			Result result = Harness.Clean(("enum/Mode_enum.yaml", "name: Mode\nmembers:\n  - Idle\n  - Busy\n  - Done\n"), (Definition, "name: W\nimports:\n  - Mode_enum\noutputs:\n  - { name: x, type: u8 }\n  - { name: mode, type: Mode }\n"));
			string commands = result.Files["v/model/a1/a_commands.h"];
			StringAssert.Contains(commands, "#include \"v/model/enum/Mode_enum.h\"\n");
			StringAssert.Contains(commands, "\t\tMode_t& mode_operator;\n\t\tbool& mode_override;\n");
			StringAssert.Contains(commands, "\t\t\tcase Hash::mode_operator:\n\t\t\t\treturn Control::TakeCommand(command, out.mode_operator, Mode_t::last_Mode);\n");
			StringAssert.Matches(result.Files["v/model/a1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"\nmode_operator +u32  Idle Busy Done\n"));
		}

		[TestMethod]
		public void TransformInputsGivesEachCommandAFieldThatItsCommandsAloneWrite()
		{
			B.Node a = A(Harness.Clean(Alarms()));
			C.CommandsBlock commands = a.Blocks.Select(i => i.Source is C.CommandsBlock c ? c : null).First(i => i != null);
			string[] commanded = commands.Commands.Select(i => i.Field).ToArray();
			CollectionAssert.IsSubsetOf(new[] { "cmd.go", "x_override", "x_operator", "alarm.hot_inhibit", "alarm.hot_reset", "alarm.hot_1_value2_override", "alarm.hot_1_value2_operator" }, commanded);
			foreach (string field in commanded)
				Assert.AreEqual("its commands", a.Fields.Single(i => i.Name == field).Writer, field);
			foreach (B.Block block in a.Blocks.Where(i => i.Source is not C.CommandsBlock))
				CollectionAssert.AreEqual(Array.Empty<string>(), block.Outputs.Select(i => i.Field).Intersect(commanded).ToArray(), $"{block.Name} writes a field the operator commands");
		}

		[TestMethod]
		public void ANodesCommandBlockTakesEveryCommandOfTheNodeAsAnOutputAndACase()
		{
			Result result = Harness.Clean();
			Assert.IsFalse(result.Files.Keys.Any(i => i.Contains("Commands") || i.StartsWith("v/model/commands/")), "each node's command block sits with the node");
			string header = result.Files["v/model/a1/a1.h"];
			StringAssert.Contains(header, "#include \"v/model/a1/a_commands.h\"\n");
			StringAssert.Contains(header, "\t\ta_commands::Inputs Commands_in;\n\t\ta_commands::Outputs Commands_out;\n");
			string source = result.Files["v/model/a1/a1.cpp"];
			StringAssert.Contains(source, "\t\t.Commands_in{},\n\t\t.Commands_out{ { state.cmd.go }, { state.cycle.time_operator, state.cycle.time_override }, state.commands.node_id, state.commands.rx_invalid, state.commands.rx_rejected, state.commands.rx_valid, state.x_operator, state.x_override },\n");
			StringAssert.Contains(source, "\t\ta_commands::Run<a_commands::Params{ 5 }>(views.Commands_in, views.Commands_out);\n");
			StringAssert.Contains(source, "RET_IF_NOT((a_commands::Init<a_commands::Params{ 5 }>(views.Commands_in, views.Commands_out)), false);");
			string commands = result.Files["v/model/a1/a_commands.h"];
			StringAssert.Contains(commands, "namespace v::a1::a_commands\n{\n\tinline constexpr Net::endpoint_t SERVICE = cmd_a;\n");
			StringAssert.Contains(commands, "\tstruct Outputs\n\t{\n\t\tstruct cmd_t\n\t\t{\n\t\t\tbool& go;\n\t\t} cmd;\n\t\tstruct cycle_t\n\t\t{\n\t\t\tint64_t& time_operator;\n\t\t\tbool& time_override;\n\t\t} cycle;\n"
				+ "\t\tuint16_t& node_id;\n\t\tuint32_t& rx_invalid;\n\t\tuint32_t& rx_rejected;\n\t\tuint32_t& rx_valid;\n\t\tuint8_t& x_operator;\n\t\tbool& x_override;\n\t};\n");
			string Case(string command) => $"\t\t\tcase Hash::{command.Replace(".", "::")}:\n\t\t\t\treturn Control::TakeCommand(command, out.{command});\n";
			StringAssert.Contains(commands, "\t\tswitch (command.hash)\n\t\t{\n" + string.Concat(new[] { "cmd.go", "cycle.time_override", "cycle.time_operator", "x_override", "x_operator" }.Select(Case)) + "\t\t\tdefault:\n\t\t\t\treturn false;\n\t\t}\n");
			foreach (string command in new[] { "cmd.go", "cycle.time_override", "cycle.time_operator", "x_override", "x_operator" })
				StringAssert.Contains(commands, $"static constexpr uint64_t {command.Split('.')[^1]} = 0x{C.Schema.CommandHash(command):x16}u;\n");
			StringAssert.Contains(result.Files["v/model/b1/b1.cpp"], "\t.Commands_out{ { state.cycle.time_operator, state.cycle.time_override }, state.commands.node_id, state.commands.rx_invalid, state.commands.rx_rejected, state.commands.rx_valid },\n");
			StringAssert.Matches(result.Files["v/model/a1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"^" + System.Text.RegularExpressions.Regex.Escape(Phases.Emit.Banner) + @"\ncmd_a 239\.1\.1\.2:5002\ncmd\.go +bool\ncycle\.time_override +bool\ncycle\.time_operator +i64\nx_override +bool\nx_operator +u8\n$"));
			StringAssert.Matches(result.Files["v/model/b1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"\ncmd_b 239\.1\.1\.8:5008\ncycle\.time_override +bool\ncycle\.time_operator +i64\n$"));
		}

		[TestMethod]
		public void ANodesStateIsOneStaticObjectAndItsViewsAConstantBoundToItAsItCompiles()
		{
			(string, string)[] model =
			[
				("blocks/Sum_block.yaml", "name: Sum\ninputs:\n  - { name: Terms, type: \"u8[]\" }\n  - { name: Bias, type: u8 }\noutputs:\n  - { name: Total, type: u8 }\n"),
				("nodes/a/a_node.yaml", "name: a\ncycle: { period: 10_000_000 }\ncommands: a_commands\ndispatch:\n  - block: W\n  - block: Sum\n    bind:\n      Terms: [x, 5]\n      Bias: 3\n      Total: total\n"),
				("nodes/b/b_node.yaml", "name: b\ncycle: { period: 10_000_000 }\ncommands: b_commands\n"),
				("share/a_to_b_share.yaml", null), ("telem/a_tm_telem.yaml", null)
			];
			Result result = Harness.Clean(model);
			string header = result.Files["v/model/a1/a1.h"];
			StringAssert.Contains(header, "\tstruct Node\n\t{\n\t\tstatic State state;\n\n\t\tstatic const Views views;\n\n\t\tstatic bool Init();\n\n\t\tstatic void Dispatch();\n\t};\n");
			Assert.IsFalse(header.Contains("Views("));
			string source = result.Files["v/model/a1/a1.cpp"];
			StringAssert.Contains(source, "namespace v::a1\n{\n\tconstinit State Node::state{};\n\n\tconstinit const Views Node::views =\n\t{\n\t\t.Cycle_in{},\n");
			StringAssert.Contains(source, "\t\t.Sum_Terms_list{ &state.x, &Views::Sum_Terms_1_value },\n\t\t.Sum_in{ Views::Sum_Bias_value, views.Sum_Terms_list },\n\t\t.Sum_out{ state.total_ctrl },\n");
			StringAssert.Contains(source, "\t\t.total_mux_out{ state.total }\n\t};\n");

			if (!Harness.Has("g++") || !Harness.Has("nm"))
				Assert.Inconclusive("no g++ or no nm");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/a1/a1.h"
					#include <cstdio>

					Control::node_id_t Platform::GetNodeId() { return 0; }
					bool Platform::UdpRx::Init(const Net::endpoint_t&, size_t, size_t) { return true; }
					size_t Platform::UdpRx::Read(uint8_t*, size_t) { return 0; }

					template <typename T>
					bool v::Mux::Init(const Inputs<T>&, const Outputs<T>&) { return true; }
					template <typename T>
					void v::Mux::Run(const Inputs<T>& in, const Outputs<T>& out) { out.Value = in.Select ? in.Value2 : in.Value1; }

					#include "v/model/blocks/instances/Mux_block.h"

					template <v::Cycle::Params param>
					bool v::Cycle::Init(const Inputs&, const Outputs&) { return true; }
					template <v::Cycle::Params param>
					void v::Cycle::Run(const Inputs&, const Outputs& out) { out.cycle.time += param.Period; }

					#include "v/model/blocks/instances/Cycle_block.h"

					bool v::W::Init(const Inputs&, const Outputs&) { return true; }
					void v::W::Run(const Inputs&, const Outputs& out) { out.x = 4; }
					bool v::Sum::Init(const Inputs&, const Outputs&) { return true; }
					void v::Sum::Run(const Inputs& in, const Outputs& out)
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
						const bool ok = started && state.cycle.time == 10000000 && state.x == 4 && state.total == 12 && &v::a1::Node::views.Sum_out.Total == &state.total_ctrl;
						printf(ok ? "0 failed\n" : "1 failed\n");
						return ok ? 0 : 1;
					}
					""");
				string node = Path.Combine("v", "model", "a1", "a1.cpp");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp \"{node}\" -o node", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "node"), "", folder);
				Assert.AreEqual(0, exit, output);
				(int compiled, string failed) = Harness.Shell("g++", $"-std=c++20 -fno-pie {Harness.Includes} -I \"{folder}\" -c \"{node}\" -o a1.o", folder);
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
		public void ACommandSetWithNoCommandsOnANodeThatAddsNoneTakesNone()
		{
			Result result = Harness.Clean(("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Spin, type: bool, default: false }\n  - { name: Period, type: i64 }\n"),
				("nodes/a/a_node.yaml", "name: a\ncycle: { period: 10_000_000 }\ncommands: a_commands\n"),
				("nodes/b/b_node.yaml", "name: b\ncycle: { period: 10_000_000 }\ncommands: b_commands\n"),
				("commands/a_commands.yaml", "name: a_commands\nimports:\n  - s_svc\nservice: cmd_a\n"),
				("share/a_to_b_share.yaml", null), ("telem/a_tm_telem.yaml", null));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "\t.Commands_out{ state.commands.node_id, state.commands.rx_invalid, state.commands.rx_rejected, state.commands.rx_valid }\n");
			string commands = result.Files["v/model/a1/a_commands.h"];
			StringAssert.Contains(commands, "\tinline bool Take(const Control::command_frame_t&, const Outputs&)\n\t{\n\t\treturn false;\n\t}\n");
			Assert.IsFalse(commands.Contains("struct Hash"));
			Assert.AreEqual(Phases.Emit.Banner + "\ncmd_a 239.1.1.2:5002\n", result.Files["v/model/a1/node_commands.txt"]);
		}

		[TestMethod]
		public void TransformInputsMuxesThroughTheModelsOwnMuxBlockOfTheFieldsType()
		{
			Result result = Harness.Clean();
			StringAssert.Contains(result.Files["v/model/blocks/Mux_block.h"], "namespace v::Mux\n{\n");
			StringAssert.Contains(result.Files["v/model/blocks/Mux_block.h"], "\ttemplate <typename T>\n\tstruct Inputs\n");
			StringAssert.Contains(result.Files["v/model/blocks/Mux_block.h"], "\ttemplate <typename T>\n\tbool Init(const Inputs<T>& in, const Outputs<T>& out);\n");
			StringAssert.Contains(result.Files["v/model/blocks/instances/Mux_block.h"], "template bool Mux::Init<uint8_t>(const Mux::Inputs<uint8_t>&, const Mux::Outputs<uint8_t>&);");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "Mux::Run<uint8_t>(views.x_mux_in, views.x_mux_out);");
			Harness.Fails("TransformInputs", "the model has no Mux_block.yaml", ("blocks/Mux_block.yaml", null));
			Harness.Fails("TransformInputs", "so it has one type, T, the inputs Value1: T, Value2: T and Select: bool, and one output, Value: T",
				("blocks/Mux_block.yaml", "name: Mux\ntypes:\n  - T\ninputs:\n  - { name: Value1, type: T }\noutputs:\n  - { name: Value, type: T }\n"));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "x_mux_in{ state.x_override, state.x_ctrl, state.x_operator }");
		}

		[TestMethod]
		public void EvalExpressionsInstancesADefinitionWithTypesWhenItsBlockGivesThem()
		{
			string block = "  - block: W\n  - block: Mux\n    name: Safe\n    types: { T: f32 }\n    bind:\n      Value1: 2.5\n      Value2: 0\n      Select: cmd.go\n      Value: safe\n";
			Result result = Harness.Clean((Node, Harness.Replace(Node, "  - block: W\n", block)));
			string node = result.Files["v/model/a1/a1.h"];
			StringAssert.Contains(node, "static constexpr float Safe_Value1_value = 2.5f;");
			StringAssert.Contains(node, "static constexpr float Safe_Value2_value = 0.0f;");
			StringAssert.Contains(node, "Mux::Inputs<float> Safe_in;");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "Safe_in{ state.cmd.go, Views::Safe_Value1_value, Views::Safe_Value2_value }");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "Mux::Run<float>(views.Safe_in, views.Safe_out);");
			StringAssert.Contains(result.Files["v/model/blocks/instances/Mux_block.h"], "template void Mux::Run<float>(const Mux::Inputs<float>&, const Mux::Outputs<float>&);");
			StringAssert.Contains(result.Files["v/model/blocks/instances/Mux_block.h"], "template void Mux::Run<uint8_t>(const Mux::Inputs<uint8_t>&, const Mux::Outputs<uint8_t>&);");
		}

		[TestMethod]
		public void EvalExpressionsRefusesADefinitionWithTypesWhoseBlockGivesNoneOrOneItHasNot()
		{
			Harness.Fails("EvalExpressions", "block Mux takes a type, T, so a1's Mux gives it, as types: { T: f32 }", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: Mux\n")));
			Harness.Fails("EvalExpressions", "block W has no type 'T'", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    types: { T: f32 }\n")));
			Harness.Fails("EvalExpressions", "a type given to a block is one primitive, enum or typedef", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: Mux\n    types: { T: \"f32[2]\" }\n")));
		}

		[TestMethod]
		public void TransformInputsLeavesAnArrayAndATaskAlone()
		{
			Result result = Harness.Clean([.. Task("t"),
				(Definition, "name: W\noutputs:\n  - { name: x, type: \"u8[2]\" }\n  - { name: y, type: \"u8[2]\" }\n"),
				("share/a_to_b_share.yaml", "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: \"u8[2]\" }\n"),
				(Telemetry, "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - { name: x, type: \"u8[2]\" }\n  - { name: y, type: \"u8[2]\" }\n")]);
			Assert.IsFalse(A(result).Fields.Any(i => i.Name == "x_ctrl"));
			CollectionAssert.AreEqual(new[] { "cycle.time" }, A(result).Tasks.Single().Fields.Select(i => i.Name).ToArray());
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
			Harness.Fails("BuildModel", "the share_rx block taking a_to_b reads b1's field cycle.time, the cycle's time, an i64, which no block writes; a node's Cycle block writes it, and a task takes it from its node in a share",
				("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Spin, type: bool, default: false }\n  - { name: Period, type: i64 }\n"));
		}

		[TestMethod]
		public void CreateNodesRunsTheCycleBlockFirstOnEveryNodeWithItsPeriodAndSpinBoundAndNoDispatchListingIt()
		{
			Result result = Harness.Clean();
			foreach (B.Node node in result.Vehicle.Nodes)
				Assert.AreEqual("Cycle", node.Blocks.First().Name);
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "Cycle::Params{ 10000000LL, false }");
			Harness.Fails("CreateNodes", "a_node.yaml:5: error: a1 runs block Cycle first without its dispatch listing it; the node's cycle key gives the block its period and whether it spins",
				(Node, Harness.Replace(Node, "dispatch:\n", "dispatch:\n  - block: Cycle\n")));
			Harness.Fails("FindDeps", "and there is none; every node runs it first, without its dispatch listing it", ("blocks/Cycle_block.yaml", null));
			Harness.Fails("CreateNodes", "a_node.yaml:2: error: a's cycle gives block Cycle its params 'Period' and 'Spin', and the block has no 'Period'; add it, as { name: Period, type: i64 }",
				("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Spin, type: bool }\noutputs:\n  - { name: cycle.time, type: i64 }\n"));
			Harness.Fails("CreateNodes", "a_node.yaml:2: error: a's cycle gives block Cycle its params 'Period' and 'Spin', and the block has no 'Spin'; add it, as { name: Spin, type: bool }",
				("blocks/Cycle_block.yaml", "name: Cycle\nparams:\n  - { name: Period, type: i64 }\noutputs:\n  - { name: cycle.time, type: i64 }\n"));
			Harness.Fails("FindDeps", "'cycle' is not one of a task's properties", [.. Task("t"), ("nodes/a/task/t_task.yaml", "name: t\nperiod: 10_000_000\ncycle:\n  period: 10_000_000\n")]);
		}

		[TestMethod]
		public void ATelemetryCarriesTheDevicesItsFileListsAndNoMore()
		{
			Result result = Harness.Clean((Telemetry, Harness.Replace(Telemetry, "  - { name: x_operator, type: u8 }\n  - { name: x_override, type: bool }\n", "")));
			Assert.AreEqual("u8:x;u8:x_ctrl", result.Vehicle.Messages.Single(i => i.Name == "a_tm").Schema);
		}

		[TestMethod]
		public void AFrameCarriesItsBoolsWhereItsFileListsThem()
		{
			Result result = Harness.Clean((Telemetry, Harness.Replace(Telemetry, "  - { name: x, type: u8 }\n", "  - { name: x_override, type: bool }\n  - { name: cycle.time, type: i64 }\n  - { name: x, type: u8 }\n").Replace("  - { name: x_operator, type: u8 }\n  - { name: x_override, type: bool }\n", "  - { name: x_operator, type: u8 }\n")));
			C.Message message = result.Vehicle.Messages.Single(i => i.Name == "a_tm");
			Assert.AreEqual("bool:x_override;i64:cycle.time;u8:x;u8:x_ctrl;u8:x_operator", message.Schema);
			CollectionAssert.AreEqual(new[] { 64, 65, 73, 74, 75 }, message.Devices.Select(i => i.Offset).ToArray());
		}

		[TestMethod]
		public void ANodeTakesItsCommandsThenItsSharesThenRunsItsDispatchThenSendsItsSharesAndItsTelemetryHoweverItsFileOrdersThem()
		{
			CollectionAssert.AreEqual(new[] { "Cycle", "cycle_time_mux", "Commands", "W", "x_mux", "Tx_b1_a_to_b", "Tx_a_tm" }, A(Harness.Clean()).Blocks.Select(i => i.Name).ToArray());

			(string, string)[] both =
			[
				("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: b1_to_a1, address: 239.1.1.4, port: 5004 }\n"),
				(Node, "name: a\ncycle: { period: 10_000_000 }\ntelemetry:\n  - a_tm\nshare_tx:\n  - { node: b1, share: a_to_b }\ndispatch:\n  - block: W\nshare_rx:\n  - { node: b1, share: b_to_a }\ncommands: a_commands\n"),
				("blocks/V_block.yaml", "name: V\noutputs:\n  - { name: v, type: u8 }\n"),
				("share/b_to_a_share.yaml", "name: b_to_a\nperiod: 10_000_000\ndevices:\n  - { name: v, type: u8 }\n"),
				("nodes/b/b_node.yaml", "name: b\ncycle: { period: 10_000_000 }\nshare_tx:\n  - { node: a1, share: b_to_a }\ndispatch:\n  - block: V\nshare_rx:\n  - { node: a1, share: a_to_b }\ncommands: b_commands\n")
			];
			Result result = Harness.Clean(both);
			CollectionAssert.AreEqual(new[] { "Cycle", "cycle_time_mux", "Commands", "Rx_b1_b_to_a", "W", "x_mux", "Tx_b1_a_to_b", "Tx_a_tm" }, A(result).Blocks.Select(i => i.Name).ToArray());
			CollectionAssert.AreEqual(new[] { "Cycle", "cycle_time_mux", "Commands", "Rx_a1_a_to_b", "V", "v_mux", "Tx_a1_b_to_a" }, result.Vehicle.Nodes.First(i => i.Name == "b1").Blocks.Select(i => i.Name).ToArray());

			Result added = Harness.Clean([.. both,
				("telem/more_telem.yaml", "name: more\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - { name: b1.v, type: u8 }\n"),
				("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "    name: a1\n", "    name: a1\n    telemetry:\n      - more\n    dispatch:\n      - block: V\n"))]);
			CollectionAssert.AreEqual(new[] { "Cycle", "cycle_time_mux", "Commands", "Rx_b1_b_to_a", "W", "x_mux", "V", "v_mux", "Tx_b1_a_to_b", "Tx_a_tm", "Tx_more" }, A(added).Blocks.Select(i => i.Name).ToArray());
		}

		[TestMethod]
		public void ParseConfigTakesAShareOrATelemetryInAListOfItsOwnNotAsABlockOfADispatch()
		{
			Harness.Fails("FindDeps", "a_node.yaml:6: error: 'share_tx' is no block of a dispatch; a node's share_tx is a list of its own beside its dispatch, sent after it runs",
				(Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - share_tx: { node: b1, share: a_to_b }\n")));
			Harness.Fails("FindDeps", "'telemetry' is no block of a dispatch; a node's telemetry is a list of its own beside its dispatch, sent after it runs", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - telemetry: a_tm\n")));
			Harness.Fails("FindDeps", "'share_rx' is no block of a dispatch; a node's share_rx is a list of its own beside its dispatch, taken before it runs",
				(Peer, Harness.Base.First(i => i.Path == Peer).Text + "dispatch:\n  - share_rx: { node: a1, share: a_to_b }\n"));
			Harness.Fails("FindDeps", "'share_tx' is no block of a dispatch; a manifest's node's share_tx is a list of its own beside its dispatch, sent after it runs",
				("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "    name: a1\n", "    name: a1\n    dispatch:\n      - share_tx: { node: b1, share: a_to_b }\n")));
			Harness.Fails("FindDeps", "'a_to_b': a share_tx entry names the node on the other end and the share, as { node: pad1, share: a_to_b }", (Node, Harness.Replace(Node, "  - { node: b1, share: a_to_b }\n", "  - a_to_b\n")));
			Harness.Fails("FindDeps", "a share_tx entry names one node; a share with two nodes is two entries", (Node, Harness.Replace(Node, "  - { node: b1, share: a_to_b }\n", "  - { node: [b1, b2], share: a_to_b }\n")));
			Harness.Fails("FindDeps", "expected a telemetry's name", (Node, Harness.Replace(Node, "  - a_tm\n", "  - telemetry: a_tm\n")));
		}

		[TestMethod]
		public void EachBoolOfATelemetryOrShareTakesAByteOfItsOwn()
		{
			const string telemetry = "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\nKEYdevices:\n  - { name: x, type: u8 }\n  - { name: x_ctrl, type: u8 }\n  - { name: x_operator, type: u8 }\n  - { name: x_override, type: bool }\n  - { name: cmd.go, type: bool }\n";
			const string share = "name: a_to_b\nperiod: 10_000_000\nKEYdevices:\n  - { name: x, type: u8 }\n  - { name: cmd.go, type: bool }\n";
			const string tm = "v/model/telem/a_tm_telem.h";
			const string ab = "v/model/share/a_to_b_share.h";

			Result plain = Harness.Clean((Telemetry, telemetry.Replace("KEY", "")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
			StringAssert.EndsWith(plain.Vehicle.Messages.Single(i => i.Name == "a_tm").Schema, ";bool:x_override;bool:cmd.go");
			StringAssert.Contains(plain.Files[tm], "static constexpr size_t SIZE = 69;");
			StringAssert.Contains(plain.Files[tm], "Control::Put(&payload[3], in.x_override);\n\t\t\tControl::Put(&payload[4], in.cmd.go);");
			StringAssert.Contains(plain.Files[ab], "Control::Put(&payload[1], in.cmd.go);");
			StringAssert.Contains(plain.Files[ab], "Control::Get(&payload[1], out.cmd.go);");

			Harness.Fails("FindDeps", "'pack_bools' is not one of a telemetry's properties", (Telemetry, telemetry.Replace("KEY", "pack_bools: true\n")), ("share/a_to_b_share.yaml", share.Replace("KEY", "")));
			Harness.Fails("FindDeps", "'pack_bools' is not one of a share's properties", (Telemetry, telemetry.Replace("KEY", "")), ("share/a_to_b_share.yaml", share.Replace("KEY", "pack_bools: true\n")));
		}

		[TestMethod]
		public void AShareNeedsOnlyItsOwnEndSoItsPeerMayListNoneOrBeNoNodeOfTheVehicle()
		{
			(string, string) without = (Peer, "name: b\ncycle: { period: 10_000_000 }\ncommands: b_commands\n");
			Result unheard = Harness.Clean(without);
			StringAssert.Contains(unheard.Files["v/model/a1/a1.h"], "a_to_b::Tx");
			Assert.IsFalse(unheard.Files["v/model/b1/b1.h"].Contains("a_to_b::Rx"));

			(string, string) Only(string node) => ("v_manifest.yaml", $"vehicle: v\nnodes:\n  - node: {node}\n    name: {node}1\n");
			Result sender = Harness.Clean(Only("a"));
			Assert.AreEqual(1, sender.Vehicle.Nodes.Count);
			StringAssert.Contains(sender.Files["v/model/a1/a1.h"], "a_to_b::Tx");
			Result receiver = Harness.Clean(Only("b"));
			Assert.AreEqual(1, receiver.Vehicle.Nodes.Count);
			StringAssert.Contains(receiver.Files["v/model/b1/b1.h"], "a_to_b::Rx");
			Assert.AreEqual(Harness.Clean().Files["v/model/b1/b1.h"], receiver.Files["v/model/b1/b1.h"]);
		}

		[TestMethod]
		public void AShareIsStillRefusedANodeNoServiceGoesToANameCppKeepsAndItself()
		{
			(string, string) To(string peer) => (Node, Harness.Replace(Node, "{ node: b1, share: a_to_b }", $"{{ node: {peer}, share: a_to_b }}"));
			Harness.Fails("CreateBlocks", "a_to_b goes from a1 to b2 on service 'a1_to_b2', which the model's services do not declare (did you mean 'a1_to_b1'?)", To("b2"));
			Harness.Fails("BuildModel", "int is a word C++ keeps for itself", To("int"), ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "a1_to_b1", "a1_to_int")),
				(Peer, "name: b\ncycle: { period: 10_000_000 }\ncommands: b_commands\n"));
			Harness.Fails("CreateNodes", "a1's share block names itself", To("a1"));
		}

		[TestMethod]
		public void AShareCarriesTheStateOfAMachineWhoseNodeTheVehicleDoesNotList()
		{
			(string, string)[] typed =
			[
				(MachineFile, MachineText), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m\n  - block: W\n")),
				("share/a_to_b_share.yaml", "name: a_to_b\nimports:\n  - a_node\nperiod: 10_000_000\ndevices:\n  - { name: m.current_state, type: a.m_state }\n")
			];
			Result both = Harness.Clean(typed);
			Result alone = Harness.Clean([.. typed, ("v_manifest.yaml", "vehicle: v\nnodes:\n  - node: b\n    name: b1\n")]);
			Assert.AreEqual(1, alone.Vehicle.Nodes.Count);
			foreach (string file in new[] { MachineHeader, "v/model/share/a_to_b_share.h", "v/model/b1/b1.h", "v/model/b1/b1.cpp" })
				Assert.AreEqual(both.Files[file], alone.Files[file], file);
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-peerless-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(alone.Files, folder, alone.Folder);
				(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"{Path.Combine(folder, "v", "model", "b1", "b1.cpp")}\"", folder);
				Assert.AreEqual(0, exit, output);
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}
		}

		private const string Served = "name: W\nparams:\n  - { name: Service, type: service }\noutputs:\n  - { name: x, type: u8 }\n";

		private static (string, string) Serving(string service, string imports = "imports:\n  - s_svc\n") =>
			(Node, Harness.Replace(Node, "  - block: W\n", $"  - block: W\n    bind:\n      Service: {service}\n").Replace("name: a\n", "name: a\n" + imports));

		[TestMethod]
		public void TransformInputsGivesAServiceParamTheEndpointOfTheServiceItNames()
		{
			Result result = Harness.Clean((Definition, Served), Serving("tm"));
			StringAssert.Contains(result.Files["v/model/blocks/W_block.h"], "#include \"ctrl_rt/Net.h\"");
			StringAssert.Contains(result.Files["v/model/blocks/W_block.h"], "Net::endpoint_t Service;");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "W::Params{ { Net::ipv4_addr_t(239, 1, 1, 1), 5001 } }");
			StringAssert.Contains(result.Files["v/model/blocks/instances/W_block.h"], "W::Params{ { Net::ipv4_addr_t(239, 1, 1, 1), 5001 } }");
		}

		[TestMethod]
		public void TransformInputsGivesAServiceParamItsDefaultWhenItsBlockNamesNone()
		{
			string defaulted = "name: W\nimports:\n  - s_svc\nparams:\n  - { name: Service, type: service, default: cmd_a }\noutputs:\n  - { name: x, type: u8 }\n";
			Result result = Harness.Clean((Definition, defaulted));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "W::Params{ { Net::ipv4_addr_t(239, 1, 1, 2), 5002 } }");
		}

		[TestMethod]
		public void TransformInputsRefusesAServiceParamNamingNoServiceASharedOneOrOneItsFileDoesNotImport()
		{
			Harness.Fails("TransformInputs", "a_node.yaml:9: error: a1's W gives 'tn' for param 'Service', which is not a service (did you mean 'tm'?)", (Definition, Served), Serving("tn"));
			Harness.Fails("TransformInputs", "which is shared memory and has no address", (Definition, Served), Serving("mem"),
				("svc/s_svc.yaml", Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text + "  - { name: mem, local: true }\n"));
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
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "W.cpp"), """
					#include "v/model/blocks/W_block.h"

					template <v::W::Params param>
					bool v::W::Init(const Inputs&, const Outputs&)
					{
						static_assert(param.Service.port == 5001);
						static_assert(param.Service.addr.bytes[3] == 239 && param.Service.addr.bytes[0] == 1);
						return true;
					}

					template <v::W::Params param>
					void v::W::Run(const Inputs&, const Outputs& out)
					{
						out.x = static_cast<uint8_t>(param.Service.port);
					}

					#include "v/model/blocks/instances/W_block.h"
					""");
				foreach (string source in new[] { "W.cpp", Path.Combine("v", "model", "a1", "a1.cpp") })
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"{source}\"", folder);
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

		private const string MachineHeader = "v/model/nodes/a/sm/m_sm.h";

		private const string MachineText = "name: m\ninputs:\n  - { name: cmd.go, type: bool }\n  - { name: x, type: u8 }\noutputs:\n  - { name: lamp, type: bool }\n  - { name: beat, type: u8 }\ntriggers:\n  - name: either\n    command: LEAVE\n    when_1:\n      - cmd.go == true\n      - x >= 9\n"
			+ "states:\n  - name: BOOT\n    transitions: { GO: IDLE }\n    sequence:\n      - { time: 0, timeout: GO }\n  - name: IDLE\n    transitions: { LEAVE: DONE }\n    sequence:\n      - { time: \"*\", set: { lamp: true } }\n      - { time: 0, set: { beat: 1 } }\n"
			+ "  - name: DONE\n    sequence:\n      - { time: 0, set: { lamp: false } }\n";

		[TestMethod]
		public void ParseConfigRefusesAMachinesStateOrCommandNotWrittenInCapitals()
		{
			const string rule = "a machine's states and commands are written in capitals, as ";
			Harness.Fails("FindDeps", "'Boot' cannot name a state: " + rule + "BOOT", Machine("  - name: BOOT\n    transitions", "  - name: Boot\n    transitions"));
			Harness.Fails("FindDeps", "'Idle' cannot name a state: " + rule + "IDLE", Machine("{ GO: IDLE }", "{ GO: Idle }"));
			Harness.Fails("FindDeps", "'Leave' cannot name a command: " + rule + "LEAVE", Machine("    command: LEAVE\n", "    command: Leave\n"));
			Harness.Fails("FindDeps", "'Go' cannot name a command: " + rule + "GO", Machine("{ GO: IDLE }", "{ Go: IDLE }"));
			Harness.Fails("FindDeps", "'go' cannot name a command: " + rule + "GO", Machine("{ time: 0, timeout: GO }", "{ time: 0, timeout: go }"));
			Harness.Clean(Machine("  - name: DONE\n", "  - name: DONE_2\n").Select(i => (i.Item1, i.Item2.Replace("{ LEAVE: DONE }", "{ LEAVE: DONE_2 }"))).ToArray());
		}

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
			Assert.IsTrue(result.Files.ContainsKey("v/model/a1/a1.h") && result.Files.ContainsKey("v/model/a1/a1.cpp") && result.Files.ContainsKey(MachineHeader));
			Assert.IsFalse(result.Files.ContainsKey("v/model/a1.h") || result.Files.ContainsKey("v/model/a1.cpp") || result.Files.Keys.Any(i => i.StartsWith("v/model/a1/m.") && !i.EndsWith(".dot")));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "#include \"v/model/a1/a1.h\"");
			StringAssert.Contains(result.Files["v/model/a1/Program.h"], "#include \"v/model/a1/a1.h\"");
			Harness.Fails("GatherTypes", "machine 'a1' takes the name of physical node 'a1' at ",
				("nodes/a/sm/a1_sm.yaml", MachineText.Replace("name: m\n", "name: a1\n")), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: a1\n  - block: W\n")));
		}

		[TestMethod]
		public void ATriggerRaisesItsCommandWhenAllOfWhenAllHoldOrAnyOfWhen1()
		{
			string text = Harness.Clean(Machine()).Files[MachineHeader];
			StringAssert.Contains(text, "\t\tif (out.pending == m_command_t::NOOP)\n\t\t{\n\t\t\tswitch (out.current_state)\n");
			StringAssert.Contains(text, "\t\t\t\t\tif (in.cmd.go == true || in.x >= 9u)\n\t\t\t\t\t\tout.pending = m_command_t::LEAVE;\n\t\t\t\t\tbreak;\n");
			StringAssert.Contains(Harness.Clean(Machine("when_1:", "when_all:")).Files[MachineHeader], "\t\t\t\t\tif (in.cmd.go == true && in.x >= 9u)\n");
			StringAssert.Contains(Harness.Clean(Machine()).Files["v/model/a1/m.dot"], "cmd.go == true\\nor x >= 9");
		}

		[TestMethod]
		public void AMachinesRunNumbersEachOfItsPartsThatItHasAsAStep()
		{
			string[] Steps(string text) => [.. text.Split('\n').Where(i => i.Contains(" * Step ")).Select(i => i.Trim()[2..])];
			CollectionAssert.AreEqual(new[]
			{
				"Step 1: stamp the first state's entry time on the machine's first cycle",
				"Step 2: raise the command of the first trigger that holds, when none is pending",
				"Step 3: move to the state the pending command leads to, then clear the command",
				"Step 4: run the current state's sequence entries that are due",
				"Step 5: record the cycle's time, which tells the next cycle's due entries from those that ran"
			}, Steps(Harness.Clean(Machine()).Files[MachineHeader]));
			Result phased = Harness.Clean(
				("nodes/a/sm/m1_sm.yaml", "name: m1\nstates:\n  - name: ON\n    phase: Active\n    transitions: { T: OFF }\n    sequence:\n      - { time: 30_000_000, timeout: T }\n  - name: OFF\nphases:\n  Active: [W]\n"),
				(Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m1\n  - block: W\n")));
			CollectionAssert.AreEqual(new[]
			{
				"Step 1: stamp the first state's entry time on the machine's first cycle",
				"Step 2: move to the state the pending command leads to, then clear the command",
				"Step 3: enable the blocks of the current state's phase",
				"Step 4: run the current state's sequence entries that are due",
				"Step 5: record the cycle's time, which tells the next cycle's due entries from those that ran"
			}, Steps(phased.Files["v/model/nodes/a/sm/m1_sm.h"]));
		}

		[TestMethod]
		public void TheFirstTriggerThatHoldsInAStateRaisesItsCommandAndTheRestWait()
		{
			string halting = MachineText.Replace("states:\n", "  - name: halt\n    command: HALT\n    when_all:\n      - x == 3\nstates:\n").Replace("{ LEAVE: DONE }", "{ LEAVE: DONE, HALT: BOOT }");
			StringAssert.Contains(Harness.Clean((MachineFile, halting), Machine()[1]).Files[MachineHeader],
				"\t\t\t\t\tif (in.cmd.go == true || in.x >= 9u)\n\t\t\t\t\t\tout.pending = m_command_t::LEAVE;\n\t\t\t\t\telse if (in.x == 3u)\n\t\t\t\t\t\tout.pending = m_command_t::HALT;\n\t\t\t\t\tbreak;\n");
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
			StringAssert.Contains(Harness.Clean(Machine()).Files[MachineHeader], "case m_state_t::IDLE:\n\t\t\t\tout.lamp = true;\n\t\t\t\tif (Control::Machine::Due(in, out, 0))\n\t\t\t\t\tout.beat = 1u;\n\t\t\t\tbreak;");
			Harness.Fails("EvalExpressions", "state BOOT's timeout GO has the time *, every cycle; a timeout raises its command at one time", Machine("{ time: 0, timeout: GO }", "{ time: \"*\", timeout: GO }"));
			Harness.Fails("FindDeps", "m_sm.yaml:22: error: not YAML: a bare * begins a YAML alias, so quote it, as time: \"*\"", Machine("time: \"*\"", "time: *"));
		}

		[TestMethod]
		public void EvalExpressionsRefusesATransitionWhoseCommandNoTriggerOrTimeoutRaises()
		{
			Harness.Fails("EvalExpressions", "state BOOT moves on GO, which no trigger raises and no timeout of its sequence does; a command needs one of them", Machine("    sequence:\n      - { time: 0, timeout: GO }\n", ""));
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
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/nodes/a/sm/m_sm.h"
					#include <cstdio>

					int main()
					{
						int64_t time = 0;
						bool go = false;
						uint8_t x = 0;
						v::m_state_t state = {};
						v::m_state_t previous = {};
						v::m_command_t pending = {};
						int64_t entry = 0;
						int64_t last = 0;
						bool lamp = false;
						uint8_t beat = 0;
						const v::m::Inputs in = { { go }, time, x };
						const v::m::Outputs out = { beat, state, lamp, last, pending, previous, entry };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};
						const auto run = [&]()
						{
							time += 10'000'000;
							v::m::Run(in, out);
						};

						run();
						check(state == v::m_state_t::BOOT && pending == v::m_command_t::GO, "the first cycle stays in BOOT and holds its time 0 timeout's command");
						run();
						check(state == v::m_state_t::IDLE && pending == v::m_command_t::NOOP && lamp && beat == 1, "the next cycle moves on it and runs the new state's time 0 entry");
						lamp = false;
						beat = 0;
						run();
						check(state == v::m_state_t::IDLE && lamp && beat == 0, "a * entry sets its output every cycle, a time 0 entry once");
						x = 9;
						run();
						check(state == v::m_state_t::DONE && !lamp, "when_1 raises its command on its second condition alone");

						state = {};
						entry = 0;
						x = 0;
						run();
						run();
						check(state == v::m_state_t::IDLE, "a second start reaches IDLE the same way");
						run();
						check(state == v::m_state_t::IDLE, "and stays while neither condition holds");
						go = true;
						run();
						check(state == v::m_state_t::DONE, "when_1 raises its command on its first condition alone");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o machine", folder);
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

		private const string AlarmHeader = "v/model/nodes/a/alarms/a_alarms.h";

		private const string AlarmText = "name: a_alarms\nalarms:\n  - name: hot\n    when_all:\n      - { T: u8, value1: x, op: gte, value2: 9, persistence: 3 }\n"
			+ "  - name: either\n    when_1:\n      - { T: bool, value1: cmd.go, op: eq, value2: true, persistence: 1 }\n      - { T: u8, value1: 200, op: lt, value2: x, persistence: 1 }\n";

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
			string run = result.Files[AlarmHeader];
			StringAssert.Contains(run, "out.alarm.hot_1_count = Control::Alarm::Count(in.x >= in.alarm.hot_1_value2, out.alarm.hot_1_count);");
			StringAssert.Contains(run, "out.alarm.hot = !in.alarm.hot_inhibit && out.alarm.hot_1_count >= 3u;");
			StringAssert.Contains(run, "Control::Alarm::Latch(out.alarm.hot, in.alarm.hot_reset, out.alarm.hot_reset_previous, out.alarm.hot_alarmed);");
			StringAssert.Contains(run, "out.alarm.either = !in.alarm.either_inhibit && (in.cmd.go == true || in.alarm.either_2_value1 < in.x);");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "uint32_t hot_1_count;");
			StringAssert.Contains(result.Files["v/model/a1/node_commands.txt"], "\nalarm.hot_inhibit ");
			StringAssert.Contains(result.Files["v/model/a1/node_commands.txt"], "\nalarm.hot_reset ");
			Assert.IsFalse(result.Files["v/model/a1/node_commands.txt"].Contains("alarm.hot_alarmed") || result.Files["v/model/a1/node_commands.txt"].Contains("alarm.hot_reset_previous"));
			Assert.IsFalse(result.Files["v/model/a1/a1.h"].Contains("hot_alarmed_ctrl") || result.Files["v/model/a1/a1.h"].Contains("bool hot_ctrl;") || result.Files["v/model/a1/node_commands.txt"].Contains("alarm.hot_override"));
		}

		[TestMethod]
		public void AnAlarmsInitAndRunNameEachAlarmInABlockCommentAndEachConditionAsItsFileWroteIt()
		{
			string header = Harness.Clean(Alarms("value2: 9,", "value2: 4 + 5,")).Files[AlarmHeader];
			const string hot = "\t\t/*\n\t\t * hot: alarmed while every one of its conditions holds, unless inhibited\n\t\t */\n\t\t// 1: x >= 4 + 5, for 3 cycles\n";
			const string either = "\t\t/*\n\t\t * either: alarmed while any one of its conditions holds, unless inhibited\n\t\t */\n";
			StringAssert.Contains(header, "\tinline bool Init(const Inputs&, const Outputs& out)\n\t{\n\t\tout.alarm.hot_1_value2 = 4 + 5;\n\t\tout.alarm.either_2_value1 = 200;\n\t\treturn true;\n\t}\n");
			StringAssert.Contains(header, "\tinline void Run(const Inputs& in, const Outputs& out)\n\t{\n" + hot + "\t\tout.alarm.hot_1_count = Control::Alarm::Count(in.x >= in.alarm.hot_1_value2, ");
			StringAssert.Contains(header, "\n\n" + either + "\t\t// 1: cmd.go == true\n\t\t// 2: 200 < x\n\t\tout.alarm.either = ");
		}

		[TestMethod]
		public void AnAlarmsNumberIsAFieldThatStartsAsItsFileWroteItAndTheOperatorMayOverride()
		{
			Result result = Harness.Clean(Alarms());
			string header = result.Files[AlarmHeader];
			Assert.IsFalse(header.Contains("Params") || header.Contains("template"), "an alarms block takes no params");
			Assert.IsFalse(header.Contains("either_1_value"), "a bool or an enum's member is compared as its file wrote it, no field");
			string source = result.Files["v/model/a1/a1.cpp"];
			StringAssert.Contains(source, "RET_IF_NOT(a_alarms::Init(views.a_alarms_in, views.a_alarms_out), false);");
			StringAssert.Contains(source, "RET_IF_NOT((Mux::Init<uint8_t>(views.alarm_hot_1_value2_mux_in, views.alarm_hot_1_value2_mux_out)), false);", "each number is what its file wrote from the first cycle on");
			StringAssert.Contains(source, "a_alarms::Run(views.a_alarms_in, views.a_alarms_out);");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "#include \"v/model/nodes/a/alarms/a_alarms.h\"");
			StringAssert.Contains(source, "a_alarms_in{ { state.alarm.either_2_value1, state.alarm.either_inhibit, state.alarm.either_reset, state.alarm.hot_1_value2, state.alarm.hot_inhibit, state.alarm.hot_reset }, { state.cmd.go }, state.x }");
			StringAssert.Contains(source, "state.alarm.hot_1_count, state.alarm.hot_1_value2_ctrl, ", "the block writes what its file wrote, and the override chooses what it reads");
			foreach (string number in (string[])["alarm.hot_1_value2", "alarm.either_2_value1"])
			{
				StringAssert.Matches(result.Files["v/model/a1/node_commands.txt"], new System.Text.RegularExpressions.Regex($@"\n{number}_override +bool\n{number}_operator +u8\n"));
				StringAssert.Matches(result.Files["v/model/a1/node_state.txt"], new System.Text.RegularExpressions.Regex($@"\n{number}_ctrl +u8\n{number}_override +bool\n{number}_operator +u8\n{number} +u8\n"));
			}
		}

		[TestMethod]
		public void AManifestOverridesNothingOfAnAlarmsBlockWhoseValuesItsCodeHoldsAndWhoseChannelsAreItsFiles()
		{
			string manifest = Harness.Base.First(i => i.Path == "v_manifest.yaml").Text;
			(string, string) Overriding(string key, string value = "7") => ("v_manifest.yaml", manifest.Replace("    name: a1\n", $"    name: a1\n    overrides:\n      a_alarms:\n        {key}: {value}\n"));
			const string why = "; an alarms block's values are written into its code, which every node that runs it shares, and its channels are its file's, so change its file";
			Harness.Fails("EvalExpressions", "a1 overrides hot.1.value2 of a_alarms" + why, [.. Alarms(), Overriding("hot.1.value2")]);
			Harness.Fails("EvalExpressions", "a1 overrides hot.1.value1 of a_alarms" + why, [.. Alarms(), Overriding("hot.1.value1", "x")]);
			Harness.Fails("EvalExpressions", "a1 overrides hot.2.value2 of a_alarms" + why, [.. Alarms(), Overriding("hot.2.value2")]);
		}

		[TestMethod]
		public void AnAlarmsBlockNamesEachInputAndOutputByItsFieldsPathReadingEachFieldOnce()
		{
			Result result = Harness.Clean(Alarms());
			string header = result.Files[AlarmHeader];
			StringAssert.Contains(header, "\tstruct Inputs\n\t{\n\t\tstruct alarm_t\n\t\t{\n\t\t\tconst uint8_t& either_2_value1;\n\t\t\tconst bool& either_inhibit;\n\t\t\tconst bool& either_reset;\n\t\t\tconst uint8_t& hot_1_value2;\n\t\t\tconst bool& hot_inhibit;\n\t\t\tconst bool& hot_reset;\n\t\t} alarm;\n"
				+ "\t\tstruct cmd_t\n\t\t{\n\t\t\tconst bool& go;\n\t\t} cmd;\n\t\tconst uint8_t& x;\n\t};\n");
			StringAssert.Contains(header, "\tstruct Outputs\n\t{\n\t\tstruct alarm_t\n\t\t{\n\t\t\tbool& either;\n\t\t\tuint8_t& either_2_value1;\n\t\t\tbool& either_alarmed;\n\t\t\tbool& either_reset_previous;\n"
				+ "\t\t\tbool& hot;\n\t\t\tuint32_t& hot_1_count;\n\t\t\tuint8_t& hot_1_value2;\n\t\t\tbool& hot_alarmed;\n\t\t\tbool& hot_reset_previous;\n\t\t} alarm;\n\t};\n");

			Harness.Fails("EvalExpressions", "alarm hot's condition 1 reads 'new.x', which cannot name a field: new is a word C++ keeps for itself", Alarms("value1: x, op: gte", "value1: new.x, op: gte"));
			Harness.Fails("EvalExpressions", "a_alarms reads 'cmd' and 'cmd.go'; a field is one value or a group of fields, never both", Alarms("{ T: u8, value1: x, op: gte, value2: 9, persistence: 3 }", "{ T: bool, value1: cmd, op: eq, value2: true, persistence: 1 }"));
			(string, string) arrays = (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: xs, type: \"u8[3]\" }\n");
			Harness.Fails("EvalExpressions", "alarm either's condition 2 reads 'xs' as a u8, and alarm hot's condition 1 reads it as a u8 element of an array; the alarms' block reads each field once, so every condition reads it alike",
				[arrays, .. Alarms("value1: x, op: gte", "value1: \"xs[1]\", op: gte").Select(i => (i.Item1, i.Item2.Replace("op: lt, value2: x,", "op: lt, value2: xs,")))]);
		}

		[TestMethod]
		public void EachInputsAndOutputsAHeaderRendersIsListedAboveItByEachMembersPathAndType()
		{
			string alarms = Harness.Clean(Alarms()).Files[AlarmHeader];
			string Line(string path, string type, int width) => $"\t * {path.PadRight(width)}  {type}\n";
			StringAssert.Contains(alarms, "\t/*\n" + Line("alarm.either_2_value1", "u8", 21) + Line("alarm.either_inhibit", "bool", 21) + Line("alarm.either_reset", "bool", 21) + Line("alarm.hot_1_value2", "u8", 21) + Line("alarm.hot_inhibit", "bool", 21) + Line("alarm.hot_reset", "bool", 21)
				+ Line("cmd.go", "bool", 21) + Line("x", "u8", 21) + "\t */\n\tstruct Inputs\n");
			StringAssert.Contains(alarms, "\t/*\n" + Line("alarm.either", "bool", 27) + Line("alarm.either_2_value1", "u8", 27) + Line("alarm.either_alarmed", "bool", 27) + Line("alarm.either_reset_previous", "bool", 27) + Line("alarm.hot", "bool", 27)
				+ Line("alarm.hot_1_count", "u32", 27) + Line("alarm.hot_1_value2", "u8", 27) + Line("alarm.hot_alarmed", "bool", 27) + Line("alarm.hot_reset_previous", "bool", 27) + "\t */\n\tstruct Outputs\n");

			string commands = Harness.Clean().Files["v/model/a1/a_commands.h"];
			StringAssert.Contains(commands, "\n\n\tstruct Inputs\n\t{\n\t};\n", "an empty struct lists nothing");
			StringAssert.Contains(commands, "\t/*\n" + Line("cmd.go", "bool", 19) + Line("cycle.time_operator", "i64", 19) + Line("cycle.time_override", "bool", 19) + Line("node_id", "u16", 19) + Line("rx_invalid", "u32", 19) + Line("rx_rejected", "u32", 19)
				+ Line("rx_valid", "u32", 19) + Line("x_operator", "u8", 19) + Line("x_override", "bool", 19) + "\t */\n\tstruct Outputs\n");

			string telemetry = Harness.Clean().Files["v/model/telem/a_tm_telem.h"];
			StringAssert.Contains(telemetry, "\t\t/*\n\t" + Line("cycle_time", "i64", 10) + "\t" + Line("x", "u8", 10));
			StringAssert.Contains(telemetry, "\t\t */\n\t\tstruct Inputs\n");
			StringAssert.Contains(telemetry, "\t\t/*\n\t" + Line("node_id", "u16", 7) + "\t\t */\n\t\tstruct Outputs\n\t\t{\n\t\t\tuint16_t& node_id;\n\t\t};\n");

			string node = Harness.Clean().Files["v/model/a1/a1.h"];
			StringAssert.Matches(node, new System.Text.RegularExpressions.Regex(@"\n\t/\*\n(\t \* \S+ +\S+\n)+\t \*/\n\tstruct State\n"), "a node's state is listed above it");
			StringAssert.Matches(node, new System.Text.RegularExpressions.Regex(@"\n\t \* cmd\.go +bool\n(\t \* .*\n)*\t \* x +u8\n"));
		}

		[TestMethod]
		public void AnAlarmThatReadsAnArraysElementTakesTheArrayByItsPathAndIndexesItAsItsFileWrote()
		{
			(string, string) arrays = (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: xs, type: \"u8[3]\" }\n");
			Result result = Harness.Clean([arrays, .. Alarms("value1: x, op: gte", "value1: \"xs[2]\", op: gte")]);
			static string Line(string path, string type) => $"\t * {path.PadRight(21)}  {type}\n";
			string header = result.Files[AlarmHeader];
			StringAssert.Contains(header, "\t\tconst uint8_t& x;\n\t\tconst uint8_t* xs;\n\t};\n");
			StringAssert.Contains(header, Line("xs", "u8[]"));
			StringAssert.Contains(header, "out.alarm.hot_1_count = Control::Alarm::Count(in.xs[2] >= in.alarm.hot_1_value2, out.alarm.hot_1_count);");
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], ", { state.cmd.go }, state.x, state.xs }");
			Harness.Fails("BuildModel", "alarm hot's condition 1 reads 'xs[3]', but 'xs' is a u8[3]", [arrays, .. Alarms("value1: x, op: gte", "value1: \"xs[3]\", op: gte")]);
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"v/model/a1/a1.cpp\"", folder);
				Assert.AreEqual(0, exit, output);
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void AnAlarmOnATaskTakesNoCommandsSoItsInhibitAndResetStayFalseAndItsNumberItsFiles()
		{
			Result result = Harness.Clean(
				(Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", "cycle: { period: 10_000_000 }\ntasks:\n  - t\n")),
				("nodes/a/task/t_task.yaml", "name: t\nperiod: 10_000_000\ndispatch:\n  - block: W\n  - alarms: t_alarms\n"),
				("nodes/a/alarms/t_alarms.yaml", "name: t_alarms\nalarms:\n  - name: far\n    when_all:\n      - { T: u8, value1: x, op: gt, value2: 5, persistence: 1 }\n"));
			StringAssert.Contains(result.Files["v/model/nodes/a/alarms/t_alarms.h"], "out.alarm.far = !in.alarm.far_inhibit && in.x > in.alarm.far_1_value2;");
			string task = result.Files["v/model/a1/t/t.h"];
			StringAssert.Contains(task, "static constexpr bool t_alarms_alarm_far_inhibit_value = false;");
			StringAssert.Contains(task, "static constexpr bool t_alarms_alarm_far_reset_value = false;");
			StringAssert.Contains(task, "uint8_t far_1_value2;");
			Assert.IsFalse(task.Contains("far_1_value2_ctrl") || task.Contains("bool far_inhibit;") || task.Contains("bool far_reset;"), "a task has no operator to command an inhibit, a reset or a number");
			StringAssert.Contains(result.Files["v/model/a1/t/t.cpp"], "t_alarms::Run(views.t_alarms_in, views.t_alarms_out);");
		}

		[TestMethod]
		public void AnAlarmsConditionIsCheckedForItsTypeItsChannelsItsValuesAndItsOperation()
		{
			const string hot = "{ T: u8, value1: x, op: gte, value2: 9, persistence: 3 }";
			Harness.Fails("EvalExpressions", "alarm hot's condition 1 compares two values; one of the two is a channel, a field of the node that runs it", Alarms(hot, "{ T: u8, value1: 1, op: lt, value2: 2, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1 reads 'y', which is not a field of a1 (did you mean 'x'?)", Alarms(hot, "{ T: u8, value1: y, op: lt, value2: 2, persistence: 1 }"));
			Harness.Fails("EvalExpressions", "alarm hot's condition 1 compares a bool by 'gt'; a bool or an enum compares only by eq or ne", Alarms(hot, "{ T: bool, value1: cmd.go, op: gt, value2: true, persistence: 1 }"));
			Harness.Fails("EvalExpressions", "alarm either's condition 1 reads 'cmd.go' as a bool, and alarm hot's condition 1 reads it as a u8; the alarms' block reads each field once, so every condition reads it alike", Alarms(hot, "{ T: u8, value1: x, op: eq, value2: cmd.go, persistence: 1 }"));
			Harness.Fails("BuildModel", "alarm hot's condition 1 reads 'cycle.time', a i64, and its T is u8; a channel is of its condition's type", Alarms(hot, "{ T: u8, value1: cycle.time, op: gte, value2: 9, persistence: 3 }"));
			Harness.Fails("EvalExpressions", "alarm hot's condition 1: 300 does not fit a u8", Alarms(hot, "{ T: u8, value1: x, op: lt, value2: 300, persistence: 1 }"));
			Harness.Fails("EvalExpressions", "alarm hot's condition 1: '(period / 2)': 'period' names no constant", Alarms(hot, "{ T: u8, value1: x, op: lt, value2: period / 2, persistence: 1 }"));
			Harness.Fails("EvalExpressions", "'u9' is not a type", Alarms("T: u8, value1: x", "T: u9, value1: x"));
			Harness.Fails("EvalExpressions", "alarm hot's condition 1 compares values of type u8[2]; its T is one value's type", Alarms("T: u8, value1: x", "T: \"u8[2]\", value1: x"));
			Harness.Fails("EvalExpressions", "'above' is not an operation; a condition compares by gt, gte, lt, lte, eq, ne", Alarms("op: gte", "op: above"));
			Harness.Fails("EvalExpressions", "alarm hot's persistence is 0; it is the cycles its condition holds before it counts, 1 or more", Alarms("persistence: 3", "persistence: 0"));
			Harness.Fails("FindDeps", "alarm hot has no conditions; it takes when_all, every one holding, or when_1, any one holding", Alarms("    when_all:\n      - " + hot + "\n", ""));
			Harness.Fails("FindDeps", "an alarm's condition compares value1 with value2, each a channel or a value; it has no value2", Alarms(hot, "{ T: u8, value1: x, op: gte, persistence: 1 }"));
			Harness.Fails("FindDeps", "an alarm's condition needs 'persistence'", Alarms(hot, "{ T: u8, value1: x, op: gte, value2: 9 }"));
			Harness.Fails("FindDeps", "an alarm's condition needs 'T'", Alarms(hot, "{ value1: x, op: gte, value2: 9, persistence: 3 }"));
		}

		[TestMethod]
		public void AnAlarmsFileRendersAloneAsTheHeaderItsVehicleHasReadingOfItsNodeOnlyTheMachinesThatGiveItsEnums()
		{
			string text = AlarmText + "  - name: done\n    when_all:\n      - { T: m_state, value1: m.current_state, op: eq, value2: DONE, persistence: 1 }\n";
			(string, string)[] model = [(AlarmFile, text), (MachineFile, MachineText), (Node, Harness.Replace(Node, "  - block: W\n", "  - alarms: a_alarms\n  - machine: m\n  - block: W\n"))];
			Result vehicle = Harness.Clean(model);
			Result alone = Harness.Alone(AlarmFile, model);
			Assert.AreEqual(0, alone.Problems.Count, string.Join("\n", alone.Problems));
			Assert.AreEqual(AlarmHeader, alone.Alone);
			Assert.AreEqual(1, alone.Files.Count);
			Assert.AreEqual(vehicle.Files[AlarmHeader], alone.Files[AlarmHeader]);
			StringAssert.Contains(alone.Files[AlarmHeader], "#include \"v/model/nodes/a/sm/m_sm.h\"");
			StringAssert.Contains(alone.Files[AlarmHeader], "out.alarm.done = !in.alarm.done_inhibit && in.m.current_state == m_state_t::DONE;");
			StringAssert.Contains(vehicle.Files["v/model/a1/a1.cpp"], "a_alarms::Run(views.a_alarms_in, views.a_alarms_out);");

			Result broken = Harness.Alone(AlarmFile, [.. model, (Telemetry, "name: a_tm\nbroken: 1\n")]);
			Assert.AreEqual(0, broken.Problems.Count, $"a telemetry its node sends is not the alarms' to read: {string.Join("\n", broken.Problems)}");
			Result plain = Harness.Alone(AlarmFile, [(AlarmFile, AlarmText), (Node, "broken: 1\n")]);
			Assert.AreEqual(0, plain.Problems.Count, $"an alarms file whose types are every model's reads no node: {string.Join("\n", plain.Problems)}");
		}

		[TestMethod]
		public void AnAlarmsValueMayBeAConstantItsFileImportsAndNoOther()
		{
			(string, string) constants = ("nodes/a/imports/a_const.yaml", "constants:\n  Hot: 9\n");
			string importing = AlarmText.Replace("name: a_alarms\n", "name: a_alarms\nimports:\n  - a_const\n").Replace("value2: 9,", "value2: Hot,");
			(string, string) node = (Node, Harness.Replace(Node, "  - block: W\n", "  - alarms: a_alarms\n  - block: W\n").Replace("cycle:", "imports:\n  - a_const\ncycle:"));
			string header = Harness.Clean(constants, (AlarmFile, importing), node).Files[AlarmHeader];
			StringAssert.Contains(header, "namespace v::a_alarms\n{\n\tinline constexpr uint8_t Hot = 9u;\n\n");
			StringAssert.Contains(header, "out.alarm.hot_1_value2 = Hot;");
			Harness.Fails("EvalExpressions", "alarm hot's condition 1: constant 'Hot' is declared in", constants, (AlarmFile, importing.Replace("imports:\n  - a_const\n", "")), node);
			Harness.Fails("EvalExpressions", "which this file does not import; add a_const to its imports", constants, (AlarmFile, importing.Replace("imports:\n  - a_const\n", "")), node);
		}

		private static readonly string OwnConstants = AlarmText.Replace("name: a_alarms\n", "name: a_alarms\nconstants:\n  Hot: 4 + 5\n  Low: Hot * 20 + 20\n").Replace("value2: 9,", "value2: Hot,").Replace("value1: 200,", "value1: Low,");

		[TestMethod]
		public void AnAlarmsFileMayDeclareConstantsOfItsOwnWhichOnlyItSees()
		{
			(string, string) node = (Node, Harness.Replace(Node, "  - block: W\n", "  - alarms: a_alarms\n  - block: W\n"));
			Result result = Harness.Clean((AlarmFile, OwnConstants), node);
			StringAssert.Contains(result.Files[AlarmHeader], "namespace v::a_alarms\n{\n\tinline constexpr uint8_t Hot = 9u;\n\tinline constexpr uint8_t Low = 200u;\n\n");
			string twice = Harness.Clean((AlarmFile, OwnConstants + "  - name: wide\n    when_all:\n      - { T: i64, value1: cycle.time, op: lt, value2: Low, persistence: 1 }\n"), node).Files[AlarmHeader];
			StringAssert.Contains(twice, "\tinline constexpr uint8_t Hot = 9u;\n\tinline constexpr int64_t Low = 200LL;\n", "a constant two types of condition read keeps its own type");
			StringAssert.Contains(result.Files[AlarmHeader], "\t\tout.alarm.hot_1_value2 = Hot;\n\t\tout.alarm.either_2_value1 = Low;\n");
			Assert.IsFalse(result.Files.Where(i => i.Key != AlarmHeader).SelectMany(i => i.Value.Split('\n')).Any(i => i.Contains("Hot") || i.Contains("Low")), "an alarms file's own constants are defined in its code and no other");
			StringAssert.Contains(result.Files[AlarmHeader], "\t\t// 1: x >= Hot, for 3 cycles\n");
			StringAssert.Contains(result.Files[AlarmHeader], "\t\t// 2: Low < x\n");

			(string, string) reaching = (Node, node.Item2.Replace("cycle: { period: 10_000_000 }", "cycle: { period: Hot }"));
			Harness.Fails("EvalExpressions", "a's period: constant 'Hot' is declared in", (AlarmFile, OwnConstants), reaching);
			Harness.Fails("EvalExpressions", "nodes/a/alarms/a_alarms.yaml, among an alarms file's own constants, which only that file sees", (AlarmFile, OwnConstants), reaching);

			(string, string) shared = ("nodes/a/imports/a_const.yaml", "constants:\n  Hot: 9\n");
			Harness.Fails("GatherTypes", "constant 'Hot' takes the name of one this file imports, at", shared, (AlarmFile, OwnConstants.Replace("name: a_alarms\n", "name: a_alarms\nimports:\n  - a_const\n")), node);
		}

		[TestMethod]
		public void AFileUnderNoManifestRendersAloneFindingWhatItNamesBesideItOrInTheCompanyAboveIt()
		{
			string top = Path.Combine(Path.GetTempPath(), "ctrlgen-loose-" + Guid.NewGuid().ToString("N"));
			string folder = Path.Combine(top, "bench");
			string file = Path.Combine(folder, "a_alarms.yaml");
			try
			{
				Directory.CreateDirectory(folder);
				File.WriteAllText(file, OwnConstants);
				Result result = Pipeline.Run(file, "v", null, null, null);
				Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
				Assert.AreEqual("v/bench/a_alarms.h", result.Alone);
				StringAssert.Contains(result.Files[result.Alone], "namespace v::a_alarms\n{\n");
				StringAssert.Contains(result.Files[result.Alone], "out.alarm.hot = !in.alarm.hot_inhibit && out.alarm.hot_1_count >= 3u;");

				File.WriteAllText(file, OwnConstants.Replace("name: a_alarms\n", "name: a_alarms\nimports:\n  - a_const\n"));
				Result missing = Pipeline.Run(file, "v", null, null, null);
				Assert.AreEqual("FindDeps", missing.Failed);
				StringAssert.Contains(string.Join("\n", missing.Problems), $"import 'a_const' would be a_const.yaml in {Path.GetRelativePath(Environment.CurrentDirectory, folder)}, or in const/ or imports/ of {Path.GetRelativePath(Environment.CurrentDirectory, top)}, and there is none");

				string shared = Path.Combine(top, "imports", "a_const.yaml");
				Directory.CreateDirectory(Path.GetDirectoryName(shared));
				File.WriteAllText(shared, "constants:\n  Cold: 1\n");
				Result above = Pipeline.Run(file, "v", null, null, null);
				Assert.AreEqual(0, above.Problems.Count, string.Join("\n", above.Problems));
				Assert.AreEqual("v/bench/a_alarms.h", above.Alone);
				File.WriteAllText(Path.Combine(folder, "a_const.yaml"), "constants:\n  Cold: 1\n");
				Result both = Pipeline.Run(file, "v", null, null, null);
				Assert.AreEqual("FindDeps", both.Failed);
				StringAssert.Contains(string.Join("\n", both.Problems), "no file hides another, so name one of them apart");
				File.Delete(shared);

				File.WriteAllText(Path.Combine(folder, "a_const.yaml"), "constants:\n  Cold: 1\n");
				Result importing = Pipeline.Run(file, "v", null, null, null);
				Assert.AreEqual(0, importing.Problems.Count, string.Join("\n", importing.Problems));
				Assert.AreEqual("v/bench/a_alarms.h", importing.Alone);

				string services = Path.Combine(folder, "s_svc.yaml");
				string commands = Path.Combine(folder, "a_commands.yaml");
				File.WriteAllText(services, "services:\n  - { name: cmd_a, address: 239.255.0.1, port: 47000 }\n");
				File.WriteAllText(commands, "name: a_commands\nimports:\n  - s_svc\nservice: cmd_a\ncommands:\n  - { name: cmd.go, type: bool }\n");
				Result commanding = Pipeline.Run(commands, "v", null, null, null);
				Assert.AreEqual(0, commanding.Problems.Count, string.Join("\n", commanding.Problems));
				Assert.AreEqual("v/bench/a_commands.h", commanding.Alone);
				StringAssert.Contains(commanding.Files[commanding.Alone], "#include \"v/bench/s_svc.h\"\n");
				StringAssert.Contains(commanding.Files[commanding.Alone], "\tinline constexpr Net::endpoint_t SERVICE = cmd_a;\n");

				string share = Path.Combine(folder, "a_to_b_share.yaml");
				File.WriteAllText(services, "services:\n  - { name: a1_to_b1, local: true }\n");
				File.WriteAllText(share, "name: a_to_b\nimports:\n  - s_svc\nperiod: 10_000_000\ndevices:\n  - { name: x, type: u8 }\n");
				Result sharing = Pipeline.Run(share, "v", "a1_to_b1", Side.Rx, null);
				Assert.AreEqual(0, sharing.Problems.Count, string.Join("\n", sharing.Problems));
				Assert.AreEqual("v/bench/a_to_b_share_rx.h", sharing.Alone);
				StringAssert.Contains(sharing.Files[sharing.Alone], "\n\tusing Rx = Control::Share<Frame, Control::Memory>::Rx;\n}\n");
				Assert.IsFalse(sharing.Files[sharing.Alone].Contains("struct Inputs"));
				File.WriteAllText(share, "name: a_to_b\nperiod: 10_000_000\ndevices:\n  - { name: x, type: u8 }\n");
				Result unseen = Pipeline.Run(share, "v", "a1_to_b1", null, null);
				Assert.AreEqual("CreateBlocks", unseen.Failed);
				StringAssert.Contains(string.Join("\n", unseen.Problems), "a_to_b is to ride 'a1_to_b1', which the services files it imports do not declare");

				string telemetry = Path.Combine(folder, "a_tm_telem.yaml");
				File.WriteAllText(services, "services:\n  - { name: tm, address: 239.255.0.2, port: 47001 }\n");
				File.WriteAllText(telemetry, "name: a_tm\nimports:\n  - s_svc\nperiod: 20_000_000\nservice: tm\ndevices:\n  - { include: a }\n");
				Result listing = Pipeline.Run(telemetry, "v", null, null, null);
				Assert.AreEqual("FindDeps", listing.Failed);
				StringAssert.Contains(string.Join("\n", listing.Problems), $"device list 'a' would be a_devices.yaml in {Path.GetRelativePath(Environment.CurrentDirectory, folder)}, or in devices/ of {Path.GetRelativePath(Environment.CurrentDirectory, top)}, and there is none");
				File.WriteAllText(Path.Combine(folder, "a_devices.yaml"), "name: a\ndevices:\n  - { name: x, type: u8 }\n");
				Result listed = Pipeline.Run(telemetry, "v", null, null, null);
				Assert.AreEqual(0, listed.Problems.Count, string.Join("\n", listed.Problems));
				Assert.AreEqual("v/bench/a_tm_telem.h", listed.Alone);
			}
			finally
			{
				Directory.Delete(top, true);
			}
		}

		[TestMethod]
		public void AnAlarmBlockCountsPersistenceObeysInhibitAndResetsOnARisingEdgeWhereItRuns()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean(Alarms());
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/nodes/a/alarms/a_alarms.h"
					#include <cstdio>

					int main()
					{
						bool hot_inhibit = false;
						bool hot_reset = false;
						bool either_inhibit = false;
						bool either_reset = false;
						bool go = false;
						uint8_t x = 0;
						bool hot = false;
						bool either = false;
						bool hot_alarmed = false;
						bool either_alarmed = false;
						uint32_t count = 0;
						bool hot_previous = false;
						bool either_previous = false;
						uint8_t hot_limit = 0;
						uint8_t either_limit = 0;
						const v::a_alarms::Inputs in = { .alarm = { .either_2_value1 = either_limit, .either_inhibit = either_inhibit, .either_reset = either_reset, .hot_1_value2 = hot_limit, .hot_inhibit = hot_inhibit, .hot_reset = hot_reset }, .cmd = { .go = go }, .x = x };
						const v::a_alarms::Outputs out = { .alarm = { .either = either, .either_2_value1 = either_limit, .either_alarmed = either_alarmed, .either_reset_previous = either_previous, .hot = hot, .hot_1_count = count, .hot_1_value2 = hot_limit, .hot_alarmed = hot_alarmed, .hot_reset_previous = hot_previous } };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};

						check(v::a_alarms::Init(in, out) && hot_limit == 9 && either_limit == 200, "Init sets each number as its file wrote it");
						v::a_alarms::Run(in, out);
						check(!hot && !either && count == 0, "nothing holds at first");
						x = 9;
						v::a_alarms::Run(in, out);
						v::a_alarms::Run(in, out);
						check(!hot && !hot_alarmed && count == 2, "a condition true for two cycles of a persistence of three is not yet active");
						v::a_alarms::Run(in, out);
						check(hot && hot_alarmed && count == 3, "and is on the third, which latches its alarmed flag");
						v::a_alarms::Run(in, out);
						check(hot && count == 4, "its count goes on past its persistence, the cycles its condition has held");
						check(Control::Alarm::Count(true, UINT32_MAX - 1u) == UINT32_MAX && Control::Alarm::Count(true, UINT32_MAX) == UINT32_MAX && Control::Alarm::Count(false, UINT32_MAX) == 0, "a count stops at the most a count holds rather than wrapping to none");
						hot_inhibit = true;
						v::a_alarms::Run(in, out);
						check(!hot && hot_alarmed, "an inhibited alarm is false while its conditions hold, its alarmed flag still latched");
						hot_reset = true;
						v::a_alarms::Run(in, out);
						check(!hot && !hot_alarmed && hot_previous, "the operator's reset going true clears the flag while the alarm is not active");
						hot_inhibit = false;
						v::a_alarms::Run(in, out);
						check(hot && hot_alarmed, "and true again once the inhibit is lifted, latching again though the reset is still true");
						hot_reset = false;
						v::a_alarms::Run(in, out);
						check(hot_alarmed && !hot_previous, "a reset going false clears nothing");
						hot_reset = true;
						v::a_alarms::Run(in, out);
						check(hot_alarmed, "a reset going true while the alarm is active does not clear the flag");
						x = 8;
						v::a_alarms::Run(in, out);
						check(!hot && hot_alarmed && count == 0, "a cycle of the condition false starts the count again, and the flag stays latched under a reset that is still true");
						hot_reset = false;
						v::a_alarms::Run(in, out);
						check(hot_alarmed, "as it does when that reset goes false");
						hot_reset = true;
						v::a_alarms::Run(in, out);
						check(!hot_alarmed, "and it clears on the cycle the reset goes true again");

						go = true;
						v::a_alarms::Run(in, out);
						check(either && either_alarmed, "when_1 holds on its first condition alone");
						either_inhibit = true;
						v::a_alarms::Run(in, out);
						check(!either, "and is inhibited like any alarm");
						either_inhibit = false;
						go = false;
						x = 201;
						v::a_alarms::Run(in, out);
						check(either, "when_1 holds on its second condition alone, a value compared with a channel");
						x = 200;
						v::a_alarms::Run(in, out);
						check(!either, "and on neither it is false");
						hot_reset = false;
						v::a_alarms::Run(in, out);
						hot_reset = true;
						v::a_alarms::Run(in, out);
						check(either_alarmed && !either_previous, "one alarm's reset leaves another's flag latched");
						either_reset = true;
						v::a_alarms::Run(in, out);
						check(!either_alarmed, "which its own reset clears");

						x = 5;
						for (int i = 0; i < 3; i++)
							v::a_alarms::Run(in, out);
						check(!hot, "a value under the threshold its file wrote, 9, does not raise the alarm");
						hot_limit = 5;
						for (int i = 0; i < 3; i++)
							v::a_alarms::Run(in, out);
						check(hot && hot_limit == 5, "a limit moved to it does, and Run leaves the limit where it was put");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o alarms", folder);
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
			string state = result.Files["v/model/a1/node_state.txt"];
			StringAssert.StartsWith(state, Phases.Emit.Banner + "\n");
			StringAssert.Matches(state, new System.Text.RegularExpressions.Regex(@"\nx_ctrl +u8\nx_override +bool\nx_operator +u8\nx +u8\n"));

			string blocks = result.Files["v/model/a1/node_blocks.txt"];
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nW: block W\n\tinputs\n\tstate\n\toutputs\n\t\tx_ctrl +u8 +x\n"));
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nx_mux: block Mux\n\tinputs\n\t\tx_ctrl +u8 +Value1\n\t\tx_operator +u8 +Value2\n\t\tx_override +bool +Select\n\tstate\n\toutputs\n\t\tx +u8 +Value\n"));
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nCommands: commands\n\tinputs\n\tstate\n\t\tcommands\.rx_valid +u32 +rx_valid\n\t\tcommands\.rx_invalid +u32 +rx_invalid\n\t\tcommands\.rx_rejected +u32 +rx_rejected\n\t\tcommands\.node_id +u16 +node_id\n\toutputs\n"));
			StringAssert.Contains(blocks, "\nTx_b1_a_to_b: share_tx a_to_b to b1\n\tinputs\n");
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\n\tstate\n\t\tb1\.a_to_b\.node_id +u16 +node_id\n\toutputs\n"));
			StringAssert.Matches(blocks, new System.Text.RegularExpressions.Regex(@"\nTx_a_tm: telemetry a_tm\n\tinputs\n(\t\t.*\n)+\tstate\n\t\ta_tm\.node_id +u16 +node_id\n\toutputs\n"));

			string graph = result.Files["v/model/a1/node_graph.dot"];
			StringAssert.Contains(graph, "digraph a1\n{\n\trankdir=LR;\n\tnode [shape=box];\n\tCycle;\n\tcycle_time_mux [shape=ellipse];\n");
			StringAssert.Contains(graph, "\tW -> x_mux [label=\"x_ctrl\"];\n");
			StringAssert.Contains(graph, "\tx_mux -> Tx_b1_a_to_b [label=\"x\"];\n");
			StringAssert.Contains(graph, "\tCommands -> cycle_time_mux [label=\"cycle.time_operator\\ncycle.time_override\", style=dashed];\n");
			StringAssert.Contains(graph, "\tfrom_operator -> Commands [label=\"cmd_a\"];\n");
			StringAssert.Contains(graph, "\tTx_b1_a_to_b -> to_b1 [label=\"a_to_b\"];\n");
			StringAssert.Contains(graph, "\tTx_a_tm -> to_tm [label=\"a_tm\"];\n");
			StringAssert.Contains(result.Files["v/model/b1/node_graph.dot"], "\tfrom_a1 -> Rx_a1_a_to_b [label=\"a_to_b\"];\n");
		}

		[TestMethod]
		public void ThePipelineStopsAfterThePhaseThatFoundErrorsAndReportsThemAll()
		{
			Result result = Harness.Run((Definition, "name: W\noutputs:\n  - { name: x, type: pair }\n  - { name: y, type: trio }\n"));
			Assert.AreEqual("EvalExpressions", result.Failed);
			Assert.AreEqual(2, result.Problems.Count);
			Assert.IsNull(result.Files);
		}

		[TestMethod]
		public void ParseConfigRefusesANameThatCppKeepsForItselfOrThatIsNoNameAtAll()
		{
			string services = Harness.Base.First(i => i.Path == "svc/s_svc.yaml").Text;
			(string, string) importing = (Definition, "name: W\nimports:\n  - k\noutputs:\n  - { name: x, type: u8 }\n");
			Harness.Fails("FindDeps", "W_block.yaml:4: error: 'class' cannot name an output: class is a word C++ keeps for itself", (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: class, type: u8 }\n"));
			Harness.Fails("FindDeps", "'g.NULL' cannot name an output: NULL is a macro, which the compiler rewrites wherever it is written, and a field's name is such names joined by dots",
				(Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: g.NULL, type: u8 }\n"));
			Harness.Fails("FindDeps", "'2nd' cannot name a param: a name is a letter or an underscore, then letters, digits and underscores",
				(Definition, "name: W\nparams:\n  - { name: 2nd, type: u8, default: 1 }\noutputs:\n  - { name: x, type: u8 }\n"));
			Harness.Fails("FindDeps", "'switch' cannot name a block: switch is a word C++ keeps for itself", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    name: switch\n")));
			Harness.Fails("FindDeps", "'Control' cannot name a service: Control is a namespace the generated code reads from", ("svc/s_svc.yaml", services + "  - { name: Control, address: 239.1.1.9, port: 5009 }\n"));
			Harness.Fails("FindDeps", "'delete' cannot name a command: delete is a word C++ keeps for itself", Machine("LEAVE", "delete"));
			Harness.Fails("FindDeps", "'std' cannot name a physical node: std is a namespace the generated code reads from", ("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "name: b1", "name: std")));
			Harness.Fails("FindDeps", "'true' cannot name a constant: true is a word C++ keeps for itself", ("const/k_const.yaml", "constants:\n  \"true\": 1\n"), (importing.Item1, importing.Item2.Replace("- k\n", "- k_const\n")));
			Harness.Fails("FindDeps", "'bool' cannot name a typedef: bool is a word C++ keeps for itself", ("type/k_type.yaml", "types:\n  bool: u8\n"), (importing.Item1, importing.Item2.Replace("- k\n", "- k_type\n")));
			Harness.Fails("FindDeps", "'not' cannot name an enum's member: not is a word C++ keeps for itself", ("enum/k_enum.yaml", "name: k\nmembers:\n  - not\n"), (importing.Item1, importing.Item2.Replace("- k\n", "- k_enum\n")));
			Harness.Fails("FindDeps", "'assert' cannot name a constant: assert is a macro, which the compiler rewrites wherever it is written", ("const/k_const.yaml", "constants:\n  assert: 1\n"), (importing.Item1, importing.Item2.Replace("- k\n", "- k_const\n")));
			Harness.Fails("FindDeps", "'uint8.y' cannot name an output: the fields under uint8 are kept in a type named uint8_t, which the generated code is written with",
				(Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: uint8.y, type: u16 }\n"));
			Harness.Fails("FindDeps", "'g.int32_t' cannot name an output: int32_t is a type the generated code is written with", (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: g.int32_t, type: u16 }\n"));
		}

		[TestMethod]
		public void ANameThatOnlyEverNamesAMemberMayBeANamespaceOrACallTheGeneratedCodeReadsAndCompiles()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			const string fields = "  - { name: pose.std, type: u8 }\n  - { name: std.assert, type: \"u8[4]\" }\n  - { name: Net, type: u8 }\n  - { name: uint8, type: u16 }\n";
			Result result = Harness.Clean(
				(Definition, "name: W\nimports:\n  - k_enum\nparams:\n  - { name: std, type: u8, default: 1 }\n  - { name: assert, type: u8, default: 2 }\noutputs:\n  - { name: x, type: u8 }\n" + fields
					+ "  - { name: offsetof, type: k }\n  - { name: Control.x, type: \"u8[2]\" }\n"),
				("share/a_to_b_share.yaml", Harness.Base.First(i => i.Path == "share/a_to_b_share.yaml").Text + fields),
				("enum/k_enum.yaml", "name: k\nmembers:\n  - std\n  - assert\n  - Net\n  - Control\n  - offsetof\n"),
				(MachineFile, MachineText),
				(Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m\n  - block: W\n")));
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				string[] sources = result.Files.Keys.Where(i => i.EndsWith(".cpp")).ToArray();
				Assert.IsTrue(sources.Length >= 2 && result.Files["v/model/a1/a1.h"].Contains($"#include \"{MachineHeader}\""), string.Join(" ", sources));
				foreach (string source in sources)
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"{source}\"", folder);
					Assert.AreEqual(0, exit, $"{source}:\n{output}");
				}
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void EvalExpressionsRefusesATypedefAnEnumOrABlocksTypeNamedAsATypeEveryModelHas()
		{
			(string, string) Importing(params string[] files) => (Definition, $"name: W\nimports:\n{string.Concat(files.Select(i => $"  - {i}\n"))}outputs:\n  - {{ name: x, type: u8 }}\n");
			(string, string) Typed(string type) => (Node, Harness.Replace(Node, "  - block: W\n", $"  - block: W\n    types:\n      {type}: u8\n"));
			Harness.Fails("EvalExpressions", "typedef 'f32' takes the name of a type every model has; name it apart", ("type/t_type.yaml", "types:\n  f32: u8\n"), Importing("t_type"));
			Harness.Fails("EvalExpressions", "enum 'u8' takes the name of a type every model has; name it apart", ("enum/u8_enum.yaml", "name: u8\nmembers:\n  - On\n"), Importing("u8_enum"));
			Harness.Fails("EvalExpressions", "enum 'Mode' takes the name of the typedef at", ("enum/Mode_enum.yaml", "name: Mode\nmembers:\n  - On\n"), ("type/t_type.yaml", "types:\n  Mode: u8\n"), Importing("Mode_enum", "t_type"));
			Harness.Fails("EvalExpressions", "block W's type 'f32' takes the name of a type every model has; name it apart, as T", (Definition, "name: W\ntypes:\n  - f32\noutputs:\n  - { name: x, type: f32 }\n"), Typed("f32"));
			Harness.Fails("EvalExpressions", "block W names type 'T' twice", (Definition, "name: W\ntypes:\n  - T\n  - T\noutputs:\n  - { name: x, type: T }\n"), Typed("T"));
		}

		[TestMethod]
		public void GatherTypesRefusesAMachinesCommandOrPhaseNamedAsTheOneThatMeansNone()
		{
			Harness.Fails("GatherTypes", "machine m has a command named 'NOOP', which is the name of no command at all; name it apart", Machine("LEAVE", "NOOP"));
			Harness.Fails("GatherTypes", "machine m has a phase named 'None', which is the name of no phase at all; name it apart",
				Machine("states:\n  - name: BOOT\n", "phases:\n  None:\n    - W\nstates:\n  - name: BOOT\n    phase: None\n"));
		}

		[TestMethod]
		public void GatherTypesRefusesAMachineWithNoStatesAStateNamedTwiceAndANodesEnumNamedAsTheMachinesOwn()
		{
			Harness.Fails("GatherTypes", "machine m has no states; a machine is always in one, so give it one at least", (MachineFile, "name: m\n"), Machine()[1]);
			Harness.Fails("GatherTypes", "machine m names state 'IDLE' twice", Machine("  - name: DONE\n", "  - name: IDLE\n"));
			(string, string)[] own = Machine();
			own[1] = (Node, own[1].Item2.Replace("cycle: { period: 10_000_000 }\n", "cycle: { period: 10_000_000 }\nenums:\n  - name: m_state\n    members:\n      - Up\n"));
			Harness.Fails("GatherTypes", "enum 'm_state', which machine m makes for itself, takes the name of a's enum 'm_state' at ", own);
		}

		[TestMethod]
		public void EvalExpressionsRefusesAMachinesOutputNamedAsAFieldEveryMachineKeepsATriggerNamedTwiceAndAPhaseListingABlockTwice()
		{
			Harness.Fails("EvalExpressions", "machine m's output 'last_time' takes the name of a field every machine keeps, last_time; name it apart", Machine("{ name: beat, type: u8 }", "{ name: last_time, type: i64 }"));
			Harness.Fails("EvalExpressions", "machine m names trigger 'either' twice", Machine("states:\n", "  - name: either\n    command: LEAVE\n    when_all:\n      - x >= 3\nstates:\n"));
			Harness.Fails("EvalExpressions", "machine m's phase 'Run' lists block 'W' twice", Machine("states:\n  - name: BOOT\n", "phases:\n  Run:\n    - W\n    - W\nstates:\n  - name: BOOT\n    phase: Run\n"));
		}

		[TestMethod]
		public void EvalExpressionsTakesASequenceTimeFromItsStatesEntryToTheMostAnI64Holds()
		{
			Harness.Clean(Machine("{ time: 0, timeout: GO }", "{ time: 25_000_000, timeout: GO }"));
			Harness.Clean(Machine("{ time: 0, timeout: GO }", "{ time: 9_223_372_036_854_775_807, timeout: GO }"));
			Harness.Fails("EvalExpressions", "state BOOT's time is 9223372036854775808; a time is the nanoseconds since the state was entered, from 0 to 9223372036854775807", Machine("{ time: 0, timeout: GO }", "{ time: 9_223_372_036_854_775_808, timeout: GO }"));
			Harness.Fails("EvalExpressions", "state BOOT's time is -1;", Machine("{ time: 0, timeout: GO }", "{ time: -1, timeout: GO }"));
		}

		[TestMethod]
		public void AMachinesTriggersReadOnlyTheInputsItListsEachTheNodesFieldOfThatNameAndType()
		{
			const string x = "  - { name: x, type: u8 }\n";
			Harness.Fails("EvalExpressions", "trigger 'either' reads 'x', which is no input of machine m", Machine(x, ""));
			Harness.Fails("EvalExpressions", "machine m's input 'y' is read by no trigger; drop it", Machine(x, x + "  - { name: y, type: u8 }\n"));
			Harness.Fails("EvalExpressions", "machine m's input 'cycle_time' takes the name of the cycle's time, which every machine reads without listing it; drop it", Machine(x, x + "  - { name: cycle_time, type: i64 }\n"));
			Harness.Fails("EvalExpressions", "machine m's input 'x.y' sits under 'x', which is itself an input; an input holds one value, so name one of them apart", Machine(x, x + "  - { name: x.y, type: u8 }\n"));
			Harness.Fails("EvalExpressions", "trigger 'either' compares 'cmd.go', a bool, by '>='; a bool or an enum compares only by == or !=", Machine("      - cmd.go == true\n", "      - cmd.go >= true\n"));

			string unbound = MachineText.Replace(x, x + "  - { name: z, type: u8 }\n").Replace("      - x >= 9\n", "      - x >= 9\n      - z >= 1\n");
			Harness.Fails("BuildModel", "machine m reads 'z', which is not a field of a1", (MachineFile, unbound), Machine()[1]);
			Harness.Fails("BuildModel", "machine m reads 'x' as a u16, but it is a u8 on a1", Machine("{ name: x, type: u8 }", "{ name: x, type: u16 }"));

			(string, string) peer = ("nodes/b/sm/n_sm.yaml", "name: n\nstates:\n  - name: UP\n");
			(string, string) runs = (Peer, Harness.Replace(Peer, "share_rx:", "dispatch:\n  - machine: n\nshare_rx:"));
			string reading = MachineText.Replace(x, x + "  - { name: peer, type: b.n_state }\n").Replace("      - x >= 9\n", "      - x >= 9\n      - peer == UP\n");
			Harness.Fails("EvalExpressions", "enum 'b.n_state' is made by the machine in", (MachineFile, reading), Machine()[1], peer, runs);
			Harness.Fails("EvalExpressions", "which this file does not import; add the node that runs it to its imports, as b_node", (MachineFile, reading), Machine()[1], peer, runs);
			Harness.Fails("BuildModel", "machine m reads 'peer', which is not a field of a1", (MachineFile, reading.Replace("name: m\n", "name: m\nimports:\n  - b_node\n")), Machine()[1], peer, runs);
		}

		[TestMethod]
		public void AMachineRendersAloneAsTheHeaderItsVehicleHasAndUnderNoManifestFromItsOwnFolder()
		{
			Result vehicle = Harness.Clean(Machine());
			Result alone = Harness.Alone(MachineFile, Machine());
			Assert.AreEqual(0, alone.Problems.Count, string.Join("\n", alone.Problems));
			Assert.AreEqual(MachineHeader, alone.Alone);
			Assert.AreEqual(1, alone.Files.Count);
			Assert.AreEqual(vehicle.Files[MachineHeader], alone.Files[MachineHeader]);

			Result loose = Harness.Alone(MachineFile, [.. Machine(), ("v_manifest.yaml", null)]);
			Assert.AreEqual(0, loose.Problems.Count, string.Join("\n", loose.Problems));
			Assert.AreEqual("v/sm/m_sm.h", loose.Alone);
			StringAssert.Contains(loose.Files["v/sm/m_sm.h"], "namespace v\n{\n\tenum class m_state_t : uint32_t\n");
			StringAssert.Contains(loose.Files["v/sm/m_sm.h"], "namespace v::m\n{\n");
		}

		[TestMethod]
		public void AMachineAloneIsCheckedAsInItsVehicle()
		{
			static void Refused(string message, string from, string to)
			{
				Assert.IsTrue(MachineText.Contains(from), $"the machine has no '{from}'");
				Result result = Harness.Alone(MachineFile, (MachineFile, MachineText.Replace(from, to)));
				Assert.AreEqual("EvalExpressions", result.Failed, string.Join("\n", result.Problems));
				StringAssert.Contains(string.Join("\n", result.Problems), message);
			}

			Refused("state BOOT moves to 'NOWHERE' on GO, which is no state of machine m", "{ GO: IDLE }", "{ GO: NOWHERE }");
			Refused("state IDLE's timeout raises DONE, which the state has no transition for", "      - { time: 0, set: { beat: 1 } }\n", "      - { time: 0, set: { beat: 1 } }\n      - { time: 5, timeout: DONE }\n");
			Refused("trigger 'either': ", "      - x >= 9\n", "      - x >= 900\n");
		}

		[TestMethod]
		public void ASequenceEntryRunsOnTheFirstCycleAtOrPastItsTimeOnceEvenWhenACycleComesLate()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			const string text = "name: t\ninputs:\n  - { name: cmd.go, type: bool }\noutputs:\n  - { name: beat, type: u8 }\ntriggers:\n  - name: go\n    command: GO\n    when_all:\n      - cmd.go == true\n"
				+ "states:\n  - name: WAIT\n    transitions: { GO: RUN }\n  - name: RUN\n    transitions: { DONE: WAIT }\n    sequence:\n      - { time: 20_000_000, set: { beat: 1 } }\n      - { time: 25_000_000, timeout: DONE }\n";
			Result result = Harness.Clean(("nodes/a/sm/t_sm.yaml", text), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: t\n  - block: W\n")));
			StringAssert.Contains(result.Files["v/model/nodes/a/sm/t_sm.h"], "if (Control::Machine::Due(in, out, 20000000))\n");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/nodes/a/sm/t_sm.h"
					#include <cstdio>

					int main()
					{
						int64_t time = 0;
						bool go = false;
						v::t_state_t state = {};
						v::t_state_t previous = {};
						v::t_command_t pending = {};
						int64_t entry = 0;
						int64_t last = 0;
						uint8_t beat = 0;
						const v::t::Inputs in = { { go }, time };
						const v::t::Outputs out = { beat, state, last, pending, previous, entry };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};
						const auto cycle = [&](const int64_t at)
						{
							time = at;
							v::t::Run(in, out);
						};

						cycle(5'000'000);
						go = true;
						cycle(10'000'000);
						check(state == v::t_state_t::RUN && entry == 10'000'000 && beat == 0, "GO moves to RUN at the cycle's time, where no entry is due yet");
						go = false;
						cycle(20'000'000);
						check(beat == 0, "10 ms into the state the 20 ms entry is not due");
						cycle(30'000'000);
						check(beat == 1 && pending == v::t_command_t::NOOP, "20 ms in it runs, and the 25 ms timeout is not due");
						beat = 0;
						cycle(40'000'000);
						check(beat == 0 && pending == v::t_command_t::DONE, "the entry runs once, and the timeout, no whole number of the cycles, raises its command on the first cycle past it");
						cycle(50'000'000);
						check(state == v::t_state_t::WAIT, "which moves the cycle after");

						go = true;
						cycle(60'000'000);
						check(state == v::t_state_t::RUN && entry == 60'000'000, "GO moves to RUN again");
						go = false;
						cycle(100'000'000);
						check(beat == 1 && pending == v::t_command_t::DONE, "a cycle that comes late runs every entry whose time it passed, none lost");
						beat = 0;
						cycle(110'000'000);
						check(state == v::t_state_t::WAIT && beat == 0, "and none runs twice");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o machine", folder);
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

		[TestMethod]
		public void EmitWritesAModelsNameBareUnlessAMemberAroundItWouldHideItAndThenWritesItWhole()
		{
			Result result = Harness.Clean(("imports/mode_enum.yaml", "name: mode\nmembers:\n  - Up\n  - Down\n"),
				(Definition, "name: W\nimports:\n  - mode_enum\noutputs:\n  - { name: mode.current, type: mode }\n  - { name: x, type: u8 }\n"));
			StringAssert.Contains(result.Files["v/model/blocks/W_block.h"], "\t\t\t::v::mode_t& current;\n");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "\t\t\t::v::mode_t current;\n\t\t\t::v::mode_t current_ctrl;\n");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "\t\tW::Inputs W_in;\n");
			Assert.IsFalse(result.Files["v/model/a1/a1.cpp"].Contains("::v::"), "no member hides a name the node's source writes, so it writes each bare");

			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"{Path.Combine("v", "model", "a1", "a1.cpp")}\"", folder);
				Assert.AreEqual(0, exit, output);
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void GatherTypesRefusesTwoThingsTheGeneratedCodeDeclaresInTheOneNamespaceWhereverTheirFilesSit()
		{
			Harness.Clean(("nodes/a/sm/Message_sm.yaml", MachineText.Replace("name: m\n", "name: Message\n")), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: Message\n  - block: W\n")));

			(string, string)[] own = Machine();
			own[1] = (Node, own[1].Item2.Replace("cycle: { period: 10_000_000 }\n", "imports:\n  - t_type\ncycle: { period: 10_000_000 }\n"));
			own = [.. own, ("type/t_type.yaml", "types:\n  m: u8\n")];
			Harness.Fails("GatherTypes", "machine 'm' takes the name of typedef 'm' at ", own);
			Harness.Fails("GatherTypes", "and the generated code declares both in the one namespace; name one of them apart", own);

			(string, string) typing = (Node, Harness.Replace(Node, "cycle:", "imports:\n  - t_type\n  - mode_enum\ncycle:"));
			Harness.Fails("GatherTypes", "typedef 'mode_t' takes the name of enum 'mode' at ", ("imports/mode_enum.yaml", "name: mode\nmembers:\n  - Up\n"), ("type/t_type.yaml", "types:\n  mode_t: u8\n"), typing);
			Harness.Fails("GatherTypes", "enum 'uint8' renders as uint8_t, a type the generated code is written with; name it apart", ("imports/uint8_enum.yaml", "name: uint8\nmembers:\n  - Up\n"), (Node, Harness.Replace(Node, "cycle:", "imports:\n  - uint8_enum\ncycle:")));

			static string Enum(string path, string member) => Harness.Replace(path, "cycle: { period: 10_000_000 }\n", $"cycle: {{ period: 10_000_000 }}\nenums:\n  - name: mode\n    members:\n      - {member}\n");
			Harness.Fails("GatherTypes", "'s enum 'mode' takes the name of ", (Node, Enum(Node, "Up")), ("nodes/b/b_node.yaml", Enum("nodes/b/b_node.yaml", "Down")));

			Harness.Fails("GatherTypes", "typedef 'a1' takes the name of physical node 'a1' at ", ("type/t_type.yaml", "types:\n  a1: u8\n"), (Node, Harness.Replace(Node, "cycle:", "imports:\n  - t_type\ncycle:")));
			Harness.Fails("GatherTypes", "block 'W' takes the name of constants file 'W' at ", ("imports/W_const.yaml", "constants:\n  K: 2\n"), (Node, Harness.Replace(Node, "cycle:", "imports:\n  - W_const\ncycle:")));
			Harness.Fails("GatherTypes", "machine 'State' takes the name of 'State', a name every node's generated code declares for itself, which a node's code would find instead; name it apart",
				("nodes/a/sm/State_sm.yaml", MachineText.Replace("name: m\n", "name: State\n")), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: State\n  - block: W\n")));
			Harness.Fails("GatherTypes", "typedef 'Dispatch' takes the name of 'Dispatch', a name every node's generated code declares for itself", ("type/t_type.yaml", "types:\n  Dispatch: u8\n"), (Node, Harness.Replace(Node, "cycle:", "imports:\n  - t_type\ncycle:")));
		}

		[TestMethod]
		public void EvalExpressionsRefusesAnAlarmNamedAsAFieldAnotherAlarmKeeps()
		{
			Harness.Fails("EvalExpressions", "alarm 'hot_alarmed' takes the name of a field that alarm 'hot' keeps, as its hot_alarmed, hot_inhibit and hot_reset; name it apart", Alarms("  - name: either\n", "  - name: hot_alarmed\n"));
			Harness.Fails("EvalExpressions", "alarm 'hot_reset' takes the name of a field that alarm 'hot' keeps", Alarms("  - name: either\n", "  - name: hot_reset\n"));
			Harness.Fails("EvalExpressions", "alarm 'hot_reset_previous' takes the name of a field that alarm 'hot' keeps", Alarms("  - name: either\n", "  - name: hot_reset_previous\n"));
			Harness.Fails("EvalExpressions", "alarm 'hot_1_count' takes the name of a field that alarm 'hot' keeps", Alarms("  - name: either\n", "  - name: hot_1_count\n"));
			Harness.Fails("EvalExpressions", "alarm 'hot_1_value2' takes the name of a field that alarm 'hot' keeps", Alarms("  - name: either\n", "  - name: hot_1_value2\n"));
			Harness.Clean(Alarms("  - name: either\n", "  - name: hot_count\n"));
		}

		private static (string, string)[] Task(string name, string listed = null) =>
		[
			(Node, Harness.Replace(Node, "cycle: { period: 10_000_000 }\n", $"cycle: {{ period: 10_000_000 }}\ntasks:\n{listed ?? $"  - {name}\n"}")),
			($"nodes/a/task/{name}_task.yaml", $"name: {name}\nimports:\n  - {name}_const\nperiod: Period\ndispatch:\n  - block: Cycle\n    bind:\n      Period: Period\n"),
			($"nodes/a/imports/{name}_const.yaml", "constants:\n  Period: 10_000_000\n")
		];

		[TestMethod]
		public void CreateNodesRefusesATaskListedTwiceOrNamedAsSomethingItsNodeDeclares()
		{
			Harness.Clean(Task("t"));
			Harness.Fails("CreateNodes", "a lists task 't' twice", Task("t", "  - t\n  - t\n"));
			Harness.Fails("CreateNodes", "task 'State' takes a name a1's generated code declares for itself; name it apart", Task("State"));
			(string, string)[] beside = [.. Task("m"), (MachineFile, MachineText)];
			beside[0] = (Node, beside[0].Item2.Replace("  - block: W\n", "  - machine: m\n  - block: W\n"));
			Harness.Fails("GatherTypes", "machine 'm' takes the name of task 'm' at ", beside);
			Harness.Fails("GatherTypes", "which the code of the node it runs beside would find instead; name it apart", beside);
			Harness.Fails("GatherTypes", "machine 'Views' takes the name of 'Views', a name every node's generated code declares for itself, which a node's code would find instead; name it apart",
				("nodes/a/sm/Views_sm.yaml", MachineText.Replace("name: m\n", "name: Views\n")), (Node, Harness.Replace(Node, "  - block: W\n", "  - machine: Views\n  - block: W\n")));
		}

		[TestMethod]
		public void EvalExpressionsRefusesAConstantItCannotSettle()
		{
			(string, string) importing = (Definition, "name: W\nimports:\n  - k_const\noutputs:\n  - { name: x, type: u8 }\n");
			Harness.Fails("EvalExpressions", "constant 'K' is 'Nope', which names no constant and no enum's member", ("const/k_const.yaml", "constants:\n  K: Nope\n"), importing);
			Harness.Fails("EvalExpressions", "constant 'Big' is 18446744073709551616, which no integer type holds; a constant is from i64's least to u64's most", ("const/k_const.yaml", "constants:\n  Big: 18446744073709551615 + 1\n"), importing);
		}

		[TestMethod]
		public void EvalExpressionsHoldsAnArrayToAMillionElementsAndAnExpressionToAFewHundredSymbols()
		{
			Harness.Fails("EvalExpressions", "'u8[65535,65535]' holds 4294836225 elements, past the 1048576 an array may", (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: y, type: \"u8[65535,65535]\" }\n"));
			string sum = string.Concat(Enumerable.Repeat("1 + ", 200)) + "1";
			Harness.Fails("EvalExpressions", "runs to 401 names, numbers and symbols; one takes 256 at most", (Definition, $"name: W\nparams:\n  - {{ name: Count, type: u32, default: {sum} }}\noutputs:\n  - {{ name: x, type: u8 }}\n"));
			string nested = new string('(', 5000) + "1" + new string(')', 5000);
			Harness.Fails("EvalExpressions", "names, numbers and symbols; one takes 256 at most", (Definition, $"name: W\nparams:\n  - {{ name: Count, type: u32, default: \"{nested}\" }}\noutputs:\n  - {{ name: x, type: u8 }}\n"));
		}

		[TestMethod]
		public void ANumberAtItsTypesEdgeIsTakenAndRendersAsCppReadsIt()
		{
			Result result = Harness.Alone("const/k_const.yaml", ("const/k_const.yaml", "constants:\n  Low: -9223372036854775808\n"));
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			StringAssert.Contains(result.Files[result.Alone], "inline constexpr int64_t Low = (-9223372036854775807LL - 1);");
			Harness.Clean((Definition, "name: W\nparams:\n  - { name: Gain, type: f32, default: 3.4028235e38 }\noutputs:\n  - { name: x, type: u8 }\n"));
			Harness.Fails("EvalExpressions", "is not a finite f32", (Definition, "name: W\nparams:\n  - { name: Gain, type: f32, default: 3.5e38 }\noutputs:\n  - { name: x, type: u8 }\n"));
			Harness.Fails("EvalExpressions", "'0x' is not a number", (Definition, "name: W\nparams:\n  - { name: Count, type: u8, default: 0x }\noutputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void ParseConfigNamesTheLineOfATabOrAnAliasWithNoAnchor()
		{
			Harness.Fails("FindDeps", "W_block.yaml:3: error: not YAML: a tab indents this line, and YAML indents with spaces", (Definition, "name: W\noutputs:\n\t- { name: x, type: u8 }\n"));
			Harness.Fails("FindDeps", "W_block.yaml:3: error: not YAML: a tab indents this line, and YAML indents with spaces", (Definition, "name: W\routputs:\r\t- { name: x, type: u8 }\r"));
			Harness.Fails("FindDeps", "W_block.yaml:3: error: not YAML: a tab indents this line, and YAML indents with spaces", (Definition, "name: W\r\noutputs:\r\n\t- { name: x, type: u8 }\r\n"));
			Harness.Fails("FindDeps", "W_block.yaml:3: error: not YAML: *t is an alias, and no &t anchors a value for it to stand for", (Definition, "name: W\noutputs:\n  - { name: x, type: *t }\n"));
		}

		[TestMethod]
		public void ParseConfigRefusesAnAliasOfWhatHoldsItAndAFileThatIsTooDeepOrTooBigOnceItsAliasesAreWrittenOut()
		{
			Harness.Fails("FindDeps", "an alias may not refer to what holds it", (Definition, "name: W\noutputs: &a [*a]\n"));
			Harness.Fails("FindDeps", "lists and mappings are nested more than 64 deep here; no model file needs that", (Definition, $"name: W\noutputs: {new string('[', 3000)}{new string(']', 3000)}\n"));
			string laughs = "a0: &a0 [x, x, x, x, x, x, x, x, x, x]\n" + string.Concat(Enumerable.Range(1, 9).Select(i => $"a{i}: &a{i} [{string.Join(", ", Enumerable.Repeat($"*a{i - 1}", 10))}]\n"));
			Harness.Fails("FindDeps", "the file holds more than 100000 values once its aliases are written out; no model file needs that", (Definition, "name: W\n" + laughs + "outputs:\n  - { name: x, type: u8 }\n"));
		}

		[TestMethod]
		public void EvalExpressionsHoldsASocketServiceToTheBytesAReceiverTakesAndItsAddressToPlainOctets()
		{
			Harness.Fails("EvalExpressions", "a frame of 4000 bytes at most: a service's frames hold the 64-byte header and fit the 1400 bytes a receiver takes", ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5001 }", "port: 5001, max: 4000 }")));
			Harness.Clean(("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "{ name: a1_to_b1, address: 239.1.1.3, port: 5003 }", "{ name: a1_to_b1, local: true, max: 4000 }")));
			Harness.Fails("EvalExpressions", "expected an IPv4 address such as 239.255.47.1, found '0239.1.1.1'", ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "address: 239.1.1.1,", "address: 0239.1.1.1,")));
		}

		[TestMethod]
		public void AMachineEntersItsFirstStateAtItsFirstCyclesTimeAndEachTimeEntryRunsOnceHoweverLongItsStateLasts()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean(Machine());
			StringAssert.Contains(result.Files[MachineHeader], "\tinline void Run(const Inputs& in, const Outputs& out)\n\t{\n\t\t/*\n\t\t * Step 1: stamp the first state's entry time on the machine's first cycle\n\t\t */\n\t\tControl::Machine::Enter(in, out);\n\n\t\t/*\n\t\t * Step 2: raise the command of the first trigger that holds, when none is pending\n\t\t */\n\t\tif (out.pending == m_command_t::NOOP)\n");
			StringAssert.Contains(result.Files[MachineHeader], "\t\tControl::Machine::Record(in, out);\n\t}\n}\n");
			Assert.IsFalse(result.Files[MachineHeader].Contains("tick"));
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/nodes/a/sm/m_sm.h"
					#include <cstdio>

					int main()
					{
						int64_t time = 5'000'000'000;
						bool go = false;
						uint8_t x = 0;
						v::m_state_t state = {};
						v::m_state_t previous = {};
						v::m_command_t pending = {};
						int64_t entry = 0;
						int64_t last = 0;
						bool lamp = false;
						uint8_t beat = 0;
						const v::m::Inputs in = { { go }, time, x };
						const v::m::Outputs out = { beat, state, lamp, last, pending, previous, entry };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};

						v::m::Run(in, out);
						check(state == v::m_state_t::BOOT && entry == 5'000'000'000 && last == 5'000'000'000, "the first state is entered at the first cycle's time, whatever the clock reads then, and the cycle's time is kept");
						time += 10'000'000;
						v::m::Run(in, out);
						check(state == v::m_state_t::IDLE && entry == 5'010'000'000 && beat == 1, "the next state is entered at the time of the cycle that moves to it");

						beat = 0;
						time += 4'000'000'000'000'000'000;
						v::m::Run(in, out);
						check(state == v::m_state_t::IDLE && beat == 0 && entry == 5'010'000'000, "however long the state lasts, its time 0 entry runs once");
						x = 9;
						time += 10'000'000;
						v::m::Run(in, out);
						check(state == v::m_state_t::DONE && entry == time, "and the state still moves on its command, entered at that cycle's time");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o machine", folder);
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

		[TestMethod]
		public void ABlockThatTwoMachinesListRunsWhileBothEnableIt()
		{
			Result result = Harness.Clean(
				("nodes/a/sm/m1_sm.yaml", "name: m1\nstates:\n  - name: ON\n    phase: Active\n    transitions: { T: OFF }\n    sequence:\n      - { time: 30_000_000, timeout: T }\n  - name: OFF\nphases:\n  Active: [W]\n"),
				("nodes/a/sm/m2_sm.yaml", "name: m2\nstates:\n  - name: HOLD\n    transitions: { T: GO }\n    sequence:\n      - { time: 10_000_000, timeout: T }\n  - name: GO\n    phase: Running\nphases:\n  Running: [W]\n"),
				(Node, Harness.Replace(Node, "  - block: W\n", "  - machine: m1\n  - machine: m2\n  - block: W\n")));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "\t\tif (state.m1.enabled.w && state.m2.enabled.w)\n\t\t\tW::Run(views.W_in, views.W_out);\n");
		}

		[TestMethod]
		public void ABlocksStateIsAFieldNamedInSnakeCaseUnderItsInstance()
		{
			Result result = Harness.Clean(
				("blocks/W_block.yaml", "name: W\noutputs:\n  - { name: x, type: u8 }\nstate:\n  - { name: LastCount, type: u32 }\n  - { name: GNCMode, type: u8 }\n"),
				(Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    name: HoldW\n")));
			string state = result.Files["v/model/a1/node_state.txt"];
			StringAssert.Matches(state, new System.Text.RegularExpressions.Regex(@"\nhold_w\.last_count +u32\n"));
			StringAssert.Matches(state, new System.Text.RegularExpressions.Regex(@"\nhold_w\.gnc_mode +u8\n"));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], ".HoldW_out{ state.hold_w.gnc_mode, state.hold_w.last_count, state.x_ctrl },");
		}

		private const string Peer = "nodes/b/b_node.yaml";

		[TestMethod]
		public void AShareReceiverReadsFramesAsLargeAsTheLargestItsServiceBrings()
		{
			string alone = Harness.Clean().Files["v/model/share/a_to_b_share.h"];
			StringAssert.Contains(alone, "\t\tstatic constexpr size_t SIZE = 65;\n");
			StringAssert.Contains(alone, "\t\tstatic constexpr size_t RX_SIZE = 65;\n");

			Result result = Harness.Clean(
				("share/more_share.yaml", "name: more\nperiod: 10_000_000\ndevices:\n  - { name: cycle.time, type: i64 }\n  - { name: x, type: u8 }\n"),
				("share/most_share.yaml", "name: most\nperiod: 10_000_000\ndevices:\n  - { name: cycle.time, type: i64 }\n"),
				(Node, Harness.Replace(Node, "  - { node: b1, share: a_to_b }\n", "  - { node: b1, share: a_to_b }\n  - { node: b1, share: more }\n  - { node: b1, share: most }\n")),
				(Peer, Harness.Replace(Peer, "  - { node: a1, share: a_to_b }\n", "  - { node: a1, share: a_to_b }\n  - { node: a1, share: more }\n  - { node: a1, share: most }\n")));
			foreach ((string share, int size) in (ValueTuple<string, int>[])[("a_to_b", 65), ("more", 73), ("most", 72)])
			{
				string text = result.Files[$"v/model/share/{share}_share.h"];
				StringAssert.Contains(text, $"\t\tstatic constexpr size_t SIZE = {size};\n");
				StringAssert.Contains(text, "\t\tstatic constexpr size_t RX_SIZE = 73;\n", $"{share} reads each frame its service brings as large as the largest");
			}
		}

		[TestMethod]
		public void ACommandSetRendersAloneAsItsBlockWholeReadingItsServiceAndSettingEachListedCommandsOutputByHashAndTypeCode()
		{
			const string header = "v/model/commands/a_commands.h";
			Result vehicle = Harness.Clean();
			Result alone = Harness.Alone("commands/a_commands.yaml");
			Assert.AreEqual(0, alone.Problems.Count, string.Join("\n", alone.Problems));
			Assert.AreEqual(header, alone.Alone);
			Assert.AreEqual(1, alone.Files.Count);
			Assert.IsFalse(vehicle.Files.ContainsKey(header), "a vehicle's nodes each have a block of their own, which takes the commands the node adds too");
			string text = alone.Files[header];
			StringAssert.Contains(text, "#include \"ctrl_rt/Commanding.h\"\n#include \"ctrl_rt/Error.h\"\n#include \"ctrl_rt/Frame.h\"\n#include \"ctrl_rt/Net.h\"\n#include \"ctrl_rt/Platform.h\"\n#include \"v/model/svc/s_svc.h\"\n#include <cstddef>\n#include <cstdint>\n\nnamespace");
			StringAssert.Contains(text, $"namespace v::a_commands\n{{\n\tinline constexpr Net::endpoint_t SERVICE = cmd_a;\n\n\tstruct Hash\n\t{{\n\t\tstruct cmd\n\t\t{{\n\t\t\tstatic constexpr uint64_t go = 0x{CreateBlocks.Schema.CommandHash("cmd.go"):x16}u;\n\t\t}};\n\t}};\n");
			StringAssert.Contains(text, "\tstruct Outputs\n\t{\n\t\tstruct cmd_t\n\t\t{\n\t\t\tbool& go;\n\t\t} cmd;\n\t\tuint16_t& node_id;\n\t\tuint32_t& rx_invalid;\n\t\tuint32_t& rx_rejected;\n\t\tuint32_t& rx_valid;\n\t};\n\n\tstruct Params\n\t{\n\t\tsize_t Frames;\n\t};\n");
			StringAssert.Contains(text, "\t\tRET_IF_NOT(udp<param>.Init(SERVICE, param.Frames, Control::COMMAND_SIZE), false);\n");
			StringAssert.Contains(text, "\t\tfor (size_t i = 0; i < param.Frames; i++)\n\t\t{\n");
			StringAssert.Contains(text, "\t\t\tconst Control::command_read_e read = Control::ReadCommand(udp<param>, command);\n\t\t\tif (read == Control::command_read_e::None)\n\t\t\t\tbreak;\n\t\t\tif (read == Control::command_read_e::Rejected)\n\t\t\t{\n\t\t\t\tout.rx_rejected++;\n\t\t\t\tcontinue;\n\t\t\t}\n");
			StringAssert.Contains(text, "\t\t\tif (command.node != out.node_id)\n\t\t\t\tcontinue;\n");
			StringAssert.Contains(text, "\t\t\tif (Take(command, out))\n\t\t\t\tout.rx_valid++;\n\t\t\telse\n\t\t\t\tout.rx_invalid++;\n");
			StringAssert.Contains(text, "\t\tswitch (command.hash)\n\t\t{\n\t\t\tcase Hash::cmd::go:\n\t\t\t\treturn Control::TakeCommand(command, out.cmd.go);\n\t\t\tdefault:\n\t\t\t\treturn false;\n\t\t}\n");
			StringAssert.Contains(text, "\ttemplate <Params param>\n\tinline Platform::UdpRx udp;\n\n\ttemplate <Params param>\n\tinline bool Init(const Inputs&, const Outputs& out)\n\t{\n\t\tout.node_id = Platform::GetNodeId();\n");
			StringAssert.EndsWith(text, "\t\t\t\tout.rx_invalid++;\n\t\t}\n\t}\n}\n");
			string bare = Harness.Alone("commands/b_commands.yaml").Files["v/model/commands/b_commands.h"];
			StringAssert.Contains(bare, "\tinline constexpr Net::endpoint_t SERVICE = cmd_b;\n\n\tstruct Inputs\n");
			StringAssert.Contains(bare, "\tstruct Outputs\n\t{\n\t\tuint16_t& node_id;\n\t\tuint32_t& rx_invalid;\n\t\tuint32_t& rx_rejected;\n\t\tuint32_t& rx_valid;\n\t};\n");
			StringAssert.Contains(bare, "\tinline bool Take(const Control::command_frame_t&, const Outputs&)\n\t{\n\t\treturn false;\n\t}\n");

			const string go = "  - { name: cmd.go, type: bool }\n";
			Result moded = Harness.Alone("commands/a_commands.yaml", ("commands/a_commands.yaml", Harness.Replace("commands/a_commands.yaml", "  - s_svc\n", "  - s_svc\n  - node_id_enum\n").Replace(go, go + "  - { name: cmd.to, type: node_id }\n")));
			Assert.AreEqual(0, moded.Problems.Count, string.Join("\n", moded.Problems));
			StringAssert.Contains(moded.Files[header], "\t\t\tcase Hash::cmd::to:\n\t\t\t\treturn Control::TakeCommand(command, out.cmd.to, node_id_t::last_node_id);\n");
			StringAssert.Contains(moded.Files[header], "\t\t\tbool& go;\n\t\t\tnode_id_t& to;\n");

			Harness.Fails("EvalExpressions", "command 'cmd.go.fast' sits under 'cmd.go', which is itself a command; a command sets one field, so name one of them apart", ("commands/a_commands.yaml", Harness.Replace("commands/a_commands.yaml", go, go + "  - { name: cmd.go.fast, type: bool }\n")));
			foreach (string kept in new[] { "rx_valid", "rx_invalid.count", "rx_rejected", "node_id" })
				Harness.Fails("EvalExpressions", $"command '{kept}' takes the name of an output every command set keeps, {kept.Split('.')[0]}; name it apart", ("commands/a_commands.yaml", Harness.Replace("commands/a_commands.yaml", go, go + $"  - {{ name: {kept}, type: u32 }}\n")));
			Assert.AreEqual(0, Harness.Alone("commands/a_commands.yaml", ("commands/a_commands.yaml", Harness.Replace("commands/a_commands.yaml", go, go + "  - { name: SERVICE, type: bool }\n"))).Problems.Count, "SERVICE sits beside the block's outputs, never among them, so a command may take its name");
		}

		[TestMethod]
		public void NodesThatNameOneCommandSetEachTakeItsCommandsAndTheirOwn()
		{
			Result result = Harness.Clean((Peer, Harness.Replace(Peer, "commands: b_commands", "commands: a_commands")), ("commands/b_commands.yaml", null));
			string a = result.Files["v/model/a1/a_commands.h"];
			string b = result.Files["v/model/b1/a_commands.h"];
			StringAssert.Contains(b, "namespace v::b1::a_commands\n");
			foreach (string command in new[] { "cmd.go", "cycle.time_override", "cycle.time_operator" })
			{
				string taken = $"\t\t\t\treturn Control::TakeCommand(command, out.{command});\n";
				StringAssert.Contains(a, taken);
				StringAssert.Contains(b, taken);
			}
			StringAssert.Contains(a, "out.x_override");
			Assert.IsFalse(b.Contains("x_override"), "b1 has no x to override");
		}

		[TestMethod]
		public void ANodesFieldWhoseOverrideWouldTakeTheNameOfAnOutputItsCommandsKeepIsRefused() =>
			Harness.Fails("BuildModel", "a1's command 'rx_valid.y_override' takes the name of an output every command set keeps, rx_valid; name its field apart", (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: rx_valid.y, type: u8 }\n"));

		[TestMethod]
		public void ANodesCommandBlockSetsEachOutputAsItsTypeAndRefusesWhatIsNotOne()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result result = Harness.Clean(("enum/Mode_enum.yaml", "name: Mode\nmembers:\n  - Idle\n  - Busy\n  - Done\n"),
				(Definition, "name: W\nimports:\n  - Mode_enum\noutputs:\n  - { name: x, type: u8 }\n  - { name: mode, type: Mode }\n  - { name: wide, type: f64 }\n"));
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(result.Files, folder, result.Folder);
				File.WriteAllText(Path.Combine(folder, "main.cpp"), """
					#include "v/model/a1/a_commands.h"
					#include <cstdio>
					#include <limits>

					int main()
					{
						using v::Mode_t;
						using v::a1::a_commands::Hash;
						bool go = false;
						int64_t time = 0;
						bool overrides[4] = {};
						Mode_t mode = Mode_t::Idle;
						double wide = 0.0;
						uint8_t x = 0;
						uint16_t id = 0;
						uint32_t counts[3] = {};
						const v::a1::a_commands::Outputs out = { { go }, { time, overrides[0] }, mode, overrides[1], id, counts[0], counts[1], counts[2], wide, overrides[2], x, overrides[3] };
						int failures = 0;
						const auto check = [&](const bool ok, const char* const what)
						{
							if (!ok)
							{
								printf("FAIL %s\n", what);
								failures++;
							}
						};
						const auto take = [&](const uint64_t hash, const auto value)
						{
							Control::command_frame_t frame;
							Control::PackCommand(frame, 0, hash, value, 0);
							return v::a1::a_commands::Take(frame, out);
						};

						check(take(Hash::cmd::go, true) && go, "a command its set lists");
						check(take(Hash::cycle::time_operator, int64_t{ -5 }) && time == -5, "an i64 the node adds");
						check(take(Hash::x_operator, uint8_t{ 200 }) && x == 200, "a u8");
						check(take(Hash::wide_operator, 2.5) && wide == 2.5, "a double");
						check(take(Hash::mode_operator, Mode_t::Busy) && mode == Mode_t::Busy, "an enum's member");
						check(take(Hash::mode_operator, uint32_t{ 2 }) && mode == Mode_t::Done, "an enum travels as its ordinal");
						check(take(Hash::mode_override, true) && overrides[1] && !overrides[0] && !overrides[2] && !overrides[3], "an override sets its own output alone");

						check(!take(Hash::mode_operator, uint32_t{ 3 }) && mode == Mode_t::Done, "an ordinal past the enum's members is refused");
						check(!take(Hash::x_operator, uint32_t{ 1 }) && x == 200, "a value of another type is refused");
						check(!take(Hash::wide_operator, std::numeric_limits<double>::quiet_NaN()) && wide == 2.5, "a NaN is refused");
						check(!take(1, true), "a hash the node does not take is refused");

						printf("%d failed\n", failures);
						return failures;
					}
					""");
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" main.cpp -o commands", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "commands"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void CommandsReadEveryCommandTheirServiceCarriesInACycle()
		{
			Result result = Harness.Clean(
				("commands/b_commands.yaml", "name: b_commands\nimports:\n  - s_svc\nservice: cmd_a\ncommands:\n  - { name: cmd.stop, type: bool }\n  - { name: cmd.level, type: u8 }\n"));
			StringAssert.Contains(result.Files["v/model/a1/a1.cpp"], "a_commands::Params{ 9 }");
			StringAssert.Contains(result.Files["v/model/b1/b1.cpp"], "b_commands::Params{ 9 }");
		}

		[TestMethod]
		public void BuildModelReportsASecondWriterOnceAndByTheFieldItWrites()
		{
			Result result = Harness.Run(("blocks/W2_block.yaml", "name: W2\noutputs:\n  - { name: x, type: u8 }\n"), (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: W2\n")));
			Assert.AreEqual("BuildModel", result.Failed);
			Assert.AreEqual(1, result.Problems.Count, string.Join("\n", result.Problems));
			StringAssert.Contains(result.Problems[0].ToString(), "W2_block.yaml:3: error: a1's field 'x' is written by both block W and block W2; each field has one writer");
		}

		[TestMethod]
		public void BuildModelRefusesACommandOnAFieldThatABlockWrites()
		{
			const string file = "commands/a_commands.yaml";
			(string, string) Commanding(string field, string type) => (file, Harness.Base.First(i => i.Path == file).Text + $"  - {{ name: {field}, type: {type} }}\n");
			Harness.Fails("BuildModel", "a1's field 'alarm.hot_alarmed' is written by both its commands and alarms a_alarms; each field has one writer", [.. Alarms(), Commanding("alarm.hot_alarmed", "bool")]);
			Harness.Fails("BuildModel", "a1's field 'alarm.hot_reset_previous' is written by both its commands and alarms a_alarms; each field has one writer", [.. Alarms(), Commanding("alarm.hot_reset_previous", "bool")]);
			Harness.Fails("BuildModel", "a1's field 'x_ctrl' is written by both its commands and block W; each field has one writer", Commanding("x_ctrl", "u8"));
			Harness.Fails("BuildModel", "a1's field 'commands.rx_valid' is written twice by its commands; each field has one writer", Commanding("commands.rx_valid", "u32"));
		}

		[TestMethod]
		public void BuildModelRefusesABlockThatWritesTheCountOfRejectedFrames()
		{
			(string, string) counts = ("blocks/W2_block.yaml", "name: W2\noutputs:\n  - { name: Out, type: u32 }\n");
			Harness.Fails("BuildModel", "a1's field 'commands.rx_rejected' is written by both its commands and block W2; each field has one writer",
				counts, (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: W2\n    bind:\n      Out: commands.rx_rejected\n")));
			Harness.Fails("BuildModel", "b1's field 'a1.a_to_b.rx_rejected' is written by both the share_rx block taking a_to_b from a1 and block W2; each field has one writer",
				counts, (Peer, Harness.Base.First(i => i.Path == Peer).Text + "dispatch:\n  - block: W2\n    bind:\n      Out: a1.a_to_b.rx_rejected\n"));
		}

		[TestMethod]
		public void AShareReceiverKeepsWhatItCountsOfItsFramesUnderItsSenderAndItsShare()
		{
			StringAssert.Contains(Harness.Clean().Files["v/model/b1/b1.cpp"], "\t.Rx_a1_a_to_b_out{ state.a1.a_to_b.rx_connected, state.a1.a_to_b.rx_count, state.a1.a_to_b.rx_rejected, state.a1.a_to_b.rx_stamp, state.a1.a_to_b.rx_time, state.a1.x }");
		}

		[TestMethod]
		public void BuildModelRefusesAShareDeviceNamedAsAFieldItsReceiverKeeps()
		{
			(string, string) counts = ("blocks/W2_block.yaml", "name: W2\noutputs:\n  - { name: Out, type: u32 }\n");
			(string, string) sender = (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n  - block: W2\n    bind:\n      Out: a_to_b.rx_count\n"));
			(string, string) share = ("share/a_to_b_share.yaml", Harness.Base.First(i => i.Path == "share/a_to_b_share.yaml").Text + "  - { name: a_to_b.rx_count, type: u32 }\n");
			Harness.Fails("BuildModel", "b1's field 'a1.a_to_b.rx_count' is written twice by the share_rx block taking a_to_b from a1; each field has one writer", counts, sender, share);
		}

		[TestMethod]
		public void BuildModelRefusesABlockNamedAsOneThatCtrlgenMakes()
		{
			Harness.Fails("BuildModel", "a1's block 'Commands' takes the name ctrlgen gives its commands; name it apart", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    name: Commands\n")));
			Harness.Fails("BuildModel", "a1's block 'x_mux' takes the name ctrlgen gives the override of x; name it apart", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    name: x_mux\n")));
			Harness.Fails("BuildModel", "a1's block 'Tx_a_tm' takes the name ctrlgen gives the block sending a_tm; name it apart", (Node, Harness.Replace(Node, "  - block: W\n", "  - block: W\n    name: Tx_a_tm\n")));
			Harness.Fails("BuildModel", "b1's block 'Rx_a1_a_to_b' takes the name ctrlgen gives the share_rx block taking a_to_b from a1; name it apart",
				("blocks/W2_block.yaml", "name: W2\noutputs:\n  - { name: y, type: u8 }\n"), (Peer, Harness.Base.First(i => i.Path == Peer).Text + "dispatch:\n  - block: W2\n    name: Rx_a1_a_to_b\n"));
		}

		[TestMethod]
		public void BuildModelRefusesABoundFieldThatCppCannotName()
		{
			(string, string) two = (Definition, "name: W\noutputs:\n  - { name: x, type: u8 }\n  - { name: y, type: u8 }\n");
			(string, string) Bound(string field) => (Node, Harness.Replace(Node, "  - block: W\n", $"  - block: W\n    bind:\n      y: {field}\n"));
			Harness.Fails("BuildModel", "a_node.yaml:7: error: 'g.class' is not a field's name: class is a word C++ keeps for itself", two, Bound("g.class"));
			Harness.Fails("BuildModel", "a1's fields under 'g.g' keep a group 'g' straight inside a group of the same name, which C++ does not allow; name one of them apart", two, Bound("g.g.y"));
			Harness.Clean(two, Bound("g.y.y"));
		}

		[TestMethod]
		public void BuildModelRefusesAListInsideAListInputsList()
		{
			(string, string) list = ("blocks/Q_block.yaml", "name: Q\ninputs:\n  - { name: L, type: \"u8[]\" }\noutputs:\n  - { name: q, type: u8 }\n");
			(string, string) Bound(string items) => (Node, Harness.Replace(Node, "  - block: W\n", $"  - block: W\n  - block: Q\n    bind:\n      L: {items}\n"));
			Harness.Clean(list, Bound("[x, 1]"));
			Harness.Fails("BuildModel", "a_node.yaml:8: error: block 'Q' list input 'L' takes a field or a value in each place, not a list inside its list", list, Bound("[[x, 1], [2]]"));
		}

		[TestMethod]
		public void GatherTypesRefusesAShareThatItsTwoNodesFindInTwoFiles()
		{
			string share = Harness.Base.First(i => i.Path == "share/a_to_b_share.yaml").Text;
			Result result = Harness.Run(("share/a_to_b_share.yaml", null), ("nodes/a/share/a_to_b_share.yaml", share), ("nodes/b/share/a_to_b_share.yaml", share));
			string all = string.Join("\n", result.Problems);
			Assert.AreEqual("GatherTypes", result.Failed, all);
			StringAssert.Contains(all, "share 'a_to_b' takes the name of share 'a_to_b' at ");
			StringAssert.Contains(all, Path.Combine("nodes", "a", "share", "a_to_b_share.yaml") + ":1, and the generated code declares both in the one namespace; name one of them apart");
		}

		[TestMethod]
		public void CheckModelNamesBothMessagesWhoseFramesNoNodeCouldTellApart()
		{
			Harness.Fails("CheckModel", "b_tm_telem.yaml:1: error: a1's a_tm and b_tm carry the same devices, so no node can tell their frames apart",
				("telem/b_tm_telem.yaml", Harness.Replace(Telemetry, "name: a_tm\n", "name: b_tm\n")), (Node, Harness.Base.First(i => i.Path == Node).Text + "  - b_tm\n"));
		}

		[TestMethod]
		public void ANodeTakesAnImportFromItsOwnImportsFolderAndIsRefusedOneTheModelHasToo()
		{
			(string, string) gain = (Definition, "name: W\nparams:\n  - { name: Gain, type: u8, default: 1 }\noutputs:\n  - { name: x, type: u8 }\n");
			(string, string) node = (Node, Harness.Replace(Node, "name: a\n", "name: a\nimports:\n  - k_const\n").Replace("  - block: W\n", "  - block: W\n    bind:\n      Gain: K\n"));
			(string, string) own = ("nodes/a/imports/k_const.yaml", "constants:\n  K: 7\n");
			StringAssert.Contains(Harness.Clean(gain, node, own).Files["v/model/a1/a1.cpp"], "W::Params{ 7u }");
			Harness.Fails("FindDeps", "a_node.yaml:3: error: import 'k_const' is both ", gain, node, own, ("imports/k_const.yaml", "constants:\n  K: 2\n"));
			Harness.Fails("FindDeps", "and this file sees the two; no file hides another, so name one of them apart", gain, node, own, ("../imports/k_const.yaml", "constants:\n  K: 2\n"));
		}

		[TestMethod]
		public void CreateBlocksRefusesAShareDeviceNamedAsWhatItsReceiverCounts()
		{
			string share = Harness.Base.First(i => i.Path == "share/a_to_b_share.yaml").Text;
			Harness.Fails("CreateBlocks", "a_to_b_share.yaml:5: error: a_to_b's device 'rx_rejected' takes a name its receiver keeps for what it counts, rx_count, rx_time, rx_stamp, rx_connected and rx_rejected; name it apart", ("share/a_to_b_share.yaml", share + "  - { name: rx_rejected, type: u8 }\n"));
			Harness.Fails("CreateBlocks", "a_to_b's device 'rx_time.last' takes a name its receiver keeps for what it counts, rx_count, rx_time, rx_stamp, rx_connected and rx_rejected; name it apart", ("share/a_to_b_share.yaml", share + "  - { name: rx_time.last, type: u8 }\n"));
		}

		[TestMethod]
		public void EveryGeneratedFileBeginsWithTheBannerThatLetsAStaleOneBeRemoved()
		{
			(string, string)[] changes = [.. Machine(), ("svc/s_svc.yaml", Harness.Replace("svc/s_svc.yaml", "port: 5001 }", "port: 5001, limit: show }"))];
			Result result = Harness.Clean(changes);
			Assert.IsTrue(result.Files.ContainsKey("v/model/a1/m.dot"));
			Assert.IsTrue(result.Files.ContainsKey("v/model/budget.txt"));
			foreach ((string path, string text) in result.Files)
				StringAssert.StartsWith(text, Phases.Emit.Banner + "\n", path);
		}

		[TestMethod]
		public void FindDepsRefusesALinkUnderBlocksThatLeadsBackUp()
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-" + Guid.NewGuid().ToString("N"));
			try
			{
				foreach ((string path, string text) in Harness.Base)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path)));
					File.WriteAllText(Path.Combine(folder, path), text);
				}
				try
				{
					Directory.CreateSymbolicLink(Path.Combine(folder, "blocks", "up"), folder);
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					Assert.Inconclusive("no links here");
				}
				Result result = Pipeline.Run(Path.Combine(folder, "v_manifest.yaml"), "v", null, null, null);
				string all = string.Join("\n", result.Problems);
				Assert.AreEqual("FindDeps", result.Failed, all);
				StringAssert.Contains(all, "a folder that holds it; a link under blocks/ may not lead back up, since the search for blocks would never end");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void TheProgramExitsWith2OnACommandLineItCannotUse()
		{
			Assert.AreEqual(2, Program.Main(["v_manifest.yaml", "-o", "out"]));
			Assert.AreEqual(2, Program.Main(["v_manifest.yaml", "-o", "out", "-n", "v", "--nope"]));
			Assert.AreEqual(2, Program.Main(["v_manifest.yaml", "-o", "out", "-n", "class"]));
			Assert.AreEqual(2, Program.Main(["v_manifest.yaml", "-o", "out", "-n", "std"]));
		}

		[TestMethod]
		public void AFileUnderNoManifestRendersUnderItsFoldersNameAndAFolderNamedNoPlainNameIsRefused()
		{
			string top = Path.Combine(Path.GetTempPath(), "ctrlgen-folder-" + Guid.NewGuid().ToString("N"));
			try
			{
				foreach (string name in new[] { "bench-1.2", "has space" })
				{
					Directory.CreateDirectory(Path.Combine(top, name));
					File.WriteAllText(Path.Combine(top, name, "a_const.yaml"), "constants:\n  Cold: 1\n");
				}
				Result plain = Pipeline.Run(Path.Combine(top, "bench-1.2", "a_const.yaml"), "v", null, null, null);
				Assert.AreEqual(0, plain.Problems.Count, string.Join("\n", plain.Problems));
				Assert.AreEqual("v/bench-1.2", plain.Folder);
				Assert.AreEqual("v/bench-1.2/a_const.h", plain.Alone);

				Result spaced = Pipeline.Run(Path.Combine(top, "has space", "a_const.yaml"), "v", null, null, null);
				Assert.AreEqual("FindDeps", spaced.Failed);
				StringAssert.Contains(string.Join("\n", spaced.Problems), "the model's folder 'has space' names the folder its code goes in, under the namespace's, so it is a plain name");
			}
			finally
			{
				Directory.Delete(top, true);
			}
		}

		private static string Text(string path) => Harness.Base.First(i => i.Path == path).Text;

		private static (string, string)[] Shared(params string[] paths) => [.. paths.SelectMany(i => new[] { (i, (string)null), ("../" + i, Text(i)) })];

		private static readonly string[] Common =
		[
			"blocks/Cycle_block.yaml", "blocks/Mux_block.yaml", "blocks/W_block.yaml", "svc/s_svc.yaml", "share/a_to_b_share.yaml", "telem/a_tm_telem.yaml", "commands/a_commands.yaml",
			"commands/b_commands.yaml", "imports/node_id_enum.yaml"
		];

		[TestMethod]
		public void AVehicleTakesAnyKindOfFileFromItsCompanyAndKeepsItsOwnCopyOfWhatItRenders()
		{
			Result own = Harness.Clean();
			Result result = Harness.Clean(Shared(Common));
			Assert.IsTrue(result.Files.Keys.All(i => i.StartsWith("v/model/", StringComparison.Ordinal)), string.Join(" ", result.Files.Keys));
			foreach (string path in Common.Where(i => !i.StartsWith("commands/", StringComparison.Ordinal)))
			{
				string header = path.Replace(".yaml", ".h");
				Assert.IsFalse(result.Files.ContainsKey($"v/model/{header}"), header);
				Assert.AreEqual(own.Files[$"v/model/{header}"].Replace("v/model/", "v/"), result.Files[$"v/model/v/{header}"], header);
			}
			foreach (string header in new[] { "v/model/a1/a_commands.h", "v/model/b1/b_commands.h" })
				Assert.AreEqual(own.Files[header].Replace("v/model/", "v/"), result.Files[header], "a command set of the company's is rendered by the node that takes it, with the node");
			StringAssert.Contains(result.Files["v/model/v/blocks/instances/Cycle_block.h"], "#include \"v/blocks/Cycle_block.h\"");
			StringAssert.Contains(result.Files["v/model/a1/a1.h"], "#include \"v/blocks/W_block.h\"");
		}

		[TestMethod]
		public void AFileSeesNothingBelowItsLevelNorBesideIt()
		{
			(string, string) constants = ("imports/k_const.yaml", "constants:\n  K: 2\n");
			(string, string)[] block = [(Definition, null), ("../blocks/W_block.yaml", "name: W\nimports:\n  - k_const\noutputs:\n  - { name: x, type: u8 }\n")];
			Harness.Clean([.. block, ("../imports/k_const.yaml", "constants:\n  K: 2\n")]);
			Harness.Fails("FindDeps", "W_block.yaml:3: error: import 'k_const' would be k_const.yaml in const/ or imports/ of ", [.. block, constants]);
			Harness.Fails("FindDeps", $"{Path.Combine("model", "imports", "k_const.yaml")} is seen only by the files of ", [.. block, constants]);

			(string, string) importing = (Node, Harness.Replace(Node, "name: a\n", "name: a\nimports:\n  - k_const\n"));
			Harness.Fails("FindDeps", $"{Path.Combine("nodes", "b", "imports", "k_const.yaml")} is seen only by the files of ", importing, ("nodes/b/imports/k_const.yaml", "constants:\n  K: 2\n"));
			Harness.Fails("FindDeps", "import 'k_const' would be", importing, ("../other/imports/k_const.yaml", "constants:\n  K: 2\n"), ("../other/o_manifest.yaml", "vehicle: o\nnodes: []\n"));
		}

		[TestMethod]
		public void AVehicleIsRefusedABlockItsCompanyHasByTheSameNameButNotOneAnotherVehicleHas()
		{
			Harness.Fails("FindDeps", "no two blocks share a name", ("../blocks/deep/W_block.yaml", Text(Definition)));
			Harness.Clean(("../other/blocks/W_block.yaml", Text(Definition)), ("../other/o_manifest.yaml", "vehicle: o\nnodes: []\n"));
		}

		[TestMethod]
		public void AVehicleRunsANodeOfItsCompanysAndItsManifestGivesThatNodeTheVehiclesOwnBlocks()
		{
			(string, string)[] company =
			[
				.. Shared("blocks/Cycle_block.yaml", "blocks/Mux_block.yaml", "svc/s_svc.yaml", "share/a_to_b_share.yaml", "nodes/b/b_node.yaml"),
				("commands/b_commands.yaml", null), ("../nodes/b/commands/b_commands.yaml", Text("commands/b_commands.yaml"))
			];
			Result result = Harness.Clean(company);
			StringAssert.Contains(result.Files["v/model/b1/b1.h"], "#include \"v/model/b1/b_commands.h\"");
			Assert.IsTrue(result.Files.ContainsKey("v/model/b1/b_commands.h"));

			(string, string) v = ("blocks/V_block.yaml", "name: V\noutputs:\n  - { name: y, type: u8 }\n");
			Result added = Harness.Clean([.. company, v, ("v_manifest.yaml", Harness.Replace("v_manifest.yaml", "    name: b1\n", "    name: b1\n    dispatch:\n      - block: V\n"))]);
			StringAssert.Contains(added.Files["v/model/b1/b1.h"], "#include \"v/model/blocks/V_block.h\"");
			Harness.Fails("FindDeps", "b_node.yaml:7: error: block 'V' would be V_block.yaml in blocks/ of ", [.. company, v, ("../nodes/b/b_node.yaml", Text("nodes/b/b_node.yaml") + "dispatch:\n  - block: V\n")]);
			Harness.Fails("FindDeps", "node 'b' is both ", [.. company, ("nodes/b/b_node.yaml", Text("nodes/b/b_node.yaml"))]);
		}

		[TestMethod]
		public void ACompanysFileRendersAloneAtItsPlaceInTheCompanyAsItsVehiclesCopy()
		{
			(string, string)[] company =
			[
				.. Shared(Common.Where(i => i != Definition).ToArray()), .. Shared("nodes/b/b_node.yaml"), (Definition, null), ("../blocks/deep/down/W_block.yaml", Text(Definition)),
				("../commands/b_commands.yaml", null), ("../nodes/b/commands/b_commands.yaml", Text("commands/b_commands.yaml"))
			];
			Result vehicle = Harness.Clean(company);
			foreach ((string file, string service) in new[] { ("blocks/deep/down/W_block", null), ("svc/s_svc", null), ("telem/a_tm_telem", null), ("share/a_to_b_share", "a1_to_b1") })
			{
				Result alone = Harness.Rides($"../{file}.yaml", service, company);
				Assert.AreEqual(0, alone.Problems.Count, string.Join("\n", alone.Problems));
				Assert.AreEqual($"v/{file}.h", alone.Alone);
				Assert.AreEqual(vehicle.Files[$"v/model/v/{file}.h"], alone.Files[alone.Alone], file);
			}
			Assert.AreEqual("v/nodes/b/commands/b_commands.h", Harness.Rides("../nodes/b/commands/b_commands.yaml", null, company).Alone);
		}

		[TestMethod]
		public void WhatAVehicleTakesFromItsCompanyCompilesAndIsRemovedOnceItNoLongerDoes()
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-company-" + Guid.NewGuid().ToString("N"));
			try
			{
				Result shared = Harness.Clean(Shared(Common));
				Phases.Emit.Save(shared.Files, folder, shared.Folder);
				string other = Path.Combine(folder, "v", "other", "v", "blocks", "W_block.h");
				Directory.CreateDirectory(Path.GetDirectoryName(other));
				File.WriteAllText(other, shared.Files["v/model/v/blocks/W_block.h"]);
				if (Harness.Has("g++"))
				{
					foreach (string node in new[] { "a1", "b1" })
					{
						(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{Path.Combine(folder, "v", "model")}\" -I \"{folder}\" \"{Path.Combine(folder, "v", "model", node, node + ".cpp")}\"", folder);
						Assert.AreEqual(0, exit, output);
					}
				}
				Result own = Harness.Clean();
				Phases.Emit.Save(own.Files, folder, own.Folder);
				Assert.IsFalse(Directory.Exists(Path.Combine(folder, "v", "model", "v")));
				Assert.IsTrue(File.Exists(other));
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}
		}
	}
}
