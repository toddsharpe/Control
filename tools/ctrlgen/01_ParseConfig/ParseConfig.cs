using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class ParseConfig
	{
		public static readonly string[] Importable = ["svc", "const", "type", "enum", "node", "task"];

		public static T Read<T>(string path, string display, Errors errors, Func<Reader, T> read) where T : class
		{
			try
			{
				return read(new Reader(Yaml.Load(File.ReadAllText(path), display), display, errors));
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				errors.Add(new Source(display, 1), $"this file cannot be read: {e.Message}");
			}
			catch (YamlError e)
			{
				errors.Add(e.At, e.Message);
			}
			catch (Abandoned)
			{
			}
			return null;
		}

		private sealed class Abandoned : Exception;

		public sealed class Reader(YamlMap root, string file, Errors errors)
		{
			public Vehicle Vehicle()
			{
				YamlMap p = Root("a vehicle manifest", "vehicle", "nodes");
				Text name = Need(p, "vehicle", "a vehicle manifest", "the vehicle's name");
				return new Vehicle(name, List(p, "nodes", "a manifest's nodes", Entry), Imports(), root.At);
			}

			public Node Node()
			{
				if (root.Has("period"))
					Fail(root.Where("period"), "a node's period goes under its cycle, as cycle: { period: 10_000_000 }");
				YamlMap p = Root("a node", "name", "cycle", "commands", "tasks", "enums", "share_rx", "dispatch", "share_tx", "telemetry");
				Text name = Named(p, "a node", "node");
				Demand(p, "cycle", "a node");
				YamlMap cycle = Props(p.Get("cycle"), "a node's cycle", "period", "spin");
				Text period = Need(cycle, "period", "a node's cycle", "its period");
				Text spin = Opt(cycle, "spin", "true to spin until each cycle starts, or false to sleep");
				if (!p.Has("commands"))
					Fail(p.At, $"a node needs 'commands', as commands: {name.Value}_commands; every node takes exactly one command set");
				Text commands = Scalar(p.Get("commands"), "the name of the one command set it takes");
				List<Text> tasks = List(p, "tasks", "the tasks a node runs beside it", i => Scalar(i, "a task's name"));
				List<Enumeration> enums = List(p, "enums", "a node's enums", NodeEnum);
				return new Node(name, period, spin, commands, tasks, enums, Steps(p, "a node"), Imports(), root.At);
			}

			public NodeTask Task()
			{
				if (root.Has("telemetry"))
					Fail(root.Where("telemetry"), "a task sends no telemetry; its node does");
				if (root.Has("commands"))
					Fail(root.Where("commands"), "a task takes no commands; its node does");
				YamlMap p = Root("a task", "name", "period", "enums", "share_rx", "dispatch", "share_tx");
				Text name = Named(p, "a task", "task");
				Text period = Need(p, "period", "a task", "its period");
				List<Enumeration> enums = List(p, "enums", "a task's enums", NodeEnum);
				return new NodeTask(name, period, enums, Steps(p, "a task"), Imports(), root.At);
			}

			public ServicesFile Services()
			{
				YamlMap p = Root("a services file", "services");
				Demand(p, "services", "a services file");
				return new ServicesFile(List(p, "services", "services", Service), Imports(), root.At);
			}

			public ConstantsFile Constants()
			{
				YamlMap p = Root("a constants file", "constants");
				Demand(p, "constants", "a constants file");
				return new ConstantsFile(Constants(p), Imports(), root.At);
			}

			public TypesFile Types()
			{
				YamlMap p = Root("a types file", "types");
				Demand(p, "types", "a types file");
				List<Typedef> types = Named(p.Get("types"), p.Where("types"), "types are a mapping of each name to the type it stands for", (name, value) => new Typedef(Name(name, "a typedef"), Scalar(value, "a type")));
				return new TypesFile(types, Imports(), root.At);
			}

			public Enumeration Enum()
			{
				YamlMap p = Root("an enum", "name", "members");
				Text name = Named(p, "an enum", "enum");
				return new Enumeration(name, Members(p, name), Imports(), root.At);
			}

			public DeviceList Devices()
			{
				YamlMap p = Root("a device list", "name", "devices");
				Text name = Named(p, "a device list", "devices");
				Demand(p, "devices", "a device list");
				return new DeviceList(name, List(p, "devices", "its devices", DeviceItem), Imports(), root.At);
			}

			public Telemetry Telemetry()
			{
				YamlMap p = Root("a telemetry", "name", "period", "sample_period", "phase", "service", "gates", "devices");
				Text name = Named(p, "a telemetry", "telem");
				Text period = Need(p, "period", "a telemetry", "its period");
				Text sample = Opt(p, "sample_period", "the time between the samples a frame carries");
				Text phase = Opt(p, "phase", "its phase");
				Text service = Need(p, "service", "a telemetry", "the service it goes on");
				return new Telemetry(name, period, sample, phase, service, Gates(p), List(p, "devices", "its devices", DeviceItem), Imports(), root.At);
			}

			public Share Share()
			{
				YamlMap p = Root("a share", "name", "period", "phase", "link", "gates", "devices");
				Text name = Named(p, "a share", "share");
				Text period = Need(p, "period", "a share", "its period");
				Text phase = Opt(p, "phase", "its phase");
				Text link = Opt(p, "link", "the link it goes over");
				return new Share(name, period, phase, link, Gates(p), List(p, "devices", "its devices", DeviceItem), Imports(), root.At);
			}

			public CommandSet Commands()
			{
				YamlMap p = Root("a command set", "name", "service", "commands");
				Text name = Named(p, "a command set", "commands", true);
				Text service = Need(p, "service", "a command set", "the service they go on");
				return new CommandSet(name, service, Fields(p, "commands", "its commands", "a command"), Imports(), root.At);
			}

			public Machine Machine()
			{
				YamlMap p = Root("a machine", "name", "trace", "inputs", "outputs", "triggers", "states", "phases");
				Text name = Named(p, "a machine", "sm");
				Text trace = Opt(p, "trace", "trace, true or false");
				List<Field> inputs = Fields(p, "inputs", "its inputs", "an input");
				List<Field> outputs = Fields(p, "outputs", "its outputs", "an output");
				List<Trigger> triggers = List(p, "triggers", "its triggers", Trigger);
				List<State> states = List(p, "states", "its states", State);
				List<Phase> phases = !p.Has("phases") ? [] : Named(p.Get("phases"), p.Where("phases"), "its phases are a mapping of each phase to the blocks it enables",
					(phase, blocks) => new Phase(Name(phase, "a phase"), Items(blocks, phase.At, $"phase {phase.Value}'s blocks").Select(i => Scalar(i, "a block's name")).ToList()));
				return new Machine(name, trace, inputs, outputs, triggers, states, phases, Imports(), root.At);
			}

			public AlarmSet Alarms()
			{
				YamlMap p = Root("an alarm file", "name", "constants", "alarms");
				Text name = Named(p, "an alarm file", "alarms", true);
				return new AlarmSet(name, p.Has("constants") ? Constants(p) : [], List(p, "alarms", "its alarms", Alarm), Imports(), root.At);
			}

			private List<Constant> Constants(YamlMap p) =>
				Named(p.Get("constants"), p.Where("constants"), "constants are a mapping of each name to its value", (name, value) => new Constant(Name(name, "a constant"), Scalar(value, $"constant '{name.Value}'")));

			private Alarm Alarm(object item)
			{
				YamlMap p = Props(item, "an alarm", "name", "when_all", "when_1");
				Text name = Need(p, "name", "an alarm", "the alarm's name");
				if (Spelling.Reserved(name.Value))
					Name(name, "an alarm");
				if (p.Has("when_all") && p.Has("when_1"))
					Fail(p.Where("when_1"), $"alarm {name.Value} has when_all and when_1 both; an alarm takes one of them");
				List<AlarmCondition> Conditions(string key) => !p.Has(key) ? null : List(p, key, $"alarm {name.Value}'s conditions", AlarmCondition);
				List<AlarmCondition> all = Conditions("when_all");
				List<AlarmCondition> one = Conditions("when_1");
				if ((all ?? one ?? []).Count == 0)
					Fail(p.At, $"alarm {name.Value} has no conditions; it takes when_all, every one holding, or when_1, any one holding");
				return new Alarm(name, all, one, p.At);
			}

			private AlarmCondition AlarmCondition(object item)
			{
				YamlMap p = Props(item, "an alarm's condition", "T", "value1", "op", "value2", "persistence");
				foreach (string key in (string[])["value1", "value2"])
				{
					if (!p.Has(key))
						Fail(p.At, $"an alarm's condition compares value1 with value2, each a channel or a value; it has no {key}");
				}
				Text type = Need(p, "T", "an alarm's condition", "the type both its values take: bool, u8 to u64, i8 to i64, f32, f64, a typedef or an enum");
				Text op = Need(p, "op", "an alarm's condition", "its operation: gt, gte, lt, lte, eq or ne");
				Text persistence = Need(p, "persistence", "an alarm's condition", "its persistence, the cycles it holds before it counts, 1 or more");
				return new AlarmCondition(type, ValueOf(p.Get("value1"), p.Where("value1"), "a channel or a value"), op, ValueOf(p.Get("value2"), p.Where("value2"), "a channel or a value"), persistence, p.At);
			}

			public BlockDefinition Block()
			{
				YamlMap p = Root("a block", "name", "types", "params", "inputs", "outputs", "state");
				Text name = Named(p, "a block", "block");
				List<Text> types = List(p, "types", "its types", i => Name(Scalar(i, "a type's name, as T"), "a block's type"));
				List<Param> parameters = List(p, "params", "its params", Param);
				List<Input> inputs = List(p, "inputs", "its inputs", Input);
				return new BlockDefinition(name, types, parameters, inputs, Fields(p, "outputs", "its outputs", "an output"), Fields(p, "state", "its state", "a state"), Imports(), root.At);
			}

			private Entry Entry(object item)
			{
				YamlMap p = Props(item, "a manifest's node", "node", "name", "overrides", "share_rx", "dispatch", "share_tx", "telemetry");
				Text node = Need(p, "node", "a manifest's node", "the node the physical node is");
				Text name = Need(p, "name", "a manifest's node", "the physical node's name");
				if (Spelling.Reserved(name.Value))
					Name(name, "a physical node");
				List<Override> overrides = !p.Has("overrides") ? [] : Named(p.Get("overrides"), p.Where("overrides"), "overrides are a mapping of blocks, each to its binds",
					(instance, binds) => new Override(instance, Binds(binds, instance.At, $"the overrides of {instance.Value} are a mapping of its locals, each to a field or a value")));
				return new Entry(node, name, overrides, Steps(p, "a manifest's node"), p.At);
			}

			private Steps Steps(YamlMap p, string holder) => new(Shares(p, "share_rx", holder), Dispatch(p, holder), Shares(p, "share_tx", holder), List<Block>(p, "telemetry", $"{holder}'s telemetry", item =>
			{
				Text telemetry = Scalar(item, "a telemetry's name");
				return new TelemetryBlock(telemetry, telemetry.At);
			}));

			private List<Block> Shares(YamlMap p, string kind, string holder) => List<Block>(p, kind, $"{holder}'s {kind}", item =>
			{
				if (item is Text lone)
					Fail(lone.At, $"'{lone.Value}': a {kind} entry names the node on the other end and the share, as {{ node: pad1, share: {lone.Value} }}");
				YamlMap route = Props(item, "a share entry", "node", "share");
				if (route.Get("node") is YamlList)
					Fail(route.Where("node"), $"a {kind} entry names one node; a share with two nodes is two entries");
				Text node = Need(route, "node", $"a {kind} entry", "the node on the other end");
				Text share = Need(route, "share", $"a {kind} entry", "a share's name");
				return kind == "share_tx" ? new ShareTx(node, share, route.At) : new ShareRx(node, share, route.At);
			});

			private List<Block> Dispatch(YamlMap p, string holder) => List<Block>(p, "dispatch", "a node's dispatch", item =>
			{
				foreach (string kind in (string[])["share_rx", "share_tx", "telemetry"])
				{
					if (item is YamlMap listed && listed.Has(kind))
						Fail(listed.Where(kind), kind == "telemetry" && holder == "a task" ? "a task sends no telemetry; its node does"
							: $"'{kind}' is no block of a dispatch; {holder}'s {kind} is a list of its own beside its dispatch, {(kind == "share_rx" ? "taken before it runs" : "sent after it runs")}");
				}
				if (item is YamlMap taking && taking.Has("commands"))
					Fail(taking.Where("commands"), holder == "a task" ? "a task takes no commands; its node does"
						: $"'commands' is no block of a dispatch; the one command set a node takes is a key of its file beside its dispatch, as commands: {(taking.Get("commands") as Text)?.Value ?? "fc_commands"}");
				YamlMap block = Props(item, "a dispatch's block", "machine", "block", "name", "types", "bind", "alarms");
				if (block.Has("alarms"))
				{
					if (block.Entries.Count > 1)
						Fail(block.At, $"a dispatch's block does one thing, so an alarms block names alarms alone, not with {string.Join(" and ", block.Entries.Select(i => i.Key.Value).Where(i => i != "alarms"))}");
					return new AlarmsBlock(Need(block, "alarms", "an alarms block", "the alarm file's name"), block.At);
				}
				if (block.Has("machine"))
				{
					if (holder == "a manifest's node")
						Fail(block.At, "a manifest's node adds blocks to its node's dispatch, but no machine; the machines a node runs are its file's");
					Text machine = Need(block, "machine", "a dispatch's block", "the machine's name");
					if (block.Has("bind"))
						Fail(block.Where("bind"), $"machine {machine.Value}'s outputs are its own fields, {machine.Value}.<output>, so its block binds nothing; a block reads one by binding an input to it");
					if (block.Entries.Count > 1)
						Fail(block.At, $"a dispatch's block does one thing, so a machine block names machine alone, not with {string.Join(" and ", block.Entries.Select(i => i.Key.Value).Where(i => i != "machine"))}");
					return new MachineBlock(machine, block.At);
				}
				if (!block.Has("block"))
					Fail(block.At, "a dispatch's block is machine: <Machine>, block: <Block> with its name and bind, or alarms: <Alarms>");
				Text definition = Need(block, "block", "a dispatch's block", "the block's name");
				Text name = Opt(block, "name", "its name");
				if (name != null)
					Name(name, "a block");
				List<TypeArg> types = !block.Has("types") ? [] : Named(block.Get("types"), block.Where("types"), $"the types {(name ?? definition).Value} is given are a mapping of each of its definition's types to a type, as T: f32",
					(type, given) => new TypeArg(type, Scalar(given, "a type")));
				List<Bind> binds = block.Has("bind") ? Binds(block.Get("bind"), block.Where("bind"), $"what {(name ?? definition).Value} binds is a mapping of its locals, each to a field or a value") : [];
				return new DefinedBlock(definition, name, types, binds, block.At);
			});

			private List<Bind> Binds(object node, Source at, string mapping) => Named(node, at, mapping, (local, value) => new Bind(local, ValueOf(value, local.At, "a field or a value")));

			private Enumeration NodeEnum(object item)
			{
				YamlMap p = Props(item, "a node's enum", "name", "members");
				Text name = Name(Need(p, "name", "a node's enum", "the enum's name"), "an enum");
				return new Enumeration(name, Members(p, name), [], p.At);
			}

			private List<Text> Members(YamlMap p, Text name) => List(p, "members", $"enum {name.Value}'s members", i => Name(Scalar(i, "an enum member"), "an enum's member", member: true));

			private Service Service(object item)
			{
				YamlMap p = Props(item, "a service", "name", "address", "port", "max", "local", "limit");
				Text name = Name(Need(p, "name", "a service", "a service's name"), "a service");
				return new Service(name, Opt(p, "address", "an IPv4 address such as 239.255.47.1"), Opt(p, "port", "a port"), Opt(p, "max", "the most bytes a frame on it may have"),
					Opt(p, "local", "local, true or false"), Opt(p, "limit", $"service {name.Value}'s limit"), p.At);
			}

			private DeviceItem DeviceItem(object item)
			{
				if (item is YamlMap map && map.Has("include"))
				{
					YamlMap included = Props(item, "an included device list", "include");
					return new DeviceInclude(Need(included, "include", "an included device list", "the device list's name"), included.At);
				}
				YamlMap p = Props(item, "a device", "name", "type");
				Text name = Need(p, "name", "a device", "the device's name");
				if (name.Value.Contains('*'))
					Fail(name.At, $"'{name.Value}': a telemetry or share names each field it carries, so write the fields out");
				Name(name, "a device", true);
				if (!p.Has("type"))
					Fail(p.At, $"device '{name.Value}' has no type; a telemetry or share gives each device its type and name, so the file stands alone");
				return new Device(name, Need(p, "type", "a device", "a type"), p.At);
			}

			private List<Text> Gates(YamlMap p) => List(p, "gates", "its gates", i => Scalar(i, "a gate, a bool field of its sender"));

			private List<Field> Fields(YamlMap p, string key, string list, string what) => List(p, key, list, item =>
			{
				YamlMap f = Props(item, what, "name", "type", "default");
				Text name = Name(Need(f, "name", what, $"{what}'s name"), what, true);
				if (f.Has("default"))
					Fail(f.Where("default"), $"'{name.Value}' takes no default: a field starts at zero, and what writes it sets anything else");
				return new Field(name, Need(f, "type", what, "a type"), f.At);
			});

			private Param Param(object item)
			{
				YamlMap p = Props(item, "a param", "name", "type", "default");
				Text name = Name(Need(p, "name", "a param", "the param's name"), "a param", member: true);
				Text type = Need(p, "type", "a param", "a type");
				return new Param(name, type, p.Has("default") ? ValueOf(p.Get("default"), p.Where("default"), "a value") : null, p.At);
			}

			private Input Input(object item)
			{
				YamlMap p = Props(item, "an input", "name", "type", "prev", "default");
				Text name = Name(Need(p, "name", "an input", "the input's name"), "an input", true);
				if (p.Has("default"))
					Fail(p.Where("default"), $"'{name.Value}' is read from the field another writer owns, so an input takes no default");
				return new Input(name, Need(p, "type", "an input", "a type"), Opt(p, "prev", "prev, true or false"), p.At);
			}

			private Trigger Trigger(object item)
			{
				YamlMap p = Props(item, "a trigger", "name", "command", "when_all", "when_1", "when");
				Text name = Need(p, "name", "a trigger", "the trigger's name");
				Text command = Capitals(Name(Need(p, "command", "a trigger", "the command it raises"), "a command", member: true), "a command");
				if (p.Has("when"))
					Fail(p.Where("when"), $"trigger {name.Value}'s conditions are when_all, every one holding, or when_1, any one holding; 'when' is neither");
				if (p.Has("when_all") && p.Has("when_1"))
					Fail(p.Where("when_1"), $"trigger {name.Value} has when_all and when_1 both; a trigger takes one of them");
				List<Text> Conditions(string key) => !p.Has(key) ? null : List(p, key, $"trigger {name.Value}'s conditions", i => Scalar(i, "a condition such as cmd.arm == true"));
				List<Text> all = Conditions("when_all");
				List<Text> one = Conditions("when_1");
				if ((all ?? one ?? []).Count == 0)
					Fail(p.At, $"trigger {name.Value} has no conditions; a command nothing waits for is a timeout of its state's sequence, as {{ time: 0, timeout: {command.Value} }}");
				return new Trigger(name, command, all, one, p.At);
			}

			private State State(object item)
			{
				YamlMap p = Props(item, "a state", "name", "phase", "transitions", "sequence");
				Text name = Capitals(Name(Need(p, "name", "a state", "the state's name"), "a state", member: true), "a state");
				Text phase = Opt(p, "phase", "the state's phase");
				List<Transition> transitions = !p.Has("transitions") ? [] : Named(p.Get("transitions"), p.Where("transitions"), $"state {name.Value}'s transitions are a mapping of each command to the state it moves to",
					(command, target) => new Transition(Capitals(Name(command, "a command", member: true), "a command"), Capitals(Scalar(target, "the state it moves to"), "a state")));
				return new State(name, phase, transitions, List(p, "sequence", $"state {name.Value}'s sequence", SequenceEntry), p.At);
			}

			private SequenceEntry SequenceEntry(object item)
			{
				YamlMap p = Props(item, "a sequence's entry", "time", "set", "timeout");
				Text time = Need(p, "time", "a sequence's entry", "its time");
				if (!p.Has("set") && !p.Has("timeout"))
					Fail(p.At, "a sequence's entry sets outputs at its time, or ends the state with a timeout");
				List<Set> sets = !p.Has("set") ? [] : Named(p.Get("set"), p.Where("set"), "the outputs it sets are a mapping of each output to its value", (output, value) => new Set(output, ValueOf(value, output.At, "a value")));
				Text timeout = Opt(p, "timeout", "the command the timeout raises");
				if (timeout != null)
					Capitals(Name(timeout, "a command", member: true), "a command");
				return new SequenceEntry(time, sets, timeout, p.At);
			}

			private List<Text> Imports() => List(root, "imports", "its imports", item =>
			{
				Text import = Scalar(item, "a file to import, as rocket_const");
				int split = import.Value.LastIndexOf('_');
				if (split < 1 || Array.IndexOf(Importable, import.Value[(split + 1)..]) < 0)
					Fail(import.At, $"'{import.Value}' is no file to import: an import is a services, constants, types, enum, node or task file, named by its name and kind, as rocket_const or fc_node");
				return import;
			});

			private YamlMap Root(string what, params string[] keys) => Props(root, what, [.. keys, "imports"]);

			private YamlMap Props(object node, string what, params string[] keys)
			{
				string listed = string.Join(", ", keys);
				if (node is not YamlMap map)
				{
					Fail(At(node), $"{what} is a mapping of named properties: {listed}");
					return null;
				}
				foreach ((Text key, object _) in map.Entries)
				{
					if (Array.IndexOf(keys, key.Value) < 0)
						errors.Add(key.At, $"'{key.Value}' is not one of {what}'s properties: {listed}");
				}
				return map;
			}

			private void Demand(YamlMap p, string key, string what)
			{
				if (!p.Has(key))
					Fail(p.At, $"{what} needs '{key}'");
			}

			private Text Need(YamlMap p, string key, string what, string expected)
			{
				Demand(p, key, what);
				return Scalar(p.Get(key), expected);
			}

			private Text Opt(YamlMap p, string key, string expected) => p.Has(key) ? Scalar(p.Get(key), expected) : null;

			private Text Named(YamlMap p, string what, string kind, bool whole = false)
			{
				Text name = Need(p, "name", what, "its name");
				string fileName = Path.GetFileName(file);
				string suffix = $"_{kind}.yaml";
				if (!fileName.EndsWith(suffix) || fileName.Length == suffix.Length)
					Fail(p.At, $"{what} file is named <name>{suffix}");
				string stem = whole ? fileName[..^".yaml".Length] : fileName[..^suffix.Length];
				if (name.Value != stem)
					errors.Add(name.At, $"'{name.Value}' is not its file's name; {fileName} defines {stem}, since a file is found by the name it defines");
				return Name(name with { Value = stem }, what);
			}

			private Text Name(Text name, string what, bool dotted = false, bool member = false)
			{
				string[] parts = dotted ? name.Value.Split('.') : [name.Value];
				string fault = parts.Select((i, at) => Spelling.Fault(i, dotted || member) ?? (at < parts.Length - 1 ? Spelling.Group(i) : null)).FirstOrDefault(i => i != null);
				if (fault != null)
					errors.Add(name.At, $"'{name.Value}' cannot name {what}: {fault}{(dotted && name.Value.Contains('.') ? ", and a field's name is such names joined by dots" : "")}");
				return name;
			}

			private Text Capitals(Text name, string what)
			{
				if (name != null && name.Value != name.Value.ToUpperInvariant())
					errors.Add(name.At, $"'{name.Value}' cannot name {what}: a machine's states and commands are written in capitals, as {name.Value.ToUpperInvariant()}");
				return name;
			}

			private Text Scalar(object node, string expected)
			{
				if (node is not Text { Value.Length: > 0 } text)
				{
					Fail(At(node), $"expected {expected}");
					return null;
				}
				return text;
			}

			private Value ValueOf(object node, Source at, string what)
			{
				if (node is YamlList list)
					return new Value(null, list.Items.Select(i => ValueOf(i, list.At, what)).ToList(), list.At);
				if (node is not Text { Value.Length: > 0 } text)
				{
					Fail(node is Text empty ? empty.At : at, $"expected {what}, or a list of them");
					return null;
				}
				return new Value(text, null, text.At);
			}

			private List<T> List<T>(YamlMap p, string key, string what, Func<object, T> read)
			{
				List<T> results = [];
				if (!p.Has(key))
					return results;
				foreach (object item in Items(p.Get(key), p.Where(key), what))
				{
					try
					{
						results.Add(read(item));
					}
					catch (Abandoned)
					{
					}
				}
				return results;
			}

			private List<object> Items(object node, Source at, string what)
			{
				switch (node)
				{
					case YamlList list:
						return list.Items;
					case Text { Value.Length: > 0 }:
						return [node];
					case Text:
						return [];
					default:
						Fail(at, $"{what} is a list");
						return null;
				}
			}

			private List<T> Named<T>(object node, Source at, string mapping, Func<Text, object, T> read)
			{
				if (node is not YamlMap map)
				{
					Fail(node is YamlList or Text ? At(node) : at, mapping);
					return null;
				}
				List<T> results = [];
				foreach ((Text key, object value) in map.Entries)
				{
					if (key.Value.Length == 0)
					{
						errors.Add(key.At, "a name may not be empty");
						continue;
					}
					try
					{
						results.Add(read(key, value));
					}
					catch (Abandoned)
					{
					}
				}
				return results;
			}

			private Source At(object node) => node switch
			{
				Text text => text.At,
				YamlList list => list.At,
				YamlMap map => map.At,
				_ => root.At
			};

			private void Fail(Source at, string message)
			{
				errors.Add(at, message);
				throw new Abandoned();
			}
		}
	}
}
