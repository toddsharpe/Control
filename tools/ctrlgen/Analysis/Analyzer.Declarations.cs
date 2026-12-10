using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//What the model declares for any file to name: its services, constants, typedefs, structs and enums, each checked where it is declared.
public sealed partial class Analyzer
{
	private void Services()
	{
		foreach (ServiceDecl s in _declarations.Services)
		{
			if (!CheckIdentifier(s.Name, s.Location, "service name"))
				continue;

			Service named = _model.Services.FirstOrDefault(i => i.Name == s.Name);
			if (named != null)
			{
				_d.Error(s.Location, $"service '{s.Name}' is declared twice, first at {named.Location}");
				continue;
			}

			//A socket bound to a port takes every group joined on it, so two services sharing a port would hear each other.
			Service sharing = s.Shared ? null : _model.Services.FirstOrDefault(i => !i.Shared && i.Port == s.Port);
			if (sharing != null)
			{
				_d.Error(s.Location, $"services '{sharing.Name}' and '{s.Name}' share port {s.Port}; give each its own");
				continue;
			}

			Service service = new() { Name = s.Name, Address = s.Address, Port = s.Port, Max = s.Max, Shared = s.Shared, Limit = s.Limit, Location = s.Location, Index = _model.Services.Count };
			if (!service.Shared && (service.Address[0] == 0 || service.Address[0] >= 240))
				_d.Error(s.Location, $"service '{s.Name}' is at {service.Endpoint}, which no node can listen on");
			_model.Services.Add(service);
		}

		if (_model.Services.Count > MaxServices)
			_d.Error(_declarations.Services[MaxServices].Location, $"a model has at most {MaxServices} services");
	}

	//Declares the model's constants and evaluates each, so one nothing names still reports its errors.
	private void Constants()
	{
		foreach (ConstantDecl c in _declarations.Constants)
		{
			if (CheckIdentifier(c.Name, c.Location, "constant name"))
				_evaluator.Declare(c);
		}
		_evaluator.Settle();
	}

	//Whether a name is one the model's own generated code already holds: a name it keeps, a node's or a physical node's namespace, or a round trip's.
	private bool HeldByModel(string name) =>
		ModelReserved.Contains(name) || _model.Definitions.Any(i => Node.Pascal(i.Name) == name) || _model.Nodes.Any(i => Node.Pascal(i.Name) == name) || name.StartsWith("RoundTrip_");

