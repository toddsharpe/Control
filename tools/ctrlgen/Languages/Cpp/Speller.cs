using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Ctrlgen.Cpp;

//Spells the model's names, types and values as C++, for one scope. A generated name is in a namespace below the model's, its space: the model's own, the empty one, a node's, as fc1, or Calc, Message or Command. It is spelled bare where the scope is the namespace scope of that very space, its home, and in full, ::demo::fc1::State, everywhere else.
internal sealed class Speller
{
	//The spaces the definitions' headers declare in.
	public const string Calcs = "Calc";
	public const string Messages = "Message";
	public const string Commands = "Command";

	private readonly string _ns;
	private readonly string _home;

	//A speller for the namespace scope of one space, or with none, as null, one that spells every name in full.
	public Speller(string ns, string home)
	{
		_ns = ns;
		_home = home;
	}

	//The same names spelled in full, as inside a type.
	public Speller Full => _home == null ? this : new Speller(_ns, null);

	//The namespace a physical node's code is in, below the model's: its name as written, as fc1's is fc1, and a task's its task's name in its host's, as fc1::fc_ctrl.
	public static string Space(Node node) => node.Host == null ? node.Name : $"{node.Host.Name}::{node.Definition.Name}";

	//The namespace a node's or task's enums are in, below the model's, which its physical nodes share.
	public static string Space(NodeDefinition definition) => definition.Name;

	//A name in a namespace below the model's, the empty one the model's own.
	public string Name(string space, string name)
	{
		if (_home != null && space == _home)
			return name;
		return space.Length == 0 ? $"::{_ns}::{name}" : $"::{_ns}::{space}::{name}";
	}

	//A name a physical node's or task's code declares.
	public string Of(Node node, string name) => Name(Space(node), name);

	//A name the model's own code declares.
	public string Model(string name) => Name("", name);

	//A calc's struct, or with a part what it declares inside it, as its Inputs or its Run.
	public string Calc(Calc calc, string part = null) => Name(Calcs, part == null ? calc.Name : $"{calc.Name}::{part}");

	//A telemetry's or share's struct, or with a part what it declares inside it, as its Payload.
	public string Message(string name, string part = null) => Name(Messages, part == null ? name : $"{name}::{part}");

	//What a commands block's namespace declares, a command's tag or its Outputs.
	public string Command(CommandBlock block, string part) => Name(Commands, $"{block.Name}::{part}");

	public string Enum(EnumType type) => Name(type.Owner == null ? "" : Space(type.Owner), type.Name);

	//A service's index.
	public string Service(Service service) => Model($"Service::{service.Name}");

	//A primitive as C++ names it.
	private static string Primitive(Primitive primitive) => primitive switch
	{
		Ctrlgen.Primitive.Bool => "bool",
		Ctrlgen.Primitive.F32 => "float",
		Ctrlgen.Primitive.F64 => "double",
		Ctrlgen.Primitive.U8 or Ctrlgen.Primitive.U16 or Ctrlgen.Primitive.U32 or Ctrlgen.Primitive.U64 => $"uint{Primitives.Size(primitive) * 8}_t",
		_ => $"int{Primitives.Size(primitive) * 8}_t"
	};

	//One element of a type: a typedef's or struct's name, an enum's, or a primitive's.
	public string Element(DataType type)
	{
		if (type.Alias != null)
			return Model(type.Alias.Name);
		if (type.Struct != null)
			return Model(type.Struct.Name);
		return type.Enum != null ? Enum(type.Enum) : Primitive(type.Primitive);
	}

	//An array's extents as a declarator carries them, [3][3].
	public static string Extents(DataType type) => string.Concat(type.Extents.Select(i => $"[{i}]"));

	//A type where a declarator is not needed to carry its extents, as a template's argument.
	public string Type(DataType type) => Element(type) + Extents(type);

