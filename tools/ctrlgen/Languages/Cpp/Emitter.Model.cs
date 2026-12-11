using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//The model's own headers: its types and each node's enums, its services, its nodes as one list, and a round trip per message and command.
internal sealed partial class Emitter
{
	//--- Types.h: the enums a node or task declares, its machines' among them, and the model's enums, typedefs and structs ---

	private Header Types(NodeDefinition definition)
	{
		Scope ns = Unit(TypesPath(definition), Speller.Space(definition));
		foreach (EnumType type in definition.Enums)
			ns.Add(Enum(ns, type, EnumDoc(definition, type)));
		return ns.Header;
	}

	//What an enum of a node's is: one of its machines' states, commands or phases, or one its file declares.
	private string EnumDoc(NodeDefinition definition, EnumType type)
	{
		foreach (Machine machine in _model.Machines)
		{
			if (type == machine.States)
				return $"The {machine.Name} machine's states.";
			if (type == machine.Commands)
				return $"The commands the {machine.Name} machine acts on, NoCmd when none is pending.";
			if (type == machine.Phases)
				return $"The {machine.Name} machine's phases, None for a state in none.";
		}
		return $"The {type.Name} enum node {definition.Name} declares, which each of its physical nodes shares.";
	}

	//The model's enums, then its typedefs and structs, each after any it names.
	private Header ModelTypes()
	{
		Scope ns = Unit(ModelPath("Types"));
		foreach (EnumType type in _model.Enums)
			ns.Add(Enum(ns, type, $"The {type.Name} enum the model declares, which any node or calc names alone."));

		HashSet<object> written = new();
		void Write(DataType type)
		{
			if (type.Alias != null && written.Add(type.Alias))
			{
				Write(type.Alias.Target);
				ns.Add(ns.Alias(type.Alias.Name, ns.Names.Type(type.Alias.Target), $"The {type.Alias.Name} type the model declares, another name for {type.Alias.Target}."));
			}
			else if (type.Alias == null && type.Struct != null && written.Add(type.Struct))
			{
				foreach (StructMember member in type.Struct.Members)
					Write(member.Type);
				ns.Add(Struct(ns, type.Struct));
			}
		}

		foreach (Typedef alias in _model.Typedefs)
			Write(new DataType(alias));
		foreach (StructType @struct in _model.Structs)
			Write(new DataType(@struct));
		return ns.Header;
	}

	//An enum: its members, and to_str, which names a value from a constexpr table of their names by ordinal.
	private static IEnumerable<Decl> Enum(Scope s, EnumType type, string doc)
	{
		Param value = Param.Of($"const {type.Name}", "value", "The value.");
		yield return new CppEnum(type.Name, type.Members, Doc.Of(doc));
		yield return s.Function("const char*", "to_str", new[] { value }, new Stmt[]
		{
			new Line($"constexpr const char* NAMES[] = {Speller.Braces(type.Members.Select(Speller.Quote))};"),
			new Line($"const uint32_t ordinal = static_cast<uint32_t>({value});"),
			new Return($"ordinal < {type.Members.Count} ? NAMES[ordinal] : \"?\"")
		}, $"Names a {type.Name}.", "The member's name, or ? for a value no member has.", constant: true);
	}

	//A struct of the model's: each member at its default, then Each, which hands Control::Put and its kin the members in a frame's order.
	private static Decl Struct(Scope s, StructType type) => s.Struct(type.Name, $"The {type.Name} struct the model declares, which any node or calc names alone.", members =>
	{
		foreach (StructMember member in type.Members)
			members.Add(new LineDecl($"{members.Names.Element(member.Type)} {member.Name}{Speller.Extents(member.Type)} = {members.Names.Braced(member.Type, member.Default)}"));
		members.Add(Speller.Each(type.Members.Select(i => i.Name), "struct", "member", "a frame packs them"));
	});

	//--- Services.h: an index per service, and a table of each one's name, address, port and whether it is shared memory, which a transport opens ---

	private Header Services()
	{
		Scope ns = Unit(ModelPath("Services"));
		Header h = ns.Header;
		ns.Add(ns.Namespace("Service", "An index per service, which a frame's spec and a node's listens name it by.", indices =>
		{
			foreach (Service service in _model.Services)
				indices.Add(indices.Constant(h.Size, service.Name, service.Index.ToString(), $"The {service.Name} service, {(service.Shared ? "in shared memory" : $"at {service.Endpoint}")}."));
		}));
		IEnumerable<string> entries = _model.Services.Select(i => Speller.Braces(new[] { Speller.Quote(i.Name), Speller.Braces(i.Address.Select(j => j.ToString())), i.Port.ToString(), i.Shared ? "true" : "false", i.Longest.ToString() }));
		string table = _model.Services.Count == 0 ? "{}" : $"{{ {Speller.Braces(entries)} }}";
		ns.Add(ns.Constant(h.Array(h.Service, _model.Services.Count), "SERVICES", table, "Every service's name, address, port, whether it is shared memory and its longest frame, by index."));
		return h;
	}

	//--- Model.h: every node, by count and by name ---

	private Header Index()
	{
		Scope ns = Unit(ModelPath("Model"));
		Header h = ns.Header;
		foreach (Node node in _model.Nodes)
			h.Include(NodePath(node, "Node"));
		ns.Add(ns.Constant(h.Size, "NODE_COUNT", _model.Nodes.Count.ToString(), "How many nodes the model has, which sizes a bus."));
		ns.Add(ns.Constant("const char*", "NODE_NAMES[]", Speller.Braces(_model.Nodes.Select(i => Speller.Quote(i.Name))), "Every node's name, by index."));
		return h;
	}

