using System;
using System.Collections.Generic;
using System.Linq;
using ctrlgen.BuildModel;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Phases
{
	public static class CheckModel
	{
		public static Vehicle Run(Vehicle vehicle, Errors errors)
		{
			List<(Node Node, string Name)> all = vehicle.Nodes.SelectMany(i => i.Tasks.Select(j => (j, j.Name)).Prepend((i, i.Name))).ToList();
			List<(string Node, C.SendBlock Block)> sends = all.SelectMany(i => i.Node.Blocks.Select(j => j.Source is C.SendBlock s ? (i.Name, s) : (null, null)).Where(j => j.Item1 != null)).ToList();

			List<(string Node, C.SendBlock Block)> sent = all.SelectMany(i => i.Node.Blocks.Select(j => j.Source is C.SendBlock s ? (i.Node.Host ?? i.Name, s) : (null, null)).Where(j => j.Item1 != null)).ToList();
			foreach (IGrouping<string, (string Node, C.SendBlock Block)> same in sent.GroupBy(i => $"{i.Node}:{Convert.ToHexString(i.Block.Message.Hash)}").Where(i => i.Select(j => j.Block.Message.Name).Distinct().Count() > 1))
			{
				List<string> names = same.Select(i => i.Block.Message.Name).Distinct().ToList();
				errors.Add(same.First(i => i.Block.Message.Name == names[1]).Block.At, $"{same.First().Node}'s {names[0]} and {names[1]} carry the same devices, so no node can tell their frames apart");
			}

			foreach (E.Service service in vehicle.Services.Where(i => i.Local))
			{
				List<(string Node, C.SendBlock Block)> carried = sends.Where(i => i.Block.Service == service).ToList();
				if (carried.Count > 1)
					errors.Add(carried[1].Block.At, $"shared-memory service '{service.Name}' carries one share from one node to one other, not {carried[0].Block.Message.Name} and {carried[1].Block.Message.Name} both");
			}

			foreach (E.Service service in vehicle.Services.Where(i => i.Limit > 0))
			{
				double bits = sends.Where(i => i.Block.Service == service).Sum(i => i.Block.Message.Bits);
				if (bits > service.Limit)
					errors.Add(service.At, $"service '{service.Name}' carries {bits:0} bit/s, past its limit of {service.Limit}");
			}
			return vehicle;
		}
	}
}
