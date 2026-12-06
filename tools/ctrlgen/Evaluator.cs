using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//A time in nanoseconds, which a number with a unit is.
public readonly record struct Time(BigInteger Nanoseconds)
{
	public override string ToString() => $"{Nanoseconds}ns";
}

//A name no constant has, which only an enum's member can be.
public sealed record Name(string Text)
{
	public override string ToString() => Text;
}

//Evaluates expressions exactly, before a type takes them: an integer is a BigInteger, a real a double, a time a Time, true and false a bool, and any other name a Name.
public sealed class Evaluator
{
	private static readonly Regex NumberPattern = new(@"^(?<digits>(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?)(?<unit>[A-Za-z]*)$");

	private static readonly Dictionary<string, long> Units = new() { ["ns"] = 1, ["us"] = 1_000, ["ms"] = 1_000_000, ["s"] = 1_000_000_000 };

	private readonly Diagnostics _d;
	private readonly Visibility _visibility;
	private readonly Dictionary<string, ConstantSyntax> _constants = new();
	private readonly Dictionary<string, object> _values = new();
	private readonly HashSet<string> _failed = new();
	private readonly List<string> _evaluating = new();

	public Evaluator(Diagnostics diagnostics, Visibility visibility)
	{
		_d = diagnostics;
		_visibility = visibility;
	}

	public IEnumerable<ConstantSyntax> Constants => _constants.Values;

	public bool IsConstant(string name) => _constants.ContainsKey(name);

	//Declares a constant, or reports it declared twice.
	public void Declare(ConstantSyntax constant)
	{
		if (_constants.TryGetValue(constant.Name, out ConstantSyntax first))
			_d.Error(constant.Location, $"constant '{constant.Name}' is declared twice, first at {first.Location}");
		else
			_constants[constant.Name] = constant;
	}

	//Evaluates every constant, so one nothing names still reports its errors.
	public void Settle()
	{
		foreach (string name in _constants.Keys)
			Lookup(name, out _);
	}

	//Evaluates an expression, or returns null and says why.
	public object Evaluate(ExprSyntax expr, out string error)
	{
		error = null;
		switch (expr)
		{
			case NumberSyntax n:
				return Number(n.Text, out error);
			case NameSyntax n:
				if (_constants.TryGetValue(n.Name, out ConstantSyntax named) && !_visibility.Sees(n.Location, named.Location))
				{
					error = Visibility.Hidden($"constant '{n.Name}'", named.Location);
					return null;
				}
				return Lookup(n.Name, out error);
			case UnarySyntax u:
			{
				object value = Evaluate(u.Operand, out error);
				if (value == null)
					return null;
				object negated = value switch
				{
					BigInteger i => -i,
					double d => -d,
					Time t => new Time(-t.Nanoseconds),
					_ => null
				};
				if (negated == null)
					error = $"'{Show(value)}' is not a number";
				return negated;
			}
			case BinarySyntax b:
			{
				object left = Evaluate(b.Left, out error);
				if (left == null)
					return null;
				object right = Evaluate(b.Right, out error);
				if (right == null)
					return null;
				object result = Apply(b.Op, left, right, out string why);
				if (result == null)
					error = $"'{b}': {why}";
				return result;
			}
			default:
				throw new InvalidOperationException($"no value for {expr.GetType().Name}");
		}
	}

	//Evaluates an expression as one scalar of a type, a primitive or an enum, or returns null and says why.
	public object Element(ExprSyntax expr, FieldType type, out string error)
	{
		object value = Evaluate(expr, out error);
		if (value == null)
			return null;

		string text = expr is NumberSyntax || value is Name || value is bool ? expr.ToString() : $"{expr} ({Show(value)})";
		error = null;
		if (type.Enum != null)
		{
			int ordinal = value is Name name ? type.Enum.Members.ToList().IndexOf(name.Text) : -1;
			if (ordinal < 0)
				error = $"'{text}' is not a member of {type.Enum.SchemaName} ({string.Join(", ", type.Enum.Members)})";
			return ordinal < 0 ? null : ordinal;
		}

