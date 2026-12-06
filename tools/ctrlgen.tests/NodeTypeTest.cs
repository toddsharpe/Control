using System.Linq;

namespace Ctrlgen.Tests;

//A node type is a node's calcs, telemetry and shares written once, which each node of it gets with its own lines overriding its type's calc lines, and its machines' enums are shared by every node of it.
[TestClass]
public class NodeTypeTest
{
	//A motor type, a flight computer sharing each motor its command, and the ground.
	private static (string, string)[] Model(string nodes, params (string, string)[] more) => new[]
	{
		("net.svc", Harness.Services),
		("Motor.nodetype", "nodetype Motor 100Hz\ntelemetry Mt\ncalc Drive\n\tPosition = Axis.Position\n"),
		("Drive.calc", "calc Drive\nparam f32 Start\ninput f32 Command\noutput f32 Position = Start\n"),
		("Mt.telem", "telemetry Mt 100_000_000ns\n\tAxis.Position\n\tRun.CurrentState\n"),
		("Motor.sm", "machine Run Motor\ntrigger go -> GO\nstate Off\n\tGO -> On\nstate On\n"),
		("fc.node", "node fc 100Hz\nshare Cmd\ncalc Gnc\n\nnode ground 10Hz\n"),
		("Gnc.calc", "calc Gnc\noutput f32 Pitch\noutput f32 Yaw\n"),
		("Cmd.share", "share Cmd -> m1, m2 10_000_000ns on S\n\tPitch\n\tYaw\n"),
		("motors.node", nodes)
	}.Concat(more).ToArray();

	//Two motors, each with its own start and command, the second at a rate of its own.
	private const string Motors = "node Motor m1\n\tDrive.Start = 2\n\tDrive.Command = fc.Pitch\n\nnode Motor m2 50Hz\n\tDrive.Start = -1\n\tDrive.Command = fc.Yaw\n";

	[TestMethod]
	public void ANodeOfATypeGetsItsTypesCalcsTelemetryAndMachinesWithItsOwnLines()
	{
		GeneratorResult result = Harness.Clean(Model(Motors));
		Node m1 = result.Model.Find("m1");
		Node m2 = result.Model.Find("m2");
		Assert.AreEqual("Motor", m1.Type.Name);
		CollectionAssert.AreEqual(new[] { m1, m2 }, result.Model.Types.Single().Instances);
		Assert.AreEqual(100, m1.Rate);
		Assert.AreEqual(50, m2.Rate);
		Assert.AreEqual(2.0, (double)m1.Find("Axis.Position").Default.Elements[0]);
		Assert.AreEqual(-1.0, (double)m2.Find("Axis.Position").Default.Elements[0]);
		Assert.AreEqual("fc.Pitch", m1.Calcs.Single().Inputs.Single().Field.Name);
		Assert.AreEqual("fc.Yaw", m2.Calcs.Single().Inputs.Single().Field.Name);
		CollectionAssert.AreEqual(new[] { "m1.Mt", "m2.Mt" }, result.Model.Messages.Where(i => i.Telemetry).Select(i => i.FullName).ToArray());
		Assert.AreEqual("Run", m2.Machines.Single().Name);
		StringAssert.Contains(result.Files["t/model.json"], "\"type\": \"Motor\"");
	}

	[TestMethod]
	public void EveryNodeOfATypeSharesItsMachinesEnumsSoOneTypeReadsAnyOfTheirStates()
	{
		const string watch = "calc Watch\ninput Motor.Run_State m1.Run.CurrentState\ninput m2.Run_State m2.Run.CurrentState\noutput bool Seen\n";
		GeneratorResult result = Harness.Clean(Model(Motors, ("ground.node", "node ground 10Hz\ncalc Watch\n"), ("Watch.calc", watch)).Where(i => i.Item1 != "fc.node").Append(("fc.node", "node fc 100Hz\nshare Cmd\ncalc Gnc\n")).ToArray());
		EnumType states = result.Model.Find("m1").Machines.Single().States;
		Assert.AreSame(states, result.Model.Find("m2").Machines.Single().States);
		Assert.AreEqual("Motor.Run_State", states.SchemaName);
		StringAssert.Contains(result.Model.Messages.First(i => i.FullName == "m1.Mt").Schema, "e:[Off|On]:Motor.Run_State");
		StringAssert.Contains(result.Files["t/Motor/Types.h"], "namespace t::Motor\n{");
		StringAssert.Contains(result.Files["t/Motor/Types.h"], "enum class Run_State : uint32_t");
		Assert.IsFalse(result.Files["t/m1/Types.h"].Contains("Run_State"));
		StringAssert.Contains(result.Files["t/calc/Watch.h"], "const ::t::Motor::Run_State& CurrentState;");
	}

