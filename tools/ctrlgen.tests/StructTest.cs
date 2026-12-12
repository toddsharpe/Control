using System;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//A struct is a type of the model's, its members packed in order with no padding; a typedef is another name for a type, which a port's wiring holds it to.
[TestClass]
public class StructTest
{
	//Vec, a struct of two f32s, and Pose, which holds a Vec, a typedef, an enum and an array.
	private static readonly (string, string)[] Types =
	{
		("Vec_struct.yaml", "name: Vec\nmembers:\n  - { name: X, type: f32, default: 1 }\n  - { name: Y, type: f32 }\n"),
		("Pose_struct.yaml", "name: Pose\nmembers:\n  - { name: At, type: Vec }\n  - { name: Height, type: Meters, default: 2.5 }\n  - { name: Level, type: Band, default: High }\n  - { name: Lamps, type: \"u8[2]\", default: [3, 4] }\n"),
		("units_type.yaml", "types:\n  Meters: f32\n"),
		("Band_enum.yaml", "name: Band\nmembers: [Low, High]\n")
	};

	//A node a running calc W with the calc's properties, any more of a's and what W binds, the types and more files.
	private static (string, string)[] With(string calc, string more = "", string bind = "", params (string, string)[] files) => Harness.Lone(calc, more, bind).Concat(Types).Concat(files).ToArray();

	//A struct of the model's in a file of its own, given its properties.
	private static (string, string)[] Struct(string text, string name = "Q") => With("outputs: [{ name: X, type: f32 }]\n", "", "", ($"{name}_struct.yaml", text));

	//Node a running calc P, which writes, then calc W, which reads, wired by what W binds, then any more steps, with the types and more files.
	private static (string, string)[] Reading(string writer, string reader, string bind, string steps = "", params (string, string)[] files) =>
		new[] { ("a_node.yaml", "name: a\nperiod: 100_000_000\ndispatch:\n  - calc: P\n  - calc: W\n    bind:\n" + string.Concat(bind.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(i => $"      {i}\n")) + steps), ("P_calc.yaml", "name: P\n" + writer), ("W_calc.yaml", "name: W\n" + reader) }.Concat(Types).Concat(files).ToArray();

