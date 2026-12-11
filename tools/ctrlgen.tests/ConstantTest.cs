using System.Linq;
using System.Numerics;

namespace Ctrlgen.Tests;

//A constant is a name for an exact value, declared in a _const.yaml file, which any expression names and which takes a type only where it is used.
[TestClass]
public class ConstantTest
{
	//A node a running calc W with the calc's properties and what W binds, and the constants a _const.yaml file declares, if any.
	private static (string, string)[] With(string calc, string constants, string bind = "") => Harness.Lone(calc, "", bind).Concat(Constants(constants)).ToArray();

	//A _const.yaml file declaring the constants given, or no file for none.
	private static (string, string)[] Constants(string constants) => constants.Length == 0 ? new (string, string)[0] : new[] { ("k_const.yaml", "constants:\n" + constants) };

	private static Value Default(GeneratorResult result, string field) => result.Model.Find("a1").Find(field).Default;

	//A share from a to b every period the expression gives, with a _const.yaml file's constants.
	private static (string, string)[] Every(string period, string constants = "") =>
		Harness.Model("dispatch: [{ share_tx: { node: b1, share: a_to_b } }]\n", "dispatch: [{ share_rx: { node: a1, share: a_to_b } }]\n", Constants(constants).Prepend(Harness.Share("a_to_b", period, "{ name: Count, type: u8 }")).ToArray());

	[TestMethod]
	public void AConstantIsNamedByAnyExpressionAndTakesTheTypeOfWhereItIsUsed()
	{
		GeneratorResult result = Harness.Clean(With("outputs:\n  - { name: Grid, type: \"f32[Lanes, Lanes + 1]\", default: G * 2 }\n  - { name: Count, type: u8, default: Lanes*3+1 }\n  - { name: Low, type: i16, default: -(Lanes - 5) * 2 }\n",
			"  G: 9.81\n  Lanes: Two\n  Two: 2\n"));
		Field grid = result.Model.Find("a1").Find("Grid");
		CollectionAssert.AreEqual(new[] { 2, 3 }, grid.Type.Extents.ToArray());
		Assert.AreEqual(19.62, (double)grid.Default.Elements[5], 1e-12);
		Assert.AreEqual(new BigInteger(7), Default(result, "Count").Elements[0]);
		Assert.AreEqual(new BigInteger(6), Default(result, "Low").Elements[0]);
	}

	[TestMethod]
	public void ArithmeticIsExactSoAQuotientThatIsNotWholeNeverRoundsToAnInteger()
	{
		GeneratorResult result = Harness.Clean(With("outputs:\n  - { name: A, type: u8, default: 1 + 2 * 3 }\n  - { name: B, type: u8, default: (1 + 2) * 3 }\n  - { name: C, type: u8, default: 10 / 2 }\n  - { name: D, type: f32, default: 10 / 4 }\n  - { name: E, type: u8, default: 7 % 3 }\n  - { name: F, type: u8, default: 0x10 + 1_0 }\n", ""));
		Assert.AreEqual(new BigInteger(7), Default(result, "A").Elements[0]);
		Assert.AreEqual(new BigInteger(9), Default(result, "B").Elements[0]);
		Assert.AreEqual(new BigInteger(5), Default(result, "C").Elements[0]);
		Assert.AreEqual(2.5, (double)Default(result, "D").Elements[0]);
		Assert.AreEqual(new BigInteger(1), Default(result, "E").Elements[0]);
		Assert.AreEqual(new BigInteger(26), Default(result, "F").Elements[0]);

		result = Harness.Clean(With("outputs:\n  - { name: A, type: f64, default: 1.5e3 }\n  - { name: B, type: f64, default: .25 }\n  - { name: C, type: f64, default: 2. }\n  - { name: D, type: f64, default: 5E-1 }\n", ""));
		Assert.AreEqual(1500.0, (double)Default(result, "A").Elements[0]);
		Assert.AreEqual(0.25, (double)Default(result, "B").Elements[0]);
		Assert.AreEqual(2.0, (double)Default(result, "C").Elements[0]);
		Assert.AreEqual(0.5, (double)Default(result, "D").Elements[0]);

		Harness.Fails("'Half (0.5)' is not an integer", With("outputs: [{ name: X, type: u8, default: Half }]\n", "  Half: 1 / 2\n"));
		Harness.Fails("Big (300) does not fit a u8", With("outputs: [{ name: X, type: u8, default: Big }]\n", "  Big: 300\n"));
		Harness.Fails("'(1 / 0)': it divides by zero", With("outputs: [{ name: X, type: f32, default: 1 / 0 }]\n", ""));
		Harness.Fails("'(1.5 % 2)': % takes whole numbers", With("outputs: [{ name: X, type: f32, default: 1.5 % 2 }]\n", ""));
	}

