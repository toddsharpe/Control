using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//Telemetry and shares: each definition from its file, each sender's message on its service to its receivers, and each share between a node and its task.
public sealed partial class Builder
{
	//Each device list by name, which a telemetry, share or list includes by it.
	private Dictionary<string, DeviceListDecl> DeviceLists()
	{
		Dictionary<string, DeviceListDecl> lists = new();
		foreach (DeviceListDecl list in _declarations.DeviceLists)
		{
			if (!CheckIdentifier(list.Name, list.Location, "device list name"))
				continue;
			if (!lists.TryAdd(list.Name, list))
				_d.Error(list.Location, $"device list '{list.Name}' is defined twice, first at {lists[list.Name].Location}");
		}
		return lists;
	}

	//A frame's or list's devices with each list it includes spliced in where it names it, in order, every device as its own file writes it, so its type is checked against that file's imports; including names the lists being spliced, outermost first.
	private List<DeviceDecl> Spliced(IEnumerable<DeviceDecl> entries, Dictionary<string, DeviceListDecl> lists, List<string> including)
	{
		List<DeviceDecl> devices = new();
		foreach (DeviceDecl d in entries)
		{
			if (d.Include == null)
			{
				devices.Add(d);
				continue;
			}
			if (!lists.TryGetValue(d.Include, out DeviceListDecl list))
				continue;
			int loop = including.IndexOf(list.Name);
			if (loop >= 0)
			{
				_d.Error(d.Location, $"device list '{list.Name}' includes itself: {string.Join(" includes ", including.Skip(loop).Append(list.Name))}");
				continue;
			}
			including.Add(list.Name);
			devices.AddRange(Spliced(list.Devices, lists, including));
			including.RemoveAt(including.Count - 1);
		}
		return devices;
	}

	//Makes each telemetry and share from its file alone: its devices, each typed with no node in view, and its period, which every node listing it sends.
	private void MessageDefinitions()
	{
		Dictionary<string, DeviceListDecl> lists = DeviceLists();
		foreach (MessageDecl m in _declarations.Messages)
		{
			string kind = m.Telemetry ? "telemetry" : "share";
			MessageDefinition first = _model.MessageDefinitions.FirstOrDefault(i => i.Name == m.Name);
			if (first != null)
			{
				_d.Error(m.Location, $"'{m.Name}' is defined twice, first at {first.Location}");
				continue;
			}

			long period = Period(m);
			MessageDefinition definition = new()
			{
				Name = m.Name,
				Telemetry = m.Telemetry,
				Period = period,
				Phase = Phase(m, period),
				Gates = m.Gates,
				Service = m.Service,
				LinkName = m.Link,
				Location = m.Location
			};
			List<DeviceDecl> devices = Spliced(m.Devices, lists, new List<string>());
			foreach (DeviceDecl d in devices)
				AddDevice(definition, d, kind);
			_model.MessageDefinitions.Add(definition);
		}
	}

	//Adds one device to a telemetry or share, typed by its own file and named apart from the others.
	private void AddDevice(MessageDefinition definition, DeviceDecl d, string kind)
	{
		if (definition.Devices.Any(i => i.Name == d.Name))
		{
			_d.Error(d.Location, $"{definition.Name} names '{d.Name}' twice");
			return;
		}
		DataType type = ResolveDefined(d.Type, kind);
		if (type == null)
			return;

		//A struct device may hold devices beside its members, as a node's struct field may.
		foreach (Device other in definition.Devices)
		{
			string reason = other.Name.StartsWith(d.Name + ".", StringComparison.Ordinal) ? Beside(d.Name, type, other.Name)
				: d.Name.StartsWith(other.Name + ".", StringComparison.Ordinal) ? Beside(other.Name, other.Type, d.Name)
				: null;
			if (reason != null)
			{
				_d.Error(d.Location, $"{definition.Name} carries '{d.Name}' and '{other.Name}', so one is a field and also the group holding the other{reason}");
				return;
			}
		}
		definition.Devices.Add(new Device(d.Name, type, d.Location));
	}

	//A telemetry's or share's period in nanoseconds, or 0 once its error is reported.
	private long Period(MessageDecl m) => Period(m.Period, $"{m.Name}'s period", m.Location);

	//How far into each period a telemetry or share goes, in nanoseconds, or 0 once its error is reported.
	private long Phase(MessageDecl m, long period)
	{
		if (m.Phase == null)
			return 0;

		BigInteger? phase = Nanoseconds(m.Phase, $"{m.Name}'s phase", m.Location);
		if (phase == null)
			return 0;
		if (phase < 0 || phase > long.MaxValue || (period > 0 && phase >= period))
		{
			_d.Error(m.Location, $"{m.Name}'s phase is {phase} ns, which is not within its {period} ns period");
			return 0;
		}
		return (long)phase;
	}