		if (value is Name unknown && type.Primitive != Primitive.Bool)
		{
			string suggestion = _constants.Keys.OrderBy(i => Resolver.Distance(unknown.Text, i)).FirstOrDefault(i => Resolver.Distance(unknown.Text, i) < 4);
			error = $"'{unknown.Text}' names no constant{(suggestion == null ? "" : $" (did you mean '{suggestion}'?)")}";
			return null;
		}
		if (value is Time)
		{
			error = $"'{text}' is a time, which only a period, a phase and a sequence's time take";
			return null;
		}

		Primitive primitive = type.Primitive;
		if (primitive == Primitive.Bool)
		{
			if (value is bool b)
				return b;
			error = $"'{text}' is not a bool; write true or false";
			return null;
		}

		if (Primitives.IsFloat(primitive))
		{
			double number = value switch
			{
				BigInteger i => (double)i,
				double d => d,
				_ => double.NaN
			};
			if (!double.IsFinite(number) || (primitive == Primitive.F32 && Math.Abs(number) > float.MaxValue))
			{
				error = $"'{text}' is not a finite {Primitives.Name(primitive)}";
				return null;
			}
			return number;
		}

		if (value is not BigInteger integer)
		{
			error = $"'{text}' is not an integer";
			return null;
		}
		if (integer < Primitives.Min(primitive) || integer > Primitives.Max(primitive))
		{
			error = $"{text} does not fit a {Primitives.Name(primitive)}";
			return null;
		}
		return integer;
	}

	private object Lookup(string name, out string error)
	{
		error = null;
		if (name == "true" || name == "false")
			return name == "true";
		if (!_constants.TryGetValue(name, out ConstantSyntax constant))
			return new Name(name);
		if (_values.TryGetValue(name, out object known))
			return known;
		if (_failed.Contains(name))
		{
			error = $"constant '{name}', at {constant.Location}, has no value";
			return null;
		}
		if (_evaluating.Contains(name))
		{
			error = $"constant '{name}' is defined in terms of itself";
			return null;
		}

		_evaluating.Add(name);
		object value = Evaluate(constant.Value, out string why);
		_evaluating.Remove(name);
		if (value == null)
		{
			_failed.Add(name);
			_d.Error(constant.Location, $"constant '{name}': {why}");
			error = $"constant '{name}', at {constant.Location}, has no value";
			return null;
		}

		_values[name] = value;
		return value;
	}

	//A number as written: hex or decimal, an integer without a point or exponent, a time with a unit of ns, us, ms or s.
	private static object Number(string text, out string error)
	{
		error = null;
		string plain = text.Replace("_", "");
		if (plain.StartsWith("0x") || plain.StartsWith("0X"))
		{
			if (BigInteger.TryParse("0" + plain[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out BigInteger hex))
				return hex;
			error = $"'{text}' is not a number";
			return null;
		}

		Match match = NumberPattern.Match(plain);
		if (!match.Success)
		{
			error = $"'{text}' is not a number";
			return null;
		}

		string digits = match.Groups["digits"].Value;
		string unit = match.Groups["unit"].Value;
		bool whole = digits.All(char.IsAsciiDigit);
		if (unit.Length == 0)
		{
			if (whole)
				return BigInteger.Parse(digits, CultureInfo.InvariantCulture);
			double real = double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);
			if (double.IsFinite(real))
				return real;
			error = $"'{text}' is not a finite number";
			return null;
		}

