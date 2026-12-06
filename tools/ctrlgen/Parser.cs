using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Ctrlgen;

//Reads model files into declarations: each file one YAML mapping of named properties, whose name says what it holds, as Pyro_node.yaml, and each expression, type or field in it one scalar.
public sealed class Parser
{
	//Thrown to abandon the rest of an item once its error is reported.
	private sealed class SkipException : Exception
	{
	}

	//Walks one scalar's tokens, reporting what it expected when the scalar runs out or disagrees.
	private sealed class Cursor
	{
		private readonly List<Token> _tokens;
		private readonly Diagnostics _diagnostics;
		private int _at;

		public Cursor(List<Token> tokens, Location location, Diagnostics diagnostics)
		{
			_tokens = tokens;
			_diagnostics = diagnostics;
			Location = location;
		}

		public Location Location { get; }

		public bool AtEnd => _at >= _tokens.Count;

		public Token Peek() => AtEnd ? null : _tokens[_at];

		public Token PeekAt(int ahead) => _at + ahead < _tokens.Count ? _tokens[_at + ahead] : null;

		public Token Next(string expected)
		{
			if (AtEnd)
				Fail($"expected {expected} at the end");
			return _tokens[_at++];
		}

		public string Word(string expected)
		{
			Token token = Next(expected);
			if (token.Kind != TokenKind.Word)
				Fail($"expected {expected}, found '{token.Text}'");
			return token.Text;
		}

		public void Expect(string symbol)
		{
			Token token = Next($"'{symbol}'");
			if (!token.Is(symbol))
				Fail($"expected '{symbol}', found '{token.Text}'");
		}

		public bool Accept(string text)
		{
			if (AtEnd || !_tokens[_at].Is(text))
				return false;
			_at++;
			return true;
		}

		public int Integer(string expected)
		{
			Token token = Next(expected);
			int value = 0;
			if (token.Kind != TokenKind.Number || !int.TryParse(token.Text.Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value))
				Fail($"expected {expected}, found '{token.Text}'");
			return value;
		}

		public void End()
		{
			if (!AtEnd)
				Fail($"unexpected '{_tokens[_at].Text}'");
		}

		public void Fail(string message)
		{
			_diagnostics.Error(Location, message);
			throw new SkipException();
		}
	}

	private static readonly HashSet<string> Ops = new() { "==", "!=", "<", "<=", ">", ">=" };

	private static readonly Regex YamlPosition = new(@"^\(Line: \d+, Col: \d+, Idx: \d+\) - \(Line: \d+, Col: \d+, Idx: \d+\): ");

	private readonly Diagnostics _diagnostics;
	private string _file;

	//The file's name less its kind, Fc for Fc_node.yaml, which what it defines is named by.
	private string _stem;

	//The file's own mapping, whose properties take imports beside its kind's.
	private YamlNode _root;

	//The model files the file names, which a load reads next.
	private List<FileReference> _references;

	public Parser(Diagnostics diagnostics)
	{
		_diagnostics = diagnostics;
	}

	public ModelSyntax Model { get; } = new();

