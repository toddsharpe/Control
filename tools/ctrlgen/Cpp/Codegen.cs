using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ctrlgen.Ir;

namespace Ctrlgen.Cpp;

//Spells the IR as C++: names qualified where they must be, types as the control runtime's, and the includes each unit's spelling needs.
public sealed class Codegen
{
	private const string Frame = "\"control/Frame.h\"";
	private const string Wire = "\"control/Wire.h\"";
	private const string Command = "\"control/Command.h\"";
	private const string Console = "\"control/Console.h\"";

	private readonly string _ns;
	private readonly string _dir;
	private Node _node;
	private int _static;
	private bool _qualify;
	private SortedSet<string> _includes;

	private Codegen(string ns)
	{
		_ns = ns;
		_dir = ns.ToLowerInvariant();
	}

	public static List<CppFile> Generate(IrProgram program)
	{
		Codegen codegen = new(program.Model.Namespace);
		return program.Units.Select(codegen.File).ToList();
	}

	//Where a unit's header goes under the output directory, which is also how others include it: folders stay lowercase, and a node's is named as the model names it.
	public string UnitPath(Node node, UnitKind kind) => node == null ? $"{_dir}/{kind}.h" : $"{_dir}/{node.Name}/{kind}.h";

	//Where a definition's header goes, beside every other of its kind's: calc/Pid.h, message/FcTelemetry.h, command/FcCommands.h, and a calc's instances in calc/instances/Pid.h.
	public string DefinitionPath(Definition definition) => definition.Kind == UnitKind.Instances
		? $"{_dir}/calc/instances/{definition.Name}.h"
		: $"{_dir}/{definition.Kind.ToString().ToLowerInvariant()}/{definition.Name}.h";

	private CppFile File(Unit unit)
	{
		//A node's program declares in the platform's namespace, so it names even its own node in full.
		bool program = unit.Kind == UnitKind.Program;
		_node = program ? null : unit.Node;
		_includes = new SortedSet<string>(StringComparer.Ordinal) { "<cstdint>" };
		foreach ((Node node, UnitKind kind) in unit.Uses)
			_includes.Add($"\"{UnitPath(node, kind)}\"");
		foreach (Definition definition in unit.Definitions ?? Array.Empty<Definition>())
			_includes.Add($"\"{DefinitionPath(definition)}\"");

		List<CppDecl> members = unit.Decls.SelectMany(Decl).ToList();
		UnitKind? namespaced = unit.Definition?.Kind == UnitKind.Instances ? UnitKind.Calc : unit.Definition?.Kind;
		string scope = program ? "Program" : namespaced != null ? $"{_ns}::{namespaced}" : unit.Node == null ? _ns : $"{_ns}::{unit.Node.Namespace}";
		string path = unit.Definition != null ? DefinitionPath(unit.Definition) : UnitPath(unit.Node, unit.Kind);
		return new CppFile(path, _includes.ToList(), new CppDecl[] { new CppNamespace(scope, members, null) });
	}

	private IEnumerable<CppDecl> Decl(Decl decl)
	{
		switch (decl)
		{
			case EnumDecl e:
				return Enum(e);

			case TypedefDecl t:
				return new[] { new CppAlias(t.Alias.Name, Spell(new DataType(t.Alias.Target)), Dox(t.Description)) };

			case StructDecl s:
				return new[] { Struct(s) };

			case RecordDecl r:
			{
				_qualify = true;
				List<CppDecl> members = Members(Tree(r.Fields));
				_qualify = false;
				if (r.Each)
					members.Add(Each(r.Fields.Select(i => i.Name), "payload", "device", "the frame packs them"));
				return new[] { new CppStruct(r.Name, members, Dox(r.Description)) };
			}

			case ViewDecl v:
			{
				_qualify = true;
				List<CppDecl> members = Views(Tree(v.Fields), v.Writable);
				_qualify = false;
				return new[] { new CppStruct(v.Name, members, Dox(v.Description)) };
			}

			case HolderDecl h:
			{
				List<CppDecl> members = h.Members.Select(i => (CppDecl)new CppVariable(null, Spell(i.Type), i.Name, "{}", null)).ToList();
				return new[] { new CppStruct(h.Name, members, Dox(h.Description)) };
			}

			case TableDecl t:
				return new[] { Table(t) };

			case ConstDecl c:
				return new[] { Const(c) };

			case AliasDecl a:
				return new[] { new CppAlias(a.Name, Spell(a.Type), Dox(a.Description)) };

			case ScopeDecl s when s.Static:
			{
				string @base = s.Base == null ? null : Spell(s.Base);
				_static++;
				List<CppDecl> members = s.Members.SelectMany(Decl).ToList();
				_static--;
				return new[] { new CppStruct(s.Name, members, Dox(s.Description), Base: @base) };
			}

			case ScopeDecl s:
				return new[] { new CppNamespace(s.Name, s.Members.SelectMany(Decl).ToList(), Dox(s.Description)) };

			case FunctionDecl f:
				return new[] { Function(f) };

			case InstantiateDecl i:
			{
				_qualify = true;
				CppInstantiation instantiation = new($"{Symbol(i.Function)}<{Expr(i.TemplateArgument)}>", i.Params.Select(Spell).ToList());
				_qualify = false;
				return new[] { instantiation };
			}

			case CheckDecl k:
			{
				_includes.Add(Wire);
				string type = Spell(k.Type);
				return new[] { new CppStaticAssert($"Control::WIRE_SIZE<{type}> == {k.Size}", $"ctrlgen and Control::Put disagree on {type}") };
			}

			default:
				throw new InvalidOperationException($"no C++ for {decl.GetType().Name}");
		}
	}

