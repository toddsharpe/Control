using System;
using System.IO;
using System.Linq;

namespace ctrlgen.tests
{
	[TestClass]
	public class TargetTest
	{
		private static readonly string Tests = Path.Combine(Harness.Root, "tools", "ctrlgen.tests");

		private static Result Generate()
		{
			Result result = Pipeline.Run(Path.Combine(Tests, "target", "model", "rocket_manifest.yaml"), "demo", null, null);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			return result;
		}

		private static Result Packed()
		{
			string source = Path.Combine(Tests, "target", "model");
			string model = Path.Combine(Path.GetTempPath(), "ctrlgen-model-" + Guid.NewGuid().ToString("N"));
			try
			{
				foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
				{
					string copy = Path.Combine(model, Path.GetRelativePath(source, file));
					Directory.CreateDirectory(Path.GetDirectoryName(copy));
					bool message = file.EndsWith("_telem.yaml") || file.EndsWith("_share.yaml");
					File.WriteAllText(copy, File.ReadAllText(file).TrimEnd('\n') + (message ? "\npack_bools: true\n" : "\n"));
				}
				Result result = Pipeline.Run(Path.Combine(model, "rocket_manifest.yaml"), "demo", null, null);
				Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
				return result;
			}
			finally
			{
				Directory.Delete(model, true);
			}
		}

		private static string Write(Result result)
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			Phases.Emit.Save(result.Files, folder, true);
			return folder;
		}

		[TestMethod]
		public void TheTargetModelGeneratesTheTargetFilesByteForByte()
		{
			Result result = Generate();
			string target = Path.Combine(Tests, "target");
			string[] expected = Directory.GetFiles(Path.Combine(target, "demo"), "*", SearchOption.AllDirectories);
			Assert.IsTrue(expected.Length > 20);
			foreach (string file in expected)
			{
				string path = Path.GetRelativePath(target, file).Replace('\\', '/');
				Assert.IsTrue(result.Files.ContainsKey(path), $"{path} is not generated");
				Assert.AreEqual(File.ReadAllText(file), result.Files[path], $"{path} differs from the target");
			}
		}

		[TestMethod]
		public void EachPhysicalNodeGetsAProgramHeaderNamingItsNodeAndItsTasksAndATaskGetsNone()
		{
			Result result = Generate();
			foreach (string node in new[] { "fc1", "fc_gnc1", "motor1", "motor2", "pad1", "pyro1" })
			{
				StringAssert.Contains(result.Files[$"demo/{node}/Program.h"], $"using node_t = ::demo::{node}::Node;");
				StringAssert.Contains(result.Files[$"demo/{node}/Program.h"], $"inline constexpr const char* NAME = ::demo::{node}::NAME;");
			}
			StringAssert.Contains(result.Files["demo/fc1/Program.h"], "#include \"demo/fc1/fc_ctrl/fc_ctrl.h\"");
			StringAssert.Contains(result.Files["demo/fc1/Program.h"], "using tasks_t = std::tuple<::demo::fc1::fc_ctrl::Node>;");
			StringAssert.Contains(result.Files["demo/pyro1/Program.h"], "using tasks_t = std::tuple<>;");
			Assert.IsFalse(result.Files.Keys.Any(i => i.StartsWith("demo/fc1/fc_ctrl") && i.EndsWith("Program.h")));
		}

		[TestMethod]
		public void EachEndOfASharedServiceOpensItByNameAndTheReceiverDropsWhatWasPublishedBefore()
		{
			Result result = Generate();
			const string open = "RET_IF_NOT(link<param.Service>.Init(param.Service), false);";
			string share = result.Files["demo/share/fc_to_fc_gnc_share.h"];
			StringAssert.Contains(share, "using fc_to_fc_gnc = Control::Shared<::demo::Message::fc_to_fc_gnc>;");
			string runtime = File.ReadAllText(Path.Combine(Harness.Root, "inc", "runtime", "Share.h"));
			StringAssert.Contains(runtime, open + "\n\t\t\t\treturn true;");
			StringAssert.Contains(runtime, open + "\n\t\t\t\tlink<param.Service>.Take();\n\t\t\t\treturn true;");
			StringAssert.Contains(result.Files["demo/svc/services_svc.h"], "inline constexpr char fc1_to_fc_gnc1[] = \"demo.fc1_to_fc_gnc1\";");
			Assert.IsFalse(share.Contains("Udp") || share.Contains("endpoint_t"));
			StringAssert.Contains(result.Files["demo/fc1/fc1.cpp"], "::demo::Share::fc_to_fc_gnc::Tx::Params{ ::demo::fc1::NODE_ID, ::demo::Service::fc1_to_fc_gnc1 }");
			StringAssert.Contains(result.Files["demo/fc_gnc1/fc_gnc1.cpp"], "::demo::Share::fc_to_fc_gnc::Rx::Params{ ::demo::Service::fc1_to_fc_gnc1 }");
		}

