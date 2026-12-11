using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//Telemetry, shares and consoles: each definition from its file, each sender's message on its service to its receivers, each share between a node and its task, and the copies and receipts receivers hold.
public sealed partial class Analyzer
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

	//Makes each telemetry and share from its file alone: its devices, each typed with no node in view, its period and its frame's schema, which every node listing it sends.
	private void MessageDefinitions()
	{
		Dictionary<string, DeviceListDecl> lists = DeviceLists();
		foreach (MessageDecl m in _declarations.Messages)
		{
			string kind = m.Telemetry ? "telemetry" : "share";
			if (!CheckIdentifier(m.Name, m.Location, $"{kind} name"))
				continue;
			MessageDefinition first = _model.MessageDefinitions.FirstOrDefault(i => i.Name == m.Name);
			if (first != null)
			{
				_d.Error(m.Location, $"'{m.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (m.Name == "Payload")
			{
				_d.Error(m.Location, $"{kind} 'Payload' takes the name its header gives the struct of its devices");
				continue;
			}
			if (m.Name is "Inputs" or "Outputs")
			{
				_d.Error(m.Location, $"{kind} '{m.Name}' takes the name its header gives a view of it");
				continue;
			}

			long period = Period(m);
			foreach (string gate in m.Gates)
				CheckPath(gate, m.Location, "gate");
			MessageDefinition definition = new()
			{
				Name = m.Name,
				Telemetry = m.Telemetry,
				Period = period,
				Phase = Phase(m, period),
				Gates = m.Gates,
				Service = m.Service,
				Location = m.Location
			};
			List<DeviceDecl> devices = Spliced(m.Devices, lists, new List<string>());
			foreach (DeviceDecl d in devices)
				AddDevice(definition, d, kind);
			if (devices.Count == 0)
				_d.Error(m.Location, $"{m.Name} carries no fields");

			definition.Schema = Schema.Text(definition.Devices);
			definition.Hash = Schema.Hash(definition.Schema);
			definition.Stream = Schema.Stream(definition.Schema);
			if (definition.FrameSize > _mtu)
				_d.Error(m.Location, $"{m.Name} is a {definition.FrameSize}-byte frame, past the {_mtu} bytes a datagram carries");
			if (definition.Fragments > Frame.MaxFragments)
				_d.Error(m.Location, $"{m.Name}'s schema needs {definition.Fragments} fragments, past the {Frame.MaxFragments} decode.py accepts");
			Service service = _model.Services.FirstOrDefault(i => i.Name == definition.Service);
			if (service is { Max: > 0 } && definition.FrameSize > service.Max)
				_d.Error(m.Location, $"{m.Name} is a {definition.FrameSize}-byte frame, past the {service.Max} bytes '{service.Name}' carries");
			_model.MessageDefinitions.Add(definition);
		}
	}

	//Adds one device to a telemetry or share, typed by its own file and named apart from the others and from what its header declares.
	private void AddDevice(MessageDefinition definition, DeviceDecl d, string kind)
	{
		if (!CheckPath(d.Name, d.Location, "device name"))
			return;
		string first = d.Name.Split('.')[0];
		if (first == "Each")
		{
			_d.Error(d.Location, $"device '{d.Name}' starts with Each, which its header names the function walking the devices");
			return;
		}
		if (first == MessageDefinition.Receipt)
		{
			_d.Error(d.Location, $"device '{d.Name}' starts with Receipt, which its header's Outputs names the receipt a receiver counts it in by");
			return;
		}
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

	//Why a field of the type given cannot also be the group holding another, or null when it can: a single struct holds fields beside its members, so long as none takes a member's name.
	private static string Beside(string outer, DataType type, string inner)
	{
		StructType holder = type.IsArray ? null : type.Struct;
		if (holder == null)
			return ", which only a struct field may be";
		string next = inner[(outer.Length + 1)..].Split('.')[0];
		return holder.Members.Any(i => i.Name == next) ? $", whose struct {holder.Name} has a member '{next}' already" : null;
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

	//Makes a message for each telemetry and share step of a node's dispatch, each sending its definition's devices from the node's own fields at its step, a share to every node its step names; then has each receiver take it at its share_rx step, and works out the copies and receipts each receiver keeps.
	private void Messages()
	{
		Routes();
		HashSet<string> listed = new();
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			if (node == null)
				continue;

			foreach (StepDecl step in w.Dispatch.Where(i => i.Telemetry != null || i.ShareTx != null))
			{
				if (w.Task && step.Telemetry != null)
				{
					_d.Error(step.Telemetry.Location, $"task {w.Definition.Name} sends telemetry '{step.Telemetry.Name}', but a task puts nothing on a service; it shares with the node it runs beside alone");
					continue;
				}
				string name = step.Telemetry?.Name ?? step.ShareTx[0].Share;
				Location location = step.Telemetry?.Location ?? step.ShareTx[0].Location;
				List<Node> peers = step.ShareTx == null ? null : Peers(node, step.ShareTx, "share_tx");
				MessageDefinition definition = _model.MessageDefinitions.FirstOrDefault(i => i.Name == name && i.Telemetry == (peers == null));
				if (definition == null)
					continue;

				listed.Add(definition.Name);
				if (node.MessageSteps.Any(i => i.Sends && i.Name == name))
				{
					_d.Error(location, peers == null
						? $"{node.Name} sends telemetry '{name}' in two steps; one step sends it"
						: $"{node.Name} sends share '{name}' in two steps; one step sends it to every node it goes to, as {{ node: [{string.Join(", ", w.ShareTx.Where(i => i.Share == name).Select(i => i.Node).Distinct())}], share: {name} }}");
					continue;
				}

				ServiceChoice choice = w.Services.FirstOrDefault(i => i.Of == definition.Name);
				Message message = definition.Link ? Link(definition, node, peers, location, choice) : Sent(definition, node, location, choice, peers);
				if (message == null)
					continue;

				node.MessageSteps.Add(new MessageStep { Message = message, Sends = true, Order = w.Order(step.Telemetry ?? (object)step.ShareTx[0]), Location = location });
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

		Settle();
		SendOrder();
	}

	//Where in a node's cycle a field of its is written, and by what: a calc instance, a machine or the step taking a message; null for a field written before the dispatch runs, a command, the count of what nothing in the model sends, or a cycle figure.
	private static (int Order, string What)? WrittenAt(Node node, Field field) => field.Kind switch
	{
		FieldKind.Own => (field.Calc.Order, $"calc {field.Calc}"),
		FieldKind.Machine => (field.Machine.Order, $"machine {field.Machine.Name}"),
		FieldKind.Mirror or FieldKind.Receipt when field.Writer != null => (node.TakeOrder(field.Writer), $"the share_rx step taking {field.Writer}"),
		_ => null
	};

	//Refuses a step sending a field, or going only while a gate, that a later step of its node's cycle writes, which would send last cycle's value.
	private void SendOrder()
	{
		foreach (Node node in _model.Runners)
		{
			foreach (MessageStep step in node.MessageSteps.Where(i => i.Sends))
			{
				foreach (Wire wire in step.Message.Fields)
				{
					if (WrittenAt(node, wire.Field) is { } writer && writer.Order > step.Order)
						_d.Error(step.Location, $"{step.Message} sends '{wire.Path}', which {writer.What} writes later in {node.Name}'s cycle; send it after");
				}
				foreach (Wire gate in step.Message.Gates)
				{
					if (WrittenAt(node, gate.Field) is { } writer && writer.Order > step.Order)
						_d.Error(step.Location, $"{step.Message} goes only while '{gate.Path}', which {writer.What} writes later in {node.Name}'s cycle; send it after");
				}
			}
		}
	}

	//Settles what each message carries and each receiver keeps. A message may carry what another delivers, so fields settle over passes; each pass only adds, so the end is the same in any order.
	private void Settle()
	{
		List<Message> messages = _model.Messages.Concat(_model.Links).ToList();
		int limit = _model.Nodes.Count + 2;
		bool settled = false;
		for (int pass = 0; pass < limit && !settled; pass++)
		{
			Derive(false);
			settled = true;
			foreach (Message message in messages)
			{
				List<Wire> fields = Carried(message, false);
				if (!fields.Select(i => i.Path).SequenceEqual(message.Fields.Select(i => i.Path)))
				{
					message.Fields = fields;
					settled = false;
				}
			}
		}

		if (!settled)
		{
			_d.Error(_model.Messages[0].Location, "messages forward one another's fields in a loop, so no set of fields settles");
			return;
		}

		Derive(true);
		foreach (Message message in messages)
		{
			message.Fields = Carried(message, true);
			message.Gates = message.Definition.Gates.Select(i => Gate(message, i)).Where(i => i != null).ToList();
		}
	}

	//Marks each share an entry gives between a node and one of its tasks as a link, through a triple buffer on no service.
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
		foreach (MessageDefinition share in _model.MessageDefinitions.Where(i => i.Link && i.Service != null))
			_d.Error(share.Location, $"share '{share.Name}' goes between a node and its task through a triple buffer, so it names no service");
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
				: $"'{entry.Node}' is a node, which has as many physical nodes as the manifest lists; name each one an entry of its own, as {definition.Instances.FirstOrDefault()?.Name ?? entry.Node + "1"}");
		else
			_d.Error(entry.Location, $"{owner}'s {list} names '{entry.Node}', which is no physical node{Spelling.Suggest(entry.Node, _model.Nodes.Select(i => i.Name))}");
		return null;
	}

	//The nodes a node's entries for one share name, each once, every one of them listing the share back from it.
	private List<Node> Peers(Node node, IEnumerable<ShareDecl> entries, string list)
	{
		List<Node> peers = new();
		foreach (ShareDecl entry in entries)
		{
			Node peer = Peer(node, entry, list);
			if (peer == null)
				continue;
			if (peers.Contains(peer))
			{
				_d.Error(entry.Location, $"{node.Name}'s {list} names {{ node: {entry.Node}, share: {entry.Share} }} twice");
				continue;
			}
			peers.Add(peer);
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

	//What a node's entries call another: its file's name between a node and its task, else its physical node's name.
	private static string NameFrom(Node node, Node other) => other.Host == node || node.Host == other ? other.Definition.Name : other.Name;

	//A share between a node and one of its tasks as its sender puts it in a triple buffer on its schedule, for the one node its entry names.
	private Message Link(MessageDefinition m, Node sender, List<Node> peers, Location listed, ServiceChoice choice)
	{
		if (choice != null)
		{
			_d.Error(choice.Location, $"'{m.Name}' goes between {sender.Name} and its task through a triple buffer, so it has no service to choose");
			return null;
		}
		Node other = peers.FirstOrDefault(i => i.Host != sender && sender.Host != i);
		if (other != null)
		{
			_d.Error(listed, $"share '{m.Name}' goes between a node and its task through a triple buffer, so it goes to no other node; give {sender.Name}'s to {other.Name} a share of its own");
			return null;
		}
		if (peers.Count != 1)
			return null;
		return Scheduled(m, sender, peers) ? new Message { Definition = m, Sender = sender, Receivers = new List<Node> { peers[0] } } : null;
	}

	//A telemetry or share as the node listing it sends it in a frame, on the service its manifest line chooses for it or else its file's, a share to the peers its entries name.
	private Message Sent(MessageDefinition m, Node sender, Location listed, ServiceChoice choice, List<Node> peers)
	{
		string kind = m.Telemetry ? "telemetry" : "share";
		if (choice == null && m.Service == null)
		{
			_d.Error(m.Location, $"{kind} '{m.Name}' names no service, and {sender.Name}'s manifest line gives it none; name one in its file, or in the line's services, {m.Name}: <service>");
			return null;
		}
		Service service = choice == null ? FindService(m.Service, m.Location, m.Name) : FindService(choice.Service, choice.Location, $"{sender.Name}'s {m.Name}");
		if (service == null)
			return null;
		if (choice != null && service.Max > 0 && m.FrameSize > service.Max)
		{
			_d.Error(choice.Location, $"{m.Name} is a {m.FrameSize}-byte frame, past the {service.Max} bytes '{service.Name}' carries");
			return null;
		}

		//Telemetry goes to whatever outside the model listens, so no node takes it; a share goes to the peers that list it.
		List<Node> receivers = new();
		if (!m.Telemetry)
		{
			if (peers.Count == 0)
				return null;
			receivers.AddRange(peers);
		}

		return Scheduled(m, sender, receivers) ? new Message { Definition = m, Sender = sender, Receivers = receivers, Service = service } : null;
	}

	//Checks a telemetry or share goes every whole number of its sender's cycles, at a phase that is one too, and every whole number of each receiver's, so its rate is a harmonic of every node's it passes between, none faster.
	private bool Scheduled(MessageDefinition m, Node sender, List<Node> receivers)
	{
		string full = $"{sender.Name}.{m.Name}";
		if (m.Period % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full} is sent every {m.Period} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return false;
		}
		if (m.Phase % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full}'s phase is {m.Phase} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return false;
		}
		//A receiver too slow for it still keeps its copies, so nothing reading them is reported missing.
		foreach (Node receiver in receivers.Where(i => m.Period % i.Period != 0))
			_d.Error(m.Location, $"{receiver.Name} takes {full} every {m.Period} ns, which is not a whole number of {receiver.Name}'s {receiver.Period} ns cycles");
		return true;
	}

	//One of the sender's bool fields a message goes only while, which may be a member of one or a copy of a peer's.
	private Wire Gate(Message message, string gate)
	{
		Field field = Reach(message.Sender, gate, out string member, out DataType type);
		if (field == null)
		{
			_d.Error(message.Location, $"{message} goes only while '{gate}', which is not a field of {message.Sender.Name}{Suggest(gate, message.Sender)}");
			return null;
		}
		if (type.Schema != "bool")
		{
			_d.Error(message.Location, $"{message} goes only while '{gate}', a {type}; a gate is a bool");
			return null;
		}
		return new Wire(field, member, Array.Empty<int>(), message.Location);
	}

	//The sender's field, or member of one, each of a message's devices is, in order, each of the type its definition gives it.
	private List<Wire> Carried(Message message, bool report)
	{
		List<Wire> fields = new();
		foreach (Device device in message.Definition.Devices)
		{
			Field field = Reach(message.Sender, device.Name, out string member, out DataType type);
			if (field == null)
			{
				if (report)
					_d.Error(device.Location, $"'{device.Name}' is not a field of {message.Sender.Name}, or a member of one, which sends {message.Name}{Suggest(device.Name, message.Sender)}");
				continue;
			}
			if (report && type.Schema != device.Type.Schema)
				_d.Error(device.Location, $"{message.Name} carries '{device.Name}' as a {device.Type}, but {message.Sender.Name}'s is a {type}");
			fields.Add(new Wire(field, member, Array.Empty<int>(), device.Location));
		}
		return fields;
	}

	//Rebuilds every node's copies and receipts from the messages' fields, reusing the field a previous pass made for a name.
	private void Derive(bool report)
	{
		foreach (Node node in _model.Runners)
			node.Inputs.RemoveAll(i => i.Kind == FieldKind.Mirror || i.Kind == FieldKind.Receipt);

		//The whole fields each receiver takes from each sender, so a member another of the sender's frames carries fills that copy rather than one of its own.
		List<Message> messages = _model.Messages.Concat(_model.Links).ToList();
		HashSet<(Node, Node, string)> wholes = messages.SelectMany(m => m.Receivers.SelectMany(r => m.Fields.Where(i => i.Member == null).Select(i => (r, m.Sender, i.Field.Name)))).ToHashSet();
		Dictionary<(Node, string), Field> made = new();
		foreach (Message message in messages)
		{
			foreach (Node receiver in message.Receivers)
			{
				foreach (Wire source in message.Fields)
				{
					//A share between a node and its task keeps each field's name, so a calc reads it alike on either.
					string name = message.Link ? source.Path : $"{message.Sender.Name}.{source.Path}";
					if (source.Member != null && wholes.Contains((receiver, message.Sender, source.Field.Name)))
						continue;

					//One sender's frames carrying the same field feed one copy, the newer frame's value standing, each frame with a receipt of its own.
					if (made.TryGetValue((receiver, name), out Field other))
					{
						if (report && other.Writer.Sender != message.Sender)
							_d.Error(message.Location, $"{receiver.Name}'s '{name}' would be written by both {other.Writer} and {message}");
						continue;
					}
					Field own = message.Link ? receiver.Find(name) : null;
					if (own != null)
					{
						if (report)
							_d.Error(message.Location, $"{receiver.Name}'s '{name}' would be written by both {Writer(own)} and {message}");
						continue;
					}

					Field mirror = Reuse(receiver, name, source.Type, source.Default, FieldKind.Mirror, message.Location);
					mirror.Source = source.Field;
					mirror.Writer = message;
					made[(receiver, name)] = mirror;
				}
			}
		}

		foreach (Node node in _model.Nodes)
		{
			Reuse(node, Node.Rejected, DataType.U32, null, FieldKind.Receipt, node.Location);
			if (node.Commands.Count > 0)
			{
				foreach (string member in CommandBlock.ReceiptMembers)
					Reuse(node, $"{Node.CommandReceipt}.{member}", DataType.U32, null, FieldKind.Receipt, node.Location);
			}
		}

		//Every message a node or task takes, from a frame or a triple buffer, is counted in by a receipt of its own.
		foreach (Node node in _model.Runners)
		{
			foreach (Message message in node.Receives.Concat(node.Takes))
			{
				foreach ((string member, DataType type) in MessageDefinition.ReceiptMembers)
					Reuse(node, $"{message.Receipt}.{member}", type, null, FieldKind.Receipt, message.Location).Writer = message;
			}
		}
	}

	//What writes a field that is no copy, as an error names it.
	private static string Writer(Field field) => field.Kind switch
	{
		FieldKind.Own => $"calc {field.Calc}",
		FieldKind.Machine => $"machine {field.Machine.Name}",
		FieldKind.Cycle => "the runtime",
		_ => "the operator's commands"
	};

	//A copy or receipt of a node's by name, the one an earlier pass made when there is one, added to its inputs.
	private Field Reuse(Node node, string name, DataType type, Value value, FieldKind kind, Location location)
	{
		if (!_derived.TryGetValue((node, name), out Field field))
		{
			field = new Field { Name = name, Type = type, Default = value ?? Value.Default(type), Kind = kind, Location = location, Node = node };
			_derived[(node, name)] = field;
		}

		node.Inputs.Add(field);
		return field;
	}

	//Refuses a manifest line's service for anything its physical nodes neither send nor take as their commands.
	private void ServiceChoices()
	{
		foreach (Written w in _written.Where(i => !i.Task))
		{
			Node node = Owner(w);
			if (node == null)
				continue;
			List<string> names = w.Telemetry.Select(i => i.Name).Concat(w.ShareTx.Select(i => i.Share)).Concat(_declared[node.Definition].Commands.Select(i => i.Name)).ToList();
			foreach (ServiceChoice c in w.Services.Where(i => !names.Contains(i.Of)))
				_d.Error(c.Location, $"'{c.Of}' is no telemetry or share {node.Definition.Name} sends, nor the commands it takes, so it has no service to choose{Spelling.Suggest(c.Of, names)}");
		}
	}

	//Sends each node's console, when its file lists one, as console frames, to whatever outside the model listens, so no node takes them.
	private void Consoles()
	{
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			ConsoleDecl c = w.Console;
			if (node == null || c == null)
				continue;

			Service service = c.Service == null ? _model.Services.FirstOrDefault(i => i.Name == TelemetryService) : FindService(c.Service, c.Location, $"{node.Name}'s console");
			if (service == null)
			{
				if (c.Service == null)
					_d.Error(c.Location, $"a console goes on the service named '{TelemetryService}' unless it names another, and the model has none; add it to a _svc.yaml file");
				continue;
			}
			if (c.Service == null && !_visibility.Sees(c.Location, service.Location))
				_d.Error(c.Location, Visibility.Hidden($"service '{TelemetryService}', which a console goes on unless it names another,", service.Location));
			if (Frame.ConsoleSize > _mtu)
				_d.Error(c.Location, $"a console frame is {Frame.ConsoleSize} bytes, past the {_mtu} bytes a datagram carries");
			if (service.Max > 0 && Frame.ConsoleSize > service.Max)
				_d.Error(c.Location, $"a console frame is {Frame.ConsoleSize} bytes, past the {service.Max} bytes '{service.Name}' carries");
			node.ConsoleService = service;
		}
	}

	//A frame says only its sender and its schema's hash, so no two of a sender's frames may carry the same devices.
	private void DistinctFrames()
	{
		foreach (IGrouping<string, Message> group in _model.Messages.GroupBy(i => $"{i.Sender.Name}:{Convert.ToHexString(i.Hash)}"))
		{
			List<Message> same = group.ToList();
			if (same.Count > 1)
				_d.Error(same[1].Location, $"{same[0]} and {same[1]} carry the same fields, so no node can tell their frames apart");
		}
	}

	//Checks each shared-memory service carries one share, from one physical node to one other, and no telemetry, commands or console, since a triple buffer keeps only the newest frame.
	private void SharedServices()
	{
		foreach (Service service in _model.Services.Where(i => i.Shared))
		{
			List<Message> carried = _model.Messages.Where(i => i.Service == service).ToList();
			foreach (Message message in carried.Where(i => i.Telemetry))
				_d.Error(message.Location, $"telemetry '{message.Name}' goes on '{service.Name}', shared memory between two nodes of one machine; telemetry goes out on a socket, to whatever outside the model listens");
			foreach (Message message in carried.Where(i => !i.Telemetry && i.Receivers.Count != 1))
				_d.Error(message.Location, $"'{service.Name}' is shared memory, a triple buffer with one reader, but {message} goes to {string.Join(" and ", message.Receivers.Select(i => i.Name))}; give each receiver a service of its own, as a manifest line's services can");
			if (carried.Count > 1)
				_d.Error(service.Location, $"'{service.Name}' is shared memory, a triple buffer with one writer and one reader, but carries both {carried[0]} and {carried[1]}; give each a service of its own");
			foreach (Node node in _model.Nodes.Where(i => i.CommandService == service))
				_d.Error(service.Location, $"{node.Name}'s commands go on '{service.Name}', shared memory, which keeps only the newest frame, so one could be lost; commands go on a socket");
			foreach (Node node in _model.Nodes.Where(i => i.ConsoleService == service))
				_d.Error(service.Location, $"{node.Name}'s console goes on '{service.Name}', shared memory, which keeps only the newest frame, so text could be lost; a console goes on a socket");
		}
	}
}