	private IEnumerable<CppDecl> Enum(EnumDecl decl)
	{
		EnumType type = decl.Enum;
		yield return new CppEnum(type.Name, "uint32_t", type.Members, Dox(decl.Description));
		yield return new CppVariable("inline constexpr", "const char*", $"{type.Name}_NAMES[]", "{ " + string.Join(", ", type.Members.Select(Quote)) + " }",
			Dox($"The {type.Name} members' names, by ordinal."));
		yield return new CppFunction("constexpr", "const char*", "Name", new[] { $"const {type.Name} value" }, new CppStmt[]
		{
			new CppLine("const uint32_t ordinal = static_cast<uint32_t>(value);"),
			new CppLine($"return ordinal < {type.Members.Count} ? {type.Name}_NAMES[ordinal] : \"?\";")
		}, Dox($"Names a {type.Name}.", new[] { "@param value The value." }, "The member's name, or ? for a value no member has."));
	}

	//A struct of the model's: each member at its default, then Each, which hands Control::Put and its kin the members in a frame's order.
	private CppDecl Struct(StructDecl decl)
	{
		StructType type = decl.Struct;
		_qualify = true;
		List<CppDecl> members = type.Members.Select(i => (CppDecl)new CppVariable(null, ElementCpp(i.Type), i.Name + Extents(i.Type), Initializer(i.Type, i.Default), null)).ToList();
		_qualify = false;
		members.Add(Each(type.Members.Select(i => i.Name), "struct", "member", "a frame packs them"));
		return new CppStruct(type.Name, members, Dox(decl.Description));
	}

	//The Each a struct or payload declares, handing a function each part it names, in the order given.
	private static CppFunction Each(IEnumerable<string> parts, string holder, string part, string order)
	{
		List<CppStmt> body = parts.Select(i => (CppStmt)new CppLine($"function(self.{i});")).ToList();
		string[] tags = { $"@tparam T_self The {holder}, const or not.", $"@tparam T_function What takes each {part}.", $"@param self The {holder}.", $"@param function What each {part} goes to." };
		return new CppFunction("static constexpr", "void", "Each", new[] { "T_self& self", "T_function&& function" }, body,
			Dox($"Hands each {part} to a function, in the order {order}.", tags), Template: "template <typename T_self, typename T_function>");
	}

	//A value as a C++ initializer: an array's slots in one list, each struct in braces of its own, and an array of structs braced per extent.
	private string Initializer(FieldType type, Value value)
	{
		int at = 0;
		string Next(FieldType t)
		{
			if (t.IsArray)
			{
				IEnumerable<string> slots = t.Struct != null && t.Extents.Count > 1
					? Enumerable.Range(0, t.Extents[0]).Select(_ => Next(t.Inner))
					: Enumerable.Range(0, t.Count).Select(_ => Next(t.Element));
				return "{ " + string.Join(", ", slots) + " }";
			}
			if (t.Struct != null)
				return "{ " + string.Join(", ", t.Struct.Members.Select(i => Next(i.Type))) + " }";
			return Literal(t, value.Elements[at++]);
		}
		return Next(type);
	}

