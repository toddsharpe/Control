using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//The headers of each physical node and of each task beside one: its fields, its specs, its frames, its machines, its views and calc instances, and the node or task the runtime runs.
internal sealed partial class Emitter
{
	private const string RxDoc = "Accepted when a message or command took it, Ignored when it was for another node, Rejected when nothing in the model sends it there.";

	//--- State.h: the node's fields, and a tag per field ---

	private Header State(Node node)
	{
		Scope ns = NodeUnit(node, "State");
		IncludeTypes(ns.Header, node.Fields.Select(i => i.Type));
		ns.Add(ns.Struct("State", $"The fields {node.Name}'s calcs write, each one's outputs and no other's.", type => type.Add(type.Record(node.Own.Select(AsSlot)))));
		ns.Add(ns.Struct("Inputs", $"The fields generated code writes for {node.Name}: commands, machines, what peers send and receive counts{(node.Host == null ? "; and its cycle figures, which the runtime writes" : "")}.", type => type.Add(type.Record(node.Inputs.Select(AsSlot)))));
		ns.Add(ns.Namespace("Field", "A tag per field, naming it and reaching it, for code generic over fields.", tags =>
		{
			foreach (Field field in node.Fields)
				tags.Add(tags.Struct(field.Flat, $"The {field.Name} field.", tag => FieldTag(tag, node, field)));
		}));
		return ns.Header;
	}

	//A field's tag: its type, its name, and what reaches it in a record of its node's, to write or only to read.
	private static void FieldTag(Scope tag, Node node, Field field)
	{
		string record = tag.Names.Of(node, field.InInputs ? "Inputs" : "State");
		tag.Add(tag.Alias("type", tag.Names.Type(field.Type)));
		tag.Add(tag.Constant("const char*", "NAME", Speller.Quote(field.Name)));
		foreach (string constant in new[] { "", "const " })
		{
			Param holder = Param.Of($"{constant}{record}&", field.InInputs ? "in" : "state", null);
			tag.Add(tag.Function($"{constant}type&", "Get", new[] { holder }, new[] { new Return(Access(field, holder, holder)) }, null, constant: true, oneLine: true));
		}
	}

	//A field as a slot of its record, at its default.
	private static Slot AsSlot(Field field) => new(field.Name, field.Type, field.Default);

	//--- Fields.h: a table of each record's fields, which only a simulation walks, so a node's own code never includes it ---

	private Header Fields(Node node)
	{
		Scope ns = NodeUnit(node, "Fields");
		ns.Header.Include(NodePath(node, "State"));
		ns.Add(FieldTable(ns, "STATE_FIELDS", "State", node.Own, "Every field of State, for code that walks them by name."));
		ns.Add(FieldTable(ns, "INPUT_FIELDS", "Inputs", node.Inputs, "Every field of Inputs, for code that walks them by name."));
		return ns.Header;
	}

	//A table describing a record's fields by name, type and place, a struct's a row per member.
	private static IEnumerable<Decl> FieldTable(Scope s, string name, string holder, IReadOnlyList<Field> fields, string doc)
	{
		Header h = s.Header;
		string offsets = h.Size;
		if (fields.Count == 0)
			return new[] { s.Constant(h.Array(h.FieldRow, 0), name, "{}", doc) };

		List<string> rows = new();
		foreach ((string path, DataType t) in fields.SelectMany(i => Rows(i.Name, i.Type)))
		{
			string code = h.TypeCode(t.Enum != null ? "Enum" : t.Primitive.ToString());
			string names = t.Enum != null ? $"Control::OrdinalName<{s.Names.Enum(t.Enum)}>" : "nullptr";
			rows.Add($"{{ {Speller.Quote(path)}, {code}, {t.Count}, offsetof({holder}, {path}), {names} }}");
		}
		Decl table = new RowsDecl($"{s.Constexpr} {h.Array(h.FieldRow, rows.Count)} {name}", rows, Doc.Of(doc), true);

		//A struct field holding fields beside its members derives from its struct, so the holder is no longer standard-layout and offsetof into it is conditionally supported: GCC and Clang support it, with no virtual base, and warn.
		bool derived = fields.Any(f => !f.Type.IsArray && f.Type.Struct != null && fields.Any(i => i.Name.StartsWith(f.Name + ".", StringComparison.Ordinal)));
		if (!derived)
			return new[] { table };
		return new[] { new RawDecl("#pragma GCC diagnostic push"), new RawDecl("#pragma GCC diagnostic ignored \"-Winvalid-offsetof\""), table, new RawDecl("#pragma GCC diagnostic pop") };
	}

	//A field as rows walking it by name see it: an array of primitives or enums one row, a struct a row per member, and an array of structs each slot's.
	private static IEnumerable<(string Name, DataType Type)> Rows(string name, DataType type)
	{
		if (type.Struct == null)
		{
			yield return (name, type);
			yield break;
		}

		for (int i = 0; i < type.Count; i++)
		{
			string slot = type.IsArray ? name + string.Concat(type.Unflatten(i).Select(j => $"[{j}]")) : name;
			foreach (StructMember member in type.Struct.Members)
			{
				foreach ((string Name, DataType Type) row in Rows($"{slot}.{member.Name}", member.Type))
					yield return row;
			}
		}
	}

	//--- Specs.h: the node's index, name and listens, and a spec per frame it sends, share it publishes and command it takes ---

