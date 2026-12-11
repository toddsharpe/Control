using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//C++20: each header is written straight from the checked model as declarations already spelled, each in the scope that decides how its names are spelled, which the printer lays out.
public sealed class CppLanguage : ILanguage
{
	public string Name => "cpp";

	public string Called => "C++";

	public IReadOnlySet<string> Keywords { get; } = new HashSet<string>
	{
		"alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "bool", "break", "case", "catch", "char", "char8_t",
		"char16_t", "char32_t", "class", "compl", "concept", "const", "consteval", "constexpr", "constinit", "const_cast", "continue",
		"co_await", "co_return", "co_yield", "decltype", "default", "delete", "do", "double", "dynamic_cast", "else", "enum", "explicit",
		"export", "extern", "false", "float", "for", "friend", "goto", "if", "inline", "int", "long", "mutable", "namespace", "new",
		"noexcept", "not", "not_eq", "nullptr", "operator", "or", "or_eq", "private", "protected", "public", "register",
		"reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static", "static_assert", "static_cast", "struct",
		"switch", "template", "this", "thread_local", "throw", "true", "try", "typedef", "typeid", "typename", "union", "unsigned",
		"using", "virtual", "void", "volatile", "wchar_t", "while", "xor", "xor_eq"
	};

	public IEnumerable<(string Path, string Text)> Vehicle(Model model) => Emitter.Vehicle(model).Select(i => (i.Path, Printer.Print(i)));

	public IEnumerable<(string Path, string Text)> Standalone(Model model) => Emitter.Standalone(model).Select(i => (i.Path, Printer.Print(i)));
}

//Writes a model's headers. This file holds which headers there are and where each goes; Emitter.<Part>.cs writes the headers of each part.
internal sealed partial class Emitter
{
	private readonly Model _model;

	//The model's namespace, and the folder its headers go in, the namespace lowercased.
	private readonly string _ns;
	private readonly string _dir;

	private Emitter(Model model)
	{
		_model = model;
		_ns = model.Namespace;
		_dir = _ns;
	}

	//Every header a whole vehicle generates: each physical node's and its tasks', each definition's enums, the model's own, and each calc's, message's and commands block's.
	public static List<Header> Vehicle(Model model)
	{
		Emitter e = new(model);
		List<Header> headers = new();
		foreach (Node node in model.Nodes)
		{
			headers.Add(e.State(node));
			headers.Add(e.Fields(node));
			headers.Add(e.Specs(node));
			headers.Add(e.Messages(node));
			headers.Add(e.Machines(node));
			headers.Add(e.Calcs(node));
			headers.Add(e.NodeHeader(node));
			headers.Add(e.Program(node));
			if (node.Tasks.Count > 0)
				headers.Add(e.Links(node));
			foreach (Node task in node.Tasks)
			{
				headers.Add(e.State(task));
				headers.Add(e.Fields(task));
				headers.Add(e.Specs(task));
				headers.Add(e.Machines(task));
				headers.Add(e.Calcs(task));
				headers.Add(e.TaskHeader(task));
			}
		}
		headers.AddRange(model.Definitions.Select(e.Types));
		headers.Add(e.ModelTypes());
		headers.Add(e.Services());
		headers.Add(e.Index());
		headers.Add(e.RoundTrip());
		headers.AddRange(e.Definitions());
		headers.AddRange(model.Calcs.Where(i => i.Params.Count > 0).Select(e.Instances));
		return headers;
	}

	//Only the headers of the files that stand alone, as a render of one file writes, which are the same headers the whole vehicle writes for them.
	public static List<Header> Standalone(Model model) => new Emitter(model).Definitions().ToList();

	private IEnumerable<Header> Definitions() => _model.Calcs.Select(CalcHeader).Concat(_model.MessageDefinitions.Select(MessageHeader)).Concat(_model.CommandBlocks.Select(CommandHeader));

	//--- Where each header goes, which is also how another includes it: folders stay lowercase, a node's is named as the model names it, and a task's is in its host's ---

	private string ModelPath(string header) => $"{_dir}/{header}.h";

	private string NodePath(Node node, string header) => $"{_dir}/{node.Path}/{header}.h";

	private string TypesPath(NodeDefinition owner) => owner == null ? ModelPath("Types") : $"{_dir}/{owner.Name}/Types.h";

	private string CalcPath(Calc calc) => $"{_dir}/calc/{calc.Name}.h";

	private string InstancesPath(Calc calc) => $"{_dir}/calc/instances/{calc.Name}.h";

	private string MessagePath(string name) => $"{_dir}/message/{name}.h";

	private string CommandPath(CommandBlock block) => $"{_dir}/command/{block.Name}.h";

	//The namespace scope of a header of a physical node's or task's, in the node's own namespace.
	private Scope NodeUnit(Node node, string header) => Unit(NodePath(node, header), Speller.Space(node));

	//The namespace scope of a header in a namespace below the model's, the empty one the model's own.
	private Scope Unit(string path, string space = "") => new(new Header(path, space.Length == 0 ? _ns : $"{_ns}::{space}"), _ns, space);

	//Includes the headers declaring the types some types name: the model's for a typedef or struct, and an enum's owner's.
	private void IncludeTypes(Header header, IEnumerable<DataType> types)
	{
		foreach (NodeDefinition owner in types.SelectMany(i => i.Owners()).Distinct())
			header.Include(TypesPath(owner));
	}

	//--- What the generated code names in more than one header ---

	//A field as code reaches it from a node's own fields and its inputs, each by the name the code has it under: a parameter, or a local, which is state or in unless the code says another.
	private static string Access(Field field, string state = "state", string inputs = "in") => $"{(field.InInputs ? inputs : state)}.{field.Name}";

	//What a wire reaches: a field, a member of it, or one element of either.
	private static string Wired(Wire wire, string state = "state", string inputs = "in") => Access(wire.Field, state, inputs) + (wire.Member == null ? "" : "." + wire.Member) + string.Concat(wire.Indices.Select(i => $"[{i}]"));

	//When a message goes, as its spec's sentence ends: its phase, and the gates it goes only while.
	private static string Schedule(long phase, IReadOnlyList<string> gates, string whose = "")
	{
		string at = phase == 0 ? "" : $", {phase} ns into each period";
		string gate = gates.Count == 0 ? "" : $", while {whose}{string.Join(" and ", gates)} {(gates.Count == 1 ? "is" : "are")} true";
		return at + gate;
	}
}
