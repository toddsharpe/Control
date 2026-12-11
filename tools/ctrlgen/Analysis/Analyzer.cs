using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Ctrlgen;

//Turns what the files declare into a checked model, reporting every rule broken rather than stopping at the first. This file holds what the stages share and the order they run in; each Analyzer.<Stage>.cs is a stage.
public sealed partial class Analyzer
{
	//The service a console goes on unless its node names another.
	public const string TelemetryService = "Telemetry";

	//The most services a model has: an in-process bus keeps a node's subscriptions as one 64-bit mask.
	private const int MaxServices = 64;

	//The names every node's generated code already holds, which no message, machine or calc instance's function may take.
	private static readonly HashSet<string> NodeReserved = new()
	{
		"State", "Inputs", "Memory", "Node", "Receive", "ReceiveCommand", "Inbox", "INDEX", "NAME", "STATE_FIELDS", "INPUT_FIELDS",
		"COMMANDS_JSON", "Field", "Command", "Console", "to_str", "Control", "Receiver", "Views"
	};

	//The names a calc's own generated code declares inside it, which no calc may take.
	private static readonly HashSet<string> CalcReserved = new() { "Inputs", "Outputs", "State", "Params", "Init", "Run" };

	//The fields every machine writes under its name, which no output may be called.
	private static readonly HashSet<string> MachineReserved = new() { "current_state", "previous_state", "state_entry_time", "current_phase", "enabled", "tick", "pending" };

	//The names the model's own generated code holds, which no enum, typedef or struct of the model's may take.
	private static readonly HashSet<string> ModelReserved = new() { "to_str", "NODE_COUNT", "NODE_NAMES", "SERVICES", "RoundTrip", "Service", "Calc", "Message", "Command" };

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
		public IEnumerable<ShareDecl> ShareTx => Dispatch.Where(i => i.ShareTx != null).SelectMany(i => i.ShareTx);

		//The shares its dispatch takes, in its order.
		public IEnumerable<ShareDecl> ShareRx => Dispatch.Select(i => i.ShareRx).Where(i => i != null);

		//Where a step's telemetry or share entry runs in the dispatch.
		public int Order(object entry) => Dispatch.FindIndex(i => ReferenceEquals(i.Telemetry, entry) || ReferenceEquals(i.ShareRx, entry) || (i.ShareTx != null && i.ShareTx.Any(j => ReferenceEquals(j, entry))));

		//A manifest entry's services, each the service one of the node's frames, or its commands, goes on in place of its file's.
		public List<ServiceChoice> Services { get; } = new();