		if (!Units.TryGetValue(unit, out long scale))
		{
			error = $"'{text}' has the unit '{unit}'; a time takes ns, us, ms or s";
			return null;
		}
		if (whole)
			return new Time(BigInteger.Parse(digits, CultureInfo.InvariantCulture) * scale);
		if (!decimal.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal fraction))
		{
			error = $"'{text}' is not a time a build can hold";
			return null;
		}
		return Whole(fraction * scale, out error, text);
	}

	private static object Apply(string op, object left, object right, out string error)
	{
		error = null;
		if (left is Time a && right is Time b)
		{
			switch (op)
			{
				case "+":
					return new Time(a.Nanoseconds + b.Nanoseconds);
				case "-":
					return new Time(a.Nanoseconds - b.Nanoseconds);
				case "/" or "%" when b.Nanoseconds.IsZero:
					error = "it divides by zero";
					return null;
				case "/":
					return Quotient(a.Nanoseconds, b.Nanoseconds);
				case "%":
					return new Time(a.Nanoseconds % b.Nanoseconds);
				default:
					error = "two times do not multiply";
					return null;
			}
		}

		if (left is Time || right is Time)
		{
			Time time = left is Time l ? l : (Time)right;
			object number = left is Time ? right : left;
			if (number is not (BigInteger or double))
			{
				error = $"'{Show(number)}' is not a number";
				return null;
			}
			if (op == "*" || (op == "/" && left is Time))
				return Scale(time, number, op == "/", out error);

			error = op is "+" or "-" ? "a time and a number do not add; give the number a unit" : $"a time does not take {op} with a number";
			return null;
		}

		if (left is not (BigInteger or double) || right is not (BigInteger or double))
		{
			error = $"'{Show(left is BigInteger or double ? right : left)}' is not a number";
			return null;
		}

		if (left is BigInteger x && right is BigInteger y)
		{
			switch (op)
			{
				case "+":
					return x + y;
				case "-":
					return x - y;
				case "*":
					return x * y;
				case "/" or "%" when y.IsZero:
					error = "it divides by zero";
					return null;
				case "/":
					return Quotient(x, y);
				default:
					return x % y;
			}
		}

		double p = Convert.ToDouble(left is BigInteger i ? (double)i : left, CultureInfo.InvariantCulture);
		double q = Convert.ToDouble(right is BigInteger j ? (double)j : right, CultureInfo.InvariantCulture);
		if (op == "%")
		{
			error = "% takes whole numbers";
			return null;
		}
		if (op == "/" && q == 0)
		{
			error = "it divides by zero";
			return null;
		}

		double result = op switch { "+" => p + q, "-" => p - q, "*" => p * q, _ => p / q };
		if (double.IsFinite(result))
			return result;
		error = "it is not a finite number";
		return null;
	}

	//A value as an error message spells it, a bool as true or false.
	private static string Show(object value) => value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);

	//A whole quotient as an integer, so 10 / 2 is 5, and any other as a real, so 1 / 3 never rounds to 0.
	private static object Quotient(BigInteger x, BigInteger y) => x % y == 0 ? x / y : (object)((double)x / (double)y);

	//A time multiplied or divided by a number, which must come to whole nanoseconds.
	private static object Scale(Time time, object number, bool divide, out string error)
	{
		error = null;
		if (number is BigInteger n)
		{
			if (!divide)
				return new Time(time.Nanoseconds * n);
			if (n.IsZero)
			{
				error = "it divides by zero";
				return null;
			}
			if (time.Nanoseconds % n == 0)
				return new Time(time.Nanoseconds / n);
			error = "it is not a whole number of nanoseconds";
			return null;
		}

		try
		{
			decimal factor = (decimal)(double)number;
			if (divide && factor == 0)
			{
				error = "it divides by zero";
				return null;
			}
			decimal ns = divide ? (decimal)time.Nanoseconds / factor : (decimal)time.Nanoseconds * factor;
			return Whole(ns, out error, null);
		}
		catch (OverflowException)
		{
			error = "it is not a time a build can hold";
			return null;
		}
	}

	private static object Whole(decimal ns, out string error, string text)
	{
		error = null;
		if (ns == decimal.Truncate(ns))
			return new Time(new BigInteger(ns));
		error = text == null ? "it is not a whole number of nanoseconds" : $"'{text}' is not a whole number of nanoseconds";
		return null;
	}
}