	//A dotted group of a record's fields, which becomes a nested struct.
	private sealed class Group
	{
		public string Name { get; init; }

		public List<object> Children { get; } = new();

		public Group Child(string name)
		{
			Group group = Children.OfType<Group>().FirstOrDefault(i => i.Name == name);
			if (group == null)
			{
				group = new Group { Name = name };
				Children.Add(group);
			}
			return group;
		}
	}

	private static Group Tree(IEnumerable<Field> fields)
	{
		Group root = new();
		foreach (Field field in fields)
		{
			string[] parts = field.Name.Split('.');
			Group group = root;
			for (int i = 0; i < parts.Length - 1; i++)
				group = group.Child(parts[i]);
			group.Children.Add(field);
		}
		return root;
	}

	private List<CppDecl> Members(Group group)
	{
		List<CppDecl> members = new();
		foreach (object child in group.Children)
		{
			if (child is Group inner)
			{
				members.Add(new CppStruct($"{inner.Name}_t", Members(inner), null, inner.Name));
				continue;
			}

			Field field = (Field)child;
			string leaf = field.Name[(field.Name.LastIndexOf('.') + 1)..];
			members.Add(new CppVariable(null, ElementCpp(field.Type), leaf + Extents(field.Type), Initializer(field.Type, field.Default), null));
		}
		return members;
	}

	//A view's members: a reference to each field, read-only unless the view writes them, an array's bound to the whole array.
	private List<CppDecl> Views(Group group, bool writable)
	{
		List<CppDecl> members = new();
		foreach (object child in group.Children)
		{
			if (child is Group inner)
			{
				members.Add(new CppStruct($"{inner.Name}_t", Views(inner, writable), null, inner.Name));
				continue;
			}

			Field field = (Field)child;
			string leaf = field.Name[(field.Name.LastIndexOf('.') + 1)..];
			string element = (writable ? "" : "const ") + ElementCpp(field.Type);
			members.Add(field.Type.IsArray
				? new CppVariable(null, element, $"(&{leaf}){Extents(field.Type)}", null, null)
				: new CppVariable(null, element + "&", leaf, null, null));
		}
		return members;
	}

	private CppDecl Table(TableDecl table)
	{
		_includes.Add("\"control/Field.h\"");
		_includes.Add("<array>");
		_includes.Add("<cstddef>");

		string type = $"std::array<Control::field_t, {table.Fields.Count}>";
		if (table.Fields.Count == 0)
			return new CppVariable("inline constexpr", type, table.Name, "{}", Dox(table.Description));

		string holder = table.Holder.Name;
		List<string> rows = new();
		foreach ((string name, FieldType t) in table.Fields.SelectMany(i => Rows(i.Name, i.Type)))
		{
			string code = t.Enum != null ? "Control::type_code_t::Enum" : $"Control::type_code_t::{t.Primitive}";
			string names = t.Enum != null ? $"{EnumSpelling(t.Enum)}_NAMES, {t.Enum.Members.Count}" : "nullptr, 0";
			rows.Add($"{{ {Quote(name)}, {code}, {t.Count}, offsetof({holder}, {name}), {names} }}");
		}
		return new CppList("inline constexpr", $"std::array<Control::field_t, {rows.Count}>", table.Name, rows, Dox(table.Description), true);
	}

	//A field as rows walking it by name see it: an array of primitives or enums one row, a struct a row per member, and an array of structs each slot's.
	private static IEnumerable<(string Name, FieldType Type)> Rows(string name, FieldType type)
	{
		if (type.Struct == null)
		{
			yield return (name, type);
			yield break;
		}

		for (int i = 0; i < type.Count; i++)
		{
			string slot = type.IsArray ? name + string.Concat(type.Unflatten(i).Select(j => $"[{j}]")) : name;
			foreach (StructMember member in type.Struct.Members)
			{
				foreach ((string Name, FieldType Type) row in Rows($"{slot}.{member.Name}", member.Type))
					yield return row;
			}
		}
	}

