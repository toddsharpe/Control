using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer(B.Vehicle vehicle, D.Files files, string ns)
	{
		private sealed class Tree
		{
			public List<(string Name, object Value)> Children { get; } = [];

			public void Add(string path, string leaf)
			{
				string[] parts = path.Split('.', 2);
				if (parts.Length == 1)
				{
					Children.Add((path, leaf));
					return;
				}
				Tree child = Children.FirstOrDefault(i => i.Name == parts[0] && i.Value is Tree).Value as Tree;
				if (child == null)
					Children.Add((parts[0], child = new Tree()));
				child.Add(parts[1], leaf);
			}
		}

		private static Line L(string text) => new(text);

		private static Blank Gap => new();

		private string Scoped(G.EnumType type) => type.Owner == null ? $"::{ns}::{type.Name}" : $"::{ns}::{type.Owner}::{type.Name}";

		private string Type(E.DataType type)
		{
			if (type.IsService)
				return "Net::endpoint_t";
			if (type.Variable != null)
				return type.Variable;
			if (type.Alias != null)
				return $"::{ns}::{type.Alias.Name}";
			if (type.Enum != null)
				return Scoped(type.Enum);
			return type.Primitive switch
			{
				E.Primitive.Bool => "bool",
				E.Primitive.F32 => "float",
				E.Primitive.F64 => "double",
				E.Primitive.U8 => "uint8_t",
				E.Primitive.U16 => "uint16_t",
				E.Primitive.U32 => "uint32_t",
				E.Primitive.U64 => "uint64_t",
				E.Primitive.I8 => "int8_t",
				E.Primitive.I16 => "int16_t",
				E.Primitive.I32 => "int32_t",
				_ => "int64_t"
			};
		}

		private static string Extents(E.DataType type) => string.Concat(type.Extents.Select(i => $"[{i}]"));

		private string Member(E.DataType type, string name) => $"{Type(type)} {name}{Extents(type)};";

		private string Reference(E.DataType type, string name, bool constant)
		{
			if (type.IsList)
				return $"Control::List<{Type(type)}> {name};";
			string prefix = constant ? "const " : "";
			return type.IsArray ? $"{prefix}{Type(type)} (&{name}){Extents(type)};" : $"{prefix}{Type(type)}& {name};";
		}

		private string Literal(object value, E.DataType type)
		{
			if (value is E.Service service)
				return Endpoint(service);
			if (type.Enum != null)
				return $"{Scoped(type.Enum)}::{type.Enum.Members[(int)value]}";
			if (value is bool flag)
				return flag ? "true" : "false";
			if (type.Primitive == E.Primitive.F32 || type.Primitive == E.Primitive.F64)
			{
				double number = value is BigInteger whole ? (double)whole : (double)value;
				string text = type.Primitive == E.Primitive.F32 ? ((float)number).ToString("R", CultureInfo.InvariantCulture) : number.ToString("R", CultureInfo.InvariantCulture);
				if (!text.Contains('.') && !text.Contains('E') && !text.Contains('e'))
					text += ".0";
				return type.Primitive == E.Primitive.F32 ? text + "f" : text;
			}
			string digits = ((BigInteger)value).ToString(CultureInfo.InvariantCulture);
			return type.Primitive switch
			{
				E.Primitive.U8 or E.Primitive.U16 or E.Primitive.U32 => digits + "u",
				E.Primitive.U64 => digits + "ULL",
				E.Primitive.I64 => (BigInteger)value == long.MinValue ? "(-9223372036854775807LL - 1)" : digits + "LL",
				_ => digits
			};
		}

		private string Literal(E.Value value, E.DataType type) =>
			type.IsArray ? "{ " + string.Join(", ", value.Elements.Select(i => Literal(i, type.Element()))) + " }" : Literal(value.Elements[0], type);

		private static List<Item> Struct(Tree tree)
		{
			List<Item> items = [];
			foreach ((string name, object value) in tree.Children)
			{
				if (value is Tree child)
					items.Add(new Braces($"struct {name}_t", Struct(child), $" {name};"));
				else
					items.Add(L((string)value));
			}
			return items;
		}

		private static string Braces(Tree tree) => string.Join(", ", tree.Children.Select(i => i.Value is Tree child ? "{ " + Braces(child) + " }" : (string)i.Value));

		private List<Item> View(string name, IEnumerable<B.Binding> bindings, bool constant)
		{
			Tree tree = new();
			foreach (B.Binding binding in bindings)
				tree.Add(binding.Local, Reference(binding.Type, binding.Local.Split('.')[^1], constant));
			return [new Braces($"struct {name}", Struct(tree), ";")];
		}

		private IEnumerable<string> TypeIncludes(IEnumerable<E.DataType> types)
		{
			foreach (E.DataType type in types)
			{
				if (type.IsService)
					yield return "runtime/Net.h";
				if (type.Alias != null)
					yield return Header(files.ByPath[type.Alias.File]);
				else if (type.Enum != null)
					yield return Header(files.ByPath[type.Enum.File]);
			}
		}

		private static List<string> Sorted(IEnumerable<string> includes) => includes.Distinct().OrderBy(i => i, StringComparer.Ordinal).ToList();

		private static string NameBytes(string node) => "{ " + string.Join(", ", node.Select(i => $"'{i}'").Concat(Enumerable.Repeat("0", Frame.NodeSize - node.Length))) + " }";
	}
}
