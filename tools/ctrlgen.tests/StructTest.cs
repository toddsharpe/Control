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
		("Vec.struct", "struct Vec\n\tf32 X = 1\n\tf32 Y\n"),
		("Pose.struct", "struct Pose\n\tVec At\n\tMeters Height = 2.5\n\tBand Level = High\n\tu8[2] Lamps = { 3, 4 }\n"),
		("units.type", "type Meters = f32\n"),
		("Band.enum", "enum Band { Low High }\n")
	};

	//Node a running calc W with the calc's lines, the types and more files.
	private static (string, string)[] With(string calc, string more = "", params (string, string)[] files) => Harness.Lone(calc, more).Concat(Types).Concat(files).ToArray();

	//Node a running calc P, which writes, then calc W, which reads, wired by W's lines and any more of a's, with the types and more files.
	private static (string, string)[] Reading(string writer, string reader, string lines, params (string, string)[] files) =>
		new[] { ("a.node", $"node a 10Hz\ncalc P\ncalc W\n{lines}"), ("P.calc", "calc P\n" + writer), ("W.calc", "calc W\n" + reader) }.Concat(Types).Concat(files).ToArray();

	[TestMethod]
	public void AStructIsPackedMemberByMemberAndGeneratedWithAFunctionWalkingThem()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("telemetry At\ncalc P\n", ("P.calc", "calc P\noutput Pose Pose\noutput Vec[2] Path = { { 5, 6 }, { 7, 8 } }\n"), ("At.telem", "telemetry At 100ms\n\tPose Pose\n\tVec[2] Path\n")).Concat(Types).ToArray());
		Field pose = result.Model.Find("a1").Find("Pose");
		Assert.AreEqual(8 + 4 + 4 + 2, pose.Type.Size);
		CollectionAssert.AreEqual(new object[] { 1.0, 0.0, 2.5, 1, new BigInteger(3), new BigInteger(4) }, pose.Default.Elements.ToArray());
		Leaf last = pose.Type.Leaves().Last();
		Assert.AreEqual(6, pose.Type.Leaves().Count());
		Assert.AreEqual("Lamps", last.Steps[0].Member);
		CollectionAssert.AreEqual(new[] { 1 }, last.Steps[1].Indices.ToArray());

		Message at = result.Model.Messages.Single(i => i.FullName == "a1.At");
		Assert.AreEqual("s:[f32:X,f32:Y]:Vec;t:f32:Meters;e:[Low|High]:Band;s:[Vec:At,Meters:Height,Band:Level,u8[2]:Lamps]:Pose;Pose:Pose;Vec[2]:Path", at.Schema);
		Assert.AreEqual(Frame.HeaderSize + 18 + 16, at.FrameSize);

		string types = result.Files["t/Types.h"];
		StringAssert.Contains(types, "using Meters = float;");
		StringAssert.Contains(types, "struct Pose\n\t{\n\t\t::T::Vec At = { 1.0f, 0.0f };\n\t\t::T::Meters Height = 2.5f;\n\t\t::T::Band Level = ::T::Band::High;\n\t\tuint8_t Lamps[2] = { 3, 4 };");
		StringAssert.Contains(types, "static constexpr void Each(T_self& self, T_function&& function)\n\t\t{\n\t\t\tfunction(self.At);\n\t\t\tfunction(self.Height);");
		Assert.IsTrue(types.IndexOf("struct Vec") < types.IndexOf("struct Pose") && types.IndexOf("using Meters") < types.IndexOf("struct Pose"));
		StringAssert.Contains(result.Files["t/a1/State.h"], "::T::Vec Path[2] = { { 5.0f, 6.0f }, { 7.0f, 8.0f } };");
		StringAssert.Contains(result.Files["t/a1/State.h"], "{ \"Path[1].Y\", Control::type_code_t::F32, 1, offsetof(State, Path[1].Y), nullptr, 0 }");
		StringAssert.Contains(result.Files["t/a1/State.h"], "#include \"t/Types.h\"");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"structs\": \\[\\s*\\{\\s*\"name\": \"Vec\",\\s*\"members\": \\[\\s*\\{\\s*\"name\": \"X\",\\s*\"type\": \"f32\""));
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"types\": \\[\\s*\\{\\s*\"name\": \"Meters\",\\s*\"type\": \"f32\""));
	}

	[TestMethod]
	public void AStructsValueIsAListOfItsMembersAndAnArraysOfThem()
	{
		GeneratorResult result = Harness.Clean(With("output Pose P = { { 1, 2 }, 3, Low, { 5, 6 } }\noutput Vec[2,2] Grid = { { { 1, 2 }, { 3, 4 } }, { { 5, 6 }, { 7, 8 } } }\nstate Vec S = { 9, 10 }\n"));
		CollectionAssert.AreEqual(new object[] { 1.0, 2.0, 3.0, 0, new BigInteger(5), new BigInteger(6) }, result.Model.Find("a1").Find("P").Default.Elements.ToArray());
		Assert.AreEqual(8.0, (double)result.Model.Find("a1").Find("Grid").Default.Elements[7]);
		StringAssert.Contains(result.Files["t/a1/State.h"], "::T::Vec Grid[2][2] = { { { 1.0f, 2.0f }, { 3.0f, 4.0f } }, { { 5.0f, 6.0f }, { 7.0f, 8.0f } } };");
		StringAssert.Contains(result.Files["t/calc/W.h"], "::T::Vec S = { 9.0f, 10.0f };");

		Harness.Fails("'P' is a Vec, so it takes a list of its 2 members, { X, Y }", With("output Vec P = { 1, 2, 3 }\n"));
		Harness.Fails("'P' is a Vec, so it takes a list of its 2 members, { X, Y }", With("output Vec P = 1\n"));
		Harness.Fails("'P' member Lamps is a u8[2], so its list needs 2 values, not 3", With("output Pose P = { { 1, 2 }, 3, Low, { 5, 6, 7 } }\n"));
	}

	[TestMethod]
	public void AStructsParamIsSetFromAListAndAnArrayParamFromOne()
	{
		GeneratorResult result = Harness.Clean(With("param Vec Gains = { 1, 2 }\nparam u8[3] Lanes\noutput f32 X\n", "\tGains = { 3, 4 }\n\tLanes = { 1, 2, 3 }\n"));
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "::T::Calc::W::Run<::T::Calc::W::Params{ { 3.0f, 4.0f }, { 1, 2, 3 } }>(");
	}

	[TestMethod]
	public void AnInputOrATriggerReadsAMemberOfAStructAndAnOutputWritesAWholeOne()
	{
		const string writer = "output Pose Pose\n";
		const string reader = "input f32 Across\ninput u8 Lamp\noutput f32 Copy\n";
		const string wiring = "\tAcross = Pose.At.X\n\tLamp = Pose.Lamps[1]\n";
		const string machine = "machine M\ntrigger go -> GO when Pose.At.X > 0.5 and Pose.Level == High\nstate A\n\tGO -> A\n";
		GeneratorResult result = Harness.Clean(Reading(writer, reader, wiring + "machine M\n", ("M.sm", machine)));
		CalcUse use = result.Model.Find("a1").Calcs.Single(i => i.Name == "W");
		Assert.AreEqual("At.X", use.Inputs[0].Member);
		StringAssert.Contains(result.Files["t/a1/Calcs.h"], "inputs = { state.Pose.At.X, state.Pose.Lamps[1] };");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "state.Pose.At.X > 0.5f && state.Pose.Level == ::T::Band::High");
		StringAssert.Contains(result.Files["t/a1/M.dot"], "Pose.At.X > 0.5");

		Harness.Fails("calc 'W' reads 'Pose.At.Z', which is not a field of a1", Reading(writer, reader, wiring.Replace("At.X", "At.Z")));
		Harness.Fails("calc 'W' reads 'Pose.Height' as a f32, but a1's is a Meters", Reading(writer, reader, wiring.Replace("At.X", "Height")));
		Harness.Fails("trigger 'go' reads 'Pose.At', a Vec; compare one value", Reading(writer, reader, wiring + "machine M\n", ("M.sm", "machine M\ntrigger go -> GO when Pose.At == 1\nstate A\n\tGO -> A\n")));
		Harness.Fails("'Pose' is a field and also the group holding 'Pose.Copy'", Reading(writer, reader, wiring + "\tCopy = Pose.Copy\n"));
	}

	[TestMethod]
	public void AMachineWritesAStructOutputWholeAndACommandIsNeverOne()
	{
		const string machine = "machine M\noutput Vec Aim = { 2, 3 }\nstate A\n\tat 1 Aim = { 4, 5 }\n";
		GeneratorResult result = Harness.Clean(Harness.Model(("a.sm", machine)).Concat(Types).ToArray());
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "in.M.Aim.X = 4.0f;");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "in.M.Aim.Y = 5.0f;");

		Harness.Fails("command 'Cmd.Aim' is a Vec; a command is one value, a primitive or an enum", Harness.Model(("a.cmd", "commands a on C\nVec Cmd.Aim\n")).Concat(Types).ToArray());
		GeneratorResult meters = Harness.Clean(Harness.Model(("a.cmd", "commands a on C\nMeters Cmd.Floor = 3\n")).Concat(Types).ToArray());
		StringAssert.Contains(meters.Files["t/command/a.h"], "using type = ::T::Meters;");
	}

	[TestMethod]
	public void AStructIsDefinedOnceInAFileOfItsOwnAndHoldsNeitherItselfNorANodesEnum()
	{
		Harness.Fails("type 'Vec' is declared twice, first at Vec.struct:1", With("output f32 X\n", "", ("Two.struct", "struct Vec\n\tf32 Z\n")));
		Harness.Fails("a struct goes in a .struct file of its own", With("output f32 X\n", "", ("x.svc", "struct Q\n\tf32 Z\n")));
		Harness.Fails("a .struct file holds one struct; give this one a file of its own", With("output f32 X\n", "", ("Q.struct", "struct Q\n\tf32 Z\nstruct R\n\tf32 Z\n")));
		Harness.Fails("struct 'Q' has two members named 'Z'", With("output f32 X\n", "", ("Q.struct", "struct Q\n\tf32 Z\n\tu8 Z\n")));
		Harness.Fails("struct 'Q' has a member named Each", With("output f32 X\n", "", ("Q.struct", "struct Q\n\tf32 Each\n")));
		Harness.Fails("struct 'Q' has no members", With("output f32 X\n", "", ("Q.struct", "struct Q\n")));
		Harness.Fails("type 'Q' holds itself, through Q and R and Q", With("output f32 X\n", "", ("Q.struct", "struct Q\n\tR In\n"), ("R.struct", "struct R\n\tQ Out\n")));
		Harness.Fails("member 'Mode' is a a.Mode, a node's enum", With("output f32 X\n", "enum Mode { Go Halt }\n", ("Q.struct", "struct Q\n\ta.Mode Mode\n")));
		Harness.Fails("struct 'Band' takes the name of an enum of the model's", With("output f32 X\n", "", ("Q.struct", "struct Band\n\tf32 Z\n")));
		Harness.Fails("struct 'f32' takes the name of a primitive", With("output f32 X\n", "", ("Q.struct", "struct f32\n\tf32 Z\n")));
		Harness.Fails("a's enum 'Vec' would hide the model's struct", With("output f32 X\n", "enum Vec { A B }\n"));
	}

	[TestMethod]
	public void ATypedefNamesOneValueOfTheModelsAndAPortReadsItByThatName()
	{
		GeneratorResult result = Harness.Clean(Reading("output Meters Top = 4\n", "input Meters Floor\noutput Spot Where\n", "\tFloor = Top\n", ("spot.type", "type Spot = Vec\ntype Level = Meters\n")));
		Field top = result.Model.Find("a1").Find("Top");
		Assert.AreEqual("Meters", top.Type.Schema);
		Assert.AreEqual(Primitive.F32, top.Type.Primitive);
		Assert.AreEqual(8, result.Model.Find("a1").Find("Where").Type.Size);
		StringAssert.Contains(result.Files["t/Types.h"], "using Spot = Vec;");
		StringAssert.Contains(result.Files["t/Types.h"], "using Level = Meters;");

		Harness.Fails("calc 'W' reads 'Top' as a f32, but a1's is a Meters", Reading("output Meters Top\n", "input f32 Floor\n", "\tFloor = Top\n"));
		Harness.Fails("typedef 'Row' is a f32[3]; a typedef names one value", With("output f32 X\n", "", ("row.type", "type Row = f32[3]\n")));
		Harness.Fails("typedef 'Mine' names a.Mode, a node's enum", With("output f32 X\n", "enum Mode { Go Halt }\n", ("mine.type", "type Mine = a.Mode\n")));
		Harness.Fails("a typedef goes in a .type file", With("output f32 X\n", "", ("x.svc", "type Q = f32\n")));
		Harness.Fails("type 'Meters' is declared twice, first at units.type:1", With("output f32 X\n", "", ("more.type", "type Meters = f64\n")));
		Harness.Fails("type 'Up' holds itself, through Up and Down and Up", With("output f32 X\n", "", ("loop.type", "type Up = Down\ntype Down = Up\n")));
	}
}