	private Header Specs(Node node)
	{
		Scope ns = NodeUnit(node, "Specs");
		Header h = ns.Header;
		foreach (Message message in node.Sends.Concat(node.Publishes))
			h.Include(MessagePath(message.Name));
		if (node.Host != null)
		{
			ns.Add(LinkSpecs(ns, node));
			return h;
		}

		h.Include(ModelPath("Services"));
		if (node.CommandBlock != null)
			h.Include(CommandPath(node.CommandBlock));
		IEnumerable<string> letters = Enumerable.Range(0, Frame.NodeSize).Select(i => i < node.Name.Length ? $"'{node.Name[i]}'" : "0");
		string listens = node.Listens.Count == 0 ? "{}" : $"{{ {Speller.Braces(node.Listens.Select(ns.Names.Service))} }}";
		string sends = node.SendsOn.Count == 0 ? "{}" : $"{{ {Speller.Braces(node.SendsOn.Select(ns.Names.Service))} }}";
		ns.Add(ns.Constant(h.Size, "INDEX", node.Index.ToString(), $"{node.Name}'s place among the model's nodes, which a transport addresses it by."));
		ns.Add(ns.Constant(h.NodeName, "NODE_NAME", Speller.Braces(letters), $"{node.Name}'s name as every frame's header carries it."));
		ns.Add(ns.Constant(h.Array(h.Size, node.Listens.Count), "LISTENS", listens, $"The services carrying a frame for {node.Name}, which it listens on."));
		ns.Add(ns.Constant(h.Array(h.Size, node.SendsOn.Count), "SENDS", sends, $"The services {node.Name} puts a frame on, which it sends on."));

		foreach (Message message in node.Sends)
		{
			string to = message.Telemetry ? "whatever outside the model listens" : string.Join(" and ", message.Receivers.Select(i => i.Name));
			string doc = $"The {message.Name} frame {node.Name} sends to {to} on {message.Service.Name}, every {message.Period} ns{Schedule(message.Definition.Phase, message.Gates.Select(i => i.Path).ToList())}.";
			ns.Add(ns.Struct(message.Name, doc, spec =>
			{
				Sent(spec, message);
				spec.Add(spec.Constant(h.Size, "SERVICE", spec.Names.Service(message.Service)));
				spec.Add(spec.Constant(h.FrameSpec, "SPEC", $"{{ {spec.Names.Of(node, "NODE_NAME")}, HASH, SCHEMA, FRAGMENTS, SIZE }}"));
			}, ns.Names.Message(message.Name)));
		}
		ns.Add(LinkSpecs(ns, node));

		if (node.ConsoleService != null)
		{
			string doc = $"Where {node.Name}'s console frames go, which Control::SendConsole packs what its console took into: to whatever outside the model listens on {node.ConsoleService.Name}.";
			ns.Add(ns.Struct("Console", doc, console => Addressed(console, node, node.ConsoleService)));
		}

		if (node.Commands.Count > 0)
		{
			ns.Add(ns.Namespace("Command", $"A tag per command {node.Name} takes, which Control::SendCommand packs a frame from.", tags =>
			{
				foreach (Field command in node.Commands)
					tags.Add(tags.Struct(command.Flat, $"The {command.Name} command.", tag => Addressed(tag, node, node.CommandService), tags.Names.Command(node.CommandBlock, command.Flat)));
			}));
		}
		return h;
	}

	//What a spec adds to its message's own header for one sender: its name with the sender's, and the cycles it goes on.
	private static void Sent(Scope spec, Message message)
	{
		spec.Add(spec.Constant("const char*", "NAME", Speller.Quote(message.FullName)));
		spec.Add(spec.Constant("uint64_t", "DIVIDER", message.Divider.ToString()));
		spec.Add(spec.Constant("uint64_t", "SLOT", message.Slot.ToString()));
	}

	//What addresses a frame that is no message's: the service it goes on and the node's name.
	private static void Addressed(Scope tag, Node node, Service service)
	{
		tag.Add(tag.Constant(tag.Header.Size, "SERVICE", tag.Names.Service(service)));
		tag.Add(tag.Constant(tag.Header.NodeName, "NODE_NAME", tag.Names.Of(node, "NODE_NAME")));
	}

	//A spec per share a node or task publishes for its host or one of its tasks, deriving from the share's own header and adding its name, DIVIDER and SLOT, which its Publish keeps.
	private static IEnumerable<Decl> LinkSpecs(Scope ns, Node node) => node.Publishes.Select(link => ns.Struct(link.Name,
		$"The {link.Name} share {node.Name} publishes for {link.Receivers[0].Name} through a triple buffer, every {link.Period} ns{Schedule(link.Definition.Phase, link.Gates.Select(i => i.Path).ToList())}.",
		spec => Sent(spec, link), ns.Names.Message(link.Name))).ToList();

	//--- Messages.h: packing and sending each frame, unpacking and receiving each, and taking commands ---

	private Header Messages(Node node)
	{
		Scope ns = NodeUnit(node, "Messages");
		Header h = ns.Header;
		IEnumerable<Node> peers = node.Handlers.SelectMany(i => i.Taken.Concat(i.Left).Select(j => j.Sender).Concat(i.Heard)).Append(node).Distinct();
		foreach (Node peer in peers)
			h.Include(NodePath(peer, "Specs"));
		h.Include(NodePath(node, "State"));
		h.Include(NodePath(node, "Calcs"));

		IEnumerable<DataType> packed = node.Sends.Concat(node.Receives).SelectMany(i => i.Fields).Select(i => i.Type).Concat(node.Commands.Select(i => i.Type));
		foreach (IGrouping<string, DataType> type in packed.GroupBy(i => i.Schema).OrderBy(i => i.Key, StringComparer.Ordinal))
			ns.Add(h.WireSize(ns.Names.Type(type.First()), type.First().Size));

		foreach (Message message in node.Sends)
			ns.Add(Pack(ns, node, message));
		ns.Add(Send(ns, node));
		foreach (MessageDefinition definition in node.Receives.Select(i => i.Definition).Distinct())
			ns.Add(Unpack(ns, node, definition));
		if (node.Commands.Count > 0)
			ns.Add(ReceiveCommand(ns, node));

		Param frame = FrameParam(), length = LengthParam(h), service = ServiceParam(h), views = ViewsParam(ns, node, ReceiveViewsDoc(node)), now = NowParam(h, "The time it arrived.");
		List<Case> routes = new();
		foreach (Handler handler in node.Handlers)
		{
			ns.Add(Receive(ns, node, handler));
			routes.Add(new Case(ns.Names.Service(handler.Service), new Return($"{ns.Names.Of(node, $"Receive_{handler.Service.Name}")}({frame}, {length}, {views}, {now})")));
		}

		List<Stmt> route = new() { new Switch(service, routes, true) };
		route.AddRange(Reject(h, views));
		ns.Add(ns.Function(h.RxResult, "Receive", new[] { frame, length, service, views, now }, route,
			$"Takes one frame into {node.Name}'s fields through its views and the handler of the service it came in on, counting one on a service {node.Name} does not listen on.", RxDoc));
		return h;
	}

