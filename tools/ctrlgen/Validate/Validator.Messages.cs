using System;
using System.Collections.Generic;
using System.Linq;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//The rules over what travels: each telemetry and share as its file defines it, and each message as its sender schedules it, fills it and its receivers keep it.
public sealed partial class Validator
{
	//Checks each telemetry and share as its file defines it: its name, its gates, its devices and its frame's size.
	private void MessageDefinitions()
	{
		foreach (MessageDefinition m in _model.MessageDefinitions)
		{
			string kind = m.Telemetry ? "telemetry" : "share";
			if (CheckIdentifier(m.Name, m.Location, $"{kind} name"))
			{
				if (m.Name == "Payload")
					_d.Error(m.Location, $"{kind} 'Payload' takes the name its header gives the struct of its devices");
				if (m.Name is "Inputs" or "Outputs")
					_d.Error(m.Location, $"{kind} '{m.Name}' takes the name its header gives a view of it");
			}

			foreach (string gate in m.Gates)
				CheckPath(gate, m.Location, "gate");
			if (m.LinkName != null)
				CheckIdentifier(m.LinkName, m.Location, "link name");
			foreach (Device d in m.Devices)
				CheckDevice(d);
			if (m.Devices.Count == 0)
				_d.Error(m.Location, $"{m.Name} carries no fields");
			BoolsLast(m);

			if (m.FrameSize > _mtu)
				_d.Error(m.Location, $"{m.Name} is a {m.FrameSize}-byte frame, past the {_mtu} bytes a datagram carries");
			if (m.Fragments > Frame.MaxFragments)
				_d.Error(m.Location, $"{m.Name}'s schema needs {m.Fragments} fragments, past the {Frame.MaxFragments} decode.py accepts");
			Service service = _model.Services.FirstOrDefault(i => i.Name == m.Service);
			if (service is { Max: > 0 } && m.FrameSize > service.Max)
				_d.Error(m.Location, $"{m.Name} is a {m.FrameSize}-byte frame, past the {service.Max} bytes '{service.Name}' carries");
		}
	}

	//Checks one device of a telemetry or share is named apart from what its header declares.
	private void CheckDevice(Device d)
	{
		if (!CheckPath(d.Name, d.Location, "device name"))
			return;
		string first = d.Name.Split('.')[0];
		if (first == "Each")
			_d.Error(d.Location, $"device '{d.Name}' starts with Each, which its header names the function walking the devices");
		if (first == MessageDefinition.Receipt)
			_d.Error(d.Location, $"device '{d.Name}' starts with Receipt, which its header's Outputs names the receipt a receiver counts it in by");
	}

	//Checks each message as its sender sends it: within what each service carries, on a schedule every node it passes between keeps, each device a field of its sender's, each gate a bool of its, and each copy written by one sender.
	private void Messages()
	{
		List<Message> messages = _model.Messages.Concat(_model.Links).ToList();
		foreach (MessageStep step in _model.Runners.SelectMany(i => i.MessageSteps).Where(i => i.Sends && !i.Message.Telemetry && !i.Message.Link))
		{
			Service service = step.Route.Service;
			if (service.Max > 0 && step.Message.FrameSize > service.Max)
				_d.Error(step.Location, $"{step.Message.Name} is a {step.Message.FrameSize}-byte frame, past the {service.Max} bytes '{service.Name}' carries");
		}

		foreach (Message message in messages)
			Scheduled(message);

		if (!_model.Settled)
		{
			_d.Error(messages[0].Location, "messages forward one another's fields in a loop, so no set of fields settles");
			return;
		}

		foreach (Message message in messages)
		{
			Carried(message);
			foreach (string gate in message.Definition.Gates)
				Gate(message, gate);
		}
		Copies(messages);
	}

