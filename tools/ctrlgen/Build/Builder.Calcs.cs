using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Each calc from its file, each node's instances of it in its dispatch's order, their params, and the fields each input reads.
public sealed partial class Builder
{
	//Makes each calc from its file: its params, its ports and what it keeps, each by its local name and typed with no node in view.
	private void Calcs()
	{
		foreach (CalcDecl c in _declarations.Calcs)
		{
			Calc first = _model.Calcs.FirstOrDefault(i => i.Name == c.Name);
			if (first != null)
			{
				_d.Error(c.Location, $"calc '{c.Name}' is defined twice, first at {first.Location}");
				continue;
			}

			Calc calc = new() { Name = c.Name, Location = c.Location };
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
		Port other = calc.Ports.FirstOrDefault(i => i.Name == name);
		if (other != null)
		{
			bool loop = (role == PortRole.Input && other.Role == PortRole.Output) || (role == PortRole.Output && other.Role == PortRole.Input);
			_d.Error(location, loop
				? $"calc '{calc.Name}' reads its own output '{name}', which out already holds"
				: $"calc '{calc.Name}' declares '{name}' twice, the first at {other.Location}");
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
				CalcUse other = node.Calcs.FirstOrDefault(i => i.Name == name);
				if (other != null)
				{
					_d.Error(u.Location, $"{node.Name} has two calc instances named '{name}', the first at {other.Location}{(u.Name == null ? "; give this one a name of its own" : "")}");
					continue;
				}

				CalcUse use = new() { Name = name, Calc = calc, Node = node, Location = u.Location, Order = order };
				Dictionary<string, BindDecl> binds = Binds(use, u);
				_draft.Binds[use] = binds;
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
}