	//--- RoundTrip.h: a check per message and receiver, and per command: pack values unlike every default, receive them, and compare ---

	private const string TripDoc = "The checks that failed, 0 when every one passed.";

	private Header RoundTrip()
	{
		Scope ns = Unit(ModelPath("RoundTrip"));
		Header h = ns.Header;
		Speller names = ns.Names;
		h.Include(ModelPath("Model"));
		List<string> checks = new();
		foreach (MessageTrip trip in RoundTrips.Messages(_model))
		{
			Message message = trip.Message;
			Node sender = message.Sender;
			Node receiver = trip.Receiver;
			string name = $"RoundTrip_{sender.Name}_{message.Name}_{receiver.Name}";
			checks.Add(name);

			List<Stmt> body = new() { new Line($"{names.Of(sender, "State")} state{{}};"), new Line($"{names.Of(sender, "Inputs")} in{{}};") };
			body.AddRange(trip.Values.Select(i => new Line($"{Speller.Reach(Wired(i.Wire), i.Leaf)} = {names.Literal(i.Leaf.Type, i.Value)};")));
			body.Add(new Line($"{names.Of(sender, "Views")} views = {{ state, in }};"));
			body.Add(new Line($"uint8_t frame[{names.Of(sender, $"{message.Name}::SIZE")}];"));
			body.Add(new Line($"{names.Of(sender, $"Pack{message.Name}")}(frame, views.{message.SendView}, {RoundTrips.Sent}, 0);"));
			body.Add(new Gap());
			body.Add(new Line($"{names.Of(receiver, "State")} out_state{{}};"));
			body.Add(new Line($"{names.Of(receiver, "Inputs")} out{{}};"));
			body.Add(new Line($"{names.Of(receiver, "Views")} out_views = {{ out_state, out }};"));
			body.Add(new Line($"{names.Of(receiver, "Inbox")} inbox{{}};"));
			body.Add(new Line("int failures = 0;"));
			body.Add(Fail($"{names.Of(receiver, "Receive")}(frame, sizeof(frame), {names.Service(message.Service)}, inbox, out_views) != {h.Rx("Accepted")}"));
			body.Add(new Line($"{names.Of(receiver, $"Take{message.From}_{message.Name}")}(inbox, out_views, {RoundTrips.Arrived});"));
			foreach (Wire field in message.Fields)
			{
				//A struct is compared as its own type, since either side may be a struct deriving from it to hold fields beside its members.
				string compared = !field.Type.IsArray && field.Type.Struct != null ? $"Same<{names.Type(field.Type)}>" : "Same";
				body.Add(Fail($"!{h.Wire(compared, $"out.{sender.Name}.{field.Path}", Wired(field))}"));
			}
			string receipt = $"out.{message.Receipt}";
			body.Add(Fail($"{receipt}.count != 1 || {receipt}.time != {RoundTrips.Arrived} || {receipt}.stamp != {RoundTrips.Sent} || !{receipt}.connected"));
			body.AddRange(Report(h, $"RoundTrip: {message} to {receiver.Name}: "));
			ns.Add(ns.Function("int", name, Array.Empty<Param>(), body, $"Packs {message} from values unlike every default and checks {receiver.Name} receives each one.", TripDoc));
		}

		foreach (CommandTrip trip in RoundTrips.Commands(_model))
		{
			Node node = trip.Node;
			Field command = trip.Command;
			string name = $"RoundTrip_{node.Name}_{command.Flat}";
			checks.Add(name);

			List<Stmt> body = new()
			{
				new Line($"{names.Type(command.Type)} value = {names.Literal(command.Type, trip.Value)};"),
				new Line($"uint8_t frame[{Frame.CommandSize}];"),
				new Line(h.Command($"PackCommand<{names.Of(node, $"Command::{command.Flat}")}>", "frame", "value", RoundTrips.Sent.ToString()) + ";"),
				new Gap(),
				new Line($"{names.Of(node, "State")} state{{}};"),
				new Line($"{names.Of(node, "Inputs")} in{{}};"),
				new Line($"{names.Of(node, "Views")} views = {{ state, in }};"),
				new Line($"{names.Of(node, "Inbox")} inbox{{}};"),
				new Line("int failures = 0;"),
				Fail($"{names.Of(node, "Receive")}(frame, sizeof(frame), {names.Service(node.CommandService)}, inbox, views) != {h.Rx("Accepted")}"),
				Fail($"{Access(command)} != value || in.{Node.CommandReceipt}.valid != 1")
			};
			body.AddRange(Report(h, $"RoundTrip: {node.Name}'s {command.Name}: "));
			ns.Add(ns.Function("int", name, Array.Empty<Param>(), body, $"Packs {node.Name}'s {command.Name} command with a value unlike its default and checks {node.Name} takes it.", TripDoc));
		}

		List<Stmt> all = new() { new Line("int failures = 0;") };
		all.AddRange(checks.Select(i => new Line($"failures += {names.Model(i)}();")));
		all.Add(new Return("failures"));
		ns.Add(ns.Function("int", "RoundTrip", Array.Empty<Param>(), all, "Runs every message's and command's round trip.", TripDoc));
		return h;
	}

	//Counts a check that failed.
	private static Stmt Fail(string wrong) => new If(wrong, new Line("failures++;"));

	//Says how many of a trip's checks failed, when any did, and returns the count.
	private static IEnumerable<Stmt> Report(Header h, string what)
	{
		yield return new If("failures != 0",
			new Line(h.Print("PrintText", Speller.Quote(what)) + ";"),
			new Line(h.Print("Print", "failures") + ";"),
			new Line(h.Print("PrintText", Speller.Quote(" checks failed\n")) + ";"));
		yield return new Return("failures");
	}
}
