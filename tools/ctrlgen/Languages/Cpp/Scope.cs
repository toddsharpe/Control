using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//A function's parameter: how its signature declares it, its name, and its line of Doxygen, with [out] or [in,out] when it is written. A body reads it by naming the parameter itself, as in $"{frame}", never by spelling its name, so the function taking the body knows which of its parameters the body reads.
internal sealed record Param(string Text, string Name, string Doc, string Mode = "")
{
	public const string Out = "[out]";
	public const string InOut = "[in,out]";

	//What stands before a parameter's name wherever a body reads it, until the function taking the body has seen it; no name a model gives can hold it.
	public const char Mark = '\u0001';

	//A parameter of a type, as const T& name.
	public static Param Of(string type, string name, string doc, string mode = "") => new($"{type} {name}", name, doc, mode);

	//The parameter as a body reads it: its name, marked.
	public override string ToString() => Mark + Name;

	public static implicit operator string(Param parameter) => parameter.ToString();

	//The names of the parameters some code reads.
	public static HashSet<string> Read(IEnumerable<string> code)
	{
		HashSet<string> names = new();
		foreach (string text in code)
		{
			for (int at = text.IndexOf(Mark); at >= 0; at = text.IndexOf(Mark, at + 1))
			{
				int end = at + 1;
				while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
					end++;
				names.Add(text[(at + 1)..end]);
			}
		}
		return names;
	}

	//Code as the header writes it, each parameter it reads by its name alone.
	public static string Unmark(string code) => code?.Replace(Mark.ToString(), "");
}

//A template parameter: how a template's head declares it, its name, and its line of Doxygen.
internal sealed record TypeParam(string Head, string Name, string Doc);

//Where code is being written: a header, and in it a namespace or a type. The scope decides how every generated name is spelled there and what a function or constant declared there is, so no header chooses either line by line: a name is bare only at the namespace scope of the namespace it is in, and in full, as ::demo::fc1::Receive, inside every type, where a member could hide it.
internal sealed class Scope
{
	private readonly List<Decl> _decls;

	//The namespace scope of a header whose namespace is home below the model's: the empty one the model's own, a node's as Fc1, or none, as null, for a header outside the model's namespace, where no name is bare.
	public Scope(Header header, string ns, string home)
		: this(header, new Speller(ns, home), false, header.Decls)
	{
	}

	private Scope(Header header, Speller names, bool inType, List<Decl> decls)
	{
		Header = header;
		Names = names;
		InType = inType;
		_decls = decls;
	}

	public Header Header { get; }

	//How generated names, types and values are spelled here.
	public Speller Names { get; }

	//Whether what is declared here is a member of a type.
	public bool InType { get; }

	public void Add(Decl decl) => _decls.Add(decl);

	public void Add(IEnumerable<Decl> decls) => _decls.AddRange(decls);

	//--- The scopes within this one ---

	//A struct declared here, its members written in a scope of their own, where every name is spelled in full; its base is spelled here, outside it.
	public CppStruct Struct(string name, string doc, Action<Scope> members, string @base = null, IReadOnlyList<TypeParam> typeParams = null)
	{
		List<Decl> decls = new();
		members(new Scope(Header, Names.Full, true, decls));
		return new CppStruct(name, decls, Describe(doc, typeParams, null, null), Base: @base, Template: Template(typeParams));
	}

	//A namespace declared here, which spells names as this one does, since what this one declares is found from inside it.
	public NamespaceDecl Namespace(string name, string doc, Action<Scope> members)
	{
		List<Decl> decls = new();
		members(new Scope(Header, Names, InType, decls));
		return new NamespaceDecl(name, decls, Doc.Of(doc));
	}

	//This scope with every name spelled in full, as an explicit instantiation names a template and its arguments.
	public Scope Qualified() => new(Header, Names.Full, InType, _decls);

	//--- What is declared here ---

	//What a constant declared here is: a static member of a type, or inline at namespace scope.
	public string Constexpr => InType ? "static constexpr" : "inline constexpr";

	//A constant: its type, its name, with any extents, and its value.
	public LineDecl Constant(string type, string name, string value, string doc = null) => new($"{Constexpr} {type} {name} = {value}", Doc.Of(doc));

	//A name for a type, generic over its template parameters when it has any.
	public LineDecl Alias(string name, string type, string doc = null, IReadOnlyList<TypeParam> typeParams = null) => new($"using {name} = {type}", Describe(doc, typeParams, null, null), Template(typeParams));

