using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//The second phase: turns what the files declare into the model, a step to each Builder.<Step>.cs, reporting only what stops it making a thing: a name that resolves to nothing, a value that does not evaluate, an import that hides something or a second thing of one name.
public sealed partial class Builder
{
	//A physical node, or a task beside one, as if its file were written out for it alone: its node's dispatch with its manifest entry's overrides and additions, and everything it sends and receives.
	private sealed class Written
	{
		public string Name { get; init; }

		public NodeDefinition Definition { get; init; }

		public Location Location { get; init; }

		public bool Task { get; init; }

		public List<StepDecl> Dispatch { get; } = new();

		//The telemetry its dispatch sends, by name, in its order.
		public IEnumerable<NameRef> Telemetry => Dispatch.Select(i => i.Telemetry).Where(i => i != null);

		//The entries of the shares its dispatch sends, one per node each goes to, in its order.
		public IEnumerable<ShareDecl> ShareTx => Dispatch.Select(i => i.ShareTx).Where(i => i != null);

		//The shares its dispatch takes, in its order.
		public IEnumerable<ShareDecl> ShareRx => Dispatch.Select(i => i.ShareRx).Where(i => i != null);

		//Where a step's telemetry or share entry runs in the dispatch.
		public int Order(object entry) => Dispatch.FindIndex(i => ReferenceEquals(i.Telemetry, entry) || ReferenceEquals(i.ShareRx, entry) || ReferenceEquals(i.ShareTx, entry));

	}

	private readonly Diagnostics _d;

	//What the files declare, as written.
	private readonly Declarations _declarations;
	private readonly Model _model;
	private readonly Evaluator _evaluator;
	private readonly Visibility _visibility;

	//What checks the names only a file holds, a machine's and a device list's, which Validate never sees.
	private readonly Identifiers _identifiers;

	//What Add is handed with the model: the binds and conditions that wait for every field.
	private readonly Draft _draft;

	//Each node's and task's file, by the definition it made.
	private readonly Dictionary<NodeDefinition, NodeDecl> _declared = new();

	//Every physical node and task, as if written out, in the manifest's order and then the tasks'.
	private readonly List<Written> _written = new();

	//The vehicle the manifest names, and the names it gives its physical nodes, in its order.
	private VehicleDecl _vehicle;
	private readonly List<string> _manifest = new();

	//Each machine's file by the node folder that owns it, none for one at the top, and its name.
	private readonly Dictionary<(string Owner, string Name), MachineDecl> _machines = new();

	//The enums of each machine a node lists, which every physical node of it shares.
	private readonly Dictionary<(NodeDefinition, string), (EnumType States, EnumType Commands, EnumType Phases)> _machineEnums = new();

	//Each machine on a physical node or task, with the file it came from.
	private readonly List<(MachineDecl Declared, Machine Machine)> _running = new();

	private Builder(Declarations declarations, string ns, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		_d = diagnostics;
		_declarations = declarations;
		_identifiers = new Identifiers(languages, diagnostics);
		_model = new Model { Namespace = ns };
		_visibility = new Visibility(declarations.Imports);
		_evaluator = new Evaluator(diagnostics, _visibility);
		_draft = new Draft { Model = _model, Evaluator = _evaluator };
	}

	//Builds a whole vehicle from its files: every physical node and what each runs, sends and takes, with no field but those a file declares.
	public static Draft Vehicle(Declarations declarations, string ns, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Builder b = new(declarations, ns, languages, diagnostics);

		//What the files declare and every physical node, which a node's enums need to be declared in.
		b.Services();
		b.Constants();
		b.Definitions();
		b.Nodes();
		b.Tasks();
		b.Enums();
		b.Types();
		b.MachineEnums();

		//Each definition from its file, typed now that every type exists.
		b.Machines();
		b.MessageDefinitions();
		b.CommandBlocks();
		b.Calcs();

		//Each physical node's parts and the fields its files declare: its calc instances and their outputs, its commands, and its machines' outputs and logic.
		b.CalcUses();
		b.Commands();
		b.MachineOutputs();
		b.MachineLogic();

		//What travels: each message from its sender to its receivers, and the step each goes or is taken at.
		b.Messages();
		return b._draft;
	}

	//Builds the files a render reads: a telemetry, share, commands block or calc, or each one a node names, and the services, constants and types their imports declare, with no manifest in view.
	public static Draft Standalone(Declarations declarations, string ns, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Builder b = new(declarations, ns, languages, diagnostics);
		b.Services();
		b.Constants();
		b.Definitions();
		b.Enums();
		b.Types();
		b.MachineEnums();
		b.MessageDefinitions();
		b.CommandBlocks();
		b.Calcs();
		return b._draft;
	}

	//--- What the steps share ---

	//The service a frame or commands block goes on, by name, refusing one the model lacks or the naming file does not import.
	private Service FindService(string name, Location location, string what)
	{
		Service service = _model.Services.FirstOrDefault(i => i.Name == name);
		if (service == null)
			_d.Error(location, $"{what} goes on '{name}', which is not a service{ServiceList()}");
		else if (!_visibility.Sees(location, service.Location))
			_d.Error(location, Visibility.Hidden($"service '{name}'", service.Location));
		return service;
	}

	private string ServiceList() => _model.Services.Count == 0 ? "; a _svc.yaml file declares them" : $" ({string.Join(", ", _model.Services.Select(i => i.Name))})";

