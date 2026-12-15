using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.EvalExpressions
{
	public sealed record Name(string Text)
	{
		public override string ToString() => Text;
	}

	public sealed class Evaluator(Symbols symbols, Errors errors)
	{
		public const string Period = "period";

		private readonly Dictionary<string, object> _values = [];
		private readonly Dictionary<string, Expr> _parsed = [];
		private readonly HashSet<string> _failed = [];
		private readonly List<string> _evaluating = [];

		public Dictionary<string, object> Locals { get; set; }

		public void Settle()
		{
			if (symbols.Constants.TryGetValue(Period, out GatherTypes.Constant taken))
				errors.Add(taken.Name.At, $"constant '{Period}' takes the name a node's own period goes by; name it apart");
			foreach (string name in symbols.Constants.Keys.ToList())
				Lookup(name, out _);
		}

		public object Settled(string constant) => _values.GetValueOrDefault(constant);

		public object Evaluate(Expr expr, string file, out string error)
		{
			error = null;
			switch (expr)
			{
				case NumberExpr n:
					return Number(n.Text, out error);
				case NameExpr n:
					if (symbols.Constants.TryGetValue(n.Name, out GatherTypes.Constant named) && !symbols.Sees(file, named.File))
					{
						error = Symbols.Hidden($"constant '{n.Name}'", named.File);
						return null;
					}
					return Lookup(n.Name, out error);
				case NegateExpr u:
				{
					object value = Evaluate(u.Operand, file, out error);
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
					object left = Evaluate(b.Left, file, out error);
					if (left == null)
						return null;
					object right = Evaluate(b.Right, file, out error);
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

		public Untyped Untyped(Expr expr, string file)
		{
			object value = Evaluate(expr, file, out string error);
			if (value == null)
				return new Untyped(expr, null, error);
			return new Untyped(expr, value, value is Name unknown ? $"'{unknown.Text}' names no constant{Spelling.Suggest(unknown.Text, symbols.Constants.Keys)}" : null);
		}

		public Value Value(P.Value written, DataType type, string file, string what)
		{
			List<object> elements = [];
			return Fill(written, type, file, elements, what) ? new Value(elements) : null;
		}

		public BigInteger? Whole(P.Text text, string file, string what)
		{
			Expr expr = Parse(text, what);
			if (expr == null)
				return null;
			object value = Evaluate(expr, file, out string error);
			if (value is BigInteger whole)
				return whole;
			errors.Add(text.At, value == null ? $"{what}: {error}" : $"{what} is '{text.Value}' ({Show(value)}), which is not a whole number");
			return null;
		}

		public Expr Parse(P.Text text, string what)
		{
			try
			{
				return Scalar.Expression(text.Value, what);
			}
			catch (ScalarError e)
			{
				errors.Add(text.At, e.Message);
				return null;
			}
		}

		private bool Fill(P.Value written, DataType type, string file, List<object> elements, string what)
		{
			if (type.IsArray)
			{
				if (written.Items == null)
				{
					List<object> one = [];
					if (!Fill(written, type.Element(), file, one, what))
						return false;
					for (int i = 0; i < type.Count; i++)
						elements.AddRange(one);
					return true;
				}
				if (written.Items.Count == type.Count)
					return written.Items.All(i => Fill(i, type.Element(), file, elements, what));
				if (type.Extents.Count > 1 && written.Items.Count == type.Extents[0])
					return written.Items.All(i => Fill(i, type with { Extents = type.Extents.Skip(1).ToList(), IsList = false }, file, elements, what));
				errors.Add(written.At, $"{what} is a {type}, so its list needs {type.Count} values, not {written.Items.Count}");
				return false;
			}
			if (written.Items != null)
			{
				errors.Add(written.At, $"{what} is a {type}, so it takes one value, not a list");
				return false;
			}
			Expr expr = Parse(written.Scalar, "a value");
			if (expr == null)
				return false;
			object element = Untyped(expr, file).Fit(type, out string error);
			if (element == null)
			{
				errors.Add(written.At, $"{what}: {error}");
				return false;
			}
			elements.Add(element);
			return true;
		}

		private object Lookup(string name, out string error)
		{
			error = null;
			if (name == "true" || name == "false")
				return name == "true";
			if (Locals != null && Locals.TryGetValue(name, out object local))
				return local;
			if (!symbols.Constants.TryGetValue(name, out GatherTypes.Constant constant))
				return new Name(name);
			if (_values.TryGetValue(name, out object known))
				return known;
			string where = $"{constant.Name.At.File}:{constant.Name.At.Line}";
			if (_failed.Contains(name))
			{
				error = $"constant '{name}', at {where}, has no value";
				return null;
			}
			if (_evaluating.Contains(name))
			{
				error = $"constant '{name}' is defined in terms of itself";
				return null;
			}
			_evaluating.Add(name);
			if (!_parsed.TryGetValue(name, out Expr expr))
				_parsed[name] = expr = Parse(constant.Value, $"constant '{name}'");
			string why = null;
			object value = expr == null ? null : Evaluate(expr, constant.File, out why);
			_evaluating.Remove(name);
			if (value == null)
			{
				_failed.Add(name);
				if (expr != null)
					errors.Add(constant.Name.At, $"constant '{name}': {why}");
				error = $"constant '{name}', at {where}, has no value";
				return null;
			}
			_values[name] = value;
			return value;
		}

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

		private static object Number(string text, out string error)
		{
			error = null;
			string plain = text.Replace("_", "");
			if (plain.StartsWith("0x") || plain.StartsWith("0X"))
			{
				if (plain.Length > 2 && BigInteger.TryParse("0" + plain[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out BigInteger hex))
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
						return x % y == 0 ? x / y : (double)x / (double)y;
					default:
						return x % y;
				}
			}
			double p = left is BigInteger i ? (double)i : (double)left;
			double q = right is BigInteger j ? (double)j : (double)right;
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

		public static string Show(object value) => value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);
	}
}
