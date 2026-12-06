using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//The primitive types a field holds, in the order Nighthawk's TypeCodes number them.
public enum Primitive
{
	Bool,
	U8,
	U16,
	U32,
	U64,
	I8,
	I16,
	I32,
	I64,
	F32,
	F64
}

//What the generator knows about each primitive: its schema name, size, C++ spelling and range.
public static class Primitives
{
	private static readonly Dictionary<string, Primitive> _byName = Enum.GetValues<Primitive>().ToDictionary(Name);

	public static bool TryParse(string name, out Primitive primitive) => _byName.TryGetValue(name, out primitive);

	public static string Name(Primitive primitive) => primitive.ToString().ToLowerInvariant();

	//The TypeCode a command frame carries for the primitive.
	public static int Code(Primitive primitive) => (int)primitive;

	public static int Size(Primitive primitive) => primitive switch
	{
		Primitive.Bool or Primitive.U8 or Primitive.I8 => 1,
		Primitive.U16 or Primitive.I16 => 2,
		Primitive.U32 or Primitive.I32 or Primitive.F32 => 4,
		_ => 8
	};

	public static string Cpp(Primitive primitive) => primitive switch
	{
		Primitive.Bool => "bool",
		Primitive.F32 => "float",
		Primitive.F64 => "double",
		Primitive.U8 or Primitive.U16 or Primitive.U32 or Primitive.U64 => $"uint{Size(primitive) * 8}_t",
		_ => $"int{Size(primitive) * 8}_t"
	};

	public static bool IsFloat(Primitive primitive) => primitive == Primitive.F32 || primitive == Primitive.F64;

	public static bool IsInteger(Primitive primitive) => primitive != Primitive.Bool && !IsFloat(primitive);

	public static bool IsSigned(Primitive primitive) => primitive >= Primitive.I8 && primitive <= Primitive.I64;

	public static BigInteger Min(Primitive primitive) => IsSigned(primitive) ? -(BigInteger.One << (Size(primitive) * 8 - 1)) : BigInteger.Zero;

	public static BigInteger Max(Primitive primitive) => IsSigned(primitive) ? (BigInteger.One << (Size(primitive) * 8 - 1)) - 1 : (BigInteger.One << (Size(primitive) * 8)) - 1;
}

//An enum the model or a node declares, or a machine generates; it travels as its u32 ordinal.
public sealed class EnumType
{
	public EnumType(Node owner, string name, IReadOnlyList<string> members, Location location)
	{
		Owner = owner;
		Name = name;
		Members = members;
		Location = location;
	}

	public Node Owner { get; }

	public string Name { get; }

	public IReadOnlyList<string> Members { get; }

	public Location Location { get; }

	//The enum's name in a schema: the model's alone, as Nighthawk's are, and a node's qualified by it so two never share one.
	public string SchemaName => Owner == null ? Name : $"{Owner.Name}.{Name}";
}

//A struct the model declares: its members, in the order a frame packs them.
public sealed class StructType
{
	public StructType(string name, Location location)
	{
		Name = name;
		Location = location;
	}

	public string Name { get; }

	public List<StructMember> Members { get; } = new();

	public Location Location { get; }

	public int Size => Members.Sum(i => i.Type.Size);
}

//One member of a struct: its name, its type and the value it starts at.
public sealed record StructMember(string Name, FieldType Type, Value Default, Location Location);

//A typedef the model declares: another name for a primitive, an enum or a struct, which the schema and the C++ spell.
public sealed class AliasType
{
	public AliasType(string name, FieldType target, Location location)
	{
		Name = name;
		Target = target;
		Location = location;
	}

	public string Name { get; }

	public FieldType Target { get; }

	public Location Location { get; }
}

//One step from a value to a part of it: an array's element by its indices, or a struct's member by its name.
public sealed record Step(IReadOnlyList<int> Indices, string Member);

//A scalar a value holds, a primitive or an enum, and the steps that reach it.
public sealed record Leaf(IReadOnlyList<Step> Steps, FieldType Type);

//A field's type: a primitive, an enum or a struct, perhaps by a typedef's name, and any array extents, outermost first.
public sealed class FieldType
{
	public FieldType(Primitive primitive, EnumType @enum, IReadOnlyList<int> extents)
		: this(primitive, @enum, null, null, extents)
	{
	}

	public FieldType(StructType @struct, IReadOnlyList<int> extents)
		: this(Primitive.Bool, null, @struct, null, extents)
	{
	}

	public FieldType(AliasType alias, IReadOnlyList<int> extents)
		: this(alias.Target.Primitive, alias.Target.Enum, alias.Target.Struct, alias, extents)
	{
	}

	private FieldType(Primitive primitive, EnumType @enum, StructType @struct, AliasType alias, IReadOnlyList<int> extents)
	{
		Primitive = primitive;
		Enum = @enum;
		Struct = @struct;
		Alias = alias;
		Extents = extents;
	}

	public Primitive Primitive { get; }

	public EnumType Enum { get; }

	public StructType Struct { get; }

	//The typedef the type is named by, whose target the other properties describe.
	public AliasType Alias { get; }

	public IReadOnlyList<int> Extents { get; }

	public bool IsArray => Extents.Count > 0;

	//One primitive or enum, which a command, a trigger and a single slot of a value are.
	public bool IsScalar => !IsArray && Struct == null;

	public int Count => Extents.Aggregate(1, (i, j) => i * j);

	public int ElementSize => Struct?.Size ?? (Enum != null ? 4 : Primitives.Size(Primitive));

	public int Size => ElementSize * Count;

	public FieldType Element => new(Primitive, Enum, Struct, Alias, Array.Empty<int>());

