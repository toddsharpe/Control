using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen.Cpp;

//The header of each file that stands alone, from the file alone: a calc's, a telemetry's or share's, and a commands block's, the same whichever node uses it.
internal sealed partial class Emitter
{
	//A calc's header: views of the fields it reads and writes, what it keeps, its params, and the Init and Run its sources define, each a template on an instance's params when it has any.
	private Header CalcHeader(Calc calc)
	{
		Scope ns = Unit(CalcPath(calc), Speller.Calcs);
		IncludeTypes(ns.Header, calc.Ports.Select(i => i.Type));
		ns.Add(ns.Struct(calc.Name, $"The {calc.Name} calc, which any node may instance, each instance wired to fields of its own.", type =>
		{
			List<Param> run = new();
			List<Param> init = new();
			if (calc.Inputs.Count > 0)
			{
				type.Add(type.Struct("Inputs", $"What {calc.Name} reads, by its own names: each a field another writer owns, a prev one still holding last cycle's value.", view => view.Add(view.View(calc.Inputs.Select(i => i.Slot), false))));
				run.Add(Param.Of("const Inputs&", "in", "The fields it reads."));
				init.Add(Param.Of("const Inputs&", "in", "The fields it reads, as the instances started before it left them."));
			}
			if (calc.Outputs.Count > 0)
			{
				type.Add(type.Struct("Outputs", $"What {calc.Name} writes, by its own names: each the field an instance wires it to, which nothing else can write.", view => view.Add(view.View(calc.Outputs.Select(i => i.Slot), true))));
				run.Add(Param.Of("const Outputs&", "out", "The fields it writes, each holding what it wrote last cycle.", Param.InOut));
				init.Add(Param.Of("const Outputs&", "out", "The fields it writes, each at its default.", Param.InOut));
			}
			if (calc.State.Count > 0)
			{
				type.Add(type.Struct("State", $"What {calc.Name} keeps between cycles, apart for each instance.", record => record.Add(record.Record(calc.State.Select(i => i.Slot)))));
				run.Add(Param.Of("State&", "self", "What it keeps between cycles.", Param.InOut));
				init.Add(Param.Of("State&", "self", "What it keeps between cycles, each at its default.", Param.InOut));
			}

			TypeParam[] values = null;
			string defined = "once for every instance";
			if (calc.Params.Count > 0)
			{
				type.Add(type.Struct("Params", $"The values each instance of {calc.Name} sets, which Init and Run take as their template argument.", record => record.Add(record.Record(calc.Params.Select(i => i.Slot)))));
				values = new[] { new TypeParam("Params param", "param", "The values its instance set, constant where it compiles.") };
				defined = $"as a template on its params and instances by including calc/instances/{calc.Name}.h after it";
			}
			type.Add(type.Declared("void", "Init", init, $"Starts one instance of {calc.Name} before its first cycle, which its sources define {defined}.", values));
			run.Add(CycleParam(type.Header));
			type.Add(type.Declared("void", "Run", run, $"Runs one instance of {calc.Name} one cycle, which its sources define {defined}.", values));
		}));
		return ns.Header;
	}

	//A calc's explicit instantiations: its Init and Run for each set of params the model's instances of it give, which its sources include once they define them. Each names its template and its arguments in full.
	private Header Instances(Calc calc)
	{
		Scope ns = Unit(InstancesPath(calc), Speller.Calcs).Qualified();
		Speller names = ns.Names;
		ns.Header.Include(CalcPath(calc));
		List<string> parts = new();
		if (calc.Inputs.Count > 0)
			parts.Add($"const {names.Calc(calc, "Inputs")}&");
		if (calc.Outputs.Count > 0)
			parts.Add($"const {names.Calc(calc, "Outputs")}&");
		if (calc.State.Count > 0)
			parts.Add($"{names.Calc(calc, "State")}&");

		foreach (CalcUse use in calc.DistinctParams())
		{
			string values = ParamsValue(names, use);
			ns.Add(new LineDecl($"template void {names.Calc(calc, "Init")}<{values}>({string.Join(", ", parts)})"));
			ns.Add(new LineDecl($"template void {names.Calc(calc, "Run")}<{values}>({string.Join(", ", parts.Append($"const {ns.Header.Cycle}&"))})"));
		}
		return ns.Header;
	}

