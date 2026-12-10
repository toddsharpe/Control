using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The nearest name to one that names nothing, which an error offers.
public static class Spelling
{
	//How many letters added, dropped or changed turn one name into another.
	public static int Distance(string a, string b)
	{
		int[] previous = Enumerable.Range(0, b.Length + 1).ToArray();
		for (int i = 1; i <= a.Length; i++)
		{
			int[] current = new int[b.Length + 1];
			current[0] = i;
			for (int j = 1; j <= b.Length; j++)
				current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
			previous = current;
		}
		return previous[b.Length];
	}

	//The nearest of some names to one, as an error's last words, or nothing when none is near.
	public static string Suggest(string name, IEnumerable<string> names)
	{
		string best = names.OrderBy(i => Distance(name, i)).FirstOrDefault();
		return best != null && Distance(name, best) < 4 ? $" (did you mean '{best}'?)" : "";
	}
}