	//Makes the model's enums, then each node's, which every physical node of it shares.
	private void Enums()
	{
		foreach (EnumDecl e in _declarations.Enums)
		{
			if (!CheckEnum(e))
				continue;
			EnumType first = _model.FindEnum(e.Name);
			if (first != null)
			{
				_d.Error(e.Location, $"enum '{e.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (HeldByModel(e.Name))
			{
				_d.Error(e.Location, $"enum '{e.Name}' takes a name the model's namespace already holds, for a node or the generated code");
				continue;
			}
			_model.Enums.Add(new EnumType(null, e.Name, e.Members.ToList(), e.Location));
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			foreach (EnumDecl e in _declared[definition].Enums.Where(CheckEnum))
				AddEnum(definition, e.Name, e.Members.ToList(), e.Location);
		}
	}

	//Checks an enum's name and members, which need one member at least, each once.
	private bool CheckEnum(EnumDecl e)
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

	//Gives a node an enum, which may not be one it has already nor hide the model's.
	private EnumType AddEnum(NodeDefinition owner, string name, List<string> members, Location location)
	{
		EnumType existing = owner.FindEnum(name);
		if (existing != null)
			_d.Error(location, $"{owner.Name} has two enums named '{name}', the first at {existing.Location}");
		EnumType model = _model.FindEnum(name);
		if (model != null)
			_d.Error(location, $"{owner.Name}'s enum '{name}' would hide the model's, at {model.Location}, wherever {owner.Name} names it alone; name it something else");

		EnumType type = new(owner, name, members, location);
		owner.Enums.Add(type);
		return type;
	}

	//Makes the model's typedefs and structs, each after any it names, refusing one that holds itself.
	private void Types()
	{
		//Each typedef and struct by name, with what kind it is and where it is declared.
		Dictionary<string, (object Declared, string Kind, Location Location)> declared = new();
		IEnumerable<(string Name, object Declared, string Kind, Location Location)> all = _declarations.Typedefs.Select(i => (i.Name, (object)i, "typedef", i.Location))
			.Concat(_declarations.Structs.Select(i => (i.Name, (object)i, "struct", i.Location)));
		foreach ((string name, object t, string kind, Location location) in all)
		{
			if (!CheckIdentifier(name, location, $"{kind} name"))
				continue;
			if (declared.TryGetValue(name, out var first))
			{
				_d.Error(location, $"type '{name}' is declared twice, first at {first.Location}");
				continue;
			}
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
			NodeDefinition hiding = _model.Definitions.FirstOrDefault(i => i.FindEnum(name) != null);
			if (hiding != null)
			{
				_d.Error(location, $"{hiding.Name}'s enum '{name}' would hide the model's {kind} wherever {hiding.Name} names it alone; name one of them something else");
				continue;
			}
			declared[name] = (t, kind, location);
		}

		List<string> defining = new();
		HashSet<string> done = new();
		void Define(string name)
		{
			if (!declared.TryGetValue(name, out var type) || done.Contains(name))
				return;
			if (defining.Contains(name))
			{
				_d.Error(type.Location, $"type '{name}' holds itself, through {string.Join(" and ", defining.SkipWhile(i => i != name).Append(name))}");
				done.Add(name);
				return;
			}

			defining.Add(name);
			if (type.Declared is TypedefDecl alias)
				DefineTypedef(alias, Define);
			else
				DefineStruct((StructDecl)type.Declared, Define);
			defining.Remove(name);
			done.Add(name);
		}

		foreach (string name in declared.Keys)
			Define(name);
	}

	//A typedef: another name for one primitive, or one enum, typedef or struct of the model's.
	private void DefineTypedef(TypedefDecl alias, System.Action<string> define)
	{
		define(alias.Target.Name);
		bool nodes = alias.Target.Name.Contains('.');
		DataType target = nodes ? null : ResolveType(alias.Target, null);
		if (nodes)
			_d.Error(alias.Location, $"typedef '{alias.Name}' names {alias.Target.Name}, a node's enum; a typedef names a primitive, or an enum, typedef or struct of the model's");
		else if (target != null && target.IsArray)
			_d.Error(alias.Location, $"typedef '{alias.Name}' is a {target}; a typedef names one value, and the field it types gives any extents");
		else if (target != null)
			_model.Typedefs.Add(new Typedef(alias.Name, target, alias.Location));
	}

	//A struct: its members, each a primitive, or an enum, typedef or struct of the model's, at its default.
	private void DefineStruct(StructDecl s, System.Action<string> define)
	{
		StructType type = new(s.Name, s.Location);
		foreach (FieldDecl m in s.Members)
		{
			define(m.Type.Name);
			if (!CheckIdentifier(m.Name, m.Location, "member name"))
				continue;
			if (m.Name == "Each")
			{
				_d.Error(m.Location, $"struct '{s.Name}' has a member named Each, which its generated code names the function walking its members");
				continue;
			}
			if (type.Members.Any(i => i.Name == m.Name))
			{
				_d.Error(m.Location, $"struct '{s.Name}' has two members named '{m.Name}'");
				continue;
			}
			if (m.Type.Name.Contains('.'))
			{
				_d.Error(m.Location, $"member '{m.Name}' is a {m.Type.Name}, a node's enum; a struct's member is a primitive, or an enum, typedef or struct of the model's");
				continue;
			}

			DataType member = ResolveType(m.Type, null);
			if (member == null)
				continue;
			Value value = ValueOrDefault(m.Default, member, m.Name);
			if (value != null)
				type.Members.Add(new StructMember(m.Name, member, value, m.Location));
		}
		if (s.Members.Count == 0)
			_d.Error(s.Location, $"struct '{s.Name}' has no members");
		else
			_model.Structs.Add(type);
	}
}
