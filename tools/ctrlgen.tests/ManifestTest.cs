using System.Linq;

namespace Ctrlgen.Tests;

//A node file defines a node, and the vehicle's manifest lists its physical nodes, each named by its node and its place among that node's, as motor2, each built as an exe of its own whose program fixes that identity.
[TestClass]
public class ManifestTest
{
	//A flight computer, a motor, a ground station and the manifest listing them, the flight computer sharing every motor its command.
	private static (string, string)[] Model(string manifest, params (string, string)[] more) => new[]
	{
		("net_svc.yaml", Harness.Services),
		("Fc_node.yaml", "name: Fc\nrate: 100Hz\nshare_tx: [Fc_to_Motor]\nshare_rx: [Motor_to_Fc]\ncalcs: [{ calc: Gnc }]\n"),
		("Gnc_calc.yaml", "name: Gnc\noutputs: [{ name: Gimbal, type: f32 }]\n"),
		Harness.Share("Fc_to_Motor", "10_000_000ns", "{ name: Gimbal, type: f32 }"),
		("Motor_node.yaml", "name: Motor\nrate: 100Hz\ntelemetry: [Mt]\nshare_tx: [Motor_to_Fc]\nshare_rx: [Fc_to_Motor]\ncalcs:\n  - calc: Drive\n    bind: { Command: fc1.Gimbal }\n"),
		("Drive_calc.yaml", "name: Drive\nparams: [{ name: Start, type: f32, default: 0 }]\ninputs: [{ name: Command, type: f32 }]\noutputs: [{ name: Position, type: f32, default: Start }]\n"),
		Harness.Telem("Mt", "100_000_000ns", "{ name: Position, type: f32 }, { name: Rx.Rejected, type: u32 }"),
		Harness.Share("Motor_to_Fc", "10_000_000ns", "{ name: Position, type: f32 }"),
		("Ground_node.yaml", "name: Ground\nrate: 10Hz\n"),
		("Rocket_manifest.yaml", manifest)
	}.Concat(more).ToArray();

	//Three motors, the first two alike and the third starting elsewhere.
	private const string Rocket = "vehicle: Rocket\nnodes:\n  - node: Fc\n  - node: Motor\n    count: 2\n    overrides: { Drive: { Start: 1 } }\n  - node: Motor\n    overrides: { Drive: { Start: 3 } }\n  - node: Ground\n";

