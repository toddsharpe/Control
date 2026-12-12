using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//A name no constant has, which only an enum's member can be.
public sealed record Name(string Text)
{
	public override string ToString() => Text;
}

//Evaluates expressions exactly, before a type takes them: an integer is a BigInteger, a real a double, true and false a bool, and any other name a Name; then fits what it found to the type that takes it. A time is a whole number of nanoseconds, as any other integer is.
public sealed class Evaluator
{
	private readonly Diagnostics _d;
	private readonly Visibility _visibility;
	private readonly Dictionary<string, ConstantDecl> _constants = new();
	private readonly Dictionary<string, object> _values = new();
	private readonly HashSet<string> _failed = new();
	private readonly List<string> _evaluating = new();

	public Evaluator(Diagnostics diagnostics, Visibility visibility)
	{
		_d = diagnostics;
		_visibility = visibility;
	}

	public IEnumerable<ConstantDecl> Constants => _constants.Values;

	//Declares a constant, or reports it declared twice.
	public void Declare(ConstantDecl constant)
	{
		if (_constants.TryGetValue(constant.Name, out ConstantDecl first))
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
	public object Evaluate(Expr expr, out string error)
	{
		error = null;
		switch (expr)
		{
			case NumberExpr n:
				return Number(n.Text, out error);

			case NameExpr n:
				if (_constants.TryGetValue(n.Name, out ConstantDecl named) && !_visibility.Sees(n.Location, named.Location))
				{
					error = Visibility.Hidden($"constant '{n.Name}'", named.Location);
					return null;
				}
				return Lookup(n.Name, out error);

			case NegateExpr u:
			{
				object value = Evaluate(u.Operand, out error);
				if (value == null)
					return null;
				object negated = value switch
				{
					BigInteger i => -i,
					double d => -d,
					_ => null
				};
				if (negated == null)
					error = $"'{Show(value)}' is not a number";
				return negated;
			}

			case BinaryExpr b:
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
	public object Element(Expr expr, DataType type, out string error)
	{
		object value = Evaluate(expr, out error);
		if (value == null)
			return null;

		string text = expr is NumberExpr || value is Name || value is bool ? expr.ToString() : $"{expr} ({Show(value)})";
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
			string suggestion = _constants.Keys.OrderBy(i => Spelling.Distance(unknown.Text, i)).FirstOrDefault(i => Spelling.Distance(unknown.Text, i) < 4);
			error = $"'{unknown.Text}' names no constant{(suggestion == null ? "" : $" (did you mean '{suggestion}'?)")}";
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

	//Resolves a value as written against a type: one value fills every slot of an array, a list gives each slot its own, and a struct takes a list of its members; null once its error is reported.
	public Value Value(ValueRef written, DataType type, string what)
	{
		List<object> elements = new();
		return Fill(written, type, elements, what) ? new Value(elements) : null;
	}

	private bool Fill(ValueRef written, DataType type, List<object> elements, string what)
	{
		if (type.IsArray)
		{
			if (!written.IsList)
			{
				List<object> one = new();
				if (!Fill(written, type.Element, one, what))
					return false;
				for (int i = 0; i < type.Count; i++)
					elements.AddRange(one);
				return true;
			}
			if (written.Items.Count == type.Count)
				return written.Items.All(i => Fill(i, type.Element, elements, what));
			if (type.Extents.Count > 1 && written.Items.Count == type.Extents[0])
				return written.Items.All(i => Fill(i, type.Inner, elements, what));

			_d.Error(written.Location, $"{what} is a {type}, so its list needs {type.Count} values, not {written.Items.Count}");
			return false;
		}

		if (type.Struct != null)
		{
			List<StructMember> members = type.Struct.Members;
			if (!written.IsList || written.Items.Count != members.Count)
			{
				_d.Error(written.Location, $"{what} is a {type}, so it takes a list of its {members.Count} members, [{string.Join(", ", members.Select(i => i.Name))}]");
				return false;
			}
			for (int i = 0; i < members.Count; i++)
			{
				if (!Fill(written.Items[i], members[i].Type, elements, $"{what} member {members[i].Name}"))
					return false;
			}
			return true;
		}

		if (written.IsList)
		{
			_d.Error(written.Location, $"{what} is a {type}, so it takes one value, not a list");
			return false;
		}

		object element = Element(written.Expr, type, out string error);
		if (element == null)
		{
			_d.Error(written.Location, $"{what}: {error}");
			return false;
		}
		elements.Add(element);
		return true;
	}

	//What a name stands for: true or false, a constant's value, evaluated once, or the name itself when no constant has it.
	private object Lookup(string name, out string error)
	{
		error = null;
		if (name == "true" || name == "false")
			return name == "true";
		if (!_constants.TryGetValue(name, out ConstantDecl constant))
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

	//Splits a number into its digits, with an optional fraction and exponent, and any letters after them, which no number may have, false when it is neither, as 1.5e3 and 20ms are both.
	private static bool Split(string text, out string digits, out string unit)
	{
		digits = unit = null;
		int at = 0;
		int Run(int from)
		{
			while (from < text.Length && char.IsAsciiDigit(text[from]))
				from++;
			return from;
		}

		if (at < text.Length && char.IsAsciiDigit(text[at]))
		{
			at = Run(at);
			if (at < text.Length && text[at] == '.')
				at = Run(at + 1);
		}
		else if (at + 1 < text.Length && text[at] == '.' && char.IsAsciiDigit(text[at + 1]))
		{
			at = Run(at + 1);
		}
		else
		{
			return false;
		}

		if (at < text.Length && (text[at] == 'e' || text[at] == 'E'))
		{
			int exponent = at + 1 < text.Length && (text[at + 1] == '+' || text[at + 1] == '-') ? at + 2 : at + 1;
			if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
				at = Run(exponent);
		}
		if (!text[at..].All(char.IsAsciiLetter))
			return false;
		digits = text[..at];
		unit = text[at..];
		return true;
	}

	//A number as written: hex or decimal, an integer without a point or exponent, and never with a unit, since a time is a whole number of nanoseconds.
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

		if (!Split(plain, out string digits, out string unit))
		{
			error = $"'{text}' is not a number";
			return null;
		}

		if (unit.Length > 0)
		{
			error = $"'{text}' has the unit '{unit}'; a number takes none, a time being a whole number of nanoseconds";
			return null;
		}
		if (digits.All(char.IsAsciiDigit))
			return BigInteger.Parse(digits, CultureInfo.InvariantCulture);
		double real = double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);
		if (double.IsFinite(real))
			return real;
		error = $"'{text}' is not a finite number";
		return null;
	}

	private static object Apply(string op, object left, object right, out string error)
	{
		error = null;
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

	//A value as an error spells it, a bool as true or false.
	private static string Show(object value) => value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);

	//A whole quotient as an integer, so 10 / 2 is 5, and any other as a real, so 1 / 3 never rounds to 0.
	private static object Quotient(BigInteger x, BigInteger y) => x % y == 0 ? x / y : (object)((double)x / (double)y);
}
