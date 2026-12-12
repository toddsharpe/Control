using System;
using System.Collections.Generic;

namespace Ctrlgen.Cpp;

//One header being written: where it goes, the namespace it declares in, its declarations, and the includes its spelling has needed so far. The runtime's names are spelled through it, so a header includes exactly what it names.
internal sealed class Header
{
	private readonly SortedSet<string> _includes = new(StringComparer.Ordinal) { "<cstdint>" };

	public Header(string path, string @namespace)
	{
		Path = path;
		Namespace = @namespace;
	}

	//The header's path under the out-dir, which is also how another includes it.
	public string Path { get; }

	public string Namespace { get; }

	public List<Decl> Decls { get; } = new();

	//The runtime's namespace, which a header gives what the runtime's templates look up by type: an enum's names.
	public const string Runtime = "Control";

	//What the header declares in the runtime's namespace, after its own.
	public List<Decl> Tail { get; } = new();

	//What the header includes, in name order.
	public IReadOnlyCollection<string> Includes => _includes;

	//Includes another generated header, by its path under the out-dir.
	public void Include(string path) => _includes.Add($"\"{path}\"");

	//A name that needs an include to be spelled.
	private string From(string include, string name)
	{
		_includes.Add(include);
		return name;
	}

	//--- The runtime's types ---

	public string Nano => From("\"runtime/Time.h\"", "Control::nano_t");

	public string Second => From("\"runtime/Time.h\"", "Control::SECOND");

	public string Size => From("<cstddef>", "size_t");

	public string NodeName => From("\"runtime/Frame.h\"", "Control::node_name_t");

	public string Hash => From("\"runtime/Frame.h\"", "Control::hash_t");

	public string FrameSpec => From("\"runtime/Frame.h\"", "Control::frame_spec_t");

	public string Service => From("\"runtime/Service.h\"", "Control::service_t");

	public string Cycle => From("\"runtime/Calc.h\"", "Control::cycle_t");

	//The view a physical node's cycle figures are written through, the same for every node.
	public string CycleView => From("\"runtime/Cycle.h\"", "Control::cycle_view_t");

	public string NoLinks => From("\"runtime/Node.h\"", "Control::NoLinks");

	//A row of a table of a record's fields, and the code it gives a field's type.
	public string FieldRow => From("\"sim/Field.h\"", "Control::field_t");

	public string TypeCode(string type) => From("\"sim/Field.h\"", $"Control::type_code_t::{type}");

	public string Held(string payload) => From("\"runtime/Receipt.h\"", $"Control::held_t<{payload}>");

	public string List(string element) => From("\"runtime/Calc.h\"", $"Control::List<{element}>");

	public string Array(string element, int length) => From("<array>", $"std::array<{element}, {length}>");

	public string Span(string element) => From("<span>", $"std::span<const {element}>");

	public string TaskList(IEnumerable<string> tasks) => From("\"runtime/Task.h\"", $"Control::TaskList<{string.Join(", ", tasks)}>");

	//--- The runtime's templates, which generated data fills in ---

	public string Tuple(string template, params string[] args) => Template("\"runtime/Tuple.h\"", template, args);

	//A view the runtime reads or writes by place: a reference per type, const when read.
	public string Positional(IEnumerable<string> types, bool writable) => Tuple(writable ? "Writes" : "Reads", Args.Flat("Control::Types", types));

	public string Place(string template, params string[] args) => Template("\"runtime/Place.h\"", template, args);

	public string Message(string template, params string[] args) => Template("\"runtime/Message.h\"", template, args);

	public string Machine(string template, params string[] args) => Template("\"runtime/Machine.h\"", template, args);

	public string Dispatch(string template, params string[] args) => Template("\"runtime/Dispatch.h\"", template, args);

	public string Receive(string template, params string[] args) => Template("\"runtime/Receive.h\"", template, args);

	public string Trip(string template, params string[] args) => Template("\"runtime/Trip.h\"", template, args);

	public string Members(string template, params string[] args) => Template("\"runtime/Wire.h\"", template, args);

	//The template an enum's names specialize, for the enum.
	public string EnumNames(string type) => Template("\"runtime/Enum.h\"", "Enum", new[] { type })["Control::".Length..];

	//A template of the runtime's by name alone, for a list of arguments laid out a row to a line.
	public string Named(string include, string template) => From($"\"runtime/{include}.h\"", $"Control::{template}");

	private string Template(string include, string template, string[] args) => From(include, Args.Flat($"Control::{template}", args));

	//The check, made where the header compiles, that the runtime packs a type in the bytes ctrlgen counted.
	public Decl WireSize(string type, int size)
	{
		_includes.Add("\"runtime/Wire.h\"");
		return new LineDecl($"static_assert(Control::WIRE_SIZE<{type}> == {size}, \"ctrlgen and Control::Put disagree on {type}\")");
	}

}
