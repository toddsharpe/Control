using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ctrlgen;

//Turns declarations into a checked model, reporting every rule the model breaks rather than stopping at the first.
public sealed class Resolver
{
	//The node whose every physical node telemetry goes to.
	public const string Ground = "Ground";

	//The service telemetry goes on.
	public const string TelemetryService = "Telemetry";

	private static readonly Regex IdentifierPattern = new("^[A-Za-z][A-Za-z0-9_]*$");

	private static readonly HashSet<string> CppKeywords = new()
	{
		"alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "bool", "break", "case", "catch", "char", "char8_t",
		"char16_t", "char32_t", "class", "compl", "concept", "const", "consteval", "constexpr", "constinit", "const_cast", "continue",
		"co_await", "co_return", "co_yield", "decltype", "default", "delete", "do", "double", "dynamic_cast", "else", "enum", "explicit",
		"export", "extern", "false", "float", "for", "friend", "goto", "if", "inline", "int", "long", "mutable", "namespace", "new",
		"noexcept", "not", "not_eq", "nullptr", "operator", "or", "or_eq", "private", "protected", "public", "register",
		"reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static", "static_assert", "static_cast", "struct",
		"switch", "template", "this", "thread_local", "throw", "true", "try", "typedef", "typeid", "typename", "union", "unsigned",
		"using", "virtual", "void", "volatile", "wchar_t", "while", "xor", "xor_eq"
	};

	//The names every node's namespace already holds, which no enum, message or machine may take.
	private static readonly HashSet<string> Generated = new()
	{
		"State", "Inputs", "Memory", "Node", "Receive", "ReceiveCommand", "Send", "INDEX", "NAME", "STATE_FIELDS", "INPUT_FIELDS",
		"COMMANDS_JSON", "Field", "Command", "Console", "Name", "Control"
	};

	//The names a calc's own header declares inside it, which no calc may take.
	private static readonly HashSet<string> CalcReserved = new() { "Inputs", "Outputs", "State", "Params", "Init", "Run" };

	//The fields every machine writes under its name, which no output may be called.
	private static readonly HashSet<string> MachineReserved = new() { "CurrentState", "StateEntryTime", "CurrentPhase", "Enabled", "Tick", "Pending" };

	private readonly Diagnostics _d;
	private readonly int _mtu;
	private readonly Model _model;
	private readonly Evaluator _evaluator;
	private readonly Dictionary<(Node, string), Field> _derived = new();

	//Every physical node's declarations, expanded from its node's.
	private readonly List<NodeSyntax> _nodes = new();

	//Each node's definition.
	private readonly Dictionary<NodeDefinition, NodeSyntax> _definitions = new();

	//The vehicle the manifest declares, and the names it gives its nodes, in its order.
	private VehicleSyntax _vehicle;
	private readonly List<string> _manifest = new();

	//The nodes each share's name says it goes between, <Sender>_to_<Receiver>, by their nodes' names.
	private readonly Dictionary<MessageDefinition, (NodeDefinition Sender, NodeDefinition Receiver)> _routes = new();

	//Each calc instance's bindings by local name, which its inputs are wired by once every field exists.
	private readonly Dictionary<CalcUse, Dictionary<string, BindingSyntax>> _bindings = new();

	//Each machine's file by name, and the machine whose enums each node's physical nodes share, holding only those enums.
	private readonly Dictionary<string, MachineSyntax> _machines = new();
	private readonly Dictionary<(NodeDefinition, string), Machine> _shared = new();

	//What each file sees of the declarations, by its imports.
	private readonly Visibility _visibility;

	private Resolver(ModelSyntax syntax, string ns, int mtu, Diagnostics diagnostics)
	{
		_d = diagnostics;
		_mtu = mtu;
		_model = new Model { Namespace = ns };
		_visibility = new Visibility(syntax.Imports);
		_evaluator = new Evaluator(diagnostics, _visibility);
	}

	//Resolves and checks a model; the result is only fit to emit when the diagnostics hold no errors.
	public static Model Resolve(ModelSyntax syntax, string ns, int mtu, Diagnostics diagnostics)
	{
		Resolver resolver = new(syntax, ns, mtu, diagnostics);
		resolver.Services(syntax);
		resolver.Constants(syntax);
		resolver.Definitions(syntax);
		resolver.Nodes();
		resolver.Enums(syntax);
		resolver.Types(syntax);
		resolver.MachineEnums(syntax);
		List<(MachineSyntax, Machine)> machines = resolver.MachineShells();
		resolver.MessageDefinitions(syntax);
		resolver.CommandBlocks(syntax);
		resolver.Calcs(syntax);
		resolver.CalcUses();
		resolver.Commands();
		resolver.MachineFields(machines);
		resolver.Gates();
		resolver.Messages();
		resolver.Consoles();
		resolver.MachineLogic(machines);
		resolver.CalcInputs();
		resolver.Flags();
		resolver.Names();
		resolver.Schemas();
		resolver.Listens();
		return resolver._model;
	}

	//Resolves the files a render reads: a telemetry, share, commands block or calc, or each one a node names, and the services, constants and types their imports declare, with no physical node or manifest in view.
	public static Model Standalone(ModelSyntax syntax, string ns, int mtu, Diagnostics diagnostics)
	{
		Resolver resolver = new(syntax, ns, mtu, diagnostics);
		resolver.Services(syntax);
		resolver.Constants(syntax);
		resolver.Definitions(syntax);
		resolver.Enums(syntax);
		resolver.Types(syntax);
		resolver.MachineEnums(syntax);
		resolver.MessageDefinitions(syntax);
		resolver.CommandBlocks(syntax);
		resolver.Calcs(syntax);
		return resolver._model;
	}

	//The most services a model has: an in-process bus keeps a node's subscriptions as one 64-bit mask.
	private const int MaxServices = 64;

	private void Services(ModelSyntax syntax)
	{
		foreach (ServiceSyntax s in syntax.Services)
		{
			if (!CheckIdentifier(s.Name, s.Location, "service name"))
				continue;

			Service named = _model.Services.FirstOrDefault(i => i.Name == s.Name);
			if (named != null)
			{
				_d.Error(s.Location, $"service '{s.Name}' is declared twice, first at {named.Location}");
				continue;
			}

			//A socket bound to a port takes every group joined on it, so two services sharing a port would hear each other.
			Service sharing = _model.Services.FirstOrDefault(i => i.Port == s.Port);
			if (sharing != null)
			{
				_d.Error(s.Location, $"services '{sharing.Name}' and '{s.Name}' share port {s.Port}; give each its own");
				continue;
			}

			Service service = new() { Name = s.Name, Address = s.Address, Port = s.Port, Max = s.Max, Sink = s.Sink, Location = s.Location, Index = _model.Services.Count };
			if (service.Address[0] == 0 || service.Address[0] >= 240)
				_d.Error(s.Location, $"service '{s.Name}' is at {service.Endpoint}, which no node can listen on");
			_model.Services.Add(service);
		}

		if (_model.Services.Count > MaxServices)
			_d.Error(syntax.Services[MaxServices].Location, $"a model has at most {MaxServices} services");
	}

	//The physical nodes telemetry goes to: every one of the node named Ground.
	private List<Node> Grounds() => _model.Definitions.FirstOrDefault(i => i.Name == Ground)?.Instances ?? new List<Node>();

	//The service a block names with on, which every message, telemetry and commands block must.
	private Service FindService(string name, Location location, string what)
	{
		if (name == null)
		{
			_d.Error(location, $"{what} names no service; give it one{ServiceList()}");
			return null;
		}

		Service service = _model.Services.FirstOrDefault(i => i.Name == name);
		if (service == null)
			_d.Error(location, $"{what} goes on '{name}', which is not a service{ServiceList()}");
		else if (!_visibility.Sees(location, service.Location))
			_d.Error(location, Visibility.Hidden($"service '{name}'", service.Location));
		return service;
	}

	private string ServiceList() => _model.Services.Count == 0 ? "; a _svc.yaml file declares them" : $" ({string.Join(", ", _model.Services.Select(i => i.Name))})";

	//Each node listens on every service carrying a frame for it, and a unicast service can have only one listener.
	private void Listens()
	{
		foreach (Node node in _model.Nodes)
		{
			IEnumerable<Service> carrying = node.Receives.Select(i => i.Service).Concat(node.Consoles.Select(i => i.ConsoleService)).Append(node.CommandService).Where(i => i != null);
			node.Listens.AddRange(carrying.Distinct().OrderBy(i => i.Index));
		}

		foreach (Service service in _model.Services.Where(i => !i.IsMulticast))
		{
			List<Node> listeners = _model.Nodes.Where(i => i.Listens.Contains(service)).ToList();
			if (listeners.Count > 1)
				_d.Error(service.Location, $"'{service.Name}' is unicast at {service.Endpoint}, so only one node can listen on it, but {string.Join(" and ", listeners.Select(i => i.Name))} receive on it; give it a multicast group");
		}
	}