	//Checks a telemetry or share goes every whole number of its sender's cycles, at a phase that is one too, and every whole number of each receiver's, so its rate is a harmonic of every node's it passes between, none faster.
	private void Scheduled(Message m)
	{
		Node sender = m.Sender;
		string full = $"{sender.Name}.{m.Name}";
		if (m.Period % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full} is sent every {m.Period} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return;
		}
		if (m.Definition.Phase % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full}'s phase is {m.Definition.Phase} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return;
		}
		//A receiver too slow for it still keeps its copies, so nothing reading them is reported missing.
		foreach (Node receiver in m.Receivers.Where(i => m.Period % i.Period != 0))
			_d.Error(m.Location, $"{receiver.Name} takes {full} every {m.Period} ns, which is not a whole number of {receiver.Name}'s {receiver.Period} ns cycles");
	}

	//Checks one of the sender's fields a message goes only while is a bool, which may be a member of one or a copy of a peer's.
	private void Gate(Message message, string gate)
	{
		Field field = Reach(message.Sender, gate, out _, out DataType type);
		if (field == null)
			_d.Error(message.Location, $"{message} goes only while '{gate}', which is not a field of {message.Sender.Name}{Suggest(gate, message.Sender)}");
		else if (type.Schema != "bool")
			_d.Error(message.Location, $"{message} goes only while '{gate}', a {type}; a gate is a bool");
	}

	//Checks each of a message's devices is the sender's field, or member of one, of the type its definition gives it.
	private void Carried(Message message)
	{
		foreach (Device device in message.Definition.Devices)
		{
			Field field = Reach(message.Sender, device.Name, out _, out DataType type);
			if (field == null)
				_d.Error(device.Location, $"'{device.Name}' is not a field of {message.Sender.Name}, or a member of one, which sends {message.Name}{Suggest(device.Name, message.Sender)}");
			else if (type.Schema != device.Type.Schema)
				_d.Error(device.Location, $"{message.Name} carries '{device.Name}' as a {device.Type}, but {message.Sender.Name}'s is a {type}");
		}
	}

	//Checks each copy a receiver keeps is written by one sender's frames, and that a share between a node and its task writes no field its receiver already has.
	private void Copies(List<Message> messages)
	{
		//The whole fields each receiver takes from each sender, so a member another of the sender's frames carries fills that copy rather than one of its own.
		HashSet<(Node, Node, string)> wholes = messages.SelectMany(m => m.Receivers.SelectMany(r => m.Fields.Where(i => i.Member == null).Select(i => (r, m.Sender, i.Field.Name)))).ToHashSet();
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
					Field held = receiver.Find(name);
					if (held == null || held.Kind == FieldKind.Receipt)
						continue;
					if (held.Kind == FieldKind.Mirror)
					{
						if (held.Writer.Sender != message.Sender)
							_d.Error(message.Location, $"{receiver.Name}'s '{name}' would be written by both {held.Writer} and {message}");
					}
					else if (message.Link)
						_d.Error(message.Location, $"{receiver.Name}'s '{name}' would be written by both {Writer(held)} and {message}");
				}
			}
		}
	}

	//Checks a unicast service has one listener, since only one node can bind its address.
	private void Listeners()
	{
		foreach (Service service in _model.Services.Where(i => !i.IsMulticast && !i.Shared))
		{
			List<Node> listeners = _model.Nodes.Where(i => i.Listens.Contains(service)).ToList();
			if (listeners.Count > 1)
				_d.Error(service.Location, $"'{service.Name}' is unicast at {service.Endpoint}, so only one node can listen on it, but {string.Join(" and ", listeners.Select(i => i.Name))} receive on it; give it a multicast group");
		}
	}

	//Checks a telemetry's or share's bools come after every other device it carries, a device list's where it is included, since its frame packs them in bits at its end.
	private void BoolsLast(MessageDefinition definition)
	{
		Device first = definition.Devices.FirstOrDefault(i => i.Type.IsBool);
		Device after = definition.Devices.SkipWhile(i => i != first).FirstOrDefault(i => !i.Type.IsBool);
		if (after != null)
			_d.Error(after.Location, $"{definition.Name} carries '{after.Name}' after the bool '{first.Name}'; a frame packs its bools in bits after everything else, so list them last");
	}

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

	//Refuses a telemetry carrying a field the operator may override without what it is taken from beside it: its writer's value, whether the operator overrides it and the operator's value.
	private void TelemetryOverrides()
	{
		HashSet<(MessageDefinition, string)> reported = new();
		foreach (Message message in _model.Messages.Where(i => i.Telemetry))
		{
			HashSet<string> carried = message.Fields.Select(i => i.Path).ToHashSet();
			foreach (Wire wire in message.Fields.Where(i => i.Field.Kind == FieldKind.Override && i.Member == null))
			{
				string[] missing = new[] { wire.Field.Ctrl, wire.Field.Override, wire.Field.Operator }.Select(i => i.Name).Where(i => !carried.Contains(i)).ToArray();
				if (missing.Length > 0 && reported.Add((message.Definition, wire.Field.Name)))
					_d.Error(message.Definition.Devices.FirstOrDefault(i => i.Name == wire.Path)?.Location ?? message.Definition.Location, $"{message.Definition.Name} carries '{wire.Field.Name}', which the operator may override, so it carries {string.Join(", ", missing.Select(i => $"'{i}'"))} too; add {(missing.Length == 1 ? "it" : "them")}");
			}
		}
	}

	//A frame says only its sender and its schema's hash, so no two of a sender's frames on one service may carry the same devices.
	private void DistinctFrames()
	{
		foreach (IGrouping<string, Message> group in _model.Messages.SelectMany(m => m.Routes.Select(r => (Message: m, r.Service)).Distinct()).GroupBy(i => $"{i.Service.Name}:{i.Message.Sender.Name}:{Convert.ToHexString(i.Message.Hash)}", i => i.Message))
		{
			List<Message> same = group.Distinct().ToList();
			if (same.Count > 1)
				_d.Error(same[1].Location, $"{same[0]} and {same[1]} carry the same fields, so no node can tell their frames apart");
		}
	}

	//Checks each shared-memory service carries one share, from one physical node to one other or between a node and its task, and no telemetry or commands, since a triple buffer keeps only the newest frame.
	private void SharedServices()
	{
		foreach (Service service in _model.Services.Where(i => i.Shared))
		{
			List<Message> carried = _model.Messages.Concat(_model.Links).Where(i => i.Routes.Any(r => r.Service == service)).ToList();
			foreach (Message message in carried.Where(i => i.Telemetry))
				_d.Error(message.Location, $"telemetry '{message.Name}' goes on '{service.Name}', shared memory between two nodes of one machine; telemetry goes out on a socket, to whatever outside the model listens");
			if (carried.Count > 1)
				_d.Error(service.Location, $"'{service.Name}' is shared memory, a triple buffer with one writer and one reader, but carries both {carried[0]} and {carried[1]}; shared memory carries one share each way between two nodes");
			foreach (Node node in _model.Nodes.Where(i => i.CommandService == service))
				_d.Error(service.Location, $"{node.Name}'s commands go on '{service.Name}', shared memory, which keeps only the newest frame, so one could be lost; commands go on a socket");
		}
	}
}