	//A telemetry's or share's header, from its file alone: its frame's schema, hash, size and period, a struct of its devices, which Control::Put packs or a node-task triple buffer holds, and the views a sender packs it from and a receiver unpacks it into.
	private Header MessageHeader(MessageDefinition definition)
	{
		Scope ns = Unit(MessagePath(definition.Name), Speller.Messages);
		Header h = ns.Header;
		IncludeTypes(h, definition.Devices.Select(i => i.Type));

		List<string> stream = new();
		for (int i = 0; i < definition.Stream.Length; i += 16)
			stream.Add(string.Join(", ", definition.Stream.Skip(i).Take(16).Select(b => $"0x{b:x2}")));

		string what = definition.Telemetry ? $"telemetry, which each node listing it sends on {definition.Service}" : definition.LinkName == null
			? "share, which goes from each sender to each node its share_tx steps name, on the service named for the two, <sender>_to_<receiver>"
			: $"share, which goes from each sender to each node its share_tx steps name, over its {definition.LinkName} link, on the service named for the three, <sender>_to_<receiver>_{definition.LinkName}";
		ns.Add(ns.Struct(definition.Name, $"The {definition.Name} {what}, every {definition.Period} ns{Schedule(definition.Phase, definition.Gates, "its sender's ")}.", type =>
		{
			type.Add(type.Constant("const char*", "NAME", Speller.Quote(definition.Name)));
			type.Add(type.Constant("const char*", "SCHEMA_TEXT", Speller.Quote(definition.Schema)));
			type.Add(new RowsDecl($"{type.Constexpr} uint8_t SCHEMA[]", stream, null, false));
			type.Add(type.Constant(h.Hash, "HASH", Speller.Braces(definition.Hash.Select(i => $"0x{i:x2}"))));
			type.Add(type.Constant("uint16_t", "FRAGMENTS", definition.Fragments.ToString()));
			type.Add(type.Constant(h.Size, "SIZE", definition.FrameSize.ToString()));
			type.Add(type.Constant(h.Nano, "PERIOD", definition.Period.ToString()));
			type.Add(type.Constant(h.Nano, "PHASE", definition.Phase.ToString()));
			string payload = type.Names.Message(definition.Name, "Payload");
			type.Add(type.Struct("Payload", "The devices the frame carries, each at its default, and where each is, which Control::Put and its kin go by in the frame's order.", record =>
			{
				record.Add(record.Record(definition.PayloadSlots()));
				record.Add(record.Constant(h.Size, "BOOLS", definition.Bools.ToString(), "The bools it carries after every other device, which a frame packs eight to a byte."));
				record.Add(record.Alias("members_t", Args.Rows(h.Named("Wire", "Devices"), definition.Devices.Select(i => h.Place("At", record.Names.Steps(payload, definition.PayloadSlots(), i.Name, out _).ToArray()))), "Where each device is, in a frame's order."));
			}));
			List<Slot> sent = definition.SendSlots();
			type.Add(type.Alias("Inputs", h.Positional(sent.Select(i => type.Names.Type(i.Type)), false), $"What a sender reads to send {definition.Name}, by place: each part of its devices{(definition.Gates.Count > 0 ? ", then each gate apart from them" : "")}, a field another writer owns."));
			type.Add(type.Alias("Outputs", h.Positional(definition.TakeSlots().Select(i => type.Names.Type(i.Type)), true), $"What a receiver writes taking {definition.Name}, by place: each part of its devices, then the receipt counting it in, the field a receiver wires it to, which nothing else can write."));
			string Parts(bool send) => Args.Rows(h.Named("Message", "Parts"), definition.Parts(send).Select(i =>
			{
				IEnumerable<string> path = type.Names.Steps(payload, definition.PayloadSlots(), i.Name, out _);
				return i.Bit < 0 ? h.Message("Part", path.Prepend(i.Offset.ToString()).ToArray()) : h.Message("Bit", path.Prepend(i.Bit.ToString()).Prepend(i.Offset.ToString()).ToArray());
			}));
			string send = Parts(true), take = Parts(false);
			type.Add(type.Alias("send_t", send, "The parts a sender's view reaches, in its order: where each starts in the frame and where it is in the payload."));
			type.Add(type.Alias("take_t", take == send ? "send_t" : take, "The parts a receiver's view reaches, in its order."));
			type.Add(type.Alias("gates_t", h.Message("Gates", definition.Gates.Select(i => sent.FindIndex(j => j.Name == i).ToString()).ToArray()), "Where a sender's view holds each gate, which the message goes only while true."));
		}));
		ns.Add(h.WireSize(ns.Names.Message(definition.Name, "Payload"), definition.PayloadSize));
		return h;
	}

	//A commands block's header, from its file alone: a tag per command, naming it, its type and the CRC-32 its frames carry, which each node taking them adds its own name and service to, and the view a node takes them into.
	private Header CommandHeader(CommandBlock block)
	{
		Scope ns = Unit(CommandPath(block), Speller.Commands);
		IncludeTypes(ns.Header, block.Commands.Select(i => i.Type));
		ns.Add(ns.Namespace(block.Name, $"The {block.Name} commands, which the operator sends on {block.Service} to each node taking them.", tags =>
		{
			foreach (Command command in block.Commands)
			{
				tags.Add(tags.Struct(command.Flat, $"The {command.Name} command.", tag =>
				{
					tag.Add(tag.Alias("type", tag.Names.Type(command.Type)));
					tag.Add(tag.Constant("const char*", "NAME", Speller.Quote(command.Name)));
					tag.Add(tag.Constant("uint32_t", "HASH", $"{command.Hash}u"));
				}));
			}
			tags.Add(tags.Alias("Outputs", tags.Header.Positional(block.Slots().Select(i => tags.Names.Full.Type(i.Type)), true), $"What a node writes taking {block.Name}, by place: each command, then the receipt counting each in, valid or not, the field the node wires it to, which nothing else can write."));
		}));
		return ns.Header;
	}
}
