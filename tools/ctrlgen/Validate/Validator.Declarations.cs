using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The rules over what the model declares for any file to name: its services, constants, enums, typedefs and structs, its nodes and its physical nodes.
public sealed partial class Validator
{
	private void Services()
	{
		foreach (Service s in _model.Services)
		{
			if (!CheckIdentifier(s.Name, s.Location, "service name"))
				continue;

			//A socket bound to a port takes every group joined on it, so two services sharing a port would hear each other.
			Service sharing = s.Shared ? null : _model.Services.TakeWhile(i => i != s).FirstOrDefault(i => !i.Shared && i.Port == s.Port);
			if (sharing != null)
				_d.Error(s.Location, $"services '{sharing.Name}' and '{s.Name}' share port {s.Port}; give each its own");
			else if (!s.Shared && (s.Address[0] == 0 || s.Address[0] >= 240))
				_d.Error(s.Location, $"service '{s.Name}' is at {s.Endpoint}, which no node can listen on");
		}

		if (_model.Services.Count > MaxServices)
			_d.Error(_model.Services[MaxServices].Location, $"a model has at most {MaxServices} services");
	}

	private void Constants()
	{
		foreach (Constant c in _model.Constants)
			CheckIdentifier(c.Name, c.Location, "constant name");
	}

	//Checks the model's enums, then each node's, which may not be one it has already nor hide the model's.
	private void Enums()
	{
		foreach (EnumType e in _model.Enums)
		{
			if (CheckEnum(e) && HeldByModel(e.Name))
				_d.Error(e.Location, $"enum '{e.Name}' takes a name the model's namespace already holds, for a node or the generated code");
		}

		foreach (NodeDefinition owner in _model.Definitions)
		{
			for (int i = 0; i < owner.Enums.Count; i++)
			{
				EnumType e = owner.Enums[i];
				if (!e.Derived && !CheckEnum(e))
					continue;

				EnumType existing = owner.Enums.Take(i).FirstOrDefault(j => j.Name == e.Name);
				if (existing != null)
					_d.Error(e.Location, $"{owner.Name} has two enums named '{e.Name}', the first at {existing.Location}");
				EnumType model = _model.FindEnum(e.Name);
				if (model != null)
					_d.Error(e.Location, $"{owner.Name}'s enum '{e.Name}' would hide the model's, at {model.Location}, wherever {owner.Name} names it alone; name it something else");
			}
		}
	}

	//Checks an enum's name and members, which need one member at least, each once.
	private bool CheckEnum(EnumType e)
	{
		if (!CheckIdentifier(e.Name, e.Location, "enum name"))
			return false;
		if (e.Members.Count == 0)
			_d.Error(e.Location, $"enum '{e.Name}' has no members");

		HashSet<string> members = new();
		foreach (string member in e.Members)
		{
			if (CheckIdentifier(member, e.Location, "enum member") && !members.Add(member))
				_d.Error(e.Location, $"enum '{e.Name}' lists '{member}' twice");
		}
		return true;
	}

	//Checks the name of each typedef and struct of the model's, and of each struct's members.
	private void Types()
	{
		IEnumerable<(string Name, string Kind, Location Location)> all = _model.Typedefs.Select(i => (i.Name, "typedef", i.Location))
			.Concat(_model.Structs.Select(i => (i.Name, "struct", i.Location)));
		foreach ((string name, string kind, Location location) in all)
		{
			if (!CheckIdentifier(name, location, $"{kind} name"))
				continue;
			if (Primitives.TryParse(name, out _) || _model.FindEnum(name) != null)
			{
				_d.Error(location, $"{kind} '{name}' takes the name of {(_model.FindEnum(name) != null ? "an enum of the model's" : "a primitive")}");
				continue;
			}
			if (HeldByModel(name))
			{
				_d.Error(location, $"{kind} '{name}' takes a name the model's namespace already holds, for a node or the generated code");
				continue;
			}
			NodeDefinition hiding = _model.Definitions.FirstOrDefault(i => i.Enums.Any(e => !e.Derived && e.Name == name));
			if (hiding != null)
				_d.Error(location, $"{hiding.Name}'s enum '{name}' would hide the model's {kind} wherever {hiding.Name} names it alone; name one of them something else");
		}

		foreach (StructType s in _model.Structs)
		{
			foreach (StructMember m in s.Members)
			{
				if (CheckIdentifier(m.Name, m.Location, "member name") && m.Name == "Each")
					_d.Error(m.Location, $"struct '{s.Name}' has a member named Each, which its generated code names the function walking its members");
			}
		}
	}

	//Checks each node's and task's name, and the vehicle's.
	private void Definitions()
	{
		foreach (NodeDefinition d in _model.Definitions)
		{
			if (CheckIdentifier(d.Name, d.Location, "node name") && d.Name is "Calc" or "Message" or "Command" or "Service" or "Program" or "rx")
				_d.Error(d.Location, $"node '{d.Name}' takes a name the generated code already uses; a node names a namespace of its own, {d.Name}");
		}

		if (_model.Vehicle != null)
			CheckIdentifier(_model.Vehicle.Name, _model.Vehicle.Location, "vehicle name");
	}

	//Checks each physical node's name, that the manifest lists every node, and that a node lists every task.
	private void Nodes()
	{
		foreach (Node w in _model.Nodes)
		{
			CheckIdentifier(w.Name, w.Location, "node name");
			if (ModelReserved.Contains(w.Name) || w.Name is "Program" or "rx" || w.Name.StartsWith("RoundTrip_", StringComparison.Ordinal))
				_d.Error(w.Location, $"node '{w.Name}' takes a name the generated code already uses; a physical node names a namespace of its own, {w.Name}");
			if (w.Name.Length > Frame.NodeSize)
				_d.Error(w.Location, $"node name '{w.Name}' is longer than the {Frame.NodeSize} characters a frame header carries");

			NodeDefinition clash = _model.Definitions.FirstOrDefault(i => i.Name == w.Name);
			if (clash != null)
				_d.Error(w.Location, $"node '{w.Name}' would share the namespace {w.Name} with node '{clash.Name}'");
		}

		foreach (NodeDefinition definition in _model.Definitions.Where(i => i.Instances.Count == 0 && !i.Task))
			_d.Error(definition.Location, $"node '{definition.Name}' is in no manifest; add it to the nodes of the vehicle's manifest");
		foreach (NodeDefinition task in _model.Definitions.Where(i => i.Task && i.Host == null))
			_d.Error(task.Location, $"task '{task.Name}' is listed by no node; add it to the tasks of the node it runs beside");
	}
}