	private CppDecl Const(ConstDecl decl)
	{
		string specifiers = _static > 0 ? "static constexpr" : "inline constexpr";
		if (decl.Type is TableType table)
		{
			string element = Spell(table.Element);
			if (decl.Value is Bytes bytes)
			{
				List<string> rows = new();
				for (int i = 0; i < bytes.Value.Count; i += 16)
					rows.Add(string.Join(", ", bytes.Value.Skip(i).Take(16).Select(b => $"0x{b:x2}")));
				return new CppList(specifiers, element, $"{decl.Name}[]", rows, Dox(decl.Description), false);
			}
			return new CppVariable(specifiers, element, $"{decl.Name}[]", Expr(decl.Value), Dox(decl.Description));
		}

		//std::array holds its elements in one aggregate, so a list's braces are doubled, and an empty one is {}.
		if (decl.Type is ListType && decl.Value is Aggregate list)
		{
			string items = list.Items.Count == 0 ? "{}" : "{ { " + string.Join(", ", list.Items.Select(Expr)) + " } }";
			return new CppVariable(specifiers, Spell(decl.Type), decl.Name, items, Dox(decl.Description));
		}

		(string type, string declarator) = Declarator(decl.Type, decl.Name);
		return new CppVariable(specifiers, type, declarator, Expr(decl.Value), Dox(decl.Description));
	}

	private CppDecl Function(FunctionDecl f)
	{
		bool generic = f.TypeParams is { Count: > 0 };
		string free = f.Constant ? "constexpr" : generic ? null : "inline";
		string specifiers = f.Body == null ? (_static > 0 ? "static" : null) : _static > 0 ? (f.Constant ? "static constexpr" : "static") : free;
		HashSet<string> used = f.Body == null ? null : Names(f.Body);

		List<string> parameters = new();
		foreach (Param p in f.Params)
		{
			(string type, string declarator) = Declarator(p.Type, p.Name);
			bool pointer = p.Type is BuiltinType { Kind: Builtin.FrameBytes };
			bool byValue = !pointer && p.Type is BuiltinType or DataType;
			string text = $"{(byValue ? "const " : "")}{type} {(pointer ? "const " : "")}{declarator}";
			if (used != null && !used.Contains(p.Name))
				text = "[[maybe_unused]] " + text;
			parameters.Add(text);
		}

		IReadOnlyList<TypeParam> generics = f.TypeParams ?? Array.Empty<TypeParam>();
		IReadOnlyList<Param> values = f.TemplateValues ?? Array.Empty<Param>();
		IEnumerable<string> heads = generics.Select(i => $"{Constraint(i.Interface)} {i.Name}").Concat(values.Select(i => $"{Spell(i.Type)} {i.Name}"));
		string template = generics.Count + values.Count == 0 ? null : $"template <{string.Join(", ", heads)}>";

		List<string> tags = generics.Select(i => $"@tparam {i.Name} {i.Doc}").Concat(values.Select(i => $"@tparam {i.Name} {i.Doc}")).ToList();
		tags.AddRange(f.Params.Where(p => p.Doc != null).Select(p => $"@param{Mode(p.Mode)} {p.Name} {p.Doc}"));
		List<CppStmt> body = f.Body?.Select(Stmt).ToList();
		return new CppFunction(specifiers, Spell(f.Returns), f.Name, parameters, body, Dox(f.Description, tags, f.ReturnDoc), f.OneLine, template);
	}

	//The concept a type parameter's interface is in the control runtime.
	private string Constraint(Interface @interface)
	{
		switch (@interface)
		{
			case Interface.Transport:
				_includes.Add("\"control/Transport.h\"");
				return "Control::Transport";
			default:
				throw new InvalidOperationException($"no C++ concept for {@interface}");
		}
	}

	private static string Mode(ParamMode mode) => mode switch
	{
		ParamMode.Out => "[out]",
		ParamMode.InOut => "[in,out]",
		_ => ""
	};

	private static CppDox Dox(string description, IEnumerable<string> tags = null, string returns = null)
	{
		if (description == null)
			return null;

		List<string> lines = tags?.ToList() ?? new List<string>();
		if (returns != null)
		{
			if (lines.Count > 0)
				lines.Add("");
			lines.Add($"@return {returns}");
		}
		return new CppDox(description, lines);
	}

