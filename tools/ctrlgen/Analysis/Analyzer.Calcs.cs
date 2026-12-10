using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Each calc from its file, each node's instances of it in its dispatch's order, their params, and the fields each input reads.
public sealed partial class Analyzer
{
	//Makes each calc from its file: its params, its ports and what it keeps, each by its local name and typed with no node in view.
	private void Calcs()
	{
		foreach (CalcDecl c in _declarations.Calcs)
		{
			if (!CheckIdentifier(c.Name, c.Location, "calc name"))
				continue;
			if (CalcReserved.Contains(c.Name))
			{
				_d.Error(c.Location, $"calc '{c.Name}' takes a name its own header declares inside it");
				continue;
			}
			Calc first = _model.Calcs.FirstOrDefault(i => i.Name == c.Name);
			if (first != null)
			{
				_d.Error(c.Location, $"calc '{c.Name}' is defined twice, first at {first.Location}");
				continue;
			}

			Calc calc = new() { Name = c.Name, Location = c.Location, Init = c.Init };
			foreach (FieldDecl f in c.Params)
				AddPort(calc, PortRole.Param, f.Type, f.Name, f.Default, false, f.Location);
			foreach (InputDecl i in c.Inputs)
				AddPort(calc, PortRole.Input, i.Type, i.Name, null, i.Prev, i.Location);
			foreach (FieldDecl f in c.Outputs)
				AddPort(calc, PortRole.Output, f.Type, f.Name, f.Default, false, f.Location);
			foreach (FieldDecl f in c.State)
				AddPort(calc, PortRole.State, f.Type, f.Name, f.Default, false, f.Location);
			_model.Calcs.Add(calc);
		}
	}

	//Adds one line of a calc, typed and checked against its others: a param is one name, and an output may start at a param's value.
	private void AddPort(Calc calc, PortRole role, TypeRef t, string name, ValueRef value, bool prev, Location location)
	{
		string what = role.ToString().ToLowerInvariant();
		if (role == PortRole.Param ? !CheckIdentifier(name, location, "param name") : !CheckPath(name, location, $"{what} name"))
			return;

		Port other = calc.Ports.FirstOrDefault(i => i.Name == name);
		if (other != null)
		{
			bool loop = (role == PortRole.Input && other.Role == PortRole.Output) || (role == PortRole.Output && other.Role == PortRole.Input);
			_d.Error(location, loop
				? $"calc '{calc.Name}' reads its own output '{name}', which out already holds"
				: $"calc '{calc.Name}' declares '{name}' twice, the first at {other.Location}");
			return;
		}
		Port group = calc.Ports.FirstOrDefault(i => i.Role == role && (i.Name.StartsWith(name + ".", StringComparison.Ordinal) || name.StartsWith(i.Name + ".", StringComparison.Ordinal)));
		if (group != null)
		{
			_d.Error(location, $"calc '{calc.Name}' declares '{name}' and '{group.Name}', so one is a field and also the group holding the other");
			return;
		}

		DataType type = ResolveDefined(t, "calc", role == PortRole.Input);
		if (type == null)
			return;

		Value initial = role == PortRole.Input ? null : role == PortRole.Param && value == null ? null : Value.Default(type);
		string param = null;
		Port source = value is { Expr: NameExpr start } && role == PortRole.Output ? calc.Params.FirstOrDefault(i => i.Name == start.Name) : null;
		if (source != null)
		{
			if (source.Type.Schema != type.Schema)
			{
				_d.Error(location, $"output '{name}' is a {type} but starts at param '{source.Name}', a {source.Type}");
				return;
			}
			param = source.Name;
			initial = null;
		}
		else if (value != null)
		{
			initial = _evaluator.Value(value, type, $"'{name}'");
			if (initial == null)
				return;
		}

		Port port = new() { Role = role, Name = name, Type = type, Default = initial, Param = param, Prev = prev, Location = location };
		(role switch { PortRole.Param => calc.Params, PortRole.Input => calc.Inputs, PortRole.Output => calc.Outputs, _ => calc.State }).Add(port);
	}