	private FunctionDecl Pack(Scope s, Node node, Message message)
	{
		Header h = s.Header;
		string spec = s.Names.Of(node, message.Name);
		Param frame = new($"uint8_t (&frame)[{spec}::SIZE]", "frame", "The frame.", Param.Out);
		Param view = Param.Of($"const {s.Names.Message(message.Name, "Inputs")}&", "in", $"The fields of {node.Name}'s it carries.");
		Param now = NowParam(h, "The time the frame is stamped with.");
		Param sequence = Param.Of("const uint64_t", "sequence", "The frame's place in the message's run, which picks its schema fragment.");

		List<Stmt> body = new() { new Line(h.Frame("WriteHeader", frame, $"{spec}::SPEC", now, sequence) + ";") };
		body.AddRange(message.Definition.Parts(true).Select(i => new Line(h.Wire("Put", $"&{frame}[{i.Offset}]", $"{view}.{i.Name}") + ";")));
		return s.Function("void", $"Pack{message.Name}", new[] { frame, view, now, sequence }, body, $"Packs a {message.Name} frame from {node.Name}'s fields.");
	}

	private FunctionDecl Send(Scope s, Node node)
	{
		Header h = s.Header;
		Param transport = TransportParam(), cycle = Param.Of("const uint64_t", "cycle", $"{node.Name}'s cycle count."), now = NowParam(h), views = ViewsParam(s, node, SendViewsDoc(node));
		List<Stmt> body = new();
		foreach (Message message in node.Sends)
		{
			if (body.Count > 0)
				body.Add(new Gap());
			string spec = s.Names.Of(node, message.Name);
			string view = $"{views}.{message.SendView}";
			body.Add(new If(Due(message, spec, cycle, view),
				new Line($"uint8_t frame[{spec}::SIZE];"),
				new Line($"{s.Names.Of(node, $"Pack{message.Name}")}(frame, {view}, {now}, {cycle} / {spec}::DIVIDER);"),
				new Line(h.Send(transport, $"{spec}::SERVICE", "frame", "sizeof(frame)") + ";")));
		}
		if (node.ConsoleService != null)
		{
			if (body.Count > 0)
				body.Add(new Gap());
			body.Add(new Line(h.Console($"SendConsole<{s.Names.Of(node, "Console")}>", transport, now) + ";"));
		}
		string console = node.ConsoleService == null ? "" : ", then a console frame of what its console took";
		return s.Function("void", "Send", new[] { transport, cycle, now, views }, body,
			$"Sends each message due on a cycle to its service, which carries it to its receivers{console}.", typeParams: new[] { TransportType(h) });
	}

	//Whether a message goes on a cycle: in its slot, and while each of its gates holds, read through its sender's view.
	private static string Due(Message message, string spec, string cycle, string view) =>
		string.Concat(new[] { $"{cycle} % {spec}::DIVIDER == {spec}::SLOT" }.Concat(message.Definition.Gates.Select(i => $" && {view}.{i}")));

	private FunctionDecl Unpack(Scope s, Node node, MessageDefinition definition)
	{
		Header h = s.Header;
		Param frame = FrameParam(), now = NowParam(h, "The time it arrived.");
		Param view = Param.Of($"const {s.Names.Message(definition.Name, "Outputs")}&", "out", $"The fields of {node.Name}'s it fills, and the receipt counting it in.", Param.InOut);
		List<Stmt> body = definition.Parts(false).Select(i => (Stmt)new Line(h.Wire("Get", $"&{frame}[{i.Offset}]", $"{view}.{i.Name}") + ";")).ToList();
		body.Add(new Line(h.Frame("Received", frame, $"{view}.{MessageDefinition.Receipt}", now) + ";"));
		return s.Function("void", $"Unpack{definition.Name}", new[] { frame, view, now }, body, $"Unpacks a {definition.Name} frame into {node.Name}'s fields and counts it in.");
	}

	private FunctionDecl ReceiveCommand(Scope s, Node node)
	{
		Header h = s.Header;
		Param frame = FrameParam();
		Param view = Param.Of($"const {s.Names.Command(node.CommandBlock, "Outputs")}&", "out", $"The commands {node.Name} takes, and the receipt counting each in.", Param.InOut);
		List<Case> cases = new();
		foreach (Field command in node.Commands)
		{
			string[] args = command.Type.Enum == null ? new string[] { frame, $"{view}.{command.Name}" } : new string[] { frame, $"{view}.{command.Name}", command.Type.Enum.Members.Count.ToString() };
			cases.Add(new Case(s.Names.Of(node, $"Command::{command.Flat}::HASH"), new If(h.Command("TakeCommand", args), new Line($"{view}.{MessageDefinition.Receipt}.valid++;"), new Return(h.Rx("Accepted")))));
		}
		Stmt[] body =
		{
			new Switch(h.Command("GetCommandHash", frame), cases, true),
			new Line($"{view}.{MessageDefinition.Receipt}.invalid++;"),
			new Return(h.Rx("Rejected"))
		};
		return s.Function(h.RxResult, "ReceiveCommand", new[] { frame, view }, body,
			$"Takes a command addressed to {node.Name} into its commands' view, refusing an unknown name, a wrong type, a float that is not a number or an ordinal no member has.", "Accepted when a command took the value.");
	}