	//Makes a message for each telemetry step of a node's dispatch, sent from the node's own fields on its file's service, and one for each share its share_tx steps send, a route to the one node each step names on the service named for the two; then has each receiver take it at its share_rx step.
	private void Messages()
	{
		Routes();
		HashSet<string> listed = new();
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			if (node == null)
				continue;

			foreach (NameRef step in w.Telemetry)
			{
				if (w.Task)
				{
					_d.Error(step.Location, $"task {w.Definition.Name} sends telemetry '{step.Name}', but a task puts nothing on a service; it shares with the node it runs beside alone");
					continue;
				}
				MessageDefinition definition = _model.MessageDefinitions.FirstOrDefault(i => i.Name == step.Name && i.Telemetry);
				if (definition == null)
					continue;
				listed.Add(definition.Name);
				if (node.MessageSteps.Any(i => i.Sends && i.Name == step.Name))
				{
					_d.Error(step.Location, $"{node.Name} sends telemetry '{step.Name}' in two steps; one step sends it");
					continue;
				}

				Message message = Sent(definition, node);
				if (message == null)
					continue;
				node.MessageSteps.Add(new MessageStep { Message = message, Route = message.Routes[0], Sends = true, Order = w.Order(step), Location = step.Location });
				node.Sends.Add(message);
				_model.Messages.Add(message);
			}

			foreach (IGrouping<string, ShareDecl> entries in w.ShareTx.GroupBy(i => i.Share))
			{
				List<(ShareDecl Entry, Node Peer)> peers = Peers(node, entries, "share_tx");
				MessageDefinition definition = _model.MessageDefinitions.FirstOrDefault(i => i.Name == entries.Key && !i.Telemetry);
				if (definition == null)
					continue;
				listed.Add(definition.Name);

				Message message = definition.Link ? Link(definition, node, peers) : Routed(definition, node, peers);
				if (message == null)
					continue;
				foreach ((ShareDecl entry, Node peer) in peers)
				{
					Route route = message.Routes.FirstOrDefault(i => i.Receiver == peer);
					if (route != null)
						node.MessageSteps.Add(new MessageStep { Message = message, Route = route, Sends = true, Order = w.Order(entry), Location = entry.Location });
				}
				if (message.Link)
				{
					node.Publishes.Add(message);
					message.Receivers[0].Takes.Add(message);
					_model.Links.Add(message);
					continue;
				}

				node.Sends.Add(message);
				foreach (Node receiver in message.Receivers)
					receiver.Receives.Add(message);
				_model.Messages.Add(message);
			}
		}