	[TestMethod]
	public void ANodeOfATypeAddsCalcsAndTakesCommandsTheTypeGets()
	{
		GeneratorResult result = Harness.Clean(Model(Motors.Replace("\tDrive.Command = fc.Pitch\n", "\tDrive.Command = fc.Pitch\ncalc Gnc Own\n\tPitch = Own.Pitch\n\tYaw = Own.Yaw\n"), ("Motor.cmd", "commands Motor on C\nbool Cmd.Go\n")));
		CollectionAssert.AreEqual(new[] { "Drive", "Own" }, result.Model.Find("m1").Calcs.Select(i => i.Name).ToArray());
		Assert.IsNotNull(result.Model.Find("m1").Find("Cmd.Go"));
		Assert.IsNotNull(result.Model.Find("m2").Find("Cmd.Go"));
	}

	[TestMethod]
	public void ATypeIsDefinedOnceInAFileOfItsOwnAndEachNodeOfItIsChecked()
	{
		Harness.Fails("node 'm1' is of type 'Mtor', which no .nodetype file defines (did you mean 'Motor'?)", Model(Motors.Replace("node Motor m1", "node Mtor m1")));
		Harness.Fails("Motor has no calc instance 'Drvie' (did you mean 'Drive'?)", Model(Motors.Replace("\tDrive.Start = 2", "\tDrvie.Start = 2")));
		Harness.Fails("'Start' names no calc instance; a line under a node of a type overrides one of the type's calc lines", Model(Motors.Replace("\tDrive.Start = 2", "\tStart = 2")));
		Harness.Fails("m1's Drive leaves Drive's param 'Start' unset, and it has no default", Model(Motors.Replace("\tDrive.Start = 2\n", "")));
		Harness.Fails("calc 'Drive' reads 'Command', which is not a field of m1", Model(Motors.Replace("\tDrive.Command = fc.Pitch\n", "")));
		Harness.Fails("node type 'Motor' is instanced by no node; add `node Motor <name>` to a node file", Model("node fc2 10Hz\n").Where(i => i.Item1 != "Cmd.share").ToArray());
		Harness.Fails("a node type goes in a .nodetype file of its own", Model(Motors, ("x.node", "nodetype Servo\n")));
		Harness.Fails("a .nodetype file holds one node type; give this one a file of its own", Model(Motors, ("Servo.nodetype", "nodetype Servo 10Hz\nnodetype Arm 10Hz\n")));
		Harness.Fails("node type 'Motor' is defined twice, first at Motor.nodetype:1", Model(Motors, ("Two.nodetype", "nodetype Motor 10Hz\n")));
		Harness.Fails("node type 'fc' takes a name a node or the generated code already uses", Model(Motors, ("fc.nodetype", "nodetype fc 10Hz\n")));
		Harness.Fails("node 'm1' has no rate, and its type Motor gives none; end its line with one, such as 100Hz", Model(Motors).Select(i => i.Item1 == "Motor.nodetype" ? (i.Item1, i.Item2.Replace("nodetype Motor 100Hz", "nodetype Motor")) : i).ToArray());
		Harness.Fails("machine 'Run' runs on 'Mtor', which is not a node or a node type", Model(Motors).Select(i => i.Item1 == "Motor.sm" ? (i.Item1, i.Item2.Replace("machine Run Motor", "machine Run Mtor")) : i).ToArray());
	}
}