	//Makes each node's calc instances in its dispatch's order, setting their params and making the fields their outputs are wired to, each field with that one writer.
	private void CalcUses()
	{
		foreach (Written w in _written)
		{
			Node node = Owner(w);
			if (node == null)
				continue;

			foreach ((InstanceDecl u, int order) in w.Dispatch.Select((s, i) => (s.Instance, i)).Where(i => i.Instance != null))
			{
				Calc calc = _model.Calcs.FirstOrDefault(i => i.Name == u.Calc);
				if (calc == null)
					continue;

				string name = u.Name ?? calc.Name;
				if (!CheckIdentifier(name, u.Location, "calc instance name"))
					continue;
				CalcUse other = node.Calcs.FirstOrDefault(i => i.Name == name);
				if (other != null)
				{
					_d.Error(u.Location, $"{node.Name} has two calc instances named '{name}', the first at {other.Location}{(u.Name == null ? "; give this one a name of its own" : "")}");
					continue;
				}

				CalcUse use = new() { Name = name, Calc = calc, Node = node, Location = u.Location, Order = order };
				Dictionary<string, BindDecl> binds = Binds(use, u);
				_binds[use] = binds;
				SetParams(use, binds);
				node.Calcs.Add(use);
				calc.Uses.Add(use);

				foreach (Port output in calc.Outputs)
				{
					binds.TryGetValue(output.Name, out BindDecl bind);
					if (bind != null && (bind.Path == null || bind.Indices.Count > 0))
					{
						_d.Error(bind.Location, $"output '{output.Name}' writes a whole field, so it is wired to one by name, with no index");
						continue;
					}

					string global = bind?.Path ?? output.Name;
					Location location = bind?.Location ?? output.Location;
					if (!CheckTopLevel(node, global, location, "output"))
						continue;

					Field taken = node.Own.FirstOrDefault(i => i.Name == global);
					if (taken != null)
					{
						_d.Error(location, $"{node.Name}'s '{global}' would be written by both calc {taken.Calc} and calc {use}");
						continue;
					}

					Value value = output.Param == null ? output.Default : use.Params[calc.Params.FindIndex(i => i.Name == output.Param)] ?? Value.Default(output.Type);
					Field field = new() { Name = global, Type = output.Type, Default = value, Kind = FieldKind.Own, Location = location, Node = node, Calc = use };
					node.Own.Add(field);
					use.Outputs.Add(field);
				}
			}
		}

		foreach (Calc calc in _model.Calcs.Where(i => i.Uses.Count == 0))
			_d.Error(calc.Location, $"calc '{calc.Name}' is instanced by no node or task; add it to the dispatch of each that runs it");
	}

	//An instance's bind by local name, each line naming a port or param of its calc once; any port left out is wired to the field of its own name.
	private Dictionary<string, BindDecl> Binds(CalcUse use, InstanceDecl u)
	{
		Dictionary<string, BindDecl> binds = new();
		foreach (BindDecl b in u.Binds)
		{
			Port port = use.Calc.Ports.FirstOrDefault(i => i.Name == b.Local);
			if (port == null || port.Role == PortRole.State)
			{
				IEnumerable<string> names = use.Calc.Ports.Where(i => i.Role != PortRole.State).Select(i => i.Name);
				_d.Error(b.Location, $"calc '{use.Calc.Name}' has no port or param '{b.Local}'{Spelling.Suggest(b.Local, names)}");
				continue;
			}
			if (!binds.TryAdd(b.Local, b))
				_d.Error(b.Location, $"{use.Node.Name}'s {use} sets '{b.Local}' twice");
		}
		return binds;
	}

	//Sets each of a calc's params from the instance's bind, or its default when the bind leaves it, leaving null one it could not set.
	private void SetParams(CalcUse use, Dictionary<string, BindDecl> binds)
	{
		foreach (Port param in use.Calc.Params)
		{
			Value value = param.Default;
			if (binds.TryGetValue(param.Name, out BindDecl b))
			{
				if (b.Indices.Count > 0 || b.Value == null)
					_d.Error(b.Location, $"param '{param.Name}' takes a value, not a field");
				else
					value = _evaluator.Value(b.Value, param.Type, $"param '{param.Name}'");
			}
			else if (value == null)
			{
				_d.Error(use.Location, $"{use.Node.Name}'s {use} leaves {use.Calc.Name}'s param '{param.Name}' unset, and it has no default");
			}
			use.Params.Add(value);
		}
	}

	//Wires each instance's inputs: a field of the node, or one element of it, of the calc's type, read with prev exactly when its writer runs later in the cycle, or a constant of that type; a list input reads each field or constant it names.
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

		string later = field.Kind switch
		{
			FieldKind.Own when field.Calc.Order > use.Order => $"calc {field.Calc}",
			FieldKind.Machine when field.Machine.Order > use.Order => $"machine {field.Machine.Name}",
			_ => null
		};
		if (later != null && !input.Prev)
			_d.Error(location, $"calc '{use}' reads '{wired}', which {later} writes later in {node.Name}'s cycle; read it with prev for last cycle's value, or run the writer first");
		else if (later == null && input.Prev)
			_d.Error(location, $"calc '{use}' reads '{wired}' with prev, but on {node.Name} it is written before {use} runs, so it holds this cycle's value; read it with input");

		return new Wire(field, member, indices, location);
	}
}