	private CppStmt Stmt(Stmt stmt)
	{
		switch (stmt)
		{
			case Declare d:
			{
				(string type, string declarator) = Declarator(d.Type, d.Name);
				if (d.Init != null)
					return new CppLine($"{type} {declarator} = {Expr(d.Init)};");
				return new CppLine($"{type} {declarator}{(d.Zeroed ? "{}" : "")};");
			}

			case Assign a:
				return new CppLine($"{Expr(a.Target)} = {Expr(a.Value)};");

			case Increment i:
				return new CppLine($"{Expr(i.Target)}++;");

			case AddTo a:
				return new CppLine($"{Expr(a.Target)} += {Expr(a.Value)};");

			case Eval e:
				return new CppLine($"{Expr(e.Value)};");

			case If i:
				return new CppIf(Expr(i.Condition), i.Then.Select(Stmt).ToList());

			case Switch s:
				return new CppSwitch(Expr(s.Clause), s.Cases.Select(c => new CppCase(Expr(c.Label), c.Body.Select(Stmt).ToList(), c.Body.LastOrDefault() is not Return)).ToList(), s.Default);

			case Return r:
				return new CppLine(r.Value == null ? "return;" : $"return {Expr(r.Value)};");

			case Note n:
				return new CppComment($"// {n.Text}");

			case Gap:
				return new CppBlank();

			default:
				throw new InvalidOperationException($"no C++ for {stmt.GetType().Name}");
		}
	}

	private string Expr(Expr expr) => Print(expr, 0);

	//Prints an expression, parenthesized when it binds looser than where it sits.
	private string Print(Expr expr, int outer)
	{
		switch (expr)
		{
			case Literal l:
				return Literal(l.Type, l.Value);
			case Number n:
				return n.Value.ToString(CultureInfo.InvariantCulture);
			case Text t:
				return Quote(t.Value);
			case Bytes b:
				return "{ " + string.Join(", ", b.Value.Select(i => $"0x{i:x2}")) + " }";
			case FixedText f:
				return "{ " + string.Join(", ", Enumerable.Range(0, f.Width).Select(i => i < f.Value.Length ? $"'{f.Value[i]}'" : "0")) + " }";
			case Local l:
				return l.Name;
			case Member m:
				return $"{Print(m.Holder, 100)}.{m.Name}";
			case At a:
				return Print(a.Array, 100) + string.Concat(a.Indices.Select(i => $"[{i}]"));
			case Offset o:
				return $"&{Print(o.Buffer, 100)}[{o.Bytes}]";
			case Constant c:
				return Symbol(c.Symbol);
			case EnumMember m:
				return $"{EnumSpelling(m.Enum)}::{m.Member}";
			case Outcome o:
				_includes.Add(Frame);
				return $"Control::rx_e::{o.Value}";
			case Call c:
				return Call(c);
			case Invoke i:
				return $"{Symbol(i.Function)}{(i.TemplateArgument == null ? "" : $"<{Expr(i.TemplateArgument)}>")}({string.Join(", ", i.Args.Select(Expr))})";
			case Construct c:
				return Spell(c.Type) + Expr(c.Value);
			case Binary b:
			{
				int precedence = Precedence(b.Op);
				string text = $"{Print(b.Left, precedence)} {Operator(b.Op)} {Print(b.Right, precedence + 1)}";
				return precedence < outer ? $"({text})" : text;
			}
			case Not n:
				return $"!{Print(n.Value, 100)}";
			case SizeOf s:
				return $"sizeof({Expr(s.Value)})";
			case Aggregate a:
				return "{ " + string.Join(", ", a.Items.Select(Expr)) + " }";
			case Bind b:
			{
				Dictionary<Field, Expr> values = b.Slots.Zip(b.Values).ToDictionary(i => i.First, i => i.Second);
				string braces(Group group) => "{ " + string.Join(", ", group.Children.Select(i => i is Group inner ? braces(inner) : Expr(values[(Field)i]))) + " }";
				return braces(Tree(b.Slots));
			}
			default:
				throw new InvalidOperationException($"no C++ for {expr.GetType().Name}");
		}
	}

	private static int Precedence(Op op) => op switch
	{
		Op.Modulo or Op.Divide => 13,
		Op.Less or Op.LessEqual or Op.Greater or Op.GreaterEqual => 10,
		Op.Equal or Op.NotEqual => 9,
		Op.And => 5,
		_ => 4
	};

	private static string Operator(Op op) => op switch
	{
		Op.Equal => "==",
		Op.NotEqual => "!=",
		Op.Less => "<",
		Op.LessEqual => "<=",
		Op.Greater => ">",
		Op.GreaterEqual => ">=",
		Op.And => "&&",
		Op.Or => "||",
		Op.Modulo => "%",
		_ => "/"
	};

