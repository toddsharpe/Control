using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ctrlgen.Lower;
using B = ctrlgen.BuildModel;
using D = ctrlgen.FindDeps;
using E = ctrlgen.EvalExpressions;
using G = ctrlgen.GatherTypes;

namespace ctrlgen.Phases
{
	internal sealed partial class Lowerer(B.Vehicle vehicle, D.Files files, string ns, Side? side)
	{
		private sealed class Tree<T>
		{
			public List<(string Name, object Value)> Children { get; } = [];

			public void Add(string path, T leaf)
			{
				string[] parts = path.Split('.', 2);
				if (parts.Length == 1)
				{
					Children.Add((path, leaf));
					return;
				}
				Tree<T> child = Children.FirstOrDefault(i => i.Name == parts[0] && i.Value is Tree<T>).Value as Tree<T>;
				if (child == null)
					Children.Add((parts[0], child = new Tree<T>()));
				child.Add(parts[1], leaf);
			}

			public Tree<T> Sorted()
			{
				Tree<T> sorted = new();
				foreach ((string name, object value) in Children.OrderBy(i => i.Name, Alphabetical))
					sorted.Children.Add((name, value is Tree<T> child ? child.Sorted() : value));
				return sorted;
			}
		}

		private static readonly Comparer<string> Alphabetical = Comparer<string>.Create((a, b) => string.Compare(a, b, System.StringComparison.OrdinalIgnoreCase) is int c && c != 0 ? c : string.CompareOrdinal(a, b));

		private static Blank Gap => new();

		private static Name N(params IEnumerable<string> parts) => new([.. parts.Select(i => new Part(i))]);

		private static Name Global(params IEnumerable<string> parts) => N(parts) with { Global = true };

		private static Name Then(Name name, params IEnumerable<string> parts) => name with { Parts = [.. name.Parts, .. parts.Select(i => new Part(i))] };

		private static Name Then(Name name, Part part) => name with { Parts = [.. name.Parts, part] };

		private static Ident Id(Name name) => new(name);

		private static Ident Id(params IEnumerable<string> parts) => new(N(parts));

		private static Named Of(Name name) => new(name);

		private static Named Of(params IEnumerable<string> parts) => new(N(parts));

		private static Expr Path(Expr root, string dotted, IEnumerable<int> indices = null) =>
			(indices ?? []).Aggregate(dotted.Split('.').Aggregate(root, (at, field) => (Expr)new Member(at, field)), (at, i) => (Expr)new Index(at, i));

		private static Expr All(Op op, IEnumerable<Expr> terms) => terms.Aggregate((left, right) => new Binary(op, left, right));

		private static Op Compare(string op) => op switch
		{
			"==" or "eq" => Op.Equal,
			"!=" or "ne" => Op.NotEqual,
			"<" or "lt" => Op.Less,
			"<=" or "lte" => Op.LessEqual,
			">" or "gt" => Op.Greater,
			_ => Op.GreaterEqual
		};

		private static Param In(string type, string name = null) => new(new Ref(new Const(Of(type))), name);

		private Name Ns(params IEnumerable<string> rest) => Global([ns, .. rest]);

		private Namespace Space(string name, List<Item> body) => new(N(ns, name), [.. body.Select(i => i switch
		{
			Function function => function with { Spec = function.Body == null ? function.Spec & ~Spec.Static : (function.Spec & ~Spec.Static) | Spec.Inline },
			Variable variable when variable.Spec.HasFlag(Spec.Static) => variable with { Spec = (variable.Spec & ~Spec.Static) | Spec.Inline },
			_ => i
		})]);

		private static List<Arg> Joined(List<Arg> first, List<Arg> second) => (first ?? []).Concat(second ?? []).ToList() is { Count: > 0 } all ? all : null;

		private Name Scoped(G.EnumType type) => Ns(Lower.Typed(type.Name));

		private Type TypeOf(E.DataType type)
		{
			if (type.IsService)
				return Of("Control", "endpoint_t");
			if (type.Variable != null)
				return Of(type.Variable);
			if (type.Alias != null)
				return Of(Ns(type.Alias.Name));
			if (type.Enum != null)
				return Of(Scoped(type.Enum));
			return new Primitive(type.Primitive);
		}

		private Type Shaped(E.DataType type) => type.Extents.Count > 0 ? new Array(TypeOf(type), type.Extents) : TypeOf(type);

		private Variable Field(E.DataType type, string name) => new(Spec.None, Shaped(type), N(name));

		private Variable Reference(E.DataType type, string name, bool constant)
		{
			if (type.IsList)
				return new(Spec.None, Of(new Name([new Part("Control"), new Part("List", [TypeOf(type)])])), N(name));
			Type element = constant ? new Const(TypeOf(type)) : TypeOf(type);
			return new(Spec.None, type.IsArray ? new Ref(new Array(element, type.Extents)) : new Ref(element), N(name));
		}

		private Expr Literal(object value, E.DataType type)
		{
			if (value is E.Service service)
				return Endpoint(service);
			if (type.Enum != null)
				return Id(Then(Scoped(type.Enum), type.Enum.Members[(int)value]));
			if (value is bool flag)
				return new Bool(flag);
			if (type.Primitive == E.Primitive.F32 || type.Primitive == E.Primitive.F64)
				return new Real(value is BigInteger whole ? (double)whole : (double)value, type.Primitive == E.Primitive.F32);
			return new Number((BigInteger)value, type.Primitive switch
			{
				E.Primitive.U8 or E.Primitive.U16 or E.Primitive.U32 => NumberKind.Unsigned,
				E.Primitive.U64 => NumberKind.UnsignedLong,
				E.Primitive.I64 => NumberKind.Long,
				_ => NumberKind.Plain
			});
		}

		private Expr Literal(E.Value value, E.DataType type) =>
			type.IsArray ? new Init(null, [.. value.Elements.Select(i => Literal(i, type.Element()))]) : Literal(value.Elements[0], type);

		private static IEnumerable<Item> Listing(IEnumerable<(string Path, string Type)> members)
		{
			List<(string Path, string Type)> all = [.. members.OrderBy(i => i.Path, Alphabetical)];
			if (all.Count == 0)
				yield break;
			int width = all.Max(i => i.Path.Length);
			yield return new Comment(string.Join('\n', all.Select(i => $"{i.Path.PadRight(width)}  {i.Type}")), true);
		}

		private static List<Item> Members(Tree<Item> tree)
		{
			List<Item> items = [];
			foreach ((string name, object value) in tree.Children)
				items.Add(value is Tree<Item> child ? new Struct($"{name}_t", Members(child), Instance: name) : (Item)value);
			return items;
		}

		private static List<Expr> Items(Tree<Expr> tree) =>
			[.. tree.Children.Select(i => i.Value is Tree<Expr> child ? new Init(null, Items(child)) : (Expr)i.Value)];

		private IEnumerable<string> TypeIncludes(IEnumerable<E.DataType> types)
		{
			foreach (E.DataType type in types)
			{
				if (type.IsService)
					yield return CtrlRt.Header("Net.h");
				if (type.Alias != null)
					yield return Header(files.ByPath[type.Alias.File]);
				else if (type.Enum != null)
					yield return Header(files.ByPath[type.Enum.File]);
			}
		}

		private static List<string> Sorted(IEnumerable<string> includes) => includes.Distinct().OrderBy(i => i, System.StringComparer.Ordinal).ToList();

		private Expr NodeId(string node) => new Cast(Of("Control", "node_id_t"), Id(Ns(Lower.Typed(Frame.NodeIds), node)));
	}
}
