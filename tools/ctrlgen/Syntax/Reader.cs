using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Ctrlgen;

//Reads model files into declarations: each file one YAML mapping of the properties its kind takes, and each expression, type or field in it one scalar.
public sealed class Reader
{
	//What reads each kind's mapping, by the kind.
	private static readonly Dictionary<FileKind, Action<Reader, YamlNode>> Readers = new()
	{
		[Kinds.Services] = (r, root) => r.Services(root),
		[Kinds.Manifest] = (r, root) => r.Manifest(root),
		[Kinds.Constants] = (r, root) => r.Constants(root),
		[Kinds.Types] = (r, root) => r.Typedefs(root),
		[Kinds.Enum] = (r, root) => r.Declarations.Enums.Add(r.Enum(root, "an enum", true)),
		[Kinds.Struct] = (r, root) => r.Struct(root),
		[Kinds.Node] = (r, root) => r.Node(root, false),
		[Kinds.Task] = (r, root) => r.Node(root, true),
		[Kinds.Telemetry] = (r, root) => r.Message(root, true),
		[Kinds.Share] = (r, root) => r.Message(root, false),
		[Kinds.Devices] = (r, root) => r.DeviceList(root),
		[Kinds.Commands] = (r, root) => r.Commands(root),
		[Kinds.Machine] = (r, root) => r.Machine(root),
		[Kinds.Calc] = (r, root) => r.Calc(root)
	};

	private readonly Diagnostics _diagnostics;
	private string _file;

	//The name the file defines, its own less its kind, fc for fc_node.yaml.
	private string _stem;

	//The file's own mapping, which takes imports beside its kind's properties.
	private YamlNode _root;

	//The model files the file names, which a load reads next.
	private List<FileRef> _names;

	public Reader(Diagnostics diagnostics)
	{
		_diagnostics = diagnostics;
	}

	//Everything the files read so far declare.
	public Declarations Declarations { get; } = new();

	//Reads one file as the kind its name ends in says, adding what it declares, and returns the model files it names.
	public IReadOnlyList<FileRef> Read(SourceFile file)
	{
		_file = file.Name;
		_names = new List<FileRef>();
		string name = Path.GetFileName(file.Name);
		FileKind kind = Kinds.Of(name) ?? throw new InvalidOperationException($"no reader for '{file.Name}'");
		_stem = Kinds.StemOf(name, kind);

		YamlStream stream = new();
		Parser yaml = new(new StringReader(file.Text));
		try
		{
			stream.Load(yaml);
		}
		catch (YamlException e)
		{
			_diagnostics.Error(new Location(_file, (int)e.Start.Line), $"not YAML: {WithoutSpan(e.Message)}");
			return _names;
		}
		catch (InvalidOperationException)
		{
			//YamlDotNet gives up on some text without saying where, as on a quote or a brace left open, so the last thing it read is the nearest line there is.
			_diagnostics.Error(new Location(_file, (int)(yaml.Current?.End.Line ?? 1)), "not YAML: it cannot be read past here; a quote, a bracket or a brace left open is the likely cause");
			return _names;
		}

		if (stream.Documents.Count == 0)
		{
			_diagnostics.Error(new Location(_file, 1), $"holds nothing; a {kind.Called} file holds one mapping of named properties");
			return _names;
		}
		if (stream.Documents.Count > 1)
			_diagnostics.Error(At(stream.Documents[1].RootNode), $"a {kind.Called} file holds one document; give the second a file of its own");

		_root = stream.Documents[0].RootNode;
		Each(() => Imports(_root));
		Each(() => Readers[kind](this, _root));
		return _names;
	}

	//A YamlDotNet message without the span it opens with, (Line: 1, Col: 2, Idx: 1) - (Line: 1, Col: 3, Idx: 2): , since an error gives the line itself.
	private static string WithoutSpan(string message)
	{
		int between = message.StartsWith("(Line: ") ? message.IndexOf(") - (Line: ") : -1;
		int end = between < 0 ? -1 : message.IndexOf("): ", between + 1);
		return end < 0 ? message : message[(end + 3)..];
	}

	//--- Each kind of file ---

