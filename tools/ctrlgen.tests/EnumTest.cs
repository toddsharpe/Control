using System.Linq;
using System.Text.RegularExpressions;

namespace Ctrlgen.Tests;

//An enum is a type like any other: the model's own in a file of its own, named alone anywhere; a command, a calc's param or a machine's output; compared for equality; and named in every schema and in model.json.
[TestClass]
public class EnumTest
{
	//A model enum, which a1's calc writes and a1's commands take.
	private static (string, string)[] Model(params (string, string)[] more) => Harness.Model("calc C\n",
		new[] { ("Band.enum", "enum Band { Low Mid High }\n"), ("C.calc", "calc C\nparam Band Start = Mid\noutput Band Level = Start\n"), ("a.cmd", "commands a on C\nBand Cmd.Band = High\n") }.Concat(more).ToArray());

	[TestMethod]
	public void AModelEnumIsNamedAloneByAnyNodeOrCalcAndTravelsByItsOwnName()
	{
		GeneratorResult result = Harness.Clean(Model(("At.telem", "telemetry At 100_000_000ns\n\tBand Level\n"), ("a.node", "node x 10Hz\ntelemetry At\ncalc C\n\tStart = Low\n")));
		EnumType band = result.Model.Enums.Single();
		Assert.IsNull(band.Owner);
		Assert.AreSame(band, result.Model.Find("a1").Find("Level").Type.Enum);
		Assert.AreSame(band, result.Model.Find("a1").Find("Cmd.Band").Type.Enum);
		Assert.AreEqual(0, (int)result.Model.Find("x1").Find("Level").Default.Elements[0]);
		Assert.AreEqual("e:[Low|Mid|High]:Band;Band:Level", result.Model.Messages.Single(i => i.FullName == "x1.At").Schema);
		StringAssert.Contains(result.Files["t/Types.h"], "namespace T\n{");
		StringAssert.Contains(result.Files["t/Types.h"], "enum class Band : uint32_t");
		StringAssert.Contains(result.Files["t/calc/C.h"], "::T::Band& Level;");
		StringAssert.Contains(result.Files["t/calc/C.h"], "::T::Band Start = ::T::Band::Mid;");
		StringAssert.Contains(result.Files["t/x1/Calcs.h"], "::T::Calc::C::Run<::T::Calc::C::Params{ ::T::Band::Low }>(");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"enums\": \\[\\s*\\{\\s*\"name\": \"Band\",\\s*\"members\": \\[\\s*\"Low\""));
	}

	[TestMethod]
	public void AModelEnumIsDefinedOnceInAFileOfItsOwnAndHiddenByNoNodesEnum()
	{
		Harness.Fails("enum 'Band' is defined twice, first at Band.enum:1", Model(("Two.enum", "enum Band { A B }\n")));
		Harness.Fails("an enum outside a node goes in a .enum file of its own", Model(("x.svc", "enum Gear { Up Down }\n")));
		Harness.Fails("a .enum file holds one enum; give this one a file of its own", Model(("Gear.enum", "enum Gear { Up Down }\nenum Flap { In Out }\n")));
		Harness.Fails("enum 'Nodes' takes a name the model's namespace already holds", Model(("Nodes.enum", "enum Nodes { A B }\n")));
		Harness.Fails("enum 'B' takes a name the model's namespace already holds", Model(("B.enum", "enum B { X Y }\n")));
		Harness.Fails("a's enum 'Band' would hide the model's, at Band.enum:1, wherever a names it alone", Model().Select(i => i.Item1 == "nodes.node" ? (i.Item1, i.Item2.Replace("node a 100Hz\n", "node a 100Hz\nenum Band { X Y }\n")) : i).ToArray());
		Harness.Fails("enum 'Band' lists 'Mid' twice", Model(("Band.enum", "enum Band { Low Mid Mid }\n")).Where(i => i.Item2 != "enum Band { Low Mid High }\n").ToArray());
	}

	[TestMethod]
	public void AnEnumCommandTravelsAsItsOrdinalAndAnOrdinalNoMemberHasIsRefused()
	{
		GeneratorResult result = Harness.Clean(Model());
		Field command = result.Model.Find("a1").Commands.Single();
		Assert.AreEqual(2, (int)command.Default.Elements[0]);
		StringAssert.Contains(result.Files["t/a1/Messages.h"], "if (Control::TakeCommand(frame, in.Cmd.Band, 3))");
		Assert.IsTrue(Regex.IsMatch(result.Files["t/model.json"], "\"code\": 3,\\s*\"members\": \\[\\s*\"Low\""));
		Harness.Fails("command 'Cmd.Bands' is a Band[2]; a command is one value, a primitive or an enum", Model(("b.cmd", "commands b on C\nBand[2] Cmd.Bands\n")));
		Harness.Fails("'Top' is not a member of Band (Low, Mid, High)", Model(("b.cmd", "commands b on C\nBand Cmd.Band = Top\n")));
	}

	[TestMethod]
	public void AMachineWritesAnEnumAndATriggerComparesOneOrABoolOnlyForEquality()
	{
		const string machine = "machine M\noutput Band Gear = Low\ntrigger up -> UP when Level != Low and Seen == true\nstate Down\n\tUP -> Up\nstate Up\n\tat 0 Gear = High\n";
		GeneratorResult result = Harness.Clean(Model(("a.sm", machine), ("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")).Select(Listed).ToArray());
		Assert.AreSame(result.Model.Enums.Single(), result.Model.Find("a1").Find("M.Gear").Type.Enum);
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "in.M.Gear = ::T::Band::High;");
		StringAssert.Contains(result.Files["t/a1/Machines.h"], "state.Level != ::T::Band::Low");

		Harness.Fails("trigger 'up' compares 'Level', a Band, by >; an enum or a bool compares only by == or !=", Model(("a.sm", machine.Replace("Level != Low", "Level > Low")), ("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")).Select(Listed).ToArray());
		Harness.Fails("trigger 'up' compares 'b1.Seen', a bool, by <=", Model(("a.sm", machine.Replace("Seen == true", "Seen <= true")), ("N.share", "share N -> a 100_000_000ns on S\n\tbool Seen\n")).Select(Listed).ToArray());
	}

	//The model with b sharing a its Seen, which a1's machine reads as b1.Seen.
	private static (string, string) Listed((string Name, string Text) file) => file.Name switch
	{
		"nodes.node" => (file.Name, file.Text.Replace("node b 50Hz\n", "node b 50Hz\nshare N\n")),
		"a.sm" => (file.Name, file.Text.Replace("Seen ", "b1.Seen ")),
		_ => file
	};
}
