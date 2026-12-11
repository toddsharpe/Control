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

	public string RxResult => From("\"runtime/Frame.h\"", "Control::rx_e");

	public string NodeName => From("\"runtime/Frame.h\"", "Control::node_name_t");

	public string Hash => From("\"runtime/Frame.h\"", "Control::hash_t");

	public string FrameSpec => From("\"runtime/Frame.h\"", "Control::frame_spec_t");

	public string Service => From("\"runtime/Service.h\"", "Control::service_t");

	public string Cycle => From("\"runtime/Calc.h\"", "Control::cycle_t");

	//The view a physical node's cycle figures are written through, the same for every node.
	public string CycleView => From("\"runtime/Cycle.h\"", "Control::cycle_view_t");

	public string NoLinks => From("\"runtime/Node.h\"", "Control::NoLinks");

	//A row of a table of a record's fields, and the code it gives a field's type.
	public string FieldRow => From("\"runtime/Field.h\"", "Control::field_t");

	public string TypeCode(string type) => From("\"runtime/Field.h\"", $"Control::type_code_t::{type}");

	public string Stamped(string payload) => From("\"runtime/TripleBuffer.h\"", $"Control::stamped_t<{payload}>");

	public string List(string element) => From("\"runtime/Calc.h\"", $"Control::List<{element}>");

	public string Array(string element, int length) => From("<array>", $"std::array<{element}, {length}>");

	public string Span(string element) => From("<span>", $"std::span<const {element}>");

	public string NodeList(IEnumerable<string> nodes) => From("\"runtime/NodeList.h\"", $"Control::NodeList<{string.Join(", ", nodes)}>");

	public string TaskList(IEnumerable<string> tasks) => From("\"runtime/Task.h\"", $"Control::TaskList<{string.Join(", ", tasks)}>");

	//The concept a link's type must model.
	public string Transport => From("\"runtime/Transport.h\"", "Control::Transport");

	//What taking a frame did: Accepted, Ignored or Rejected.
	public string Rx(string outcome) => From("\"runtime/Frame.h\"", $"Control::rx_e::{outcome}");

	//--- The runtime's functions ---

	public string Frame(string function, params string[] args) => Call("\"runtime/Frame.h\"", function, args);

	public string Wire(string function, params string[] args) => Call("\"runtime/Wire.h\"", function, args);

	public string Command(string function, params string[] args) => Call("\"runtime/Command.h\"", function, args);

	public string Console(string function, params string[] args) => Call("\"runtime/Console.h\"", function, args);

	public string Print(string function, params string[] args) => Call("\"runtime/Print.h\"", function, args);

	public string Buffer(string function, params string[] args) => Call("\"runtime/TripleBuffer.h\"", function, args);

	public string Receipt(string function, params string[] args) => Call("\"runtime/Receipt.h\"", function, args);

	//A link's Send, which only a Transport has.
	public string Send(string transport, params string[] args) => From("\"runtime/Transport.h\"", $"{transport}.Send({string.Join(", ", args)})");

	//The check, made where the header compiles, that the runtime packs a type in the bytes ctrlgen counted.
	public Decl WireSize(string type, int size)
	{
		_includes.Add("\"runtime/Wire.h\"");
		return new LineDecl($"static_assert(Control::WIRE_SIZE<{type}> == {size}, \"ctrlgen and Control::Put disagree on {type}\")");
	}

	private string Call(string include, string function, string[] args) => From(include, $"Control::{function}({string.Join(", ", args)})");
}
