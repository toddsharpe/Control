using System.Linq;

namespace Ctrlgen.Tests;

//A node file defines a node, and the vehicle's manifest lists its physical nodes, each named by its node and its place among that node's, as motor2, each built as an exe of its own whose program fixes that identity.
[TestClass]
public class ManifestTest
{
	//A flight computer, a motor, a ground station and the manifest listing them, the flight computer sharing every motor its command.
	private static (string, string)[] Model(string manifest, params (string, string)[] more) => new[]
	{
		("net.svc", Harness.Services),
		("Fc.node", "node Fc 100Hz\nshare Cmd\ncalc Gnc\n"),
		("Gnc.calc", "calc Gnc\noutput f32 Gimbal\n"),
		("Cmd.share", "share Cmd -> Motor 10_000_000ns on S\n\tf32 Gimbal\n"),
		("Motor.node", "node Motor 100Hz\ntelemetry Mt\nshare Status\ncalc Drive\n\tCommand = fc1.Gimbal\n"),
		("Drive.calc", "calc Drive\nparam f32 Start = 0\ninput f32 Command\noutput f32 Position = Start\n"),
		("Mt.telem", "telemetry Mt 100_000_000ns\n\tf32 Position\n\tu32 Rx.Rejected\n"),
		("Status.share", "share Status -> Fc 10_000_000ns on S\n\tf32 Position\n"),
		("Ground.node", "node Ground 10Hz\n"),
		("Rocket.manifest", manifest)
	}.Concat(more).ToArray();

	//Three motors, the first two alike and the third starting elsewhere.
	private const string Rocket = "vehicle Rocket\nnode Fc\nnode Motor 2\n\tDrive.Start = 1\nnode Motor\n\tDrive.Start = 3\nnode Ground\n";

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
	public void AShareNamesANodesPhysicalNodesByTheNodeAndTelemetryGoesToTheGrounds()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket));
		Message command = result.Model.Messages.Single(i => i.FullName == "fc1.Cmd");
		CollectionAssert.AreEqual(new[] { "motor1", "motor2", "motor3" }, command.Receivers.Select(i => i.Name).ToArray());
		Assert.AreEqual("fc1", result.Model.Messages.Single(i => i.FullName == "motor2.Status").Receivers.Single().Name);
		Assert.AreEqual("ground1", result.Model.Messages.Single(i => i.FullName == "motor3.Mt").Receivers.Single().Name);
		Harness.Fails("share 'Cmd' goes to 'Servo', which names no node and no physical node", Model(Rocket).Select(i => i.Item1 == "Cmd.share" ? (i.Item1, i.Item2.Replace("-> Motor", "-> Servo")) : i).ToArray());
	}

	[TestMethod]
	public void EveryPhysicalNodeOfANodeGetsItsMachinesAndCommandsAndSharesItsEnums()
	{
		GeneratorResult result = Harness.Clean(Model(Rocket, ("Motor.sm", "machine Run\ntrigger go -> GO\nstate Off\n\tGO -> On\nstate On\n"), ("Motor.cmd", "commands Motor on C\nbool Cmd.Go\n")));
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
		Harness.Fails("the manifest lists node 'Mtor', which no .node file defines (did you mean 'Motor'?)", Model(Rocket.Replace("node Motor\n", "node Mtor\n")));
		Harness.Fails("'m9': a manifest names no physical node; ctrlgen names each by its node and its place among that node's, as motor1", Model(Rocket.Replace("node Motor\n", "node Motor m9\n")));
		Harness.Fails("0 nodes of Motor: a manifest's line stands for one physical node at least", Model(Rocket.Replace("node Motor 2", "node Motor 0")));
		Harness.Fails("the model has two vehicles, the first at Rocket.manifest:1", Model(Rocket, ("Other.manifest", "vehicle Other\n")));
		Harness.Fails("a vehicle goes in a .manifest file of its own", Model(Rocket, ("x.node", "vehicle Other\n")));
		Harness.Fails("'motor1': a node file defines a node; only the vehicle's manifest lists physical nodes, as node Motor", Model(Rocket, ("extra.node", "node Motor motor1\n")));
		Harness.Fails("node 'Motor' is defined twice, first at Motor.node:1", Model(Rocket, ("extra.node", "node Motor 10Hz\n")));
		Harness.Fails("node 'Servo' is in no manifest; add `node Servo` to the vehicle's", Model(Rocket, ("Servo.node", "node Servo 10Hz\n")));
		Harness.Fails("a node's machine goes in its node's file, which every physical node of it shares, not the manifest", Model(Rocket.Replace("node Fc\n", "node Fc\nmachine Run\n"), ("Motor.sm", "machine Run\nstate S\n")));
		Harness.Fails("an enum goes in its node's file, not the manifest", Model(Rocket.Replace("node Fc\n", "node Fc\nenum Mode { A B }\n")));
		Harness.Fails("node name 'groundstation1' is longer than the 7 characters a frame header carries", Model(Rocket.Replace("node Ground", "node Groundstation"), ("Gs.node", "node Groundstation 10Hz\n")).Where(i => i.Item1 != "Ground.node").ToArray());
		Harness.Fails("share 'Peer' from motor1 goes to no node", Model("vehicle Rocket\nnode Fc\nnode Motor\nnode Ground\n", ("Peer.share", "share Peer -> Motor 10_000_000ns on S\n\tf32 Position\n\tu32 Rx.Rejected\n\tf32 fc1.Gimbal\n")).Select(i => i.Item1 == "Motor.node" ? (i.Item1, i.Item2.Replace("share Status\n", "share Status\nshare Peer\n")) : i).ToArray());
	}
}
