using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ctrlgen;

//Reads model files into declarations, one statement per line, the statement's first word saying what it is.
public sealed class Parser
{
	//Thrown to abandon the rest of a line once its error is reported.
	private sealed class LineException : Exception
	{
	}

	//Walks one line's tokens, reporting what it expected when the line runs out or disagrees.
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

		public bool PeekIs(string text) => !AtEnd && _tokens[_at].Is(text);

		public Token Next(string expected)
		{
			if (AtEnd)
				Fail($"expected {expected} at the end of the line");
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
			if (!PeekIs(text))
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

		//on <Service>, which ends a message's, telemetry's or commands' line, or null when the line has none.
		public string Service()
		{
			if (!Accept("on"))
				return null;
			return Word("the service it goes on");
		}

		//An IPv4 address and port, 239.255.47.1:47200.
		public (byte[] Address, int Port) Endpoint()
		{
			Token address = Next("an address such as 239.255.47.1");
			string[] octets = address.Text.Split('.');
			byte[] bytes = new byte[4];
			bool valid = address.Kind == TokenKind.Number && octets.Length == 4;
			for (int i = 0; valid && i < 4; i++)
				valid = byte.TryParse(octets[i], NumberStyles.None, CultureInfo.InvariantCulture, out bytes[i]);
			if (!valid)
				Fail($"expected an IPv4 address such as 239.255.47.1, found '{address.Text}'");

			Expect(":");
			int port = Integer("a port");
			if (port < 1 || port > 65535)
				Fail($"port {port} is not between 1 and 65535");
			return (bytes, port);
		}

		public int Rate()
		{
			Token token = Next("a rate such as 100Hz");
			string text = token.Text;
			int rate = 0;
			if (token.Kind != TokenKind.Number || !text.EndsWith("Hz") || !int.TryParse(text[..^2], NumberStyles.None, CultureInfo.InvariantCulture, out rate))
				Fail($"expected a rate such as 100Hz, found '{text}'");
			return rate;
		}

		public void End()
		{
			if (!AtEnd)
				Fail($"unexpected '{_tokens[_at].Text}'");
		}

		public void Fail(string message)
		{
			_diagnostics.Error(Location, message);
			throw new LineException();
		}
	}

	private static readonly HashSet<string> Ops = new() { "==", "!=", "<", "<=", ">", ">=" };

	private readonly Diagnostics _diagnostics;
	private string _file;
	private StructSyntax _struct;
	private int _definitions;
	private VehicleSyntax _vehicle;
	private NodeSyntax _node;
	private CalcUseSyntax _use;
	private CalcSyntax _calc;
	private MessageSyntax _message;
	private CommandsSyntax _commands;
	private MachineSyntax _machine;
	private StateSyntax _state;

	public Parser(Diagnostics diagnostics)
	{
		_diagnostics = diagnostics;
	}

	public ModelSyntax Model { get; } = new();