	//What a node does with one frame that came in on one service it listens on, in the handler's order: commands, consoles, the messages it takes, the ones it leaves, and anything else.
	private FunctionDecl Receive(Scope s, Node node, Handler handler)
	{
		Header h = s.Header;
		Param frame = FrameParam(), length = LengthParam(h), views = ViewsParam(s, node, ReceiveViewsDoc(node)), now = NowParam(h, "The time it arrived.");
		int step = 1;
		Note Step(string text) => new($"Step {step++}: {text}");
		string From(Node sender) => h.Command("IsFor", frame, s.Names.Of(sender, "NODE_NAME"));
		string Matches(Message message) => h.Frame("Matches", frame, length, s.Names.Of(message.Sender, $"{message.Name}::SPEC"));
		Return Ignored() => new(h.Rx("Ignored"));
		List<Stmt> body = new();

		if (handler.CarriesCommands)
		{
			List<Stmt> addressed = new() { new If($"!{From(node)}", Ignored()) };
			if (handler.TakesCommands)
				addressed.Add(new Return($"{s.Names.Of(node, "ReceiveCommand")}({frame}, {views}.{node.CommandBlock.TakeView})"));
			else
				addressed.AddRange(Reject(h, views));
			body.Add(Step("Take a command addressed to this node, and leave one addressed to another."));
			body.Add(new If(h.Command("IsCommand", frame, length), addressed));
			body.Add(new Gap());
		}

		if (handler.Heard.Count > 0)
		{
			body.Add(Step("Leave the console frames that come here, which go to whatever outside the model listens."));
			body.Add(new If(h.Console("IsConsole", frame, length), new If(string.Join(" || ", handler.Heard.Select(From)), Ignored())));
			body.Add(new Gap());
		}

		if (handler.Taken.Count > 0)
			body.Add(Step("Take each message this node receives on it."));
		foreach (Message message in handler.Taken)
			body.Add(new If(Matches(message), new Line($"{s.Names.Of(node, $"Unpack{message.Name}")}({frame}, {views}.{message.TakeView}, {now});"), new Return(h.Rx("Accepted"))));

		if (handler.Left.Count > 0)
		{
			if (handler.Taken.Count > 0)
				body.Add(new Gap());
			body.Add(Step("Leave a message the model sends another node on it, this node's own among them."));
			body.Add(new If(string.Join(" || ", handler.Left.Select(Matches)), Ignored()));
		}

		if (handler.Taken.Count > 0 || handler.Left.Count > 0)
			body.Add(new Gap());
		body.Add(Step("Count anything else, which no node of this model sends here."));
		body.AddRange(Reject(h, views));
		return s.Function(h.RxResult, $"Receive_{handler.Service.Name}", new[] { frame, length, views, now }, body,
			$"Takes one frame that came in on {handler.Service.Name} into {node.Name}'s fields through its views.", RxDoc);
	}

	//Counts a frame nothing in the model sends, through the node's own view, and says so.
	private static Stmt[] Reject(Header h, Param views) => new Stmt[] { new Line($"{views}.{Node.ReceiverView}.{Node.Rejected}++;"), new Return(h.Rx("Rejected")) };

	//--- Machines.h: a struct per machine, as a calc's header is ---

	private Header Machines(Node node)
	{
		Scope ns = NodeUnit(node, "Machines");
		ns.Header.Include(NodePath(node, "State"));
		foreach (Machine m in node.Machines)
			ns.Add(ns.Struct(m.Name, $"The {m.Name} machine on {m.Node.Name}, which reads and writes {m.Node.Name}'s fields only through its views.", type => MachineMembers(type, m)));
		return ns.Header;
	}

	//A machine as a calc is: the views of what it reads and writes, and Run, one cycle in Orion's order: raise a command, take its transition, set the phase's flags, apply the tick's events, trace, tick.
	private static void MachineMembers(Scope type, Machine m)
	{
		Header h = type.Header;
		Speller names = type.Names;
		Param reads = Param.Of("const Inputs&", "in", "The fields it reads.");
		Param writes = Param.Of("const Outputs&", "out", "The fields it writes, each holding what it wrote last cycle.", Param.InOut);
		Param now = NowParam(h, "The cycle's time, which stamps a state's entry.");
		string State(string name) => $"{names.Enum(m.States)}::{name}";
		string Command(string name) => $"{names.Enum(m.Commands)}::{name}";
		string pending = $"{writes}.pending";
		string current = $"{writes}.current_state";
		string tick = $"{writes}.tick";

		List<Stmt> body = new();
		List<Case> raise = new();
		foreach (MachineState s in m.StateList)
		{
			List<Stmt> arm = new();
			foreach (Trigger t in m.Triggers.Where(t => s.Transitions.Any(x => x.Command == t.Command)))
			{
				string holds = string.Concat(new[] { $"{pending} == {Command("NoCmd")}" }.Concat(t.Conditions.Select(c => $" && {reads}.{c.Path} {c.Op} {names.Literal(c.Type, c.Threshold)}")));
				arm.Add(new If(holds, new Line($"{pending} = {Command(t.Command)};")));
			}
			if (arm.Count > 0)
				raise.Add(new Case(State(s.Name), arm));
		}
		if (raise.Count > 0)
		{
			body.Add(new Note("Step 1: Raise the first command whose trigger holds, among those the state acts on."));
			body.Add(new Switch(current, raise, true));
			body.Add(new Gap());
		}

		body.Add(new Note("Step 2: Take the pending command's transition, then clear it."));
		List<Case> leave = m.StateList.Where(i => i.Transitions.Count > 0).Select(s => new Case(State(s.Name), s.Transitions.Select(t => (Stmt)new If($"{pending} == {Command(t.Command)}",
			new Line($"{writes}.previous_state = {current};"),
			new Line($"{current} = {State(t.Target)};"),
			new Line($"{tick} = {names.Literal(DataType.U32, System.Numerics.BigInteger.Zero)};"),
			new Line($"{writes}.state_entry_time = {now};"))).ToList())).ToList();
		if (leave.Count > 0)
			body.Add(new Switch(current, leave, true));
		body.Add(new Line($"{pending} = {Command("NoCmd")};"));

		if (m.Phases != null)
		{
			body.Add(new Gap());
			body.Add(new Note("Step 3: Set the phase and enable its blocks, on every cycle so the first is no special case."));
			List<Case> phases = new();
			foreach (MachineState s in m.StateList)
			{
				IReadOnlyList<string> running = m.Running(s);
				List<Stmt> arm = m.Blocks.Select(b => (Stmt)new Line($"{writes}.enabled.{b.Block} = {(running.Contains(b.Block) ? "true" : "false")};")).ToList();
				arm.Add(new Line($"{writes}.current_phase = {names.Enum(m.Phases)}::{s.Phase ?? "None"};"));
				phases.Add(new Case(State(s.Name), arm));
			}
			body.Add(new Switch(current, phases, false));
		}

		List<Case> act = new();
		foreach (MachineState s in m.StateList.Where(i => i.Events.Count > 0))
		{
			List<Stmt> arm = new();
			foreach (int at in s.Events.Select(e => e.Tick).Distinct())
			{
				List<Stmt> due = new();
				foreach (Event e in s.Events.Where(e => e.Tick == at))
				{
					if (e.Timeout != null)
					{
						due.Add(new Line($"{pending} = {Command(e.Timeout)};"));
						continue;
					}
					string output = $"{writes}.{m.OwnName(e.Output)}";
					foreach ((Leaf leaf, object value) in e.Output.Type.Leaves().Zip(e.Value.Elements))
						due.Add(new Line($"{Speller.Reach(output, leaf)} = {names.Literal(leaf.Type, value)};"));
				}
				arm.Add(new If($"{tick} == {names.Literal(DataType.U32, new System.Numerics.BigInteger(at))}", due));
			}
			act.Add(new Case(State(s.Name), arm));
		}
		if (act.Count > 0)
		{
			body.Add(new Gap());
			body.Add(new Note("Step 4: Apply the events due on this tick of the state, a timeout raising its command for the next cycle."));
			body.Add(new Switch(current, act, true));
		}

		if (m.Trace)
		{
			body.Add(new Gap());
			body.Add(new Note("Step 5: Trace the state and every output."));
			body.Add(new Line(h.Print("PrintText", Speller.Quote($"{m.Name} state=")) + ";"));
			body.Add(new Line(h.Print("Print", current) + ";"));
			foreach (Field output in m.Outputs)
			{
				body.Add(new Line(h.Print("PrintText", Speller.Quote($" {m.OwnName(output)}=")) + ";"));
				body.Add(new Line(h.Print("Print", $"{writes}.{m.OwnName(output)}") + ";"));
			}
			body.Add(new Line(h.Print("PrintText", Speller.Quote("\n")) + ";"));
		}

		body.Add(new Gap());
		body.Add(new Line($"{tick}++;"));

		List<Param> run = new();
		List<Condition> read = m.Reads();
		if (read.Count > 0)
		{
			type.Add(type.Struct("Inputs", $"What {m.Name} reads, by the names its triggers give: each a field another writer owns.", view => view.Add(view.View(read.Select(i => new Slot(i.Path, i.Type)), false))));
			run.Add(reads);
		}
		type.Add(type.Struct("Outputs", $"What {m.Name} writes, by its own names: each a field of {m.Node.Name}'s it keeps under its name, which nothing else can write.", view => view.Add(view.View(m.Writes().Select(i => new Slot(i.Name, i.Field.Type)), true))));
		run.Add(writes);
		run.Add(now);
		type.Add(type.Function("void", "Run", run, body, $"Runs the {m.Name} machine one cycle."));
	}

