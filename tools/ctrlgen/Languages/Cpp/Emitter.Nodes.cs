using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//The headers of each physical node and of each task beside one: its fields, its specs, its frames, its machines, its views and calc instances, and the node or task the runtime runs.
internal sealed partial class Emitter
{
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

	//A field's tag: its type, its name, and its place in a record of its node's.
	private static void FieldTag(Scope tag, Node node, Field field)
	{
		string record = tag.Names.Of(node, field.InInputs ? "Inputs" : "State");
		tag.Add(tag.Alias("type", tag.Names.Type(field.Type)));
		tag.Add(tag.Constant("const char*", "NAME", Speller.Quote(field.Name)));
		tag.Add(tag.Alias("place_t", Place(tag, node, new Wire(field))));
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
			string to = string.Join(" and ", message.Routes.Select(i => $"{i.Receiver?.Name ?? "whatever outside the model listens"} on {i.Service.Name}"));
			string doc = $"The {message.Name} frame {node.Name} sends to {to}, every {message.Period} ns{Schedule(message.Definition.Phase, message.Gates.Select(i => i.Path).ToList())}.";
			ns.Add(ns.Struct(message.Name, doc, spec =>
			{
				Sent(spec, message);
				spec.Add(spec.Constant(h.FrameSpec, "SPEC", $"{{ {spec.Names.Of(node, "NODE_NAME")}, HASH, SCHEMA, FRAGMENTS, SIZE }}"));
			}, ns.Names.Message(message.Name)));
		}
		ns.Add(LinkSpecs(ns, node));

