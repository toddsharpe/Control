using System.Collections.Generic;
using System.Linq;
using ctrlgen.FindDeps;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.GatherTypes
{
	/*
	 * Symbols.
	 */
	public record Constant(P.Text Name, P.Text Value, string File);

	public record EnumType(string Owner, string Name, List<string> Members, string File, P.Source At)
	{
		public string SchemaName => Owner == null ? Name : $"{Owner}.{Name}";
	}

	public record Typedef(P.Text Name, P.Text Target, string File);

	public record Symbols(Files Files, List<Constant> Constants, List<EnumType> Enums, Dictionary<string, Typedef> Typedefs, Dictionary<string, HashSet<string>> Imports, Dictionary<string, HashSet<string>> Runners, Dictionary<string, string> Names)
	{
		public bool Sees(string from, string declared) => from == null || declared == null || from == declared || (Imports.TryGetValue(from, out HashSet<string> seen) && seen.Contains(declared))
			|| (Runners.TryGetValue(declared, out HashSet<string> nodes) && nodes.Any(i => i == from || (seen != null && seen.Contains(i))));

		public IEnumerable<string> ConstantNames => Constants.Select(i => i.Name.Value).Distinct();

		public EnumType Enum(string owner, string name) => Enums.FirstOrDefault(i => i.Owner == owner && i.Name == name);

		public static string Hidden(string what, string declared) =>
			$"{what} is declared in {declared}, which this file does not import; add {System.IO.Path.GetFileNameWithoutExtension(declared)} to its imports";
	}
}
