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

		private static readonly Name CommandsBlock = Global("Control", "Commands");

		private IEnumerable<C.Block> Blocks => vehicle.Nodes.SelectMany(i => i.Tasks.Prepend(i)).SelectMany(i => i.Blocks).Select(i => i.Source);

		private static bool Same(E.Service one, E.Service other) => !one.Local && !other.Local && one.Port == other.Port && one.Address.SequenceEqual(other.Address);

		private int Burst(C.CommandsBlock commands) =>
			System.Math.Max(Frames, Blocks.Sum(i => i is C.CommandsBlock other && Same(other.Service, commands.Service) ? other.Commands.Count : 0));

		private List<int> Arriving(C.Message message)
		{
			List<int> most = [];
			foreach (C.Block block in Blocks)
			{
				if (block is not C.ReceiveBlock receive || receive.Message.File != message.File || receive.Service.Local)
					continue;
				List<int> frames = Blocks.SelectMany(i => i is C.SendBlock send && Same(send.Service, receive.Service) ? send.Message.Burst : []).ToList();
				if (frames.Count > most.Count)
					most = frames;
			}
			return most;
		}

		private static Init Endpoint(E.Service service) =>
			new(null, [new Call(Id("Net", "ipv4_addr_t"), [.. service.Address.Select(i => (Expr)new Number(i))]), new Number(service.Port)]);

		private static List<Expr> CommandTable(C.CommandsBlock commands) =>
			[.. commands.Commands.Select(i => (Expr)new Init(null, [new Number(i.Hash, NumberKind.HexUnsigned), Path(Id("state"), i.Field), .. i.Type.Enum == null ? [] : (Expr[])[new Number(i.Type.Enum.Members.Count, NumberKind.Unsigned)]]))];
	}
}
