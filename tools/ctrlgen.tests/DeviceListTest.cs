using System.Linq;

namespace Ctrlgen.Tests;

//A device list holds devices a telemetry, share or another list includes where it names it, so frames share a part.
[TestClass]
public class DeviceListTest
{
	//Base, Baro.Altitude with what it is taken from but whether the operator overrides it, a bool, which goes last, and Outer, which includes Base.
	private static readonly (string, string) Base = ("Base_devices.yaml", "name: Base\ndevices: [{ name: Baro.Altitude, type: f32 }, { name: Baro.Altitude_ctrl, type: f32 }, { name: Baro.Altitude_operator, type: f32 }]\n");

	//Count with what it is taken from, then both overrides.
	private const string Tail = "{ name: Count, type: u8 }, { name: Count_ctrl, type: u8 }, { name: Count_operator, type: u8 }, { name: Baro.Altitude_override, type: bool }, { name: Count_override, type: bool }";
	private static readonly (string, string) Outer = ("Outer_devices.yaml", "name: Outer\ndevices: [{ include: Base }]\n");

	//The base model with a sending telemetry At, carrying the devices given, and the lists given.
	private static (string, string)[] Sending(string devices, params (string, string)[] lists) =>
		Harness.Model("dispatch: [{ telemetry: At }]\n", lists.Prepend(Harness.Telem("At", "100_000_000", devices)).ToArray());

	[TestMethod]
	public void AFrameCarriesAListsDevicesWhereItIncludesIt()
	{
		GeneratorResult spliced = Harness.Clean(Sending("{ include: Outer }, " + Tail, Outer, Base));
		GeneratorResult written = Harness.Clean(Sending("{ name: Baro.Altitude, type: f32 }, { name: Baro.Altitude_ctrl, type: f32 }, { name: Baro.Altitude_operator, type: f32 }, " + Tail));
		MessageDefinition at = spliced.Model.MessageDefinitions.Single(i => i.Name == "At");
		CollectionAssert.AreEqual(new[] { "Baro.Altitude", "Baro.Altitude_ctrl", "Baro.Altitude_operator", "Count", "Count_ctrl", "Count_operator", "Baro.Altitude_override", "Count_override" }, at.Devices.Select(i => i.Name).ToArray());
		MessageDefinition plain = written.Model.MessageDefinitions.Single(i => i.Name == "At");
		Assert.AreEqual(plain.Schema, at.Schema);
		CollectionAssert.AreEqual(plain.Hash, at.Hash);
		Assert.AreEqual(written.Files["t/message/At.h"], spliced.Files["t/message/At.h"]);

		//Rendered alone, the telemetry reads the lists it includes.
		(GeneratorResult alone, Diagnostics diagnostics) = Harness.Render("At_telem.yaml", Harness.Telem("At", "100_000_000", "{ include: Outer }, " + Tail), Outer, Base, ("net_svc.yaml", Harness.Services));
		Assert.IsFalse(diagnostics.Failed, string.Join("\n", diagnostics.Errors));
		Assert.AreEqual(written.Files["t/message/At.h"], alone.Files["t/message/At.h"]);
	}

	[TestMethod]
	public void AListsTypesAreTheOnesItsOwnFileImports()
	{
		//At imports the services alone, which import nothing, so it sees Band only if Levels' imports reach At.
		(string, string)[] Level(string imports) => Harness.Model("dispatch: [{ calc: V }, { telemetry: At }]\n",
			("V_calc.yaml", "name: V\noutputs: [{ name: Level, type: Band }]\n"), ("Band_enum.yaml", "name: Band\nmembers: [Low, High]\n"),
			Harness.Telem("At", "100_000_000", "{ include: Levels }", more: "imports: [net_svc]\n"), ("Levels_devices.yaml", $"name: Levels\nimports: [{imports}]\ndevices: [{{ name: Level, type: Band }}, {{ name: Level_ctrl, type: Band }}, {{ name: Level_operator, type: Band }}, {{ name: Level_override, type: bool }}]\n"))
			.Select(i => i.Item1 == "net_svc.yaml" ? (i.Item1, i.Item2 + "imports: []\n") : i).ToArray();
		Harness.Clean(Level("Band_enum"));
		Harness.Fails("type 'Band' is declared in enum/Band_enum.yaml, which this file does not import; add Band_enum to its imports", Level(""));
	}

	[TestMethod]
	public void AListIsIncludedOnceAndNeverInsideItself()
	{
		Harness.Fails("At names 'Baro.Altitude' twice", Sending("{ include: Base }, { name: Baro.Altitude, type: f32 }", Base));
		Harness.Fails("At names 'Baro.Altitude' twice", Sending("{ include: Base }, { include: Outer }", Base, Outer));
		Harness.Fails("device list 'Loop1' includes itself: Loop1 includes Loop2 includes Loop1", Sending("{ include: Loop1 }", ("Loop1_devices.yaml", "name: Loop1\ndevices: [{ include: Loop2 }]\n"), ("Loop2_devices.yaml", "name: Loop2\ndevices: [{ include: Loop1 }, { name: Count, type: u8 }]\n")));
		Harness.Fails("device list 'Nope' would be", Sending("{ include: Nope }"));
		Harness.Fails("'name' is not one of an included device list's properties: include", Sending("{ include: Base, name: Count }", Base));
		Harness.Fails("a device list needs 'devices'", Sending("{ include: Empty }", ("Empty_devices.yaml", "name: Empty\n")));
	}
}
