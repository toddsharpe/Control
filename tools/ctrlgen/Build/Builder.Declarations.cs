using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//What the model declares for any file to name: its services, constants, typedefs, structs and enums.
public sealed partial class Builder
{
	private void Services()
	{
		foreach (ServiceDecl s in _declarations.Services)
		{
			Service named = _model.Services.FirstOrDefault(i => i.Name == s.Name);
			if (named != null)
			{
				_d.Error(s.Location, $"service '{s.Name}' is declared twice, first at {named.Location}");
				continue;
			}

			_model.Services.Add(new Service { Name = s.Name, Address = s.Address, Port = s.Port, Max = s.Max, Shared = s.Shared, Limit = s.Limit, Location = s.Location, Index = _model.Services.Count });
		}
	}

	//Declares the model's constants and evaluates each, so one nothing names still reports its errors.
	private void Constants()
	{
		foreach (ConstantDecl c in _declarations.Constants)
			_evaluator.Declare(c);
		_evaluator.Settle();
		_model.Constants.AddRange(_evaluator.Constants.Select(i => new Constant(i.Name, i.Location)));
	}

	//Makes the model's enums, then each node's, which every physical node of it shares.
	private void Enums()
	{
		foreach (EnumDecl e in _declarations.Enums)
		{
			EnumType first = _model.FindEnum(e.Name);
			if (first != null)
			{
				_d.Error(e.Location, $"enum '{e.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			_model.Enums.Add(new EnumType(null, e.Name, e.Members.ToList(), e.Location));
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			foreach (EnumDecl e in _declared[definition].Enums)
				AddEnum(definition, e.Name, e.Members.ToList(), e.Location);
		}
	}

	//Gives a node an enum, one a file declares or one made from a machine of its.
	private EnumType AddEnum(NodeDefinition owner, string name, List<string> members, Location location, bool derived = false)
	{
		EnumType type = new(owner, name, members, location) { Derived = derived };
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
			if (declared.TryGetValue(name, out var first))
			{
				_d.Error(location, $"type '{name}' is declared twice, first at {first.Location}");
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
