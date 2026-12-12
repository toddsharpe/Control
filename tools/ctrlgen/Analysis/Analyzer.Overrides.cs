using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The operator's overrides: each field a physical node's calc instances or machines write, one primitive or enum, taken from what its writer wrote, X_ctrl, or while the operator's X_override holds from their X_operator, each of the two a command the node takes on its commands block's service.
public sealed partial class Analyzer
{
	//What the fields beside one the operator may override end in: its writer's value, whether the operator overrides it, and the operator's value.
	private const string CtrlSuffix = "_ctrl", OverrideSuffix = "_override", OperatorSuffix = "_operator";

	//Has each physical node write each field its calc instances or machines write that the operator may override from its writer's value or the operator's, taking the operator's two commands for it on its commands block's service.
	private void Overrides()
	{
		HashSet<NodeDefinition> refused = new();
		foreach (Node node in _model.Nodes)
		{
			List<Field> written = node.Own.Concat(node.Machines.SelectMany(i => i.Outputs)).Where(i => i.Type.IsScalar).ToList();
			if (written.Count == 0)
				continue;
			if (node.CommandBlock == null)
			{
				if (refused.Add(node.Definition))
					_d.Error(node.Definition.Location, $"{node.Definition.Name} writes '{written[0].Name}', which the operator may override, so it takes commands; name its commands block in its file");
				continue;
			}
			foreach (Field field in written)
				Override(node, field);
		}
	}

	//Has a node write a field from its writer's value or the operator's: its writer now writes X_ctrl in its place, and the field is taken from that or, while the command X_override holds, from the command X_operator.
	private void Override(Node node, Field field)
	{
		Field taken = Commanded(node, $"{field.Name}{OverrideSuffix}", DataType.Bool, Value.Default(DataType.Bool), field.Location);
		Field value = Commanded(node, $"{field.Name}{OperatorSuffix}", field.Type, field.Default, field.Location);
		if (taken == null || value == null)
			return;
		Field ctrl = new() { Name = $"{field.Name}{CtrlSuffix}", Type = field.Type, Default = field.Default, Kind = field.Kind, Location = field.Location, Node = node, Calc = field.Calc, Machine = field.Machine };
		Field mux = new() { Name = field.Name, Type = field.Type, Default = field.Default, Kind = FieldKind.Override, Location = field.Location, Node = node, Ctrl = ctrl, Override = taken, Operator = value };
		ctrl.Overridden = taken.Overridden = value.Overridden = mux;

		if (field.Calc != null)
		{
			field.Calc.Outputs[field.Calc.Outputs.IndexOf(field)] = ctrl;
			node.Own[node.Own.IndexOf(field)] = ctrl;
		}
		else
		{
			field.Machine.Outputs[field.Machine.Outputs.IndexOf(field)] = ctrl;
			node.Inputs[node.Inputs.IndexOf(field)] = ctrl;
		}
		node.Inputs.Add(mux);
		node.Overrides.Add(mux);
	}

	//One of the operator's commands overriding a field, which the node takes beside those its block lists, or null after saying its CRC-32 is another's.
	private Field Commanded(Node node, string name, DataType type, Value value, Location location)
	{
		uint hash = Schema.Crc32(name);
		Field other = node.Commands.FirstOrDefault(i => i.Hash == hash);
		if (other != null)
		{
			_d.Error(location, $"commands '{other.Name}' and '{name}' share a CRC-32, so a command frame cannot tell them apart");
			return null;
		}
		Field field = new() { Name = name, Type = type, Default = value, Kind = FieldKind.Command, Location = location, Node = node, Hash = hash };
		node.Commands.Add(field);
		node.Inputs.Add(field);
		return field;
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
}
