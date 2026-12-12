using System;
using System.Collections.Generic;
using System.Linq;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//What reads fields by the names a file writes, connected now that every field exists, a receiver's copies among them: each trigger's conditions and each calc instance's inputs, the one place Add reports, since only it makes the copies a name may mean.
public sealed partial class Adder
{
	//Reads each trigger's conditions, each a scalar field of its machine's node against a value of its type.
	private void Conditions()
	{
		foreach (Waiting waiting in _conditions)
		{
			Node node = waiting.Machine.Node;
			foreach (ConditionDecl c in waiting.Declared)
			{
				Field field = Reach(node, c.Field, out string member, out DataType type);
				if (field == null)
				{
					_d.Error(c.Location, $"trigger '{waiting.Trigger}' reads '{c.Field}', which is not a field of {node.Name}{Suggest(c.Field, node)}");
					continue;
				}
				if (!type.IsScalar)
				{
					_d.Error(c.Location, $"trigger '{waiting.Trigger}' reads '{c.Field}', a {type}; compare one value");
					continue;
				}
				if ((type.Enum != null || type.Primitive == Primitive.Bool) && c.Op is not "==" and not "!=")
				{
					_d.Error(c.Location, $"trigger '{waiting.Trigger}' compares '{c.Field}', a {type}, by {c.Op}; an enum or a bool compares only by == or !=");
					continue;
				}

				object threshold = _evaluator.Element(c.Value, type, out string error);
				if (threshold == null)
				{
					_d.Error(c.Location, $"trigger '{waiting.Trigger}': {error}");
					continue;
				}
				waiting.Conditions.Add(new Condition(field, member, type, c.Op, threshold, c.Location));
			}
		}
	}

	//Wires each instance's inputs: a field of the node, or one element of it, of the calc's type, or a constant of that type; a list input reads each field or constant it names.
	private void CalcInputs()
	{
		foreach (CalcUse use in _model.Runners.SelectMany(i => i.Calcs))
		{
			foreach (Port input in use.Calc.Inputs)
			{
				_binds[use].TryGetValue(input.Name, out BindDecl bind);
				IReadOnlyList<BindDecl> items = input.Type.IsList && bind?.Items != null ? bind.Items : new[] { bind };
				if (items.Count == 0)
					_d.Error(bind.Location, $"list input '{input.Name}' is wired to no field; name one or more");

				List<Wire> wires = new();
				DataType type = input.Type.IsList ? input.Type.Element : input.Type;
				foreach (BindDecl item in items)
				{
					Wire wire = Fixed(use, input, type, item) ?? Connect(use, input, item?.Path ?? input.Name, item?.Indices ?? Array.Empty<int>(), item?.Location ?? input.Location);
					if (wire != null)
						wires.Add(wire);
				}
				use.Inputs.Add(wires);
			}
		}
	}

	//The constant a bind gives an input, or a list input's item, in place of a field: an expression, a list of values, or a lone name the node has no field of that is a constant, an enum member, true or false; null for a field, which Connect wires, or once a wrong value is reported.
	private Wire Fixed(CalcUse use, Port input, DataType type, BindDecl item)
	{
		if (item == null || item.Indices.Count > 0)
			return null;
		if (item.Path == null)
		{
			//A wrong value is reported once, the input held at its type's default so nothing else reports it.
			Value value = null;
			if (item.Value == null)
				_d.Error(item.Location, $"input '{input.Name}' takes one field or value; only a list input takes a list of fields");
			else
				value = _evaluator.Value(item.Value, type, $"input '{input.Name}'");
			return Wire.Fixed(value ?? Value.Default(type), type, item.Location);
		}
		if (!type.IsScalar || Reach(use.Node, item.Path, out _, out _) != null)
			return null;

		//A name that is neither a field nor a value is reported as no field, with the fields it might have meant; a constant, true or false of the wrong type as a value.
		object raw = _evaluator.Evaluate(item.Value.Expr, out _);
		if (raw == null)
			return null;
		object element = _evaluator.Element(item.Value.Expr, type, out string error);
		if (element != null)
			return Wire.Fixed(new Value(new List<object> { element }), type, item.Location);
		if (raw is Name)
			return null;
		_d.Error(item.Location, $"input '{input.Name}': {error}");
		return Wire.Fixed(Value.Default(type), type, item.Location);
	}

	//Wires one field to an instance's input, or an element of it, of the input's type, or a list input's element type; null after saying why it cannot.
	private Wire Connect(CalcUse use, Port input, string global, IReadOnlyList<int> indices, Location location)
	{
		Node node = use.Node;
		string wired = indices.Count == 0 ? global : $"{global}[{string.Join(", ", indices)}]";
		Field field = Reach(node, global, out string member, out DataType type);
		if (field == null)
		{
			_d.Error(location, $"calc '{use}' reads '{global}', which is not a field of {node.Name}{Suggest(global, node)}");
			return null;
		}

		if (indices.Count > 0)
		{
			if (indices.Count != type.Extents.Count || indices.Where((i, d) => i < 0 || i >= type.Extents[d]).Any())
			{
				_d.Error(location, $"calc '{use}' reads '{wired}', which is not an element of {node.Name}'s {type} '{global}'");
				return null;
			}
			type = type.Element;
		}
		DataType expected = input.Type.IsList ? input.Type.Element : input.Type;
		if (type.Schema != expected.Schema)
		{
			_d.Error(location, $"calc '{use}' reads '{wired}' as a {expected}, but {node.Name}'s is a {type}");
			return null;
		}

		return new Wire(field, member, indices, location);
	}
}
