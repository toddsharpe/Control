using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ctrlgen;

//What a property's value is: a scalar of one kind, a list or a mapping of them, or a mapping of named properties, which the JSON Schema an editor checks a model file against spells.
public abstract record Form
{
	public abstract JsonObject Schema();
}

//One scalar: a name, an expression, a type, a flag, a count, an address, a limit, or any value at all.
public sealed record ScalarForm(string Kind) : Form
{
	public override JsonObject Schema() => Kind switch
	{
		"name" => new JsonObject { ["type"] = "string" },
		"type" => new JsonObject { ["type"] = "string" },
		"flag" => new JsonObject { ["type"] = "boolean" },
		"count" => new JsonObject { ["type"] = "integer" },
		"expression" => new JsonObject { ["type"] = new JsonArray("number", "string", "boolean") },
		"address" => new JsonObject { ["type"] = "string", ["pattern"] = @"^\d+\.\d+\.\d+\.\d+$" },
		"console" => new JsonObject { ["type"] = new JsonArray("boolean", "string") },
		"limit" => new JsonObject { ["type"] = new JsonArray("string", "integer"), ["pattern"] = "^show$", ["minimum"] = 1 },
		_ => new JsonObject()
	};
}

//A list of one form.
public sealed record ListForm(Form Item) : Form
{
	public override JsonObject Schema() => new() { ["type"] = "array", ["items"] = Item.Schema() };
}

//A mapping from names a file chooses to one form.
public sealed record MapForm(Form Value) : Form
{
	public override JsonObject Schema() => new() { ["type"] = "object", ["additionalProperties"] = Value.Schema() };
}

//One of several forms, as a frame's devices entry is a device or a list it includes.
public sealed record ChoiceForm(params Form[] Choices) : Form
{
	public override JsonObject Schema() => new() { ["oneOf"] = new JsonArray(Choices.Select(i => (JsonNode)i.Schema()).ToArray()) };
}

//A mapping of named properties.
public sealed record ShapeForm(Shape Shape) : Form
{
	public override JsonObject Schema() => Shape.Schema(false);
}

//One property a mapping may have: its key, its value's form, a line saying what it holds, and whether the mapping needs it.
public sealed record Property(string Key, Form Form, string Doc, bool Required = false);

//A mapping a model file holds, its root or an item of one of its lists: what an error calls it and the properties it may have, in the order an error lists them.
public sealed record Shape(string What, params Property[] Properties)
{
	public string[] Keys => Properties.Select(i => i.Key).ToArray();

	//The mapping as JSON Schema, which at a file's root also takes its imports.
	public JsonObject Schema(bool root)
	{
		JsonObject properties = new();
		foreach (Property p in Properties)
		{
			JsonObject property = p.Form.Schema();
			property["description"] = p.Doc;
			properties[p.Key] = property;
		}
		if (root)
			properties["imports"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "The services, constants, types, enum, struct and node files whose declarations the file names, each by its name and kind, as Rocket_const." };

		JsonObject schema = new() { ["type"] = "object", ["description"] = What, ["properties"] = properties, ["additionalProperties"] = false };
		string[] required = Properties.Where(i => i.Required).Select(i => i.Key).ToArray();
		if (required.Length > 0)
			schema["required"] = new JsonArray(required.Select(i => (JsonNode)i).ToArray());
		return schema;
	}
}

//Every mapping a model file holds, which the reader takes as the properties it accepts and ctrlgen --schemas writes as a JSON Schema per kind; each field follows the ones its form names, since static fields initialize in order.
public static class Shapes
{
	private static readonly Form Name = new ScalarForm("name");
	private static readonly Form Type = new ScalarForm("type");
	private static readonly Form Flag = new ScalarForm("flag");
	private static readonly Form Count = new ScalarForm("count");
	private static readonly Form Expression = new ScalarForm("expression");
	private static readonly Form Any = new ScalarForm("value");
	private static readonly Form Names = new ListForm(Name);

	private static Property P(string key, Form form, string doc, bool required = false) => new(key, form, doc, required);

	private static Form ListOf(Shape shape) => new ListForm(new ShapeForm(shape));

	public static readonly Shape Service = new("a service",
		P("name", Name, "The service's name, which files name it by.", true),
		P("address", new ScalarForm("address"), "The IPv4 address its frames go to: a multicast group, or a unicast address one node binds; every service but a shared one has one."),
		P("port", Count, "The port its frames go to, a port of its own; every service but a shared one has one."),
		P("max", Count, "The most bytes a frame on it may have, its header included."),
		P("shared", Flag, "Whether it is shared memory between two nodes of one machine, as a dual-core part's two cores, which keeps the newest frame of the one share it carries in a triple buffer, with no address or port."),
		P("limit", new ScalarForm("limit"), "Its link budget, which ctrlgen --budget works out: show to report it, or the bits per second it carries at most, as 10000000 for 10 Mbit/s, which a budget past it fails."));