		if (node.Commands.Count > 0)
		{
			ns.Add(ns.Namespace("Command", $"A tag per command {node.Name} takes, which Control::SendCommand packs a frame from.", tags =>
			{
				foreach (Field command in node.Commands.Where(i => i.Overridden == null))
					tags.Add(tags.Struct(command.Flat, $"The {command.Name} command.", tag => Addressed(tag, node, node.CommandService), tags.Names.Command(node.CommandBlock, command.Flat)));
				foreach (Field command in node.Commands.Where(i => i.Overridden != null))
				{
					string what = command == command.Overridden.Override ? $"whether the operator overrides {command.Overridden.Name}" : $"the operator's value of {command.Overridden.Name}";
					tags.Add(tags.Struct(command.Flat, $"The {command.Name} command, {what}.", tag =>
					{
						tag.Add(tag.Alias("type", tag.Names.Type(command.Type)));
						tag.Add(tag.Constant("const char*", "NAME", Speller.Quote(command.Name)));
						tag.Add(tag.Constant("uint32_t", "HASH", $"{command.Hash}u"));
						Addressed(tag, node, node.CommandService);
					}));
				}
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

	//--- Messages.h: the checks that the runtime packs each type as counted, and where the node holds each frame that comes until its step takes it ---

	private Header Messages(Node node)
	{
		Scope ns = NodeUnit(node, "Messages");
		Header h = ns.Header;
		IEnumerable<Node> peers = node.Handlers.SelectMany(i => i.Taken.Concat(i.Left).Select(j => j.Sender)).Append(node).Distinct();
		foreach (Node peer in peers)
			h.Include(NodePath(peer, "Specs"));

		IEnumerable<DataType> packed = node.Sends.Concat(node.Receives).SelectMany(i => i.Fields).Select(i => i.Type).Concat(node.Commands.Select(i => i.Type));
		foreach (IGrouping<string, DataType> type in packed.GroupBy(i => i.Schema).OrderBy(i => i.Key, StringComparer.Ordinal))
			ns.Add(h.WireSize(ns.Names.Type(type.First()), type.First().Size));

		ns.Add(ns.Struct("Inbox", $"The newest valid frame of each message {node.Name} takes, held from when it came until the step of its dispatch taking it.",
			type => type.Add(node.Receives.Select(i => (Decl)new LineDecl($"{h.Held(ns.Names.Message(i.Name, "Payload"))} {i.From}_{i.Name}")).ToList())));
		return h;
	}

	//What a node does with a frame that came in on each service it listens on, as data, in each handler's order: commands, taken when addressed to it and refused when it takes none, each message it holds for the step taking it, and the ones it leaves; anything else is counted.
	private static string Handlers(Scope type, Node node)
	{
		Header h = type.Header;
		Speller names = type.Names;
		string name = "&" + names.Of(node, "NODE_NAME");
		List<string> handlers = new();
		foreach (Handler handler in node.Handlers)
		{
			List<string> rules = new();
			if (handler.CarriesCommands && handler.TakesCommands)
			{
				//A command overriding a field goes through the view its writer's step writes it through, any other through the commands block's.
				IEnumerable<string> commands = node.Commands.Select(command =>
				{
					string view = command.Overridden == null ? node.CommandBlock.TakeView : Node.OverrideView(command.Overridden.Step);
					int at = node.Views.Single(i => i.Name == view).Slots.ToList().FindIndex(i => i.Name == command.Name);
					return h.Receive("Command", names.Of(node, $"Command::{command.Flat}"), ViewOf(type, node, view), at.ToString());
				});
				rules.Add(Args.Rows(h.Named("Receive", "Commands"), commands.Prepend(ViewOf(type, node, node.CommandBlock.TakeView)).Prepend(name)));
			}
			else if (handler.CarriesCommands)
			{
				rules.Add(h.Receive("Refuse", name));
			}
			rules.AddRange(handler.Taken.Select(i => h.Receive("Held", names.Of(i.Sender, i.Name), "&" + names.Of(node, $"Inbox::{i.From}_{i.Name}"))));
			if (handler.Left.Count > 0)
				rules.Add(h.Receive("Left", handler.Left.Select(i => names.Of(i.Sender, i.Name)).ToArray()));
			handlers.Add(Args.Rows(h.Named("Receive", "Handler"), rules.Prepend(names.Service(handler.Service))));
		}
		return Args.Rows(h.Named("Receive", "Handlers"), handlers);
	}

	//One of a node's views, as a pointer to the member of its Views.
	private static string ViewOf(Scope s, Node node, string view) => "&" + s.Names.Of(node, $"Views::{view}");

	//--- Machines.h: a struct per machine, as a calc's header is ---

	private Header Machines(Node node)
	{
		Scope ns = NodeUnit(node, "Machines");
		ns.Header.Include(NodePath(node, "State"));
		foreach (Machine m in node.Machines)
			ns.Add(ns.Struct(m.Name, $"The {m.Name} machine on {m.Node.Name}, which reads and writes {m.Node.Name}'s fields only through its views.", type => MachineMembers(type, m)));
		return ns.Header;
	}

	//A machine as data: its name, the views of what it reads and writes, its triggers, and for each state its phase, its transitions and its events, which Control::Machine runs a cycle at a time.
	private static void MachineMembers(Scope type, Machine m)
	{
		Header h = type.Header;
		Speller names = type.Names;
		string State(string name) => $"{names.Enum(m.States)}::{name}";
		string Command(string name) => $"{names.Enum(m.Commands)}::{name}";
		List<Condition> read = m.Reads();
		List<(string Name, Field Field)> written = m.Writes();

		type.Add(type.Constant("const char*", "NAME", Speller.Quote(m.Name)));
		type.Add(type.Constant("bool", "TRACE", m.Trace ? "true" : "false"));
		type.Add(type.Constant("auto", "NONE", Command("NoCmd")));
		type.Add(type.Alias("Inputs", h.Positional(read.Select(i => names.Type(i.Type)), false), $"What {m.Name} reads, by place: each field its triggers compare, another writer's."));
		type.Add(type.Alias("Outputs", h.Positional(written.Select(i => names.Type(i.Field.Type)), true), $"What {m.Name} writes, by place: its state, the one it left, its pending command, its tick and when its state began{(m.Phases != null ? ", its phase" : "")}, each block's flag, then each output, each a field of {m.Node.Name}'s nothing else can write."));
		type.Add(type.Constant(h.Array("const char*", m.Outputs.Count), "OUTPUTS", m.Outputs.Count == 0 ? "{}" : $"{{ {Speller.Braces(m.Outputs.Select(i => Speller.Quote(m.OwnName(i))))} }}", "Each output's name, in the order its Outputs end with them, which a trace prints."));

		string Compare(Condition c) => h.Machine(c.Op switch
		{
			"==" => "Eq",
			"!=" => "Ne",
			"<" => "Lt",
			"<=" => "Le",
			">" => "Gt",
			">=" => "Ge",
			_ => throw new InvalidOperationException($"no comparison spells {c.Op}")
		}, read.FindIndex(i => i.Path == c.Path).ToString(), names.Literal(c.Type, c.Threshold));
		type.Add(type.Alias("triggers_t", Args.Rows(h.Named("Machine", "Triggers"), m.Triggers.Select(t => h.Machine("Trigger", t.Conditions.Select(Compare).Prepend(Command(t.Command)).ToArray()))),
			"Each trigger: the command it raises while every comparison holds, each against the field at its place among what the machine reads."));

		List<string> states = new();
		foreach (MachineState s in m.StateList)
		{
			IReadOnlyList<string> running = m.Running(s);
			string phase = m.Phases == null
				? h.Named("Machine", "NoPhase")
				: h.Machine("Phase", m.Blocks.Select(b => running.Contains(b.Block) ? "true" : "false").Prepend($"{names.Enum(m.Phases)}::{s.Phase ?? "None"}").ToArray());
			string moves = h.Machine("Moves", s.Transitions.Select(t => h.Machine("Move", Command(t.Command), State(t.Target))).ToArray());
			List<string> ticks = new();
			foreach (int at in s.Events.Select(e => e.Tick).Distinct())
			{
				List<string> due = new() { names.Literal(DataType.U32, new System.Numerics.BigInteger(at)) };
				foreach (Event e in s.Events.Where(e => e.Tick == at))
				{
					if (e.Timeout != null)
					{
						due.Add(h.Machine("Raise", Command(e.Timeout)));
						continue;
					}
					string place = written.FindIndex(i => i.Field == e.Output).ToString();
					foreach ((Leaf leaf, object value) in e.Output.Type.Leaves().Zip(e.Value.Elements))
						due.Add(h.Machine("Set", names.Steps(e.Output.Type, leaf.Hops).Prepend(names.Literal(leaf.Type, value)).Prepend(place).ToArray()));
				}
				ticks.Add(h.Machine("On", due.ToArray()));
			}
			states.Add(Args.Rows(h.Named("Machine", "State"), new[] { State(s.Name), phase, moves, Args.Rows(h.Named("Machine", "Events"), ticks) }));
		}
		type.Add(type.Alias("states_t", Args.Rows(h.Named("Machine", "States"), states),
			"Each state: its phase and which blocks it enables, the state each command it acts on moves it to, and on each tick of it the outputs set, each at its place among what the machine writes, and the command a timeout raises."));
	}

	//--- Calcs.h: what each calc instance keeps, and the views everything generated reaches the node's fields through, with what each is bound to ---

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
				type.Add(type.Alias("Outputs", h.Positional(receiver.Slots.Select(i => type.Names.Type(i.Type)), true), $"What {node.Name}'s Receive writes itself: the count of frames nothing in the model sends, which nothing else can write."))));
		}
		Overrides(ns, node);
		bool constants = node.Views.Any(i => i.Wires.Any(j => j.Any(k => k.IsConstant)));
		ns.Add(ns.Struct("Views", $"The views everything generated for {node.Name} reads and writes its fields through, each calc instance's, machine's and message's own, bound once rather than each cycle{(constants ? ", and the constants an input bound to a value reads" : "")}.", type => ViewsMembers(type, node)));
		return h;
	}

