using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.EvalExpressions
{
	public sealed class ScalarError(string message) : Exception(message);

	public sealed class Scalar
	{
		private enum TokenKind
		{
			Word,
			Number,
			Symbol
		}

		private sealed record Token(TokenKind Kind, string Text)
		{
			public bool Is(string text) => Text == text;
		}

		private static readonly string[] Symbols = [">=", "<=", "==", "!=", "[", "]", ",", "<", ">", "+", "-", "*", "/", "%", "(", ")"];
		private static readonly HashSet<string> Comparisons = ["==", "!=", "<", "<=", ">", ">="];

		private const int MaxTokens = 256;

		private readonly List<Token> _tokens = [];
		private int _at;

		private Scalar(string text, string what)
		{
			int i = 0;
			while (i < text.Length)
			{
				char c = text[i];
				if (char.IsWhiteSpace(c))
				{
					i++;
					continue;
				}
				int start = i;
				string symbol = Array.Find(Symbols, s => string.CompareOrdinal(text, i, s, 0, s.Length) == 0);
				if (symbol != null)
				{
					i += symbol.Length;
					_tokens.Add(new Token(TokenKind.Symbol, symbol));
				}
				else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
				{
					i = EndOfNumber(text, i);
					_tokens.Add(new Token(TokenKind.Number, text[start..i]));
				}
				else if (char.IsAsciiLetter(c) || c == '_')
				{
					while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.'))
						i++;
					_tokens.Add(new Token(TokenKind.Word, text[start..i]));
				}
				else
				{
					throw new ScalarError($"unexpected character '{c}'");
				}
			}
			if (_tokens.Count == 0)
				throw new ScalarError($"expected {what}");
			if (_tokens.Count > MaxTokens)
				throw new ScalarError($"{what} runs to {_tokens.Count} names, numbers and symbols; one takes {MaxTokens} at most");
		}

		public static Expr Expression(string text, string what)
		{
			Scalar s = new(text, what);
			Expr expr = s.Sum();
			s.End();
			return expr;
		}

		public static (string Name, List<Expr> Extents, bool List) Type(string text)
		{
			Scalar s = new(text, "a type");
			string name = s.Word("a type");
			List<Expr> extents = [];
			bool list = false;
			if (s.Accept("["))
			{
				list = s.Accept("]");
				if (!list)
				{
					do
						extents.Add(s.Sum());
					while (s.Accept(","));
					s.Expect("]");
				}
			}
			s.End();
			return (name, extents, list);
		}

		public static Condition Condition(P.Text text, Func<Expr, P.Source, Untyped> value)
		{
			Scalar s = new(text.Value, "a condition such as cmd.arm == true");
			string field = s.Word("a field");
			Token op = s.Next("a comparison");
			if (!Comparisons.Contains(op.Text))
				throw new ScalarError($"expected a comparison (== != < <= > >=), found '{op.Text}'");
			Expr compared = s.Sum();
			s.End();
			return new Condition(field, op.Text, value(compared, text.At), text.At);
		}

		public static Bind Bind(string local, P.Value value, Func<Expr, P.Source, Untyped> untyped)
		{
			if (value.Items != null)
				return new Bind(local, null, [], null, value.Items.Select(i => Bind(local, i, untyped)).ToList(), value.At);

			Scalar s = new(value.Scalar.Value, "a field or a value");
			if (s.Peek()?.Kind == TokenKind.Word && (s.Peek(1) == null || s.Peek(1).Is("[")))
			{
				string path = s.Word("a field or a value");
				List<int> indices = [];
				if (s.Accept("["))
				{
					do
						indices.Add(s.Integer("an index"));
					while (s.Accept(","));
					s.Expect("]");
				}
				s.End();
				return new Bind(local, path, indices, untyped(new NameExpr(path), value.At), null, value.At);
			}
			Expr expr = s.Sum();
			s.End();
			return new Bind(local, null, [], untyped(expr, value.At), null, value.At);
		}

		private static int EndOfNumber(string text, int at)
		{
			int i = at;
			while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.' || (text[i] == '_' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))))
				i++;
			if (i + 1 < text.Length && (text[i] == 'e' || text[i] == 'E'))
			{
				int exponent = i + 1;
				if (exponent < text.Length && (text[exponent] == '+' || text[exponent] == '-'))
					exponent++;
				if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
				{
					i = exponent;
					while (i < text.Length && char.IsAsciiDigit(text[i]))
						i++;
				}
			}
			while (i < text.Length && char.IsAsciiLetterOrDigit(text[i]))
				i++;
			return i;
		}

		private bool AtEnd => _at >= _tokens.Count;

		private Token Peek(int ahead = 0) => _at + ahead < _tokens.Count ? _tokens[_at + ahead] : null;

		private Token Next(string expected)
		{
			if (AtEnd)
				throw new ScalarError($"expected {expected} at the end");
			return _tokens[_at++];
		}

		private string Word(string expected)
		{
			Token token = Next(expected);
			if (token.Kind != TokenKind.Word)
				throw new ScalarError($"expected {expected}, found '{token.Text}'");
			return token.Text;
		}

		private void Expect(string symbol)
		{
			Token token = Next($"'{symbol}'");
			if (!token.Is(symbol))
				throw new ScalarError($"expected '{symbol}', found '{token.Text}'");
		}

		private bool Accept(string text)
		{
			if (AtEnd || !_tokens[_at].Is(text))
				return false;
			_at++;
			return true;
		}

		private int Integer(string expected)
		{
			Token token = Next(expected);
			if (token.Kind != TokenKind.Number || !int.TryParse(token.Text.Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out int value))
				throw new ScalarError($"expected {expected}, found '{token.Text}'");
			return value;
		}

		private void End()
		{
			if (!AtEnd)
				throw new ScalarError($"unexpected '{_tokens[_at].Text}'");
		}

		private Expr Sum(int floor = 0)
		{
			Expr left = Factor();
			while (true)
			{
				Token op = Peek();
				int precedence = op == null || op.Kind != TokenKind.Symbol ? 0 : op.Text switch { "*" or "/" or "%" => 2, "+" or "-" => 1, _ => 0 };
				if (precedence <= floor)
					return left;
				_at++;
				left = new BinaryExpr(op.Text, left, Sum(precedence));
			}
		}

		private Expr Factor()
		{
			if (Accept("-"))
				return new NegateExpr(Factor());
			if (Accept("("))
			{
				Expr inner = Sum();
				Expect(")");
				return inner;
			}
			Token token = Next("a value");
			if (token.Kind == TokenKind.Symbol)
				throw new ScalarError($"expected a value, found '{token.Text}'");
			return token.Kind == TokenKind.Number ? new NumberExpr(token.Text) : new NameExpr(token.Text);
		}
	}
}