	//The physical node or task a written-out node resolved to, or null for a duplicate's, whose contents were already refused.
	private Node Owner(Written w)
	{
		Node node = w.Task ? _model.Tasks.FirstOrDefault(i => i.Name == w.Name) : _model.Find(w.Name);
		return node != null && node.Location == w.Location ? node : null;
	}

	//A whole number of nanoseconds, as a period, a phase or a sequence's time is written, or null once its error is reported, which starts with what it is.
	private BigInteger? Nanoseconds(Expr expr, string what, Location location)
	{
		object value = _evaluator.Evaluate(expr, out string error);
		if (value == null)
			_d.Error(location, $"{what}: {error}");
		else if (value is Name name)
			_d.Error(location, $"{what}: '{name}' names no constant");
		else if (value is not BigInteger nanoseconds)
			_d.Error(location, $"{what} is '{expr}', which is not a whole number of nanoseconds");
		else
			return nanoseconds;
		return null;
	}

	//A period in nanoseconds, positive and within a nano_t, or 0 once its error is reported.
	private long Period(Expr expr, string what, Location location)
	{
		BigInteger? period = Nanoseconds(expr, what, location);
		if (period == null)
			return 0;
		if (period <= 0 || period > long.MaxValue)
		{
			_d.Error(location, $"{what} is {period} ns; a period is positive");
			return 0;
		}
		return (long)period;
	}

	//A type a file that stands alone names, a node's enum by its node, as fc.flight_State, since a physical node's name needs the manifest.
	private DataType ResolveDefined(TypeRef t, string what, bool list = false)
	{
		int dot = t.Name.IndexOf('.');
		Node physical = dot < 0 ? null : _model.Find(t.Name[..dot]);
		if (physical != null)
		{
			_d.Error(t.Location, $"'{t.Name}': a {what} names a node's enum by its node, as {physical.Definition.Name}.{t.Name[(dot + 1)..]}, so it stands alone");
			return null;
		}
		return ResolveType(t, null, list);
	}

	//The type a type names, as a node's own file or machine names it when a node is given, and a list of it only where list allows one, as a calc's input does.
	private DataType ResolveType(TypeRef t, Node node, bool list = false)
	{
		if (t.List)
		{
			if (list)
				return ResolveType(t with { List = false }, node)?.List;
			_d.Error(t.Location, $"'{t}': only a calc's input is a list, which each instance wires to as many fields as it names");
			return null;
		}

		List<int> extents = new();
		foreach (Expr e in t.Extents)
		{
			object extent = _evaluator.Evaluate(e, out string error);
			if (extent == null)
			{
				_d.Error(t.Location, $"'{t}': {error}");
				return null;
			}
			if (extent is not BigInteger count || count <= 0 || count > int.MaxValue)
			{
				_d.Error(t.Location, $"'{t}': an array's extents are positive");
				return null;
			}
			extents.Add((int)count);
		}

		if (Primitives.TryParse(t.Name, out Primitive primitive))
			return new DataType(primitive, extents);

		EnumType type;
		int dot = t.Name.IndexOf('.');
		if (dot < 0)
		{
			type = node?.Definition.FindEnum(t.Name) ?? Seen(_model.FindEnum(t.Name), t, i => i.Location);
		}
		else
		{
			//A node's enum is named by its node, or in a machine by one of its physical nodes.
			string prefix = t.Name[..dot];
			NodeDefinition owner = _model.Find(prefix)?.Definition ?? _model.Definitions.FirstOrDefault(i => i.Name == prefix);
			type = owner?.FindEnum(t.Name[(dot + 1)..]);
			if (type != null && !_visibility.Sees(t.Location, owner.Location))
				_d.Error(t.Location, Visibility.Hidden($"node {owner.Name}'s enum '{t.Name}'", owner.Location));
		}
		if (type != null)
			return new DataType(type, extents);

		Typedef alias = dot < 0 ? Seen(_model.FindTypedef(t.Name), t, i => i.Location) : null;
		if (alias != null)
			return new DataType(alias, extents);
		StructType @struct = dot < 0 ? Seen(_model.FindStruct(t.Name), t, i => i.Location) : null;
		if (@struct != null)
			return new DataType(@struct, extents);

		string enums = node == null ? "an enum of the model's, or <Node>.<Enum>, the way a calc names a node's" : $"an enum of {node.Name}'s or the model's, or <Node>.<Enum>";
		_d.Error(t.Location, $"'{t.Name}' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, a typedef or struct of the model's, {enums}");
		return null;
	}

	//A type of the model's a type names, reporting it when the naming file does not import the one declaring it.
	private T Seen<T>(T declared, TypeRef t, Func<T, Location> location) where T : class
	{
		if (declared != null && !_visibility.Sees(t.Location, location(declared)))
			_d.Error(t.Location, Visibility.Hidden($"type '{t.Name}'", location(declared)));
		return declared;
	}

	//A value a declaration gives, or its type's default when it gives none; null once a wrong one is reported.
	private Value ValueOrDefault(ValueRef written, DataType type, string name) => written == null ? Value.Default(type) : _evaluator.Value(written, type, $"'{name}'");

	//Checks a name only a file holds can be an identifier the generated code uses as written.
	private bool CheckIdentifier(string name, Location location, string what) => _identifiers.Check(name, location, what);
}