	//Parses one file, as the kind its name ends in says: one YAML document, a mapping of that kind's named properties, and returns the model files it names.
	public IReadOnlyList<FileReference> Parse(SourceFile file)
	{
		_file = file.Name;
		_references = new List<FileReference>();
		string name = Path.GetFileName(file.Name);
		string kind = Expander.KindOf(name);
		_stem = kind == null ? null : name[..^(kind.Length + 6)];
		YamlStream stream = new();
		try
		{
			stream.Load(new StringReader(file.Text));
		}
		catch (YamlException e)
		{
			_diagnostics.Error(new Location(_file, (int)e.Start.Line), $"not YAML: {YamlPosition.Replace(e.Message, "")}");
			return _references;
		}

		if (stream.Documents.Count == 0)
		{
			_diagnostics.Error(new Location(_file, 1), $"holds nothing; a {Expander.Describe(kind)} file holds one mapping of named properties");
			return _references;
		}
		if (stream.Documents.Count > 1)
			_diagnostics.Error(Locate(stream.Documents[1].RootNode), $"a {Expander.Describe(kind)} file holds one document; give the second a file of its own");

		YamlNode root = stream.Documents[0].RootNode;
		_root = root;
		Guard(() => Imports(root));
		Guard(() =>
		{
			switch (kind)
			{
				case "svc":
					Services(root);
					break;
				case "manifest":
					Manifest(root);
					break;
				case "const":
					Constants(root);
					break;
				case "type":
					Aliases(root);
					break;
				case "enum":
					Model.Enums.Add(Enum(root, "an enum", true));
					break;
				case "struct":
					Struct(root);
					break;
				case "node":
					Node(root);
					break;
				case "telem":
				case "share":
					Message(root, kind == "telem");
					break;
				case "cmd":
					Commands(root);
					break;
				case "sm":
					Machine(root);
					break;
				case "calc":
					Calc(root);
					break;
				default:
					throw new InvalidOperationException($"no reader for '{file.Name}'");
			}
		});
		return _references;
	}

	//imports: the files declaring what this one names, each by its name and kind, as Rocket_const, which every kind of file may list.
	private void Imports(YamlNode root)
	{
		if (root is not YamlMappingNode map)
			return;
		YamlNode key = map.Children.Keys.FirstOrDefault(i => (i as YamlScalarNode)?.Value == "imports");
		if (key == null)
			return;

		YamlNode list = map.Children[key];
		map.Children.Remove(key);
		foreach (YamlNode item in Items(list, "its imports"))
		{
			Guard(() =>
			{
				string import = Scalar(item, "a file to import, as Rocket_const");
				int at = import.LastIndexOf('_');
				string kind = at < 1 ? null : import[(at + 1)..];
				if (!Expander.Importable.Contains(kind))
					Fail(item, $"'{import}' is no file to import: an import is a {string.Join(", ", Expander.Importable[..^1].Select(Expander.Describe))} or {Expander.Describe(Expander.Importable[^1])} file, named by its name and kind, as Rocket_const or Fc_node");
				_references.Add(new FileReference(kind, import[..at], Locate(item), true, true));
			});
		}
	}

	//A model file this one names, which a load reads, the declaring ones even when this file is read only for what it declares.
	private void Refer(string kind, string name, Location location, bool declaring = false) => _references.Add(new FileReference(kind, name, location, false, declaring));

	//The name of what a file defines, which is its file's, so a file is found by the name it defines.
	private string Named(YamlNode node, string what)
	{
		string name = Scalar(node, what);
		if (_stem != null && name != _stem)
			_diagnostics.Error(Locate(node), $"'{name}' is not its file's name; {Path.GetFileName(_file)} defines {_stem}, since a file is found by the name it defines");
		return _stem ?? name;
	}