		[TestMethod]
		public void EachBoolTakesAByteOfItsOwnAfterEveryOtherDeviceUnlessItsFileSetsPackBools()
		{
			const string share = "demo/share/pyro_to_fc_share.h";
			const string telemetry = "demo/nodes/pyro/telem/pyro_telemetry_telem.h";
			Result result = Generate();
			StringAssert.Contains(result.Files[share], ";bool:igniter.continuity;bool:igniter.fired\"");
			StringAssert.Contains(result.Files[share], "static constexpr size_t SIZE = 70;");
			StringAssert.Contains(result.Files[share], "Control::Put(&payload[4], in.igniter.continuity);\n\t\t\tControl::Put(&payload[5], in.igniter.fired);");
			StringAssert.Contains(result.Files[share], "Control::Get(&payload[4], out.igniter.continuity);\n\t\t\tControl::Get(&payload[5], out.igniter.fired);");
			Assert.IsFalse(result.Files.Values.Any(i => i.Contains("PutBit(") || i.Contains("GetBit(")));
			StringAssert.Contains(result.Files[telemetry], "Pack(Control::part_t<4>, ");

			Result packed = Packed();
			StringAssert.Contains(packed.Files[share], ";b:igniter.continuity;b:igniter.fired\"");
			StringAssert.Contains(packed.Files[share], "static constexpr size_t SIZE = 69;");
			StringAssert.Contains(packed.Files[share], "Control::PutBit(&payload[4], 0, in.igniter.continuity);\n\t\t\tControl::PutBit(&payload[4], 1, in.igniter.fired);");
			StringAssert.Contains(packed.Files[share], "Control::GetBit(&payload[4], 0, out.igniter.continuity);\n\t\t\tControl::GetBit(&payload[4], 1, out.igniter.fired);");
			StringAssert.Contains(packed.Files[telemetry], "Pack(Control::part_t<3>, ");
			Assert.IsFalse(packed.Files[telemetry].Contains("Pack(Control::part_t<4>, "));
		}

