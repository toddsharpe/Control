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
			List<(string Node, C.ReceiveBlock Block)> receives = all.SelectMany(i => i.Node.Blocks.Select(j => j.Source is C.ReceiveBlock r ? (i.Name, r) : (null, null)).Where(j => j.Item1 != null)).ToList();

			foreach ((string node, C.SendBlock send) in sends.Where(i => i.Block.Peer != null))
			{
				if (receives.Any(i => i.Node == send.Peer && i.Block.Peer == node && i.Block.Message == send.Message))
					continue;
				C.ReceiveBlock named = receives.Where(i => i.Node == send.Peer && i.Block.Peer == node && i.Block.Message.Name == send.Message.Name).Select(i => i.Block).FirstOrDefault();
				if (named != null)
					errors.Add(send.At, $"{node} sends the {send.Message.Name} of {send.Message.File} and {send.Peer} takes the one of {named.Message.File}; two files make two shares, so keep one where both nodes find it");
				else
					errors.Add(send.At, $"{node} sends {send.Message.Name} to {send.Peer}, which does not take it; add share_rx: {{ node: {node}, share: {send.Message.Name} }} to {send.Peer}'s shares");
			}
			foreach ((string node, C.ReceiveBlock receive) in receives)
			{
				if (!sends.Any(i => i.Node == receive.Peer && i.Block.Peer == node && i.Block.Message.Name == receive.Message.Name))
					errors.Add(receive.At, $"{node} takes {receive.Message.Name} from {receive.Peer}, which does not send it; add share_tx: {{ node: {node}, share: {receive.Message.Name} }} to {receive.Peer}'s shares");
			}

			List<(string Node, C.SendBlock Block)> sent = all.SelectMany(i => i.Node.Blocks.Select(j => j.Source is C.SendBlock s ? (i.Node.Host ?? i.Name, s) : (null, null)).Where(j => j.Item1 != null)).ToList();
			foreach (IGrouping<string, (string Node, C.SendBlock Block)> same in sent.GroupBy(i => $"{i.Node}:{Convert.ToHexString(i.Block.Message.Hash)}").Where(i => i.Select(j => j.Block.Message.Name).Distinct().Count() > 1))
			{
				List<string> names = same.Select(i => i.Block.Message.Name).Distinct().ToList();
				errors.Add(same.First(i => i.Block.Message.Name == names[1]).Block.At, $"{same.First().Node}'s {names[0]} and {names[1]} carry the same devices, so no node can tell their frames apart");
			}

			foreach (E.Service service in vehicle.Services.Where(i => i.Shared))
			{
				List<(string Node, C.SendBlock Block)> carried = sends.Where(i => i.Block.Service == service).ToList();
				if (carried.Count > 1)
					errors.Add(carried[1].Block.At, $"shared-memory service '{service.Name}' carries one share from one node to one other, not {carried[0].Block.Message.Name} and {carried[1].Block.Message.Name} both");
			}

			foreach (E.Service service in vehicle.Services.Where(i => i.Limit > 0))
			{
				double bits = sends.Where(i => i.Block.Service == service).Sum(i => i.Block.Message.Parts.Sum(j => j.Size) * 8.0 * 1e9 / i.Block.Message.Period);
				if (bits > service.Limit)
					errors.Add(service.At, $"service '{service.Name}' carries {bits:0} bit/s, past its limit of {service.Limit}");
			}
			return vehicle;
		}
	}
}
