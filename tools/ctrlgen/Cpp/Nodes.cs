using System.Collections.Generic;

namespace Ctrlgen.Cpp;

//--- The C++ representation: declarations and statements already spelled as C++, which Render only lays out ---

//A Doxygen block: one sentence, then any @param, @tparam and @return lines.
public sealed record CppDox(string Description, IReadOnlyList<string> Tags);

//A declaration, with its Doxygen block or none.
public abstract record CppDecl(CppDox Dox);

public sealed record CppNamespace(string Name, IReadOnlyList<CppDecl> Members, CppDox Dox) : CppDecl(Dox);

//A struct, deriving from Base when one is given; a Declarator names the member a nested struct also declares, as in struct Baro_t { ... } Baro;.
public sealed record CppStruct(string Name, IReadOnlyList<CppDecl> Members, CppDox Dox, string Declarator = null, string Base = null) : CppDecl(Dox);

public sealed record CppEnum(string Name, string Underlying, IReadOnlyList<string> Members, CppDox Dox) : CppDecl(Dox);

//A variable or member: specifiers, type, a declarator that may carry extents, and an initializer or none.
public sealed record CppVariable(string Specifiers, string Type, string Declarator, string Initializer, CppDox Dox) : CppDecl(Dox);

//A variable whose braced initializer runs one row to a line; DoubleBrace wraps the rows as std::array's aggregate needs.
public sealed record CppList(string Specifiers, string Type, string Declarator, IReadOnlyList<string> Rows, CppDox Dox, bool DoubleBrace) : CppDecl(Dox);

public sealed record CppAlias(string Name, string Type, CppDox Dox = null) : CppDecl(Dox);

public sealed record CppStaticAssert(string Condition, string Message) : CppDecl((CppDox)null);

//An explicit instantiation of a function template: template void <Function>(<Params>);.
public sealed record CppInstantiation(string Function, IReadOnlyList<string> Params) : CppDecl((CppDox)null);

//A function; a null body declares it, OneLine puts a single-statement body on the signature's line, and Template heads a generic one.
public sealed record CppFunction(string Specifiers, string Returns, string Name, IReadOnlyList<string> Params, IReadOnlyList<CppStmt> Body, CppDox Dox, bool OneLine = false, string Template = null) : CppDecl(Dox);

//A statement.
public abstract record CppStmt;

public sealed record CppLine(string Text) : CppStmt;

public sealed record CppIf(string Condition, IReadOnlyList<CppStmt> Then) : CppStmt;

public sealed record CppSwitch(string Clause, IReadOnlyList<CppCase> Cases, bool Default) : CppStmt;

//A switch arm, which ends in a break unless its body leaves the function.
public sealed record CppCase(string Label, IReadOnlyList<CppStmt> Body, bool Breaks);

public sealed record CppComment(string Text) : CppStmt;

public sealed record CppBlank : CppStmt;

//A header: where it goes under the output directory, what it includes, and what it declares.
public sealed record CppFile(string Path, IReadOnlyList<string> Includes, IReadOnlyList<CppDecl> Decls);