	//The view each step writing a field the operator may override writes it through.
	private static void Overrides(Scope ns, Node node)
	{
		List<IGrouping<IStep, Field>> steps = node.Overridden.ToList();
		if (steps.Count == 0)
			return;
		ns.Add(ns.Struct("Overrides", $"What each step writing a field of {node.Name}'s the operator may override writes it through.", type =>
		{
			foreach (IGrouping<IStep, Field> step in steps)
			{
				View view = node.Views.Single(i => i.Override == step.Key);
				type.Add(type.Alias(step.Key.Name, type.Header.Positional(view.Slots.Select(i => type.Names.Type(i.Type)), true), $"For each field {step.Key.Name} writes that the operator may override, four by place: the field, what {step.Key.Name} wrote in its place, whether the operator overrides it and the operator's value."));
			}
		}));
	}

	//An instance's params as the template argument its calc's Init and Run take.
	private static string ParamsValue(Speller names, CalcUse use) =>
		names.Calc(use.Calc, "Params") + Speller.Bound(use.Calc.Params.Select(i => i.Slot).ToList(), use.Calc.Params.Select((p, i) => names.Braced(p.Type, use.Params[i])).ToList());

	//The node's views: a member per view the model binds, a table of addresses before each view that reads a list through one, a constant for each value an input is bound to, and the wire each reference and table entry is bound to, in the order they are declared.
	private static void ViewsMembers(Scope type, Node node)
	{
		Header h = type.Header;
		List<Decl> constants = new();
		List<Decl> members = new();
		List<string> wires = new();
		foreach (View view in node.Views)
		{
			List<string> bound = new();
			for (int k = 0; k < view.Slots.Count; k++)
			{
				Slot slot = view.Slots[k];
				IReadOnlyList<Wire> wired = view.Wires[k];
				string flat = $"{view.Use?.Name}_{slot.Name.Replace('.', '_')}";

				//What a wire is bound to: its field's place, or the constant of the views that holds the value its bind gives it.
				string Bind(Wire wire, string constant)
				{
					if (!wire.IsConstant)
						return Place(type, node, wire);
					constants.Add(type.Constant(type.Names.Element(wire.Type), constant + Speller.Extents(wire.Type), type.Names.Braced(wire.Type, wire.Constant)));
					return h.Place("Fixed", ViewOf(type, node, constant));
				}

				if (!slot.Type.IsList)
				{
					bound.Add(Bind(wired[0], $"value_{flat}"));
					continue;
				}
				string list = $"list_{flat}";
				members.Add(new LineDecl($"const {type.Names.Element(slot.Type)}* {list}[{wired.Count}]"));
				wires.AddRange(wired.Select((w, i) => h.Place("AddressOf", Bind(w, $"value_{flat}_{i}"))));
				bound.Add(h.Place("Table", ViewOf(type, node, list)));
			}
			members.Add(new LineDecl($"{ViewType(type, node, view)} {view.Name}"));
			wires.AddRange(Declared(view).Select(i => bound[i]));
		}

		type.Add(constants);
		type.Add(members);
		type.Add(type.Alias("wires_t", Args.Rows(h.Named("Place", "Wires"), wires), "What each view is bound to: a wire per reference and table entry the views hold, in the order they declare them."));
	}

