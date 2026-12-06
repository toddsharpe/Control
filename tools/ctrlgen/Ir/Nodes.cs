using System.Collections.Generic;

namespace Ctrlgen.Ir;

//--- The IR: what each generated unit declares and does, with no target's spelling; Model -> Ir (Lowering) -> Cpp (Codegen) -> text (Render) ---

//The runtime's own types, which a target maps to its library's.
public enum Builtin
{
	Bool,
	Int,
	Size,
	Byte,
	Time,
	Cycle,
	Text,
	RxResult,
	NodeName,
	Hash,
	FrameSpec,
	FieldInfo,
	FrameBytes,
	Service,
	CalcCycle,
	Void
}

//A type the IR names.
public abstract record IrType;

//One of the runtime's types.
public sealed record BuiltinType(Builtin Kind) : IrType;

//A field's type: a primitive or an enum, with any extents.
public sealed record DataType(FieldType Type) : IrType;

//A record a node's units declare, such as State or Inputs.
public sealed record UnitType(Node Node, string Name) : IrType;

//A type the enclosing scope names, such as a tag's alias.
public sealed record LocalType(string Name) : IrType;

//A function's type parameter, standing for whatever type a caller's argument has.
public sealed record ParamType(string Name) : IrType;

//A byte buffer whose length is a constant.
public sealed record BufferType(Expr Length) : IrType;

//A fixed table of entries.
public sealed record TableType(IrType Element, int Length) : IrType;

//A fixed list of entries, which may be empty.
public sealed record ListType(IrType Element, int Length) : IrType;

//A read-only view of a list held elsewhere.
public sealed record ViewType(IrType Element) : IrType;

//A parameter or result that aliases what it names rather than copying it.
public sealed record ReferenceType(IrType Target, bool Const) : IrType;

//Every node of the model as one type, from which a platform's main picks the node it runs.
public sealed record NodeListType(IReadOnlyList<Node> Nodes) : IrType;

//A generated name: a node's unit (null for the model's), an optional scope inside it such as a message or tag, and the name.
public sealed record Symbol(Node Node, string Scope, string Name);

//An expression.
public abstract record Expr;

//A value of a field's type: a bool, a BigInteger, a double or an enum ordinal.
public sealed record Literal(FieldType Type, object Value) : Expr;

//A whole number: an offset, a count or a tick.
public sealed record Number(long Value) : Expr;

//A constant string.
public sealed record Text(string Value) : Expr;

//A list of bytes: a schema stream or a hash.
public sealed record Bytes(IReadOnlyList<byte> Value) : Expr;

//A name as fixed-width bytes, zero-padded: a node's name as a header carries it.
public sealed record FixedText(string Value, int Width) : Expr;

//A parameter, local or sibling constant, by name.
public sealed record Local(string Name) : Expr;

//A dotted path into a record: state.Baro.Altitude.
public sealed record Member(Expr Holder, string Name) : Expr;

//One element of an array, by its indices outermost first.
public sealed record At(Expr Array, IReadOnlyList<int> Indices) : Expr;

//The position a number of bytes into a buffer.
public sealed record Offset(Expr Buffer, int Bytes) : Expr;

//A generated constant or type, such as a message's spec or a peer's index.
public sealed record Constant(Symbol Symbol) : Expr;

//A member of an enum.
public sealed record EnumMember(EnumType Enum, string Member) : Expr;

//What taking a frame did.
public enum RxOutcome
{
	//A message or command the node takes.
	Accepted,

	//A frame for another node, or the node's own, which a shared service carries to every listener.
	Ignored,

	//A frame nothing in the model sends, such as one from a node built from another model.
	Rejected
}

//What taking a frame did.
public sealed record Outcome(RxOutcome Value) : Expr;

//A call to the runtime, with a type argument where the function takes one.
public sealed record Call(Runtime Function, IReadOnlyList<Expr> Args, IrType TypeArgument = null) : Expr;

//A call to a generated function, with a value as its template argument where it takes one.
public sealed record Invoke(Symbol Function, IReadOnlyList<Expr> Args, Expr TemplateArgument = null) : Expr;

//A value of a record type, braced, such as an instance's params as a template argument.
public sealed record Construct(IrType Type, Expr Value) : Expr;

//A binary operation.
public sealed record Binary(Op Op, Expr Left, Expr Right) : Expr;

//A truth value negated.
public sealed record Not(Expr Value) : Expr;

//The size of a buffer in bytes.
public sealed record SizeOf(Expr Value) : Expr;

//A braced list of values, such as a spec's.
public sealed record Aggregate(IReadOnlyList<Expr> Items) : Expr;

//A view's slots each bound to a value, braced as the view groups its slots by their dotted names.
public sealed record Bind(IReadOnlyList<Field> Slots, IReadOnlyList<Expr> Values) : Expr;

//The operators the generated code uses.
public enum Op
{
	Equal,
	NotEqual,
	Less,
	LessEqual,
	Greater,
	GreaterEqual,
	And,
	Or,
	Modulo,
	Divide
}

//The runtime's functions, which a target maps to its library's.
public enum Runtime
{
	WriteHeader,
	Put,
	Get,
	Matches,
	Received,
	IsCommand,
	IsFor,
	CommandHash,
	TakeCommand,
	PackCommand,
	Send,
	Print,
	PrintText,
	Same,
	SendConsole,
	IsConsole,
	ShowConsole
}