	//A function with a body: in a type a static member, else inline, or neither when a template; constexpr when it may run as the program compiles. A parameter its body never reads is marked so.
	public FunctionDecl Function(string returns, string name, IReadOnlyList<Param> parameters, IReadOnlyList<Stmt> body, string doc, string returnDoc = null, bool constant = false, bool oneLine = false, IReadOnlyList<TypeParam> typeParams = null)
	{
		bool generic = typeParams is { Count: > 0 };
		string specifiers = InType ? (constant ? "static constexpr" : "static") : constant ? "constexpr" : generic ? null : "inline";
		string signature = Join(specifiers, returns, $"{name}({Declare(parameters, Param.Read(Code(body)))})");
		return new FunctionDecl(signature, Unmark(body), Describe(doc, typeParams, parameters, returnDoc), oneLine, Template(typeParams));
	}

	//A function a calc's sources define: declared here, and a template on its template parameters when it has any.
	public FunctionDecl Declared(string returns, string name, IReadOnlyList<Param> parameters, string doc, IReadOnlyList<TypeParam> typeParams = null)
	{
		string signature = Join(InType ? "static" : null, returns, $"{name}({string.Join(", ", parameters.Select(i => i.Text))})");
		return new FunctionDecl(signature, null, Describe(doc, typeParams, parameters, null), false, Template(typeParams));
	}

	//A constexpr constructor binding each member in order, a parameter no initializer reads marked so.
	public ConstructorDecl Constructor(string name, IReadOnlyList<Param> parameters, IReadOnlyList<string> initializers, string doc) =>
		new($"constexpr {name}({Declare(parameters, Param.Read(initializers))})", initializers.Select(Param.Unmark).ToList(), Describe(doc, null, parameters, null));

	//A record's members: each slot at its default, nested by its dotted name.
	public List<Decl> Record(IEnumerable<Slot> slots) => Names.Record(slots);

	//A view's members: a reference to each slot's field, read-only unless the view writes them.
	public List<Decl> View(IEnumerable<Slot> slots, bool writable) => Names.View(Header, slots, writable);

	//--- How a declaration is put together ---

	//Parameters as a signature declares them, each one the body does not read marked unused.
	private static string Declare(IReadOnlyList<Param> parameters, HashSet<string> read) => string.Join(", ", parameters.Select(i => read.Contains(i.Name) ? i.Text : "[[maybe_unused]] " + i.Text));

	//Every piece of code some statements hold, in which a parameter may be read.
	private static IEnumerable<string> Code(IEnumerable<Stmt> body)
	{
		foreach (Stmt stmt in body)
		{
			switch (stmt)
			{
				case Line l:
					yield return l.Text;
					break;
				case If i:
					yield return i.Condition;
					foreach (string code in Code(i.Then))
						yield return code;
					break;
				case Switch s:
					yield return s.Clause;
					foreach (Case c in s.Cases)
					{
						yield return c.Label;
						foreach (string code in Code(c.Body))
							yield return code;
					}
					break;
			}
		}
	}

	//Statements as the header writes them, each parameter they read by its name alone.
	private static IReadOnlyList<Stmt> Unmark(IEnumerable<Stmt> body) => body.Select(stmt => stmt switch
	{
		Return r => new Return(Param.Unmark(r.Value)),
		Line l => new Line(Param.Unmark(l.Text)),
		If i => new If(Param.Unmark(i.Condition), Unmark(i.Then)),
		Switch s => new Switch(Param.Unmark(s.Clause), s.Cases.Select(c => new Case(Param.Unmark(c.Label), Unmark(c.Body))).ToList(), s.Default),
		_ => stmt
	}).ToList();

	//The head a template takes, or null for what is none.
	private static string Template(IReadOnlyList<TypeParam> typeParams) => typeParams is { Count: > 0 } ? $"template <{string.Join(", ", typeParams.Select(i => i.Head))}>" : null;

	//A Doxygen block: the sentence, a @tparam per template parameter, a @param per parameter that says anything, and what it returns.
	private static Doc Describe(string doc, IReadOnlyList<TypeParam> typeParams, IReadOnlyList<Param> parameters, string returnDoc)
	{
		IEnumerable<string> tags = (typeParams ?? Array.Empty<TypeParam>()).Select(i => $"@tparam {i.Name} {i.Doc}")
			.Concat((parameters ?? Array.Empty<Param>()).Where(i => i.Doc != null).Select(i => $"@param{i.Mode} {i.Name} {i.Doc}"));
		return Doc.Of(doc, tags, returnDoc);
	}

	private static string Join(params string[] parts) => string.Join(" ", parts.Where(i => !string.IsNullOrEmpty(i)));
}