	public static readonly Shape ServicesFile = new("a services file",
		P("services", ListOf(Service), "Every service frames travel on.", true));

	public static readonly Shape Field = new("a field",
		P("name", Name, "Its name, dotted to nest it, as nav.altitude.", true),
		P("type", Type, "Its type: a primitive, enum, typedef or struct, with any extents, as \"f32[3]\".", true),
		P("default", Any, "The value it starts at."));

	public static readonly Shape Input = new("an input",
		P("name", Name, "Its name, dotted to nest it.", true),
		P("type", Type, "Its type, or a list of one, as \"bool[]\".", true),
		P("prev", Flag, "Whether it reads a field written later in the cycle, which holds last cycle's value."),
		P("default", Any, "Refused: an input reads the field another writer owns."));

	public static readonly Shape Enum = new("an enum",
		P("name", Name, "The enum's name.", true),
		P("members", Names, "Its members, in ordinal order."));

	public static readonly Shape Share = new("a share step",
		P("node", Name, "The node it comes from: a physical node's name, as pad1, or between a node and its task the other's file's name, as fc_ctrl.", true),
		P("share", Name, "The share, by name.", true));

	public static readonly Shape ShareTx = new("a share step",
		P("node", new ChoiceForm(Name, Names), "The node it goes to, or a list of them for one frame to several: a physical node's name, as pad1, or between a node and its task the other's file's name, as fc_ctrl.", true),
		P("share", Name, "The share, by name.", true));

	public static readonly Shape Step = new("a dispatch's step",
		P("machine", Name, "A machine the node runs, by name."),
		P("calc", Name, "A calc the step instances, by name."),
		P("name", Name, "The instance's name, needed to instance a calc twice."),
		P("bind", new MapForm(Any), "Each port wired to a field, a list input to a list of them, and each param set to a value."),
		P("telemetry", Name, "A telemetry the node sends here on the cycles it is due, by name."),
		P("share_tx", new ShapeForm(ShareTx), "A share the node sends here on the cycles it is due, to the node or nodes on the other end."),
		P("share_rx", new ShapeForm(Share), "A share the node takes here, the newest of what came from the node on the other end since it last took one."));

	public static readonly Shape ManifestNode = new("a manifest's node",
		P("node", Name, "The node its physical nodes are, by name.", true),
		P("count", Count, "How many physical nodes of it the entry stands for."),
		P("overrides", new MapForm(new MapForm(Any)), "Each calc instance's bindings the entry replaces or adds, by instance and local name."),
		P("services", new MapForm(Name), "The service a telemetry, share or commands block its physical nodes use goes on for them, by name."),
		P("dispatch", ListOf(Step), "Calc instances, telemetry and shares of the entry's own, run after its node's dispatch."));

	public static readonly Shape Manifest = new("a manifest",
		P("vehicle", Name, "The vehicle's name, the namespace a run writes unless -n names another.", true),
		P("nodes", ListOf(ManifestNode), "The physical nodes, by node, in order."));

	public static readonly Shape ConstantsFile = new("a constants file",
		P("constants", new MapForm(Expression), "Each constant's name and the expression it names.", true));

	public static readonly Shape TypesFile = new("a types file",
		P("types", new MapForm(Type), "Each typedef's name and the type it is another name for.", true));

	public static readonly Shape Struct = new("a struct",
		P("name", Name, "The struct's name.", true),
		P("members", ListOf(Field), "Its members, in the order a frame packs them."));

	public static readonly Shape Node = new("a node",
		P("name", Name, "The node's name.", true),
		P("period", Expression, "How long each cycle is, in nanoseconds, as 10_000_000 for 100 a second.", true),
		P("console", new ScalarForm("console"), "true to send its console on the Telemetry service, or the service it goes on, to whatever outside the model listens."),
		P("isolated", Flag, "true to spin until each cycle is due, for a node on a core of its own; false, the default, to sleep until then and yield the core."),
		P("commands", Name, "The commands block it takes, by name."),
		P("tasks", Names, "The tasks each of its physical nodes runs beside it, each on a clock of its own, sharing with it through triple buffers."),
		P("enums", ListOf(Enum), "Its own enums, which every physical node of it shares."),
		P("dispatch", ListOf(Step), "The machines and calc instances it runs and the telemetry and shares it sends and takes, a physical node's or one of its tasks', in the order each cycle runs them."));