	//Checks each node's definition, then makes every physical node the manifest lists, as if written out, numbered by its node in the manifest's order so motor1 is the first Motor it lists.
	private void Definitions(ModelSyntax syntax)
	{
		foreach (NodeSyntax d in syntax.Definitions)
		{
			if (!CheckIdentifier(d.Name, d.Location, "node name"))
				continue;
			NodeDefinition first = _definitions.Keys.FirstOrDefault(i => i.Name == d.Name);
			if (first != null)
			{
				_d.Error(d.Location, $"node '{d.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (Node.Pascal(d.Name) is "Calc" or "Message" or "Command" or "Service" or "Program" || d.Name == "Rx")
			{
				_d.Error(d.Location, $"node '{d.Name}' takes a name the generated code already uses; a node names a namespace of its own, {Node.Pascal(d.Name)}");
				continue;
			}
			NodeDefinition same = _definitions.Keys.FirstOrDefault(i => Node.Pascal(i.Name) == Node.Pascal(d.Name));
			if (same != null)
			{
				_d.Error(d.Location, $"nodes '{same.Name}' and '{d.Name}' would share the namespace {Node.Pascal(d.Name)}");
				continue;
			}

			NodeDefinition definition = new() { Name = d.Name, Location = d.Location, Scope = new Node { Name = d.Name, Rate = Math.Max(d.Rate, 1), Location = d.Location, IsScope = true } };
			_definitions[definition] = d;
			_model.Definitions.Add(definition);
		}

		foreach (VehicleSyntax v in syntax.Vehicles.Skip(1))
			_d.Error(v.Location, $"the model has two vehicles, the first at {syntax.Vehicles[0].Location}; a model's manifest lists one");
		if (syntax.Vehicles.Count > 0 && CheckIdentifier(syntax.Vehicles[0].Name, syntax.Vehicles[0].Location, "vehicle name"))
			_vehicle = syntax.Vehicles[0];

		Dictionary<NodeDefinition, int> numbered = new();
		foreach (NodeSyntax n in syntax.Nodes)
		{
			NodeDefinition definition = _model.Definitions.FirstOrDefault(i => i.Name == n.Definition);
			if (definition == null)
				continue;

			for (int i = 0; i < n.Count; i++)
			{
				numbered[definition] = numbered.GetValueOrDefault(definition) + 1;
				string name = $"{definition.Name.ToLowerInvariant()}{numbered[definition]}";
				_manifest.Add(name);
				Expand(n, definition, name);
			}
		}
	}

	//A physical node as if written out: its node's calcs with the manifest line's lines overriding theirs, then its node's telemetry and shares and any of the line's own.
	private void Expand(NodeSyntax n, NodeDefinition definition, string name)
	{
		NodeSyntax d = _definitions[definition];
		NodeSyntax node = new() { Name = name, Definition = n.Definition, Rate = d.Rate, Location = n.Location, Manifest = true };
		foreach (OverrideSyntax o in n.Overrides.Where(o => !d.Calcs.Any(u => (u.Name ?? u.Calc) == o.Instance)))
			_d.Error(o.Binding.Location, $"{definition.Name} has no calc instance '{o.Instance}'{SuggestName(o.Instance, d.Calcs.Select(u => u.Name ?? u.Calc))}");
		foreach (CalcUseSyntax u in d.Calcs)
		{
			List<BindingSyntax> mine = n.Overrides.Where(o => o.Instance == (u.Name ?? u.Calc)).Select(o => o.Binding).ToList();
			CalcUseSyntax copy = new() { Calc = u.Calc, Name = u.Name, Location = u.Location };
			copy.Bindings.AddRange(u.Bindings.Where(b => !mine.Any(i => i.Local == b.Local)));
			copy.Bindings.AddRange(mine);
			node.Calcs.Add(copy);
		}
		node.Calcs.AddRange(n.Calcs);
		node.Telemetry.AddRange(d.Telemetry.Concat(n.Telemetry));
		node.ShareTx.AddRange(d.ShareTx.Concat(n.ShareTx));
		node.ShareRx.AddRange(d.ShareRx.Concat(n.ShareRx));
		node.Console = d.Console;
		_nodes.Add(node);
	}

	private void Nodes()
	{
		Dictionary<string, NodeSyntax> seen = new();
		foreach (NodeSyntax n in _nodes)
		{
			if (seen.TryGetValue(n.Name, out NodeSyntax first))
			{
				_d.Error(n.Location, $"node '{n.Name}' is declared twice, first at {first.Location}");
				continue;
			}
			seen[n.Name] = n;

			CheckIdentifier(n.Name, n.Location, "node name");
			if (n.Name.Length > Frame.NodeSize)
				_d.Error(n.Location, $"node name '{n.Name}' is longer than the {Frame.NodeSize} characters a frame header carries");
			if (n.Rate <= 0 || 1_000_000_000 % n.Rate != 0)
				_d.Error(n.Location, $"node '{n.Name}' runs at {n.Rate} Hz, which is not a whole number of nanoseconds a cycle");

			NodeDefinition definition = _model.Definitions.First(i => i.Name == n.Definition);
			NodeDefinition clash = _model.Definitions.FirstOrDefault(i => Node.Pascal(i.Name) == Node.Pascal(n.Name));
			if (clash != null)
				_d.Error(n.Location, $"node '{n.Name}' would share the namespace {Node.Pascal(n.Name)} with node '{clash.Name}'");
			Node node = new() { Name = n.Name, Rate = Math.Max(n.Rate, 1), Location = n.Location, Definition = definition };
			definition.Instances.Add(node);
			_model.Nodes.Add(node);
		}

		foreach (NodeDefinition definition in _model.Definitions.Where(i => i.Instances.Count == 0))
			_d.Error(definition.Location, $"node '{definition.Name}' is in no manifest; add it to the nodes of the vehicle's manifest");

		if (_vehicle != null)
		{
			_model.Vehicle = new Vehicle { Name = _vehicle.Name, Location = _vehicle.Location };
			_model.Vehicle.Nodes.AddRange(_manifest.Select(i => _model.Find(i)).Where(i => i != null).Distinct());
		}

		_model.Nodes.Sort((i, j) => string.CompareOrdinal(i.Name, j.Name));
		for (int i = 0; i < _model.Nodes.Count; i++)
			_model.Nodes[i].Index = i;
	}

	//The node a declaration resolved to, or null for a duplicate's, whose contents were already refused.
	private Node Owner(NodeSyntax n)
	{
		Node node = _model.Find(n.Name);
		return node != null && node.Location == n.Location ? node : null;
	}

	//Declares the model's constants and evaluates each, so one nothing names still reports its errors.
	private void Constants(ModelSyntax syntax)
	{
		foreach (ConstantSyntax c in syntax.Constants)
		{
			if (CheckIdentifier(c.Name, c.Location, "constant name"))
				_evaluator.Declare(c);
		}
		_evaluator.Settle();
	}

	//Makes the model's typedefs and structs, each after any it names, refusing one that holds itself.
	private void Types(ModelSyntax syntax)
	{
		Dictionary<string, object> declared = new();
		foreach (object t in syntax.Aliases.Cast<object>().Concat(syntax.Structs))
		{
			(string name, Location location, string kind) = t is AliasSyntax a ? (a.Name, a.Location, "typedef") : (((StructSyntax)t).Name, ((StructSyntax)t).Location, "struct");
			if (!CheckIdentifier(name, location, $"{kind} name"))
				continue;
			if (declared.TryGetValue(name, out object first))
			{
				_d.Error(location, $"type '{name}' is declared twice, first at {(first is AliasSyntax f ? f.Location : ((StructSyntax)first).Location)}");
				continue;
			}
			if (Primitives.TryParse(name, out _) || _model.FindEnum(name) != null)
			{
				_d.Error(location, $"{kind} '{name}' takes the name of {(_model.FindEnum(name) != null ? "an enum of the model's" : "a primitive")}");
				continue;
			}
			if (ModelReserved.Contains(name) || _model.Definitions.Any(i => Node.Pascal(i.Name) == name) || _model.Nodes.Any(i => i.Namespace == name) || name.StartsWith("RoundTrip_"))
			{
				_d.Error(location, $"{kind} '{name}' takes a name the model's namespace already holds, for a node or the generated code");
				continue;
			}
			NodeDefinition hiding = _model.Definitions.FirstOrDefault(i => i.Scope?.FindEnum(name) != null);
			if (hiding != null)
			{
				_d.Error(location, $"{hiding.Name}'s enum '{name}' would hide the model's {kind} wherever {hiding.Name} names it alone; name one of them something else");
				continue;
			}
			declared[name] = t;
		}

		List<string> resolving = new();
		HashSet<string> done = new();
		void Define(string name)
		{
			if (!declared.TryGetValue(name, out object t) || done.Contains(name))
				return;
			if (resolving.Contains(name))
			{
				Location at = t is AliasSyntax a ? a.Location : ((StructSyntax)t).Location;
				_d.Error(at, $"type '{name}' holds itself, through {string.Join(" and ", resolving.SkipWhile(i => i != name).Append(name))}");
				done.Add(name);
				return;
			}

			resolving.Add(name);
			if (t is AliasSyntax alias)
			{
				Define(alias.Target.Name);
				FieldType target = alias.Target.Name.Contains('.') ? null : ResolveType(alias.Target, null);
				if (alias.Target.Name.Contains('.'))
					_d.Error(alias.Location, $"typedef '{name}' names {alias.Target.Name}, a node's enum; a typedef names a primitive, or an enum, typedef or struct of the model's");
				else if (target != null && target.IsArray)
					_d.Error(alias.Location, $"typedef '{name}' is a {target}; a typedef names one value, and the field it types gives any extents");
				else if (target != null)
					_model.Aliases.Add(new AliasType(name, target, alias.Location));
			}
			else
			{
				StructSyntax s = (StructSyntax)t;
				StructType type = new(name, s.Location);
				foreach (FieldSyntax m in s.Members)
				{
					Define(m.Type.Name);
					if (!CheckIdentifier(m.Name, m.Location, "member name"))
						continue;
					if (m.Name == "Each")
					{
						_d.Error(m.Location, $"struct '{name}' has a member named Each, which its generated code names the function walking its members");
						continue;
					}
					if (type.Members.Any(i => i.Name == m.Name))
					{
						_d.Error(m.Location, $"struct '{name}' has two members named '{m.Name}'");
						continue;
					}
					if (m.Type.Name.Contains('.'))
					{
						_d.Error(m.Location, $"member '{m.Name}' is a {m.Type.Name}, a node's enum; a struct's member is a primitive, or an enum, typedef or struct of the model's");
						continue;
					}

					FieldType member = ResolveType(m.Type, null);
					if (member == null)
						continue;
					Value value = m.Default == null ? Value.Default(member) : Value.Parse(m.Default, member, _evaluator, _d, $"'{m.Name}'");
					if (value != null)
						type.Members.Add(new StructMember(m.Name, member, value, m.Location));
				}
				if (s.Members.Count == 0)
					_d.Error(s.Location, $"struct '{name}' has no members");
				else
					_model.Structs.Add(type);
			}
			resolving.Remove(name);
			done.Add(name);
		}

		foreach (string name in declared.Keys)
			Define(name);
	}

	//The names the model's own namespace holds, which no enum of the model's may take.
	private static readonly HashSet<string> ModelReserved = new() { "Name", "NODE_COUNT", "NODE_NAMES", "Nodes", "SERVICES", "RoundTrip", "Service", "Calc", "Message", "Command" };

	//Makes the model's enums, then each node's, which every physical node of it shares.
	private void Enums(ModelSyntax syntax)
	{
		foreach (EnumSyntax e in syntax.Enums)
		{
			if (!CheckEnum(e))
				continue;
			EnumType first = _model.FindEnum(e.Name);
			if (first != null)
			{
				_d.Error(e.Location, $"enum '{e.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (ModelReserved.Contains(e.Name) || _model.Definitions.Any(i => Node.Pascal(i.Name) == e.Name) || _model.Nodes.Any(i => i.Namespace == e.Name) || e.Name.StartsWith("RoundTrip_"))
			{
				_d.Error(e.Location, $"enum '{e.Name}' takes a name the model's namespace already holds, for a node or the generated code");
				continue;
			}
			_model.Enums.Add(new EnumType(null, e.Name, e.Members.ToList(), e.Location));
		}

		IEnumerable<(NodeSyntax, Node)> owners = _definitions.Select(i => (i.Value, i.Key.Scope));
		foreach ((NodeSyntax n, Node node) in owners)
		{
			if (node == null)
				continue;

			foreach (EnumSyntax e in n.Enums.Where(CheckEnum))
				AddEnum(node, e.Name, e.Members.ToList(), e.Location);
		}
	}

	//Checks an enum's name and members, which need one member at least, each once.
	private bool CheckEnum(EnumSyntax e)
	{
		if (!CheckIdentifier(e.Name, e.Location, "enum name"))
			return false;
		if (e.Members.Count == 0)
			_d.Error(e.Location, $"enum '{e.Name}' has no members");

		HashSet<string> members = new();
		foreach (string member in e.Members)
		{
			if (CheckIdentifier(member, e.Location, "enum member") && !members.Add(member))
				_d.Error(e.Location, $"enum '{e.Name}' lists '{member}' twice");
		}
		return true;
	}

	private EnumType AddEnum(Node node, string name, List<string> members, Location location)
	{
		EnumType existing = node.FindEnum(name);
		if (existing != null)
			_d.Error(location, $"{node.Name} has two enums named '{name}', the first at {existing.Location}");
		EnumType model = _model.FindEnum(name);
		if (model != null)
			_d.Error(location, $"{node.Name}'s enum '{name}' would hide the model's, at {model.Location}, wherever {node.Name} names it alone; name it something else");

		EnumType type = new(node, name, members, location);
		node.Enums.Add(type);
		return type;
	}

	//Makes the enums of each machine a node lists in the node's namespace, before any field is typed, so a field, a frame or a calc can be typed by another node's machine.
	private void MachineEnums(ModelSyntax syntax)
	{
		foreach (MachineSyntax m in syntax.Machines)
		{
			if (!CheckIdentifier(m.Name, m.Location, "machine name"))
				continue;
			if (_machines.TryGetValue(m.Name, out MachineSyntax first))
			{
				_d.Error(m.Location, $"machine '{m.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			_machines[m.Name] = m;
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			foreach (ReferenceSyntax r in _definitions[definition].Machines)
			{
				if (!_machines.TryGetValue(r.Name, out MachineSyntax m))
					continue;
				if (_shared.ContainsKey((definition, m.Name)))
					continue;

				List<string> commands = new() { "NoCmd" };
				foreach (TriggerSyntax t in m.Triggers)
				{
					if (!commands.Contains(t.Command))
						commands.Add(t.Command);
				}
				foreach (TransitionSyntax t in m.States.SelectMany(i => i.Transitions))
				{
					if (!commands.Contains(t.Command))
						commands.Add(t.Command);
				}

				Node owner = definition.Scope;
				Machine shared = new() { Name = m.Name, Node = owner, Location = m.Location };
				shared.States = AddEnum(owner, $"{m.Name}_State", m.States.Select(i => i.Name).Distinct().ToList(), m.Location);
				shared.Commands = AddEnum(owner, $"{m.Name}_Command", commands, m.Location);
				if (m.Phases.Count > 0)
				{
					List<string> phases = new() { "None" };
					foreach (StateSyntax s in m.States)
					{
						if (s.Phase != null && !phases.Contains(s.Phase))
							phases.Add(s.Phase);
					}
					shared.Phases = AddEnum(owner, $"{m.Name}_Phase", phases, m.Location);
				}
				_shared[(definition, m.Name)] = shared;
			}
		}
	}

	//Makes each machine on every physical node of each node listing it, sharing the enums its node's namespace holds.
	private List<(MachineSyntax, Machine)> MachineShells()
	{
		List<(MachineSyntax, Machine)> machines = new();
		HashSet<string> listed = new();
		foreach (NodeDefinition definition in _model.Definitions)
		{
			foreach (ReferenceSyntax r in _definitions[definition].Machines)
			{
				if (!_shared.TryGetValue((definition, r.Name), out Machine shared))
					continue;
				listed.Add(r.Name);

				MachineSyntax m = _machines[r.Name];
				foreach (Node target in definition.Instances)
				{
					Machine machine = MachineShell(m, target, shared);
					if (machine == null)
						continue;
					target.Machines.Add(machine);
					machines.Add((m, machine));
				}
			}
		}

		foreach (MachineSyntax m in _machines.Values.Where(i => !listed.Contains(i.Name)))
			_d.Error(m.Location, $"machine '{m.Name}' is listed by no node; add it to the machines of each node that runs it");
		return machines;
	}

	//One physical node's machine, with the enums its node's namespace holds.
	private Machine MachineShell(MachineSyntax m, Node node, Machine shared)
	{
		if (node.Machines.Any(i => i.Name == m.Name))
		{
			_d.Error(m.Location, $"{node.Name} has two machines named '{m.Name}'");
			return null;
		}
		if (_model.Find(m.Name) != null || m.Name == "Rx")
		{
			_d.Error(m.Location, $"machine '{m.Name}' would put its fields under a name {node.Name} already uses for a node's");
			return null;
		}

		return new Machine
		{
			Name = m.Name,
			Node = node,
			After = m.After,
			Trace = m.Trace,
			Location = m.Location,
			States = shared.States,
			Commands = shared.Commands,
			Phases = shared.Phases
		};
	}

	//Makes each telemetry and share from its file alone: its devices, each typed with no node in view, its period and its frame's schema, which every node listing it sends.
	private void MessageDefinitions(ModelSyntax syntax)
	{
		foreach (MessageSyntax m in syntax.Messages)
		{
			string kind = m.Telemetry ? "telemetry" : "share";
			if (!CheckIdentifier(m.Name, m.Location, $"{kind} name"))
				continue;
			MessageDefinition first = _model.MessageDefinitions.FirstOrDefault(i => i.Name == m.Name);
			if (first != null)
			{
				_d.Error(m.Location, $"'{m.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (m.Name == "Payload")
			{
				_d.Error(m.Location, $"{kind} 'Payload' takes the name its header gives the struct of its devices");
				continue;
			}

			long period = Period(m);
			foreach (string gate in m.Gates)
				CheckPath(gate, m.Location, "gate");
			MessageDefinition definition = new()
			{
				Name = m.Name,
				Telemetry = m.Telemetry,
				Period = period,
				Phase = Phase(m, period),
				Gates = m.Gates,
				Service = m.Service,
				Location = m.Location
			};
			foreach (DeviceSyntax d in m.Devices)
			{
				if (!CheckPath(d.Name, d.Location, "device name"))
					continue;
				if (d.Name.Split('.')[0] == "Each")
				{
					_d.Error(d.Location, $"device '{d.Name}' starts with Each, which its header names the function walking the devices");
					continue;
				}
				if (definition.Devices.Any(i => i.Name == d.Name))
				{
					_d.Error(d.Location, $"{m.Name} names '{d.Name}' twice");
					continue;
				}
				Device group = definition.Devices.FirstOrDefault(i => i.Name.StartsWith(d.Name + ".", StringComparison.Ordinal) || d.Name.StartsWith(i.Name + ".", StringComparison.Ordinal));
				if (group != null)
				{
					_d.Error(d.Location, $"{m.Name} carries '{d.Name}' and '{group.Name}', so one is a field and also the group holding the other");
					continue;
				}

				FieldType type = ResolveDefined(d.Type, kind);
				if (type != null)
					definition.Devices.Add(new Device(d.Name, type, d.Location));
			}
			if (m.Devices.Count == 0)
				_d.Error(m.Location, $"{m.Name} carries no fields");

			definition.Schema = Schema.Text(definition.Devices);
			definition.Hash = Schema.Hash(definition.Schema);
			definition.Stream = Schema.Stream(definition.Schema);
			if (definition.FrameSize > _mtu)
				_d.Error(m.Location, $"{m.Name} is a {definition.FrameSize}-byte frame, past the {_mtu} bytes a datagram carries");
			if (definition.Fragments > Frame.MaxFragments)
				_d.Error(m.Location, $"{m.Name}'s schema needs {definition.Fragments} fragments, past the {Frame.MaxFragments} decode.py accepts");
			Service service = _model.Services.FirstOrDefault(i => i.Name == definition.Service);
			if (service is { Max: > 0 } && definition.FrameSize > service.Max)
				_d.Error(m.Location, $"{m.Name} is a {definition.FrameSize}-byte frame, past the {service.Max} bytes '{service.Name}' carries");
			_model.MessageDefinitions.Add(definition);
		}
	}

	//A telemetry's or share's period in nanoseconds, or 0 once its error is reported.
	private long Period(MessageSyntax m)
	{
		object every = _evaluator.Evaluate(m.Period, out string error);
		if (every == null)
			_d.Error(m.Location, $"{m.Name}'s period: {error}");
		else if (every is Name name)
			_d.Error(m.Location, $"{m.Name}'s period: '{name}' names no constant");
		else if (every is not Time time)
			_d.Error(m.Location, $"{m.Name} is sent every '{m.Period}', which is not a time; give it a unit, such as 20ms");
		else if (time.Nanoseconds <= 0 || time.Nanoseconds > long.MaxValue)
			_d.Error(m.Location, $"{m.Name} is sent every {time.Nanoseconds} ns; a period is positive");
		else
			return (long)time.Nanoseconds;
		return 0;
	}

	//How far into each period a telemetry or share goes, its phase, in nanoseconds, or 0 once its error is reported.
	private long Phase(MessageSyntax m, long period)
	{
		if (m.Phase == null)
			return 0;

		object at = _evaluator.Evaluate(m.Phase, out string error);
		if (at == null)
			_d.Error(m.Location, $"{m.Name}'s phase: {error}");
		else if (at is Name name)
			_d.Error(m.Location, $"{m.Name}'s phase: '{name}' names no constant");
		else if (at is not Time time)
			_d.Error(m.Location, $"{m.Name}'s phase is '{m.Phase}', which is not a time; give it a unit, such as 3ms");
		else if (time.Nanoseconds < 0 || (period > 0 && time.Nanoseconds >= period))
			_d.Error(m.Location, $"{m.Name}'s phase is {time.Nanoseconds} ns, which is not within its {period} ns period");
		else
			return (long)time.Nanoseconds;
		return 0;
	}

	//Makes each commands block from its file alone: each command typed with no node in view, the value it starts at and the CRC-32 its frames name it by.
	private void CommandBlocks(ModelSyntax syntax)
	{
		foreach (CommandsSyntax c in syntax.Commands)
		{
			if (!CheckIdentifier(c.Name, c.Location, "commands name"))
				continue;
			CommandBlock first = _model.CommandBlocks.FirstOrDefault(i => i.Name == c.Name);
			if (first != null)
			{
				_d.Error(c.Location, $"commands '{c.Name}' are defined twice, first at {first.Location}");
				continue;
			}

			CommandBlock block = new() { Name = c.Name, Service = c.Service, Location = c.Location };
			foreach (FieldSyntax f in c.Commands)
			{
				if (!CheckPath(f.Name, f.Location, "command name"))
					continue;
				Command flat = block.Commands.FirstOrDefault(i => i.Flat == f.Name.Replace('.', '_'));
				if (flat != null)
				{
					_d.Error(f.Location, flat.Name == f.Name ? $"commands '{c.Name}' list '{f.Name}' twice" : $"'{f.Name}' and '{flat.Name}' both flatten to {flat.Flat}, which names a command's tag");
					continue;
				}

				FieldType type = ResolveDefined(f.Type, "commands block");
				if (type == null)
					continue;
				if (!type.IsScalar)
				{
					_d.Error(f.Location, $"command '{f.Name}' is a {type}; a command is one value, a primitive or an enum");
					continue;
				}

				Value value = f.Default == null ? Value.Default(type) : Value.Parse(f.Default, type, _evaluator, _d, $"'{f.Name}'");
				if (value == null)
					continue;

				uint hash = Schema.Crc32(f.Name);
				Command other = block.Commands.FirstOrDefault(i => i.Hash == hash);
				if (other != null)
				{
					_d.Error(f.Location, $"commands '{other.Name}' and '{f.Name}' share a CRC-32, so a command frame cannot tell them apart");
					continue;
				}
				block.Commands.Add(new Command(f.Name, type, value, hash, f.Location));
			}
			_model.CommandBlocks.Add(block);
		}
	}

	//Makes each calc from its file: its params, its ports and what it keeps, each by its local name and typed with no node in view.
	private void Calcs(ModelSyntax syntax)
	{
		foreach (CalcSyntax c in syntax.Calcs)
		{
			if (!CheckIdentifier(c.Name, c.Location, "calc name"))
				continue;
			if (CalcReserved.Contains(c.Name))
			{
				_d.Error(c.Location, $"calc '{c.Name}' takes a name its own header declares inside it");
				continue;
			}
			Calc first = _model.Calcs.FirstOrDefault(i => i.Name == c.Name);
			if (first != null)
			{
				_d.Error(c.Location, $"calc '{c.Name}' is defined twice, first at {first.Location}");
				continue;
			}

			Calc calc = new() { Name = c.Name, Location = c.Location, Init = c.Init };
			foreach (FieldSyntax f in c.Params)
				CalcPort(calc, PortRole.Param, f.Type, f.Name, f.Default, false, f.Location);
			foreach (InputSyntax i in c.Inputs)
				CalcPort(calc, PortRole.Input, i.Type, i.Name, null, i.Prev, i.Location);
			foreach (FieldSyntax f in c.Outputs)
				CalcPort(calc, PortRole.Output, f.Type, f.Name, f.Default, false, f.Location);
			foreach (FieldSyntax f in c.State)
				CalcPort(calc, PortRole.State, f.Type, f.Name, f.Default, false, f.Location);
			_model.Calcs.Add(calc);
		}
	}

	//Adds one line of a calc, typed and checked against its others: a param is one value, and an output may start at a param's.
	private void CalcPort(Calc calc, PortRole role, TypeSyntax t, string name, ValueSyntax value, bool prev, Location location)
	{
		string what = role.ToString().ToLowerInvariant();
		if (role == PortRole.Param ? !CheckIdentifier(name, location, "param name") : !CheckPath(name, location, $"{what} name"))
			return;

		Port other = calc.Ports.FirstOrDefault(i => i.Name == name);
		if (other != null)
		{
			bool loop = (role == PortRole.Input && other.Role == PortRole.Output) || (role == PortRole.Output && other.Role == PortRole.Input);
			_d.Error(location, loop
				? $"calc '{calc.Name}' reads its own output '{name}', which out already holds"
				: $"calc '{calc.Name}' declares '{name}' twice, the first at {other.Location}");
			return;
		}
		Port group = calc.Ports.FirstOrDefault(i => i.Role == role && (i.Name.StartsWith(name + ".", StringComparison.Ordinal) || name.StartsWith(i.Name + ".", StringComparison.Ordinal)));
		if (group != null)
		{
			_d.Error(location, $"calc '{calc.Name}' declares '{name}' and '{group.Name}', so one is a field and also the group holding the other");
			return;
		}

		FieldType type = ResolveDefined(t, "calc");
		if (type == null)
			return;

		Value initial = role == PortRole.Input ? null : role == PortRole.Param && value == null ? null : Value.Default(type);
		string param = null;
		Port source = value is { Expr: NameSyntax start } && role == PortRole.Output ? calc.Params.FirstOrDefault(i => i.Name == start.Name) : null;
		if (source != null)
		{
			if (source.Type.Schema != type.Schema)
			{
				_d.Error(location, $"output '{name}' is a {type} but starts at param '{source.Name}', a {source.Type}");
				return;
			}
			param = source.Name;
			initial = null;
		}
		else if (value != null)
		{
			initial = Value.Parse(value, type, _evaluator, _d, $"'{name}'");
			if (initial == null)
				return;
		}

		Port port = new() { Role = role, Name = name, Type = type, Default = initial, Param = param, Prev = prev, Location = location };
		(role switch { PortRole.Param => calc.Params, PortRole.Input => calc.Inputs, PortRole.Output => calc.Outputs, _ => calc.State }).Add(port);
	}

	//Makes each node's calc instances in its file's order, setting their params and making the fields their outputs are wired to, each field with that one writer.
	private void CalcUses()
	{
		foreach (NodeSyntax n in _nodes)
		{
			Node node = Owner(n);
			if (node == null)
				continue;

			foreach (CalcUseSyntax u in n.Calcs)
			{
				Calc calc = _model.Calcs.FirstOrDefault(i => i.Name == u.Calc);
				if (calc == null)
					continue;

				string name = u.Name ?? calc.Name;
				if (!CheckIdentifier(name, u.Location, "calc instance name"))
					continue;
				CalcUse other = node.Calcs.FirstOrDefault(i => i.Name == name);
				if (other != null)
				{
					_d.Error(u.Location, $"{node.Name} has two calc instances named '{name}', the first at {other.Location}{(u.Name == null ? "; give this one a name of its own" : "")}");
					continue;
				}

				CalcUse use = new() { Name = name, Calc = calc, Node = node, Location = u.Location, Order = node.Calcs.Count };
				Dictionary<string, BindingSyntax> bindings = Bindings(use, u);
				_bindings[use] = bindings;
				SetParams(use, bindings);
				node.Calcs.Add(use);
				calc.Uses.Add(use);

				foreach (Port output in calc.Outputs)
				{
					bindings.TryGetValue(output.Name, out BindingSyntax binding);
					if (binding != null && (binding.Path == null || binding.Indices.Count > 0))
					{
						_d.Error(binding.Location, $"output '{output.Name}' writes a whole field, so it is wired to one by name, with no index");
						continue;
					}

					string global = binding?.Path ?? output.Name;
					Location location = binding?.Location ?? output.Location;
					if (!CheckTopLevel(node, global, location, "output"))
						continue;

					Field taken = node.Own.FirstOrDefault(i => i.Name == global);
					if (taken != null)
					{
						_d.Error(location, $"{node.Name}'s '{global}' would be written by both calc {taken.Calc} and calc {use}");
						continue;
					}

					Value value = output.Param == null ? output.Default : use.Params[calc.Params.FindIndex(i => i.Name == output.Param)] ?? Value.Default(output.Type);
					Field field = new() { Name = global, Type = output.Type, Default = value, Kind = FieldKind.Own, Location = location, Node = node, Calc = use };
					node.Own.Add(field);
					use.Outputs.Add(field);
				}
			}
		}

		foreach (Calc calc in _model.Calcs.Where(i => i.Uses.Count == 0))
			_d.Error(calc.Location, $"calc '{calc.Name}' is instanced by no node; add it to the calcs of each node that runs it");
	}

	//An instance's lines by local name, each naming a port or param of its calc once; any port left out is wired to the field of its own name.
	private Dictionary<string, BindingSyntax> Bindings(CalcUse use, CalcUseSyntax u)
	{
		Dictionary<string, BindingSyntax> bindings = new();
		foreach (BindingSyntax b in u.Bindings)
		{
			Port port = use.Calc.Ports.FirstOrDefault(i => i.Name == b.Local);
			if (port == null || port.Role == PortRole.State)
			{
				IEnumerable<string> names = use.Calc.Ports.Where(i => i.Role != PortRole.State).Select(i => i.Name);
				_d.Error(b.Location, $"calc '{use.Calc.Name}' has no port or param '{b.Local}'{SuggestName(b.Local, names)}");
				continue;
			}
			if (!bindings.TryAdd(b.Local, b))
				_d.Error(b.Location, $"{use.Node.Name}'s {use} sets '{b.Local}' twice");
		}
		return bindings;
	}

	//Sets each of a calc's params from the instance's lines, or its default when they leave it, leaving null one it could not set.
	private void SetParams(CalcUse use, Dictionary<string, BindingSyntax> bindings)
	{
		foreach (Port param in use.Calc.Params)
		{
			Value value = param.Default;
			if (bindings.TryGetValue(param.Name, out BindingSyntax b))
			{
				if (b.Indices.Count > 0)
					_d.Error(b.Location, $"param '{param.Name}' takes a value, not a field");
				else
					value = Value.Parse(b.Value, param.Type, _evaluator, _d, $"param '{param.Name}'");
			}
			else if (value == null)
			{
				_d.Error(use.Location, $"{use.Node.Name}'s {use} leaves {use.Calc.Name}'s param '{param.Name}' unset, and it has no default");
			}
			use.Params.Add(value);
		}
	}

	//Gates each calc instance a machine's phase names, so it runs only while that phase's flag for it is set.
	private void Gates()
	{
		foreach (Machine machine in _model.Machines)
		{
			foreach ((string block, Field flag) in machine.Blocks)
			{
				CalcUse use = machine.Node.Calcs.FirstOrDefault(i => i.Name == block);
				if (use == null)
					continue;
				if (use.Gate != null)
				{
					_d.Error(flag.Location, $"calc '{block}' is gated by both machine {use.Gate.Name} and machine {machine.Name}; one machine's phases gate a calc");
					continue;
				}

				use.Gate = machine;
				use.Flag = flag;
			}
		}
	}

	//Wires each instance's inputs: a field the node holds, or one element of it, of the type the calc says, read with prev exactly when its writer runs later in the cycle.
	private void CalcInputs()
	{
		foreach (CalcUse use in _model.Nodes.SelectMany(i => i.Calcs))
		{
			Node node = use.Node;
			foreach (Port input in use.Calc.Inputs)
			{
				_bindings[use].TryGetValue(input.Name, out BindingSyntax binding);
				if (binding != null && binding.Path == null)
				{
					_d.Error(binding.Location, $"input '{input.Name}' is wired to a field, such as Nav.Altitude, not given a value");
					continue;
				}

				string global = binding?.Path ?? input.Name;
				IReadOnlyList<int> indices = binding?.Indices ?? Array.Empty<int>();
				Location location = binding?.Location ?? input.Location;
				string wired = indices.Count == 0 ? global : $"{global}[{string.Join(", ", indices)}]";
				Field field = Reach(node, global, out string member, out FieldType type);
				if (field == null)
				{
					_d.Error(location, $"calc '{use}' reads '{global}', which is not a field of {node.Name}{Suggest(global, node)}");
					continue;
				}

				if (indices.Count > 0)
				{
					if (indices.Count != type.Extents.Count || indices.Where((i, d) => i < 0 || i >= type.Extents[d]).Any())
					{
						_d.Error(location, $"calc '{use}' reads '{wired}', which is not an element of {node.Name}'s {type} '{global}'");
						continue;
					}
					type = type.Element;
				}
				if (type.Schema != input.Type.Schema)
				{
					_d.Error(location, $"calc '{use}' reads '{wired}' as a {input.Type}, but {node.Name}'s is a {type}");
					continue;
				}

				string later = field.Kind switch
				{
					FieldKind.Own when field.Calc.Order > use.Order => $"calc {field.Calc}",
					FieldKind.Machine when field.Machine.After => $"machine {field.Machine.Name}",
					_ => null
				};
				if (later != null && !input.Prev)
					_d.Error(location, $"calc '{use}' reads '{wired}', which {later} writes later in {node.Name}'s cycle; read it with prev for last cycle's value, or run the writer first");
				else if (later == null && input.Prev)
					_d.Error(location, $"calc '{use}' reads '{wired}' with prev, but on {node.Name} it is written before {use} runs, so it holds this cycle's value; read it with input");

				use.Inputs.Add(new Wire(field, member, indices, location));
			}
		}
	}

	//The field a path names, or the field holding the struct member it names, with the member's path below the field and its type; null when it names neither.
	private static Field Reach(Node node, string path, out string member, out FieldType type)
	{
		member = null;
		type = null;
		Field field = node.Find(path);
		if (field != null)
		{
			type = field.Type;
			return field;
		}

		string[] parts = path.Split('.');
		for (int k = parts.Length - 1; k > 0; k--)
		{
			field = node.Find(string.Join('.', parts[..k]));
			if (field == null)
				continue;

			FieldType at = field.Type;
			foreach (string part in parts[k..])
			{
				StructMember inner = at.IsArray ? null : at.Struct?.Members.FirstOrDefault(i => i.Name == part);
				if (inner == null)
					return null;
				at = inner.Type;
			}
			member = string.Join('.', parts[k..]);
			type = at;
			return field;
		}
		return null;
	}

	//Refuses a phase's flag that gates no calc instance and that nothing reads, which is most likely an instance's name misspelled.
	private void Flags()
	{
		foreach (Machine machine in _model.Machines)
		{
			Node node = machine.Node;
			foreach ((string block, Field flag) in machine.Blocks)
			{
				if (node.Calcs.Any(i => i.Name == block))
					continue;

				bool read = node.Calcs.Any(i => i.Inputs.Any(w => w.Field == flag))
					|| node.Machines.Any(m => m.Triggers.Any(t => t.Conditions.Any(c => c.Field == flag)))
					|| node.Sends.Any(m => m.Fields.Any(w => w.Field == flag) || m.Gates.Any(w => w.Field == flag));
				if (!read)
					_d.Error(flag.Location, $"phase enables '{block}', which is no calc instance of {node.Name} and which nothing reads{SuggestName(block, node.Calcs.Select(i => i.Name))}");
			}
		}
	}

	//Gives each node's physical nodes the commands block its file lists, one at most, each command a field under the name the block gives it.
	private void Commands()
	{
		HashSet<string> listed = new();
		List<(CommandBlock, Node)> blocks = new();
		foreach (NodeDefinition definition in _model.Definitions)
		{
			List<ReferenceSyntax> references = _definitions[definition].Commands;
			if (references.Count > 1)
				_d.Error(references[1].Location, $"{definition.Name} lists commands '{references[0].Name}' and '{references[1].Name}'; a node takes one commands block");
			ReferenceSyntax r = references.FirstOrDefault();
			if (r == null)
				continue;
			CommandBlock block = _model.CommandBlocks.FirstOrDefault(i => i.Name == r.Name);
			if (block == null)
				continue;
			listed.Add(block.Name);
			blocks.AddRange(definition.Instances.Select(i => (block, i)));
		}

		foreach (CommandBlock block in _model.CommandBlocks.Where(i => !listed.Contains(i.Name)))
			_d.Error(block.Location, $"commands '{block.Name}' are listed by no node; name it as the commands of each node that takes them");

		foreach ((CommandBlock block, Node node) in blocks)
		{
			node.CommandBlock = block;
			node.CommandService = FindService(block.Service, block.Location, $"{node.Name}'s commands");
			foreach (Command command in block.Commands)
			{
				if (!CheckTopLevel(node, command.Name, command.Location, "command"))
					continue;

				Field field = new() { Name = command.Name, Type = command.Type, Default = command.Default, Kind = FieldKind.Command, Location = command.Location, Node = node, Hash = command.Hash };
				node.Commands.Add(field);
				node.Inputs.Add(field);
			}
		}
	}

	//Checks a field or command name, whose first part may not be Rx, a node's name or a machine's.
	private bool CheckTopLevel(Node node, string name, Location location, string what)
	{
		if (!CheckPath(name, location, $"{what} name"))
			return false;

		string first = name.Split('.')[0];
		if (first == "Rx")
		{
			_d.Error(location, $"'Rx' holds {node.Name}'s receive counts; name the {what} something else");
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

	private void MachineFields(List<(MachineSyntax, Machine)> machines)
	{
		foreach ((MachineSyntax m, Machine machine) in machines)
		{
			machine.CurrentState = AddMachineField(machine, "CurrentState", Scalar(machine.States), m.Location);
			machine.StateEntryTime = AddMachineField(machine, "StateEntryTime", Scalar(Primitive.I64), m.Location);
			if (machine.Phases != null)
				machine.CurrentPhase = AddMachineField(machine, "CurrentPhase", Scalar(machine.Phases), m.Location);

			foreach (StateSyntax s in m.States)
			{
				PhaseSyntax phase = m.Phases.FirstOrDefault(i => i.Name == s.Phase);
				if (phase == null)
					continue;

				foreach (string block in phase.Blocks)
				{
					if (machine.Blocks.Any(i => i.Block == block) || !CheckIdentifier(block, phase.Location, "block name"))
						continue;
					machine.Blocks.Add((block, AddMachineField(machine, $"Enabled.{block}", Scalar(Primitive.Bool), phase.Location)));
				}
			}

			foreach (FieldSyntax f in m.Outputs)
			{
				if (!CheckPath(f.Name, f.Location, "output name"))
					continue;
				if (MachineReserved.Contains(f.Name.Split('.')[0]))
				{
					_d.Error(f.Location, $"output '{f.Name}' takes a name the machine uses for its own fields");
					continue;
				}

				FieldType type = ResolveType(f.Type, machine.Node);
				if (type == null)
					continue;

				Value value = f.Default == null ? Value.Default(type) : Value.Parse(f.Default, type, _evaluator, _d, $"'{f.Name}'");
				if (value != null)
					machine.Outputs.Add(AddMachineField(machine, f.Name, type, f.Location, value));
			}

			machine.Tick = AddMachineField(machine, "Tick", Scalar(Primitive.U32), m.Location);
			machine.Pending = AddMachineField(machine, "Pending", Scalar(machine.Commands), m.Location);
		}
	}

	private static FieldType Scalar(Primitive primitive) => new(primitive, null, Array.Empty<int>());

	private static FieldType Scalar(EnumType type) => new(Primitive.U32, type, Array.Empty<int>());

	private static Field AddMachineField(Machine machine, string name, FieldType type, Location location, Value value = null)
	{
		Field field = new()
		{
			Name = $"{machine.Name}.{name}",
			Type = type,
			Default = value ?? Value.Default(type),
			Kind = FieldKind.Machine,
			Location = location,
			Node = machine.Node,
			Machine = machine
		};
		machine.Node.Inputs.Add(field);
		return field;
	}

	//Makes a message for each telemetry and share a node's file lists, each sending its definition's devices from the node's own fields.
	private void Messages()
	{
		Routes();
		HashSet<string> listed = new();
		foreach (NodeSyntax n in _nodes)
		{
			Node node = Owner(n);
			if (node == null)
				continue;

			foreach ((ReferenceSyntax reference, bool telemetry) in n.Telemetry.Select(i => (i, true)).Concat(n.ShareTx.Select(i => (i, false))))
			{
				MessageDefinition definition = _model.MessageDefinitions.FirstOrDefault(i => i.Name == reference.Name && i.Telemetry == telemetry);
				if (definition == null)
					continue;

				listed.Add(definition.Name);
				Message message = Declare(definition, node, reference.Location);
				if (message == null)
					continue;

				node.Sends.Add(message);
				foreach (Node receiver in message.Receivers)
					receiver.Receives.Add(message);
				_model.Messages.Add(message);
			}
		}

		foreach (MessageDefinition definition in _model.MessageDefinitions.Where(i => !listed.Contains(i.Name)))
		{
			string list = definition.Telemetry ? "telemetry" : "share_tx";
			_d.Error(definition.Location, $"{(definition.Telemetry ? "telemetry" : "share")} '{definition.Name}' is sent by no node; add it to its sender's {list}");
		}

		//A message may carry what another delivers, so fields settle over passes; each pass only adds, so the end is the same in any order.
		int limit = _model.Nodes.Count + 2;
		bool settled = false;
		for (int pass = 0; pass < limit && !settled; pass++)
		{
			Derive(false);
			settled = true;
			foreach (Message message in _model.Messages)
			{
				List<Wire> fields = Expand(message, false);
				if (!fields.Select(i => i.Path).SequenceEqual(message.Fields.Select(i => i.Path)))
				{
					message.Fields = fields;
					settled = false;
				}
			}
		}

		if (!settled)
		{
			_d.Error(_model.Messages[0].Location, "messages forward one another's fields in a loop, so no set of fields settles");
			return;
		}

		Derive(true);
		foreach (Message message in _model.Messages)
		{
			message.Fields = Expand(message, true);
			message.Gates = message.Definition.Gates.Select(i => Gate(message, i)).Where(i => i != null).ToList();
		}
	}

	//Reads each share's route from its name, and checks every node listing it in share_tx is its sender and every one in share_rx its receiver.
	private void Routes()
	{
		foreach (MessageDefinition share in _model.MessageDefinitions.Where(i => !i.Telemetry))
		{
			List<(NodeDefinition Sender, NodeDefinition Receiver)> routes = new();
			for (int at = share.Name.IndexOf("_to_", StringComparison.Ordinal); at > 0; at = share.Name.IndexOf("_to_", at + 1, StringComparison.Ordinal))
			{
				NodeDefinition from = _model.Definitions.FirstOrDefault(i => i.Name == share.Name[..at]);
				string rest = share.Name[(at + 4)..];
				if (from != null)
					routes.AddRange(_model.Definitions.Where(i => rest == i.Name || rest.StartsWith(i.Name + "_", StringComparison.Ordinal)).Select(i => (from, i)));
			}
			if (routes.Count == 0)
			{
				string a = _model.Definitions.FirstOrDefault()?.Name ?? "Fc";
				string b = _model.Definitions.Skip(1).FirstOrDefault()?.Name ?? "Pyro";
				_d.Error(share.Location, $"share '{share.Name}' is named for no route; name it <Sender>_to_<Receiver> after the nodes it goes between, as {a}_to_{b}, or <Sender>_to_<Receiver>_<Label> for another share on the route, as {a}_to_{b}_Status");
				continue;
			}
			if (routes.Count > 1)
			{
				_d.Error(share.Location, $"share '{share.Name}' could go {string.Join(" or ", routes.Select(i => $"from {i.Sender.Name} to {i.Receiver.Name}"))}; name it so only one route reads from it");
				continue;
			}
			_routes[share] = routes[0];
		}

		foreach (NodeSyntax n in _nodes)
		{
			Node node = Owner(n);
			if (node == null)
				continue;

			foreach (ReferenceSyntax reference in n.ShareTx)
			{
				MessageDefinition share = _model.MessageDefinitions.FirstOrDefault(i => !i.Telemetry && i.Name == reference.Name);
				if (share != null && _routes.TryGetValue(share, out var route) && route.Sender != node.Definition)
					_d.Error(reference.Location, $"{node.Definition.Name} lists '{share.Name}' in its share_tx, which by its name {route.Sender.Name} sends");
			}
			foreach (ReferenceSyntax reference in n.ShareRx)
			{
				MessageDefinition share = _model.MessageDefinitions.FirstOrDefault(i => !i.Telemetry && i.Name == reference.Name);
				if (share != null && _routes.TryGetValue(share, out var route) && route.Receiver != node.Definition)
					_d.Error(reference.Location, $"{node.Definition.Name} lists '{share.Name}' in its share_rx, which by its name goes to {route.Receiver.Name}");
			}
		}
	}

	//One of the sender's bool fields a message goes only while, which may be a member of one or a copy of a peer's.
	private Wire Gate(Message message, string gate)
	{
		Field field = Reach(message.Sender, gate, out string member, out FieldType type);
		if (field == null)
		{
			_d.Error(message.Location, $"{message} goes only while '{gate}', which is not a field of {message.Sender.Name}{Suggest(gate, message.Sender)}");
			return null;
		}
		if (type.Schema != "bool")
		{
			_d.Error(message.Location, $"{message} goes only while '{gate}', a {type}; a gate is a bool");
			return null;
		}
		return new Wire(field, member, Array.Empty<int>(), message.Location);
	}

	//Sends each node's console, when its file lists one, as Nighthawk's console frames: to the ground, or to no node on a sink.
	private void Consoles()
	{
		foreach (NodeSyntax n in _nodes)
		{
			Node node = Owner(n);
			ConsoleSyntax c = n.Console;
			if (node == null || c == null)
				continue;

			Service service = c.Service == null ? _model.Services.FirstOrDefault(i => i.Name == TelemetryService) : FindService(c.Service, c.Location, $"{node.Name}'s console");
			if (service == null)
			{
				if (c.Service == null)
					_d.Error(c.Location, $"a console goes on the service named '{TelemetryService}' unless it names another, and the model has none; add it to a _svc.yaml file");
				continue;
			}
			if (c.Service == null && !_visibility.Sees(c.Location, service.Location))
				_d.Error(c.Location, Visibility.Hidden($"service '{TelemetryService}', which a console goes on unless it names another,", service.Location));
			if (Frame.ConsoleSize > _mtu)
				_d.Error(c.Location, $"a console frame is {Frame.ConsoleSize} bytes, past the {_mtu} bytes a datagram carries");
			if (service.Max > 0 && Frame.ConsoleSize > service.Max)
				_d.Error(c.Location, $"a console frame is {Frame.ConsoleSize} bytes, past the {service.Max} bytes '{service.Name}' carries");
			node.ConsoleService = service;
			if (service.Sink)
				continue;

			List<Node> grounds = Grounds();
			if (grounds.Count == 0)
			{
				_d.Error(c.Location, $"a console goes to the physical nodes of the node named '{Ground}', and the manifest lists none");
				continue;
			}
			foreach (Node ground in grounds.Where(i => i != node))
			{
				node.ConsoleReceivers.Add(ground);
				ground.Consoles.Add(node);
			}
		}
	}

	//A telemetry or share as the node listing it sends it.
	private Message Declare(MessageDefinition m, Node sender, Location listed)
	{
		string full = $"{sender.Name}.{m.Name}";
		if (sender.Sends.Any(i => i.Name == m.Name))
		{
			_d.Error(listed, $"{sender.Name} lists '{m.Name}' twice");
			return null;
		}

		Service service = FindService(m.Service, m.Location, m.Name);
		if (service == null)
			return null;

		List<Node> receivers = new();
		if (m.Telemetry && service.Sink)
		{
			//A sink carries the frame to something outside the model, so no node takes it.
		}
		else if (m.Telemetry)
		{
			List<Node> grounds = Grounds();
			if (grounds.Count == 0)
			{
				_d.Error(m.Location, $"telemetry goes to the physical nodes of the node named '{Ground}', and the manifest lists none");
				return null;
			}
			if (grounds.Contains(sender))
			{
				_d.Error(listed, "the ground sends no telemetry to itself");
				return null;
			}
			receivers.AddRange(grounds);
		}
		else if (service.Sink)
		{
			_d.Error(m.Location, $"share '{m.Name}' goes on '{service.Name}', a sink no node hears; a frame for no node goes as telemetry");
			return null;
		}
		else
		{
			//A share goes to every physical node of its receiver whose node file lists it in share_rx, but the sender.
			if (!_routes.TryGetValue(m, out var route) || route.Sender != sender.Definition)
				return null;
			receivers.AddRange(_nodes.Where(i => i.ShareRx.Any(r => r.Name == m.Name)).Select(Owner).Where(i => i != null && i != sender && i.Definition == route.Receiver).Distinct());
			if (receivers.Count == 0)
			{
				bool listing = _nodes.Any(i => i.ShareRx.Any(r => r.Name == m.Name) && Owner(i)?.Definition == route.Receiver);
				_d.Error(listing ? listed : m.Location, listing ? $"share '{m.Name}' from {sender.Name} goes to no node" : $"share '{m.Name}' goes to {route.Receiver.Name}, whose node file lists it in no share_rx");
				return null;
			}
		}

		if (m.Period % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full} is sent every {m.Period} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return null;
		}
		if (m.Phase % sender.Period != 0)
		{
			_d.Error(m.Location, $"{full}'s phase is {m.Phase} ns, which is not a whole number of {sender.Name}'s {sender.Period} ns cycles");
			return null;
		}

		return new Message { Definition = m, Sender = sender, Receivers = receivers, Service = service };
	}

	//Rebuilds every node's mirrors and receipts from the messages' fields, reusing the field a previous pass made for a name.
	private void Derive(bool report)
	{
		foreach (Node node in _model.Nodes)
			node.Inputs.RemoveAll(i => i.Kind == FieldKind.Mirror || i.Kind == FieldKind.Receipt);

		Dictionary<(Node, string), Field> made = new();
		foreach (Message message in _model.Messages)
		{
			foreach (Node receiver in message.Receivers)
			{
				foreach (Wire source in message.Fields)
				{
					string name = $"{message.Sender.Name}.{source.Path}";
					if (made.TryGetValue((receiver, name), out Field other))
					{
						if (report)
							_d.Error(message.Location, $"{receiver.Name}'s '{name}' would be written by both {other.Writer} and {message}");
						continue;
					}

					Field mirror = Reuse(receiver, name, source.Type, source.Default, FieldKind.Mirror, message.Location);
					mirror.Source = source.Field;
					mirror.Writer = message;
					made[(receiver, name)] = mirror;
				}
			}
		}

		foreach (Node node in _model.Nodes)
		{
			Reuse(node, "Rx.Rejected", Scalar(Primitive.U32), null, FieldKind.Receipt, node.Location);
			if (node.Commands.Count > 0)
			{
				Reuse(node, "Rx.Commands.Valid", Scalar(Primitive.U32), null, FieldKind.Receipt, node.Location);
				Reuse(node, "Rx.Commands.Invalid", Scalar(Primitive.U32), null, FieldKind.Receipt, node.Location);
			}

			foreach (Message message in node.Receives)
			{
				string at = $"Rx.{message.Sender.Name}.{message.Name}";
				Reuse(node, $"{at}.Count", Scalar(Primitive.U32), null, FieldKind.Receipt, message.Location).Writer = message;
				Reuse(node, $"{at}.Time", Scalar(Primitive.I64), null, FieldKind.Receipt, message.Location).Writer = message;
				Reuse(node, $"{at}.Stamp", Scalar(Primitive.I64), null, FieldKind.Receipt, message.Location).Writer = message;
			}
		}
	}

	private Field Reuse(Node node, string name, FieldType type, Value value, FieldKind kind, Location location)
	{
		if (!_derived.TryGetValue((node, name), out Field field))
		{
			field = new Field { Name = name, Type = type, Default = value ?? Value.Default(type), Kind = kind, Location = location, Node = node };
			_derived[(node, name)] = field;
		}

		node.Inputs.Add(field);
		return field;
	}

	//The sender's field, or member of one, each of a message's devices is, in order, each of the type its definition gives it.
	private List<Wire> Expand(Message message, bool report)
	{
		List<Wire> fields = new();
		foreach (Device device in message.Definition.Devices)
		{
			Field field = Reach(message.Sender, device.Name, out string member, out FieldType type);
			if (field == null)
			{
				if (report)
					_d.Error(device.Location, $"'{device.Name}' is not a field of {message.Sender.Name}, or a member of one, which sends {message.Name}{Suggest(device.Name, message.Sender)}");
				continue;
			}
			if (report && type.Schema != device.Type.Schema)
				_d.Error(device.Location, $"{message.Name} carries '{device.Name}' as a {device.Type}, but {message.Sender.Name}'s is a {type}");
			fields.Add(new Wire(field, member, Array.Empty<int>(), device.Location));
		}

		return fields;
	}

	private void MachineLogic(List<(MachineSyntax, Machine)> machines)
	{
		foreach ((MachineSyntax m, Machine machine) in machines)
		{
			Node node = machine.Node;
			if (m.States.Count == 0)
			{
				_d.Error(m.Location, $"machine '{m.Name}' has no states");
				continue;
			}

			HashSet<string> states = new();
			foreach (StateSyntax s in m.States)
			{
				CheckIdentifier(s.Name, s.Location, "state name");
				if (!states.Add(s.Name))
					_d.Error(s.Location, $"machine '{m.Name}' declares state '{s.Name}' twice");
			}

			HashSet<string> triggers = new();
			List<string> raised = new();
			foreach (TriggerSyntax t in m.Triggers)
			{
				if (CheckIdentifier(t.Name, t.Location, "trigger name") && !triggers.Add(t.Name))
					_d.Error(t.Location, $"machine '{m.Name}' declares trigger '{t.Name}' twice");
				if (!CheckCommand(t.Command, t.Location))
					continue;

				List<Condition> conditions = new();
				foreach (ConditionSyntax c in t.Conditions)
				{
					Field field = Reach(node, c.Field, out string member, out FieldType type);
					if (field == null)
					{
						_d.Error(c.Location, $"trigger '{t.Name}' reads '{c.Field}', which is not a field of {node.Name}{Suggest(c.Field, node)}");
						continue;
					}
					if (!type.IsScalar)
					{
						_d.Error(c.Location, $"trigger '{t.Name}' reads '{c.Field}', a {type}; compare one value");
						continue;
					}
					if ((type.Enum != null || type.Primitive == Primitive.Bool) && c.Op is not "==" and not "!=")
					{
						_d.Error(c.Location, $"trigger '{t.Name}' compares '{c.Field}', a {type}, by {c.Op}; an enum or a bool compares only by == or !=");
						continue;
					}

					object threshold = _evaluator.Element(c.Value, type, out string error);
					if (threshold == null)
					{
						_d.Error(c.Location, $"trigger '{t.Name}': {error}");
						continue;
					}
					conditions.Add(new Condition(field, member, type, c.Op, threshold, c.Location));
				}

				machine.Triggers.Add(new Trigger(t.Name, t.Command, conditions, t.Location));
				if (!raised.Contains(t.Command))
					raised.Add(t.Command);
			}

			List<string> consumed = new();
			foreach (StateSyntax s in m.States)
			{
				MachineState state = new() { Name = s.Name, Phase = s.Phase, Location = s.Location };
				HashSet<string> commands = new();
				foreach (TransitionSyntax t in s.Transitions)
				{
					if (!CheckCommand(t.Command, t.Location))
						continue;
					if (!commands.Add(t.Command))
						_d.Error(t.Location, $"state '{s.Name}' acts on {t.Command} twice");
					if (!states.Contains(t.Target))
						_d.Error(t.Location, $"state '{s.Name}' moves to '{t.Target}' on {t.Command}, which is not a state");

					state.Transitions.Add(t);
					if (!consumed.Contains(t.Command))
						consumed.Add(t.Command);
				}

				for (int i = 0; i < s.Events.Count; i++)
				{
					EventSyntax e = s.Events[i];
					int tick = Tick(e, node);
					if (tick < 0)
						continue;
					if (e.Timeout != null)
					{
						if (i != s.Events.Count - 1)
							_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout} before the end of its sequence");
						if (!commands.Contains(e.Timeout))
							_d.Error(e.Location, $"state '{s.Name}' times out on {e.Timeout}, which it does not act on");
						if (!raised.Contains(e.Timeout))
							raised.Add(e.Timeout);
						state.Events.Add(new Event(tick, null, null, e.Timeout, e.Location));
						continue;
					}

					Field output = machine.Outputs.FirstOrDefault(o => o.Name == $"{m.Name}.{e.Output}");
					if (output == null)
					{
						_d.Error(e.Location, $"state '{s.Name}' writes '{e.Output}', which is not an output of machine '{m.Name}'");
						continue;
					}

					Value value = Value.Parse(e.Value, output.Type, _evaluator, _d, $"'{e.Output}'");
					if (value != null)
						state.Events.Add(new Event(tick, output, value, null, e.Location));
				}

				if (s.Phase != null && !m.Phases.Any(p => p.Name == s.Phase))
					_d.Error(s.Location, $"state '{s.Name}' is in phase '{s.Phase}', which the machine's phases do not declare");

				machine.StateList.Add(state);
			}

			foreach (string c in raised.Where(i => !consumed.Contains(i)))
				_d.Error(m.Location, $"command {c} is raised in machine '{m.Name}' but no state acts on it");
			foreach (string c in consumed.Where(i => !raised.Contains(i)))
				_d.Error(m.Location, $"command {c} is acted on in machine '{m.Name}' but no trigger or timeout raises it");

			HashSet<string> phases = new();
			foreach (PhaseSyntax p in m.Phases)
			{
				if (CheckIdentifier(p.Name, p.Location, "phase name") && p.Name == "None")
					_d.Error(p.Location, "'None' is the phase of a state with none");
				if (!phases.Add(p.Name))
					_d.Error(p.Location, $"machine '{m.Name}' declares phase '{p.Name}' twice");
				if (!m.States.Any(s => s.Phase == p.Name))
					_d.Error(p.Location, $"phase '{p.Name}' is declared but no state is in it");
				machine.PhaseList.Add(new Phase(p.Name, p.Blocks, p.Location));
			}

			List<string> reached = new() { m.States[0].Name };
			for (int i = 0; i < reached.Count; i++)
			{
				foreach (TransitionSyntax t in m.States.Where(s => s.Name == reached[i]).SelectMany(s => s.Transitions))
				{
					if (states.Contains(t.Target) && !reached.Contains(t.Target))
						reached.Add(t.Target);
				}
			}
			foreach (StateSyntax s in m.States.Where(s => !reached.Contains(s.Name)))
				_d.Error(s.Location, $"state '{s.Name}' is unreachable from '{m.States[0].Name}'");
		}
	}

	//An event's tick: a count of cycles, or a time that is a whole number of the node's cycles; -1 once its error is reported.
	private int Tick(EventSyntax e, Node node)
	{
		object at = _evaluator.Evaluate(e.Tick, out string error);
		if (at == null)
		{
			_d.Error(e.Location, $"a sequence's time: {error}");
			return -1;
		}

		BigInteger tick = at switch
		{
			BigInteger count => count,
			Time time when time.Nanoseconds % node.Period == 0 => time.Nanoseconds / node.Period,
			_ => -1
		};
		if (tick < 0 || tick > int.MaxValue)
		{
			string what = at is Time t ? $"{t.Nanoseconds} ns, which is not a whole number of {node.Name}'s {node.Period} ns cycles" : $"'{e.Tick}', which is not a count of cycles";
			_d.Error(e.Location, $"a sequence's time is {what}");
			return -1;
		}
		return (int)tick;
	}

	private bool CheckCommand(string command, Location location)
	{
		if (!CheckIdentifier(command, location, "command name"))
			return false;
		if (command == "NoCmd")
		{
			_d.Error(location, "'NoCmd' is a machine's idle command; name the command something else");
			return false;
		}
		return true;
	}

	//Checks every node's names stay apart in C++: field names, their flattened tags, groups against fields and the namespace's own names.
	private void Names()
	{
		foreach (Node node in _model.Nodes)
		{
			Dictionary<string, Field> names = new();
			Dictionary<string, Field> flats = new();
			foreach (Field field in node.Fields)
			{
				if (names.TryGetValue(field.Name, out Field other))
				{
					_d.Error(field.Location, $"{node.Name} has two fields named '{field.Name}', the other at {other.Location}");
					continue;
				}
				names[field.Name] = field;

				if (flats.TryGetValue(field.Flat, out other))
					_d.Error(field.Location, $"'{field.Name}' and '{other.Name}' both flatten to {field.Flat}, which names a field's tag");
				flats[field.Flat] = field;
			}

			foreach (Field field in node.Fields)
			{
				string prefix = field.Name + ".";
				Field inner = node.Fields.FirstOrDefault(i => i.InInputs == field.InInputs && i.Name.StartsWith(prefix, StringComparison.Ordinal));
				if (inner != null)
					_d.Error(field.Location, $"'{field.Name}' is a field and also the group holding '{inner.Name}'");
			}

			Dictionary<string, string> scope = Generated.ToDictionary(i => i, i => "a name every node's code holds");
			void Claim(string name, string what, Location location)
			{
				if (scope.TryGetValue(name, out string by))
					_d.Error(location, $"{what} needs the name {name} in {node.Name}'s namespace, which is {by}");
				else
					scope[name] = what;
			}

			foreach (EnumType e in node.Enums)
			{
				Claim(e.Name, $"enum {e.Name}", e.Location);
				Claim($"{e.Name}_NAMES", $"enum {e.Name}", e.Location);
			}
			foreach (Message m in node.Sends)
			{
				Claim(m.Name, $"message {m.Name}", m.Location);
				Claim($"Pack{m.Name}", $"message {m.Name}", m.Location);
			}
			foreach (Machine m in node.Machines)
				Claim($"Run{m.Name}", $"machine {m.Name}", m.Location);
			foreach (CalcUse c in node.Calcs)
			{
				Claim($"Run{c.Name}", $"calc instance {c.Name}", c.Location);
				if (c.Calc.Init)
					Claim($"Init{c.Name}", $"calc instance {c.Name}", c.Location);
			}
		}

		IEnumerable<EnumType> enums = _model.Enums.Concat(_model.Definitions.SelectMany(i => i.Scope?.Enums ?? new List<EnumType>()));
		foreach (ConstantSyntax c in _evaluator.Constants)
		{
			EnumType holder = enums.FirstOrDefault(i => i.Members.Contains(c.Name));
			if (holder != null)
				_d.Error(c.Location, $"constant '{c.Name}' has the name of {holder.SchemaName}'s member {c.Name}, so a value naming it could mean either");
		}

		foreach (NodeDefinition definition in _model.Definitions)
		{
			HashSet<string> scope = new() { "Name" };
			foreach (EnumType e in definition.Scope.Enums)
			{
				if (!scope.Add(e.Name) || !scope.Add($"{e.Name}_NAMES"))
					_d.Error(e.Location, $"enum {e.Name} needs a name in node {definition.Name}'s namespace that another already has");
			}
		}
	}

	//A frame says only its sender and its schema's hash, and a service carries it to every node listening there.
	private void Schemas()
	{
		foreach (IGrouping<string, Message> group in _model.Messages.GroupBy(i => $"{i.Sender.Name}:{Convert.ToHexString(i.Hash)}"))
		{
			List<Message> same = group.ToList();
			if (same.Count > 1)
				_d.Error(same[1].Location, $"{same[0]} and {same[1]} carry the same fields, so no node can tell their frames apart");
		}
	}

	//A type a file that stands alone names, a node's enum by its node, as Fc.Flight_State, since a physical node's name needs the manifest.
	private FieldType ResolveDefined(TypeSyntax t, string what)
	{
		int dot = t.Name.IndexOf('.');
		Node physical = dot < 0 ? null : _model.Find(t.Name[..dot]);
		if (physical != null)
		{
			_d.Error(t.Location, $"'{t.Name}': a {what} names a node's enum by its node, as {physical.Definition.Name}.{t.Name[(dot + 1)..]}, so it stands alone");
			return null;
		}
		return ResolveType(t, null);
	}

	private FieldType ResolveType(TypeSyntax t, Node node)
	{
		List<int> extents = new();
		foreach (ExprSyntax e in t.Extents)
		{
			object extent = _evaluator.Evaluate(e, out string error);
			if (extent == null)
			{
				_d.Error(t.Location, $"'{t}': {error}");
				return null;
			}
			if (extent is not BigInteger count || count <= 0 || count > int.MaxValue)
			{
				_d.Error(t.Location, $"'{t}': an array's extents are positive");
				return null;
			}
			extents.Add((int)count);
		}

		if (Primitives.TryParse(t.Name, out Primitive primitive))
			return new FieldType(primitive, null, extents);

		EnumType type;
		int dot = t.Name.IndexOf('.');
		if (dot < 0)
		{
			type = node?.FindEnum(t.Name);
			if (type == null)
				type = Seen(_model.FindEnum(t.Name), t, i => i.Location);
		}
		else
		{
			NodeDefinition owner = _model.Find(t.Name[..dot])?.Definition ?? _model.Definitions.FirstOrDefault(i => i.Name == t.Name[..dot]);
			type = (_model.Find(t.Name[..dot]) ?? owner?.Scope)?.FindEnum(t.Name[(dot + 1)..]);
			if (type != null && owner != null && !_visibility.Sees(t.Location, owner.Location))
				_d.Error(t.Location, Visibility.Hidden($"node {owner.Name}'s enum '{t.Name}'", owner.Location));
		}
		if (type != null)
			return new FieldType(Primitive.U32, type, extents);

		AliasType alias = dot < 0 ? Seen(_model.FindAlias(t.Name), t, i => i.Location) : null;
		if (alias != null)
			return new FieldType(alias, extents);
		StructType @struct = dot < 0 ? Seen(_model.FindStruct(t.Name), t, i => i.Location) : null;
		if (@struct != null)
			return new FieldType(@struct, extents);

		string enums = node == null ? "an enum of the model's, or <Node>.<Enum>, the way a calc names a node's" : $"an enum of {node.Name}'s or the model's, or <Node>.<Enum>";
		_d.Error(t.Location, $"'{t.Name}' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, a typedef or struct of the model's, {enums}");
		return null;
	}

	//A type of the model's a type names, reporting it when the naming file does not import the one declaring it.
	private T Seen<T>(T declared, TypeSyntax t, Func<T, Location> location) where T : class
	{
		if (declared != null && !_visibility.Sees(t.Location, location(declared)))
			_d.Error(t.Location, Visibility.Hidden($"type '{t.Name}'", location(declared)));
		return declared;
	}

	private bool CheckPath(string name, Location location, string what)
	{
		foreach (string segment in name.Split('.'))
		{
			if (!CheckIdentifier(segment, location, what))
				return false;
		}
		return true;
	}

	//Checks a name can be a C++ identifier the generated code uses as written.
	private bool CheckIdentifier(string name, Location location, string what)
	{
		if (!IdentifierPattern.IsMatch(name))
		{
			_d.Error(location, $"{what} '{name}' is not an identifier: a letter, then letters, digits and underscores");
			return false;
		}
		if (CppKeywords.Contains(name))
		{
			_d.Error(location, $"{what} '{name}' is a C++ keyword");
			return false;
		}
		if (name.EndsWith("_t"))
		{
			_d.Error(location, $"{what} '{name}' ends in _t, which the generated code keeps for its struct names");
			return false;
		}
		return true;
	}

	private static string SuggestName(string name, IEnumerable<string> names)
	{
		string best = names.OrderBy(i => Distance(name, i)).FirstOrDefault();
		return best != null && Distance(name, best) < 4 ? $" (did you mean '{best}'?)" : "";
	}

	private static string Suggest(string name, Node node)
	{
		string best = null;
		int distance = 4;
		foreach (Field field in node.Fields)
		{
			int d = Distance(name, field.Name);
			if (d < distance)
			{
				distance = d;
				best = field.Name;
			}
		}
		return best == null ? "" : $" (did you mean '{best}'?)";
	}

	internal static int Distance(string a, string b)
	{
		int[] previous = Enumerable.Range(0, b.Length + 1).ToArray();
		for (int i = 1; i <= a.Length; i++)
		{
			int[] current = new int[b.Length + 1];
			current[0] = i;
			for (int j = 1; j <= b.Length; j++)
				current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
			previous = current;
		}
		return previous[b.Length];
	}
}