	[TestMethod]
	public void ATimeIsAWholeNumberOfNanosecondsAndNoNumberTakesAUnit()
	{
		Assert.AreEqual(140_000_000L, Harness.Clean(Every("Fast * 2 + Fast * 3 / 2", "  Fast: 40_000_000\n")).Model.Messages.Single().Period);
		Assert.AreEqual(new BigInteger(20_000_000), Default(Harness.Clean(With("outputs: [{ name: X, type: i64, default: Fast }]\n", "  Fast: 20_000_000\n")), "X").Elements[0]);

		Harness.Fails("constant 'Fast': '20ms' has the unit 'ms'; a number takes none, a time being a whole number of nanoseconds", Every("Fast", "  Fast: 20ms\n"));
		Harness.Fails("a_to_b's period is '(Fast / 3)', which is not a whole number of nanoseconds", Every("Fast / 3", "  Fast: 20_000_000\n"));
		Harness.Fails("a1.a_to_b is sent every 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Every("15_000_000"));
	}

	[TestMethod]
	public void ASequencesTimeIsAWholeNumberOfTheNodesCyclesInNanoseconds()
	{
		const string machine = "name: M\noutputs: [{ name: Lamp, type: bool }]\nstates:\n  - name: A\n    sequence:\n      - { time: Dwell, set: { Lamp: true } }\n      - { time: 2 * Dwell + 10_000_000, set: { Lamp: false } }\n";
		GeneratorResult result = Harness.Clean(Harness.Model(("M_sm.yaml", machine), ("k_const.yaml", "constants:\n  Dwell: 30_000_000\n")));
		CollectionAssert.AreEqual(new[] { 3, 7 }, result.Model.Find("a1").Machines.Single().StateList[0].Events.Select(i => i.Tick).ToArray());

		Harness.Fails("a sequence's time is 15000000 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model(("M_sm.yaml", "name: M\noutputs: [{ name: Lamp, type: bool }]\nstates: [{ name: A, sequence: [{ time: 15_000_000, set: { Lamp: true } }] }]\n")));
		Harness.Fails("a sequence's time is -1 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model(("M_sm.yaml", "name: M\noutputs: [{ name: Lamp, type: bool }]\nstates: [{ name: A, sequence: [{ time: 0 - 1, set: { Lamp: true } }] }]\n")));
		Harness.Fails("a sequence's time is 2 ns, which is not a whole number of a1's 10000000 ns cycles", Harness.Model(("M_sm.yaml", "name: M\noutputs: [{ name: Lamp, type: bool }]\nstates: [{ name: A, sequence: [{ time: 2, set: { Lamp: true } }] }]\n")));
	}

	[TestMethod]
	public void AConstantSetsAParamAThresholdOrAnEnumsMember()
	{
		const string calc = "params:\n  - { name: Gain, type: f32 }\n  - { name: Start, type: Band, default: Mid }\noutputs:\n  - { name: Level, type: Band, default: Start }\n  - { name: Count, type: u8 }\n";
		const string machine = "name: M\ntriggers: [{ name: go, command: GO, when: [Count >= Limit + 1] }]\nstates: [{ name: A, transitions: { GO: A } }]\n";
		GeneratorResult result = Harness.Clean(Harness.Lone(calc, "", "Gain: Kp * 2\nStart: Top").Concat(new[]
		{
			("k_const.yaml", "constants:\n  Kp: 1.5\n  Limit: 4\n  Top: High\n"), ("Band_enum.yaml", "name: Band\nmembers: [Low, Mid, High]\n"), ("M_sm.yaml", machine)
		}).ToArray());
		CalcUse use = result.Model.Find("a1").Calcs.Single();
		Assert.AreEqual(3.0, (double)use.Params[0].Elements[0]);
		Assert.AreEqual(2, (int)use.Params[1].Elements[0]);
		Assert.AreEqual(new BigInteger(5), result.Model.Find("a1").Machines.Single().Triggers.Single().Conditions.Single().Threshold);
	}

	[TestMethod]
	public void AConstantIsDeclaredOnceAndNamedAsDeclared()
	{
		Harness.Fails("constant 'G' is declared twice, first at const/k_const.yaml:2", With("outputs: [{ name: X, type: f32 }]\n", "  G: 9.81\n").Append(("j_const.yaml", "constants:\n  G: 10\n")).ToArray());
		Harness.Fails("constant 'A': constant 'B', at const/k_const.yaml:3, has no value", With("outputs: [{ name: X, type: f32 }]\n", "  A: B + 1\n  B: A\n"));
		Harness.Fails("constant 'B': constant 'A' is defined in terms of itself", With("outputs: [{ name: X, type: f32 }]\n", "  A: B + 1\n  B: A\n"));
		Harness.Fails("constant 'Bad': '(true * 2)': 'true' is not a number", With("outputs: [{ name: X, type: f32 }]\n", "  Bad: true * 2\n"));
		Harness.Fails("param 'Gain': 'Kpp' names no constant (did you mean 'Kp'?)", With("params: [{ name: Gain, type: f32 }]\noutputs: [{ name: X, type: f32 }]\n", "  Kp: 1\n", "Gain: Kpp"));
		Harness.Fails("constant 'High' has the name of Band's member High, so a value naming it could mean either", With("outputs: [{ name: X, type: f32 }]\n", "  High: 3\n").Append(("Band_enum.yaml", "name: Band\nmembers: [Low, High]\n")).ToArray());
	}
}
