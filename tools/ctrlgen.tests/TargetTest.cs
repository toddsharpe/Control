using System;
using System.Collections.Generic;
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
			Result result = Pipeline.Run(Path.Combine(Tests, "target", "model", "rocket_manifest.yaml"), "demo", null, null, null);
			Assert.AreEqual(0, result.Problems.Count, string.Join("\n", result.Problems));
			return result;
		}

		private static string Write(Result result)
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			Phases.Emit.Save(result.Files, folder, result.Folder);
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
				StringAssert.Contains(result.Files[$"demo/model/{node}/Program.h"], $"using node_t = ::demo::{node}::Node;");
			}
			StringAssert.Contains(result.Files["demo/model/fc1/Program.h"], "#include \"demo/model/fc1/fc_ctrl/fc_ctrl.h\"");
			StringAssert.Contains(result.Files["demo/model/fc1/Program.h"], "using tasks_t = std::tuple<::demo::fc1::fc_ctrl::Node>;");
			StringAssert.Contains(result.Files["demo/model/pyro1/Program.h"], "using tasks_t = std::tuple<>;");
			Assert.IsFalse(result.Files.Keys.Any(i => i.StartsWith("demo/model/fc1/fc_ctrl") && i.EndsWith("Program.h")));
		}

		[TestMethod]
		public void EachEndOfASharedServiceOpensItByNameAndTheReceiverKnowsItsSenderAsOverASocket()
		{
			Result result = Generate();
			string share = result.Files["demo/model/share/fc_to_fc_gnc_share.h"];
			StringAssert.Contains(share, "using fc_to_fc_gnc = Control::Share<::demo::Message::fc_to_fc_gnc, Control::Memory>;");
			StringAssert.Contains(share, "\t\t\tbool& rx_connected;\n\t\t\tuint32_t& rx_count;\n\t\t\tuint32_t& rx_rejected;\n\t\t\tint64_t& rx_stamp;\n\t\t\tint64_t& rx_time;\n\t\t};\n");
			StringAssert.Contains(result.Files["demo/model/svc/services_svc.h"], "inline constexpr char fc1_to_fc_gnc1[] = \"demo.fc1_to_fc_gnc1\";");
			Assert.IsFalse(share.Contains("Udp") || share.Contains("endpoint_t"));
			StringAssert.Contains(result.Files["demo/model/fc1/fc1.cpp"], "::demo::Share::fc_to_fc_gnc::Tx::Params{ ::demo::fc1::NODE_ID, ::demo::Service::fc1_to_fc_gnc1 }");
			StringAssert.Contains(result.Files["demo/model/fc_gnc1/fc_gnc1.cpp"], "::demo::Share::fc_to_fc_gnc::Rx::Params{ static_cast<Control::node_id_t>(::demo::node_id::fc1), ::demo::Service::fc1_to_fc_gnc1 }");
			StringAssert.Contains(result.Files["demo/model/fc_gnc1/fc_gnc1.cpp"], "state.fc1.fc_to_fc_gnc.rx_rejected");
		}

		[TestMethod]
		public void EachBoolTakesAByteOfItsOwnAfterEveryOtherDevice()
		{
			const string share = "demo/model/share/pyro_to_fc_share.h";
			const string telemetry = "demo/model/nodes/pyro/telem/pyro_telemetry_telem.h";
			Result result = Generate();
			StringAssert.EndsWith(result.Vehicle.Messages.Single(i => i.Name == "pyro_to_fc").Schema, ";bool:igniter.continuity;bool:igniter.fired");
			StringAssert.Contains(result.Files[share], "static constexpr size_t SIZE = 70;");
			StringAssert.Contains(result.Files[share], "Control::Put(&payload[4], in.igniter.continuity);\n\t\t\tControl::Put(&payload[5], in.igniter.fired);");
			StringAssert.Contains(result.Files[share], "Control::Get(&payload[4], out.igniter.continuity);\n\t\t\tControl::Get(&payload[5], out.igniter.fired);");
			StringAssert.StartsWith(result.Vehicle.Messages.Single(i => i.Name == "pyro_telemetry_4").Schema, "bool:");
			Assert.IsTrue(result.Vehicle.Messages.Where(i => i.Name.StartsWith("pyro_telemetry_")).SelectMany(i => i.Devices).SkipWhile(i => !i.Type.IsBool).All(i => i.Type.IsBool), "every bool comes after every other device, in the last telemetries of the split");
			StringAssert.Contains(result.Files[telemetry], "\tstruct pyro_telemetry_4\n\t{\n");
		}

		[TestMethod]
		public void TheStandInRuntimeIsItsPlatformAloneSoEveryOtherHeaderIsTheRuntimesOwn()
		{
			CollectionAssert.AreEqual(new[] { "Platform.h" }, Directory.GetFiles(Path.Combine(Tests, "ctrl_rt")).Select(Path.GetFileName).ToArray());
		}

		[TestMethod]
		public void SavingRemovesAFileGeneratedBeforeAndNoLongerAndLeavesAHandWrittenOne()
		{
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				string text = Phases.Emit.Banner + "\nint x;\n";
				Phases.Emit.Save(new() { ["v/a.h"] = text, ["v/old/b.h"] = text, ["v/old/c.cpp"] = text }, folder, "v");
				File.WriteAllText(Path.Combine(folder, "v", "mine.h"), "int mine;\n");
				(int written, int removed) = Phases.Emit.Save(new() { ["v/a.h"] = text }, folder, "v");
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
		public void AModelsCodeGoesUnderItsFolderInTheNamespacesAndSavingItLeavesAnotherModelsBesideIt()
		{
			Result vehicle = Generate();
			Assert.AreEqual("demo/model", vehicle.Folder);
			Assert.IsTrue(vehicle.Files.Keys.All(i => i.StartsWith("demo/model/", StringComparison.Ordinal)), string.Join(" ", vehicle.Files.Keys.Where(i => !i.StartsWith("demo/model/", StringComparison.Ordinal))));
			Result single = Pipeline.Run(Path.Combine(Harness.Root, "src", "nighthawk", "singles", "fins_const.yaml"), "demo", null, null, null);
			Assert.AreEqual(0, single.Problems.Count, string.Join("\n", single.Problems));
			Assert.AreEqual("demo/singles/fins_const.h", single.Alone);
			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-gen-" + Guid.NewGuid().ToString("N"));
			try
			{
				Phases.Emit.Save(single.Files, folder, null);
				(int written, int removed) = Phases.Emit.Save(vehicle.Files, folder, vehicle.Folder);
				Assert.AreEqual(vehicle.Files.Count, written);
				Assert.AreEqual(0, removed);
				Assert.IsTrue(File.Exists(Path.Combine(folder, "demo", "singles", "fins_const.h")));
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
				Phases.Emit.Save(new() { ["v/a.h"] = text, ["v/old/b.h"] = text }, folder, "v");
				(int written, int removed) = Phases.Emit.Save(new() { ["v/a.h"] = text + "int y;\n" }, folder, null);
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
				Result result = Pipeline.Run(file, "demo", service, null, null);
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
				(Path.Combine(model, "nodes", "fc", "fc_node.yaml"), "a node renders as part of its vehicle"),
				(Path.Combine(model, "nodes", "fc", "task", "fc_ctrl_task.yaml"), "a task renders as part of its vehicle")
			];
			foreach ((string file, string why) in refused)
			{
				Result result = Pipeline.Run(file, "demo", null, null, null);
				Assert.AreEqual("FindDeps", result.Failed, file);
				StringAssert.Contains(string.Join("\n", result.Problems), why);
			}
		}

		[TestMethod]
		public void AServicesFileRendersAnEndpointForEachServiceWithAnAddressAndTheNameOfEachSharedOne()
		{
			Result result = Pipeline.Run(Path.Combine(Tests, "target", "model", "svc", "services_svc.yaml"), "demo", null, null, null);
			Assert.AreEqual("demo/model/svc/services_svc.h", result.Alone);
			string text = result.Files[result.Alone];
			StringAssert.Contains(text, "namespace demo::Service\n{\n\tinline constexpr Net::endpoint_t telem_general = { Net::ipv4_addr_t(239, 255, 47, 2), 47201 };\n");
			StringAssert.Contains(text, "\tinline constexpr char fc1_to_fc_gnc1[] = \"demo.fc1_to_fc_gnc1\";\n");
			Assert.AreEqual(20, text.Split('\n').Count(i => i.StartsWith("\tinline constexpr ")));
		}

		[TestMethod]
		public void EachPhysicalNodeOfAKindRunsTheOneCalcItsFileRendersUnderItsOwnNameAndService()
		{
			Result result = Generate();
			Assert.IsFalse(result.Files.Keys.Any(i => i.Contains("/Tx_") || i.Contains("/Rx_") || i.Contains("/link/") || i.Contains("/message/")));
			foreach (string motor in new[] { "motor1", "motor2" })
			{
				string source = result.Files[$"demo/model/{motor}/{motor}.cpp"];
				StringAssert.Contains(source, $"::demo::motor::Telemetry::motor_telemetry_0::Run<::demo::motor::Telemetry::motor_telemetry_0::Params{{ ::demo::{motor}::NODE_ID }}>(views.Tx_motor_telemetry_0_in, views.Tx_motor_telemetry_0_out);");
				StringAssert.Contains(source, $"::demo::Share::fc_to_motor::Rx::Run<::demo::Share::fc_to_motor::Rx::Params{{ static_cast<Control::node_id_t>(::demo::node_id::fc1), ::demo::Service::fc1_to_{motor} }}>(views.Rx_fc1_fc_to_motor_in, views.Rx_fc1_fc_to_motor_out);");
				StringAssert.Contains(source, $"::demo::Share::motor_to_fc::Tx::Run<::demo::Share::motor_to_fc::Tx::Params{{ ::demo::{motor}::NODE_ID, ::demo::Service::{motor}_to_fc1 }}>(views.Tx_fc1_motor_to_fc_in, views.Tx_fc1_motor_to_fc_out);");
			}
		}

		[TestMethod]
		public void ACommandsListingNamesATypedefsPrimitive()
		{
			Result result = Generate();
			StringAssert.Matches(result.Files["demo/model/fc_gnc1/node_commands.txt"], new System.Text.RegularExpressions.Regex(@"\nnav\.altitude_operator +f32\n"));
			StringAssert.Contains(result.Files["demo/model/fc_gnc1/fc_gnc1.h"], "::demo::meters altitude_operator;");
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
					(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" \"{source}\"", folder);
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
				string sources = string.Join(" ", Directory.GetFiles(Path.Combine(folder, "demo", "model", "pyro1"), "*.cpp").Append(Path.Combine(Tests, "scenario", "pyro1.cpp")).Select(i => $"\"{i}\""));
				(int built, string errors) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror {Harness.Includes} -I \"{folder}\" {sources} -o scenario", folder);
				Assert.AreEqual(0, built, errors);
				(int exit, string output) = Harness.Shell(Path.Combine(folder, "scenario"), "", folder);
				Assert.AreEqual(0, exit, output);
				StringAssert.Contains(output, "0 failed");
				StringAssert.Contains(output, "Error: ");
				StringAssert.Contains(output, "seq: SAFE -> ARMED on ARM\n");
				StringAssert.Contains(output, "seq: ARMED -> FIRING on FIRE\nigniter fired\n");
				StringAssert.Contains(output, "seq: FIRING -> SPENT on DONE\n");
			}
			finally
			{
				Directory.Delete(folder, true);
			}
		}

		[TestMethod]
		public void TheSinglesHoldAFileOfEveryKindThatRendersAloneAndTheScriptRendersEachIntoAHeaderThatCompiles()
		{
			string singles = Path.Combine(Harness.Root, "src", "nighthawk", "singles");
			string[] files = [.. Directory.GetFiles(singles, "*.yaml").Select(Path.GetFileName).Order(StringComparer.Ordinal)];
			CollectionAssert.AreEquivalent(Phases.Lower.Alone, files.Select(Phases.FindDeps.KindOf).Distinct().ToArray(), "a single of every kind that renders alone, and of no other");

			string folder = Path.Combine(Path.GetTempPath(), "ctrlgen-singles-" + Guid.NewGuid().ToString("N"));
			try
			{
				List<string> rendered = [];
				List<string> headers = [];
				foreach (string line in File.ReadAllLines(Path.Combine(Harness.Root, "build_singles.sh")).Where(i => i.StartsWith("\"$ctrlgen\" \"$singles/", StringComparison.Ordinal)))
				{
					string[] words = line.Split(' ');
					string Value(string option) => Array.IndexOf(words, option) is int at && at > 0 ? words[at + 1] : null;
					string file = words[1].Trim('"')["$singles/".Length..];
					Side? side = Value("--side") switch { "tx" => Side.Tx, "rx" => Side.Rx, _ => null };
					Result result = Pipeline.Run(Path.Combine(singles, file), Value("-n"), Value("--service"), side, null);
					Assert.AreEqual(0, result.Problems.Count, $"{line}\n{string.Join("\n", result.Problems)}");
					Assert.IsNotNull(result.Alone, line);
					Assert.IsTrue(result.Alone.StartsWith($"{Value("-n")}/singles/", StringComparison.Ordinal), result.Alone);
					Phases.Emit.Save(result.Files, folder, null);
					rendered.Add(file);
					headers.Add(result.Alone);
				}
				CollectionAssert.AreEquivalent(files, rendered.Distinct().ToArray(), "build_singles.sh renders every single");
				Assert.AreEqual(headers.Count, headers.Distinct().Count(), "no two renders of the script write one header");

				if (!Harness.Has("g++"))
					Assert.Inconclusive("no g++");
				List<string> checks = [];
				foreach (string header in headers)
				{
					string check = $"check_{checks.Count}.cpp";
					File.WriteAllText(Path.Combine(folder, check), $"#include \"{header}\"\n");
					checks.Add(check);
				}
				(int exit, string output) = Harness.Shell("g++", $"-std=c++20 -Wall -Wextra -Werror -fsyntax-only {Harness.Includes} -I \"{folder}\" {string.Join(" ", checks)}", folder);
				Assert.AreEqual(0, exit, output);
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}
		}
	}
}