	//The type one index into the array reaches, its outermost extent peeled.
	public FieldType Inner => new(Primitive, Enum, Struct, Alias, Extents.Skip(1).ToList());

	public string ElementSchema => Alias?.Name ?? Struct?.Name ?? Enum?.SchemaName ?? Primitives.Name(Primitive);

	//The type as the schema spells it, u32[4] or f32[3,3] for an array.
	public string Schema => IsArray ? $"{ElementSchema}[{string.Join(",", Extents)}]" : ElementSchema;

	//The nodes whose generated types the type needs, null for the model's own.
	public IEnumerable<Node> Owners()
	{
		if (Alias != null || Struct != null)
			yield return null;
		else if (Enum != null)
			yield return Enum.Owner;
	}

	//Every scalar the type holds, in the order a frame packs them: each array slot outermost index first, each struct member in order.
	public IEnumerable<Leaf> Leaves()
	{
		for (int i = 0; i < Count; i++)
		{
			IReadOnlyList<Step> at = IsArray ? new[] { new Step(Unflatten(i), null) } : Array.Empty<Step>();
			if (Struct == null)
			{
				yield return new Leaf(at, Element);
				continue;
			}

			foreach (StructMember member in Struct.Members)
			{
				foreach (Leaf leaf in member.Type.Leaves())
					yield return new Leaf(at.Append(new Step(null, member.Name)).Concat(leaf.Steps).ToList(), leaf.Type);
			}
		}
	}

	//Slot i of the array as its indices, outermost first.
	public int[] Unflatten(int i)
	{
		int[] indices = new int[Extents.Count];
		for (int d = Extents.Count - 1; d >= 0; d--)
		{
			indices[d] = i % Extents[d];
			i /= Extents[d];
		}
		return indices;
	}

	public override string ToString() => Schema;
}

//A value resolved against a type: one element per scalar the type holds, in its leaves' order, each a bool, a BigInteger, a double or an enum ordinal.
public sealed class Value
{
	public Value(IReadOnlyList<object> elements)
	{
		Elements = elements;
	}

	public IReadOnlyList<object> Elements { get; }

	//The value a field starts at when its declaration gives none: false, zero or the enum's first member, and each struct member at its own default.
	public static Value Default(FieldType type)
	{
		List<object> element = new();
		if (type.Struct != null)
		{
			foreach (StructMember member in type.Struct.Members)
				element.AddRange(member.Default.Elements);
		}
		else
		{
			element.Add(type.Enum != null ? 0 : type.Primitive switch
			{
				Primitive.Bool => false,
				Primitive.F32 or Primitive.F64 => 0.0,
				_ => (object)BigInteger.Zero
			});
		}
		return new Value(Enumerable.Repeat(element, type.Count).SelectMany(i => i).ToList());
	}

	//The slice of a value one member of its struct holds, the member named by its dotted path, or the whole value with no member.
	public static Value Part(FieldType type, Value value, string member)
	{
		if (member == null)
			return value;

		int start = 0;
		foreach (string part in member.Split('.'))
		{
			foreach (StructMember inner in type.Struct.Members)
			{
				if (inner.Name == part)
				{
					type = inner.Type;
					break;
				}
				start += inner.Type.Leaves().Count();
			}
		}
		return new Value(value.Elements.Skip(start).Take(type.Leaves().Count()).ToList());
	}

	//Resolves a value against a type: one value fills every slot of an array, a braced list gives each slot its own, and a struct takes a list of its members.
	public static Value Parse(ValueSyntax syntax, FieldType type, Evaluator evaluator, Diagnostics diagnostics, string what)
	{
		List<object> elements = new();
		return Fill(syntax, type, evaluator, elements, diagnostics, what) ? new Value(elements) : null;
	}

	private static bool Fill(ValueSyntax syntax, FieldType type, Evaluator evaluator, List<object> elements, Diagnostics diagnostics, string what)
	{
		if (type.IsArray)
		{
			if (!syntax.IsList)
			{
				List<object> one = new();
				if (!Fill(syntax, type.Element, evaluator, one, diagnostics, what))
					return false;
				for (int i = 0; i < type.Count; i++)
					elements.AddRange(one);
				return true;
			}
			if (syntax.Items.Count == type.Count)
				return syntax.Items.All(i => Fill(i, type.Element, evaluator, elements, diagnostics, what));
			if (type.Extents.Count > 1 && syntax.Items.Count == type.Extents[0])
				return syntax.Items.All(i => Fill(i, type.Inner, evaluator, elements, diagnostics, what));

			diagnostics.Error(syntax.Location, $"{what} is a {type}, so its list needs {type.Count} values, not {syntax.Items.Count}");
			return false;
		}

		if (type.Struct != null)
		{
			List<StructMember> members = type.Struct.Members;
			if (!syntax.IsList || syntax.Items.Count != members.Count)
			{
				diagnostics.Error(syntax.Location, $"{what} is a {type}, so it takes a list of its {members.Count} members, {{ {string.Join(", ", members.Select(i => i.Name))} }}");
				return false;
			}
			for (int i = 0; i < members.Count; i++)
			{
				if (!Fill(syntax.Items[i], members[i].Type, evaluator, elements, diagnostics, $"{what} member {members[i].Name}"))
					return false;
			}
			return true;
		}

		if (syntax.IsList)
		{
			diagnostics.Error(syntax.Location, $"{what} is a {type}, so it takes one value, not a list");
			return false;
		}

		object element = evaluator.Element(syntax.Expr, type, out string error);
		if (element == null)
		{
			diagnostics.Error(syntax.Location, $"{what}: {error}");
			return false;
		}
		elements.Add(element);
		return true;
	}
}