	[TestMethod]
	public void AStructIsPackedMemberByMemberAndGeneratedWithAListOfThem()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("dispatch: [{ calc: P }, { telemetry: At }]\n", ("P_calc.yaml", "name: P\noutputs:\n  - { name: Pose, type: Pose }\n  - { name: Path, type: \"Vec[2]\", default: [[5, 6], [7, 8]] }\n"),
			Harness.Telem("At", "100_000_000", "{ name: Pose, type: Pose }, { name: Path, type: \"Vec[2]\" }")).Concat(Types).ToArray());
		Field pose = result.Model.Find("a1").Find("Pose");
		Assert.AreEqual(8 + 4 + 4 + 2, pose.Type.Size);
		CollectionAssert.AreEqual(new object[] { 1.0, 0.0, 2.5, 1, new BigInteger(3), new BigInteger(4) }, pose.Default.Elements.ToArray());
		Leaf last = pose.Type.Leaves().Last();
		Assert.AreEqual(6, pose.Type.Leaves().Count());
		Assert.AreEqual("Lamps", last.Hops[0].Member);
		CollectionAssert.AreEqual(new[] { 1 }, last.Hops[1].Indices.ToArray());

		Message at = result.Model.Messages.Single(i => i.FullName == "a1.At");
		Assert.AreEqual("s:[f32:X,f32:Y]:Vec;t:f32:Meters;e:[Low|High]:Band;s:[Vec:At,Meters:Height,Band:Level,u8[2]:Lamps]:Pose;Pose:Pose;Vec[2]:Path", at.Schema);
		Assert.AreEqual(Frame.HeaderSize + 18 + 16, at.FrameSize);

		string types = result.Files["t/Types.h"];
		StringAssert.Contains(types, "using Meters = float;");
		StringAssert.Contains(types, "struct Pose\n\t{\n\t\t::t::Vec At = { 1.0f, 0.0f };\n\t\t::t::Meters Height = 2.5f;\n\t\t::t::Band Level = ::t::Band::High;\n\t\tuint8_t Lamps[2] = { 3, 4 };");
		StringAssert.Contains(types, "using members_t = Control::Members<&::t::Pose::At, &::t::Pose::Height, &::t::Pose::Level, &::t::Pose::Lamps>;");
		Assert.IsTrue(types.IndexOf("struct Vec") < types.IndexOf("struct Pose") && types.IndexOf("using Meters") < types.IndexOf("struct Pose"));
		StringAssert.Contains(result.Files["t/a1/State.h"], "::t::Vec Path[2] = { { 5.0f, 6.0f }, { 7.0f, 8.0f } };");
		StringAssert.Contains(result.Files["t/a1/Fields.h"], "{ \"Path[1].Y\", Control::type_code_t::F32, 1, offsetof(State, Path[1].Y), nullptr }");
		StringAssert.Contains(result.Files["t/a1/State.h"], "#include \"t/Types.h\"");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"structs\": \\[\\s*\\{\\s*\"name\": \"Vec\",\\s*\"members\": \\[\\s*\\{\\s*\"name\": \"X\",\\s*\"type\": \"f32\""));
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"types\": \\[\\s*\\{\\s*\"name\": \"Meters\",\\s*\"type\": \"f32\""));
	}

	[TestMethod]
	public void AStructsValueIsAListOfItsMembersAndAnArraysOfThem()
	{
		GeneratorResult result = Harness.Clean(With("outputs:\n  - { name: P, type: Pose, default: [[1, 2], 3, Low, [5, 6]] }\n  - { name: Grid, type: \"Vec[2,2]\", default: [[[1, 2], [3, 4]], [[5, 6], [7, 8]]] }\nstate: [{ name: S, type: Vec, default: [9, 10] }]\n"));
		CollectionAssert.AreEqual(new object[] { 1.0, 2.0, 3.0, 0, new BigInteger(5), new BigInteger(6) }, result.Model.Find("a1").Find("P").Default.Elements.ToArray());
		Assert.AreEqual(8.0, (double)result.Model.Find("a1").Find("Grid").Default.Elements[7]);
		StringAssert.Contains(result.Files["t/a1/State.h"], "::t::Vec Grid[2][2] = { { { 1.0f, 2.0f }, { 3.0f, 4.0f } }, { { 5.0f, 6.0f }, { 7.0f, 8.0f } } };");
		StringAssert.Contains(result.Files["t/calc/W.h"], "::t::Vec S = { 9.0f, 10.0f };");

		Harness.Fails("'P' is a Vec, so it takes a list of its 2 members, [X, Y]", With("outputs: [{ name: P, type: Vec, default: [1, 2, 3] }]\n"));
		Harness.Fails("'P' is a Vec, so it takes a list of its 2 members, [X, Y]", With("outputs: [{ name: P, type: Vec, default: 1 }]\n"));
		Harness.Fails("'P' member Lamps is a u8[2], so its list needs 2 values, not 3", With("outputs: [{ name: P, type: Pose, default: [[1, 2], 3, Low, [5, 6, 7]] }]\n"));
	}

	[TestMethod]
	public void AStructsParamIsSetFromAListAndAnArrayParamFromOne()
	{
		GeneratorResult result = Harness.Clean(With("params:\n  - { name: Gains, type: Vec, default: [1, 2] }\n  - { name: Lanes, type: \"u8[3]\" }\noutputs: [{ name: X, type: f32 }]\n", "", "Gains: [3, 4]\nLanes: [1, 2, 3]"));
		StringAssert.Contains(result.Files["t/a1/Node.h"], "Control::Step<Control::With<::t::Calc::W, ::t::Calc::W::Params{ { 3.0f, 4.0f }, { 1, 2, 3 } }>, &::t::a1::Views::W_out>");
	}

	[TestMethod]
	public void AnInputOrATriggerReadsAMemberOfAStructAndAnOutputWritesAWholeOne()
	{
		const string writer = "outputs: [{ name: Pose, type: Pose }]\n";
		const string reader = "inputs:\n  - { name: Across, type: f32 }\n  - { name: Lamp, type: u8 }\noutputs: [{ name: Copy, type: f32 }]\n";
		const string wiring = "Across: Pose.At.X\nLamp: Pose.Lamps[1]\n";
		const string machine = "name: M\ntriggers: [{ name: go, command: GO, when: [Pose.At.X > 0.5, Pose.Level == High] }]\nstates: [{ name: A, transitions: { GO: A } }]\n";
		GeneratorResult result = Harness.Clean(Reading(writer, reader, wiring, "", ("M_sm.yaml", machine)));
		CalcUse use = result.Model.Find("a1").Calcs.Single(i => i.Name == "W");
		Assert.AreEqual("At.X", use.Inputs[0][0].Member);
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::State::Pose, &::t::Pose::At, &::t::Vec::X>,\n\t\t\tControl::At<&::t::a1::State::Pose, &::t::Pose::Lamps, 1>,");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::State::Pose, &::t::Pose::At, &::t::Vec::X>,\n\t\t\tControl::At<&::t::a1::State::Pose, &::t::Pose::Level>,");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::Trigger<::t::a::M_Command::GO, Control::Gt<0, 0.5f>, Control::Eq<1, ::t::Band::High>>");
		StringAssert.Contains(result.Files["t/a1/M.dot"], "Pose.At.X > 0.5");

		Harness.Fails("calc 'W' reads 'Pose.At.Z', which is not a field of a1", Reading(writer, reader, wiring.Replace("At.X", "At.Z")));
		Harness.Fails("calc 'W' reads 'Pose.Height' as a f32, but a1's is a Meters", Reading(writer, reader, wiring.Replace("At.X", "Height")));
		Harness.Fails("trigger 'go' reads 'Pose.At', a Vec; compare one value", Reading(writer, reader, wiring, "", ("M_sm.yaml", "name: M\ntriggers: [{ name: go, command: GO, when: [Pose.At == 1] }]\nstates: [{ name: A, transitions: { GO: A } }]\n")));
	}

	[TestMethod]
	public void AStructFieldHoldsFieldsBesideItsMembers()
	{
		const string writer = "outputs: [{ name: Pose, type: Pose }]\n";
		const string reader = "inputs: [{ name: Height, type: Meters }]\noutputs: [{ name: Copy, type: f32 }]\n";
		const string wiring = "Height: Pose.Height\nCopy: Pose.Copy\n";
		const string share = "  - share_tx: { node: b1, share: a_to_b }\n";
		(string, string)[] files = Reading(writer, reader, wiring, share, ("b_node.yaml", "name: b\nperiod: 100_000_000\ndispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n"), ("net_svc.yaml", Harness.Services), Harness.Share("a_to_b", "100_000_000", "{ name: Pose, type: Pose }, { name: Pose.Copy, type: f32 }"));
		GeneratorResult result = Harness.Clean(files);
		Node a = result.Model.Find("a1");
		Assert.AreEqual("Pose.Height", a.Calcs.Single(i => i.Name == "W").Inputs[0][0].Field.Name + "." + a.Calcs.Single(i => i.Name == "W").Inputs[0][0].Member);
		Assert.IsNotNull(result.Model.Find("b1").Find("a1.Pose.Copy"));

		//The field is the base of a struct holding the fields beside it, so it binds, assigns and packs as the struct it is.
		const string derived = "struct Pose_t : ::t::Pose\n\t\t{\n\t\t\tusing ::t::Pose::operator=;\n\t\t\tfloat Copy_ctrl = 0.0f;\n\t\t} Pose = { { { 1.0f, 0.0f }, 2.5f, ::t::Band::High, { 3, 4 } } };";
		string state = result.Files["t/a1/State.h"];
		StringAssert.Contains(state, derived);
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], derived.Replace("Copy_ctrl", "Copy").Replace("\n\t\t", "\n\t\t\t").Replace("struct Pose_t", "\tstruct Pose_t"));
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::At<&::t::Message::a_to_b::Payload::Pose>,\n\t\t\t\tControl::At<&::t::Message::a_to_b::Payload::Pose, &::t::Message::a_to_b::Payload::Pose_t::Copy>\n\t\t\t>;");

		//No reference holds the struct and the fields beside it as one, so its views and frames reach it a member at a time.
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "using Inputs = Control::Reads<Control::Types<::t::Vec, ::t::Meters, ::t::Band, uint8_t[2], float>>;");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::Part<52, &::t::Message::a_to_b::Payload::Pose, &::t::Pose::At>,\n\t\t\tControl::Part<60, &::t::Message::a_to_b::Payload::Pose, &::t::Pose::Height>,");
		StringAssert.Contains(result.Files["t/message/a_to_b.h"], "Control::Part<70, &::t::Message::a_to_b::Payload::Pose, &::t::Message::a_to_b::Payload::Pose_t::Copy>\n\t\t>;");
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "Control::At<&::t::a1::State::Pose, &::t::Pose::At>,\n\t\t\tControl::At<&::t::a1::State::Pose, &::t::Pose::Height>,\n\t\t\tControl::At<&::t::a1::State::Pose, &::t::Pose::Level>,\n\t\t\tControl::At<&::t::a1::State::Pose, &::t::Pose::Lamps>,\n\t\t\tControl::At<&::t::a1::Inputs::Pose, &::t::a1::Inputs::Pose_t::Copy>,");
		string fields = result.Files["t/a1/Fields.h"];
		StringAssert.Contains(fields, "#pragma GCC diagnostic push\n\t#pragma GCC diagnostic ignored \"-Winvalid-offsetof\"");
		StringAssert.Contains(fields, "offsetof(State, Pose.Height), nullptr },");
		StringAssert.Contains(fields, "offsetof(State, Pose.Copy_ctrl), nullptr },\n\t} };\n\n\t#pragma GCC diagnostic pop");
		Assert.IsFalse(Harness.Clean(Reading(writer, reader, "Height: Pose.Height\n")).Files["t/a1/Fields.h"].Contains("#pragma GCC"));

		Harness.Fails("'Pose' is a field and also the group holding 'Pose.Height', whose struct Pose has a member 'Height' already", Reading(writer, "outputs: [{ name: Copy, type: f32 }]\n", "Copy: Pose.Height\n"));
		Harness.Fails("'Pose' is a field and also the group holding 'Pose.At.Z', whose struct Pose has a member 'At' already", Reading(writer, "outputs: [{ name: Copy, type: f32 }]\n", "Copy: Pose.At.Z\n"));
		Harness.Fails("'Poses' is a field and also the group holding 'Poses.Copy', which only a struct field may be", Reading("outputs: [{ name: Poses, type: \"Pose[2]\" }]\n", "outputs: [{ name: Copy, type: f32 }]\n", "Copy: Poses.Copy\n"));
		Harness.Fails("a_to_b carries 'Pose.Lamps' and 'Pose', so one is a field and also the group holding the other, whose struct Pose has a member 'Lamps' already", files.Select(i => i.Item1 == "a_to_b_share.yaml" ? Harness.Share("a_to_b", "100_000_000", "{ name: Pose, type: Pose }, { name: Pose.Lamps, type: f32 }") : i).ToArray());
	}

	[TestMethod]
	public void AMachineWritesAStructOutputWholeAndACommandIsNeverOne()
	{
		const string machine = "name: M\noutputs: [{ name: Aim, type: Vec, default: [2, 3] }]\nstates: [{ name: A, sequence: [{ time: 10_000_000, set: { Aim: [4, 5] } }] }]\n";
		GeneratorResult result = Harness.Clean(Harness.Model(("M_sm.yaml", machine)).Concat(Types).ToArray());
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "Control::On<1u, Control::Set<5, 4.0f, &::t::Vec::X>, Control::Set<5, 5.0f, &::t::Vec::Y>>");

		Harness.Fails("command 'Cmd.Aim' is a Vec; a command is one value, a primitive or an enum", Harness.Model(("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Aim, type: Vec }]\n")).Concat(Types).ToArray());
		GeneratorResult meters = Harness.Clean(Harness.Model(("a_cmd.yaml", "name: a\nservice: C\ncommands: [{ name: Cmd.Floor, type: Meters, default: 3 }]\n")).Concat(Types).ToArray());
		StringAssert.Contains(meters.Files["t/command/a.h"], "using type = ::t::Meters;");
	}

	[TestMethod]
	public void AStructIsDefinedOnceAndHoldsNeitherItselfNorANodesEnum()
	{
		Harness.Fails("'Vec' is not its file's name; Q_struct.yaml defines Q, since a file is found by the name it defines", Struct("name: Vec\nmembers: [{ name: Z, type: f32 }]\n"));
		Harness.Fails("struct 'Q' has two members named 'Z'", Struct("name: Q\nmembers: [{ name: Z, type: f32 }, { name: Z, type: u8 }]\n"));
		Harness.Fails("struct 'Q' has a member named Each", Struct("name: Q\nmembers: [{ name: Each, type: f32 }]\n"));
		Harness.Fails("struct 'Q' has no members", Struct("name: Q\n"));
		Harness.Fails("type 'Q' holds itself, through Q and R and Q", With("outputs: [{ name: X, type: f32 }]\n", "", "", ("Q_struct.yaml", "name: Q\nmembers: [{ name: In, type: R }]\n"), ("R_struct.yaml", "name: R\nmembers: [{ name: Out, type: Q }]\n")));
		Harness.Fails("member 'Mode' is a a.Mode, a node's enum", With("outputs: [{ name: X, type: f32 }]\n", "enums: [{ name: Mode, members: [Go, Halt] }]\n", "", ("Q_struct.yaml", "name: Q\nmembers: [{ name: Mode, type: a.Mode }]\n")));
		Harness.Fails("struct 'Band' takes the name of an enum of the model's", Struct("name: Band\nmembers: [{ name: Z, type: f32 }]\n", "Band"));
		Harness.Fails("struct 'f32' takes the name of a primitive", Struct("name: f32\nmembers: [{ name: Z, type: f32 }]\n", "f32"));
		Harness.Fails("a's enum 'Vec' would hide the model's struct", With("outputs: [{ name: X, type: f32 }]\n", "enums: [{ name: Vec, members: [A, B] }]\n"));
	}

	[TestMethod]
	public void ATypedefNamesOneValueOfTheModelsAndAPortReadsItByThatName()
	{
		GeneratorResult result = Harness.Clean(Reading("outputs: [{ name: Top, type: Meters, default: 4 }]\n", "inputs: [{ name: Floor, type: Meters }]\noutputs: [{ name: Where, type: Spot }]\n", "Floor: Top\n", "", ("spot_type.yaml", "types:\n  Spot: Vec\n  Level: Meters\n")));
		Field top = result.Model.Find("a1").Find("Top");
		Assert.AreEqual("Meters", top.Type.Schema);
		Assert.AreEqual(Primitive.F32, top.Type.Primitive);
		Assert.AreEqual(8, result.Model.Find("a1").Find("Where").Type.Size);
		StringAssert.Contains(result.Files["t/Types.h"], "using Spot = Vec;");
		StringAssert.Contains(result.Files["t/Types.h"], "using Level = Meters;");

		Harness.Fails("calc 'W' reads 'Top' as a f32, but a1's is a Meters", Reading("outputs: [{ name: Top, type: Meters }]\n", "inputs: [{ name: Floor, type: f32 }]\n", "Floor: Top\n"));
		Harness.Fails("typedef 'Row' is a f32[3]; a typedef names one value", With("outputs: [{ name: X, type: f32 }]\n", "", "", ("row_type.yaml", "types:\n  Row: f32[3]\n")));
		Harness.Fails("typedef 'Mine' names a.Mode, a node's enum", With("outputs: [{ name: X, type: f32 }]\n", "enums: [{ name: Mode, members: [Go, Halt] }]\n", "", ("mine_type.yaml", "types:\n  Mine: a.Mode\n")));
		Harness.Fails("type 'Meters' is declared twice, first at type/units_type.yaml:2", With("outputs: [{ name: X, type: f32 }]\n", "", "", ("more_type.yaml", "types:\n  Meters: f64\n")));
		Harness.Fails("type 'Up' holds itself, through Up and Down and Up", With("outputs: [{ name: X, type: f32 }]\n", "", "", ("loop_type.yaml", "types:\n  Up: Down\n  Down: Up\n")));
	}
}
