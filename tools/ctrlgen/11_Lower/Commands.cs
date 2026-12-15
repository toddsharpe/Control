using System;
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

		private IEnumerable<C.Block> Blocks => vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source);

		private static bool Same(E.Service one, E.Service other) => !one.Shared && !other.Shared && one.Port == other.Port && one.Address.SequenceEqual(other.Address);

		private int Burst(C.CommandsBlock commands) =>
			Math.Max(Frames, Blocks.Sum(i => i is C.CommandsBlock other && Same(other.Service, commands.Service) ? other.Commands.Count : 0));

		private List<C.Definition> Arriving(C.Message message)
		{
			List<C.Definition> most = [];
			foreach (C.Block block in Blocks)
			{
				if (block is not C.ReceiveBlock receive || receive.Message.File != message.File || receive.Service.Shared)
					continue;
				List<C.Definition> frames = Blocks.SelectMany(i => i is C.SendBlock send && Same(send.Service, receive.Service) ? send.Message.Frames : []).ToList();
				if (frames.Count > most.Count)
					most = frames;
			}
			return most;
		}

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