	//imports: the files declaring what this one names, each by its name and kind, as rocket_const, which every kind of file may list.
	private void Imports(YamlNode root)
	{
		YamlNode list = Keyed(root, "imports");
		if (list == null)
			return;

		foreach (YamlNode item in Items(list, "its imports"))
		{
			Each(() =>
			{
				string import = Text(item, "a file to import, as Rocket_const");
				int at = import.LastIndexOf('_');
				FileKind kind = at < 1 ? null : Kinds.Find(import[(at + 1)..]);
				if (kind == null || !kind.Importable)
				{
					IReadOnlyList<FileKind> kinds = Kinds.Importable;
					Fail(item, $"'{import}' is no file to import: an import is a {string.Join(", ", kinds.SkipLast(1).Select(i => i.Called))} or {kinds[^1].Called} file, named by its name and kind, as rocket_const or fc_node");
				}
				_names.Add(new FileRef(kind, import[..at], At(item), true, true));
			});
		}
	}

	//services: each a name, an IPv4 address and a port, and optionally its frames' most bytes and its limit; or a name and shared: true, shared memory with no address or port.
	private void Services(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, Shapes.ServicesFile);
		foreach (YamlNode item in Items(Need(file, "services", root, "a services file"), "services"))
		{
			Each(() =>
			{
				Dictionary<string, YamlNode> p = Properties(item, Shapes.Service);
				string name = Text(Need(p, "name", item, "a service"), "a service's name");
				bool shared = p.TryGetValue("shared", out YamlNode sharedNode) && Flag(sharedNode, "shared");
				if (shared && (p.ContainsKey("address") || p.ContainsKey("port")))
					Fail(item, $"service '{name}' is shared memory, so it has no address or port");
				byte[] address = shared ? new byte[4] : Address(Need(p, "address", item, "a service"));
				YamlNode portNode = shared ? null : Need(p, "port", item, "a service");
				int port = shared ? 0 : Integer(portNode, "a port");
				if (!shared && (port < 1 || port > 65535))
					Fail(portNode, $"port {port} is not between 1 and 65535");
				int max = 0;
				if (p.TryGetValue("max", out YamlNode maxNode))
				{
					max = Integer(maxNode, "the most bytes a frame on it may have");
					if (max < Frame.HeaderSize || max > 65507)
						Fail(maxNode, $"a frame of {max} bytes at most: a service's frames hold the {Frame.HeaderSize}-byte header and fit a datagram's 65507");
				}
				long? limit = p.TryGetValue("limit", out YamlNode limitNode) ? Limit(limitNode, name) : null;
				Declarations.Services.Add(new ServiceDecl(name, address, port, max, At(item), shared, limit));
			});
		}
	}

	//vehicle: its name, and nodes: each a node and how many physical nodes of it, with overrides of its calc instances' binds, the services its frames go on, and calc instances, telemetry and shares of its own.
	private void Manifest(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, Shapes.Manifest);
		YamlNode vehicle = Need(file, "vehicle", root, "a manifest");
		Declarations.Vehicles.Add(new VehicleDecl(Text(vehicle, "the vehicle's name"), At(vehicle)));
		if (!file.TryGetValue("nodes", out YamlNode nodes))
			return;

		foreach (YamlNode item in Items(nodes, "a manifest's nodes"))
		{
			Each(() =>
			{
				Dictionary<string, YamlNode> p = Properties(item, Shapes.ManifestNode);
				YamlNode nodeNode = Need(p, "node", item, "a manifest's node");
				string node = Text(nodeNode, "the node the physical nodes are");
				Refer(Kinds.Node, node, At(nodeNode));
				int count = 1;
				if (p.TryGetValue("count", out YamlNode countNode))
				{
					count = Integer(countNode, "how many physical nodes of it");
					if (count < 1)
						Fail(countNode, $"{count} nodes of {node}: a manifest's node stands for one physical node at least");
				}

				EntryDecl entry = new() { Node = node, Count = count, Location = At(item) };
				if (p.TryGetValue("overrides", out YamlNode overrides))
				{
					foreach ((string instance, YamlNode lines, _) in Entries(overrides, "a manifest's overrides, each a calc instance's"))
					{
						foreach ((string local, YamlNode value, Location location) in Entries(lines, $"the overrides of {instance}"))
							Each(() => entry.Overrides.Add(new OverrideDecl(instance, Bind(local, value, location))));
					}
				}
				if (p.TryGetValue("services", out YamlNode services))
				{
					foreach ((string of, YamlNode service, Location location) in Entries(services, "a manifest's services, each a telemetry, share or commands block's"))
						Each(() => entry.Services.Add(new ServiceChoice(of, Text(service, $"the service {of} goes on"), location)));
				}
				Lists(entry, p, true);
				Declarations.Entries.Add(entry);
			});
		}
	}

	//constants: each a name and the expression it names.
	private void Constants(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, Shapes.ConstantsFile);
		foreach ((string name, YamlNode value, Location location) in Entries(Need(file, "constants", root, "a constants file"), "constants"))
			Each(() => Declarations.Constants.Add(new ConstantDecl(name, Expression(value, $"constant '{name}'"), location)));
	}

	//types: each a name and the type it is another name for.
	private void Typedefs(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, Shapes.TypesFile);
		foreach ((string name, YamlNode value, Location location) in Entries(Need(file, "types", root, "a types file"), "types"))
			Each(() => Declarations.Typedefs.Add(new TypedefDecl(name, TypeOf(value), location)));
	}

	//name and members: an enum of the model's, in a file of its own, which its file's name names, or one of a node's in its enums.
	private EnumDecl Enum(YamlNode node, string what, bool own = false)
	{
		Dictionary<string, YamlNode> p = Properties(node, Shapes.Enum, what);
		YamlNode nameNode = Need(p, "name", node, what);
		string name = own ? Named(nameNode, "the enum's name") : Text(nameNode, "the enum's name");
		List<string> members = p.TryGetValue("members", out YamlNode list) ? Items(list, $"enum {name}'s members").Select(i => Text(i, "an enum member")).ToList() : new List<string>();
		return new EnumDecl(name, members, At(node));
	}

	//name and members: a struct of the model's, each member a name, a type and an optional default.
	private void Struct(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, Shapes.Struct);
		string name = Named(Need(p, "name", root, "a struct"), "the struct's name");
		List<FieldDecl> members = new();
		if (p.TryGetValue("members", out YamlNode list))
		{
			foreach (YamlNode item in Items(list, $"struct {name}'s members"))
				Each(() => members.Add(Field(item, "a member")));
		}
		Declarations.Structs.Add(new StructDecl(name, members, At(root)));
	}

	//A node: its name and period, its console, the commands it takes, its tasks, its enums, and its dispatch, the telemetry and shares it sends and takes among its steps; a task takes its name, period, enums and dispatch.
	private void Node(YamlNode root, bool task)
	{
		string what = task ? "a task" : "a node";
		Dictionary<string, YamlNode> p = Properties(root, task ? Shapes.Task : Shapes.Node);
		string name = Named(Need(p, "name", root, what), $"the {what[2..]}'s name");
		NodeDecl node = new() { Name = name, Period = Expression(Need(p, "period", root, what), "its period"), Task = task, Location = At(root) };

		if (p.TryGetValue("console", out YamlNode console))
		{
			string text = Text(console, "a console, true or the service it goes on");
			if (text != "false")
				node.Console = new ConsoleDecl(text == "true" ? null : text, At(console));
		}
		if (p.TryGetValue("isolated", out YamlNode isolated))
			node.Isolated = Flag(isolated, "isolated");
		if (p.TryGetValue("commands", out YamlNode commands))
			node.Commands.AddRange(Names(Kinds.Commands, new[] { commands }, "the commands block the node takes, one at most"));
		if (p.TryGetValue("tasks", out YamlNode tasks))
			node.Tasks.AddRange(Names(Kinds.Task, Items(tasks, "the tasks a node runs beside it"), "a name"));
		if (p.TryGetValue("enums", out YamlNode enums))
		{
			foreach (YamlNode item in Items(enums, $"{what}'s enums"))
				Each(() => node.Enums.Add(Enum(item, $"{what}'s enum")));
		}
		Lists(node, p, false);
		Declarations.Nodes.Add(node);
	}

	//The dispatch a node, a task or a manifest's entry lists, its telemetry and shares among its steps; an entry's runs after its node's and runs no machine.
	private void Lists(ListsDecl lists, Dictionary<string, YamlNode> p, bool entry)
	{
		if (p.TryGetValue("dispatch", out YamlNode dispatch))
		{
			foreach (YamlNode item in Items(dispatch, "a node's dispatch"))
				Each(() => lists.Dispatch.Add(Step(item, entry)));
		}
	}

	//The names a node gives for files of a kind, each also a file a load reads, once every one of them has read.
	private List<NameRef> Names(FileKind kind, IEnumerable<YamlNode> nodes, string what)
	{
		List<NameRef> names = nodes.Select(i => new NameRef(Text(i, what), At(i))).ToList();
		foreach (NameRef name in names)
			Refer(kind, name.Name, name.Location);
		return names;
	}

	//A share step's entries, one per node on the other end: the one it comes from, or each one a share it sends goes to, and the share, which is also a file a load reads.
	private List<ShareDecl> Shares(YamlNode node, string way)
	{
		string key = way == "to" ? "share_tx" : "share_rx";
		if (node is YamlScalarNode scalar)
			Fail(node, $"'{scalar.Value}': a {key} step names the node it goes {way} and the share, as {key}: {{ node: pad1, share: {scalar.Value} }}");
		Dictionary<string, YamlNode> p = Properties(node, way == "to" ? Shapes.ShareTx : Shapes.Share);
		YamlNode peers = Need(p, "node", node, $"a {key} step");
		string share = Text(Need(p, "share", node, $"a {key} step"), "a share's name");
		Refer(Kinds.Share, share, At(node));
		if (peers is not YamlSequenceNode list)
			return new List<ShareDecl> { new(share, Text(peers, $"the node a share goes {way}"), At(peers)) };
		if (way != "to")
			Fail(peers, $"a share_rx step takes {share} from one node, so it names one; take it from another in a step of its own");
		if (list.Children.Count == 0)
			Fail(peers, $"a share_tx step sends {share} to a node at least, so it names one or a list of them");
		return list.Children.Select(i => new ShareDecl(share, Text(i, $"the node a share goes {way}"), At(i))).ToList();
	}

	//One step of a dispatch: machine, a machine the node runs by name; calc, a calc instance with an optional name and bind; telemetry, one the node sends by name; share_tx, a share it sends to the node or nodes on the other end; or share_rx, one it takes from the node on the other end.
	private StepDecl Step(YamlNode item, bool entry)
	{
		Dictionary<string, YamlNode> p = Properties(item, Shapes.Step);
		foreach (string kind in new[] { "telemetry", "share_tx", "share_rx" })
		{
			if (!p.TryGetValue(kind, out YamlNode value))
				continue;
			if (p.Count > 1)
				Fail(item, $"a dispatch's step does one thing, so a {kind} step names {kind} alone, not with {string.Join(" and ", p.Keys.Where(i => i != kind))}");
			if (kind == "share_tx")
				return new StepDecl(null, null, ShareTx: Shares(value, "to"));
			if (kind == "share_rx")
				return new StepDecl(null, null, ShareRx: Shares(value, "from")[0]);
			NameRef telemetry = new(Text(value, "the telemetry's name"), At(value));
			Refer(Kinds.Telemetry, telemetry.Name, telemetry.Location);
			return new StepDecl(null, null, Telemetry: telemetry);
		}
		if (!p.TryGetValue("machine", out YamlNode machineNode))
			return new StepDecl(Instance(item, p), null);
		if (entry)
			Fail(item, "a manifest's node adds calc instances to its node's dispatch; the machines a node runs are its file's");
		NameRef machine = new(Text(machineNode, "the machine's name"), At(machineNode));

		//A machine's outputs are its own, as a calc's are, so the node binds the inputs that read them, not the machine.
		if (p.TryGetValue("bind", out YamlNode bind))
			Fail(bind, $"machine {machine.Name}'s outputs are its own fields, {machine.Name}.<output>, so its step binds nothing; a calc reads one by binding an input to it");
		if (p.Count > 1)
			Fail(item, $"a dispatch's step does one thing, so a machine step names machine alone, not with {string.Join(" and ", p.Keys.Where(i => i != "machine"))}");
		Refer(Kinds.Machine, machine.Name, machine.Location, true);
		return new StepDecl(null, machine);
	}

	//calc, an optional name, and bind: each port wired to a field and each param set to a value.
	private InstanceDecl Instance(YamlNode item, Dictionary<string, YamlNode> p)
	{
		if (!p.TryGetValue("calc", out YamlNode calcNode))
			Fail(item, "a dispatch's step is machine: <Machine>, calc: <Calc> with the instance's name and bind, telemetry: <Telemetry>, share_tx: { node, share } or share_rx: { node, share }");
		string calc = Text(calcNode, "the calc's name");
		string name = p.TryGetValue("name", out YamlNode nameNode) ? Text(nameNode, "the instance's name") : null;
		Refer(Kinds.Calc, calc, At(calcNode));
		List<BindDecl> binds = new();
		if (p.TryGetValue("bind", out YamlNode bind))
		{
			foreach ((string local, YamlNode value, Location location) in Entries(bind, $"what {name ?? calc} binds"))
				Each(() => binds.Add(Bind(local, value, location)));
		}
		return new InstanceDecl(calc, name, binds, At(item));
	}

	//A port's or param's bind: a field, perhaps one element of it, to wire, or a value to set, as the calc decides; a sequence is a list input's fields or an array's or struct's value.
	private BindDecl Bind(string local, YamlNode node, Location location)
	{
		if (node is not YamlSequenceNode sequence)
			return Tokens(node, "a field or a value").Bind(local, location);

		List<BindDecl> items = sequence.Children.Select(i => Bind(local, i, At(i))).ToList();
		ValueRef values = items.Any(i => i.Value == null || i.Indices.Count > 0) ? null : new ValueRef(items.Select(i => i.Value).ToList(), null, At(node));
		return new BindDecl(local, null, new List<int>(), values, location, items);
	}

	//A telemetry or share, whose files are alike: its name, period and optional phase, the service it goes on, the gates it goes only while and the devices it carries.
	private void Message(YamlNode root, bool telemetry)
	{
		string what = telemetry ? "a telemetry" : "a share";
		Dictionary<string, YamlNode> p = Properties(root, Shapes.Message, what);
		string name = Named(Need(p, "name", root, what), "its name");
		Expr period = Expression(Need(p, "period", root, what), "its period");
		Expr phase = p.TryGetValue("phase", out YamlNode phaseNode) ? Expression(phaseNode, "its phase") : null;
		string service = p.TryGetValue("service", out YamlNode serviceNode) ? Text(serviceNode, "the service it goes on") : null;
		List<string> gates = p.TryGetValue("gates", out YamlNode gatesNode) ? Items(gatesNode, "its gates").Select(i => Text(i, "a gate, a bool field of its sender")).ToList() : new List<string>();
		List<DeviceDecl> devices = p.TryGetValue("devices", out YamlNode devicesNode) ? Devices(devicesNode) : new List<DeviceDecl>();
		Declarations.Messages.Add(new MessageDecl(name, telemetry, period, phase, service, gates, devices, At(root)));
	}

	//A device list: its name and devices, which go wherever a telemetry, share or list includes it.
	private void DeviceList(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, Shapes.DeviceList);
		string name = Named(Need(p, "name", root, "a device list"), "its name");
		Declarations.DeviceLists.Add(new DeviceListDecl(name, Devices(Need(p, "devices", root, "a device list")), At(root)));
	}

	//A frame's or list's devices, each a device or a list included in its place.
	private List<DeviceDecl> Devices(YamlNode node)
	{
		List<DeviceDecl> devices = new();
		foreach (YamlNode item in Items(node, "its devices"))
			Each(() => devices.Add(Device(item)));
		return devices;
	}

	//name and type: a device a telemetry or share carries, its sender's field named in full; or include, a device list whose devices go in its place.
	private DeviceDecl Device(YamlNode item)
	{
		if (Keyed(item, "include") != null)
		{
			YamlNode included = Need(Properties(item, Shapes.Include), "include", item, "an included device list");
			string list = Text(included, "the device list's name");
			Refer(Kinds.Devices, list, At(included), true);
			return new DeviceDecl(null, null, At(item), list);
		}

		Dictionary<string, YamlNode> p = Properties(item, Shapes.Device);
		YamlNode nameNode = Need(p, "name", item, "a device");
		string name = Text(nameNode, "the device's name");
		if (name.Contains('*'))
			Fail(nameNode, $"'{name}': a telemetry or share names each field it carries, so write the fields out");
		if (!p.TryGetValue("type", out YamlNode type))
			Fail(item, $"device '{name}' has no type; a telemetry or share gives each device its type and name, so the file stands alone");
		return new DeviceDecl(TypeOf(type), name, At(item));
	}

	//A commands block: its name, the service the operator sends them on and each command, a name, a type and an optional default.
	private void Commands(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, Shapes.Commands);
		string name = Named(Need(p, "name", root, "a commands block"), "its name");
		string service = p.TryGetValue("service", out YamlNode serviceNode) ? Text(serviceNode, "the service they go on") : null;
		Declarations.Commands.Add(new CommandsDecl(name, service, Fields(p, "commands", "its commands", "a command"), At(root)));
	}

	//A state machine: its name, whether it traces, its outputs, triggers, states and phases.
	private void Machine(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, Shapes.Machine);
		string name = Named(Need(p, "name", root, "a machine"), "its name");
		bool trace = p.TryGetValue("trace", out YamlNode traceNode) && Flag(traceNode, "trace");
		List<FieldDecl> outputs = Fields(p, "outputs", "its outputs", "an output");
		List<TriggerDecl> triggers = new();
		if (p.TryGetValue("triggers", out YamlNode triggersNode))
		{
			foreach (YamlNode item in Items(triggersNode, "its triggers"))
				Each(() => triggers.Add(Trigger(item)));
		}
		List<StateDecl> states = new();
		if (p.TryGetValue("states", out YamlNode statesNode))
		{
			foreach (YamlNode item in Items(statesNode, "its states"))
				Each(() => states.Add(State(item)));
		}
		List<PhaseDecl> phases = new();
		if (p.TryGetValue("phases", out YamlNode phasesNode))
		{
			foreach ((string phase, YamlNode blocks, Location location) in Entries(phasesNode, "its phases, each with the blocks it enables"))
				Each(() => phases.Add(new PhaseDecl(phase, Items(blocks, $"phase {phase}'s blocks").Select(i => Text(i, "a block's name")).ToList(), location)));
		}
		Declarations.Machines.Add(new MachineDecl(name, trace, outputs, triggers, states, phases, At(root)));
	}

	//name, command and when: a trigger raising its command when all its conditions hold, each <field> <op> <value>.
	private TriggerDecl Trigger(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, Shapes.Trigger);
		string name = Text(Need(p, "name", item, "a trigger"), "the trigger's name");
		string command = Text(Need(p, "command", item, "a trigger"), "the command it raises");
		List<ConditionDecl> conditions = p.TryGetValue("when", out YamlNode when)
			? Items(when, $"trigger {name}'s conditions").Select(i => Tokens(i, "a condition such as cmd.arm == true").Condition()).ToList()
			: new List<ConditionDecl>();
		return new TriggerDecl(name, command, conditions, At(item));
	}

	//name, phase, transitions from each command to a state, and sequence: what it sets at each time after its entry, and when it times out.
	private StateDecl State(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, Shapes.State);
		string name = Text(Need(p, "name", item, "a state"), "the state's name");
		string phase = p.TryGetValue("phase", out YamlNode phaseNode) ? Text(phaseNode, "the state's phase") : null;
		List<TransitionDecl> transitions = new();
		if (p.TryGetValue("transitions", out YamlNode transitionsNode))
		{
			foreach ((string command, YamlNode target, Location location) in Entries(transitionsNode, $"state {name}'s transitions, each a command and the state it moves to"))
				Each(() => transitions.Add(new TransitionDecl(command, Text(target, "the state it moves to"), location)));
		}
		List<EventDecl> events = new();
		if (p.TryGetValue("sequence", out YamlNode sequence))
		{
			foreach (YamlNode entry in Items(sequence, $"state {name}'s sequence"))
				Each(() => Sequence(events, entry));
		}
		return new StateDecl(name, phase, transitions, events, At(item));
	}

	//time, set and timeout: one entry of a state's sequence, the outputs it sets at a time after the state's entry, or the command it raises to end the state then.
	private void Sequence(List<EventDecl> events, YamlNode entry)
	{
		Dictionary<string, YamlNode> p = Properties(entry, Shapes.Entry);
		Expr time = Expression(Need(p, "time", entry, "a sequence's entry"), "its time");
		if (!p.ContainsKey("set") && !p.ContainsKey("timeout"))
			Fail(entry, "a sequence's entry sets outputs at its time, or ends the state with a timeout");
		if (p.TryGetValue("set", out YamlNode set))
		{
			foreach ((string output, YamlNode value, Location location) in Entries(set, "the outputs it sets, each with its value"))
				Each(() => events.Add(new EventDecl(time, output, Value(value), null, location)));
		}
		if (p.TryGetValue("timeout", out YamlNode timeout))
			events.Add(new EventDecl(time, null, null, Text(timeout, "the command the timeout raises"), At(timeout)));
	}

	//A calc: its name, and its params, inputs, outputs and state.
	private void Calc(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, Shapes.Calc);
		string name = Named(Need(p, "name", root, "a calc"), "the calc's name");
		List<FieldDecl> parameters = Fields(p, "params", "its params", "a calc's params");
		List<InputDecl> inputs = new();
		if (p.TryGetValue("inputs", out YamlNode inputsNode))
		{
			foreach (YamlNode item in Items(inputsNode, "its inputs"))
				Each(() => inputs.Add(Input(item)));
		}
		List<FieldDecl> outputs = Fields(p, "outputs", "its outputs", "a calc's outputs");
		List<FieldDecl> state = Fields(p, "state", "its state", "a calc's state");
		Declarations.Calcs.Add(new CalcDecl(name, parameters, inputs, outputs, state, At(root)));
	}

	//name, type and prev: a field a calc reads, which takes no default, since its writer gives it one.
	private InputDecl Input(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, Shapes.Input);
		string name = Text(Need(p, "name", item, "an input"), "the input's name");
		if (p.ContainsKey("default"))
			Fail(item, $"'{name}' is read from the field another writer owns, so an input takes no default");
		bool prev = p.TryGetValue("prev", out YamlNode prevNode) && Flag(prevNode, "prev");
		return new InputDecl(TypeOf(Need(p, "type", item, "an input")), name, prev, At(item));
	}

	//The fields a mapping lists under a key, none when it has no such key.
	private List<FieldDecl> Fields(Dictionary<string, YamlNode> p, string key, string list, string what)
	{
		List<FieldDecl> fields = new();
		if (p.TryGetValue(key, out YamlNode node))
		{
			foreach (YamlNode item in Items(node, list))
				Each(() => fields.Add(Field(item, what)));
		}
		return fields;
	}

	//name, type and an optional default: a field a struct, calc, machine or commands block declares.
	private FieldDecl Field(YamlNode item, string what)
	{
		Dictionary<string, YamlNode> p = Properties(item, Shapes.Field, what);
		string name = Text(Need(p, "name", item, what), $"{what}'s name");
		TypeRef type = TypeOf(Need(p, "type", item, what));
		ValueRef value = p.TryGetValue("default", out YamlNode defaultNode) ? Value(defaultNode) : null;
		return new FieldDecl(type, name, value, At(item));
	}

	//--- Scalars ---

	//The name of what a file defines, which is its file's, so a file is found by the name it defines.
	private string Named(YamlNode node, string what)
	{
		string name = Text(node, what);
		if (name != _stem)
			_diagnostics.Error(At(node), $"'{name}' is not its file's name; {Path.GetFileName(_file)} defines {_stem}, since a file is found by the name it defines");
		return _stem;
	}

	//An IPv4 address, 239.255.47.1.
	private byte[] Address(YamlNode node)
	{
		string text = Text(node, "an IPv4 address such as 239.255.47.1");
		string[] octets = text.Split('.');
		byte[] bytes = new byte[4];
		bool valid = octets.Length == 4;
		for (int i = 0; valid && i < 4; i++)
			valid = byte.TryParse(octets[i], NumberStyles.None, CultureInfo.InvariantCulture, out bytes[i]);
		if (!valid)
			Fail(node, $"expected an IPv4 address such as 239.255.47.1, found '{text}'");
		return bytes;
	}

	//A service's limit: show, 0, to report its link budget, or the bits per second it carries at most.
	private long Limit(YamlNode node, string service)
	{
		string text = Text(node, $"service {service}'s limit");
		if (text == "show")
			return 0;
		if (!long.TryParse(text.Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out long bits) || bits < 1)
			Fail(node, $"service '{service}' has limit '{text}': a limit is show, to report its link budget, or the bits per second it carries at most, as 10000000 for 10 Mbit/s");
		return bits;
	}

	private int Integer(YamlNode node, string what)
	{
		string text = Text(node, what);
		if (!int.TryParse(text.Replace("_", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
			Fail(node, $"expected {what}, found '{text}'");
		return value;
	}

	private bool Flag(YamlNode node, string what)
	{
		string text = Text(node, $"{what}, true or false");
		if (text != "true" && text != "false")
			Fail(node, $"{what} is true or false, not '{text}'");
		return text == "true";
	}

	//One value: an expression, or a sequence of values, which may nest, for an array's elements or a struct's members.
	private ValueRef Value(YamlNode node)
	{
		if (node is YamlSequenceNode sequence)
			return new ValueRef(sequence.Children.Select(Value).ToList(), null, At(node));
		return new ValueRef(null, Expression(node, "a value"), At(node));
	}

	private Expr Expression(YamlNode node, string what) => Tokens(node, what).Expression();

	private TypeRef TypeOf(YamlNode node) => Tokens(node, "a type").Type();

	//A scalar's tokens, which an expression, a type, a condition or a field's path is made of.
	private Scalar Tokens(YamlNode node, string what) => new(Text(node, what), At(node), _diagnostics, what);

	//One plain value, as written.
	private string Text(YamlNode node, string what)
	{
		if (node is not YamlScalarNode { Value: { Length: > 0 } text })
		{
			Fail(node, $"expected {what}");
			return null;
		}
		return text;
	}

	//--- Mappings and sequences ---

	//A mapping's properties by key, refusing any key its shape does not take; its errors call the mapping what, when given, else the shape's own name.
	private Dictionary<string, YamlNode> Properties(YamlNode node, Shape shape, string what = null)
	{
		what ??= shape.What;
		string[] keys = shape.Keys;
		string listed = string.Join(", ", node == _root ? keys.Append("imports") : keys);
		if (node is not YamlMappingNode map)
		{
			Fail(node, $"{what} is a mapping of named properties: {listed}");
			return null;
		}

		Dictionary<string, YamlNode> properties = new();
		foreach ((YamlNode key, YamlNode value) in map.Children)
		{
			string name = (key as YamlScalarNode)?.Value;
			if (node == _root && name == "imports")
				continue;
			if (name == null || !keys.Contains(name))
			{
				_diagnostics.Error(At(key), $"'{name ?? key.ToString()}' is not one of {what}'s properties: {listed}");
				continue;
			}
			properties[name] = value;
		}
		return properties;
	}

	//A property a mapping must have.
	private YamlNode Need(Dictionary<string, YamlNode> properties, string key, YamlNode owner, string what)
	{
		if (!properties.TryGetValue(key, out YamlNode value))
			Fail(owner, $"{what} needs '{key}'");
		return value;
	}

	//A mapping's entries, each a key, its value and where it is, in the order written.
	private IEnumerable<(string Key, YamlNode Value, Location Location)> Entries(YamlNode node, string what)
	{
		if (node is not YamlMappingNode map)
		{
			Fail(node, $"{what} is a mapping");
			yield break;
		}
		foreach ((YamlNode key, YamlNode value) in map.Children)
		{
			if (key is YamlScalarNode { Value: { Length: > 0 } name })
				yield return (name, value, At(key));
			else
				_diagnostics.Error(At(key), $"{what} are named by plain names");
		}
	}

	//The value a mapping gives a key, or null when the node is no mapping or has no such key.
	private static YamlNode Keyed(YamlNode node, string key)
	{
		if (node is not YamlMappingNode map)
			return null;
		YamlNode found = map.Children.Keys.FirstOrDefault(i => (i as YamlScalarNode)?.Value == key);
		return found == null ? null : map.Children[found];
	}

	//A sequence's items, or a lone scalar as one.
	private IEnumerable<YamlNode> Items(YamlNode node, string what)
	{
		if (node is YamlSequenceNode sequence)
			return sequence.Children;
		if (node is YamlScalarNode { Value: { Length: > 0 } })
			return new[] { node };
		if (node is YamlScalarNode)
			return Array.Empty<YamlNode>();
		Fail(node, $"{what} is a list");
		return null;
	}

	//A model file this one names, which a load reads, the declaring ones even when this file is read only for what it declares.
	private void Refer(FileKind kind, string name, Location location, bool declaring = false) => _names.Add(new FileRef(kind, name, location, false, declaring));

	private Location At(YamlNode node) => new(_file, (int)node.Start.Line);

	private void Fail(YamlNode node, string message)
	{
		_diagnostics.Error(At(node), message);
		throw new Abandoned();
	}

	//Reads one item, so an error in it leaves the next to be read.
	private static void Each(Action item)
	{
		try
		{
			item();
		}
		catch (Abandoned)
		{
		}
	}
}