	public static readonly Shape Task = new("a task",
		P("name", Name, "The task's name.", true),
		P("period", Expression, "How long each cycle is, in nanoseconds, as 1_000_000 for 1000 a second, which whatever runs it, a timer's interrupt or a thread, keeps.", true),
		P("enums", ListOf(Enum), "Its own enums, which every node running it shares."),
		P("dispatch", ListOf(Step), "The machines and calc instances it runs and the shares it puts in a triple buffer for its node and takes from one its node fills, each naming its node by its file's name, in the order each cycle runs them."));

	public static readonly Shape Device = new("a device",
		P("name", Name, "The sender's field it carries, named in full.", true),
		P("type", Type, "The field's type.", true));

	public static readonly Shape Include = new("an included device list",
		P("include", Name, "A device list, <name>_devices.yaml, whose devices go here, in its order.", true));

	//A frame's or list's devices: each a device, or a list whose devices go in its place.
	private static readonly Form Devices = new ListForm(new ChoiceForm(new ShapeForm(Device), new ShapeForm(Include)));

	public static readonly Shape DeviceList = new("a device list",
		P("name", Name, "Its name.", true),
		P("devices", Devices, "The fields it carries, in frame order, which go wherever a telemetry, share or list includes it.", true));

	public static readonly Shape Message = new("a telemetry or share",
		P("name", Name, "Its name.", true),
		P("period", Expression, "How often it goes, in nanoseconds, as 20_000_000.", true),
		P("phase", Expression, "How far into each period it goes, in nanoseconds."),
		P("service", Name, "The service it goes on, unless each sender's manifest line names it; a share between a node and its task goes through a triple buffer, on none."),
		P("gates", Names, "Bool fields of the sender it goes only while all are true."),
		P("devices", Devices, "The fields it carries, in frame order, a device list's going where it is included."));

	public static readonly Shape Commands = new("a commands block",
		P("name", Name, "The block's name.", true),
		P("service", Name, "The service the operator sends them on, unless each node's manifest line names it."),
		P("commands", ListOf(Field), "Each command: a name, one primitive or enum type, and a default."));

	public static readonly Shape Trigger = new("a trigger",
		P("name", Name, "The trigger's name.", true),
		P("command", Name, "The command it raises.", true),
		P("when", new ListForm(Expression), "The conditions that must all hold, each <field> <op> <value>."));

	public static readonly Shape Entry = new("a sequence's entry",
		P("time", Expression, "How long after the state's entry, in nanoseconds, a whole number of the node's cycles.", true),
		P("set", new MapForm(Any), "The outputs it sets then, each with its value."),
		P("timeout", Name, "The command it raises then, ending the state."));

	public static readonly Shape State = new("a state",
		P("name", Name, "The state's name.", true),
		P("phase", Name, "The phase it is in."),
		P("transitions", new MapForm(Name), "The state each command it acts on moves to."),
		P("sequence", ListOf(Entry), "What it does at each time after its entry."));

	public static readonly Shape Machine = new("a machine",
		P("name", Name, "The machine's name.", true),
		P("trace", Flag, "Whether it prints its state and outputs each cycle."),
		P("outputs", ListOf(Field), "The fields it writes."),
		P("triggers", ListOf(Trigger), "Each trigger raising a command when its conditions hold."),
		P("states", ListOf(State), "Its states, the first the initial one."),
		P("phases", new MapForm(Names), "The calc instances and flags each phase enables."));

	public static readonly Shape Calc = new("a calc",
		P("name", Name, "The calc's name.", true),
		P("params", ListOf(Field), "The values each instance sets."),
		P("inputs", ListOf(Input), "The fields it reads."),
		P("outputs", ListOf(Field), "The fields it writes, which only it writes."),
		P("state", ListOf(Field), "What each instance keeps between cycles."));

	//A kind's root as a JSON Schema document, which an editor checks <name>_<kind>.yaml against.
	public static string Schema(FileKind kind)
	{
		JsonObject document = new() { ["$schema"] = "http://json-schema.org/draft-07/schema#", ["title"] = $"ctrlgen {kind.Called} file, <name>_{kind.Suffix}.yaml" };
		JsonObject schema = kind.Shape.Schema(true);
		foreach ((string key, JsonNode value) in schema.ToList())
		{
			schema.Remove(key);
			document[key] = value;
		}
		return document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
	}
}