	//A view's slots in the order its type declares their references: a view read by name nests them by their dotted names, a group where its first member is named, and one read by place keeps the slots' own order.
	private static IEnumerable<int> Declared(View view)
	{
		if (view.Use == null && view.Name != Node.CycleView)
			return Enumerable.Range(0, view.Slots.Count);
		List<Slot> slots = view.Slots.ToList();
		IEnumerable<Slot> Flat(NameTree<Slot> group) => group.Children.SelectMany(i => i.IsGroup ? Flat(i) : new[] { i.Item });
		return Flat(NameTree<Slot>.Of(slots, i => i.Name)).Select(i => slots.IndexOf(i));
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
		if (view.Override != null)
			return names.Of(node, $"Overrides::{view.Override.Name}");
		return view.Commands != null ? names.Command(view.Commands, part) : names.Of(node, $"Receiver::{part}");
	}

	//--- Node.h and Task.h: what the runtime runs, as data ---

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
			type.Add(type.Alias("inbox_t", names.Of(node, "Inbox")));
			type.Add(type.Constant("const char*", "NAME", Speller.Quote(node.Name)));
			type.Add(type.Constant(h.Size, "INDEX", names.Of(node, "INDEX")));
			Clock(type, node);
			type.Add(type.Constant("bool", "ISOLATED", node.Definition.Isolated ? "true" : "false"));
			type.Add(type.Constant("bool", "HAS_TASKS", node.Tasks.Count > 0 ? "true" : "false"));
			type.Add(type.Constant(h.Span(h.Service), "SERVICES", names.Model("SERVICES")));
			type.Add(type.Constant(h.Span(h.Size), "LISTENS", names.Of(node, "LISTENS")));
			type.Add(type.Constant(h.Span(h.Size), "SENDS", names.Of(node, "SENDS")));
			Dispatch(type, node);
			type.Add(type.Alias("receive_t", Handlers(type, node), $"What {node.Name} does with a frame that came in on each service it listens on: a command taken into its fields through its views, a message held until the step taking it, and one for another node left."));
		}));
		return h;
	}

	//A task as Control::Task runs it: its types, rate and period, and its dispatch, which takes from and puts in the triple buffers it shares with its host where it lists them.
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
			Dispatch(type, task);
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

	//A node's or task's dispatch as data: the steps starting it, each calc instance in its order, and the steps of a cycle, each machine, calc instance, telemetry and share in the order it lists them, every one a calc on its own ends; after a step writing fields the operator may override comes the step writing them.
	private static void Dispatch(Scope type, Node node)
	{
		Header h = type.Header;
		Speller names = type.Names;
		HashSet<IStep> overridden = node.Overridden.Select(i => i.Key).ToHashSet();
		string Override(IStep step) => h.Dispatch("Step", h.Named("Dispatch", "Override"), ViewOf(type, node, Node.OverrideView(step)));

		List<string> init = new();
		foreach (CalcUse use in node.Calcs)
		{
			init.Add(CalcStep(type, node, use));
			if (overridden.Contains(use))
				init.Add(Override(use));
		}

		List<string> run = new();
		foreach (IStep step in node.Dispatch)
		{
			switch (step)
			{
				case Machine machine:
					string reads = machine.Reads().Count > 0 ? $"{ViewOf(type, node, machine.ReadView)}, " : "";
					run.Add(h.Dispatch("Step", h.Machine("Machine", names.Of(node, machine.Name)), reads + ViewOf(type, node, machine.WriteView)));
					break;
				case CalcUse use:
					//An instance a phase gates runs only while its machine's flag for its block is set, read at its place among what the machine writes.
					string call = CalcStep(type, node, use);
					run.Add(use.Flag == null ? call : h.Dispatch("Gated", ViewOf(type, node, use.Gate.WriteView), use.Gate.Writes().FindIndex(i => i.Field == use.Flag).ToString(), call));
					break;
				case MessageStep { Sends: false } taken:
					Message from = taken.Message;
					run.Add(h.Dispatch("Step", h.Message("Take", names.Message(from.Name)), ViewOf(type, node, from.TakeView), from.Link ? Link(type, from) : "&" + names.Of(node, $"Inbox::{from.From}_{from.Name}")));
					break;
				case MessageStep { Message.Link: true } published:
					run.Add(h.Dispatch("Step", h.Message("Send", names.Of(node, published.Message.Name)), ViewOf(type, node, published.Message.SendView), Link(type, published.Message)));
					break;
				case MessageStep sent:
					run.Add(h.Dispatch("Step", h.Message("Send", names.Of(node, sent.Message.Name)), ViewOf(type, node, sent.Message.SendView), h.Dispatch("FRAME", names.Service(sent.Route.Service))));
					break;
			}
			if (overridden.Contains(step))
				run.Add(Override(step));
		}

		type.Add(type.Alias("init_t", Args.Rows(h.Named("Dispatch", "Steps"), init), $"What starts {node.Name} before its first cycle: each calc instance, in its dispatch's order."));
		type.Add(type.Alias("run_t", Args.Rows(h.Named("Dispatch", "Steps"), run), $"{node.Name}'s dispatch, each machine, calc instance, telemetry and share in the order it lists them: an instance only while its gate's phase enables it, a message taken the newest of what came, and one sent on the cycles it is due."));
	}

	//A calc instance as a step: its calc, with its params when it has any, on its views of the node's fields and what it keeps.
	private static string CalcStep(Scope type, Node node, CalcUse use)
	{
		Header h = type.Header;
		Calc calc = use.Calc;
		List<string> ends = new() { calc.Params.Count > 0 ? h.Dispatch("With", type.Names.Calc(calc), ParamsValue(type.Names, use)) : type.Names.Calc(calc) };
		if (calc.Inputs.Count > 0)
			ends.Add(ViewOf(type, node, $"{use.Name}_in"));
		if (calc.Outputs.Count > 0)
			ends.Add(ViewOf(type, node, $"{use.Name}_out"));
		if (calc.State.Count > 0)
			ends.Add("&" + type.Names.Of(node, $"Memory::{use.Name}"));
		return h.Dispatch("Step", ends.ToArray());
	}

	//The triple buffer a share between a node and its task goes through, as a step's end.
	private static string Link(Scope type, Message link) => type.Header.Dispatch("LINK", type.Names.Message(link.Name));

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
		ns.Add(ns.Alias("Links", ns.Header.Dispatch("Links", links.Select(i => ns.Names.Message(i.Name)).Prepend("T_buffer").ToArray()), doc, new[] { BufferType }));
		return ns.Header;
	}

	//--- The parameters these declarations share ---

	//The platform's triple buffer, which a node's links take as a template on what it holds.
	private static readonly TypeParam BufferType = new("template <typename> class T_buffer", "T_buffer", "The platform's triple buffer, a template on what it holds.");

	private static Param CycleParam(Header h) => Param.Of($"const {h.Cycle}&", "cycle", "The cycle's time and the node's period.");
}
