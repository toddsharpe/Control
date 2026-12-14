using System.Collections.Generic;
using System.Linq;
using ctrlgen.Lower;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer
	{
		private const int Frames = 2;

		private const string CommandsBlock = "::Control::Commands";

		private static string Endpoint(E.Service service) => $"{{ Net::ipv4_addr_t({string.Join(", ", service.Address)}), {service.Port} }}";

		private static List<Item> CommandTable(C.CommandsBlock commands) => Listed(commands.Commands.Select(i =>
			(Item)L($"{{ {i.Hash}u, state.{i.Field}{(i.Type.Enum == null ? "" : $", {i.Type.Enum.Members.Count}u")} }}")));

		private static List<Item> Listed(IEnumerable<Item> items)
		{
			List<Item> all = items.ToList();
			return all.Select((item, i) => i + 1 == all.Count ? item : item is Braces braces ? braces with { Tail = "," } : L($"{((Line)item).Text},")).ToList();
		}
	}
}