	//--- Calcs.h: what each calc instance keeps, the views everything generated reaches the node's fields through, and a function running each instance on its own ---

	private Header Calcs(Node node)
	{
		Scope ns = NodeUnit(node, "Calcs");
		Header h = ns.Header;
		h.Include(NodePath(node, "State"));
		h.Include(NodePath(node, "Machines"));
		foreach (CalcUse use in node.Calcs)
			h.Include(CalcPath(use.Calc));
		foreach (Message message in node.Sends.Concat(node.Publishes).Concat(node.Receives).Concat(node.Takes))
			h.Include(MessagePath(message.Name));
		if (node.CommandBlock != null)
			h.Include(CommandPath(node.CommandBlock));

		ns.Add(ns.Struct("Memory", $"What each of {node.Name}'s calc instances keeps between cycles.", type =>
		{
			foreach (CalcUse use in node.Calcs.Where(i => i.Calc.State.Count > 0))
				type.Add(new LineDecl($"{type.Names.Calc(use.Calc, "State")} {use.Name} = {{}}"));
		}));
		if (node.Host == null)
		{
			View receiver = node.Views.Single(i => i.Name == Node.ReceiverView);
			ns.Add(ns.Struct("Receiver", $"{node.Name}'s Receive, which hands each frame to the handler of the service it came in on.", type =>
				type.Add(type.Struct("Outputs", $"What {node.Name}'s Receive writes itself, by its own names: the count of frames nothing in the model sends, which nothing else can write.", view => view.Add(view.View(receiver.Slots, true))))));
		}
		bool constants = node.Views.Any(i => i.Wires.Any(j => j.Any(k => k.IsConstant)));
		ns.Add(ns.Struct("Views", $"The views everything generated for {node.Name} reads and writes its fields through, each calc instance's, machine's and message's own, bound once rather than each cycle{(constants ? ", and the constants an input bound to a value reads" : "")}.", type => ViewsMembers(type, node)));

		foreach (CalcUse use in node.Calcs)
		{
			Calc calc = use.Calc;
			string values = calc.Params.Count > 0 ? $"<{ParamsValue(ns.Names, use)}>" : "";
			string on = use.Name == calc.Name ? $"the {calc.Name} calc on {node.Name}'s fields." : $"{use.Name}, an instance of the {calc.Name} calc, on {node.Name}'s fields.";

			//What an instance's Init and Run are given: its views of the node's fields, and what it keeps.
			List<string> Parts(Param views, Param memory)
			{
				List<string> parts = new();
				if (calc.Inputs.Count > 0)
					parts.Add($"{views}.{use.Name}_in");
				if (calc.Outputs.Count > 0)
					parts.Add($"{views}.{use.Name}_out");
				if (calc.State.Count > 0)
					parts.Add($"{memory}.{use.Name}");
				return parts;
			}

			{
				Param views = ViewsParam(ns, node, CalcViewsDoc(node)), memory = MemoryParam(ns, node);
				Stmt init = new Line($"{ns.Names.Calc(calc, "Init")}{values}({string.Join(", ", Parts(views, memory))});");
				ns.Add(ns.Function("void", $"Init{use.Name}", new[] { views, memory }, new[] { init }, $"Starts {on}"));
			}
			{
				Param views = ViewsParam(ns, node, CalcViewsDoc(node)), memory = MemoryParam(ns, node), cycle = CycleParam(h);
				Stmt run = new Line($"{ns.Names.Calc(calc, "Run")}{values}({string.Join(", ", Parts(views, memory).Append(cycle))});");
				ns.Add(ns.Function("void", $"Run{use.Name}", new[] { views, memory, cycle }, new[] { run }, $"Runs {on}"));
			}
		}
		return h;
	}

	//An instance's params as the template argument its calc's Init and Run take.
	private static string ParamsValue(Speller names, CalcUse use) =>
		names.Calc(use.Calc, "Params") + Speller.Bound(use.Calc.Params.Select(i => i.Slot).ToList(), use.Calc.Params.Select((p, i) => names.Braced(p.Type, use.Params[i])).ToList());