	//Parses one file, each file starting outside any block.
	public void Parse(SourceFile file)
	{
		_file = file.Name;
		_definitions = 0;
		_vehicle = null;
		Enter();
		string[] lines = file.Text.Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			Location location = new(file.Name, i + 1);
			List<Token> tokens = Lexer.Tokenize(lines[i].TrimEnd('\r'), location, _diagnostics);
			if (tokens == null || tokens.Count == 0)
				continue;

			try
			{
				Statement(new Cursor(tokens, location, _diagnostics));
			}
			catch (LineException)
			{
			}
		}
	}

	private void Enter(NodeSyntax node = null, CalcSyntax calc = null, CommandsSyntax commands = null, MachineSyntax machine = null, StructSyntax @struct = null)
	{
		_struct = @struct;
		_node = node;
		_use = null;
		_calc = calc;
		_message = null;
		_commands = commands;
		_machine = machine;
		_state = null;
	}

	private void Statement(Cursor c)
	{
		switch (c.Peek().Text)
		{
			case "node":
				NodeStatement(c);
				return;
			case "vehicle":
				VehicleStatement(c);
				return;
			case "enum" when _node == null:
				EnumDefinition(c);
				return;
			case "const" when _node == null:
				ConstantStatement(c);
				return;
			case "type" when _node == null:
				AliasStatement(c);
				return;
			case "struct" when _node == null:
				StructStatement(c);
				return;
			case "calc":
				if (_node != null)
					CalcUse(c);
				else
					CalcDefinition(c);
				return;
			case "telemetry":
			case "share":
				if (_node != null)
					Reference(c);
				else
					Definition(c, c.Peek().Is("telemetry"));
				return;
			case "commands":
				if (_node != null)
					Reference(c);
				else
					CommandsStatement(c);
				return;
			case "machine":
				if (_node != null)
					Reference(c);
				else
					MachineStatement(c);
				return;
			case "service":
				ServiceStatement(c);
				return;
			case "console":
				ConsoleStatement(c);
				return;
		}

		if (_node != null)
			NodeLine(c);
		else if (_calc != null)
			CalcLine(c);
		else if (_message != null)
			DeviceLine(c);
		else if (_commands != null)
			_commands.Commands.Add(Field(c));
		else if (_machine != null)
			MachineLine(c);
		else if (_struct != null)
			_struct.Members.Add(Field(c));
		else
			c.Fail($"'{c.Peek().Text}' is not a statement here; a line starts with service, enum, const or type, or a block with vehicle, node, struct, calc, telemetry, share, commands or machine");
	}

	//service <Name> <address>:<port> [max <bytes>] [sink], a line of its own outside any block.
	private void ServiceStatement(Cursor c)
	{
		c.Next("service");
		string name = c.Word("the service's name");
		(byte[] address, int port) = c.Endpoint();
		int max = 0;
		if (c.Accept("max"))
		{
			max = c.Integer("the most bytes a frame on it may have");
			if (max < Frame.HeaderSize || max > 65507)
				c.Fail($"a frame of {max} bytes at most: a service's frames hold the {Frame.HeaderSize}-byte header and fit a datagram's 65507");
		}
		bool sink = c.Accept("sink");
		c.End();
		Model.Services.Add(new ServiceSyntax(name, address, port, max, sink, c.Location));
		Enter();
	}

	//console [on <Service>] in a node's file: the node's console text goes to the ground in console frames.
	private void ConsoleStatement(Cursor c)
	{
		if (_node == null || _node.Manifest)
			c.Fail("a console goes in its node's file, which every physical node of it shares");
		c.Next("console");
		string service = c.Service();
		c.End();
		if (_node.Console != null)
			c.Fail($"{_node.Name} lists its console twice, first at {_node.Console.Location}");
		_node.Console = new ConsoleSyntax(service, c.Location);
		_use = null;
	}

	//vehicle <Name>, alone in its own file: the manifest whose node lines list the vehicle's physical nodes.
	private void VehicleStatement(Cursor c)
	{
		if (!_file.EndsWith(".manifest"))
			c.Fail("a vehicle goes in a .manifest file of its own");
		if (_definitions++ > 0)
			c.Fail("a .manifest file holds one vehicle");

		c.Next("vehicle");
		VehicleSyntax vehicle = new(c.Word("the vehicle's name"), c.Location);
		c.End();
		Model.Vehicles.Add(vehicle);
		Enter();
		_vehicle = vehicle;
	}

	//node <Name> <rate>Hz: a node's definition, which the vehicle's manifest lists physical nodes of; in a manifest, node <Name> [<count>].
	private void NodeStatement(Cursor c)
	{
		if (_vehicle != null)
		{
			ManifestNode(c);
			return;
		}

		c.Next("node");
		string name = c.Word("the node's name");
		if (c.Peek()?.Kind == TokenKind.Word)
			c.Fail($"'{c.Peek().Text}': a node file defines a node; only the vehicle's manifest lists physical nodes, as node {name}");
		int rate = c.Rate();
		c.End();
		NodeSyntax node = new() { Name = name, Rate = rate, Location = c.Location };
		Model.Definitions.Add(node);
		Enter(node: node);
	}

	//node <Name> [<count>] in a manifest: that many physical nodes of the node, named as motor1, motor2 by the node and their place among its.
	private void ManifestNode(Cursor c)
	{
		c.Next("node");
		string definition = c.Word("the node the physical nodes are");
		if (c.Peek()?.Kind == TokenKind.Word)
			c.Fail($"'{c.Peek().Text}': a manifest names no physical node; ctrlgen names each by its node and its place among that node's, as {definition.ToLowerInvariant()}1");
		int count = c.AtEnd ? 1 : c.Integer("how many physical nodes of it");
		if (count < 1)
			c.Fail($"{count} nodes of {definition}: a manifest's line stands for one physical node at least");
		c.End();

		NodeSyntax node = new() { Definition = definition, Count = count, Manifest = true, Location = c.Location };
		Model.Nodes.Add(node);
		Enter(node: node);
	}

	//enum <Name> { <Member> ... }, a line of the calc instance above it, or, right under a manifest's node line, a line overriding its node's.
	private void NodeLine(Cursor c)
	{
		if (!c.PeekIs("enum"))
		{
			if (_use != null)
				_use.Bindings.Add(Binding(c));
			else if (_node.Manifest)
				Override(c);
			else
				c.Fail($"'{c.Peek().Text}' is not a node statement; a node lists enums, calcs, telemetry and shares, and its fields are its calcs' outputs");
			return;
		}

		if (_node.Manifest)
			c.Fail("an enum goes in its node's file, not the manifest");
		_use = null;
		_node.Enums.Add(Enum(c));
	}

	//enum <Name> { <Member> ... }, alone in its own file: an enum of the model's, which any node or calc names alone.
	private void EnumDefinition(Cursor c)
	{
		if (!_file.EndsWith(".enum"))
			c.Fail("an enum outside a node goes in a .enum file of its own");
		if (_definitions++ > 0)
			c.Fail("a .enum file holds one enum; give this one a file of its own");
		Model.Enums.Add(Enum(c));
		Enter();
	}

	//const <Name> = <expression>, in a .const file, which may hold any number: a constant any expression names alone.
	private void ConstantStatement(Cursor c)
	{
		if (!_file.EndsWith(".const"))
			c.Fail("a constant goes in a .const file");
		c.Next("const");
		string name = c.Word("the constant's name");
		c.Expect("=");
		ExprSyntax value = Expression(c);
		c.End();
		Model.Constants.Add(new ConstantSyntax(name, value, c.Location));
		Enter();
	}

	//type <Name> = <type>, in a .type file, which may hold any number: another name for a type, which any node or calc names alone.
	private void AliasStatement(Cursor c)
	{
		if (!_file.EndsWith(".type"))
			c.Fail("a typedef goes in a .type file");
		c.Next("type");
		string name = c.Word("the type's name");
		c.Expect("=");
		TypeSyntax target = Type(c);
		c.End();
		Model.Aliases.Add(new AliasSyntax(name, target, c.Location));
		Enter();
	}

	//struct <Name>, alone in its own file, its members following one per line.
	private void StructStatement(Cursor c)
	{
		if (!_file.EndsWith(".struct"))
			c.Fail("a struct goes in a .struct file of its own");
		if (_definitions++ > 0)
			c.Fail("a .struct file holds one struct; give this one a file of its own");
		c.Next("struct");
		StructSyntax @struct = new() { Name = c.Word("the struct's name"), Location = c.Location };
		c.End();
		Model.Structs.Add(@struct);
		Enter(@struct: @struct);
	}

	private static EnumSyntax Enum(Cursor c)
	{
		c.Next("enum");
		string name = c.Word("the enum's name");
		c.Expect("{");
		List<string> members = new();
		while (!c.Accept("}"))
		{
			members.Add(c.Word("an enum member or '}'"));
			c.Accept(",");
		}
		c.End();
		return new EnumSyntax(name, members, c.Location);
	}

	//calc <Calc> [<Instance>] in a node's block: an instance of a calc, run in the order the file lists them, its lines following.
	private void CalcUse(Cursor c)
	{
		c.Next("calc");
		string calc = c.Word("the calc's name");
		string name = c.AtEnd ? null : c.Word("the instance's name");
		c.End();
		_use = new CalcUseSyntax { Calc = calc, Name = name, Location = c.Location };
		_node.Calcs.Add(_use);
	}

	//<Instance>.<local> = ..., one of the node's calc instances' lines, which replaces the node file's line for that local or adds to them.
	private void Override(Cursor c)
	{
		BindingSyntax binding = Binding(c);
		int dot = binding.Local.IndexOf('.');
		if (dot < 0)
			c.Fail($"'{binding.Local}' names no calc instance; a line under a manifest's node line overrides one of the node's calc lines, as <Instance>.<port> = <field>");
		_node.Overrides.Add(new OverrideSyntax(binding.Local[..dot], binding with { Local = binding.Local[(dot + 1)..] }));
	}

	//<local> = <field>[<index>, ...], wiring a port, or <local> = <value>, setting a param.
	private static BindingSyntax Binding(Cursor c)
	{
		string local = c.Word("a port's or param's name");
		c.Expect("=");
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
			value = Value(c);
		}
		c.End();
		return new BindingSyntax(local, path, indices, value, c.Location);
	}

	//calc <Name>, alone in its own file.
	private void CalcDefinition(Cursor c)
	{
		if (!_file.EndsWith(".calc"))
			c.Fail("a calc goes in a .calc file of its own");
		if (_definitions++ > 0)
			c.Fail("a .calc file holds one calc; give this one a file of its own");

		c.Next("calc");
		CalcSyntax calc = new() { Name = c.Word("the calc's name"), Location = c.Location };
		c.End();
		Model.Calcs.Add(calc);
		Enter(calc: calc);
	}

	//param, input, prev, output or state, then a field, or init alone.
	private void CalcLine(Cursor c)
	{
		string kind = c.Peek().Text;
		switch (kind)
		{
			case "param":
				c.Next(kind);
				_calc.Params.Add(Field(c));
				return;
			case "output":
				c.Next(kind);
				_calc.Outputs.Add(Field(c));
				return;
			case "state":
				c.Next(kind);
				_calc.State.Add(Field(c));
				return;
			case "init":
				c.Next(kind);
				c.End();
				if (_calc.Init)
					c.Fail($"calc '{_calc.Name}' says init twice");
				_calc.Init = true;
				return;
			case "input":
			case "prev":
			{
				c.Next(kind);
				TypeSyntax type = Type(c);
				string name = c.Word("the field's name");
				if (c.PeekIs("="))
					c.Fail($"'{name}' is read from the field another writer owns, so an {kind} line takes no default");
				c.End();
				_calc.Inputs.Add(new InputSyntax(type, name, kind == "prev", c.Location));
				return;
			}
		}

		c.Fail($"'{kind}' is not a calc statement; expected param, input, prev, output, state or init");
	}

	//telemetry, share, machine or commands <Name> in a node's block: a telemetry or share the node sends, a machine it runs or the commands it takes, each defined in a file of its own.
	private void Reference(Cursor c)
	{
		string kind = c.Next("a reference").Text;
		_use = null;
		string name = c.Word($"the {kind}'s name");
		c.End();
		if (_node.Manifest && kind is "machine" or "commands")
			c.Fail($"a node's {kind} goes in its node's file, which every physical node of it shares, not the manifest");

		List<ReferenceSyntax> list = kind switch { "telemetry" => _node.Telemetry, "share" => _node.Shares, "machine" => _node.Machines, _ => _node.Commands };
		list.Add(new ReferenceSyntax(name, c.Location));
	}

	//telemetry <Name> <period> [at <offset>] [on <Service>] [when <gate>], or share <Name> -> <receiver>[, <receiver>...] <period> [at <offset>] on <Service> [when <gate>], alone in its own file.
	private void Definition(Cursor c, bool telemetry)
	{
		string kind = telemetry ? "telemetry" : "share";
		string extension = telemetry ? ".telem" : ".share";
		if (!_file.EndsWith(extension))
			c.Fail($"a {kind} goes in a {extension} file of its own");
		if (_definitions++ > 0)
			c.Fail($"a {extension} file holds one {kind}; give this one a file of its own");

		c.Next(kind);
		string name = c.Word($"the {kind}'s name");
		List<string> receivers = new();
		if (!telemetry)
		{
			c.Expect("->");
			receivers.Add(c.Word("a receiving node"));
			while (c.Accept(","))
				receivers.Add(c.Word("a receiving node"));
		}
		ExprSyntax period = Expression(c);
		ExprSyntax offset = c.Accept("at") ? Expression(c) : null;
		string service = c.Service();
		string gate = c.Accept("when") ? c.Word("the bool field it goes while") : null;
		c.End();

		MessageSyntax message = new() { Name = name, Receivers = receivers, Period = period, Offset = offset, Service = service, Gate = gate, Telemetry = telemetry, Location = c.Location };
		Model.Messages.Add(message);
		Enter();
		_message = message;
	}

	//<type> <Name>, a device the telemetry or share carries: its type, then the sender's field it is, named in full.
	private void DeviceLine(Cursor c)
	{
		if (c.PeekIs("*"))
			c.Fail("'*': a telemetry or share names each field it carries, so write the fields out");
		foreach (Token token in new[] { c.Peek(), c.PeekAt(1) })
		{
			if (token?.Kind == TokenKind.Word && token.Text.Contains('*'))
				c.Fail($"'{token.Text}': a telemetry or share names each field it carries, so write the fields out");
		}
		if (c.PeekAt(1) == null)
			c.Fail($"'{c.Peek().Text}' has no type; a telemetry or share gives each device its type and name, as f32 {c.Peek().Text}, so the file stands alone");

		TypeSyntax type = Type(c);
		string name = c.Word("the device's name");
		if (c.PeekIs("="))
			c.Fail($"'{name}' is its sender's field, so a telemetry or share line takes no default");
		c.End();
		_message.Devices.Add(new DeviceSyntax(type, name, c.Location));
	}

	//commands <Name> on <Service>, alone in its own file: the commands each node listing them takes.
	private void CommandsStatement(Cursor c)
	{
		if (!_file.EndsWith(".cmd"))
			c.Fail("a commands block goes in a .cmd file of its own");
		if (_definitions++ > 0)
			c.Fail("a .cmd file holds one commands block; give this one a file of its own");

		c.Next("commands");
		CommandsSyntax commands = new() { Name = c.Word("the commands' name"), Service = c.Service(), Location = c.Location };
		c.End();
		Model.Commands.Add(commands);
		Enter(commands: commands);
	}

	//machine <Name> [after], alone in its own file: the machine each node listing it runs.
	private void MachineStatement(Cursor c)
	{
		if (!_file.EndsWith(".sm"))
			c.Fail("a machine goes in a .sm file of its own");
		if (_definitions++ > 0)
			c.Fail("a .sm file holds one machine; give this one a file of its own");

		c.Next("machine");
		string name = c.Word("the machine's name");
		if (c.Peek()?.Kind == TokenKind.Word && !c.PeekIs("after"))
			c.Fail($"'{c.Peek().Text}': a machine file defines a machine, and each node that runs it lists it, as machine {name} in its .node file");
		bool after = c.Accept("after");
		c.End();
		MachineSyntax machine = new() { Name = name, After = after, Location = c.Location };
		Model.Machines.Add(machine);
		Enter(machine: machine);
	}

	private void MachineLine(Cursor c)
	{
		switch (c.Peek().Text)
		{
			case "output":
				c.Next("output");
				_machine.Outputs.Add(Field(c));
				_state = null;
				return;
			case "trigger":
				Trigger(c);
				_state = null;
				return;
			case "state":
				State(c);
				return;
			case "phase":
				Phase(c);
				_state = null;
				return;
			case "trace":
				c.Next("trace");
				c.End();
				_machine.Trace = true;
				_state = null;
				return;
		}

		if (_state == null)
			c.Fail($"'{c.Peek().Text}' is not a machine statement; expected output, trigger, state, phase or trace");

		if (c.PeekIs("at"))
			Event(c);
		else
			Transition(c);
	}

	//trigger <name> -> <COMMAND> [when <field> <op> <value> [and ...]]
	private void Trigger(Cursor c)
	{
		c.Next("trigger");
		string name = c.Word("the trigger's name");
		c.Expect("->");
		string command = c.Word("the command it raises");
		List<ConditionSyntax> conditions = new();
		if (c.Accept("when"))
		{
			do
			{
				string field = c.Word("a field");
				Token op = c.Next("a comparison");
				if (!Ops.Contains(op.Text))
					c.Fail($"expected a comparison (== != < <= > >=), found '{op.Text}'");
				conditions.Add(new ConditionSyntax(field, op.Text, Expression(c), c.Location));
			}
			while (c.Accept("and"));
		}
		c.End();
		_machine.Triggers.Add(new TriggerSyntax(name, command, conditions, c.Location));
	}

	//state <Name> [phase <Phase>]
	private void State(Cursor c)
	{
		c.Next("state");
		string name = c.Word("the state's name");
		string phase = c.Accept("phase") ? c.Word("the state's phase") : null;
		c.End();
		_state = new StateSyntax { Name = name, Phase = phase, Location = c.Location };
		_machine.States.Add(_state);
	}

	//phase <Name>: <block> ...
	private void Phase(Cursor c)
	{
		c.Next("phase");
		string name = c.Word("the phase's name");
		c.Expect(":");
		List<string> blocks = new();
		while (!c.AtEnd)
		{
			blocks.Add(c.Word("a block name"));
			c.Accept(",");
		}
		_machine.Phases.Add(new PhaseSyntax(name, blocks, c.Location));
	}

	//<COMMAND> -> <State>
	private void Transition(Cursor c)
	{
		string command = c.Word("a command");
		c.Expect("->");
		string target = c.Word("the state it moves to");
		c.End();
		_state.Transitions.Add(new TransitionSyntax(command, target, c.Location));
	}

	//at <tick> <output> = <value>, or at <tick> timeout <COMMAND>
	private void Event(Cursor c)
	{
		c.Next("at");
		ExprSyntax tick = Expression(c);
		if (c.Accept("timeout"))
		{
			string command = c.Word("the command the timeout raises");
			c.End();
			_state.Events.Add(new EventSyntax(tick, null, null, command, c.Location));
			return;
		}

		string output = c.Word("an output or timeout");
		c.Expect("=");
		ValueSyntax value = Value(c);
		c.End();
		_state.Events.Add(new EventSyntax(tick, output, value, null, c.Location));
	}

	//<type>[extents] <Name> [= <value>]
	private static FieldSyntax Field(Cursor c)
	{
		TypeSyntax type = Type(c);
		string name = c.Word("the field's name");
		ValueSyntax value = c.Accept("=") ? Value(c) : null;
		c.End();
		return new FieldSyntax(type, name, value, c.Location);
	}

	private static TypeSyntax Type(Cursor c)
	{
		string name = c.Word("a type");
		List<ExprSyntax> extents = new();
		if (c.Accept("["))
		{
			do
				extents.Add(Expression(c));
			while (c.Accept(","));
			c.Expect("]");
		}
		return new TypeSyntax(name, extents, c.Location);
	}

	//One expression, or a braced list of values, which may nest.
	private static ValueSyntax Value(Cursor c)
	{
		if (!c.Accept("{"))
			return new ValueSyntax(null, Expression(c), c.Location);

		List<ValueSyntax> items = new();
		while (!c.Accept("}"))
		{
			items.Add(Value(c));
			c.Accept(",");
		}
		return new ValueSyntax(items, null, c.Location);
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
}
