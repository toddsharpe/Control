using System.Collections.Generic;
using System.Numerics;
using E = ctrlgen.EvalExpressions;

namespace ctrlgen.Lower
{
	/*
	 * Names.
	 */
	public abstract record Arg;
	public record Part(string Text, List<Arg> Args = null);
	public record Name(List<Part> Parts, bool Global = false);

	/*
	 * Types.
	 */
	public abstract record Type : Arg;
	public record Primitive(E.Primitive Kind) : Type;
	public record Named(Name Name) : Type;
	public record Const(Type Of) : Type;
	public record Ref(Type Of) : Type;
	public record Pointer(Type Of, bool Fixed = false) : Type;
	public record Array(Type Of, List<int> Extents) : Type;

	/*
	 * Expressions.
	 */
	public enum Op { Equal, NotEqual, Less, LessEqual, Greater, GreaterEqual, And, Or, Add, Sub, Mul, Div, Mod }
	public enum NumberKind { Plain, Unsigned, UnsignedLong, Long, HexByte, HexUnsigned }
	public enum Layout { Inline, Lines, Rows }

	public abstract record Expr : Arg;
	public record Ident(Name Name) : Expr;
	public record Member(Expr Of, string Field) : Expr;
	public record Index(Expr Of, int At) : Expr;
	public record AddressOf(Expr Of) : Expr;
	public record Not(Expr Of) : Expr;
	public record Negate(Expr Of) : Expr;
	public record Increment(Expr Of) : Expr;
	public record Binary(Op Op, Expr Left, Expr Right) : Expr;
	public record Paren(Expr Of) : Expr;
	public record Call(Expr Callee, List<Expr> Args, bool Macro = false) : Expr;
	public record Cast(Type To, Expr Of) : Expr;
	public record Init(Type Type, List<Expr> Items, Layout Layout = Layout.Inline, int PerRow = 0) : Expr;
	public record Designated(string Field, Init Value) : Expr;
	public record Number(BigInteger Value, NumberKind Kind = NumberKind.Plain) : Expr;
	public record Real(double Value, bool Single) : Expr;
	public record Bool(bool Value) : Expr;
	public record Text(string Value) : Expr;

	/*
	 * Statements and declarations.
	 */
	[System.Flags]
	public enum Spec { None = 0, Static = 1, Inline = 2, Constexpr = 4, Constinit = 8 }

	public abstract record Item;
	public record Blank : Item;
	public record Comment(string Text, bool Block = false) : Item;
	public record Include(string Path) : Item;

	public record Do(Expr Expr) : Item;
	public record Assign(Expr To, Expr From) : Item;
	public record Return(Expr Value) : Item;
	public record Break : Item;
	public record Continue : Item;
	public record If(Expr Condition, List<Item> Then, List<Item> Else = null) : Item;
	public record Case(Expr Label, List<Item> Body);
	public record Switch(Expr On, List<Case> Cases) : Item;
	public record For(Variable Start, Expr Condition, Expr Step, List<Item> Body) : Item;

	public record Param(Type Type, string Name = null);
	public record Namespace(Name Name, List<Item> Body) : Item;
	public record Enum(string Name, Type Underlying, List<string> Members) : Item;
	public record Variable(Spec Spec, Type Type, Name Name, Expr Value = null, bool Direct = false, List<Param> Template = null) : Item;
	public record Alias(string Name, Type Of) : Item;
	public record Struct(string Name, List<Item> Members, List<string> Types = null, string Instance = null) : Item;
	public record Function(Spec Spec, Type Returns, Name Name, List<Param> Params, List<Item> Body = null, List<Param> Template = null) : Item;
	public record StructInstance(Name Name) : Item;
	public record FunctionInstance(Function Function) : Item;

	/*
	 * Files.
	 */
	public record Unit(string Path, bool Header, List<string> Includes, List<string> System, List<Item> Body);
	public record Code(List<Unit> Units, string Namespace);
}