	//The node's views: a member per view the model binds, a table of addresses before each view that reads a list through one, a constant for each value an input is bound to, and the constructor binding each member once.
	private static void ViewsMembers(Scope type, Node node)
	{
		//Everything generated writes through a view, and a node's Receive, its machines and what it takes write its inputs.
		bool written = node.Host == null || node.Machines.Count > 0 || node.Receives.Count + node.Takes.Count > 0;
		Param state = Param.Of($"{type.Names.Of(node, "State")}&", "state", $"{node.Name}'s own fields.", Param.InOut);
		Param inputs = Param.Of($"{(written ? "" : "const ")}{type.Names.Of(node, "Inputs")}&", "in", $"{node.Name}'s inputs.", written ? Param.InOut : "");

		List<Decl> constants = new();
		List<Decl> members = new();
		List<string> initializers = new();
		foreach (View view in node.Views)
		{
			List<string> bound = new();
			for (int k = 0; k < view.Slots.Count; k++)
			{
				Slot slot = view.Slots[k];
				IReadOnlyList<Wire> wires = view.Wires[k];
				string flat = $"{view.Use?.Name}_{slot.Name.Replace('.', '_')}";

				//What a wire is bound to: its field, or the constant of the views that holds the value its bind gives it.
				string Bind(Wire wire, string constant)
				{
					if (!wire.IsConstant)
						return Wired(wire, state, inputs);
					constants.Add(type.Constant(type.Names.Element(wire.Type), constant + Speller.Extents(wire.Type), type.Names.Braced(wire.Type, wire.Constant)));
					return constant;
				}

				if (!slot.Type.IsList)
				{
					bound.Add(Bind(wires[0], $"value_{flat}"));
					continue;
				}
				string list = $"list_{flat}";
				members.Add(new LineDecl($"const {type.Names.Element(slot.Type)}* {list}[{wires.Count}]"));
				initializers.Add(list + Speller.Braces(wires.Select((w, i) => $"&{Bind(w, $"value_{flat}_{i}")}")));
				bound.Add(list);
			}
			members.Add(new LineDecl($"{ViewType(type, node, view)} {view.Name}"));
			initializers.Add(view.Name + Speller.Bound(view.Slots, bound));
		}

		type.Add(constants);
		type.Add(members);
		type.Add(type.Constructor("Views", new[] { state, inputs }, initializers, "Binds each view to the fields it is wired to, a list input's to a table of their addresses."));
	}

	//The type of a view: its calc's, its message's, its machine's or its commands block's own Inputs or Outputs, the runtime's for the node's cycle figures, or the node's receiver's.
	private static string ViewType(Scope s, Node node, View view)
	{
		if (view.Name == Node.CycleView)
			return s.Header.CycleView;
		Speller names = s.Names;
		string part = view.Role == ViewRole.Inputs ? "Inputs" : "Outputs";
		if (view.Use != null)
			return names.Calc(view.Use.Calc, part);
		if (view.Message != null)
			return names.Message(view.Message.Name, part);
		if (view.Machine != null)
			return names.Of(node, $"{view.Machine.Name}::{part}");
		return view.Commands != null ? names.Command(view.Commands, part) : names.Of(node, $"Receiver::{part}");
	}

	//--- Node.h and Task.h: what the runtime runs ---

	private Header NodeHeader(Node node)
	{
		Scope ns = NodeUnit(node, "Node");
		Header h = ns.Header;
		foreach (string unit in new[] { "Calcs", "Machines", "Messages", "Specs", "State" })
			h.Include(NodePath(node, unit));
		h.Include(ModelPath("Services"));
		foreach (Message link in node.Publishes.Concat(node.Takes))
			h.Include(MessagePath(link.Name));

		string tasks = node.Tasks.Count == 0 ? "" : $", beside {string.Join(" and ", node.Tasks.Select(i => i.Name))}";
		ns.Add(ns.Struct("Node", $"{node.Name} as Control::Node runs it{tasks}.", type =>
		{
			Speller names = type.Names;
			Runs(type, node);
			type.Add(type.Constant("const char*", "NAME", Speller.Quote(node.Name)));
			type.Add(type.Constant(h.Size, "INDEX", names.Of(node, "INDEX")));
			Clock(type, node);
			type.Add(type.Constant("bool", "CONSOLE", node.ConsoleService != null ? "true" : "false"));
			type.Add(type.Constant("bool", "ISOLATED", node.Definition.Isolated ? "true" : "false"));
			type.Add(type.Constant(h.Span(h.Service), "SERVICES", names.Model("SERVICES")));
			type.Add(type.Constant(h.Span(h.Size), "LISTENS", names.Of(node, "LISTENS")));
			type.Add(type.Constant(h.Span(h.Size), "SENDS", names.Of(node, "SENDS")));
			type.Add(Init(type, node));
			{
				Param frame = FrameParam(), length = LengthParam(h), service = ServiceParam(h), views = ViewsParam(type, node, ReceiveViewsDoc(node)), now = NowParam(h, "The time it arrived.");
				type.Add(type.Function(h.RxResult, "Receive", new[] { frame, length, service, views, now }, new[] { new Return($"{names.Of(node, "Receive")}({frame}, {length}, {service}, {views}, {now})") },
					$"Takes one frame that came in on a service into {node.Name}'s fields through its views.", RxDoc));
			}
			if (node.Tasks.Count > 0)
				type.Add(Take(type, node));
			type.Add(Expect(type, node));
			type.Add(Run(type, node));
			{
				Param transport = TransportParam(), cycle = Param.Of("const uint64_t", "cycle", "The node's cycle count."), now = NowParam(h), views = ViewsParam(type, node, SendViewsDoc(node));
				type.Add(type.Function("void", "Send", new[] { transport, cycle, now, views }, new[] { new Line($"{names.Of(node, "Send")}({transport}, {cycle}, {now}, {views});") },
					"Sends each message due on a cycle.", typeParams: new[] { TransportType(h) }));
			}
			if (node.Tasks.Count > 0)
				type.Add(Publish(type, node));
		}));
		return h;
	}

