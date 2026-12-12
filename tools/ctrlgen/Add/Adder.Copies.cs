using System;
using System.Collections.Generic;
using System.Linq;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//Copies and receipts: the fields of its sender's each message carries, the copy of each a receiver keeps, and the receipt counting each message in.
public sealed partial class Adder
{
	//Settles what each message carries and each receiver keeps. A message may carry what another delivers, so fields settle over passes; each pass only adds, so the end is the same in any order.
	private void Settle()
	{
		List<Message> messages = _model.Messages.Concat(_model.Links).ToList();
		int limit = _model.Nodes.Count + 2;
		bool settled = false;
		for (int pass = 0; pass < limit && !settled; pass++)
		{
			Derive();
			settled = true;
			foreach (Message message in messages)
			{
				List<Wire> fields = Carried(message);
				if (!fields.Select(i => i.Path).SequenceEqual(message.Fields.Select(i => i.Path)))
				{
					message.Fields = fields;
					settled = false;
				}
			}
		}

		if (!settled)
		{
			_model.Settled = false;
			_bound = false;
			return;
		}

		Derive();
		foreach (Message message in messages)
		{
			message.Fields = Carried(message);
			message.Gates = message.Definition.Gates.Select(i => Gate(message, i)).Where(i => i != null).ToList();

			//A message short of a field or a gate, or carrying a field as another type, has no views to bind, and Validate refuses it.
			_bound &= message.Gates.Count == message.Definition.Gates.Count && message.Fields.Count == message.Definition.Devices.Count
				&& message.Fields.Zip(message.Definition.Devices).All(i => i.First.Type.Schema == i.Second.Type.Schema);
		}
	}

	//One of the sender's bool fields a message goes only while, which may be a member of one or a copy of a peer's, or null when the sender has none.
	private static Wire Gate(Message message, string gate)
	{
		Field field = Reach(message.Sender, gate, out string member, out DataType type);
		return field != null && type.Schema == "bool" ? new Wire(field, member, Array.Empty<int>(), message.Location) : null;
	}

	//The sender's field, or member of one, each of a message's devices is, in order, leaving out a device the sender has no field for.
	private static List<Wire> Carried(Message message)
	{
		List<Wire> fields = new();
		foreach (Device device in message.Definition.Devices)
		{
			Field field = Reach(message.Sender, device.Name, out string member, out _);
			if (field != null)
				fields.Add(new Wire(field, member, Array.Empty<int>(), device.Location));
		}
		return fields;
	}

	//Rebuilds every node's copies and receipts from the messages' fields, reusing the field a previous pass made for a name; a copy two senders would write is the first's, and a share between a node and its task makes none where the receiver has a field of the name.
	private void Derive()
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
					if (made.ContainsKey((receiver, name)) || (message.Link && receiver.Find(name) != null))
						continue;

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
}
