using System.Linq;

namespace Ctrlgen.Tests;

//A node file defines a node, and the vehicle's manifest lists its physical nodes, each by its node and the name its entry gives it, as motor2, each built as an exe of its own whose program fixes that identity.
[TestClass]
public class ManifestTest
{
	//A flight computer, three motors, a ground station and the manifest given, the flight computer sharing each motor its command and taking each one's position, each by name.
	private static (string, string)[] Model(string manifest, params (string, string)[] more) => new[]
	{
		("net_svc.yaml", Harness.Services + Harness.Routes(42000, "fc1", "motor1", "motor2", "motor3", "ground1")),
		("fc_node.yaml", "name: fc\nperiod: 10_000_000\ndispatch: [{ share_rx: { node: motor1, share: Motor_to_Fc } }, { share_rx: { node: motor2, share: Motor_to_Fc } }, { share_rx: { node: motor3, share: Motor_to_Fc } }, { calc: Gnc }, { share_tx: { node: motor1, share: Fc_to_Motor } }, { share_tx: { node: motor2, share: Fc_to_Motor } }, { share_tx: { node: motor3, share: Fc_to_Motor } }]\n"),
		("Gnc_calc.yaml", "name: Gnc\noutputs: [{ name: Gimbal, type: f32 }]\n"),
		Harness.Share("Fc_to_Motor", "10_000_000", "{ name: Gimbal, type: f32 }"),
		("motor_node.yaml", "name: motor\nperiod: 10_000_000\ndispatch:\n  - share_rx: { node: fc1, share: Fc_to_Motor }\n  - calc: Drive\n    bind: { Command: fc1.Gimbal }\n  - telemetry: Mt\n  - share_tx: { node: fc1, share: Motor_to_Fc }\n"),
		("Drive_calc.yaml", "name: Drive\nparams: [{ name: Start, type: f32, default: 0 }]\ninputs: [{ name: Command, type: f32 }]\noutputs: [{ name: Position, type: f32, default: Start }]\n"),
		Harness.Telem("Mt", "100_000_000", "{ name: Position, type: f32 }, { name: Position_ctrl, type: f32 }, { name: Position_operator, type: f32 }, { name: rx.rejected, type: u32 }, { name: Position_override, type: bool }"),
		Harness.Share("Motor_to_Fc", "10_000_000", "{ name: Position, type: f32 }"),
		("ground_node.yaml", "name: ground\nperiod: 100_000_000\n"),
		("Rocket_manifest.yaml", manifest)
	}.Concat(more).ToArray();

	//Three motors, the first two alike and the third starting elsewhere.
	private const string Rocket = "vehicle: Rocket\nnodes:\n  - node: fc\n    name: fc1\n  - node: motor\n    name: motor1\n    overrides: { Drive: { Start: 1 } }\n  - node: motor\n    name: motor2\n    overrides: { Drive: { Start: 1 } }\n  - node: motor\n    name: motor3\n    overrides: { Drive: { Start: 3 } }\n  - node: ground\n    name: ground1\n";