	//A task as Control::Task runs it: its types, rate and period, its Init and Run, and what it takes from and puts in the triple buffers it shares with its host through.
	private Header TaskHeader(Node task)
	{
		Scope ns = NodeUnit(task, "Task");
		Header h = ns.Header;
		foreach (string unit in new[] { "Calcs", "Machines", "Specs", "State" })
			h.Include(NodePath(task, unit));
		foreach (Message link in task.Publishes.Concat(task.Takes))
			h.Include(MessagePath(link.Name));

		ns.Add(ns.Struct("Task", $"{task.Name} as Control::Task runs it, a cycle at a time on whatever drives it, a timer's interrupt or a thread, sharing with {task.Host.Name} only through triple buffers.", type =>
		{
			Runs(type, task);
			type.Add(type.Constant("const char*", "NAME", Speller.Quote(task.Name)));
			Clock(type, task);
			type.Add(Init(type, task));
			type.Add(Take(type, task));
			type.Add(Expect(type, task));
			type.Add(Run(type, task));
			type.Add(Publish(type, task));
		}));
		return h;
	}

	//The types a node or task runs on, as the runtime names them.
	private static void Runs(Scope type, Node node)
	{
		type.Add(type.Alias("state_t", type.Names.Of(node, "State")));
		type.Add(type.Alias("inputs_t", type.Names.Of(node, "Inputs")));
		type.Add(type.Alias("memory_t", type.Names.Of(node, "Memory")));
		type.Add(type.Alias("views_t", type.Names.Of(node, "Views")));
	}

	//How long a node's or task's cycle is, and how many it runs a second, worked out from it.
	private static void Clock(Scope type, Node node)
	{
		type.Add(type.Constant(type.Header.Nano, "PERIOD", node.Period.ToString()));
		type.Add(type.Constant("double", "RATE", $"static_cast<double>({type.Header.Second}) / PERIOD"));
	}

	//A node's or task's Init: each calc instance's, in its dispatch's order.
	private static FunctionDecl Init(Scope s, Node node)
	{
		Param views = ViewsParam(s, node, CalcViewsDoc(node)), memory = MemoryParam(s, node);
		return s.Function("void", "Init", new[] { views, memory },
			node.Calcs.Select(i => (Stmt)new Line($"{s.Names.Of(node, $"Init{i.Name}")}({views}, {memory});")).ToList(),
			$"Starts each calc instance, in the {Kind(node)}'s order, before its first cycle.");
	}

	//A node's or task's Run: each machine and calc instance in its dispatch's order, an instance only while its gate's phase enables it.
	private static FunctionDecl Run(Scope s, Node node)
	{
		Param views = ViewsParam(s, node, $"The views everything generated for {node.Name} reads and writes its fields through."), memory = MemoryParam(s, node), now = NowParam(s.Header);
		List<Stmt> body = new();
		if (node.Calcs.Count > 0)
			body.Add(new Line($"{s.Header.Cycle} cycle = {{ {now}, PERIOD }};"));
		foreach (IStep step in node.Dispatch)
		{
			if (step is Machine machine)
			{
				string reads = machine.Reads().Count > 0 ? $"{views}.{machine.ReadView}, " : "";
				body.Add(new Line($"{s.Names.Of(node, $"{machine.Name}::Run")}({reads}{views}.{machine.WriteView}, {now});"));
				continue;
			}
			CalcUse use = (CalcUse)step;
			Line call = new($"{s.Names.Of(node, $"Run{use.Name}")}({views}, {memory}, cycle);");
			body.Add(use.Flag == null ? call : new If($"{views}.{use.Gate.WriteView}.enabled.{use.Gate.Blocks.First(i => i.Flag == use.Flag).Block}", call));
		}
		return s.Function("void", "Run", new[] { views, memory, now }, body,
			$"Runs each machine and calc instance in the order the {Kind(node)}'s dispatch lists them, an instance only while its gate's phase enables it, reading the gate through its machine's outputs.");
	}

	//Takes the newest of what each share between a node and its tasks put in a triple buffer for it, copying each field it carries into the reader's copy of it through the share's view, and counts it in.
	private static FunctionDecl Take(Scope s, Node node)
	{
		Header h = s.Header;
		Param links = LinksParam(), views = ViewsParam(s, node, $"The views each message {node.Name} takes writes its fields through."), now = NowParam(h, "The cycle's time, when it takes them.");
		List<Stmt> body = new();
		foreach (Message link in node.Takes)
		{
			string view = $"{views}.{link.TakeView}";
			List<Stmt> copy = new() { new Line($"const {Stamped(s, link)}& slot = {links}.{link.Name}.Front();") };
			copy.AddRange(link.Definition.Parts(false).Select(i => new Line(h.Buffer("Copy", $"{view}.{i.Name}", $"slot.payload.{i.Name}") + ";")));
			copy.Add(new Line(h.Buffer("Taken", "slot", $"{view}.{MessageDefinition.Receipt}", now) + ";"));
			body.Add(new If($"{links}.{link.Name}.Take()", copy));
		}
		string from = node.Host == null ? "each of its tasks" : node.Host.Name;
		return s.Function("void", "Take", new[] { links, views, now }, body,
			$"Takes into {node.Name}'s inputs the newest of what {from} put in a triple buffer for it, counting each in, each copy staying as it was when nothing newer came.", typeParams: new[] { LinksType });
	}

	//Clears the connected of each message a node or task takes, by frame or triple buffer, once its period has passed since the last it counted in, so each says whether the one due by this cycle came.
	private static FunctionDecl Expect(Scope s, Node node)
	{
		Header h = s.Header;
		Param views = ViewsParam(s, node, $"The views each message {node.Name} takes counts it in through."), now = NowParam(h, "The cycle's time, after it took in what came.");
		List<Stmt> body = node.Receives.Concat(node.Takes).Select(i => (Stmt)new Line(h.Receipt("Expect", $"{views}.{i.TakeView}.{MessageDefinition.Receipt}", now, s.Names.Message(i.Name, "PERIOD")) + ";")).ToList();
		return s.Function("void", "Expect", new[] { views, now }, body,
			$"Clears the connected of each message {node.Name} takes whose frame or slot was due by this cycle and did not come, a valid one setting it as it is counted in.");
	}

