using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The fourth phase: every rule that can be stated over the finished model, which it reads and writes nothing to.
public sealed partial class Validator
{
	//The most services a model has: an in-process bus keeps a node's subscriptions as one 64-bit mask.
	private const int MaxServices = 64;

	//The names every node's generated code already holds, which no message, machine or calc instance's function may take.
	private static readonly HashSet<string> NodeReserved = new()
	{
		"State", "Inputs", "Memory", "Node", "Receive", "ReceiveCommand", "Inbox", "INDEX", "NAME", "STATE_FIELDS", "INPUT_FIELDS",
		"COMMANDS_JSON", "Field", "Command", "to_str", "Control", "Receiver", "Views", "Overrides"
	};

	//The names a calc's own generated code declares inside it, which no calc may take.
	private static readonly HashSet<string> CalcReserved = new() { "Inputs", "Outputs", "State", "Params", "Init", "Run" };

	//The fields every machine writes under its name, which no output may be called.
	private static readonly HashSet<string> MachineReserved = new() { "current_state", "previous_state", "state_entry_time", "current_phase", "enabled", "tick", "pending" };

	//The names the model's own generated code holds, which no enum, typedef or struct of the model's may take.
	private static readonly HashSet<string> ModelReserved = new() { "to_str", "NODE_COUNT", "NODE_NAMES", "SERVICES", "RoundTrip", "Service", "Calc", "Message", "Command" };

	private readonly Diagnostics _d;
	private readonly Model _model;

	//The most bytes a datagram carries, which no frame may pass.
	private readonly int _mtu;

	//Whether a name can be spelled in every language the model is written in.
	private readonly Identifiers _identifiers;

	private Validator(Model model, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		_d = diagnostics;
		_model = model;
		_mtu = mtu;
		_identifiers = new Identifiers(languages, diagnostics);
	}

	//Checks a whole vehicle's model; it is only fit to generate from when the diagnostics hold no errors.
	public static void Vehicle(Model model, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Validator v = new(model, mtu, languages, diagnostics);

		//What the model declares for any file to name, and every node and physical node.
		v.Services();
		v.Constants();
		v.Enums();
		v.Types();
		v.Definitions();
		v.Nodes();

		//Each definition as its file writes it.
		v.MessageDefinitions();
		v.CommandBlocks();
		v.Calcs();

		//What each physical node and task runs: its calc instances, its commands and its machines.
		v.CalcUses();
		v.Commands();
		v.Machines();
		v.Flags();

		//What travels: each message's schedule, what it carries and what each receiver keeps of it.
		v.Messages();
		v.SendOrder();
		v.TelemetryOverrides();
		v.DistinctFrames();
		v.Listeners();
		v.SharedServices();

		//The names that would collide in generated code.
		v.Names();
	}

	//Checks the model of the files a render reads, with no manifest in view.
	public static void Standalone(Model model, int mtu, IReadOnlyList<ILanguage> languages, Diagnostics diagnostics)
	{
		Validator v = new(model, mtu, languages, diagnostics);
		v.Services();
		v.Constants();
		v.Enums();
		v.Types();
		v.Definitions();
		v.MessageDefinitions();
		v.CommandBlocks();
		v.Calcs();
	}

	//--- What the rules share ---

	//Whether a name is one the model's own generated code already holds: a name it keeps, a node's or a physical node's namespace, or a round trip's.
	private bool HeldByModel(string name) =>
		ModelReserved.Contains(name) || _model.Definitions.Any(i => i.Name == name) || _model.Nodes.Any(i => i.Name == name) || name.StartsWith("RoundTrip_");

	//Checks each part of a dotted name can be an identifier the generated code spells.
	private bool CheckPath(string name, Location location, string what) => _identifiers.Path(name, location, what);

	//Checks a name is spelled as an identifier is, for a name no generated code uses, as a trigger's.
	private bool CheckName(string name, Location location, string what) => _identifiers.Name(name, location, what);

	//Checks a name can be an identifier the generated code uses as written, in every language the model is written in.
	private bool CheckIdentifier(string name, Location location, string what) => _identifiers.Check(name, location, what);

	//Checks a field or command name, whose first part may not be rx, cycle, a physical node's name or a machine's; a node's name may begin one, since the node's namespace and the field never meet.
	private bool CheckTopLevel(Node node, string name, Location location, string what)
	{
		if (!CheckPath(name, location, $"{what} name"))
			return false;

		string first = name.Split('.')[0];
		if (first == "rx")
		{
			_d.Error(location, $"'rx' holds {node.Name}'s receive counts; name the {what} something else");
			return false;
		}
		if (first == Node.CycleGroup)
		{
			_d.Error(location, $"'{Node.CycleGroup}' holds a node's cycle figures; name the {what} something else");
			return false;
		}
		if (_model.Find(first) != null)
		{
			_d.Error(location, $"{what} '{name}' starts with node '{first}', under whose name {node.Name} keeps what that node sends");
			return false;
		}
		if (node.Machines.Any(i => i.Name == first))
		{
			_d.Error(location, $"{what} '{name}' starts with machine '{first}', under whose name the machine keeps its fields");
			return false;
		}
		return true;
	}
}
