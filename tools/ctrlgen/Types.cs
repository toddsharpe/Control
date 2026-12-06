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

//An enum the model, a node or a node type declares, or a machine generates; it travels as its u32 ordinal.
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

	//The enum's name in a schema: the model's alone, as Nighthawk's are, and a node's or node type's qualified by it so two never share one.
	public string SchemaName => Owner == null ? Name : $"{Owner.Name}.{Name}";
}

//A field's type: a primitive or an enum, and any array extents, outermost first.
public sealed class FieldType
{
	public FieldType(Primitive primitive, EnumType @enum, IReadOnlyList<int> extents)
	{
		Primitive = primitive;
		Enum = @enum;
		Extents = extents;
	}

	public Primitive Primitive { get; }

	public EnumType Enum { get; }

	public IReadOnlyList<int> Extents { get; }

	public bool IsArray => Extents.Count > 0;

	public int Count => Extents.Aggregate(1, (i, j) => i * j);

	public int ElementSize => Enum != null ? 4 : Primitives.Size(Primitive);

	public int Size => ElementSize * Count;

	public FieldType Element => new(Primitive, Enum, Array.Empty<int>());

	public string ElementSchema => Enum?.SchemaName ?? Primitives.Name(Primitive);

	//The type as the schema spells it, u32[4] or f32[3,3] for an array.
	public string Schema => IsArray ? $"{ElementSchema}[{string.Join(",", Extents)}]" : ElementSchema;

	public override string ToString() => Schema;
}

//A literal resolved against a type: one element per array slot, each a bool, a BigInteger, a double or an enum ordinal.
public sealed class Value
{
	public Value(IReadOnlyList<object> elements)
	{
		Elements = elements;
	}

	public IReadOnlyList<object> Elements { get; }

	//The value a field starts at when its declaration gives none: false, zero or the enum's first member.
	public static Value Zero(FieldType type)
	{
		object element = type.Enum != null ? 0 : type.Primitive switch
		{
			Primitive.Bool => false,
			Primitive.F32 or Primitive.F64 => 0.0,
			_ => (object)BigInteger.Zero
		};
		return new Value(Enumerable.Repeat(element, type.Count).ToList());
	}

	//Resolves a literal against a type: one value fills every slot of an array, a braced list gives each slot its own.
	public static Value Parse(ValueSyntax syntax, FieldType type, Diagnostics diagnostics, string what)
	{
		if (syntax.IsList && !type.IsArray)
		{
			diagnostics.Error(syntax.Location, $"{what} is a {type}, so it takes one value, not a list");
			return null;
		}
		if (syntax.IsList && syntax.Items.Count != type.Count)
		{
			diagnostics.Error(syntax.Location, $"{what} is a {type}, so its list needs {type.Count} values, not {syntax.Items.Count}");
			return null;
		}

		List<object> elements = new();
		foreach (string item in syntax.Items)
		{
			object element = ParseElement(item, type.Element, out string error);
			if (element == null)
			{
				diagnostics.Error(syntax.Location, $"{what}: {error}");
				return null;
			}
			elements.Add(element);
		}

		if (!syntax.IsList)
			return new Value(Enumerable.Repeat(elements[0], type.Count).ToList());

		return new Value(elements);
	}

	//Resolves one literal against a scalar type, or returns null and says why.
	public static object ParseElement(string text, FieldType type, out string error)
	{
		error = null;
		if (type.Enum != null)
		{
			int ordinal = type.Enum.Members.ToList().IndexOf(text);
			if (ordinal < 0)
				error = $"'{text}' is not a member of {type.Enum.SchemaName} ({string.Join(", ", type.Enum.Members)})";
			return ordinal < 0 ? null : ordinal;
		}

		Primitive primitive = type.Primitive;
		if (primitive == Primitive.Bool)
		{
			if (text == "true" || text == "false")
				return text == "true";
			error = $"'{text}' is not a bool; write true or false";
			return null;
		}

		if (Primitives.IsFloat(primitive))
		{
			bool parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number);
			if (!parsed || !double.IsFinite(number) || (primitive == Primitive.F32 && Math.Abs(number) > float.MaxValue))
			{
				error = $"'{text}' is not a finite {Primitives.Name(primitive)}";
				return null;
			}
			return number;
		}

		if (!TryParseInteger(text, out BigInteger integer))
		{
			error = $"'{text}' is not an integer";
			return null;
		}
		if (integer < Primitives.Min(primitive) || integer > Primitives.Max(primitive))
		{
			error = $"{text} does not fit a {Primitives.Name(primitive)}";
			return null;
		}
		return integer;
	}

	private static bool TryParseInteger(string text, out BigInteger value)
	{
		text = text.Replace("_", "");
		if (text.StartsWith("0x") || text.StartsWith("0X"))
			return BigInteger.TryParse("0" + text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
		return BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
	}
}
