using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Ctrlgen.Ir;

//Lowers a resolved model to the IR: per node its types, fields, frame specs, messages, machines, calcs and runtime glue, then the model's index, round trips and a header per calc, telemetry, share and commands block.
public sealed class Lowering
{
	private static readonly FieldType BoolType = new(Primitive.Bool, null, Array.Empty<int>());
	private static readonly FieldType U16Type = new(Primitive.U16, null, Array.Empty<int>());
	private static readonly FieldType U32Type = new(Primitive.U32, null, Array.Empty<int>());

	private readonly Model _model;

	private Lowering(Model model)
	{
		_model = model;
	}

	public static IrProgram Lower(Model model)
	{
		Lowering lowering = new(model);
		List<Unit> units = new();
		foreach (Node node in model.Nodes)
		{
			units.Add(lowering.State(node));
			units.Add(lowering.Specs(node));
			units.Add(lowering.Messages(node));
			units.Add(lowering.Machines(node));
			units.Add(lowering.Calcs(node));
			units.Add(lowering.NodeUnit(node));
			units.Add(ProgramUnit(node));
		}
		units.AddRange(model.Definitions.Select(i => lowering.Types(i.Scope)));
		units.Add(ModelTypes(model));
		units.Add(lowering.ServicesUnit());
		units.Add(lowering.Index());
		units.Add(lowering.RoundTrips());
		units.AddRange(Definitions(model));
		units.AddRange(model.Calcs.Where(i => i.Params.Count > 0).Select(InstancesUnit));
		return new IrProgram(model, units);
	}

	//Lowers only the headers of the files that stand alone, as a render of one file writes, which are the same headers the whole model's lowering writes.
	public static IrProgram Standalone(Model model) => new(model, Definitions(model).ToList());

	private static IEnumerable<Unit> Definitions(Model model) =>
		model.Calcs.Select(CalcUnit).Concat(model.MessageDefinitions.Select(MessageUnit)).Concat(model.CommandBlocks.Select(CommandUnit));

	private static BuiltinType B(Builtin kind) => new(kind);

	private static Local L(string name) => new(name);

	private static Expr Access(Field field) => new Member(L(field.InInputs ? "in" : "state"), field.Name);

	private static Expr In(string path) => new Member(L("in"), path);

	private static UnitType StateType(Node node) => new(node, "State");

	private static UnitType InputsType(Node node) => new(node, "Inputs");

	private static Param StateParam(Node node, bool write = false) => new(new ReferenceType(StateType(node), !write), "state", $"{node.Name}'s own fields.", write ? ParamMode.InOut : ParamMode.In);

	private static Param InputsParam(Node node, bool write = false) => new(new ReferenceType(InputsType(node), !write), "in", $"{node.Name}'s inputs.", write ? ParamMode.InOut : ParamMode.In);

	private static Param NowParam(string doc = "The cycle's time.") => new(B(Builtin.Time), "now", doc);

	private static Param MemoryParam(Node node) => new(new ReferenceType(new UnitType(node, "Memory"), false), "memory", $"What {node.Name}'s calcs keep between cycles.", ParamMode.InOut);

	private static Param CycleParam() => new(new ReferenceType(B(Builtin.CalcCycle), true), "cycle", "The cycle's time and the node's period.");

	private static Stmt Do(Runtime function, params Expr[] args) => new Eval(new Call(function, args));

	private static Expr ServiceIndex(Service service) => new Constant(new Symbol(null, "Service", service.Name));

	private static Outcome Accepted => new(RxOutcome.Accepted);

	private static Outcome Ignored => new(RxOutcome.Ignored);

	private static Outcome Rejected => new(RxOutcome.Rejected);

	//The type parameter a function sending frames takes for its link, so the link's own type is known where it compiles.
	private static readonly TypeParam TransportType = new("T_transport", Interface.Transport, "The link's type.");

	private static Param TransportParam() => new(new ReferenceType(new ParamType(TransportType.Name), false), "transport", "The link the frames go out on.");

	private Unit Types(Node node)
	{
		List<Decl> decls = node.Enums.Select(i => (Decl)new EnumDecl(i, EnumDescription(node, i))).ToList();
		return new Unit(node, UnitKind.Types, decls, Array.Empty<(Node, UnitKind)>());
	}

	//The model's enums, then its typedefs and structs, each after any it names.
	private static Unit ModelTypes(Model model)
	{
		List<Decl> decls = model.Enums.Select(i => (Decl)new EnumDecl(i, $"The {i.Name} enum the model declares, which any node or calc names alone.")).ToList();
		HashSet<object> emitted = new();
		void Emit(FieldType type)
		{
			if (type.Alias != null && emitted.Add(type.Alias))
			{
				Emit(type.Alias.Target);
				decls.Add(new TypedefDecl(type.Alias, $"The {type.Alias.Name} type the model declares, another name for {type.Alias.Target}."));
			}
			else if (type.Alias == null && type.Struct != null && emitted.Add(type.Struct))
			{
				foreach (StructMember member in type.Struct.Members)
					Emit(member.Type);
				decls.Add(new StructDecl(type.Struct, $"The {type.Struct.Name} struct the model declares, which any node or calc names alone."));
			}
		}

		foreach (AliasType alias in model.Aliases)
			Emit(new FieldType(alias, Array.Empty<int>()));
		foreach (StructType @struct in model.Structs)
			Emit(new FieldType(@struct, Array.Empty<int>()));
		return new Unit(null, UnitKind.Types, decls, Array.Empty<(Node, UnitKind)>());
	}