	//A scalar as a C++ literal of its type.
	public string Literal(DataType type, object value)
	{
		if (type.Enum != null)
			return $"{Enum(type.Enum)}::{type.Enum.Members[(int)value]}";

		switch (type.Primitive)
		{
			case Ctrlgen.Primitive.Bool:
				return (bool)value ? "true" : "false";
			case Ctrlgen.Primitive.F32:
				return Real(((float)(double)value).ToString("R", CultureInfo.InvariantCulture)) + "f";
			case Ctrlgen.Primitive.F64:
				return Real(((double)value).ToString("R", CultureInfo.InvariantCulture));
		}

		//The least i32 and i64 have no literal of their own type, so each is spelled as one more, less one.
		BigInteger integer = (BigInteger)value;
		if (integer == Primitives.Min(type.Primitive) && type.Primitive is Ctrlgen.Primitive.I32 or Ctrlgen.Primitive.I64)
			return type.Primitive == Ctrlgen.Primitive.I64 ? $"({integer + 1}LL - 1)" : $"({integer + 1} - 1)";

		return type.Primitive switch
		{
			Ctrlgen.Primitive.U64 => $"{integer}ULL",
			Ctrlgen.Primitive.I64 => $"{integer}LL",
			Ctrlgen.Primitive.U32 => $"{integer}u",
			_ => integer.ToString(CultureInfo.InvariantCulture)
		};
	}

	private static string Real(string text) => text.Contains('.') || text.Contains('E') ? text : text + ".0";

	//A value as a C++ initializer: a scalar its literal, an array's slots in one list, each struct in braces of its own, and an array of structs braced per extent.
	public string Braced(DataType type, Value value)
	{
		int at = 0;
		string Next(DataType t)
		{
			if (t.IsArray)
			{
				IEnumerable<string> slots = t.Struct != null && t.Extents.Count > 1
					? Enumerable.Range(0, t.Extents[0]).Select(_ => Next(t.Inner))
					: Enumerable.Range(0, t.Count).Select(_ => Next(t.Element));
				return Braces(slots.ToList());
			}
			if (t.Struct != null)
				return Braces(t.Struct.Members.Select(i => Next(i.Type)).ToList());
			return Literal(t, value.Elements[at++]);
		}
		return Next(type);
	}

	//Items in braces, as an aggregate takes them.
	public static string Braces(IEnumerable<string> items) => "{ " + string.Join(", ", items) + " }";

	//A string as a C++ literal.
	public static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

	//--- Slots, grouped by their dotted names into nested structs ---

	//A record's members: each slot at its default, nested by its dotted name. A struct slot holding slots beside its members is a struct deriving from its own, so it is read, assigned and packed as one, and the slots beside it are members of their own.
	public List<Decl> Record(IEnumerable<Slot> slots) => Record(NameTree<Slot>.Of(slots, i => i.Name));

	private List<Decl> Record(NameTree<Slot> group)
	{
		Speller full = Full;
		List<Decl> members = new();
		foreach (NameTree<Slot> child in group.Children)
		{
			if (child.IsGroup)
			{
				//A struct slot's group is written with the slot, deriving from its struct.
				if (!group.Holds(child.Name))
					members.Add(new CppStruct($"{child.Name}_t", Record(child), Declarator: child.Name));
				continue;
			}

			Slot slot = child.Item;
			string type = full.Element(slot.Type);
			string initial = full.Braced(slot.Type, slot.Default ?? Value.Default(slot.Type));
			NameTree<Slot> beside = group.Find(child.Name);
			if (beside == null)
			{
				members.Add(new LineDecl($"{type} {child.Name}{Extents(slot.Type)} = {initial}"));
				continue;
			}
			List<Decl> derived = new() { new LineDecl($"using {type}::operator=") };
			derived.AddRange(Record(beside));
			members.Add(new CppStruct($"{child.Name}_t", derived, Declarator: $"{child.Name} = {{ {initial} }}", Base: type));
		}
		return members;
	}

