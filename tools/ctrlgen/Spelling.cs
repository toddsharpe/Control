using System;
using System.Collections.Generic;
using System.Linq;

namespace ctrlgen
{
	public static class Spelling
	{
		private static readonly HashSet<string> Keywords =
		[
			"alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "bool", "break", "case", "catch", "char", "char8_t", "char16_t", "char32_t", "class", "compl", "concept", "const",
			"consteval", "constexpr", "constinit", "const_cast", "continue", "co_await", "co_return", "co_yield", "decltype", "default", "delete", "do", "double", "dynamic_cast", "else", "enum",
			"explicit", "export", "extern", "false", "float", "for", "friend", "goto", "if", "inline", "int", "long", "mutable", "namespace", "new", "noexcept", "not", "not_eq", "nullptr", "operator",
			"or", "or_eq", "private", "protected", "public", "register", "reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static", "static_assert", "static_cast", "struct",
			"switch", "template", "this", "thread_local", "throw", "true", "try", "typedef", "typeid", "typename", "union", "unsigned", "using", "virtual", "void", "volatile", "wchar_t", "while",
			"xor", "xor_eq"
		];

		private static readonly HashSet<string> Macros =
		[
			"EOF", "errno", "INFINITY", "INT8_MAX", "INT8_MIN", "INT16_MAX", "INT16_MIN", "INT32_MAX", "INT32_MIN", "INT64_MAX", "INT64_MIN", "NAN", "NULL", "SIZE_MAX", "stderr",
			"stdin", "stdout", "UINT8_MAX", "UINT16_MAX", "UINT32_MAX", "UINT64_MAX"
		];

		private static readonly HashSet<string> Calls = ["assert", "offsetof", "RET_IF_NOT"];

		private static readonly HashSet<string> Runtime = ["Control", "Net", "Platform", "std"];

		private static readonly HashSet<string> Sized = ["int8_t", "int16_t", "int32_t", "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t"];

		public static bool Folder(string name) => name.Length > 0 && char.IsAsciiLetterOrDigit(name[0]) && name.All(i => char.IsAsciiLetterOrDigit(i) || i is '_' or '-' or '.');

		public static bool Identifier(string name) => name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(i => char.IsAsciiLetterOrDigit(i) || i == '_');

		public static string Taken(string name, bool member = false) => Keywords.Contains(name) ? $"{name} is a word C++ keeps for itself"
			: Sized.Contains(name) ? $"{name} is a type the generated code is written with"
			: Macros.Contains(name) || !member && Calls.Contains(name) ? $"{name} is a macro, which the compiler rewrites wherever it is written"
			: !member && Runtime.Contains(name) ? $"{name} is a namespace the generated code reads from"
			: null;

		public static bool Reserved(string name) => Taken(name) != null;

		public static string Fault(string name, bool member = false) => !Identifier(name) ? "a name is a letter or an underscore, then letters, digits and underscores" : Taken(name, member);

		public static bool Written(string type) => Sized.Contains(type) || type == "size_t";

		public static string Group(string name) => Sized.Contains(name + "_t") ? $"the fields under {name} are kept in a type named {name}_t, which the generated code is written with" : null;

		public static string Suggest(string name, IEnumerable<string> known)
		{
			string close = known.OrderBy(i => Distance(name, i)).FirstOrDefault(i => Distance(name, i) < 4);
			return close == null ? "" : $" (did you mean '{close}'?)";
		}

		public static int Distance(string a, string b)
		{
			int[] row = Enumerable.Range(0, b.Length + 1).ToArray();
			for (int i = 1; i <= a.Length; i++)
			{
				int diagonal = row[0];
				row[0] = i;
				for (int j = 1; j <= b.Length; j++)
				{
					int above = row[j];
					row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
					diagonal = above;
				}
			}
			return row[b.Length];
		}
	}
}
