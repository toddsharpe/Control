using System.Collections.Generic;

namespace Ctrlgen;

//What a token is: a name or path, a number, or punctuation.
public enum TokenKind
{
	Word,
	Number,
	Symbol
}

//One token of a model file's scalar, an expression, a type or a field's name.
public sealed record Token(TokenKind Kind, string Text, Location Location)
{
	public bool Is(string text) => Text == text;
}

//Splits one scalar of a model file into tokens, a # starting a comment that runs to its end.
public static class Lexer
{
	private static readonly string[] Symbols = { "->", ">=", "<=", "==", "!=", "{", "}", "[", "]", ",", "=", "<", ">", ":", "+", "-", "*", "/", "%", "(", ")" };

	//Tokenizes a scalar, or reports the first character no token starts with and returns null.
	public static List<Token> Tokenize(string line, Location location, Diagnostics diagnostics)
	{
		List<Token> tokens = new();
		int i = 0;
		while (i < line.Length)
		{
			char c = line[i];
			if (char.IsWhiteSpace(c))
			{
				i++;
				continue;
			}
			if (c == '#')
				break;

			string symbol = MatchSymbol(line, i);
			if (symbol != null)
			{
				tokens.Add(new Token(TokenKind.Symbol, symbol, location));
				i += symbol.Length;
			}
			else if (StartsNumber(line, i))
			{
				int start = i;
				i = ScanNumber(line, i);
				tokens.Add(new Token(TokenKind.Number, line[start..i], location));
			}
			else if (char.IsAsciiLetter(c) || c == '_')
			{
				//A * belongs to a word only after a dot, as a wildcard such as Baro.* is written, so G*2 is three tokens.
				int start = i;
				while (i < line.Length && (char.IsAsciiLetterOrDigit(line[i]) || line[i] == '_' || line[i] == '.' || (line[i] == '*' && line[i - 1] == '.')))
					i++;
				tokens.Add(new Token(TokenKind.Word, line[start..i], location));
			}
			else
			{
				diagnostics.Error(location, $"unexpected character '{c}'");
				return null;
			}
		}

		return tokens;
	}

	private static string MatchSymbol(string line, int at)
	{
		foreach (string symbol in Symbols)
		{
			if (string.CompareOrdinal(line, at, symbol, 0, symbol.Length) == 0)
				return symbol;
		}

		return null;
	}

	private static bool StartsNumber(string line, int at)
	{
		char c = line[at];
		if (char.IsAsciiDigit(c))
			return true;

		return c == '.' && at + 1 < line.Length && char.IsAsciiDigit(line[at + 1]);
	}

	//Digits with an optional fraction and exponent, then any letters, so 100Hz and 20ms are one token; an underscore between digits separates them, and a minus is an operator.
	private static int ScanNumber(string line, int at)
	{
		int i = at;
		while (i < line.Length && (char.IsAsciiDigit(line[i]) || line[i] == '.' || (line[i] == '_' && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1]))))
			i++;

		if (i + 1 < line.Length && (line[i] == 'e' || line[i] == 'E'))
		{
			int exponent = i + 1;
			if (exponent < line.Length && (line[exponent] == '+' || line[exponent] == '-'))
				exponent++;
			if (exponent < line.Length && char.IsAsciiDigit(line[exponent]))
			{
				i = exponent;
				while (i < line.Length && char.IsAsciiDigit(line[i]))
					i++;
			}
		}

		while (i < line.Length && char.IsAsciiLetterOrDigit(line[i]))
			i++;

		return i;
	}
}