	[TestMethod]
	public void EachPhysicalNodeIsNamedByItsManifestEntry()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket));
		Vehicle vehicle = result.Model.Vehicle;
		Assert.AreEqual("Rocket", vehicle.Name);
		CollectionAssert.AreEqual(new[] { "fc1", "motor1", "motor2", "motor3", "ground1" }, vehicle.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual("motor", result.Model.Find("motor3").Definition.Name);
		Assert.AreEqual(1.0, (double)result.Model.Find("motor2").Find("Position").Default.Elements[0]);
		Assert.AreEqual(3.0, (double)result.Model.Find("motor3").Find("Position").Default.Elements[0]);
		StringAssert.Contains(result.Files["t/model.json"], "\"vehicle\": {\n    \"name\": \"Rocket\",\n    \"nodes\": [\n      \"fc1\",");

		Model named = Harness.Clean(Model(Rocket.Replace("name: ground1", "name: gs"))).Model;
		CollectionAssert.AreEqual(new[] { "fc1", "motor1", "motor2", "motor3", "gs" }, named.Vehicle.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual("ground", named.Find("gs").Definition.Name);
	}

	[TestMethod]
	public void EachNodesProgramFixesItsIdentityWhenItsExeBuilds()
	{
		string program = Harness.Clean(Model(Rocket)).Files["t/motor3/Program.h"];
		StringAssert.Contains(program, "#include \"t/motor3/Node.h\"");
		StringAssert.Contains(program, "namespace Program\n{");
		StringAssert.Contains(program, "using node_t = ::t::motor3::Node;");
	}

	[TestMethod]
	public void AShareGoesToEveryPhysicalNodeOfItsReceiverAndTelemetryToNoNode()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket));
		Message command = result.Model.Messages.Single(i => i.FullName == "fc1.Fc_to_Motor");
		CollectionAssert.AreEqual(new[] { "motor1", "motor2", "motor3" }, command.Receivers.Select(i => i.Name).ToArray());
		Assert.AreEqual("fc1", result.Model.Messages.Single(i => i.FullName == "motor2.Motor_to_Fc").Receivers.Single().Name);
		Assert.AreEqual(0, result.Model.Messages.Single(i => i.FullName == "motor3.Mt").Receivers.Count);
		Assert.IsFalse(result.Model.Find("ground1").Listens.Any());
	}

	[TestMethod]
	public void EveryPhysicalNodeOfANodeGetsItsMachinesAndCommandsAndSharesItsEnums()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket, ("Run_sm.yaml", "name: Run\ntriggers: [{ name: go, command: GO }]\nstates: [{ name: Off, transitions: { GO: On } }, { name: On }]\n"), ("Motor_cmd.yaml", "name: Motor\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n"))
			.Select(i => i.Item1 == "motor_node.yaml" ? (i.Item1, i.Item2.Replace("period: 10_000_000\n", "period: 10_000_000\ncommands: Motor\n").Replace("dispatch:\n", "dispatch:\n  - machine: Run\n")) : i).ToArray());
		EnumType states = result.Model.Find("motor1").Machines.Single().States;
		Assert.AreSame(states, result.Model.Find("motor3").Machines.Single().States);
		Assert.AreEqual("motor.Run_State", states.SchemaName);
		StringAssert.Contains(result.Files["t/motor/Types.h"], "namespace t::motor\n{");
		StringAssert.Contains(result.Files["t/motor/Types.h"], "enum class Run_State : uint32_t");
		Assert.IsFalse(result.Files.ContainsKey("t/motor1/Types.h"));
		Assert.IsNotNull(result.Model.Find("motor2").Find("Cmd.Go"));
		Assert.IsNull(result.Model.Find("fc1").Find("Cmd.Go"));
	}

	[TestMethod]
	public void AManifestIsOneVehiclesListOfPhysicalNodesEachNamedOnce()
	{
		Harness.Fails("node 'mtor' would be nodes/mtor/mtor_node.yaml or node/mtor_node.yaml, and there is neither", Model(Rocket.Replace("  - node: motor\n    name: motor3\n", "  - node: mtor\n    name: motor3\n")));
		Harness.Fails("a manifest's node needs 'name'", Model(Rocket.Replace("    name: ground1\n", "")));
		Harness.Fails("'count' is not one of a manifest's node's properties: node, name, overrides, dispatch", Model(Rocket.Replace("    name: ground1\n", "    name: ground1\n    count: 2\n")));
		Harness.Fails("node 'motor2' is declared twice", Model(Rocket.Replace("name: motor3", "name: motor2")));
		Harness.Fails("node 'motor' would share the namespace motor with node 'motor'", Model(Rocket.Replace("name: ground1", "name: motor")));
		Harness.Fails("node 'Calc' takes a name the generated code already uses; a physical node names a namespace of its own, Calc", Model(Rocket.Replace("name: ground1", "name: Calc")));
		Harness.Fails("'motor' is not its file's name; extra_node.yaml defines extra, since a file is found by the name it defines", Model(Rocket.Replace("    name: ground1\n", "    name: ground1\n  - node: extra\n    name: extra1\n"), ("extra_node.yaml", "name: motor\nperiod: 100_000_000\n")));
		Harness.Fails("node 'Servo' is in no manifest; add it to the nodes of the vehicle's manifest", Model(Rocket, ("Servo_node.yaml", "name: Servo\nperiod: 100_000_000\n")));
		Harness.Fails("a manifest's node adds calc instances to its node's dispatch; the machines a node runs are its file's", Model(Rocket.Replace("    name: fc1\n", "    name: fc1\n    dispatch: [{ machine: Run }]\n")));
		Harness.Fails("node name 'groundstation' is longer than the 7 characters a frame header carries", Model(Rocket.Replace("name: ground1", "name: groundstation")));
		Harness.Fails("motor1's share_tx names motor1 itself", Model(Rocket, Harness.Share("Motor_to_Motor", "10_000_000", "{ name: Position, type: f32 }"))
			.Select(i => i.Item1 == "motor_node.yaml" ? (i.Item1, i.Item2.Replace("  - share_tx: { node: fc1, share: Motor_to_Fc }\n", "  - share_tx: { node: fc1, share: Motor_to_Fc }\n  - share_tx: { node: motor1, share: Motor_to_Motor }\n").Replace("  - share_rx: { node: fc1, share: Fc_to_Motor }\n", "  - share_rx: { node: fc1, share: Fc_to_Motor }\n  - share_rx: { node: motor1, share: Motor_to_Motor }\n")) : i).ToArray());
		Harness.Fails("fc1's share_tx names 'motor4', which is no physical node (did you mean 'motor1'?)", Model(Rocket).Select(i => i.Item1 == "fc_node.yaml" ? (i.Item1, i.Item2.Replace("{ node: motor3, share: Fc_to_Motor }", "{ node: motor4, share: Fc_to_Motor }")) : i).ToArray());
		Harness.Fails("'motor' is a node, not one of its physical nodes; name each by the name its manifest entry gives it, as motor1 or motor2 or motor3", Model(Rocket).Select(i => i.Item1 == "fc_node.yaml" ? (i.Item1, i.Item2.Replace("{ node: motor3, share: Fc_to_Motor }", "{ node: motor, share: Fc_to_Motor }")) : i).ToArray());
		Harness.Fails("fc1 sends 'Fc_to_Motor' to ground1, whose dispatch has no share_rx: { node: fc1, share: Fc_to_Motor }", Model(Rocket).Select(i => i.Item1 == "fc_node.yaml" ? (i.Item1, i.Item2.Replace("{ node: motor3, share: Fc_to_Motor } }]", "{ node: motor3, share: Fc_to_Motor } }, { share_tx: { node: ground1, share: Fc_to_Motor } }]")) : i).ToArray());
		Harness.Fails("ground1 takes 'Fc_to_Motor' from fc1, whose dispatch has no share_tx sending it to ground1", Model(Rocket).Select(i => i.Item1 == "ground_node.yaml" ? (i.Item1, i.Item2 + "dispatch: [{ share_rx: { node: fc1, share: Fc_to_Motor } }]\n") : i).ToArray());
	}
}