	//On each share's cycles, while its gates hold, puts the fields it carries in its triple buffer between a node and its tasks, then publishes it, so the reader takes one cycle's whole.
	private static FunctionDecl Publish(Scope s, Node node)
	{
		Header h = s.Header;
		Param links = LinksParam(), cycle = Param.Of("const uint64_t", "cycle", $"{node.Name}'s cycle count."), now = NowParam(h, "The cycle's time, which stamps each share published."), views = ViewsParam(s, node, SendViewsDoc(node));
		List<Stmt> body = new();
		foreach (Message link in node.Publishes)
		{
			if (body.Count > 0)
				body.Add(new Gap());
			string view = $"{views}.{link.SendView}";
			List<Stmt> due = new() { new Line($"{Stamped(s, link)}& slot = {links}.{link.Name}.Back();"), new Line($"slot.stamp = {now};") };
			due.AddRange(link.Definition.Parts(true).Select(i => new Line(h.Buffer("Copy", $"slot.payload.{i.Name}", $"{view}.{i.Name}") + ";")));
			due.Add(new Line($"{links}.{link.Name}.Publish();"));
			body.Add(new If(Due(link, s.Names.Of(node, link.Name), cycle, view), due));
		}
		string to = node.Host == null ? "each of its tasks" : node.Host.Name;
		return s.Function("void", "Publish", new[] { links, cycle, now, views }, body,
			$"Puts the fields {node.Name} shares with {to} in a triple buffer for it through each share's view on its cycles, stamped with the time, then publishes it, so the reader takes one cycle's whole.", typeParams: new[] { LinksType });
	}

	//The slot of a triple buffer between a node and its task: the share's devices and when they were published.
	private static string Stamped(Scope s, Message link) => s.Header.Stamped(s.Names.Message(link.Name, "Payload"));

	//--- Program.h and Links.h: the program a node's own exe is, and the triple buffers it shares with its tasks through ---

	//The program a node's own exe is: the node, fixed when it builds, which the platform's main for one node runs, and the tasks it runs beside it with the links between them. It declares in the platform's namespace, outside the model's, so it names even its own node in full.
	private Header Program(Node node)
	{
		Scope ns = new(new Header(NodePath(node, "Program"), "Program"), _ns, null);
		Header h = ns.Header;
		bool tasks = node.Tasks.Count > 0;
		h.Include(NodePath(node, "Node"));
		if (tasks)
			h.Include(NodePath(node, "Links"));
		foreach (Node task in node.Tasks)
			h.Include(NodePath(task, "Task"));

		ns.Add(ns.Alias("node_t", ns.Names.Of(node, "Node"), $"The node this program runs, {node.Name}, fixed when it builds."));
		ns.Add(ns.Alias("links_t", tasks ? $"{ns.Names.Of(node, "Links")}<T_buffer>" : h.NoLinks,
			tasks ? $"The triple buffers {node.Name} shares with its tasks through, on the platform's triple buffer." : $"The links {node.Name} shares with its tasks through, none, since it runs none.", new[] { BufferType }));
		ns.Add(ns.Alias("tasks_t", h.TaskList(node.Tasks.Select(i => ns.Names.Of(i, "Task"))), tasks ? $"The tasks {node.Name} runs beside it, which the platform drives a cycle at a time." : $"The tasks {node.Name} runs beside it, none."));
		return h;
	}

	//The triple buffers a node and its tasks share through, one per share between them, each the platform's holding the share's devices and when they were published.
	private Header Links(Node node)
	{
		Scope ns = NodeUnit(node, "Links");
		List<Message> links = node.Publishes.Concat(node.Takes).ToList();
		foreach (Message link in links)
			ns.Header.Include(MessagePath(link.Name));
		string doc = $"The triple buffers {node.Name} shares with {string.Join(" and ", node.Tasks.Select(i => i.Name))} through, one per share between them, each holding the share's devices and when they were published.";
		ns.Add(ns.Struct("Links", doc, type =>
		{
			foreach (Message link in links)
				type.Add(new LineDecl($"T_buffer<{Stamped(type, link)}> {link.Name} = {{}}"));
		}, typeParams: new[] { BufferType }));
		return ns.Header;
	}

	//--- The parameters these functions share ---

	//The platform's triple buffer, which a node's links take as a template on what it holds.
	private static readonly TypeParam BufferType = new("template <typename> class T_buffer", "T_buffer", "The platform's triple buffer, a template on what it holds.");

	//The links a function sharing with a node's tasks takes, so the platform's buffer is known where it compiles.
	private static readonly TypeParam LinksType = new("typename T_links", "T_links", "The links' type: the host's Links on the platform's triple buffer.");

	//The link a function sending frames takes, so the link's own type is known where it compiles.
	private static TypeParam TransportType(Header h) => new($"{h.Transport} T_transport", "T_transport", "The link's type.");

	private static Param TransportParam() => Param.Of("T_transport&", "transport", "The link the frames go out on.");

	private static Param LinksParam() => Param.Of("T_links&", "links", "The triple buffers a node and its tasks share through.", Param.InOut);

	private static Param FrameParam() => Param.Of("const uint8_t* const", "frame", "The frame.");

	private static Param LengthParam(Header h) => Param.Of($"const {h.Size}", "length", "The frame's length in bytes.");

	private static Param ServiceParam(Header h) => Param.Of($"const {h.Size}", "service", "The index of the service it came in on.");

	private static Param NowParam(Header h, string doc = "The cycle's time.") => Param.Of($"const {h.Nano}", "now", doc);

	private static Param CycleParam(Header h) => Param.Of($"const {h.Cycle}&", "cycle", "The cycle's time and the node's period.");

	//A node's views, as the scope taking them names their type.
	private static Param ViewsParam(Scope s, Node node, string doc) => Param.Of($"const {s.Names.Of(node, "Views")}&", "views", doc);

	//What a node's calc instances keep, as the scope taking it names its type.
	private static Param MemoryParam(Scope s, Node node) => Param.Of($"{s.Names.Of(node, "Memory")}&", "memory", $"What {node.Name}'s calcs keep between cycles.", Param.InOut);

	private static string CalcViewsDoc(Node node) => $"The views {node.Name}'s calcs read and write its fields through.";

	private static string SendViewsDoc(Node node) => $"The views each message {node.Name} sends reads its fields through.";

	private static string ReceiveViewsDoc(Node node) => $"The views each message {node.Name} takes, its commands and its Receive write its fields through.";

	//What a dispatch belongs to, as a sentence says it.
	private static string Kind(Node node) => node.Host == null ? "node" : "task";
}