		//Each node's share_rx steps name a node that sends the share to it, as share_tx's are checked as messages are made, and take it where they stand.
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			if (node == null)
				continue;
			foreach (IGrouping<string, ShareDecl> entries in w.ShareRx.GroupBy(i => i.Share))
			{
				Peers(node, entries, "share_rx");
				foreach (ShareDecl entry in entries)
				{
					Message taken = node.Receives.Concat(node.Takes).FirstOrDefault(i => i.Name == entry.Share && NameFrom(node, i.Sender) == entry.Node);
					if (taken != null && node.TakeOrder(taken) < 0)
						node.MessageSteps.Add(new MessageStep { Message = taken, Order = w.Order(entry), Location = entry.Location });
				}
			}
		}

		foreach (MessageDefinition definition in _model.MessageDefinitions.Where(i => !listed.Contains(i.Name)))
		{
			string kind = definition.Telemetry ? "telemetry" : "share";
			string step = definition.Telemetry ? "telemetry" : "share_tx";
			_d.Error(definition.Location, $"{kind} '{definition.Name}' is sent by no node; add a {step} step to its sender's dispatch");
		}
	}

	//Marks each share an entry gives between a node and one of its tasks as a link, through a triple buffer in the node's memory.
	private void Routes()
	{
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			if (node == null)
				continue;
			foreach (ShareDecl entry in w.ShareTx.Concat(w.ShareRx).Where(i => node.Host != null || node.Tasks.Any(t => t.Definition.Name == i.Node)))
			{
				MessageDefinition share = _model.MessageDefinitions.FirstOrDefault(i => !i.Telemetry && i.Name == entry.Share);
				if (share != null)
					share.Link = true;
			}
		}
	}

	//The node a share entry names on the other end: a physical node, or between a node and its task the other, by its file's name; null after saying why it names none.
	private Node Peer(Node node, ShareDecl entry, string list)
	{
		string owner = node.Host != null ? $"task {node.Definition.Name}" : node.Name;
		if (node.Host != null)
		{
			if (entry.Node == node.Host.Definition.Name)
				return node.Host;
			_d.Error(entry.Location, $"{owner}'s {list} names '{entry.Node}', but a task shares only with the node it runs beside, which it names by its file's name, {node.Host.Definition.Name}");
			return null;
		}
		Node peer = node.Tasks.FirstOrDefault(i => i.Definition.Name == entry.Node) ?? _model.Find(entry.Node);
		if (peer == node)
			_d.Error(entry.Location, $"{owner}'s {list} names {owner} itself");
		else if (peer != null)
			return peer;
		else if (_model.Definitions.FirstOrDefault(i => i.Name == entry.Node) is NodeDefinition definition)
			_d.Error(entry.Location, definition.Task
				? $"'{entry.Node}' is a task of {definition.Host?.Name ?? "no node"}, which shares only with the node it runs beside"
				: $"'{entry.Node}' is a node, not one of its physical nodes; name each by the name its manifest entry gives it{(definition.Instances.Count == 0 ? "" : $", as {string.Join(" or ", definition.Instances.Select(i => i.Name))}")}");
		else
			_d.Error(entry.Location, $"{owner}'s {list} names '{entry.Node}', which is no physical node{Spelling.Suggest(entry.Node, _model.Nodes.Select(i => i.Name))}");
		return null;
	}

	//The nodes a node's entries for one share name, each once with its entry, every one of them listing the share back from it.
	private List<(ShareDecl Entry, Node Peer)> Peers(Node node, IEnumerable<ShareDecl> entries, string list)
	{
		List<(ShareDecl Entry, Node Peer)> peers = new();
		foreach (ShareDecl entry in entries)
		{
			Node peer = Peer(node, entry, list);
			if (peer == null)
				continue;
			if (peers.Any(i => i.Peer == peer))
			{
				_d.Error(entry.Location, $"{node.Name}'s {list} names {{ node: {entry.Node}, share: {entry.Share} }} twice");
				continue;
			}
			peers.Add((entry, peer));
			if (!ListsBack(peer, list == "share_tx" ? "share_rx" : "share_tx", entry.Share, node))
				_d.Error(entry.Location, list == "share_tx"
					? $"{node.Name} sends '{entry.Share}' to {peer.Name}, whose dispatch has no share_rx: {{ node: {NameFrom(peer, node)}, share: {entry.Share} }}"
					: $"{node.Name} takes '{entry.Share}' from {peer.Name}, whose dispatch has no share_tx sending it to {NameFrom(peer, node)}");
		}
		return peers;
	}

	//Whether a node's list has an entry for a share naming another node.
	private bool ListsBack(Node node, string list, string share, Node other)
	{
		Written w = _written.FirstOrDefault(i => Owner(i) == node);
		return w != null && (list == "share_tx" ? w.ShareTx : w.ShareRx).Any(i => i.Share == share && i.Node == NameFrom(node, other));
	}

	//The service a share goes on from one node to another, named for the two, <sender>_to_<receiver>, a task by its file's name, and then its link when its file names one, as _radio; null after saying the model has none.
	private Service RouteService(MessageDefinition m, Node sender, Node receiver, Location location)
	{
		string name = m.LinkName == null ? $"{sender.Callsign}_to_{receiver.Callsign}" : $"{sender.Callsign}_to_{receiver.Callsign}_{m.LinkName}";
		Service service = _model.Services.FirstOrDefault(i => i.Name == name);
		if (service == null)
			_d.Error(location, m.LinkName == null
				? $"share '{m.Name}' goes from {sender.Name} to {receiver.Name} on the service named for the two, '{name}', which the model has not; add it to a _svc.yaml file"
				: $"share '{m.Name}' goes from {sender.Name} to {receiver.Name} over its link, {m.LinkName}, on the service named for the three, '{name}', which the model has not; add it to a _svc.yaml file");
		return service;
	}

	//A share between a node and one of its tasks as its sender puts it in a triple buffer on its schedule, for the one node its entry names, on the shared-memory service named for the two.
	private Message Link(MessageDefinition m, Node sender, List<(ShareDecl Entry, Node Peer)> peers)
	{
		(ShareDecl Entry, Node Peer) other = peers.FirstOrDefault(i => i.Peer.Host != sender && sender.Host != i.Peer);
		if (other.Peer != null)
		{
			_d.Error(other.Entry.Location, $"share '{m.Name}' goes between a node and its task through a triple buffer, so it goes to no other node; give {sender.Name}'s to {other.Peer.Name} a share of its own");
			return null;
		}
		if (peers.Count != 1)
			return null;
		Service service = RouteService(m, sender, peers[0].Peer, peers[0].Entry.Location);
		if (service == null)
			return null;
		if (!service.Shared)
		{
			_d.Error(peers[0].Entry.Location, $"share '{m.Name}' goes between a node and its task through a triple buffer, but its service, '{service.Name}', is a socket; declare it shared: true");
			return null;
		}
		return new Message { Definition = m, Sender = sender, Routes = { new Route(peers[0].Peer, service) } };
	}

	//A telemetry as the node listing it sends it in a frame on its file's service, to whatever outside the model listens, so no node takes it.
	private Message Sent(MessageDefinition m, Node sender)
	{
		Service service = FindService(m.Service, m.Location, m.Name);
		if (service == null)
			return null;
		return new Message { Definition = m, Sender = sender, Routes = { new Route(null, service) } };
	}

	//A share as the node sends it in a frame to each peer its share_tx steps name, each on the service named for the two.
	private Message Routed(MessageDefinition m, Node sender, List<(ShareDecl Entry, Node Peer)> peers)
	{
		Message message = new() { Definition = m, Sender = sender };
		foreach ((ShareDecl entry, Node peer) in peers)
		{
			Service service = RouteService(m, sender, peer, entry.Location);
			if (service == null)
				continue;
			message.Routes.Add(new Route(peer, service));
		}
		return message.Routes.Count > 0 ? message : null;
	}
}