	private string Call(Call call)
	{
		List<string> args = call.Args.Select(Expr).ToList();
		string list = string.Join(", ", args);
		switch (call.Function)
		{
			case Runtime.WriteHeader:
			case Runtime.Matches:
			case Runtime.Received:
				_includes.Add(Frame);
				return $"Control::{call.Function}({list})";

			case Runtime.Put:
			case Runtime.Get:
			case Runtime.Same:
				_includes.Add(Wire);
				return $"Control::{call.Function}({list})";

			case Runtime.IsCommand:
			case Runtime.IsFor:
			case Runtime.TakeCommand:
				_includes.Add(Command);
				return $"Control::{call.Function}({list})";

			case Runtime.CommandHash:
				_includes.Add(Command);
				return $"Control::GetCommandHash({list})";

			case Runtime.PackCommand:
				_includes.Add(Command);
				return $"Control::PackCommand<{Spell(call.TypeArgument)}>({list})";

			case Runtime.Send:
				_includes.Add("\"control/Transport.h\"");
				return $"{args[0]}.Send({string.Join(", ", args.Skip(1))})";

			case Runtime.Print:
			case Runtime.PrintText:
				_includes.Add("\"control/Print.h\"");
				return $"Control::{call.Function}({list})";

			case Runtime.IsConsole:
			case Runtime.ShowConsole:
				_includes.Add(Console);
				return $"Control::{call.Function}({list})";

			case Runtime.SendConsole:
				_includes.Add(Console);
				return $"Control::SendConsole<{Spell(call.TypeArgument)}>({list})";

			default:
				throw new InvalidOperationException($"no C++ for {call.Function}");
		}
	}

	//A generated name: unqualified within its own node's namespace, in full inside a type, where a member could shadow it, and in a record.
	private string Qualified(Node node, string name)
	{
		bool here = node == _node && _static == 0 && !_qualify;
		if (here)
			return name;
		return node == null ? $"::{_ns}::{name}" : $"::{_ns}::{node.Namespace}::{name}";
	}

	private string Symbol(Symbol symbol)
	{
		string name = symbol.Scope == null ? symbol.Name : $"{symbol.Scope.Replace(".", "::")}::{symbol.Name}";
		return Qualified(symbol.Node, name);
	}

	private string EnumSpelling(EnumType type) => Qualified(type.Owner, type.Name);

	private string ElementCpp(FieldType type)
	{
		if (type.Alias != null)
			return Qualified(null, type.Alias.Name);
		if (type.Struct != null)
			return Qualified(null, type.Struct.Name);
		return type.Enum != null ? EnumSpelling(type.Enum) : Primitives.Cpp(type.Primitive);
	}

	private static string Extents(FieldType type) => string.Concat(type.Extents.Select(i => $"[{i}]"));

	private string Spell(IrType type)
	{
		switch (type)
		{
			case BuiltinType b:
				return BuiltinSpelling(b.Kind);
			case DataType v:
				return ElementCpp(v.Type) + Extents(v.Type);
			case UnitType u:
				return Qualified(u.Node, u.Name.Replace(".", "::"));
			case LocalType l:
				return l.Name;
			case ParamType p:
				return p.Name;
			case NodeListType n:
				_includes.Add("\"control/NodeList.h\"");
				return $"Control::NodeList<{string.Join(", ", n.Nodes.Select(i => Qualified(i, "Node")))}>";
			case ReferenceType r:
				return $"{(r.Const ? "const " : "")}{Spell(r.Target)}&";
			case TableType t:
				return $"{Spell(t.Element)}[{t.Length}]";
			case ListType l:
				_includes.Add("<array>");
				return $"std::array<{Spell(l.Element)}, {l.Length}>";
			case ViewType v:
				_includes.Add("<span>");
				return $"std::span<const {Spell(v.Element)}>";
			default:
				throw new InvalidOperationException($"no C++ spelling for {type.GetType().Name}");
		}
	}

