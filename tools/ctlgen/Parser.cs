using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ctlgen;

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
			if (token.Kind != TokenKind.Number || !int.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value))
				Fail($"expected {expected}, found '{token.Text}'");
			return value;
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
	private NodeSyntax _node;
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

	private void Enter(NodeSyntax node = null, MessageSyntax message = null, CommandsSyntax commands = null, MachineSyntax machine = null)
	{
		_node = node;
		_message = message;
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
			case "message":
				MessageStatement(c, false);
				return;
			case "telemetry":
				MessageStatement(c, true);
				return;
			case "commands":
				CommandsStatement(c);
				return;
			case "machine":
				MachineStatement(c);
				return;
		}

		if (_node != null)
			NodeLine(c);
		else if (_message != null)
			PatternLine(c);
		else if (_commands != null)
			_commands.Commands.Add(Field(c));
		else if (_machine != null)
			MachineLine(c);
		else
			c.Fail($"'{c.Peek().Text}' is not a statement here; a block starts with node, message, telemetry, commands or machine");
	}

	//node <name> <rate>Hz
	private void NodeStatement(Cursor c)
	{
		c.Next("node");
		NodeSyntax node = new() { Name = c.Word("the node's name"), Rate = c.Rate(), Location = c.Location };
		c.End();
		Model.Nodes.Add(node);
		Enter(node: node);
	}

	//enum <Name> { <Member> ... }, or a field.
	private void NodeLine(Cursor c)
	{
		if (!c.PeekIs("enum"))
		{
			_node.Fields.Add(Field(c));
			return;
		}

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
		_node.Enums.Add(new EnumSyntax(name, members, c.Location));
	}

	//message <Name> <sender> -> <receiver>[, <receiver>...] <rate>Hz, or telemetry <sender> <rate>Hz
	private void MessageStatement(Cursor c, bool telemetry)
	{
		c.Next("message");
		MessageSyntax message;
		if (telemetry)
		{
			message = new MessageSyntax { Name = "Telemetry", Sender = c.Word("the sending node"), Rate = c.Rate(), Telemetry = true, Location = c.Location };
		}
		else
		{
			string name = c.Word("the message's name");
			string sender = c.Word("the sending node");
			c.Expect("->");
			List<string> receivers = new() { c.Word("a receiving node") };
			while (c.Accept(","))
				receivers.Add(c.Word("a receiving node"));
			message = new MessageSyntax { Name = name, Sender = sender, Receivers = receivers, Rate = c.Rate(), Location = c.Location };
		}
		c.End();
		Model.Messages.Add(message);
		Enter(message: message);
	}

	private void PatternLine(Cursor c)
	{
		string pattern = c.Word("a field name or pattern");
		c.End();
		_message.Patterns.Add(new PatternSyntax(pattern, c.Location));
	}

	//commands <node>
	private void CommandsStatement(Cursor c)
	{
		c.Next("commands");
		CommandsSyntax commands = new() { Node = c.Word("the commanded node"), Location = c.Location };
		c.End();
		Model.Commands.Add(commands);
		Enter(commands: commands);
	}

	//machine <Name> <node> [after]
	private void MachineStatement(Cursor c)
	{
		c.Next("machine");
		string name = c.Word("the machine's name");
		string node = c.Word("the node it runs on");
		bool after = c.Accept("after");
		c.End();
		MachineSyntax machine = new() { Name = name, Node = node, After = after, Location = c.Location };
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
				Token value = c.Next("a value");
				if (value.Kind == TokenKind.Symbol)
					c.Fail($"expected a value, found '{value.Text}'");
				conditions.Add(new ConditionSyntax(field, op.Text, value.Text, c.Location));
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
		int tick = c.Integer("a tick count");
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
		List<int> extents = new();
		if (c.Accept("["))
		{
			do
				extents.Add(c.Integer("an array extent"));
			while (c.Accept(","));
			c.Expect("]");
		}
		return new TypeSyntax(name, extents, c.Location);
	}

	private static ValueSyntax Value(Cursor c)
	{
		if (!c.Accept("{"))
			return new ValueSyntax(new[] { Item(c) }, false, c.Location);

		List<string> items = new();
		while (!c.Accept("}"))
		{
			items.Add(Item(c));
			c.Accept(",");
		}
		return new ValueSyntax(items, true, c.Location);
	}

	private static string Item(Cursor c)
	{
		Token token = c.Next("a value");
		if (token.Kind == TokenKind.Symbol)
			c.Fail($"expected a value, found '{token.Text}'");
		return token.Text;
	}
}