//A statement.
public abstract record Stmt;

//A local, value-initialized when Init is null and Zeroed is set, uninitialized when both are unset.
public sealed record Declare(IrType Type, string Name, Expr Init = null, bool Zeroed = false) : Stmt;

public sealed record Assign(Expr Target, Expr Value) : Stmt;

public sealed record Increment(Expr Target) : Stmt;

public sealed record AddTo(Expr Target, Expr Value) : Stmt;

public sealed record Eval(Expr Value) : Stmt;

public sealed record If(Expr Condition, IReadOnlyList<Stmt> Then) : Stmt;

//A multi-way branch on a value; a case breaks unless its body returns, and Default adds an empty default arm.
public sealed record Switch(Expr Clause, IReadOnlyList<Case> Cases, bool Default) : Stmt;

public sealed record Case(Expr Label, IReadOnlyList<Stmt> Body);

public sealed record Return(Expr Value) : Stmt;

//A note on the step that follows.
public sealed record Note(string Text) : Stmt;

//A blank line between steps.
public sealed record Gap : Stmt;

//A declaration a unit or scope holds, with the one sentence that describes it.
public abstract record Decl(string Description);

//An enum, with its members' names and a function naming a value.
public sealed record EnumDecl(EnumType Enum, string Description) : Decl(Description);

//A typedef of the model's.
public sealed record TypedefDecl(AliasType Alias, string Description) : Decl(Description);

//A struct of the model's: its members at their defaults, and the function walking them in a frame's order.
public sealed record StructDecl(StructType Struct, string Description) : Decl(Description);

//A record of fields, each at its default, grouped by their dotted names, and with Each set the function walking them in their order.
public sealed record RecordDecl(string Name, IReadOnlyList<Field> Fields, string Description, bool Each = false) : Decl(Description);

//A record of references to fields held elsewhere, grouped by their dotted names, through which a calc reads or, when Writable, writes them.
public sealed record ViewDecl(string Name, IReadOnlyList<Field> Fields, bool Writable, string Description) : Decl(Description);

//A record of members by type and name, each value-initialized.
public sealed record HolderDecl(string Name, IReadOnlyList<Param> Members, string Description) : Decl(Description);

//A table describing a record's fields by name, type and place.
public sealed record TableDecl(string Name, UnitType Holder, IReadOnlyList<Field> Fields, string Description) : Decl(Description);

//A named constant.
public sealed record ConstDecl(IrType Type, string Name, Expr Value, string Description = null) : Decl(Description);

//A name for a type within a scope.
public sealed record AliasDecl(string Name, IrType Type, string Description = null) : Decl(Description);

//A scope of declarations: a type holding static members when Static is set, deriving from Base when one is given, else a namespace.
public sealed record ScopeDecl(string Name, IReadOnlyList<Decl> Members, string Description, bool Static, IrType Base = null) : Decl(Description);

//A function, generic over its type parameters and template values when it has any; a null body declares one the node's own sources define.
public sealed record FunctionDecl(string Name, IrType Returns, IReadOnlyList<Param> Params, IReadOnlyList<Stmt> Body, string Description, string ReturnDoc = null, bool Constant = false, bool OneLine = false, IReadOnlyList<TypeParam> TypeParams = null, IReadOnlyList<Param> TemplateValues = null) : Decl(Description);

//An explicit instantiation of a function a definition's sources define as a template on one value: the function, the value and its parameters' types.
public sealed record InstantiateDecl(Symbol Function, Expr TemplateArgument, IReadOnlyList<IrType> Params) : Decl((string)null);

//What a type parameter's type must offer, which a target spells as its own constraint.
public enum Interface
{
	//Send a frame to a node's index and Receive the next one waiting, as Control::Transport names it.
	Transport
}

//A function's type parameter and the interface its type must offer.
public sealed record TypeParam(string Name, Interface Interface, string Doc);

//How a function uses a parameter it takes by reference.
public enum ParamMode
{
	In,
	Out,
	InOut
}

//A function's parameter.
public sealed record Param(IrType Type, string Name, string Doc, ParamMode Mode = ParamMode.In);

//A check, made where the code compiles, that the runtime packs a type in the bytes the generator counted.
public sealed record CheckDecl(IrType Type, int Size) : Decl((string)null);

//The kinds of unit a node, or the model, generates.
public enum UnitKind
{
	Types,
	State,
	Specs,
	Messages,
	Machines,
	Calcs,
	Node,
	Program,
	Services,
	Model,
	RoundTrip,
	Calc,
	Message,
	Command,
	Instances
}

//A file of the model's that stands alone, a calc, a telemetry or share, or a commands block, which generates a header of its own.
public sealed record Definition(UnitKind Kind, string Name);

//One generated unit: a node's (null for the model's) declarations of one kind, or a definition's, and the units and definitions it uses.
public sealed record Unit(Node Node, UnitKind Kind, IReadOnlyList<Decl> Decls, IReadOnlyList<(Node Node, UnitKind Kind)> Uses, Definition Definition = null, IReadOnlyList<Definition> Definitions = null);

//The lowered model: every unit.
public sealed record IrProgram(Model Model, IReadOnlyList<Unit> Units);