	private string EnumDescription(Node node, EnumType type)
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
		return node.IsScope ? $"The {type.Name} enum node {node.Name} declares, which each of its physical nodes shares." : $"The {type.Name} enum {node.Name} declares.";
	}

	private Unit State(Node node)
	{
		List<Decl> decls = new()
		{
			new RecordDecl("State", node.Own, $"The fields {node.Name}'s calcs write, each one's outputs and no other's."),
			new RecordDecl("Inputs", node.Inputs, $"The fields generated code writes for {node.Name}: commands, machines, what peers send and receive counts."),
			new TableDecl("STATE_FIELDS", StateType(node), node.Own, "Every field of State, for code that walks them by name."),
			new TableDecl("INPUT_FIELDS", InputsType(node), node.Inputs, "Every field of Inputs, for code that walks them by name.")
		};

		List<Decl> tags = new();
		foreach (Field field in node.Fields)
		{
			UnitType holder = field.InInputs ? InputsType(node) : StateType(node);
			string parameter = field.InInputs ? "in" : "state";
			tags.Add(new ScopeDecl(field.Flat, new List<Decl>
			{
				new AliasDecl("type", new DataType(field.Type)),
				new ConstDecl(B(Builtin.Text), "NAME", new Text(field.Name)),
				new FunctionDecl("Get", new ReferenceType(new LocalType("type"), false), new[] { new Param(new ReferenceType(holder, false), parameter, null) }, new Stmt[] { new Return(Access(field)) }, null, Constant: true, OneLine: true),
				new FunctionDecl("Get", new ReferenceType(new LocalType("type"), true), new[] { new Param(new ReferenceType(holder, true), parameter, null) }, new Stmt[] { new Return(Access(field)) }, null, Constant: true, OneLine: true)
			}, $"The {field.Name} field.", true));
		}
		decls.Add(new ScopeDecl("Field", tags, "A tag per field, naming it and reaching it, for code generic over fields.", false));

		IEnumerable<(Node, UnitKind)> uses = node.Fields.SelectMany(i => i.Type.Owners()).Distinct().Select(i => (i, UnitKind.Types));
		return new Unit(node, UnitKind.State, decls, uses.ToList());
	}

	private Unit Specs(Node node)
	{
		List<Decl> decls = new()
		{
			new ConstDecl(B(Builtin.Size), "INDEX", new Number(node.Index), $"{node.Name}'s place among the model's nodes, which a transport addresses it by."),
			new ConstDecl(B(Builtin.NodeName), "NODE_NAME", new FixedText(node.Name, Frame.NodeSize), $"{node.Name}'s name as every frame's header carries it."),
			new ConstDecl(new ListType(B(Builtin.Size), node.Listens.Count), "LISTENS", new Aggregate(node.Listens.Select(ServiceIndex).ToList()), $"The services carrying a frame for {node.Name}, which it listens on.")
		};

		foreach (Message message in node.Sends)
		{
			string to = message.Receivers.Count == 0 ? "no node" : message.Telemetry ? "the ground as telemetry" : string.Join(" and ", message.Receivers.Select(i => i.Name));
			string at = message.Slot == 0 ? "" : $", {message.Definition.Phase} ns into each period";
			string gate = message.Gates.Count == 0 ? "" : $", while {string.Join(" and ", message.Gates.Select(i => i.Path))} {(message.Gates.Count == 1 ? "is" : "are")} true";
			decls.Add(new ScopeDecl(message.Name, new List<Decl>
			{
				new ConstDecl(B(Builtin.Text), "NAME", new Text(message.FullName)),
				new ConstDecl(B(Builtin.Cycle), "DIVIDER", new Number(message.Divider)),
				new ConstDecl(B(Builtin.Cycle), "SLOT", new Number(message.Slot)),
				new ConstDecl(B(Builtin.Size), "SERVICE", ServiceIndex(message.Service)),
				new ConstDecl(B(Builtin.FrameSpec), "SPEC", new Aggregate(new Expr[]
				{
					new Constant(new Symbol(node, null, "NODE_NAME")),
					L("HASH"),
					L("SCHEMA"),
					L("FRAGMENTS"),
					L("SIZE")
				}))
			}, $"The {message.Name} frame {node.Name} sends to {to} on {message.Service.Name}, every {message.Period} ns{at}{gate}.", true, new UnitType(null, $"{UnitKind.Message}.{message.Name}")));
		}

		if (node.ConsoleService != null)
		{
			string to = node.ConsoleReceivers.Count == 0 ? "no node" : string.Join(" and ", node.ConsoleReceivers.Select(i => i.Name));
			decls.Add(new ScopeDecl("Console", new List<Decl>
			{
				new ConstDecl(B(Builtin.Size), "SERVICE", ServiceIndex(node.ConsoleService)),
				new ConstDecl(B(Builtin.NodeName), "NODE_NAME", new Constant(new Symbol(node, null, "NODE_NAME")))
			}, $"Where {node.Name}'s console frames go, which Control::SendConsole packs what its console took into: to {to} on {node.ConsoleService.Name}.", true));
		}

		if (node.Commands.Count > 0)
		{
			List<Decl> tags = new();
			foreach (Field command in node.Commands)
			{
				tags.Add(new ScopeDecl(command.Flat, new List<Decl>
				{
					new ConstDecl(B(Builtin.Size), "SERVICE", ServiceIndex(node.CommandService)),
					new ConstDecl(B(Builtin.NodeName), "NODE_NAME", new Constant(new Symbol(node, null, "NODE_NAME")))
				}, $"The {command.Name} command.", true, new UnitType(null, $"{UnitKind.Command}.{node.CommandBlock.Name}.{command.Flat}")));
			}
			decls.Add(new ScopeDecl("Command", tags, $"A tag per command {node.Name} takes, which Control::SendCommand packs a frame from.", false));
		}

		List<Definition> definitions = node.Sends.Select(i => new Definition(UnitKind.Message, i.Name)).ToList();
		if (node.CommandBlock != null)
			definitions.Add(new Definition(UnitKind.Command, node.CommandBlock.Name));
		return new Unit(node, UnitKind.Specs, decls, new[] { ((Node)null, UnitKind.Services) }, Definitions: definitions);
	}

	private Unit Messages(Node node)
	{
		List<Decl> decls = new();
		IEnumerable<FieldType> types = node.Sends.Concat(node.Receives).SelectMany(i => i.Fields).Select(i => i.Type).Concat(node.Commands.Select(i => i.Type));
		foreach (IGrouping<string, FieldType> type in types.GroupBy(i => i.Schema).OrderBy(i => i.Key, StringComparer.Ordinal))
			decls.Add(new CheckDecl(new DataType(type.First()), type.First().Size));

		foreach (Message message in node.Sends)
		{
			List<Stmt> body = new() { Do(Runtime.WriteHeader, L("frame"), new Constant(new Symbol(node, message.Name, "SPEC")), L("now"), L("sequence")) };
			int offset = Frame.HeaderSize;
			foreach (Wire field in message.Fields)
			{
				body.Add(Do(Runtime.Put, new Offset(L("frame"), offset), Wired(field)));
				offset += field.Type.Size;
			}

			Param frame = new(new ReferenceType(new BufferType(new Constant(new Symbol(node, message.Name, "SIZE"))), false), "frame", "The frame.", ParamMode.Out);
			decls.Add(new FunctionDecl($"Pack{message.Name}", B(Builtin.Void),
				new[] { frame, StateParam(node), InputsParam(node), NowParam("The time the frame is stamped with."), new Param(B(Builtin.Cycle), "sequence", "The frame's place in the message's run, which picks its schema fragment.") },
				body, $"Packs a {message.Name} frame from {node.Name}'s fields."));
		}

		List<Stmt> send = new();
		foreach (Message message in node.Sends)
		{
			if (send.Count > 0)
				send.Add(new Gap());

			Expr divider = new Constant(new Symbol(node, message.Name, "DIVIDER"));
			List<Stmt> due = new()
			{
				new Declare(new BufferType(new Constant(new Symbol(node, message.Name, "SIZE"))), "frame"),
				new Eval(new Invoke(new Symbol(node, null, $"Pack{message.Name}"), new Expr[] { L("frame"), L("state"), L("in"), L("now"), new Binary(Op.Divide, L("cycle"), divider) }))
			};
			due.Add(Do(Runtime.Send, L("transport"), new Constant(new Symbol(node, message.Name, "SERVICE")), L("frame"), new SizeOf(L("frame"))));
			Expr when = new Binary(Op.Equal, new Binary(Op.Modulo, L("cycle"), divider), new Constant(new Symbol(node, message.Name, "SLOT")));
			foreach (Wire gate in message.Gates)
				when = new Binary(Op.And, when, Wired(gate));
			send.Add(new If(when, due));
		}
		if (node.ConsoleService != null)
		{
			if (send.Count > 0)
				send.Add(new Gap());
			send.Add(new Eval(new Call(Runtime.SendConsole, new Expr[] { L("transport"), L("now") }, new UnitType(node, "Console"))));
		}
		string console = node.ConsoleService == null ? "" : ", then a console frame of what its console took";
		decls.Add(new FunctionDecl("Send", B(Builtin.Void),
			new[] { TransportParam(), new Param(B(Builtin.Cycle), "cycle", $"{node.Name}'s cycle count."), NowParam(), StateParam(node), InputsParam(node) },
			send, $"Sends each message due on a cycle to its service, which carries it to its receivers{console}.", TypeParams: new[] { TransportType }));

		Param bytes = new(B(Builtin.FrameBytes), "frame", "The frame.");
		if (node.Commands.Count > 0)
		{
			List<Case> cases = new();
			foreach (Field command in node.Commands)
			{
				cases.Add(new Case(new Constant(new Symbol(node, $"Command.{command.Flat}", "HASH")), new Stmt[]
				{
					new If(new Call(Runtime.TakeCommand, command.Type.Enum == null ? new[] { L("frame"), Access(command) } : new[] { L("frame"), Access(command), new Number(command.Type.Enum.Members.Count) }), new Stmt[] { new Increment(In("Rx.Commands.Valid")), new Return(Accepted) })
				}));
			}

			decls.Add(new FunctionDecl("ReceiveCommand", B(Builtin.RxResult), new[] { bytes, InputsParam(node, true) }, new Stmt[]
			{
				new Switch(new Call(Runtime.CommandHash, new[] { L("frame") }), cases, true),
				new Increment(In("Rx.Commands.Invalid")),
				new Return(Rejected)
			}, $"Takes a command addressed to {node.Name} into its inputs, refusing an unknown name, a wrong type, a float that is not a number or an ordinal no member has.", "Accepted when a command took the value."));
		}

		List<Stmt> addressed = new()
		{
			new If(new Not(new Call(Runtime.IsFor, new Expr[] { L("frame"), new Constant(new Symbol(node, null, "NODE_NAME")) })), new Stmt[] { new Return(Ignored) })
		};
		if (node.Commands.Count > 0)
		{
			addressed.Add(new Return(new Invoke(new Symbol(node, null, "ReceiveCommand"), new Expr[] { L("frame"), L("in") })));
		}
		else
		{
			addressed.Add(new Increment(In("Rx.Rejected")));
			addressed.Add(new Return(Rejected));
		}
		int step = 1;
		Note Step(string text) => new($"Step {step++}: {text}");
		List<Stmt> receive = new()
		{
			Step("Take a command addressed to this node, and leave one addressed to another."),
			new If(new Call(Runtime.IsCommand, new Expr[] { L("frame"), L("length") }), addressed),
			new Gap()
		};

		IEnumerable<Node> heard = _model.Nodes.Where(i => i.ConsoleService != null && node.Listens.Contains(i.ConsoleService) && !node.Consoles.Contains(i));
		Expr From(Node sender) => new Call(Runtime.IsFor, new Expr[] { L("frame"), new Constant(new Symbol(sender, null, "NODE_NAME")) });
		if (node.Consoles.Count > 0 || heard.Any())
		{
			List<Stmt> show = node.Consoles.Select(i => (Stmt)new If(From(i), new Stmt[] { Do(Runtime.ShowConsole, L("frame")), new Return(Accepted) })).ToList();
			if (heard.Any())
				show.Add(new If(heard.Select(From).Aggregate((i, j) => new Binary(Op.Or, i, j)), new Stmt[] { new Return(Ignored) }));
			receive.Add(Step("Show the console frames of each node whose console comes here, and leave another's."));
			receive.Add(new If(new Call(Runtime.IsConsole, new Expr[] { L("frame"), L("length") }), show));
			receive.Add(new Gap());
		}

		receive.Add(Step("Take each message this node receives."));
		foreach (Message message in node.Receives)
		{
			List<Stmt> take = new();
			int offset = Frame.HeaderSize;
			foreach (Wire field in message.Fields)
			{
				take.Add(Do(Runtime.Get, new Offset(L("frame"), offset), In($"{message.Sender.Name}.{field.Path}")));
				offset += field.Type.Size;
			}
			take.Add(Do(Runtime.Received, L("frame"), In($"Rx.{message.Sender.Name}.{message.Name}"), L("now")));
			take.Add(new Return(Accepted));

			receive.Add(new If(new Call(Runtime.Matches, new Expr[] { L("frame"), L("length"), new Constant(new Symbol(message.Sender, message.Name, "SPEC")) }), take));
		}

		List<Message> others = _model.Messages.Where(i => node.Listens.Contains(i.Service) && !node.Receives.Contains(i)).ToList();
		if (others.Count > 0)
		{
			Expr known = others.Select(i => (Expr)new Call(Runtime.Matches, new Expr[] { L("frame"), L("length"), new Constant(new Symbol(i.Sender, i.Name, "SPEC")) })).Aggregate((i, j) => new Binary(Op.Or, i, j));
			receive.Add(new Gap());
			receive.Add(Step("Leave a message the model sends another node on a service this one listens on, its own among them."));
			receive.Add(new If(known, new Stmt[] { new Return(Ignored) }));
		}

		receive.Add(new Gap());
		receive.Add(Step("Count anything else, which no node of this model sent."));
		receive.Add(new Increment(In("Rx.Rejected")));
		receive.Add(new Return(Rejected));
		decls.Add(new FunctionDecl("Receive", B(Builtin.RxResult),
			new[] { bytes, new Param(B(Builtin.Size), "length", "The frame's length in bytes."), InputsParam(node, true), NowParam("The time it arrived.") },
			receive, $"Takes one frame from a service {node.Name} listens on into its inputs.", "Accepted when a message or command took it, Ignored when it was for another node, Rejected when nothing in the model sent it."));

		IEnumerable<Node> peers = node.Receives.Concat(others).Select(i => i.Sender).Append(node).Distinct();
		IEnumerable<(Node, UnitKind)> uses = peers.Select(i => (i, UnitKind.Specs)).Append((node, UnitKind.State));
		return new Unit(node, UnitKind.Messages, decls, uses.ToList());
	}

	private Unit Machines(Node node)
	{
		List<Decl> decls = node.Machines.Select(i => (Decl)Machine(i)).ToList();
		return new Unit(node, UnitKind.Machines, decls, new[] { (node, UnitKind.State) });
	}

	//One cycle in Orion's order: raise a command, take its transition, set the phase's flags, apply the tick's events, trace, tick.
	private static FunctionDecl Machine(Machine m)
	{
		Expr field(string name) => In($"{m.Name}.{name}");
		Expr state(string name) => new EnumMember(m.States, name);
		Expr command(string name) => new EnumMember(m.Commands, name);
		Expr pending = field("Pending");
		Expr current = field("CurrentState");

		List<Stmt> body = new();
		List<Case> raise = new();
		foreach (MachineState s in m.StateList)
		{
			List<Stmt> arm = new();
			foreach (Trigger t in m.Triggers.Where(t => s.Transitions.Any(x => x.Command == t.Command)))
			{
				Expr condition = new Binary(Op.Equal, pending, command("NoCmd"));
				foreach (Condition c in t.Conditions)
					condition = new Binary(Op.And, condition, new Binary(Operator(c.Op), c.Member == null ? Access(c.Field) : new Member(Access(c.Field), c.Member), new Literal(c.Type, c.Threshold)));
				arm.Add(new If(condition, new Stmt[] { new Assign(pending, command(t.Command)) }));
			}
			if (arm.Count > 0)
				raise.Add(new Case(state(s.Name), arm));
		}
		if (raise.Count > 0)
		{
			body.Add(new Note("Step 1: Raise the first command whose trigger holds, among those the state acts on."));
			body.Add(new Switch(current, raise, true));
			body.Add(new Gap());
		}

		body.Add(new Note("Step 2: Take the pending command's transition, then clear it."));
		List<Case> leave = new();
		foreach (MachineState s in m.StateList.Where(i => i.Transitions.Count > 0))
		{
			List<Stmt> arm = s.Transitions.Select(t => (Stmt)new If(new Binary(Op.Equal, pending, command(t.Command)), new Stmt[]
			{
				new Assign(current, state(t.Target)),
				new Assign(field("Tick"), new Literal(U32Type, BigInteger.Zero)),
				new Assign(field("StateEntryTime"), L("now"))
			})).ToList();
			leave.Add(new Case(state(s.Name), arm));
		}
		if (leave.Count > 0)
			body.Add(new Switch(current, leave, true));
		body.Add(new Assign(pending, command("NoCmd")));

		if (m.Phases != null)
		{
			body.Add(new Gap());
			body.Add(new Note("Step 3: Set the phase and enable its blocks, on every cycle so the first is no special case."));
			List<Case> dispatch = new();
			foreach (MachineState s in m.StateList)
			{
				IReadOnlyList<string> running = m.Running(s);
				List<Stmt> arm = m.Blocks.Select(b => (Stmt)new Assign(field($"Enabled.{b.Block}"), new Literal(BoolType, running.Contains(b.Block)))).ToList();
				arm.Add(new Assign(field("CurrentPhase"), new EnumMember(m.Phases, s.Phase ?? "None")));
				dispatch.Add(new Case(state(s.Name), arm));
			}
			body.Add(new Switch(current, dispatch, false));
		}

		List<Case> act = new();
		foreach (MachineState s in m.StateList.Where(i => i.Events.Count > 0))
		{
			List<Stmt> arm = new();
			foreach (int tick in s.Events.Select(e => e.Tick).Distinct())
			{
				List<Stmt> writes = new();
				foreach (Event e in s.Events.Where(e => e.Tick == tick))
				{
					if (e.Timeout != null)
					{
						writes.Add(new Assign(pending, command(e.Timeout)));
						continue;
					}
					foreach ((Leaf leaf, object value) in e.Output.Type.Leaves().Zip(e.Value.Elements))
						writes.Add(new Assign(Reach(Access(e.Output), leaf), new Literal(leaf.Type, value)));
				}
				arm.Add(new If(new Binary(Op.Equal, field("Tick"), new Literal(U32Type, new BigInteger(tick))), writes));
			}
			act.Add(new Case(state(s.Name), arm));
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
			body.Add(Do(Runtime.PrintText, new Text($"{m.Name} state=")));
			body.Add(Do(Runtime.Print, current));
			foreach (Field output in m.Outputs)
			{
				body.Add(Do(Runtime.PrintText, new Text($" {output.Name[(m.Name.Length + 1)..]}=")));
				body.Add(Do(Runtime.Print, Access(output)));
			}
			body.Add(Do(Runtime.PrintText, new Text("\n")));
		}

		body.Add(new Gap());
		body.Add(new Increment(field("Tick")));

		return new FunctionDecl($"Run{m.Name}", B(Builtin.Void),
			new[] { StateParam(m.Node), InputsParam(m.Node, true), NowParam("The cycle's time, which stamps a state's entry.") },
			body, $"Runs the {m.Name} machine one cycle.");
	}

	private static Op Operator(string op) => op switch
	{
		"==" => Op.Equal,
		"!=" => Op.NotEqual,
		"<" => Op.Less,
		"<=" => Op.LessEqual,
		">" => Op.Greater,
		_ => Op.GreaterEqual
	};

	//The scalar a leaf of a value's type is, reached through its array slots and struct members.
	private static Expr Reach(Expr value, Leaf leaf)
	{
		foreach (Step step in leaf.Steps)
			value = step.Member != null ? new Member(value, step.Member) : new At(value, step.Indices);
		return value;
	}

	//A value as an expression: a literal for a scalar, braces around each slot for an array and each member for a struct.
	private static Expr ValueExpr(FieldType type, Value value)
	{
		int at = 0;
		Expr Next(FieldType t)
		{
			if (t.IsArray && t.Struct != null && t.Extents.Count > 1)
				return new Aggregate(Enumerable.Range(0, t.Extents[0]).Select(_ => Next(t.Inner)).ToList());
			if (t.IsArray)
				return new Aggregate(Enumerable.Range(0, t.Count).Select(_ => Next(t.Element)).ToList());
			if (t.Struct != null)
				return new Aggregate(t.Struct.Members.Select(i => Next(i.Type)).ToList());
			return new Literal(t, value.Elements[at++]);
		}
		return Next(type);
	}

	//A calc's header: views of the fields it reads and writes, what it keeps, the params each instance sets, and the Run and any Init its sources define, each a template on an instance's params when it has any.
	private static Unit CalcUnit(Calc calc)
	{
		List<Decl> members = new();
		List<Param> run = new();
		List<Param> init = new();
		if (calc.Inputs.Count > 0)
		{
			members.Add(new ViewDecl("Inputs", Slots(calc.Inputs), false, $"What {calc.Name} reads, by its own names: each a field another writer owns, a prev one still holding last cycle's value."));
			run.Add(new Param(new ReferenceType(new LocalType("Inputs"), true), "in", "The fields it reads."));
			init.Add(new Param(new ReferenceType(new LocalType("Inputs"), true), "in", "The fields it reads, as the instances started before it left them."));
		}
		if (calc.Outputs.Count > 0)
		{
			members.Add(new ViewDecl("Outputs", Slots(calc.Outputs), true, $"What {calc.Name} writes, by its own names: each the field an instance wires it to, which nothing else can write."));
			run.Add(new Param(new ReferenceType(new LocalType("Outputs"), true), "out", "The fields it writes, each holding what it wrote last cycle.", ParamMode.InOut));
			init.Add(new Param(new ReferenceType(new LocalType("Outputs"), true), "out", "The fields it writes, each at its default.", ParamMode.InOut));
		}
		if (calc.State.Count > 0)
		{
			members.Add(new RecordDecl("State", Slots(calc.State), $"What {calc.Name} keeps between cycles, apart for each instance."));
			run.Add(new Param(new ReferenceType(new LocalType("State"), false), "self", "What it keeps between cycles.", ParamMode.InOut));
			init.Add(new Param(new ReferenceType(new LocalType("State"), false), "self", "What it keeps between cycles, each at its default.", ParamMode.InOut));
		}

		Param[] values = null;
		string defined = "once for every instance";
		if (calc.Params.Count > 0)
		{
			members.Add(new RecordDecl("Params", Slots(calc.Params), $"The values each instance of {calc.Name} sets, which Init and Run take as their template argument."));
			values = new[] { new Param(new LocalType("Params"), "param", "The values its instance set, constant where it compiles.") };
			defined = $"as a template on its params and instances by including calc/instances/{calc.Name}.h after it";
		}
		if (calc.Init)
			members.Add(new FunctionDecl("Init", B(Builtin.Void), init, null, $"Starts one instance of {calc.Name} before its first cycle, which its sources define {defined}.", TemplateValues: values));
		run.Add(CycleParam());
		members.Add(new FunctionDecl("Run", B(Builtin.Void), run, null, $"Runs one instance of {calc.Name} one cycle, which its sources define {defined}.", TemplateValues: values));

		ScopeDecl scope = new(calc.Name, members, $"The {calc.Name} calc, which any node may instance, each instance wired to fields of its own.", true);
		return new Unit(null, UnitKind.Calc, new Decl[] { scope }, TypeUses(calc.Ports.Select(i => i.Type)), new Definition(UnitKind.Calc, calc.Name));
	}

	//A calc's explicit instantiations: its Init and Run for each set of params the model's instances of it give, which its sources include once they define them.
	private static Unit InstancesUnit(Calc calc)
	{
		string scope = $"Calc.{calc.Name}";
		IrType Of(string part, bool constant) => new ReferenceType(new UnitType(null, $"{scope}.{part}"), constant);
		List<IrType> parts = new();
		if (calc.Inputs.Count > 0)
			parts.Add(Of("Inputs", true));
		if (calc.Outputs.Count > 0)
			parts.Add(Of("Outputs", true));
		if (calc.State.Count > 0)
			parts.Add(Of("State", false));

		List<Decl> decls = new();
		HashSet<string> made = new();
		foreach (CalcUse use in calc.Uses)
		{
			if (!made.Add(ParamsKey(calc, use)))
				continue;
			Expr values = ParamsValue(calc, use);
			if (calc.Init)
				decls.Add(new InstantiateDecl(new Symbol(null, scope, "Init"), values, parts));
			decls.Add(new InstantiateDecl(new Symbol(null, scope, "Run"), values, parts.Append(new ReferenceType(B(Builtin.CalcCycle), true)).ToList()));
		}
		return new Unit(null, UnitKind.Instances, decls, Array.Empty<(Node, UnitKind)>(), new Definition(UnitKind.Instances, calc.Name), new[] { new Definition(UnitKind.Calc, calc.Name) });
	}

	//An instance's params as the template argument its calc's Init and Run take.
	private static Expr ParamsValue(Calc calc, CalcUse use) =>
		new Construct(new UnitType(null, $"Calc.{calc.Name}.Params"), new Bind(Slots(calc.Params), calc.Params.Select((p, i) => ValueExpr(p.Type, use.Params[i])).ToList()));

	//What tells two instances' params apart as template arguments: each scalar as its type holds it, so two that round to one f32 are one.
	private static string ParamsKey(Calc calc, CalcUse use) => string.Join("|", calc.Params.SelectMany((p, i) => p.Type.Leaves().Zip(use.Params[i].Elements, (leaf, value) =>
		leaf.Type.Primitive == Primitive.F32 && leaf.Type.Enum == null ? ((float)(double)value).ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture))));

	//The headers declaring the types a definition names, the model's and each node's whose enums it names, in name order.
	private static List<(Node, UnitKind)> TypeUses(IEnumerable<FieldType> types) =>
		types.SelectMany(i => i.Owners()).Distinct().OrderBy(i => i?.Name, StringComparer.Ordinal).Select(i => (i, UnitKind.Types)).ToList();

	//A telemetry's or share's header, from its file alone: its frame's schema, hash and size, its period, and a struct of its devices, which Control::Put packs as the frame does.
	private static Unit MessageUnit(MessageDefinition definition)
	{
		List<Field> devices = definition.Devices.Select(i => new Field { Name = i.Name, Type = i.Type, Default = Value.Default(i.Type), Location = i.Location }).ToList();
		List<Decl> members = new()
		{
			new ConstDecl(B(Builtin.Text), "NAME", new Text(definition.Name)),
			new ConstDecl(B(Builtin.Text), "SCHEMA_TEXT", new Text(definition.Schema)),
			new ConstDecl(new TableType(B(Builtin.Byte), definition.Stream.Length), "SCHEMA", new Bytes(definition.Stream)),
			new ConstDecl(B(Builtin.Hash), "HASH", new Bytes(definition.Hash)),
			new ConstDecl(new DataType(U16Type), "FRAGMENTS", new Literal(U16Type, new BigInteger(definition.Fragments))),
			new ConstDecl(B(Builtin.Size), "SIZE", new Number(definition.FrameSize)),
			new ConstDecl(B(Builtin.Time), "PERIOD", new Number(definition.Period)),
			new ConstDecl(B(Builtin.Time), "PHASE", new Number(definition.Phase)),
			new RecordDecl("Payload", devices, "The devices the frame carries, each at its default, which Each hands Control::Put and its kin in the frame's order.", true)
		};

		string what = definition.Telemetry ? $"telemetry, which each node listing it sends on {definition.Service}" : $"share, which goes on {definition.Service} along the route its name says";
		string at = definition.Phase == 0 ? "" : $", {definition.Phase} ns into each period";
		string gate = definition.Gates.Count == 0 ? "" : $", while its sender's {string.Join(" and ", definition.Gates)} {(definition.Gates.Count == 1 ? "is" : "are")} true";
		List<Decl> decls = new()
		{
			new ScopeDecl(definition.Name, members, $"The {definition.Name} {what}, every {definition.Period} ns{at}{gate}.", true),
			new CheckDecl(new UnitType(null, $"{definition.Name}.Payload"), definition.PayloadSize)
		};
		return new Unit(null, UnitKind.Message, decls, TypeUses(definition.Devices.Select(i => i.Type)), new Definition(UnitKind.Message, definition.Name));
	}

	//A commands block's header, from its file alone: a tag per command, naming it, its type and the CRC-32 its frames carry, which each node taking them adds its own name and service to.
	private static Unit CommandUnit(CommandBlock block)
	{
		List<Decl> tags = block.Commands.Select(i => (Decl)new ScopeDecl(i.Flat, new List<Decl>
		{
			new AliasDecl("type", new DataType(i.Type)),
			new ConstDecl(B(Builtin.Text), "NAME", new Text(i.Name)),
			new ConstDecl(new DataType(U32Type), "HASH", new Literal(U32Type, new BigInteger(i.Hash)))
		}, $"The {i.Name} command.", true)).ToList();

		ScopeDecl scope = new(block.Name, tags, $"The {block.Name} commands, which the ground sends on {block.Service} to each node taking them.", false);
		return new Unit(null, UnitKind.Command, new Decl[] { scope }, TypeUses(block.Commands.Select(i => i.Type)), new Definition(UnitKind.Command, block.Name));
	}

	//A calc's ports as the slots of a view or record, each at its default.
	private static List<Field> Slots(IEnumerable<Port> ports) => ports.Select(i => new Field { Name = i.Name, Type = i.Type, Default = i.Default ?? Value.Default(i.Type), Location = i.Location }).ToList();

	//A node's calcs: what each keeps between cycles, and a function per calc that binds its views to the node's fields and runs it.
	private Unit Calcs(Node node)
	{
		List<Param> memory = node.Calcs.Where(i => i.Calc.State.Count > 0).Select(i => new Param(new UnitType(null, $"Calc.{i.Calc.Name}.State"), i.Name, null)).ToList();
		List<Decl> decls = new() { new HolderDecl("Memory", memory, $"What each of {node.Name}'s calc instances keeps between cycles.") };
		foreach (CalcUse use in node.Calcs)
		{
			Calc calc = use.Calc;
			string scope = $"Calc.{calc.Name}";
			List<Stmt> bind = new();
			List<Expr> args = new();
			if (calc.Inputs.Count > 0)
			{
				List<Expr> inputs = use.Inputs.Select(Wired).ToList();
				bind.Add(new Declare(new UnitType(null, $"{scope}.Inputs"), "inputs", new Bind(Slots(calc.Inputs), inputs)));
				args.Add(L("inputs"));
			}
			if (calc.Outputs.Count > 0)
			{
				bind.Add(new Declare(new UnitType(null, $"{scope}.Outputs"), "outputs", new Bind(Slots(calc.Outputs), use.Outputs.Select(Access).ToList())));
				args.Add(L("outputs"));
			}
			if (calc.State.Count > 0)
				args.Add(new Member(L("memory"), use.Name));
			Expr values = calc.Params.Count > 0 ? ParamsValue(calc, use) : null;

			if (calc.Init)
			{
				List<Stmt> init = bind.Append(new Eval(new Invoke(new Symbol(null, scope, "Init"), args, values))).ToList();
				decls.Add(new FunctionDecl($"Init{use.Name}", B(Builtin.Void), new[] { StateParam(node, true), InputsParam(node), MemoryParam(node) },
					init, use.Name == calc.Name ? $"Starts the {calc.Name} calc on {node.Name}'s fields." : $"Starts {use.Name}, an instance of the {calc.Name} calc, on {node.Name}'s fields."));
			}

			List<Stmt> body = bind.Append(new Eval(new Invoke(new Symbol(null, scope, "Run"), args.Append(L("cycle")).ToList(), values))).ToList();
			decls.Add(new FunctionDecl($"Run{use.Name}", B(Builtin.Void), new[] { StateParam(node, true), InputsParam(node), MemoryParam(node), CycleParam() },
				body, use.Name == calc.Name ? $"Runs the {calc.Name} calc on {node.Name}'s fields." : $"Runs {use.Name}, an instance of the {calc.Name} calc, on {node.Name}'s fields."));
		}

		return new Unit(node, UnitKind.Calcs, decls, new[] { (node, UnitKind.State) }, Definitions: node.Calcs.Select(i => new Definition(UnitKind.Calc, i.Calc.Name)).Distinct().ToList());
	}

	//What an input is wired to: a field, a member of it, or one element of either.
	private static Expr Wired(Wire wire)
	{
		Expr value = wire.Member == null ? Access(wire.Field) : new Member(Access(wire.Field), wire.Member);
		return wire.Indices.Count == 0 ? value : new At(value, wire.Indices);
	}

	private Unit NodeUnit(Node node)
	{
		Param bytes = new(B(Builtin.FrameBytes), "frame", "The frame.");
		Param length = new(B(Builtin.Size), "length", "The frame's length in bytes.");
		Param cycle = new(B(Builtin.Cycle), "cycle", "The node's cycle count.");

		List<Stmt> run = new();
		if (node.Calcs.Count > 0)
			run.Add(new Declare(B(Builtin.CalcCycle), "cycle", new Aggregate(new Expr[] { L("now"), L("PERIOD") })));
		foreach (Machine machine in node.Machines.Where(i => !i.After))
			run.Add(new Eval(new Invoke(new Symbol(node, null, $"Run{machine.Name}"), new Expr[] { L("state"), L("in"), L("now") })));
		foreach (CalcUse use in node.Calcs)
		{
			Stmt call = new Eval(new Invoke(new Symbol(node, null, $"Run{use.Name}"), new Expr[] { L("state"), L("in"), L("memory"), L("cycle") }));
			run.Add(use.Flag == null ? call : new If(Access(use.Flag), new[] { call }));
		}
		foreach (Machine machine in node.Machines.Where(i => i.After))
			run.Add(new Eval(new Invoke(new Symbol(node, null, $"Run{machine.Name}"), new Expr[] { L("state"), L("in"), L("now") })));

		List<Decl> decls = new()
		{
			new ScopeDecl("Node", new List<Decl>
			{
				new AliasDecl("state_t", StateType(node)),
				new AliasDecl("inputs_t", InputsType(node)),
				new AliasDecl("memory_t", new UnitType(node, "Memory")),
				new ConstDecl(B(Builtin.Text), "NAME", new Text(node.Name)),
				new ConstDecl(B(Builtin.Size), "INDEX", new Constant(new Symbol(node, null, "INDEX"))),
				new ConstDecl(new DataType(U32Type), "RATE", new Literal(U32Type, new BigInteger(node.Rate))),
				new ConstDecl(B(Builtin.Time), "PERIOD", new Number(node.Period)),
				new ConstDecl(new DataType(BoolType), "CONSOLE", new Literal(BoolType, node.ConsoleService != null)),
				new ConstDecl(new ViewType(B(Builtin.Service)), "SERVICES", new Constant(new Symbol(null, null, "SERVICES"))),
				new ConstDecl(new ViewType(B(Builtin.Size)), "LISTENS", new Constant(new Symbol(node, null, "LISTENS"))),
				new FunctionDecl("Init", B(Builtin.Void), new[] { StateParam(node, true), InputsParam(node), MemoryParam(node) },
					node.Calcs.Where(i => i.Calc.Init).Select(i => (Stmt)new Eval(new Invoke(new Symbol(node, null, $"Init{i.Name}"), new Expr[] { L("state"), L("in"), L("memory") }))).ToList(),
					"Starts each calc instance that has an Init, in the node's order, before its first cycle."),
				new FunctionDecl("Receive", B(Builtin.RxResult), new[] { bytes, length, InputsParam(node, true), NowParam("The time it arrived.") },
					new Stmt[] { new Return(new Invoke(new Symbol(node, null, "Receive"), new Expr[] { L("frame"), L("length"), L("in"), L("now") })) },
					$"Takes one frame into {node.Name}'s inputs.", "Accepted when a message or command took it, Ignored when it was for another node, Rejected when nothing in the model sent it."),
				new FunctionDecl("Run", B(Builtin.Void), new[] { StateParam(node, true), InputsParam(node, true), MemoryParam(node), NowParam() }, run,
					"Runs the machines that go before the calcs, then each calc in the node's order while its gate's phase enables it, then the machines that go after."),
				new FunctionDecl("Send", B(Builtin.Void), new[] { TransportParam(), cycle, NowParam(), StateParam(node), InputsParam(node) },
					new Stmt[] { new Eval(new Invoke(new Symbol(node, null, "Send"), new Expr[] { L("transport"), L("cycle"), L("now"), L("state"), L("in") })) },
					"Sends each message due on a cycle.", TypeParams: new[] { TransportType })
			}, $"{node.Name} as Control::Node runs it.", true)
		};

		UnitKind[] kinds = { UnitKind.Calcs, UnitKind.Machines, UnitKind.Messages, UnitKind.Specs, UnitKind.State };
		return new Unit(node, UnitKind.Node, decls, kinds.Select(i => (node, i)).Append(((Node)null, UnitKind.Services)).ToList());
	}

	//The program a node's own exe is: the node, fixed when it builds, which the platform's main for one node runs.
	private static Unit ProgramUnit(Node node)
	{
		Decl alias = new AliasDecl("node_t", new UnitType(node, "Node"), $"The node this program runs, {node.Name}, fixed when it builds.");
		return new Unit(node, UnitKind.Program, new[] { alias }, new[] { (node, UnitKind.Node) });
	}

	//Every service: an index per name, and a table of each one's name, address and port, which a transport opens.
	private Unit ServicesUnit()
	{
		List<Decl> indices = _model.Services.Select(i => (Decl)new ConstDecl(B(Builtin.Size), i.Name, new Number(i.Index), $"The {i.Name} service, at {i.Endpoint}.")).ToList();
		List<Expr> entries = _model.Services.Select(i => (Expr)new Aggregate(new Expr[]
		{
			new Text(i.Name),
			new Aggregate(i.Address.Select(j => (Expr)new Number(j)).ToList()),
			new Number(i.Port)
		})).ToList();

		List<Decl> decls = new()
		{
			new ScopeDecl("Service", indices, "An index per service, which a frame's spec and a node's listens name it by.", false),
			new ConstDecl(new ListType(B(Builtin.Service), _model.Services.Count), "SERVICES", new Aggregate(entries), "Every service's name, address and port, by index.")
		};
		return new Unit(null, UnitKind.Services, decls, Array.Empty<(Node, UnitKind)>());
	}

	private Unit Index()
	{
		List<Decl> decls = new()
		{
			new ConstDecl(B(Builtin.Size), "NODE_COUNT", new Number(_model.Nodes.Count), "How many nodes the model has, which sizes a bus."),
			new ConstDecl(new TableType(B(Builtin.Text), _model.Nodes.Count), "NODE_NAMES", new Aggregate(_model.Nodes.Select(i => (Expr)new Text(i.Name)).ToList()), "Every node's name, by index."),
			new AliasDecl("Nodes", new NodeListType(_model.Nodes), "Every node as one type, from which a platform's main picks the node it runs.")
		};
		return new Unit(null, UnitKind.Model, decls, _model.Nodes.Select(i => (i, UnitKind.Node)).ToList());
	}

	//A check per message and receiver, and per command: pack values unlike every default, receive them, and compare.
	private Unit RoundTrips()
	{
		List<Decl> decls = new();
		List<string> checks = new();
		Expr failures = L("failures");
		Stmt fail = new Increment(failures);

		foreach (Message message in _model.Messages)
		{
			foreach (Node receiver in message.Receivers)
			{
				string name = $"RoundTrip_{message.Sender.Name}_{message.Name}_{receiver.Name}";
				checks.Add(name);

				List<Stmt> body = new()
				{
					new Declare(StateType(message.Sender), "state", Zeroed: true),
					new Declare(InputsType(message.Sender), "in", Zeroed: true)
				};
				for (int k = 0; k < message.Fields.Count; k++)
				{
					Wire field = message.Fields[k];
					int i = 0;
					foreach ((Leaf leaf, object initial) in field.Type.Leaves().Zip(field.Default.Elements))
						body.Add(new Assign(Reach(Wired(field), leaf), new Literal(leaf.Type, Distinct(leaf.Type, initial, k, i++))));
				}
				body.Add(new Declare(new BufferType(new Constant(new Symbol(message.Sender, message.Name, "SIZE"))), "frame"));
				body.Add(new Eval(new Invoke(new Symbol(message.Sender, null, $"Pack{message.Name}"), new Expr[] { L("frame"), L("state"), L("in"), new Number(123), new Number(0) })));
				body.Add(new Gap());
				body.Add(new Declare(InputsType(receiver), "out", Zeroed: true));
				body.Add(new Declare(B(Builtin.Int), "failures", new Number(0)));
				body.Add(new If(new Binary(Op.NotEqual, new Invoke(new Symbol(receiver, null, "Receive"), new Expr[] { L("frame"), new SizeOf(L("frame")), L("out"), new Number(456) }), Accepted), new[] { fail }));
				foreach (Wire field in message.Fields)
				{
					Expr mirror = new Member(L("out"), $"{message.Sender.Name}.{field.Path}");
					body.Add(new If(new Not(new Call(Runtime.Same, new[] { mirror, Wired(field) })), new[] { fail }));
				}
				Expr receipt = new Member(L("out"), $"Rx.{message.Sender.Name}.{message.Name}");
				Expr wrong = new Binary(Op.Or, new Binary(Op.Or,
					new Binary(Op.NotEqual, new Member(receipt, "Count"), new Number(1)),
					new Binary(Op.NotEqual, new Member(receipt, "Time"), new Number(456))),
					new Binary(Op.NotEqual, new Member(receipt, "Stamp"), new Number(123)));
				body.Add(new If(wrong, new[] { fail }));
				body.AddRange(Report($"RoundTrip: {message} to {receiver.Name}: "));
				body.Add(new Return(failures));

				decls.Add(new FunctionDecl(name, B(Builtin.Int), Array.Empty<Param>(), body,
					$"Packs {message} from values unlike every default and checks {receiver.Name} receives each one.", "The checks that failed, 0 when every one passed."));
			}
		}

		foreach (Node node in _model.Nodes)
		{
			for (int k = 0; k < node.Commands.Count; k++)
			{
				Field command = node.Commands[k];
				string name = $"RoundTrip_{node.Name}_{command.Flat}";
				checks.Add(name);

				List<Stmt> body = new()
				{
					new Declare(new DataType(command.Type), "value", new Literal(command.Type, Distinct(command.Type, command.Default.Elements[0], k, 0))),
					new Declare(new BufferType(new Number(Frame.CommandSize)), "frame"),
					new Eval(new Call(Runtime.PackCommand, new Expr[] { L("frame"), L("value"), new Number(123) }, new UnitType(node, $"Command.{command.Flat}"))),
					new Gap(),
					new Declare(InputsType(node), "in", Zeroed: true),
					new Declare(B(Builtin.Int), "failures", new Number(0)),
					new If(new Binary(Op.NotEqual, new Invoke(new Symbol(node, null, "Receive"), new Expr[] { L("frame"), new SizeOf(L("frame")), L("in"), new Number(456) }), Accepted), new[] { fail }),
					new If(new Binary(Op.Or, new Binary(Op.NotEqual, Access(command), L("value")), new Binary(Op.NotEqual, In("Rx.Commands.Valid"), new Number(1))), new[] { fail })
				};
				body.AddRange(Report($"RoundTrip: {node.Name}'s {command.Name}: "));
				body.Add(new Return(failures));

				decls.Add(new FunctionDecl(name, B(Builtin.Int), Array.Empty<Param>(), body,
					$"Packs {node.Name}'s {command.Name} command with a value unlike its default and checks {node.Name} takes it.", "The checks that failed, 0 when every one passed."));
			}
		}

		List<Stmt> all = new() { new Declare(B(Builtin.Int), "failures", new Number(0)) };
		all.AddRange(checks.Select(i => (Stmt)new AddTo(failures, new Invoke(new Symbol(null, null, i), Array.Empty<Expr>()))));
		all.Add(new Return(failures));
		decls.Add(new FunctionDecl("RoundTrip", B(Builtin.Int), Array.Empty<Param>(), all, "Runs every message's and command's round trip.", "The checks that failed, 0 when every one passed."));

		return new Unit(null, UnitKind.RoundTrip, decls, new[] { ((Node)null, UnitKind.Model) });
	}

	private static IEnumerable<Stmt> Report(string what)
	{
		yield return new If(new Binary(Op.NotEqual, L("failures"), new Number(0)), new Stmt[]
		{
			Do(Runtime.PrintText, new Text(what)),
			Do(Runtime.Print, L("failures")),
			Do(Runtime.PrintText, new Text(" checks failed\n"))
		});
	}

	//A value for scalar i of the k'th field that differs from its default, so a scalar the trip loses shows.
	private static object Distinct(FieldType type, object initial, int k, int i)
	{
		if (type.Enum != null)
			return type.Enum.Members.Count < 2 ? initial : ((int)initial + 1 + i) % type.Enum.Members.Count;
		if (type.Primitive == Primitive.Bool)
			return !(bool)initial;
		if (Primitives.IsFloat(type.Primitive))
		{
			double value = k + 0.25 + i * 0.5;
			return value == (double)initial ? value + 1 : value;
		}

		BigInteger min = Primitives.Min(type.Primitive);
		BigInteger span = Primitives.Max(type.Primitive) - min + 1;
		BigInteger candidate = min + (BigInteger.Abs(min) + k * 7 + i + 1) % span;
		return candidate == (BigInteger)initial ? min + (candidate - min + 1) % span : candidate;
	}
}
