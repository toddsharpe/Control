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

	//An enum: its members, and in the runtime's namespace their names by ordinal, which Control::to_str names a value from.
	private static Decl Enum(Scope s, EnumType type, string doc)
	{
		Header h = s.Header;
		string full = s.Names.Full.Enum(type);
		h.Tail.Add(new CppStruct(h.EnumNames(full), new Decl[]
		{
			new LineDecl($"static constexpr const char* NAMES[] = {Speller.Braces(type.Members.Select(Speller.Quote))}")
		}, Doc.Of($"The names of {type.Name}'s members, by ordinal."), Template: "template <>"));
		return new CppEnum(type.Name, type.Members, Doc.Of(doc));
	}

	//A struct of the model's: each member at its default, then its members in a frame's order, which Control::Put and its kin go by.
	private static Decl Struct(Scope s, StructType type) => s.Struct(type.Name, $"The {type.Name} struct the model declares, which any node or calc names alone.", members =>
	{
		foreach (StructMember member in type.Members)
			members.Add(new LineDecl($"{members.Names.Element(member.Type)} {member.Name}{Speller.Extents(member.Type)} = {members.Names.Braced(member.Type, member.Default)}"));
		members.Add(members.Alias("members_t", members.Header.Members("Members", type.Members.Select(i => $"&{members.Names.Model(type.Name)}::{i.Name}").ToArray()), "Its members, in a frame's order."));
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

	//--- RoundTrip.h: a check per message and receiver, and per command, as data: values unlike every default, where each goes and what is compared once it has been packed and received ---

	private Header RoundTrip()
	{
		Scope ns = Unit(ModelPath("RoundTrip"));
		Header h = ns.Header;
		Speller names = ns.Names;
		h.Include(ModelPath("Model"));
		List<string> trips = new() { RoundTrips.Sent.ToString(), RoundTrips.Arrived.ToString() };
		foreach (MessageTrip trip in RoundTrips.Messages(_model))
		{
			Message message = trip.Message;
			Node sender = message.Sender;
			Node receiver = trip.Receiver;
			trips.Add(Args.Rows(h.Named("Trip", "MessageTrip"), new[]
			{
				names.Of(sender, "Node"),
				names.Of(receiver, "Node"),
				names.Of(sender, message.Name),
				"&" + names.Of(sender, $"Views::{message.SendView}"),
				"&" + names.Of(receiver, $"Views::{message.TakeView}"),
				"&" + names.Of(receiver, $"Inbox::{message.From}_{message.Name}"),
				names.Service(message.ServiceTo(receiver)),
				Args.Rows(h.Named("Trip", "Values"), trip.Values.Select(i => h.Trip("Value", Place(ns, sender, i.Wire, i.Leaf), names.Literal(i.Leaf.Type, i.Value)))),
				Args.Rows(h.Named("Trip", "Pairs"), message.Fields.Select(i => h.Trip("Pair", names.Type(i.Type), Place(ns, receiver, true, $"{sender.Name}.{i.Path}"), Place(ns, sender, i)))),
				Place(ns, receiver, true, message.Receipt)
			}));
		}

		foreach (CommandTrip trip in RoundTrips.Commands(_model))
		{
			Node node = trip.Node;
			Field command = trip.Command;
			trips.Add(h.Trip("CommandTrip", names.Of(node, "Node"), names.Of(node, $"Command::{command.Flat}"), names.Literal(command.Type, trip.Value), Place(ns, node, new Wire(command)), Place(ns, node, true, $"{Node.CommandReceipt}.valid")));
		}

		ns.Add(ns.Alias("RoundTrips", Args.Rows(h.Named("Trip", "Trips"), trips), "Every message's and command's round trip, each packed from values unlike every default, received and compared, with when it is sent and when it arrives."));
		return h;
	}

	//--- Places: a field, a member of one or a leaf of either, as the path the runtime reaches it by ---

	//A place in a node's own fields or its inputs, by its dotted name, then any indices and the hops to a leaf.
	private static string Place(Scope s, Node node, bool inputs, string path, IReadOnlyList<int> indices = null, Leaf leaf = null)
	{
		List<string> steps = s.Names.Steps(s.Names.Of(node, inputs ? "Inputs" : "State"), (inputs ? node.Inputs : node.Own).Select(AsSlot), path, out DataType type);
		if (indices is { Count: > 0 })
		{
			steps.AddRange(indices.Select(i => i.ToString()));
			type = type.Element;
		}
		if (leaf != null)
			steps.AddRange(s.Names.Steps(type, leaf.Hops));
		return s.Header.Place("At", steps.ToArray());
	}

	//The place a wire reads or writes, or a leaf of it.
	private static string Place(Scope s, Node node, Wire wire, Leaf leaf = null) => Place(s, node, wire.Field.InInputs, wire.Path, wire.Indices, leaf);
}
