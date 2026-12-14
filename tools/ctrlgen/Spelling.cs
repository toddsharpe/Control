using System;
using System.Collections.Generic;
using System.Linq;

namespace ctrlgen
{
	public static class Spelling
	{
		public static bool Identifier(string name) => name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(i => char.IsAsciiLetterOrDigit(i) || i == '_');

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
