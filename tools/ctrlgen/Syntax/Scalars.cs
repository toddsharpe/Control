using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ctrlgen;

//Thrown to abandon the rest of an item once its error is reported, so the next item is still read.
internal sealed class Abandoned : Exception
{
}

//What a token is: a name or path, a number, or punctuation.
internal enum TokenKind
{
	Word,
	Number,
	Symbol
}

//One token of a scalar.
internal sealed record Token(TokenKind Kind, string Text)
{
	public bool Is(string text) => Text == text;
}

//One scalar of a model file as its tokens, an expression, a type, a condition or a field's name, read left to right; each error is reported at the scalar's line and abandons the item.
internal sealed class Scalar
{
	private static readonly string[] Symbols = { "->", ">=", "<=", "==", "!=", "{", "}", "[", "]", ",", "=", "<", ">", ":", "+", "-", "*", "/", "%", "(", ")" };

	private static readonly HashSet<string> Comparisons = new() { "==", "!=", "<", "<=", ">", ">=" };

	private readonly List<Token> _tokens = new();
	private readonly Diagnostics _diagnostics;
	private int _at;

	//Splits a scalar's text into tokens, a # starting a comment that runs to its end, and refuses one with none.
	public Scalar(string text, Location location, Diagnostics diagnostics, string what)
	{
		Location = location;
		_diagnostics = diagnostics;
		int i = 0;
		while (i < text.Length)
		{
			char c = text[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			if (c == '#')
				break;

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
				//A * belongs to a word only after a dot, as a wildcard such as Baro.* is written, so G*2 is three tokens.
				while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.' || (text[i] == '*' && text[i - 1] == '.')))
					i++;
				_tokens.Add(new Token(TokenKind.Word, text[start..i]));
			}
			else
			{
				Fail($"unexpected character '{c}'");
			}
		}

		if (_tokens.Count == 0)
			Fail($"expected {what}");
	}

	public Location Location { get; }

	//Where a number ends: digits with an optional fraction and exponent, then any letters, so 100Hz and 20ms are one token; an underscore between digits separates them, and a minus is an operator.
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
			Fail($"expected {expected} at the end");
		return _tokens[_at++];
	}

	private string Word(string expected)
	{
		Token token = Next(expected);
		if (token.Kind != TokenKind.Word)
			Fail($"expected {expected}, found '{token.Text}'");
		return token.Text;
	}

	private void Expect(string symbol)
	{
		Token token = Next($"'{symbol}'");
		if (!token.Is(symbol))
			Fail($"expected '{symbol}', found '{token.Text}'");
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
		int value = 0;
		if (token.Kind != TokenKind.Number || !int.TryParse(token.Text.Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value))
			Fail($"expected {expected}, found '{token.Text}'");
		return value;
	}

	private void End()
	{
		if (!AtEnd)
			Fail($"unexpected '{_tokens[_at].Text}'");
	}

	private void Fail(string message)
	{
		_diagnostics.Error(Location, message);
		throw new Abandoned();
	}

	//The whole scalar as one expression.
	public Expr Expression()
	{
		Expr expr = Sum();
		End();
		return expr;
	}

	//The whole scalar as a type: a name, then any extents in brackets, or empty brackets for a list of it.
	public TypeRef Type()
	{
		string name = Word("a type");
		List<Expr> extents = new();
		bool list = false;
		if (Accept("["))
		{
			list = Accept("]");
			if (!list)
			{
				do
					extents.Add(Sum());
				while (Accept(","));
				Expect("]");
			}
		}
		End();
		return new TypeRef(name, extents, Location, list);
	}

	//The whole scalar as a trigger's condition, <field> <op> <value>.
	public ConditionDecl Condition()
	{
		string field = Word("a field");
		Token op = Next("a comparison");
		if (!Comparisons.Contains(op.Text))
			Fail($"expected a comparison (== != < <= > >=), found '{op.Text}'");
		Expr value = Sum();
		End();
		return new ConditionDecl(field, op.Text, value, Location);
	}

	//The whole scalar as what a bind gives a local name: a lone name, perhaps with an element's indices, which is a field to wire or a constant or member to set as the calc's port or param decides, or any other expression, a value.
	public BindDecl Bind(string local, Location location)
	{
		string path = null;
		List<int> indices = new();
		ValueRef value;
		if (Peek()?.Kind == TokenKind.Word && (Peek(1) == null || Peek(1).Is("[")))
		{
			path = Word("a field or a value");
			value = new ValueRef(null, new NameExpr(path, Location), Location);
			if (Accept("["))
			{
				do
					indices.Add(Integer("an index"));
				while (Accept(","));
				Expect("]");
			}
		}
		else
		{
			value = new ValueRef(null, Sum(), Location);
		}
		End();
		return new BindDecl(local, path, indices, value, location);
	}

	//Terms joined by + and -, each of factors joined by *, / and %, climbing by precedence.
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
			left = new BinaryExpr(op.Text, left, Sum(precedence), Location);
		}
	}

	//A number, a name, a negated factor or a parenthesized expression.
	private Expr Factor()
	{
		if (Accept("-"))
			return new NegateExpr(Factor(), Location);
		if (Accept("("))
		{
			Expr inner = Sum();
			Expect(")");
			return inner;
		}

		Token token = Next("a value");
		if (token.Kind == TokenKind.Symbol)
			Fail($"expected a value, found '{token.Text}'");
		return token.Kind == TokenKind.Number ? new NumberExpr(token.Text, Location) : new NameExpr(token.Text, Location);
	}
}