	private string BuiltinSpelling(Builtin kind)
	{
		switch (kind)
		{
			case Builtin.Time:
				_includes.Add("\"control/Time.h\"");
				return "Control::nano_t";
			case Builtin.RxResult:
			case Builtin.NodeName:
			case Builtin.Hash:
			case Builtin.FrameSpec:
				_includes.Add(Frame);
				return kind switch
				{
					Builtin.RxResult => "Control::rx_e",
					Builtin.NodeName => "Control::node_name_t",
					Builtin.Hash => "Control::hash_t",
					_ => "Control::frame_spec_t"
				};
			case Builtin.FieldInfo:
				_includes.Add("\"control/Field.h\"");
				return "Control::field_t";
			case Builtin.Service:
				_includes.Add("\"control/Service.h\"");
				return "Control::service_t";
			case Builtin.CalcCycle:
				_includes.Add("\"control/Calc.h\"");
				return "Control::cycle_t";
			case Builtin.Size:
				_includes.Add("<cstddef>");
				return "size_t";
			case Builtin.Bool:
				return "bool";
			case Builtin.Int:
				return "int";
			case Builtin.Byte:
				return "uint8_t";
			case Builtin.Cycle:
				return "uint64_t";
			case Builtin.Text:
				return "const char*";
			case Builtin.FrameBytes:
				return "const uint8_t*";
			default:
				return "void";
		}
	}

	//A type and the declarator that goes with a name, which carries an array's extents and a reference to an array.
	private (string Type, string Declarator) Declarator(IrType type, string name)
	{
		switch (type)
		{
			case DataType v when v.Type.IsArray:
				return (ElementCpp(v.Type), name + Extents(v.Type));
			case BufferType b:
				return ("uint8_t", $"{name}[{Expr(b.Length)}]");
			case ReferenceType { Target: BufferType b } r:
				return ($"{(r.Const ? "const " : "")}uint8_t", $"(&{name})[{Expr(b.Length)}]");
			default:
				return (Spell(type), name);
		}
	}

	//A scalar as a C++ literal of its type.
	private string Literal(FieldType type, object value)
	{
		if (type.Enum != null)
			return $"{EnumSpelling(type.Enum)}::{type.Enum.Members[(int)value]}";

		switch (type.Primitive)
		{
			case Primitive.Bool:
				return (bool)value ? "true" : "false";
			case Primitive.F32:
				return Real(((float)(double)value).ToString("R", CultureInfo.InvariantCulture)) + "f";
			case Primitive.F64:
				return Real(((double)value).ToString("R", CultureInfo.InvariantCulture));
		}

		BigInteger integer = (BigInteger)value;
		if (integer == Primitives.Min(type.Primitive) && type.Primitive is Primitive.I32 or Primitive.I64)
			return type.Primitive == Primitive.I64 ? $"({integer + 1}LL - 1)" : $"({integer + 1} - 1)";

		return type.Primitive switch
		{
			Primitive.U64 => $"{integer}ULL",
			Primitive.I64 => $"{integer}LL",
			Primitive.U32 => $"{integer}u",
			_ => integer.ToString(CultureInfo.InvariantCulture)
		};
	}

	private static string Real(string text) => text.Contains('.') || text.Contains('E') ? text : text + ".0";

	private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

	//Every local a body names, so a parameter it never reads can be marked as such.
	private static HashSet<string> Names(IEnumerable<Stmt> body)
	{
		HashSet<string> names = new();
		void expr(Expr e)
		{
			switch (e)
			{
				case Local l: names.Add(l.Name); break;
				case Member m: expr(m.Holder); break;
				case At a: expr(a.Array); break;
				case Offset o: expr(o.Buffer); break;
				case Call c: foreach (Expr i in c.Args) expr(i); break;
				case Invoke i: foreach (Expr j in i.Args) expr(j); if (i.TemplateArgument != null) expr(i.TemplateArgument); break;
				case Construct c: expr(c.Value); break;
				case Binary b: expr(b.Left); expr(b.Right); break;
				case Not n: expr(n.Value); break;
				case SizeOf s: expr(s.Value); break;
				case Aggregate a: foreach (Expr i in a.Items) expr(i); break;
				case Bind b: foreach (Expr i in b.Values) expr(i); break;
			}
		}
		void stmt(Stmt s)
		{
			switch (s)
			{
				case Declare d: if (d.Init != null) expr(d.Init); if (d.Type is BufferType b) expr(b.Length); break;
				case Assign a: expr(a.Target); expr(a.Value); break;
				case Increment i: expr(i.Target); break;
				case AddTo a: expr(a.Target); expr(a.Value); break;
				case Eval e: expr(e.Value); break;
				case If i: expr(i.Condition); foreach (Stmt j in i.Then) stmt(j); break;
				case Switch w: expr(w.Clause); foreach (Case c in w.Cases) { expr(c.Label); foreach (Stmt j in c.Body) stmt(j); } break;
				case Return r: if (r.Value != null) expr(r.Value); break;
			}
		}
		foreach (Stmt s in body)
			stmt(s);
		return names;
	}
}
