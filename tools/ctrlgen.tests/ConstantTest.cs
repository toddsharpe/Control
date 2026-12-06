using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//A constant is a name for an exact value, declared in a .const file, which any expression names and which takes a type only where it is used.
[TestClass]
public class ConstantTest
{
	//A node a running calc W with the calc's lines, and the constants a .const file declares.
	private static (string, string)[] With(string calc, string constants, string more = "") => Harness.Lone(calc, more).Append(("k.const", constants)).ToArray();

	private static Value Default(GeneratorResult result, string field) => result.Model.Find("a1").Find(field).Default;

	[TestMethod]
	public void AConstantIsNamedByAnyExpressionAndTakesTheTypeOfWhereItIsUsed()
	{
		GeneratorResult result = Harness.Clean(With("output f32[Lanes, Lanes + 1] Grid = G * 2\noutput u8 Count = Lanes*3+1\noutput i16 Low = -(Lanes - 5) * 2\n", "const G = 9.81\nconst Lanes = Two\nconst Two = 2\n"));
		Field grid = result.Model.Find("a1").Find("Grid");
		CollectionAssert.AreEqual(new[] { 2, 3 }, grid.Type.Extents.ToArray());
		Assert.AreEqual(19.62, (double)grid.Default.Elements[5], 1e-12);
		Assert.AreEqual(new BigInteger(7), Default(result, "Count").Elements[0]);
		Assert.AreEqual(new BigInteger(6), Default(result, "Low").Elements[0]);
	}

	[TestMethod]
	public void ArithmeticIsExactSoAQuotientThatIsNotWholeNeverRoundsToAnInteger()
	{
		GeneratorResult result = Harness.Clean(With("output u8 A = 1 + 2 * 3\noutput u8 B = (1 + 2) * 3\noutput u8 C = 10 / 2\noutput f32 D = 10 / 4\noutput u8 E = 7 % 3\noutput u8 F = 0x10 + 1_0\n", ""));
		Assert.AreEqual(new BigInteger(7), Default(result, "A").Elements[0]);
		Assert.AreEqual(new BigInteger(9), Default(result, "B").Elements[0]);
		Assert.AreEqual(new BigInteger(5), Default(result, "C").Elements[0]);
		Assert.AreEqual(2.5, (double)Default(result, "D").Elements[0]);
		Assert.AreEqual(new BigInteger(1), Default(result, "E").Elements[0]);
		Assert.AreEqual(new BigInteger(26), Default(result, "F").Elements[0]);

		Harness.Fails("'Half (0.5)' is not an integer", With("output u8 X = Half\n", "const Half = 1 / 2\n"));
		Harness.Fails("Big (300) does not fit a u8", With("output u8 X = Big\n", "const Big = 300\n"));
		Harness.Fails("'(1 / 0)': it divides by zero", With("output f32 X = 1 / 0\n", ""));
		Harness.Fails("'(1.5 % 2)': % takes whole numbers", With("output f32 X = 1.5 % 2\n", ""));
	}

	[TestMethod]
	public void ANumberWithAUnitIsATimeWhichOnlyAPeriodAndATickTake()
	{
		GeneratorResult result = Harness.Clean(Harness.Model("share M\n", ("M.share", "share M -> b Fast * 2 + 1.5 * Fast on S\n\tu8 Count\n"), ("k.const", "const Fast = 20ms\n")));
		Assert.AreEqual(70_000_000L, result.Model.Messages.Single().Period);

		Harness.Fails("'(Fast + 1)': a time and a number do not add; give the number a unit", Harness.Model("share M\n", ("M.share", "share M -> b Fast + 1 on S\n\tu8 Count\n"), ("k.const", "const Fast = 20ms\n")));
		Harness.Fails("'0.5ns' is not a whole number of nanoseconds", With("output f32 X\n", "const Tiny = 0.5ns\n"));
		Harness.Fails("'Fast (20000000ns)' is a time, which only a message's period and an event's tick take", With("output f32 X = Fast\n", "const Fast = 20ms\n"));
		Harness.Fails("a1.M is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model("share M\n", ("M.share", "share M -> b 15ms on S\n\tu8 Count\n")));
	}

	[TestMethod]
	public void AnEventsTickIsACountOfCyclesOrATimeThatIsAWholeNumberOfThem()
	{
		const string machine = "machine M\noutput bool Lamp\nstate A\n\tat Dwell Lamp = true\n\tat 2 * Dwell + 10ms Lamp = false\n";
		GeneratorResult result = Harness.Clean(Harness.Model(("a.sm", machine), ("k.const", "const Dwell = 30ms\n")));
		CollectionAssert.AreEqual(new[] { 3, 7 }, result.Model.Find("a1").Machines.Single().StateList[0].Events.Select(i => i.Tick).ToArray());

		Harness.Fails("an event is at 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model(("a.sm", "machine M\noutput bool Lamp\nstate A\n\tat 15ms Lamp = true\n")));
		Harness.Fails("an event is at '(0 - 1)', which is not a count of cycles", Harness.Model(("a.sm", "machine M\noutput bool Lamp\nstate A\n\tat 0 - 1 Lamp = true\n")));
	}

	[TestMethod]
	public void AConstantSetsAParamAThresholdOrAnEnumsMember()
	{
		const string calc = "param f32 Gain\nparam Band Start = Mid\noutput Band Level = Start\noutput u8 Count\n";
		const string machine = "machine M\ntrigger go -> GO when Count >= Limit + 1\nstate A\n\tGO -> A\n";
		GeneratorResult result = Harness.Clean(With(calc, "const Kp = 1.5\nconst Limit = 4\nconst Top = High\n", "\tGain = Kp * 2\n\tStart = Top\nmachine M\n").Append(("Band.enum", "enum Band { Low Mid High }\n")).Append(("M.sm", machine)).ToArray());
		CalcUse use = result.Model.Find("a1").Calcs.Single();
		Assert.AreEqual(3.0, (double)use.Params[0].Elements[0]);
		Assert.AreEqual(2, (int)use.Params[1].Elements[0]);
		Assert.AreEqual(new BigInteger(5), result.Model.Find("a1").Machines.Single().Triggers.Single().Conditions.Single().Threshold);
	}

	[TestMethod]
	public void AConstantIsDeclaredOnceInAConstFileAndNamedAsDeclared()
	{
		Harness.Fails("constant 'G' is declared twice, first at k.const:1", With("output f32 X\n", "const G = 9.81\nconst G = 10\n"));
		Harness.Fails("a constant goes in a .const file", With("output f32 X\n", "").Append(("x.svc", "const G = 9.81\n")).ToArray());
		Harness.Fails("constant 'A': constant 'B', at k.const:2, has no value", With("output f32 X\n", "const A = B + 1\nconst B = A\n"));
		Harness.Fails("constant 'B': constant 'A' is defined in terms of itself", With("output f32 X\n", "const A = B + 1\nconst B = A\n"));
		Harness.Fails("constant 'Bad': '(true * 2)': 'true' is not a number", With("output f32 X\n", "const Bad = true * 2\n"));
		Harness.Fails("param 'Gain': 'Kpp' names no constant (did you mean 'Kp'?)", With("param f32 Gain\noutput f32 X\n", "const Kp = 1\n", "\tGain = Kpp\n"));
		Harness.Fails("constant 'High' has the name of Band's member High, so a value naming it could mean either", With("output f32 X\n", "const High = 3\n").Append(("Band.enum", "enum Band { Low High }\n")).ToArray());
	}
}
