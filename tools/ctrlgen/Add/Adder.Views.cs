using System;
using System.Collections.Generic;
using System.Linq;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//The views each node binds: everything generated for a node reaches its fields only through one, so each language declares and binds the same views, and none works out a wire for itself.
public sealed partial class Adder
{
	//Binds each node's views, in the order a language declares them: each calc instance's, each message's as the node sends or takes it, each machine's, its commands', its receiver's and its cycle figures'.
	private void Views()
	{
		foreach (Node node in _model.Runners)
		{
			foreach (CalcUse use in node.Calcs)
			{
				if (use.Calc.Inputs.Count > 0)
					node.Views.Add(new View { Name = $"{use.Name}_in", Role = ViewRole.Inputs, Use = use, Slots = use.Calc.Inputs.Select(i => i.Slot).ToList(), Wires = use.Inputs });
				if (use.Calc.Outputs.Count > 0)
					node.Views.Add(new View { Name = $"{use.Name}_out", Role = ViewRole.Outputs, Use = use, Slots = use.Calc.Outputs.Select(i => i.Slot).ToList(), Wires = Each(use.Outputs.Select(i => new Wire(i))) });
			}

			foreach (Message message in node.Sends.Concat(node.Publishes))
				node.Views.Add(new View { Name = message.SendView, Role = ViewRole.Inputs, Message = message, Slots = message.Definition.SendSlots(), Wires = Each(SendWires(message)) });
			foreach (Message message in node.Receives.Concat(node.Takes))
				node.Views.Add(new View { Name = message.TakeView, Role = ViewRole.Outputs, Message = message, Slots = message.Definition.TakeSlots(), Wires = Each(TakeWires(node, message)) });

			foreach (Machine machine in node.Machines)
			{
				List<Condition> reads = machine.Reads();
				if (reads.Count > 0)
				{
					node.Views.Add(new View
					{
						Name = machine.ReadView,
						Role = ViewRole.Inputs,
						Machine = machine,
						Slots = reads.Select(i => new Slot(i.Path, i.Type)).ToList(),
						Wires = Each(reads.Select(i => new Wire(i.Field, i.Member, Array.Empty<int>(), i.Location)))
					});
				}
				List<(string Name, Field Field)> writes = machine.Writes();
				node.Views.Add(new View { Name = machine.WriteView, Role = ViewRole.Outputs, Machine = machine, Slots = writes.Select(i => new Slot(i.Name, i.Field.Type)).ToList(), Wires = Each(writes.Select(i => new Wire(i.Field))) });
			}

			foreach (IGrouping<IStep, Field> step in node.Overridden)
			{
				List<Field> fields = step.SelectMany(i => new[] { i, i.Ctrl, i.Override, i.Operator }).ToList();
				node.Views.Add(new View { Name = Node.OverrideView(step.Key), Role = ViewRole.Outputs, Override = step.Key, Slots = fields.Select(i => new Slot(i.Name, i.Type)).ToList(), Wires = Each(fields.Select(i => new Wire(i))) });
			}

			if (node.Commands.Count > 0)
			{
				IEnumerable<Wire> counts = CommandBlock.ReceiptMembers.Select(i => Held(node, $"{Node.CommandReceipt}.{i}"));
				node.Views.Add(new View { Name = node.CommandBlock.TakeView, Role = ViewRole.Outputs, Commands = node.CommandBlock, Slots = node.CommandBlock.Slots(), Wires = Each(node.Commands.Where(i => i.Overridden == null).Select(i => new Wire(i)).Concat(counts)) });
			}
			if (node.Host == null)
			{
				node.Views.Add(new View { Name = Node.ReceiverView, Role = ViewRole.Outputs, Slots = new[] { new Slot(Node.Rejected, DataType.U32) }, Wires = Each(new[] { Held(node, Node.Rejected) }) });
				node.Views.Add(new View { Name = Node.CycleView, Role = ViewRole.Outputs, Slots = Node.CycleFigures, Wires = Each(Node.CycleFigures.Select(i => Held(node, i.Name))) });
			}
		}
	}

	//What a sender's view of a message is bound to: each part's field of the sender, then each gate no part reaches.
	private static IEnumerable<Wire> SendWires(Message message)
	{
		List<Part> parts = message.Definition.Parts(true);
		IEnumerable<Wire> gates = message.Definition.GatesBeside(parts).Select(i => message.Definition.Gates.Zip(message.Gates).First(j => j.First == i).Second);
		return parts.Select(i => i.Member == null ? message.Fields[i.Device] : message.Fields[i.Device].Into(i.Member)).Concat(gates);
	}

	//What a receiver's view of a message is bound to: its copy of each part, named for the sender unless the share is between a node and its task, which keeps each field's name, then the receipt counting it in.
	private static IEnumerable<Wire> TakeWires(Node receiver, Message message)
	{
		string from = message.Link ? "" : $"{message.Sender.Name}.";
		IEnumerable<Wire> copies = message.Definition.Parts(false).Select(i => Held(receiver, $"{from}{message.Fields[i.Device].Path}{(i.Member == null ? "" : "." + i.Member)}"));
		return copies.Concat(MessageDefinition.ReceiptMembers.Select(i => Held(receiver, $"{message.Receipt}.{i.Name}")));
	}

	//A field a checked model holds, or a member of one, by its path.
	private static Wire Held(Node node, string path)
	{
		Field field = Reach(node, path, out string member, out _) ?? throw new InvalidOperationException($"{node.Name} holds no '{path}'");
		return new Wire(field, member, Array.Empty<int>(), field.Location);
	}

	//One wire per slot, as every slot but a list input's is bound.
	private static IReadOnlyList<IReadOnlyList<Wire>> Each(IEnumerable<Wire> wires) => wires.Select(i => (IReadOnlyList<Wire>)new[] { i }).ToList();
}
