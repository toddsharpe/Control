using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//One scalar a round trip sets before it packs a frame: the sender's wire it is in, the leaf of the wire's type it is, and a value unlike its default.
public sealed record TripValue(Wire Wire, Leaf Leaf, object Value);

//A check of one message for one receiver: pack it from values unlike every default, receive it, and compare each field with the receiver's copy and its receipt with the times given.
public sealed record MessageTrip(Message Message, Node Receiver, IReadOnlyList<TripValue> Values);

//A check of one command of a node: pack it with a value unlike its default, and see the node take it.
public sealed record CommandTrip(Node Node, Field Command, object Value);

//The round trips of a model, which each language spells as tests of its own generated code, so every message is exercised by construction: what to check and with which values is decided here, once.
public static class RoundTrips
{
	//The time a round trip stamps its frame with, and the time it says the frame arrived.
	public const long Sent = 123;
	public const long Arrived = 456;

	//A trip per message and receiver, in the messages' order.
	public static IEnumerable<MessageTrip> Messages(Model model)
	{
		foreach (Message message in model.Messages)
		{
			foreach (Node receiver in message.Receivers)
			{
				List<TripValue> values = new();
				for (int k = 0; k < message.Fields.Count; k++)
				{
					Wire field = message.Fields[k];
					int i = 0;
					foreach ((Leaf leaf, object initial) in field.Type.Leaves().Zip(field.Default.Elements))
						values.Add(new TripValue(field, leaf, Distinct(leaf.Type, initial, k, i++)));
				}
				yield return new MessageTrip(message, receiver, values);
			}
		}
	}

	//A trip per command each node takes, in the nodes' order.
	public static IEnumerable<CommandTrip> Commands(Model model)
	{
		foreach (Node node in model.Nodes)
		{
			for (int k = 0; k < node.Commands.Count; k++)
				yield return new CommandTrip(node, node.Commands[k], Distinct(node.Commands[k].Type, node.Commands[k].Default.Elements[0], k, 0));
		}
	}

	//A value for scalar i of the k'th field that differs from its default, so a scalar the trip loses shows.
	private static object Distinct(DataType type, object initial, int k, int i)
	{
		if (type.Enum != null)
			return type.Enum.Members.Count < 2 ? initial : ((int)initial + 1 + i) % type.Enum.Members.Count;
		if (type.Primitive == Primitive.Bool)
			return !(bool)initial;
		if (Primitives.IsFloat(type.Primitive))
		{
			double value = k + 0.25 + i * 0.5;
			return value == (double)initial ? value + 1 : value;
		}

		BigInteger min = Primitives.Min(type.Primitive);
		BigInteger span = Primitives.Max(type.Primitive) - min + 1;
		BigInteger candidate = min + (BigInteger.Abs(min) + k * 7 + i + 1) % span;
		return candidate == (BigInteger)initial ? min + (candidate - min + 1) % span : candidate;
	}
}
