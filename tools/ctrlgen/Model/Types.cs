using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//The primitive types a field holds, in the order their TypeCodes number them.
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

//What every language needs to know of each primitive: its name in a model and a schema, its TypeCode, its size and its range.
public static class Primitives
{
	private static readonly Dictionary<string, Primitive> ByName = Enum.GetValues<Primitive>().ToDictionary(Name);

	public static bool TryParse(string name, out Primitive primitive) => ByName.TryGetValue(name, out primitive);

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

	public static bool IsFloat(Primitive primitive) => primitive == Primitive.F32 || primitive == Primitive.F64;

	public static bool IsSigned(Primitive primitive) => primitive >= Primitive.I8 && primitive <= Primitive.I64;

	public static BigInteger Min(Primitive primitive) => IsSigned(primitive) ? -(BigInteger.One << (Size(primitive) * 8 - 1)) : BigInteger.Zero;

	public static BigInteger Max(Primitive primitive) => IsSigned(primitive) ? (BigInteger.One << (Size(primitive) * 8 - 1)) - 1 : (BigInteger.One << (Size(primitive) * 8)) - 1;
}

//An enum the model declares, or a node does, its machines' among them; it travels as its u32 ordinal.
public sealed class EnumType
{
	public EnumType(NodeDefinition owner, string name, IReadOnlyList<string> members, Location location)
	{
		Owner = owner;
		Name = name;
		Members = members;
		Location = location;
	}

	//The node declaring it, whose physical nodes all share it, or null for the model's own.
	public NodeDefinition Owner { get; }

	public string Name { get; }

	public IReadOnlyList<string> Members { get; }

	public Location Location { get; }

	//Whether it is made from a machine's states, commands or phases, which no file declares as an enum.
	public bool Derived { get; init; }

	//The enum's name in a schema: the model's alone, and a node's qualified by it so two never share one.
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
public sealed record StructMember(string Name, DataType Type, Value Default, Location Location);

//A typedef the model declares: another name for a primitive, an enum or a struct, which a schema and generated code both spell.
public sealed class Typedef
{
	public Typedef(string name, DataType target, Location location)
	{
		Name = name;
		Target = target;
		Location = location;
	}

	public string Name { get; }

	public DataType Target { get; }

	public Location Location { get; }
}

//One step from a value to a part of it: an array's element by its indices, or a struct's member by its name.
public sealed record Hop(IReadOnlyList<int> Indices, string Member);

//A scalar a value holds, a primitive or an enum, and the hops that reach it.
public sealed record Leaf(IReadOnlyList<Hop> Hops, DataType Type);

//A type a field, port, device or command has: a primitive, an enum or a struct, perhaps by a typedef's name, and any array extents, outermost first; or a calc input's list of one of them.
public sealed class DataType
{
	public static readonly DataType Bool = new(Primitive.Bool);
	public static readonly DataType U16 = new(Primitive.U16);
	public static readonly DataType U32 = new(Primitive.U32);
	public static readonly DataType I64 = new(Primitive.I64);

	public DataType(Primitive primitive, IReadOnlyList<int> extents = null)
		: this(primitive, null, null, null, extents ?? Array.Empty<int>(), false)
	{
	}

	public DataType(EnumType @enum, IReadOnlyList<int> extents = null)
		: this(Primitive.U32, @enum, null, null, extents ?? Array.Empty<int>(), false)
	{
	}

	public DataType(StructType @struct, IReadOnlyList<int> extents = null)
		: this(Primitive.Bool, null, @struct, null, extents ?? Array.Empty<int>(), false)
	{
	}

	public DataType(Typedef alias, IReadOnlyList<int> extents = null)
		: this(alias.Target.Primitive, alias.Target.Enum, alias.Target.Struct, alias, extents ?? Array.Empty<int>(), false)
	{
	}

	private DataType(Primitive primitive, EnumType @enum, StructType @struct, Typedef alias, IReadOnlyList<int> extents, bool list)
	{
		Primitive = primitive;
		Enum = @enum;
		Struct = @struct;
		Alias = alias;
		Extents = extents;
		IsList = list;
	}

	//The primitive one element is, an enum's the u32 it travels as; meaningless for a struct.
	public Primitive Primitive { get; }

	public EnumType Enum { get; }

	public StructType Struct { get; }

	//The typedef the type is named by, whose target the other properties describe.
	public Typedef Alias { get; }

	public IReadOnlyList<int> Extents { get; }

	public bool IsArray => Extents.Count > 0;

	//Whether the type is a calc input's list, bool[], as many of its element as each instance wires it to fields.
	public bool IsList { get; }

	//One primitive or enum, which a command, a trigger and a single slot of a value are.
	public bool IsScalar => !IsArray && !IsList && Struct == null;

	//One bool, perhaps by a typedef's name, which a telemetry or share packs in a bit.
	public bool IsBool => IsScalar && Enum == null && Primitive == Primitive.Bool;

	//How many elements the type holds, one unless it is an array.
	public int Count => Extents.Aggregate(1, (i, j) => i * j);

	public int ElementSize => Struct?.Size ?? (Enum != null ? 4 : Primitives.Size(Primitive));

	//The bytes a frame packs the type in, its elements end to end with no padding.
	public int Size => ElementSize * Count;

	//One element of the type, with no extents.
	public DataType Element => new(Primitive, Enum, Struct, Alias, Array.Empty<int>(), false);

	//A list of the type's element, bool[] of bool.
	public DataType List => new(Primitive, Enum, Struct, Alias, Array.Empty<int>(), true);

	//The type one index into the array reaches, its outermost extent peeled.
	public DataType Inner => new(Primitive, Enum, Struct, Alias, Extents.Skip(1).ToList(), false);

	public string ElementSchema => Alias?.Name ?? Struct?.Name ?? Enum?.SchemaName ?? Primitives.Name(Primitive);

	//The type as a schema, a model and an error spell it: u32[4] or f32[3,3] for an array, and bool[] for a list. Two types are the same type exactly when they spell alike.
	public string Schema => IsList ? $"{ElementSchema}[]" : IsArray ? $"{ElementSchema}[{string.Join(",", Extents)}]" : ElementSchema;

	//Who declares what the type names, for code that must reach the declaration: the model, as null, for a typedef or struct, and an enum's owner.
	public IEnumerable<NodeDefinition> Owners()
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
			IReadOnlyList<Hop> at = IsArray ? new[] { new Hop(Unflatten(i), null) } : Array.Empty<Hop>();
			if (Struct == null)
			{
				yield return new Leaf(at, Element);
				continue;
			}

			foreach (StructMember member in Struct.Members)
			{
				foreach (Leaf leaf in member.Type.Leaves())
					yield return new Leaf(at.Append(new Hop(null, member.Name)).Concat(leaf.Hops).ToList(), leaf.Type);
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

//A value of a type: one element per scalar the type holds, in its leaves' order, each a bool, a BigInteger, a double or an enum's ordinal as an int.
public sealed class Value
{
	public Value(IReadOnlyList<object> elements)
	{
		Elements = elements;
	}

	public IReadOnlyList<object> Elements { get; }

	//The value a type starts at when nothing gives it one: false, zero or the enum's first member, and each struct member at its own default.
	public static Value Default(DataType type)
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

	//The slice of a struct's value one member of it holds, the member named by its dotted path, or the whole value with no member.
	public static Value Part(DataType type, Value value, string member)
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
}