	//services: each a name, an IPv4 address and a port, and optionally the most bytes a frame on it may have and whether it is a sink.
	private void Services(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, "a services file", "services");
		foreach (YamlNode item in Items(Need(file, "services", root, "a services file"), "services"))
		{
			Guard(() =>
			{
				Dictionary<string, YamlNode> p = Properties(item, "a service", "name", "address", "port", "max", "sink");
				string name = Scalar(Need(p, "name", item, "a service"), "a service's name");
				byte[] address = Address(Need(p, "address", item, "a service"));
				YamlNode portNode = Need(p, "port", item, "a service");
				int port = Integer(portNode, "a port");
				if (port < 1 || port > 65535)
					Fail(portNode, $"port {port} is not between 1 and 65535");
				int max = 0;
				if (p.TryGetValue("max", out YamlNode maxNode))
				{
					max = Integer(maxNode, "the most bytes a frame on it may have");
					if (max < Frame.HeaderSize || max > 65507)
						Fail(maxNode, $"a frame of {max} bytes at most: a service's frames hold the {Frame.HeaderSize}-byte header and fit a datagram's 65507");
				}
				bool sink = p.TryGetValue("sink", out YamlNode sinkNode) && Flag(sinkNode, "sink");
				Model.Services.Add(new ServiceSyntax(name, address, port, max, sink, Locate(item)));
			});
		}
	}

	//vehicle: its name, and nodes: each a node and how many physical nodes of it, with overrides of its calc instances' bindings and any calcs, telemetry and shares of its own.
	private void Manifest(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, "a manifest", "vehicle", "nodes");
		YamlNode vehicleNode = Need(file, "vehicle", root, "a manifest");
		Model.Vehicles.Add(new VehicleSyntax(Scalar(vehicleNode, "the vehicle's name"), Locate(vehicleNode)));
		if (!file.TryGetValue("nodes", out YamlNode nodes))
			return;

		foreach (YamlNode item in Items(nodes, "a manifest's nodes"))
		{
			Guard(() =>
			{
				Dictionary<string, YamlNode> p = Properties(item, "a manifest's node", "node", "count", "overrides", "calcs", "telemetry", "share_tx", "share_rx");
				YamlNode definitionNode = Need(p, "node", item, "a manifest's node");
				string definition = Scalar(definitionNode, "the node the physical nodes are");
				Refer("node", definition, Locate(definitionNode));
				int count = 1;
				if (p.TryGetValue("count", out YamlNode countNode))
				{
					count = Integer(countNode, "how many physical nodes of it");
					if (count < 1)
						Fail(countNode, $"{count} nodes of {definition}: a manifest's node stands for one physical node at least");
				}

				NodeSyntax node = new() { Definition = definition, Count = count, Manifest = true, Location = Locate(item) };
				if (p.TryGetValue("overrides", out YamlNode overrides))
				{
					foreach ((string instance, YamlNode lines, _) in Entries(overrides, "a manifest's overrides, each a calc instance's"))
					{
						foreach ((string local, YamlNode value, Location location) in Entries(lines, $"the overrides of {instance}"))
							Guard(() => node.Overrides.Add(new OverrideSyntax(instance, Binding(local, value, location))));
					}
				}
				Lists(node, p);
				Model.Nodes.Add(node);
			});
		}
	}

	//constants: each a name and the expression it names.
	private void Constants(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, "a constants file", "constants");
		foreach ((string name, YamlNode value, Location location) in Entries(Need(file, "constants", root, "a constants file"), "constants"))
			Guard(() => Model.Constants.Add(new ConstantSyntax(name, Expression(value, $"constant '{name}'"), location)));
	}

	//types: each a name and the type it is another name for.
	private void Aliases(YamlNode root)
	{
		Dictionary<string, YamlNode> file = Properties(root, "a types file", "types");
		foreach ((string name, YamlNode value, Location location) in Entries(Need(file, "types", root, "a types file"), "types"))
			Guard(() => Model.Aliases.Add(new AliasSyntax(name, TypeOf(value), location)));
	}

	//name and members: an enum of the model's, in a file of its own, or of a node's in its enums.
	private EnumSyntax Enum(YamlNode node, string what, bool own = false)
	{
		Dictionary<string, YamlNode> p = Properties(node, what, "name", "members");
		YamlNode nameNode = Need(p, "name", node, what);
		string name = own ? Named(nameNode, "the enum's name") : Scalar(nameNode, "the enum's name");
		List<string> members = p.TryGetValue("members", out YamlNode list) ? Items(list, $"enum {name}'s members").Select(i => Scalar(i, "an enum member")).ToList() : new List<string>();
		return new EnumSyntax(name, members, Locate(node));
	}

	//name and members: a struct of the model's, each member a name, a type and an optional default.
	private void Struct(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, "a struct", "name", "members");
		StructSyntax @struct = new() { Name = Named(Need(p, "name", root, "a struct"), "the struct's name"), Location = Locate(root) };
		if (p.TryGetValue("members", out YamlNode members))
		{
			foreach (YamlNode item in Items(members, $"struct {@struct.Name}'s members"))
				Guard(() => @struct.Members.Add(Field(item, "a member")));
		}
		Model.Structs.Add(@struct);
	}

	//A node: its name and rate, its console, the commands it takes, the machines it runs, the telemetry and shares it sends and receives, its enums and its calc instances in the order it runs them.
	private void Node(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, "a node", "name", "rate", "console", "commands", "machines", "telemetry", "share_tx", "share_rx", "enums", "calcs");
		string name = Named(Need(p, "name", root, "a node"), "the node's name");
		NodeSyntax node = new() { Name = name, Rate = Rate(Need(p, "rate", root, "a node")), Location = Locate(root) };

		if (p.TryGetValue("console", out YamlNode console))
		{
			string text = Scalar(console, "a console, true or the service it goes on");
			if (text != "false")
				node.Console = new ConsoleSyntax(text == "true" ? null : text, Locate(console));
		}
		if (p.TryGetValue("commands", out YamlNode commands))
			node.Commands.Add(References(commands, "the commands block the node takes, one at most", "cmd", one: true).Single());
		if (p.TryGetValue("machines", out YamlNode machines))
			node.Machines.AddRange(References(machines, "the machines the node runs", "sm", true));
		if (p.TryGetValue("enums", out YamlNode enums))
		{
			foreach (YamlNode item in Items(enums, "a node's enums"))
				Guard(() => node.Enums.Add(Enum(item, "a node's enum")));
		}
		Lists(node, p);
		Model.Definitions.Add(node);
	}

	//The calcs, telemetry and shares a node or a manifest's node lists.
	private void Lists(NodeSyntax node, Dictionary<string, YamlNode> p)
	{
		if (p.TryGetValue("telemetry", out YamlNode telemetry))
			node.Telemetry.AddRange(References(telemetry, "the telemetry a node sends", "telem"));
		if (p.TryGetValue("share_tx", out YamlNode tx))
			node.ShareTx.AddRange(References(tx, "the shares a node sends", "share"));
		if (p.TryGetValue("share_rx", out YamlNode rx))
			node.ShareRx.AddRange(References(rx, "the shares a node receives", "share"));
		if (p.TryGetValue("calcs", out YamlNode calcs))
		{
			foreach (YamlNode item in Items(calcs, "a node's calcs"))
				Guard(() => node.Calcs.Add(CalcUse(item)));
		}
	}

	//calc, an optional name, and bind: each port wired to a field and each param set to a value.
	private CalcUseSyntax CalcUse(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, "a calc instance", "calc", "name", "bind");
		YamlNode calcNode = Need(p, "calc", item, "a calc instance");
		CalcUseSyntax use = new()
		{
			Calc = Scalar(calcNode, "the calc's name"),
			Name = p.TryGetValue("name", out YamlNode name) ? Scalar(name, "the instance's name") : null,
			Location = Locate(item)
		};
		Refer("calc", use.Calc, Locate(calcNode));
		if (p.TryGetValue("bind", out YamlNode bind))
		{
			foreach ((string local, YamlNode value, Location location) in Entries(bind, $"what {use.Name ?? use.Calc} binds"))
				Guard(() => use.Bindings.Add(Binding(local, value, location)));
		}
		return use;
	}

	//A telemetry or share, whose files are alike: its name, period and optional phase, the service it goes on, the gates it goes only while and the devices it carries, each a name and a type.
	private void Message(YamlNode root, bool telemetry)
	{
		string kind = telemetry ? "a telemetry" : "a share";
		Dictionary<string, YamlNode> p = Properties(root, kind, "name", "period", "phase", "service", "gates", "devices");
		MessageSyntax message = new()
		{
			Name = Named(Need(p, "name", root, kind), "its name"),
			Period = Expression(Need(p, "period", root, kind), "its period"),
			Phase = p.TryGetValue("phase", out YamlNode phase) ? Expression(phase, "its phase") : null,
			Service = Scalar(Need(p, "service", root, kind), "the service it goes on"),
			Telemetry = telemetry,
			Location = Locate(root)
		};
		if (p.TryGetValue("gates", out YamlNode gates))
			message.Gates.AddRange(Items(gates, "its gates").Select(i => Scalar(i, "a gate, a bool field of its sender")));
		if (p.TryGetValue("devices", out YamlNode devices))
		{
			foreach (YamlNode item in Items(devices, "its devices"))
				Guard(() => message.Devices.Add(Device(item)));
		}
		Model.Messages.Add(message);
	}

	//name and type: a device a telemetry or share carries, its sender's field named in full.
	private DeviceSyntax Device(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, "a device", "name", "type");
		YamlNode nameNode = Need(p, "name", item, "a device");
		string name = Scalar(nameNode, "the device's name");
		if (name.Contains('*'))
			Fail(nameNode, $"'{name}': a telemetry or share names each field it carries, so write the fields out");
		if (!p.TryGetValue("type", out YamlNode type))
			Fail(item, $"device '{name}' has no type; a telemetry or share gives each device its type and name, so the file stands alone");
		return new DeviceSyntax(TypeOf(type), name, Locate(item));
	}

	//A commands block: its name, the service the ground sends them on and each command, a name, a type and an optional default.
	private void Commands(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, "a commands block", "name", "service", "commands");
		CommandsSyntax commands = new()
		{
			Name = Named(Need(p, "name", root, "a commands block"), "its name"),
			Service = p.TryGetValue("service", out YamlNode service) ? Scalar(service, "the service they go on") : null,
			Location = Locate(root)
		};
		if (p.TryGetValue("commands", out YamlNode list))
		{
			foreach (YamlNode item in Items(list, "its commands"))
				Guard(() => commands.Commands.Add(Field(item, "a command")));
		}
		Model.Commands.Add(commands);
	}

	//A state machine: its name, whether it runs after the calcs and traces, its outputs, triggers, states and phases.
	private void Machine(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, "a machine", "name", "after", "trace", "outputs", "triggers", "states", "phases");
		MachineSyntax machine = new()
		{
			Name = Named(Need(p, "name", root, "a machine"), "its name"),
			After = p.TryGetValue("after", out YamlNode after) && Flag(after, "after"),
			Trace = p.TryGetValue("trace", out YamlNode trace) && Flag(trace, "trace"),
			Location = Locate(root)
		};

		if (p.TryGetValue("outputs", out YamlNode outputs))
		{
			foreach (YamlNode item in Items(outputs, "its outputs"))
				Guard(() => machine.Outputs.Add(Field(item, "an output")));
		}
		if (p.TryGetValue("triggers", out YamlNode triggers))
		{
			foreach (YamlNode item in Items(triggers, "its triggers"))
				Guard(() => machine.Triggers.Add(Trigger(item)));
		}
		if (p.TryGetValue("states", out YamlNode states))
		{
			foreach (YamlNode item in Items(states, "its states"))
				Guard(() => machine.States.Add(State(item)));
		}
		if (p.TryGetValue("phases", out YamlNode phases))
		{
			foreach ((string name, YamlNode blocks, Location location) in Entries(phases, "its phases, each with the blocks it enables"))
				Guard(() => machine.Phases.Add(new PhaseSyntax(name, Items(blocks, $"phase {name}'s blocks").Select(i => Scalar(i, "a block's name")).ToList(), location)));
		}
		Model.Machines.Add(machine);
	}

	//name, command and when: a trigger raising its command when all its conditions hold, each <field> <op> <value>.
	private TriggerSyntax Trigger(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, "a trigger", "name", "command", "when");
		string name = Scalar(Need(p, "name", item, "a trigger"), "the trigger's name");
		string command = Scalar(Need(p, "command", item, "a trigger"), "the command it raises");
		List<ConditionSyntax> conditions = new();
		if (p.TryGetValue("when", out YamlNode when))
		{
			foreach (YamlNode condition in Items(when, $"trigger {name}'s conditions"))
			{
				Cursor c = Tokens(condition, "a condition such as Cmd.Arm == true");
				string field = c.Word("a field");
				Token op = c.Next("a comparison");
				if (!Ops.Contains(op.Text))
					c.Fail($"expected a comparison (== != < <= > >=), found '{op.Text}'");
				ExprSyntax value = Expression(c);
				c.End();
				conditions.Add(new ConditionSyntax(field, op.Text, value, c.Location));
			}
		}
		return new TriggerSyntax(name, command, conditions, Locate(item));
	}

	//name, phase, transitions from each command to a state, and sequence: what it sets at each time after its entry, and when it times out.
	private StateSyntax State(YamlNode item)
	{
		Dictionary<string, YamlNode> p = Properties(item, "a state", "name", "phase", "transitions", "sequence");
		StateSyntax state = new()
		{
			Name = Scalar(Need(p, "name", item, "a state"), "the state's name"),
			Phase = p.TryGetValue("phase", out YamlNode phase) ? Scalar(phase, "the state's phase") : null,
			Location = Locate(item)
		};
		if (p.TryGetValue("transitions", out YamlNode transitions))
		{
			foreach ((string command, YamlNode target, Location location) in Entries(transitions, $"state {state.Name}'s transitions, each a command and the state it moves to"))
				Guard(() => state.Transitions.Add(new TransitionSyntax(command, Scalar(target, "the state it moves to"), location)));
		}
		if (p.TryGetValue("sequence", out YamlNode sequence))
		{
			foreach (YamlNode entry in Items(sequence, $"state {state.Name}'s sequence"))
				Guard(() => Sequence(state, entry));
		}
		return state;
	}

	//time, set and timeout: one entry of a state's sequence, the outputs it sets at a time after the state's entry, or the command it raises to end the state then.
	private void Sequence(StateSyntax state, YamlNode entry)
	{
		Dictionary<string, YamlNode> p = Properties(entry, "a sequence's entry", "time", "set", "timeout");
		ExprSyntax time = Expression(Need(p, "time", entry, "a sequence's entry"), "its time");
		if (!p.ContainsKey("set") && !p.ContainsKey("timeout"))
			Fail(entry, "a sequence's entry sets outputs at its time, or ends the state with a timeout");
		if (p.TryGetValue("set", out YamlNode set))
		{
			foreach ((string output, YamlNode value, Location location) in Entries(set, "the outputs it sets, each with its value"))
				Guard(() => state.Events.Add(new EventSyntax(time, output, Value(value), null, location)));
		}
		if (p.TryGetValue("timeout", out YamlNode timeout))
			state.Events.Add(new EventSyntax(time, null, null, Scalar(timeout, "the command the timeout raises"), Locate(timeout)));
	}

	//A calc: its name, whether it has an Init, and its params, inputs, outputs and state, each a name, a type and a default or, for an input, whether it reads last cycle's value.
	private void Calc(YamlNode root)
	{
		Dictionary<string, YamlNode> p = Properties(root, "a calc", "name", "init", "params", "inputs", "outputs", "state");
		CalcSyntax calc = new()
		{
			Name = Named(Need(p, "name", root, "a calc"), "the calc's name"),
			Init = p.TryGetValue("init", out YamlNode init) && Flag(init, "init"),
			Location = Locate(root)
		};
		void Fields(string key, List<FieldSyntax> list)
		{
			if (!p.TryGetValue(key, out YamlNode fields))
				return;
			foreach (YamlNode item in Items(fields, $"its {key}"))
				Guard(() => list.Add(Field(item, $"a calc's {key}")));
		}

		Fields("params", calc.Params);
		if (p.TryGetValue("inputs", out YamlNode inputs))
		{
			foreach (YamlNode item in Items(inputs, "its inputs"))
			{
				Guard(() =>
				{
					Dictionary<string, YamlNode> input = Properties(item, "an input", "name", "type", "prev", "default");
					string name = Scalar(Need(input, "name", item, "an input"), "the input's name");
					if (input.ContainsKey("default"))
						Fail(item, $"'{name}' is read from the field another writer owns, so an input takes no default");
					bool prev = input.TryGetValue("prev", out YamlNode prevNode) && Flag(prevNode, "prev");
					calc.Inputs.Add(new InputSyntax(TypeOf(Need(input, "type", item, "an input")), name, prev, Locate(item)));
				});
			}
		}
		Fields("outputs", calc.Outputs);
		Fields("state", calc.State);
		Model.Calcs.Add(calc);
	}

	//name, type and an optional default: a field a struct, calc, machine or commands block declares.
	private FieldSyntax Field(YamlNode item, string what)
	{
		Dictionary<string, YamlNode> p = Properties(item, what, "name", "type", "default");
		string name = Scalar(Need(p, "name", item, what), $"{what}'s name");
		TypeSyntax type = TypeOf(Need(p, "type", item, what));
		ValueSyntax value = p.TryGetValue("default", out YamlNode defaultNode) ? Value(defaultNode) : null;
		return new FieldSyntax(type, name, value, Locate(item));
	}

	//A port's or param's binding: a field, perhaps one element of it, to wire, or a value to set, which the calc's port or param decides.
	private BindingSyntax Binding(string local, YamlNode node, Location location)
	{
		if (node is YamlSequenceNode)
			return new BindingSyntax(local, null, new List<int>(), Value(node), location);

		Cursor c = Tokens(node, "a field or a value");
		string path = null;
		List<int> indices = new();
		ValueSyntax value;
		if (c.Peek()?.Kind == TokenKind.Word && (c.PeekAt(1) == null || c.PeekAt(1).Is("[")))
		{
			//A lone name is a field to wire or a constant or member to set, which the calc's port or param decides.
			path = c.Word("a field or a value");
			value = new ValueSyntax(null, new NameSyntax(path, c.Location), c.Location);
			if (c.Accept("["))
			{
				do
					indices.Add(c.Integer("an index"));
				while (c.Accept(","));
				c.Expect("]");
			}
		}
		else
		{
			value = new ValueSyntax(null, Expression(c), c.Location);
		}
		c.End();
		return new BindingSyntax(local, path, indices, value, location);
	}

	//<count>Hz, a node's rate.
	private int Rate(YamlNode node)
	{
		string text = Scalar(node, "a rate such as 100Hz");
		int rate = 0;
		if (!text.EndsWith("Hz") || !int.TryParse(text[..^2], NumberStyles.None, CultureInfo.InvariantCulture, out rate))
			Fail(node, $"expected a rate such as 100Hz, found '{text}'");
		return rate;
	}

	//An IPv4 address, 239.255.47.1.
	private byte[] Address(YamlNode node)
	{
		string text = Scalar(node, "an IPv4 address such as 239.255.47.1");
		string[] octets = text.Split('.');
		byte[] bytes = new byte[4];
		bool valid = octets.Length == 4;
		for (int i = 0; valid && i < 4; i++)
			valid = byte.TryParse(octets[i], NumberStyles.None, CultureInfo.InvariantCulture, out bytes[i]);
		if (!valid)
			Fail(node, $"expected an IPv4 address such as 239.255.47.1, found '{text}'");
		return bytes;
	}

	private int Integer(YamlNode node, string what)
	{
		string text = Scalar(node, what);
		if (!int.TryParse(text.Replace("_", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
			Fail(node, $"expected {what}, found '{text}'");
		return value;
	}

	private bool Flag(YamlNode node, string what)
	{
		string text = Scalar(node, $"{what}, true or false");
		if (text != "true" && text != "false")
			Fail(node, $"{what} is true or false, not '{text}'");
		return text == "true";
	}

	//One value: an expression, or a sequence of values, which may nest, for an array's elements or a struct's members.
	private ValueSyntax Value(YamlNode node)
	{
		if (node is YamlSequenceNode sequence)
			return new ValueSyntax(sequence.Children.Select(Value).ToList(), null, Locate(node));
		return new ValueSyntax(null, Expression(node, "a value"), Locate(node));
	}

	private ExprSyntax Expression(YamlNode node, string what)
	{
		Cursor c = Tokens(node, what);
		ExprSyntax expr = Expression(c);
		c.End();
		return expr;
	}

	private TypeSyntax TypeOf(YamlNode node)
	{
		Cursor c = Tokens(node, "a type");
		string name = c.Word("a type");
		List<ExprSyntax> extents = new();
		if (c.Accept("["))
		{
			do
				extents.Add(Expression(c));
			while (c.Accept(","));
			c.Expect("]");
		}
		c.End();
		return new TypeSyntax(name, extents, c.Location);
	}

	//A scalar's tokens, which an expression, a type or a field path is made of.
	private Cursor Tokens(YamlNode node, string what)
	{
		string text = Scalar(node, what);
		Location location = Locate(node);
		List<Token> tokens = Lexer.Tokenize(text, location, _diagnostics);
		if (tokens == null)
			throw new SkipException();
		if (tokens.Count == 0)
			Fail(node, $"expected {what}");
		return new Cursor(tokens, location, _diagnostics);
	}

	//Terms joined by + and -, each of factors joined by *, / and %, each a number, a name, a negated factor or a parenthesized expression.
	private static ExprSyntax Expression(Cursor c, int floor = 0)
	{
		ExprSyntax left = Factor(c);
		while (true)
		{
			Token op = c.Peek();
			int precedence = op == null || op.Kind != TokenKind.Symbol ? 0 : op.Text switch { "*" or "/" or "%" => 2, "+" or "-" => 1, _ => 0 };
			if (precedence <= floor)
				return left;
			c.Next("an operator");
			left = new BinarySyntax(op.Text, left, Expression(c, precedence), c.Location);
		}
	}

	private static ExprSyntax Factor(Cursor c)
	{
		if (c.Accept("-"))
			return new UnarySyntax("-", Factor(c), c.Location);
		if (c.Accept("("))
		{
			ExprSyntax inner = Expression(c);
			c.Expect(")");
			return inner;
		}

		Token token = c.Next("a value");
		if (token.Kind == TokenKind.Symbol)
			c.Fail($"expected a value, found '{token.Text}'");
		return token.Kind == TokenKind.Number ? new NumberSyntax(token.Text, c.Location) : new NameSyntax(token.Text, c.Location);
	}

	//A mapping's properties by key, refusing a key the mapping does not take.
	private Dictionary<string, YamlNode> Properties(YamlNode node, string what, params string[] keys)
	{
		string listed = string.Join(", ", node == _root ? keys.Append("imports") : keys);
		if (node is not YamlMappingNode map)
			Fail(node, $"{what} is a mapping of named properties: {listed}");

		Dictionary<string, YamlNode> properties = new();
		foreach ((YamlNode key, YamlNode value) in ((YamlMappingNode)node).Children)
		{
			string name = (key as YamlScalarNode)?.Value;
			if (name == null || !keys.Contains(name))
			{
				_diagnostics.Error(Locate(key), $"'{name ?? key.ToString()}' is not one of {what}'s properties: {listed}");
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
				yield return (name, value, Locate(key));
			else
				_diagnostics.Error(Locate(key), $"{what} are named by plain names");
		}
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

	//A list of the files of a kind a node names, or one when only one may be, each also a file a load reads.
	private List<ReferenceSyntax> References(YamlNode node, string what, string kind, bool declaring = false, bool one = false)
	{
		List<ReferenceSyntax> references = (one ? new[] { node } : Items(node, what)).Select(i => new ReferenceSyntax(Scalar(i, one ? what : "a name"), Locate(i))).ToList();
		foreach (ReferenceSyntax reference in references)
			Refer(kind, reference.Name, reference.Location, declaring);
		return references;
	}

	//One plain value.
	private string Scalar(YamlNode node, string what)
	{
		if (node is not YamlScalarNode { Value: { Length: > 0 } text })
			Fail(node, $"expected {what}");
		return ((YamlScalarNode)node).Value;
	}

	private Location Locate(YamlNode node) => new(_file, (int)node.Start.Line);

	private void Fail(YamlNode node, string message)
	{
		_diagnostics.Error(Locate(node), message);
		throw new SkipException();
	}

	//Runs a step, so an error in one item leaves the next to be read.
	private static void Guard(Action step)
	{
		try
		{
			step();
		}
		catch (SkipException)
		{
		}
	}
}