		public ConsoleDecl Console { get; init; }
	}

	private readonly Diagnostics _d;
	private readonly int _mtu;

	//What the files declare, as written.
	private readonly Declarations _declarations;
	private readonly Model _model;
	private readonly Evaluator _evaluator;
	private readonly Visibility _visibility;

	//The languages the model is written in, whose keywords no name the generated code spells may be.
	private readonly IReadOnlyList<ILanguage> _languages;

	//Each node's and task's file, by the definition it made.
	private readonly Dictionary<NodeDefinition, NodeDecl> _declared = new();

	//Every physical node and task, as if written out, in the manifest's order and then the tasks'.
	private readonly List<Written> _written = new();

	//The vehicle the manifest names, and the names it gives its physical nodes, in its order.
	private VehicleDecl _vehicle;
	private readonly List<string> _manifest = new();

	//Each calc instance's bind by local name, which its inputs are wired by once every field exists.
	private readonly Dictionary<CalcUse, Dictionary<string, BindDecl>> _binds = new();

	//Each machine's file by the node folder that owns it, none for one at the top, and its name.
	private readonly Dictionary<(string Owner, string Name), MachineDecl> _machines = new();

	//The enums of each machine a node lists, which every physical node of it shares.
	private readonly Dictionary<(NodeDefinition, string), (EnumType States, EnumType Commands, EnumType Phases)> _machineEnums = new();

	//Each machine on a physical node or task, with the file it came from.
	private readonly List<(MachineDecl Declared, Machine Machine)> _running = new();

	//The copies and receipts made for each node by name, which each pass over the messages reuses.
	private readonly Dictionary<(Node, string), Field> _derived = new();

	private Analyzer(Declarations declarations, string ns, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		_d = diagnostics;
		_mtu = mtu;
		_declarations = declarations;
		_languages = languages;
		_model = new Model { Namespace = ns };
		_visibility = new Visibility(declarations.Imports);
		_evaluator = new Evaluator(diagnostics, _visibility);
	}

	//Resolves and checks a whole vehicle; the result is only fit to generate from when the diagnostics hold no errors.
	public static Model Vehicle(Declarations declarations, string ns, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Analyzer a = new(declarations, ns, mtu, languages, diagnostics);

		//What the files declare and every physical node, which a node's enums need to be declared in.
		a.Services();
		a.Constants();
		a.Definitions();
		a.Nodes();
		a.Tasks();
		a.Enums();
		a.Types();
		a.MachineEnums();

		//Each definition from its file, typed now that every type exists.
		a.Machines();
		a.MessageDefinitions();
		a.CommandBlocks();
		a.Calcs();

		//Each physical node's fields: its calc instances' outputs, its commands, its machines' and its cycle figures.
		a.CalcUses();
		a.Commands();
		a.MachineFields();
		a.CycleFields();
		a.Gates();

		//What travels, now that every sender's fields exist: each message to its receivers, their copies and receipts, and each console.
		a.Messages();
		a.ServiceChoices();
		a.Consoles();

		//What reads fields, now that every field exists, a receiver's copies among them.
		a.MachineLogic();
		a.CalcInputs();
		a.Flags();

		//The whole model's checks, each node's listens and handlers, and the views everything generated reaches its fields through.
		a.Names();
		a.DistinctFrames();
		a.Listens();
		a.SharedServices();
		a.Handlers();
		if (!diagnostics.Failed)
			a.Views();
		return a._model;
	}

	//Resolves the files a render reads: a telemetry, share, commands block or calc, or each one a node names, and the services, constants and types their imports declare, with no manifest in view.
	public static Model Standalone(Declarations declarations, string ns, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Analyzer a = new(declarations, ns, mtu, languages, diagnostics);
		a.Services();
		a.Constants();
		a.Definitions();
		a.Enums();
		a.Types();
		a.MachineEnums();
		a.MessageDefinitions();
		a.CommandBlocks();
		a.Calcs();
		return a._model;
	}

	//--- What the stages share ---

	//The service a frame or commands block goes on, by name, refusing one the model lacks or the naming file does not import.
	private Service FindService(string name, Location location, string what)
	{
		if (name == null)
		{
			_d.Error(location, $"{what} names no service; give it one{ServiceList()}");
			return null;
		}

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

	//The field a path names, or the field holding the struct member it names, with the member's path below the field and its type; null when it names neither.
	private static Field Reach(Node node, string path, out string member, out DataType type)
	{
		member = null;
		type = null;
		Field field = node.Find(path);
		if (field != null)
		{
			type = field.Type;
			return field;
		}

		string[] parts = path.Split('.');
		for (int k = parts.Length - 1; k > 0; k--)
		{
			field = node.Find(string.Join('.', parts[..k]));
			if (field == null)
				continue;

			DataType at = field.Type;
			foreach (string part in parts[k..])
			{
				StructMember inner = at.IsArray ? null : at.Struct?.Members.FirstOrDefault(i => i.Name == part);
				if (inner == null)
					return null;
				at = inner.Type;
			}
			member = string.Join('.', parts[k..]);
			type = at;
			return field;
		}
		return null;
	}

	//The nearest field of a node to a name that is none, as an error's last words.
	private static string Suggest(string name, Node node) => Spelling.Suggest(name, node.Fields.Select(i => i.Name));

	//Checks a field or command name, whose first part may not be rx, cycle, a physical node's name or a machine's; a node's name may begin one, since the node's namespace and the field never meet.
	private bool CheckTopLevel(Node node, string name, Location location, string what)
	{
		if (!CheckPath(name, location, $"{what} name"))
			return false;

		string first = name.Split('.')[0];
		if (first == "rx")
		{
			_d.Error(location, $"'rx' holds {node.Name}'s receive counts; name the {what} something else");
			return false;
		}
		if (first == Node.CycleGroup)
		{
			_d.Error(location, $"'{Node.CycleGroup}' holds a node's cycle figures; name the {what} something else");
			return false;
		}
		if (_model.Find(first) != null)
		{
			_d.Error(location, $"{what} '{name}' starts with node '{first}', under whose name {node.Name} keeps what that node sends");
			return false;
		}
		if (node.Machines.Any(i => i.Name == first))
		{
			_d.Error(location, $"{what} '{name}' starts with machine '{first}', under whose name the machine keeps its fields");
			return false;
		}
		return true;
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

	//Checks each part of a dotted name can be an identifier the generated code spells.
	private bool CheckPath(string name, Location location, string what)
	{
		foreach (string segment in name.Split('.'))
		{
			if (!CheckIdentifier(segment, location, what))
				return false;
		}
		return true;
	}

	//Checks a name is spelled as an identifier is, for a name no generated code uses, as a trigger's.
	private bool CheckName(string name, Location location, string what)
	{
		if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || !name.All(i => char.IsAsciiLetterOrDigit(i) || i == '_'))
		{
			_d.Error(location, $"{what} '{name}' is not an identifier: a letter, then letters, digits and underscores");
			return false;
		}
		return true;
	}

	//Checks a name can be an identifier the generated code uses as written, in every language the model is written in.
	private bool CheckIdentifier(string name, Location location, string what)
	{
		if (!CheckName(name, location, what))
			return false;
		ILanguage reserving = _languages.FirstOrDefault(i => i.Keywords.Contains(name));
		if (reserving != null)
		{
			_d.Error(location, $"{what} '{name}' is a {reserving.Called} keyword");
			return false;
		}
		if (name.EndsWith("_t"))
		{
			_d.Error(location, $"{what} '{name}' ends in _t, which the generated code keeps for its struct names");
			return false;
		}
		return true;
	}
}