	[TestMethod]
	public void EachPhysicalNodeIsNamedByItsNodeAndItsPlaceAmongThatNodesInTheManifest()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket));
		Vehicle vehicle = result.Model.Vehicle;
		Assert.AreEqual("Rocket", vehicle.Name);
		CollectionAssert.AreEqual(new[] { "fc1", "motor1", "motor2", "motor3", "ground1" }, vehicle.Nodes.Select(i => i.Name).ToArray());
		Assert.AreEqual("Motor", result.Model.Find("motor3").Definition.Name);
		Assert.AreEqual(1.0, (double)result.Model.Find("motor2").Find("Position").Default.Elements[0]);
		Assert.AreEqual(3.0, (double)result.Model.Find("motor3").Find("Position").Default.Elements[0]);
		StringAssert.Contains(result.Files["t/model.json"], "\"vehicle\": {\n    \"name\": \"Rocket\",\n    \"nodes\": [\n      \"fc1\",");
	}

	[TestMethod]
	public void EachNodesProgramFixesItsIdentityWhenItsExeBuilds()
	{
		string program = Harness.Clean(Model(Rocket)).Files["t/motor3/Program.h"];
		StringAssert.Contains(program, "#include \"t/motor3/Node.h\"");
		StringAssert.Contains(program, "namespace Program\n{");
		StringAssert.Contains(program, "using node_t = ::T::Motor3::Node;");
	}

	[TestMethod]
	public void AShareGoesToEveryPhysicalNodeOfItsReceiverAndTelemetryToTheGrounds()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket));
		Message command = result.Model.Messages.Single(i => i.FullName == "fc1.Fc_to_Motor");
		CollectionAssert.AreEqual(new[] { "motor1", "motor2", "motor3" }, command.Receivers.Select(i => i.Name).ToArray());
		Assert.AreEqual("fc1", result.Model.Messages.Single(i => i.FullName == "motor2.Motor_to_Fc").Receivers.Single().Name);
		Assert.AreEqual("ground1", result.Model.Messages.Single(i => i.FullName == "motor3.Mt").Receivers.Single().Name);
	}

	[TestMethod]
	public void EveryPhysicalNodeOfANodeGetsItsMachinesAndCommandsAndSharesItsEnums()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket, ("Run_sm.yaml", "name: Run\ntriggers: [{ name: go, command: GO }]\nstates: [{ name: Off, transitions: { GO: On } }, { name: On }]\n"), ("Motor_cmd.yaml", "name: Motor\nservice: C\ncommands: [{ name: Cmd.Go, type: bool }]\n"))
			.Select(i => i.Item1 == "Motor_node.yaml" ? (i.Item1, i.Item2.Replace("rate: 100Hz\n", "rate: 100Hz\nmachines: [Run]\ncommands: Motor\n")) : i).ToArray());
		EnumType states = result.Model.Find("motor1").Machines.Single().States;
		Assert.AreSame(states, result.Model.Find("motor3").Machines.Single().States);
		Assert.AreEqual("Motor.Run_State", states.SchemaName);
		StringAssert.Contains(result.Files["t/Motor/Types.h"], "namespace T::Motor\n{");
		StringAssert.Contains(result.Files["t/Motor/Types.h"], "enum class Run_State : uint32_t");
		Assert.IsFalse(result.Files.ContainsKey("t/motor1/Types.h"));
		Assert.IsNotNull(result.Model.Find("motor2").Find("Cmd.Go"));
		Assert.IsNull(result.Model.Find("fc1").Find("Cmd.Go"));
	}

	[TestMethod]
	public void AManifestIsOneVehiclesListOfPhysicalNodesWhichCtrlgenNames()
	{
		Harness.Fails("node 'Mtor' would be Mtor/Mtor_node.yaml or node/Mtor_node.yaml, and there is neither", Model(Rocket.Replace("  - node: Motor\n    overrides: { Drive: { Start: 3 } }\n", "  - node: Mtor\n    overrides: { Drive: { Start: 3 } }\n")));
		Harness.Fails("'name' is not one of a manifest's node's properties: node, count, overrides, calcs, telemetry, share_tx, share_rx", Model(Rocket.Replace("  - node: Ground\n", "  - node: Ground\n    name: gs\n")));
		Harness.Fails("0 nodes of Motor: a manifest's node stands for one physical node at least", Model(Rocket.Replace("count: 2", "count: 0")));
		Harness.Fails("'Motor' is not its file's name; extra_node.yaml defines extra, since a file is found by the name it defines", Model(Rocket.Replace("  - node: Ground\n", "  - node: Ground\n  - node: extra\n"), ("extra_node.yaml", "name: Motor\nrate: 10Hz\n")));
		Harness.Fails("node 'Servo' is in no manifest; add it to the nodes of the vehicle's manifest", Model(Rocket, ("Servo_node.yaml", "name: Servo\nrate: 10Hz\n")));
		Harness.Fails("'machines' is not one of a manifest's node's properties", Model(Rocket.Replace("  - node: Fc\n", "  - node: Fc\n    machines: [Run]\n")));
		Harness.Fails("node name 'groundstation1' is longer than the 7 characters a frame header carries", Model(Rocket.Replace("node: Ground", "node: Groundstation"), ("Groundstation_node.yaml", "name: Groundstation\nrate: 10Hz\n")).Where(i => i.Item1 != "Ground_node.yaml").ToArray());
		Harness.Fails("share 'Motor_to_Motor' from motor1 goes to no node", Model("vehicle: Rocket\nnodes: [{ node: Fc }, { node: Motor }, { node: Ground }]\n", Harness.Share("Motor_to_Motor", "10_000_000ns", "{ name: Position, type: f32 }"))
			.Select(i => i.Item1 == "Motor_node.yaml" ? (i.Item1, i.Item2.Replace("share_tx: [Motor_to_Fc]\nshare_rx: [Fc_to_Motor]\n", "share_tx: [Motor_to_Fc, Motor_to_Motor]\nshare_rx: [Fc_to_Motor, Motor_to_Motor]\n")) : i).ToArray());
	}
}