	//A view's members: a reference to each slot's field, read-only unless the view writes them, an array's bound to the whole array, and a list input's a Control::List over the addresses of the fields it reads.
	public List<Decl> View(Header header, IEnumerable<Slot> slots, bool writable) => View(header, NameTree<Slot>.Of(slots, i => i.Name), writable);

	private List<Decl> View(Header header, NameTree<Slot> group, bool writable)
	{
		Speller full = Full;
		List<Decl> members = new();
		foreach (NameTree<Slot> child in group.Children)
		{
			if (child.IsGroup)
			{
				members.Add(new CppStruct($"{child.Name}_t", View(header, child, writable), Declarator: child.Name));
				continue;
			}

			DataType type = child.Item.Type;
			if (type.IsList)
			{
				members.Add(new LineDecl($"{header.List(full.Element(type))} {child.Name}"));
				continue;
			}
			string element = (writable ? "" : "const ") + full.Element(type);
			members.Add(new LineDecl(type.IsArray ? $"{element} (&{child.Name}){Extents(type)}" : $"{element}& {child.Name}"));
		}
		return members;
	}

	//What binds a view or fills a record: each slot's value, braced as the slots' dotted names nest them.
	public static string Bound(IReadOnlyList<Slot> slots, IReadOnlyList<string> values)
	{
		Dictionary<Slot, string> bound = new(ReferenceEqualityComparer.Instance);
		for (int i = 0; i < slots.Count; i++)
			bound[slots[i]] = values[i];
		string Nest(NameTree<Slot> group) => Braces(group.Children.Select(i => i.IsGroup ? Nest(i) : bound[i.Item]));
		return Nest(NameTree<Slot>.Of(slots, i => i.Name));
	}

	//--- Places: the path of members and indices reaching a field, which data names it by ---

	//The steps reaching a slot of a record, a group of its slots or a member of a struct slot, by its dotted name: a pointer to each member on the way, the record's nested structs named as Record declares them. Gives the type reached, or none for a group.
	public List<string> Steps(string record, IEnumerable<Slot> slots, string path, out DataType type)
	{
		List<Slot> all = slots.ToList();
		string[] parts = path.Split('.');
		List<string> steps = new();
		string scope = record;
		type = null;
		for (int i = 0; i < parts.Length; i++)
		{
			//Inside a struct slot's own type, each part is a member of the struct.
			if (type != null)
			{
				steps.Add(Member(ref type, parts[i]));
				continue;
			}

			string prefix = string.Join(".", parts.Take(i + 1));
			steps.Add($"&{scope}::{parts[i]}");
			bool deeper = i + 1 < parts.Length && all.Any(j => j.Name == $"{prefix}.{parts[i + 1]}" || j.Name.StartsWith($"{prefix}.{parts[i + 1]}.", StringComparison.Ordinal));
			if (deeper || (i + 1 == parts.Length && all.All(j => j.Name != prefix)))
				scope = $"{scope}::{parts[i]}_t";
			else
				type = all.First(j => j.Name == prefix).Type;
		}
		return steps;
	}

	//The steps from a value of a type to a leaf of it: each array slot's indices and a pointer to each struct member.
	public List<string> Steps(DataType type, IEnumerable<Hop> hops)
	{
		List<string> steps = new();
		foreach (Hop hop in hops)
		{
			if (hop.Member != null)
			{
				steps.Add(Member(ref type, hop.Member));
				continue;
			}
			steps.AddRange(hop.Indices.Select(i => i.ToString(CultureInfo.InvariantCulture)));
			type = type.Element;
		}
		return steps;
	}

	//One step into a struct's member, leaving the member's type.
	private string Member(ref DataType type, string name)
	{
		string step = $"&{Element(type)}::{name}";
		type = type.Struct.Members.First(i => i.Name == name).Type;
		return step;
	}
}