		[TestMethod]
		public void EverySourceCompilesAgainstTheStandInRuntimeWhenEveryMessagePacksItsBools()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			Result packed = Packed();
			Assert.IsTrue(packed.Files.Values.Any(i => i.Contains("PutBit(")) && packed.Files.Values.Any(i => i.Contains("GetBit(")));
			string folder = Write(packed);
			try
			{
				foreach (string source in Directory.GetFiles(folder, "*.cpp", SearchOption.AllDirectories))
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only -I \"{Tests}\" -I \"{folder}\" \"{source}\"", folder);
					Assert.AreEqual(0, exit, $"{Path.GetRelativePath(folder, source)}:\n{output}");
				}
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void TheStandInRuntimeIsTheRuntimesOwnHeadersButForItsPlatform()
		{
			string runtime = Path.Combine(Harness.Root, "inc", "runtime");
			string[] headers = Directory.GetFiles(runtime, "*.h").Select(Path.GetFileName).Order().ToArray();
			CollectionAssert.AreEqual(headers, Directory.GetFiles(Path.Combine(Tests, "runtime"), "*.h").Select(Path.GetFileName).Order().ToArray());
			foreach (string header in headers.Where(i => i != "Platform.h"))
				Assert.AreEqual(File.ReadAllText(Path.Combine(runtime, header)), File.ReadAllText(Path.Combine(Tests, "runtime", header)), $"{header} differs from the runtime's");
		}

		[TestMethod]
		public void SavingRemovesAFileGeneratedBeforeAndNoLongerAndLeavesAHandWrittenOne()
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				string text = Phases.Emit.Banner + "\nint x;\n";
				Phases.Emit.Save(new() { ["v/a.h"] = text, ["v/old/b.h"] = text, ["v/old/c.cpp"] = text }, folder, true);
				File.WriteAllText(Path.Combine(folder, "v", "mine.h"), "int mine;\n");
				(int written, int removed) = Phases.Emit.Save(new() { ["v/a.h"] = text }, folder, true);
				Assert.AreEqual(0, written);
				Assert.AreEqual(2, removed);
				Assert.IsTrue(File.Exists(Path.Combine(folder, "v", "a.h")));
				Assert.IsTrue(File.Exists(Path.Combine(folder, "v", "mine.h")));
				Assert.IsFalse(Directory.Exists(Path.Combine(folder, "v", "old")));
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void SavingOneFileAloneRemovesNothing()
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				string text = Phases.Emit.Banner + "\nint x;\n";
				Phases.Emit.Save(new() { ["v/a.h"] = text, ["v/old/b.h"] = text }, folder, true);
				(int written, int removed) = Phases.Emit.Save(new() { ["v/a.h"] = text + "int y;\n" }, folder, false);
				Assert.AreEqual(1, written);
				Assert.AreEqual(0, removed);
				Assert.IsTrue(File.Exists(Path.Combine(folder, "v", "old", "b.h")));
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void EachFileThatRendersAloneRendersTheOneFileItsVehicleHas()
		{
			Result vehicle = Generate();
			string model = Path.Combine(Tests, "target", "model");
			string[] alone = Directory.GetFiles(model, "*.yaml", SearchOption.AllDirectories).Where(i => Phases.Lower.Alone.Contains(Phases.FindDeps.KindOf(Path.GetFileName(i)))).ToArray();
			foreach (string kind in Phases.Lower.Alone.Where(i => i != "enum"))
				Assert.IsTrue(alone.Any(i => Phases.FindDeps.KindOf(Path.GetFileName(i)) == kind), $"the target model has no {kind} file");
			var routes = vehicle.Vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source is CreateBlocks.SendBlock { Peer: not null } send ? send : null).Where(i => i != null).ToList();
			foreach (string file in alone)
			{
				string service = routes.FirstOrDefault(i => Path.GetFullPath(i.Message.File) == file)?.Service.Name;
				Assert.AreEqual(Phases.FindDeps.KindOf(Path.GetFileName(file)) == "share", service != null, file);
				Result result = Pipeline.Run(file, "demo", service, null);
				Assert.AreEqual(0, result.Problems.Count, $"{file}:\n{string.Join("\n", result.Problems)}");
				Assert.AreEqual(1, result.Files.Count, file);
				Assert.IsTrue(vehicle.Files.ContainsKey(result.Alone), $"{file} renders {result.Alone}, which its vehicle has not");
				Assert.AreEqual(vehicle.Files[result.Alone], result.Files[result.Alone], $"{file} alone differs from {result.Alone} in its vehicle");
			}
		}

		[TestMethod]
		public void AFileThatTakesItsShapeFromItsNodeIsRefusedAloneWithWhy()
		{
			string model = Path.Combine(Tests, "target", "model");
			(string File, string Why)[] refused =
			[
				(Path.Combine(model, "nodes", "pyro", "sm", "seq_sm.yaml"), "machine seq reads fields whose types its node gives"),
				(Path.Combine(model, "nodes", "fc", "alarms", "fc_alarms.yaml"), "fc_alarms compares fields whose types its node gives"),
				(Path.Combine(model, "nodes", "fc", "commands", "fc_commands.yaml"), "a command set renders nothing of its own"),
				(Path.Combine(model, "nodes", "fc", "fc_node.yaml"), "a node renders as part of its vehicle"),
				(Path.Combine(model, "nodes", "fc", "task", "fc_ctrl_task.yaml"), "a task renders as part of its vehicle")
			];
			foreach ((string file, string why) in refused)
			{
				Result result = Pipeline.Run(file, "demo", null, null);
				Assert.AreEqual("FindDeps", result.Failed, file);
				StringAssert.Contains(string.Join("\n", result.Problems), why);
			}
		}

		[TestMethod]
		public void AServicesFileRendersAnEndpointForEachServiceWithAnAddressAndTheNameOfEachSharedOne()
		{
			Result result = Pipeline.Run(Path.Combine(Tests, "target", "model", "svc", "services_svc.yaml"), "demo", null, null);
			Assert.AreEqual("demo/svc/services_svc.h", result.Alone);
			string text = result.Files[result.Alone];
			StringAssert.Contains(text, "namespace demo::Service\n{\n\tinline constexpr Net::endpoint_t telem_general = { Net::ipv4_addr_t(239, 255, 47, 2), 47201 };\n");
			StringAssert.Contains(text, "\tinline constexpr char fc1_to_fc_gnc1[] = \"demo.fc1_to_fc_gnc1\";\n");
			Assert.AreEqual(21, text.Split('\n').Count(i => i.StartsWith("\tinline constexpr ")));
		}

		[TestMethod]
		public void EachPhysicalNodeOfAKindRunsTheOneCalcItsFileRendersUnderItsOwnNameAndService()
		{
			Result result = Generate();
			Assert.IsFalse(result.Files.Keys.Any(i => i.Contains("/Tx_") || i.Contains("/Rx_") || i.Contains("/link/") || i.Contains("/message/")));
			foreach (string motor in new[] { "motor1", "motor2" })
			{
				string source = result.Files[$"demo/{motor}/{motor}.cpp"];
				StringAssert.Contains(source, $"::demo::motor::Telemetry::motor_telemetry::Run<::demo::motor::Telemetry::motor_telemetry::Params{{ ::demo::{motor}::NODE_ID }}>(views.Tx_motor_telemetry_in, views.Tx_motor_telemetry_out);");
				StringAssert.Contains(source, $"::demo::Share::fc_to_motor::Rx::Run<::demo::Share::fc_to_motor::Rx::Params{{ static_cast<Control::node_id_t>(::demo::node_id::fc1), ::demo::Service::fc1_to_{motor} }}>(views.Rx_fc1_fc_to_motor_in, views.Rx_fc1_fc_to_motor_out);");
				StringAssert.Contains(source, $"::demo::Share::motor_to_fc::Tx::Run<::demo::Share::motor_to_fc::Tx::Params{{ ::demo::{motor}::NODE_ID, ::demo::Service::{motor}_to_fc1 }}>(views.Tx_fc1_motor_to_fc_in, views.Tx_fc1_motor_to_fc_out);");
			}
		}

		[TestMethod]
		public void ACommandsTableEntryCountsAnEnumsMembersAndItsListingNamesThemAndATypedefsPrimitive()
		{
			Result result = Generate();
			const string command = "alarm.armed_unhealthy_1_value2_operator";
			StringAssert.Contains(result.Files["demo/fc1/fc1.cpp"], $"\t\t{{ 0x{CreateBlocks.Schema.CommandHash(command):x16}u, state.{command}, 10u }},\n");
			StringAssert.Contains(result.Files["demo/fc1/node_commands.txt"], $"\n{command}  u32  Init Pad Ready Armed Ignition Boost Coast Descent Landed Abort\n");
			StringAssert.Matches(result.Files["demo/fc_gnc1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"\nnav\.altitude_operator +f32\n"));
			StringAssert.Contains(result.Files["demo/fc_gnc1/fc_gnc1.h"], "::demo::meters altitude_operator;");
		}

		[TestMethod]
		public void EveryGeneratedSourceCompilesAgainstTheStandInRuntime()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Write(Generate());
			try
			{
				foreach (string source in Directory.GetFiles(folder, "*.cpp", SearchOption.AllDirectories))
				{
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only -I \"{Tests}\" -I \"{folder}\" \"{source}\"", folder);
					Assert.AreEqual(0, exit, $"{Path.GetRelativePath(folder, source)}:\n{output}");
				}
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void Pyro1RunsItsScenarioAsGenerated()
		{
			if (!Harness.Has("g++"))
				Assert.Inconclusive("no g++");
			string folder = Write(Generate());
			try
			{
				string sources = string.Join(" ", Directory.GetFiles(Path.Combine(folder, "demo", "pyro1"), "*.cpp").Append(Path.Combine(Tests, "scenario", "pyro1.cpp")).Select(i => $"\"{i}\""));
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -I \"{Tests}\" -I \"{folder}\" {sources} -o scenario", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "scenario"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}
	}
}
