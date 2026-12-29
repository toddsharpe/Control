using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ctrlgen.EvalExpressions;
using C = ctrlgen.CreateNodes;
using D = ctrlgen.FindDeps;
using G = ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class EvalExpressions
	{
		public static Vehicle Run(C.Vehicle vehicle, Errors errors) => new Expander(vehicle, errors).Run();

		private sealed class Expander(C.Vehicle vehicle, Errors errors)
		{
			private readonly G.Symbols _symbols = vehicle.Symbols;
			private readonly Evaluator _evaluator = new(vehicle.Symbols, errors);
			private readonly Dictionary<string, Typedef> _typedefs = [];
			private readonly HashSet<string> _resolving = [];
			private readonly Dictionary<string, BlockDefinition> _definitions = [];
			private readonly Dictionary<string, Message> _messages = [];
			private readonly Dictionary<string, CommandSet> _commandSets = [];
			private readonly Dictionary<string, AlarmSet> _alarms = [];
			private readonly Dictionary<string, Machine> _machines = [];
			private readonly List<Service> _services = [];

			public Vehicle Run()
			{
				_evaluator.Settle();
				foreach (G.Constant constant in _symbols.Constants)
				{
					object value = _evaluator.Settled(constant);
					if (value is Name unknown && !_symbols.Enums.Any(i => i.Members.Contains(unknown.Text)))
						errors.Add(constant.Name.At, $"constant '{constant.Name.Value}' is '{unknown.Text}', which names no constant and no enum's member{Spelling.Suggest(unknown.Text, _symbols.ConstantNames.Concat(_symbols.Enums.SelectMany(i => i.Members)))}");
					else if (value is BigInteger whole && (whole < long.MinValue || whole > ulong.MaxValue))
						errors.Add(constant.Name.At, $"constant '{constant.Name.Value}' is {whole}, which no integer type holds; a constant is from i64's least to u64's most");
				}
				foreach (G.EnumType e in _symbols.Enums)
				{
					if (Primitives.ByName.ContainsKey(e.Name) || e.Name == DataType.ServiceName)
						errors.Add(e.At, $"enum '{e.Name}' takes the name of a type every model has; name it apart");
					else if (_symbols.Typedefs.TryGetValue(e.Name, out G.Typedef hides))
						errors.Add(e.At, $"enum '{e.Name}' takes the name of the typedef at {hides.Name.At.File}:{hides.Name.At.Line}, which is what a field of that type would be; name one of them apart");
				}
				foreach (D.File file in _symbols.Files.Of("svc"))
				{
					foreach (P.Service service in (file.Model as P.ServicesFile)?.Services ?? [])
						Service(service);
				}
				foreach (string name in _symbols.Typedefs.Keys)
					Typedef(name);
				List<Node> nodes = vehicle.Nodes.Select(i => Node(i, null)).Where(i => i != null).ToList();
				List<Constant> constants = _symbols.Constants.Select(i => new Constant(i.Name.Value, _evaluator.Settled(i), i.File)).Where(i => i.Value != null).ToList();
				List<BlockDefinition> definitions = _symbols.Files.Of(Phases.FindDeps.Block).Select(Definition).Where(i => i != null).ToList();
				List<Message> messages = _symbols.Files.Of("telem").Concat(_symbols.Files.Of("share")).Select(Message).Where(i => i != null).ToList();
				List<AlarmSet> alarms = _symbols.Files.Of("alarms").Select(Alarms).Where(i => i != null).ToList();
				foreach (D.File file in _symbols.Files.Of("sm").Where(i => _symbols.Files.Manifest != null || i == _symbols.Files.Root))
					Machine(file);
				List<Machine> machines = _machines.Values.Where(i => i != null).ToList();
				List<CommandSet> commandSets = _symbols.Files.Of("commands").Select(Commands).Where(i => i != null).ToList();
				return new Vehicle(vehicle.Name, _services, constants, _symbols.Enums, _typedefs.Values.Where(i => i != null).ToList(), definitions, messages, alarms, machines, commandSets, nodes, _symbols.Names);
			}

			private void Service(P.Service s)
			{
				string name = s.Name.Value;
				bool local = Flag(s.Local, "local");
				if (local && (s.Address != null || s.Port != null))
				{
					errors.Add(s.At, $"service '{name}' is shared memory, so it has no address or port");
					return;
				}
				byte[] address = new byte[4];
				int port = 0;
				if (!local)
				{
					if (s.Address == null || s.Port == null)
					{
						errors.Add(s.At, $"a service needs '{(s.Address == null ? "address" : "port")}'");
						return;
					}
					string[] octets = s.Address.Value.Split('.');
					bool valid = octets.Length == 4;
					for (int i = 0; valid && i < 4; i++)
						valid = byte.TryParse(octets[i], NumberStyles.None, CultureInfo.InvariantCulture, out address[i]) && address[i].ToString(CultureInfo.InvariantCulture) == octets[i];
					if (!valid)
					{
						errors.Add(s.Address.At, $"expected an IPv4 address such as 239.255.47.1, found '{s.Address.Value}'");
						return;
					}
					if (!Integer(s.Port, "a port", out port))
						return;
					if (port < 1 || port > 65535)
					{
						errors.Add(s.Port.At, $"port {port} is not between 1 and 65535");
						return;
					}
				}
				int max = 0;
				if (s.Max != null)
				{
					if (!Integer(s.Max, "the most bytes a frame on it may have", out max))
						return;
					if (max < Frame.HeaderSize || (!local && max > Frame.Mtu))
					{
						errors.Add(s.Max.At, $"a frame of {max} bytes at most: a service's frames hold the {Frame.HeaderSize}-byte header and fit the {Frame.Mtu} bytes a receiver takes");
						return;
					}
				}
				long? limit = null;
				if (s.Limit != null)
				{
					if (s.Limit.Value == "show")
					{
						limit = 0;
					}
					else if (long.TryParse(s.Limit.Value.Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out long bits) && bits >= 1)
					{
						limit = bits;
					}
					else
					{
						errors.Add(s.Limit.At, $"service '{name}' has limit '{s.Limit.Value}': a limit is show, to report its link budget, or the bits per second it carries at most, as 10000000 for 10 Mbit/s");
						return;
					}
				}
				Service first = _services.FirstOrDefault(i => i.Name == name);
				if (first != null)
				{
					errors.Add(s.Name.At, $"service '{name}' is declared twice, first at {first.At.File}:{first.At.Line}");
					return;
				}
				Service sharing = local ? null : _services.FirstOrDefault(i => !i.Local && i.Port == port);
				if (sharing != null)
				{
					errors.Add(s.At, $"services '{sharing.Name}' and '{name}' share port {port}; give each its own");
					return;
				}
				_services.Add(new Service(name, address, port, max, local, limit, s.At));
			}

			private bool Integer(P.Text text, string what, out int value)
			{
				if (int.TryParse(text.Value.Replace("_", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value))
					return true;
				errors.Add(text.At, $"expected {what}, found '{text.Value}'");
				return false;
			}

			private bool Flag(P.Text text, string what)
			{
				if (text == null || text.Value == "false")
					return false;
				if (text.Value != "true")
					errors.Add(text.At, $"{what} is true or false, not '{text.Value}'");
				return text.Value == "true";
			}

			private Typedef Typedef(string name)
			{
				if (_typedefs.TryGetValue(name, out Typedef known))
					return known;
				G.Typedef declared = _symbols.Typedefs[name];
				if (Primitives.ByName.ContainsKey(name) || name == DataType.ServiceName)
				{
					errors.Add(declared.Name.At, $"typedef '{name}' takes the name of a type every model has; name it apart");
					return _typedefs[name] = null;
				}
				if (!_resolving.Add(name))
				{
					errors.Add(declared.Name.At, $"typedef '{name}' is defined in terms of itself");
					return null;
				}
				DataType target = Type(declared.Target, declared.File, null);
				_resolving.Remove(name);
				if (target != null && !target.IsScalar)
				{
					errors.Add(declared.Target.At, $"typedef '{name}' names one value; the field it types gives any extents");
					target = null;
				}
				return _typedefs[name] = target == null ? null : new Typedef(name, target, declared.File);
			}

			private DataType Type(P.Text text, string file, string owner, bool list = false, List<string> variables = null)
			{
				string name;
				List<Expr> extents;
				bool isList;
				try
				{
					(name, extents, isList) = Scalar.Type(text.Value);
				}
				catch (ScalarError e)
				{
					errors.Add(text.At, e.Message);
					return null;
				}
				if (name == DataType.ServiceName)
				{
					errors.Add(text.At, $"'{DataType.ServiceName}' is the type of a block's param alone, which is given a service's name");
					return null;
				}
				if (isList && !list)
				{
					errors.Add(text.At, $"'{text.Value}' is a list, which only a block's input may be");
					return null;
				}

				DataType element = null;
				if (variables != null && variables.Contains(name))
				{
					element = DataType.Bool with { Variable = name };
				}
				else if (Primitives.ByName.TryGetValue(name, out Primitive primitive))
				{
					element = DataType.Of(primitive);
				}
				else if (_symbols.Typedefs.TryGetValue(name, out G.Typedef typedef))
				{
					if (!_symbols.Sees(file, typedef.File))
					{
						errors.Add(text.At, G.Symbols.Hidden($"typedef '{name}'", typedef.File));
						return null;
					}
					Typedef alias = Typedef(name);
					if (alias == null)
						return null;
					element = alias.Target with { Alias = alias };
				}
				else
				{
					G.EnumType found = _symbols.Enum(null, name);
					int dot = name.IndexOf('.');
					if (found == null && dot > 0)
					{
						string holder = name[..dot];
						string kind = vehicle.Nodes.FirstOrDefault(i => i.Name == holder)?.Kind ?? holder;
						found = _symbols.Enum(kind, name[(dot + 1)..]);
					}
					if (found == null && owner != null)
						found = _symbols.Enum(owner, name);
					if (found == null)
					{
						errors.Add(text.At, $"'{name}' is not a type: use bool, u8 to u64, i8 to i64, f32, f64, a typedef of the model's, an enum of the model's, or <Node>.<Enum>, the way a block names a node's");
						return null;
					}
					if (found.Owner != owner && !_symbols.Sees(file, found.File))
					{
						errors.Add(text.At, _symbols.Files.ByPath[found.File].Kind == "sm"
							? $"enum '{found.SchemaName}' is made by the machine in {found.File}, which this file does not import; add the node that runs it to its imports{(found.Owner == null ? "" : $", as {found.Owner}_node")}"
							: G.Symbols.Hidden($"enum '{found.SchemaName}'", found.File));
						return null;
					}
					element = DataType.Of(found);
				}

				List<int> sizes = [];
				foreach (Expr extent in extents)
				{
					object value = _evaluator.Evaluate(extent, file, out string error);
					if (value is not BigInteger size || size < 1 || size > 65535)
					{
						errors.Add(text.At, value == null ? $"extent '{extent}': {error}" : $"extent '{extent}' is {Evaluator.Show(value)}; an array holds a whole number of elements, one at least");
						return null;
					}
					sizes.Add((int)size);
				}
				BigInteger count = sizes.Aggregate(BigInteger.One, (i, j) => i * j);
				if (count > DataType.MostElements)
				{
					errors.Add(text.At, $"'{text.Value}' holds {count} elements, past the {DataType.MostElements} an array may");
					return null;
				}
				return element with { Extents = sizes, IsList = isList };
			}

			private List<Field> Fields(List<P.Field> fields, string file, string owner, HashSet<string> names, string what, List<string> variables = null)
			{
				List<Field> result = [];
				foreach (P.Field field in fields)
				{
					DataType type = Type(field.Type, file, owner, false, variables);
					if (!names.Add(field.Name.Value))
						errors.Add(field.Name.At, $"{what} names '{field.Name.Value}' twice");
					else if (type != null)
						result.Add(new Field(field.Name.Value, type, field.At));
				}
				return result;
			}

			private Value ParamValue(P.Value written, DataType type, string file, string what)
			{
				if (!type.IsService)
					return _evaluator.Value(written, type, file, what);
				if (written.Scalar == null)
				{
					errors.Add(written.At, $"{what} is a service, so it is given one service's name");
					return null;
				}
				return new Value([written.Scalar]);
			}

			private BlockDefinition Definition(D.File file)
			{
				if (_definitions.TryGetValue(file.Path, out BlockDefinition known))
					return known;
				if (file.Model is not P.BlockDefinition definition)
					return _definitions[file.Path] = null;
				string name = definition.Name.Value;
				HashSet<string> names = [];
				List<string> types = definition.Types.Select(i => i.Value).ToList();
				for (int i = 0; i < types.Count; i++)
				{
					if (Primitives.ByName.ContainsKey(types[i]) || types[i] == DataType.ServiceName)
						errors.Add(definition.Types[i].At, $"block {name}'s type '{types[i]}' takes the name of a type every model has; name it apart, as T");
					else if (types.IndexOf(types[i]) != i)
						errors.Add(definition.Types[i].At, $"block {name} names type '{types[i]}' twice");
				}
				if (types.Count > 0 && definition.Params.Count > 0)
					errors.Add(definition.Params[0].At, $"block {name} takes types, {string.Join(", ", types)}, so it takes no params");
				List<Param> parameters = [];
				foreach (P.Param param in definition.Params)
				{
					DataType type = param.Type.Value == DataType.ServiceName ? DataType.OfService : Type(param.Type, file.Path, null);
					if (!names.Add(param.Name.Value))
					{
						errors.Add(param.Name.At, $"block {name} names '{param.Name.Value}' twice");
						continue;
					}
					if (type == null)
						continue;
					Value value = param.Default == null ? null : ParamValue(param.Default, type, file.Path, $"param '{param.Name.Value}'");
					parameters.Add(new Param(param.Name.Value, type, value, param.At));
				}
				List<Input> inputs = [];
				foreach (P.Input input in definition.Inputs)
				{
					DataType type = Type(input.Type, file.Path, null, true, types);
					if (!names.Add(input.Name.Value))
						errors.Add(input.Name.At, $"block {name} names '{input.Name.Value}' twice");
					else if (type != null)
						inputs.Add(new Input(input.Name.Value, type, Flag(input.Prev, "prev"), input.At));
				}
				List<Field> outputs = Fields(definition.Outputs, file.Path, null, names, $"block {name}", types);
				List<Field> state = Fields(definition.State, file.Path, null, names, $"block {name}", types);
				return _definitions[file.Path] = new BlockDefinition(name, types, parameters, inputs, outputs, state, file.Path, definition.At);
			}

			private void Devices(List<P.DeviceItem> items, D.File file, List<Field> devices, List<string> open)
			{
				foreach (P.DeviceItem item in items)
				{
					switch (item)
					{
						case P.Device device:
						{
							DataType type = Type(device.Type, file.Path, null);
							if (devices.Any(i => i.Name == device.Name.Value))
								errors.Add(device.Name.At, $"device '{device.Name.Value}' is written twice");
							else if (type != null)
								devices.Add(new Field(device.Name.Value, type, device.At));
							break;
						}
						case P.DeviceInclude include:
						{
							D.File list = _symbols.Files.Find(file.Path, "devices", include.List.Value);
							if (list?.Model is not P.DeviceList included)
								break;
							if (open.Contains(list.Path))
							{
								errors.Add(include.At, $"device list '{include.List.Value}' includes itself");
								break;
							}
							open.Add(list.Path);
							Devices(included.Devices, list, devices, open);
							open.Remove(list.Path);
							break;
						}
					}
				}
			}

			private Message Message(D.File file)
			{
				if (_messages.TryGetValue(file.Path, out Message known))
					return known;
				(string name, bool telemetry, P.Text periodText, P.Text sampleText, P.Text phaseText, P.Text service, P.Text link, List<P.Text> gates, List<P.DeviceItem> items, P.Source at) = file.Model switch
				{
					P.Telemetry t => (t.Name.Value, true, t.Period, t.SamplePeriod, t.Phase, t.Service, (P.Text)null, t.Gates, t.Devices, t.At),
					P.Share s => (s.Name.Value, false, s.Period, (P.Text)null, s.Phase, (P.Text)null, s.Link, s.Gates, s.Devices, s.At),
					_ => default
				};
				if (name == null)
					return _messages[file.Path] = null;

				BigInteger? period = _evaluator.Whole(periodText, file.Path, $"{name}'s period");
				BigInteger? phase = phaseText == null ? BigInteger.Zero : _evaluator.Whole(phaseText, file.Path, $"{name}'s phase");
				bool sound = period != null && phase != null;
				if (period != null && (period < 1 || period > long.MaxValue))
				{
					errors.Add(periodText.At, $"{name}'s period is {period}; a period is a time in nanoseconds, more than none");
					sound = false;
				}
				if (sound && (phase < 0 || phase >= period))
				{
					errors.Add(phaseText.At, $"{name}'s phase is {phase}; a phase is a time into its period of {period}, so from 0 to less than it");
					sound = false;
				}
				BigInteger? sample = sampleText == null ? BigInteger.Zero : _evaluator.Whole(sampleText, file.Path, $"{name}'s sample_period");
				if (sample == null)
				{
					sound = false;
				}
				else if (sampleText != null && (sample < 1 || sample > uint.MaxValue))
				{
					errors.Add(sampleText.At, $"{name}'s sample_period is {sample}; it is the time between two samples in nanoseconds, more than none and at most the {uint.MaxValue} a frame's header holds");
					sound = false;
				}
				else if (sound && sample > 0 && period % sample != 0)
				{
					errors.Add(sampleText.At, $"{name}'s period of {period} ns is not a whole number of its sample_period of {sample} ns; a period's samples are that far apart, the last as the period ends");
					sound = false;
				}
				if (service != null)
				{
					Service named = _services.FirstOrDefault(i => i.Name == service.Value);
					if (named == null)
					{
						errors.Add(service.At, $"{name} goes on '{service.Value}', which is not a service{Spelling.Suggest(service.Value, _services.Select(i => i.Name))}");
						sound = false;
					}
					else if (!_symbols.Sees(file.Path, named.At.File))
					{
						errors.Add(service.At, G.Symbols.Hidden($"service '{service.Value}'", named.At.File));
						sound = false;
					}
					else if (named.Local)
					{
						errors.Add(service.At, $"{name} goes on '{service.Value}', which is shared memory and carries one share, never a telemetry");
						sound = false;
					}
				}

				List<Field> devices = [];
				Devices(items, file, devices, [file.Path]);
				if (devices.Count == 0)
				{
					errors.Add(at, $"{name} carries no devices");
					sound = false;
				}
				Field first = devices.FirstOrDefault(i => i.Type.IsBool);
				Field after = devices.SkipWhile(i => i != first).FirstOrDefault(i => !i.Type.IsBool);
				if (first != null && after != null)
				{
					errors.Add(first.At, $"'{first.Name}' is a bool listed before '{after.Name}', which is not; a frame carries its bools last, so list them after every other device");
					sound = false;
				}
				return _messages[file.Path] = sound ? new Message(name, telemetry, (long)period, (long)sample, (long)phase, service?.Value, link?.Value, gates, devices, file.Path, at) : null;
			}

			private CommandSet Commands(D.File file)
			{
				if (_commandSets.TryGetValue(file.Path, out CommandSet known))
					return known;
				if (file.Model is not P.CommandSet parsed)
					return _commandSets[file.Path] = null;
				string name = parsed.Name.Value;
				List<Field> commands = Fields(parsed.Commands, file.Path, null, [], $"command set {name}");
				foreach (Field command in commands.Where(i => !i.Type.IsScalar))
					errors.Add(command.At, $"command '{command.Name}' is a {command.Type}; a command is one primitive or enum, or a typedef of one, since its frame carries one value");
				foreach (P.Field command in parsed.Commands)
				{
					P.Field over = parsed.Commands.FirstOrDefault(i => command.Name.Value.StartsWith(i.Name.Value + ".", StringComparison.Ordinal));
					if (over != null)
						errors.Add(command.Name.At, $"command '{command.Name.Value}' sits under '{over.Name.Value}', which is itself a command; a command sets one field, so name one of them apart");
					else if (CommandSet.Kept.Contains(command.Name.Value.Split('.')[0]))
						errors.Add(command.Name.At, $"command '{command.Name.Value}' takes the name of an output every command set keeps, {command.Name.Value.Split('.')[0]}; name it apart");
				}
				Service service = _services.FirstOrDefault(i => i.Name == parsed.Service.Value);
				if (service == null)
					errors.Add(parsed.Service.At, $"{name} goes on '{parsed.Service.Value}', which is not a service{Spelling.Suggest(parsed.Service.Value, _services.Select(i => i.Name))}");
				else if (!_symbols.Sees(file.Path, service.At.File))
					errors.Add(parsed.Service.At, G.Symbols.Hidden($"service '{parsed.Service.Value}'", service.At.File));
				else if (service.Local)
					errors.Add(parsed.Service.At, $"{name} goes on '{parsed.Service.Value}', which is shared memory and carries one share, never commands");
				return _commandSets[file.Path] = new CommandSet(name, parsed.Service.Value, commands.Where(i => i.Type.IsScalar).ToList(), file.Path, parsed.At);
			}

			private Machine Machine(D.File file)
			{
				if (_machines.TryGetValue(file.Path, out Machine known))
					return known;
				_machines[file.Path] = null;
				if (file.Model is not P.Machine machine)
					return null;
				string owner = file.Owner;
				string name = machine.Name.Value;
				HashSet<string> declared = [];
				List<Field> inputs = Fields(machine.Inputs, file.Path, owner, declared, $"machine {name}");
				foreach (P.Field input in machine.Inputs.Where(i => i.Name.Value == Phases.BuildModel.TimePort))
					errors.Add(input.Name.At, $"machine {name}'s input '{input.Name.Value}' takes the name of the cycle's time, which every machine reads without listing it; drop it");
				List<Field> outputs = Fields(machine.Outputs, file.Path, owner, [], $"machine {name}");
				List<string> kept = [.. global::ctrlgen.EvalExpressions.Machine.Kept];
				if (machine.Phases.Count > 0)
					kept.AddRange(global::ctrlgen.EvalExpressions.Machine.Phased);
				foreach (P.Field output in machine.Outputs.Where(i => kept.Contains(i.Name.Value.Split('.')[0])))
					errors.Add(output.Name.At, $"machine {name}'s output '{output.Name.Value}' takes the name of a field every machine keeps, {output.Name.Value.Split('.')[0]}; name it apart");
				foreach ((List<P.Field> fields, string what) in new[] { (machine.Inputs, "input"), (machine.Outputs, "output") })
				{
					foreach (P.Field under in fields)
					{
						P.Field over = fields.FirstOrDefault(i => under.Name.Value.StartsWith(i.Name.Value + ".", StringComparison.Ordinal));
						if (over != null)
							errors.Add(under.Name.At, $"machine {name}'s {what} '{under.Name.Value}' sits under '{over.Name.Value}', which is itself an {what}; an {what} holds one value, so name one of them apart");
					}
				}

				HashSet<string> read = [];
				List<Trigger> triggers = [];
				foreach (P.Trigger trigger in machine.Triggers)
				{
					if (triggers.Any(i => i.Name == trigger.Name.Value))
					{
						errors.Add(trigger.Name.At, $"machine {name} names trigger '{trigger.Name.Value}' twice");
						continue;
					}
					string said = trigger.Name.Value;
					List<Comparison> conditions = [];
					foreach (P.Text when in trigger.WhenAll ?? trigger.When1)
					{
						Condition condition;
						try
						{
							condition = Scalar.Condition(when, (expr, at) => _evaluator.Untyped(expr, at.File));
						}
						catch (ScalarError e)
						{
							errors.Add(when.At, e.Message);
							continue;
						}
						Field input = inputs.FirstOrDefault(i => i.Name == condition.Field);
						if (input == null)
						{
							if (!declared.Contains(condition.Field))
								errors.Add(condition.At, $"trigger '{said}' reads '{condition.Field}', which is no input of machine {name}{Spelling.Suggest(condition.Field, inputs.Select(i => i.Name))}; list it under inputs with its type");
							continue;
						}
						read.Add(input.Name);
						if (!input.Type.IsScalar)
						{
							errors.Add(condition.At, $"trigger '{said}' reads '{condition.Field}', a {input.Type}; a condition compares one value");
							continue;
						}
						if ((input.Type.IsBool || input.Type.Enum != null) && condition.Op != "==" && condition.Op != "!=")
						{
							errors.Add(condition.At, $"trigger '{said}' compares '{condition.Field}', a {input.Type}, by '{condition.Op}'; a bool or an enum compares only by == or !=");
							continue;
						}
						object value = condition.Value.Fit(input.Type, out string error);
						if (value == null)
						{
							errors.Add(condition.At, $"trigger '{said}': {error}");
							continue;
						}
						conditions.Add(new Comparison(input.Name, condition.Op, value, input.Type, $"{condition.Value.Written}"));
					}
					triggers.Add(new Trigger(said, trigger.Command.Value, trigger.When1 != null, conditions, trigger.At));
				}
				foreach (Field input in inputs.Where(i => !read.Contains(i.Name)))
					errors.Add(input.At, $"machine {name}'s input '{input.Name}' is read by no trigger; drop it");

				List<State> states = [];
				foreach (P.State state in machine.States)
				{
					List<Event> events = [];
					foreach (P.SequenceEntry entry in state.Sequence)
					{
						long? time = null;
						if (entry.Time.Value != Event.EveryCycle)
						{
							BigInteger? whole = _evaluator.Whole(entry.Time, file.Path, $"state {state.Name.Value}'s time");
							if (whole == null)
								continue;
							if (whole < 0 || whole > long.MaxValue)
							{
								errors.Add(entry.Time.At, $"state {state.Name.Value}'s time is {whole}; a time is the nanoseconds since the state was entered, from 0 to {long.MaxValue}");
								continue;
							}
							time = (long)whole.Value;
						}
						else if (entry.Timeout != null)
						{
							errors.Add(entry.Timeout.At, $"state {state.Name.Value}'s timeout {entry.Timeout.Value} has the time {Event.EveryCycle}, every cycle; a timeout raises its command at one time");
							continue;
						}
						foreach (P.Set set in entry.Sets)
						{
							Field output = outputs.FirstOrDefault(i => i.Name == set.Output.Value);
							if (output == null)
							{
								errors.Add(set.Output.At, $"machine {name} has no output '{set.Output.Value}'{Spelling.Suggest(set.Output.Value, outputs.Select(i => i.Name))}");
								continue;
							}
							Value value = _evaluator.Value(set.Value, output.Type, file.Path, $"output '{output.Name}'");
							if (value != null)
								events.Add(new Event(time, output.Name, value, null, set.Output.At));
						}
						if (entry.Timeout != null)
							events.Add(new Event(time, null, null, entry.Timeout.Value, entry.Timeout.At));
					}
					states.Add(new State(state.Name.Value, state.Phase?.Value, state.Transitions.Select(i => new Transition(i.Command.Value, i.State.Value, i.Command.At)).ToList(), events, state.At));
				}

				List<string> names = states.Select(i => i.Name).ToList();
				foreach (State state in states)
				{
					foreach (Transition transition in state.Transitions.Where(i => !names.Contains(i.Target)))
						errors.Add(transition.At, $"state {state.Name} moves to '{transition.Target}' on {transition.Command}, which is no state of machine {name}{Spelling.Suggest(transition.Target, names)}");
					foreach (Event timeout in state.Events.Where(i => i.Timeout != null && !state.Transitions.Any(j => j.Command == i.Timeout)))
						errors.Add(timeout.At, $"state {state.Name}'s timeout raises {timeout.Timeout}, which the state has no transition for");
					foreach (Transition transition in state.Transitions.Where(i => !triggers.Any(j => j.Command == i.Command) && !state.Events.Any(j => j.Timeout == i.Command)))
						errors.Add(transition.At, $"state {state.Name} moves on {transition.Command}, which no trigger raises and no timeout of its sequence does; a command needs one of them");
				}

				foreach (P.Phase phase in machine.Phases)
				{
					foreach (IGrouping<string, P.Text> same in phase.Blocks.GroupBy(i => i.Value).Where(i => i.Count() > 1))
						errors.Add(same.ElementAt(1).At, $"machine {name}'s phase '{phase.Name.Value}' lists block '{same.Key}' twice");
				}
				List<Phase> phases = machine.Phases.Select(i => new Phase(i.Name.Value, i.Blocks.Select(j => j.Value).ToList(), i.Name.At)).ToList();
				foreach (Phase phase in phases.Where(i => !states.Any(j => j.Phase == i.Name)))
					errors.Add(phase.At, $"machine {name}'s phase '{phase.Name}' is the phase of no state");
				foreach (State state in states.Where(i => i.Phase != null && !phases.Any(j => j.Name == i.Phase)))
					errors.Add(state.At, $"state {state.Name}'s phase '{state.Phase}' is not one of machine {name}'s phases{Spelling.Suggest(state.Phase, phases.Select(i => i.Name))}");
				bool trace = Flag(machine.Trace, "trace");
				return _machines[file.Path] = new Machine(name, trace, inputs, outputs, triggers, states, phases, _symbols.Enum(owner, $"{name}_state"), _symbols.Enum(owner, $"{name}_command"), _symbols.Enum(owner, $"{name}_phase"), file.Path, machine.At);
			}

			private static bool Kept(string suffix) => suffix == "alarmed" || suffix == "inhibit" || suffix == "reset" || suffix == "reset_previous" || (suffix.Length > "_count".Length && suffix.EndsWith("_count", StringComparison.Ordinal) && suffix[..^"_count".Length].All(char.IsAsciiDigit)) || (suffix.Length > "_value1".Length && suffix[^"_value1".Length..^1] == "_value" && suffix[..^"_value1".Length].All(char.IsAsciiDigit));

			private AlarmSet Alarms(D.File file)
			{
				if (_alarms.TryGetValue(file.Path, out AlarmSet known))
					return known;
				return _alarms[file.Path] = file.Model is P.AlarmSet set ? Alarms(set, file) : null;
			}

			private static bool Channel(Bind side, DataType type) =>
				side.Path != null && (side.Indices.Count > 0 || (side.Value.Value is Name name && (type.Enum == null || !type.Enum.Members.Contains(name.Text))));

			private Bind Side(string local, P.Value given, string what)
			{
				try
				{
					Bind bind = Scalar.Bind(local, given, (expr, at) => _evaluator.Untyped(expr, at.File));
					if (bind.Items == null)
						return bind;
					errors.Add(given.At, $"{what} compares one channel or one value, not a list");
				}
				catch (ScalarError e)
				{
					errors.Add(given.At, e.Message);
				}
				return null;
			}

			private AlarmSet Alarms(P.AlarmSet set, D.File file)
			{
				List<Alarm> alarms = [];
				Dictionary<string, (DataType Type, int Indices, string What)> reads = [];
				bool sound = true;
				foreach (P.Alarm alarm in set.Alarms)
				{
					string name = alarm.Name.Value;
					if (!Spelling.Identifier(name))
					{
						errors.Add(alarm.Name.At, $"'{name}' is not an alarm's name: letters, digits and underscores, not starting with a digit");
						sound = false;
						continue;
					}
					if (alarms.Any(i => i.Name == name))
					{
						errors.Add(alarm.Name.At, $"{set.Name.Value} names alarm '{name}' twice");
						sound = false;
						continue;
					}
					string root = set.Alarms.Select(i => i.Name.Value).FirstOrDefault(i => name.StartsWith(i + "_", StringComparison.Ordinal) && Kept(name[(i.Length + 1)..]));
					if (root != null)
					{
						errors.Add(alarm.Name.At, $"alarm '{name}' takes the name of a field that alarm '{root}' keeps, as its {root}_alarmed, {root}_inhibit and {root}_reset; name it apart");
						sound = false;
						continue;
					}
					List<AlarmCondition> conditions = [];
					List<P.AlarmCondition> written = alarm.WhenAll ?? alarm.When1;
					for (int i = 0; i < written.Count; i++)
					{
						P.AlarmCondition condition = written[i];
						string what = $"alarm {name}'s condition {i + 1}";
						bool held = true;
						if (!AlarmSet.Operations.ContainsKey(condition.Op.Value))
						{
							errors.Add(condition.Op.At, $"'{condition.Op.Value}' is not an operation; a condition compares by {string.Join(", ", AlarmSet.Operations.Keys)}");
							held = false;
						}
						BigInteger? persistence = _evaluator.Whole(condition.Persistence, file.Path, $"alarm {name}'s persistence");
						if (persistence == null)
						{
							held = false;
						}
						else if (persistence < 1 || persistence > uint.MaxValue)
						{
							errors.Add(condition.Persistence.At, $"alarm {name}'s persistence is {persistence}; it is the cycles its condition holds before it counts, 1 or more");
							held = false;
						}
						DataType type = Type(condition.T, file.Path, file.Owner);
						if (type != null && !type.IsScalar)
						{
							errors.Add(condition.T.At, $"{what} compares values of type {type}; its T is one value's type");
							type = null;
						}
						if (type != null && (type.IsBool || type.Enum != null) && condition.Op.Value != "eq" && condition.Op.Value != "ne")
						{
							errors.Add(condition.Op.At, $"{what} compares a {type} by '{condition.Op.Value}'; a bool or an enum compares only by eq or ne");
							held = false;
						}
						Bind first = Side(AlarmSet.Key(name, i + 1, 1), condition.Value1, what);
						Bind second = Side(AlarmSet.Key(name, i + 1, 2), condition.Value2, what);
						if (type == null || first == null || second == null || !held)
						{
							sound = false;
							continue;
						}
						bool[] channel = [Channel(first, type), Channel(second, type)];
						if (!channel[0] && !channel[1])
						{
							errors.Add(condition.At, $"{what} compares two values; one of the two is a channel, a field of the node that runs it");
							sound = false;
							continue;
						}
						int side = channel[0] ? channel[1] ? 0 : 2 : 1;
						object start = null;
						if (side != 0)
						{
							Bind value = side == 1 ? first : second;
							start = value.Value.Fit(type, out string error);
							if (start == null)
							{
								errors.Add(value.At, $"{what}: {error}");
								sound = false;
								continue;
							}
						}
						AlarmCondition made = new(condition.Op.Value, type, first, second, side, start, (long)persistence.Value, condition.At);
						bool alike = true;
						foreach (Bind read in AlarmSet.Channels(made))
						{
							string[] parts = read.Path.Split('.');
							string fault = parts.Select((j, at) => Spelling.Fault(j, true) ?? (at < parts.Length - 1 ? Spelling.Group(j) : null)).FirstOrDefault(j => j != null);
							if (fault != null)
							{
								errors.Add(read.At, $"{what} reads '{read.Path}', which cannot name a field: {fault}");
								alike = false;
								continue;
							}
							if (!reads.TryGetValue(read.Path, out (DataType Type, int Indices, string What) earlier))
							{
								reads[read.Path] = (type, read.Indices.Count, what);
								continue;
							}
							if ((earlier.Type with { Alias = null }).Same(type with { Alias = null }) && earlier.Indices == read.Indices.Count)
								continue;
							string Kind(DataType t, int n) => n > 0 ? $"a {t} element of an array" : $"a {t}";
							errors.Add(read.At, $"{what} reads '{read.Path}' as {Kind(type, read.Indices.Count)}, and {earlier.What} reads it as {Kind(earlier.Type, earlier.Indices)}; the alarms' block reads each field once, so every condition reads it alike");
							alike = false;
						}
						if (!alike)
						{
							sound = false;
							continue;
						}
						conditions.Add(made);
					}
					alarms.Add(new Alarm(name, alarm.When1 != null, conditions, alarm.At));
				}
				AlarmSet built = new(set.Name.Value, alarms, file.Path, set.At);
				List<string> paths = [.. built.Inputs().Select(i => i.Path)];
				string group = paths.FirstOrDefault(i => paths.Any(j => j.StartsWith(i + ".", StringComparison.Ordinal)));
				if (group != null)
				{
					errors.Add(set.At, $"{set.Name.Value} reads '{group}' and '{paths.First(i => i.StartsWith(group + ".", StringComparison.Ordinal))}'; a field is one value or a group of fields, never both");
					sound = false;
				}
				return sound ? built : null;
			}

			private AlarmsBlock Alarms(C.AlarmsBlock block, string node)
			{
				AlarmSet set = Alarms(block.Alarms);
				if (set == null)
					return null;
				foreach (P.Bind bind in block.Overrides)
					errors.Add(bind.Local.At, $"{node} overrides {bind.Local.Value} of {set.Name}; an alarms block's values are written into its code, which every node that runs it shares, and its channels are its file's, so change its file");
				return block.Overrides.Count > 0 ? null : new AlarmsBlock(set, set.Alarms, block.At);
			}

			private BlockInstance Instance(C.BlockInstance instance, string node)
			{
				BlockDefinition resolved = Definition(instance.Definition);
				if (resolved == null)
					return null;
				BlockDefinition definition = resolved;
				List<DataType> arguments = [];
				foreach (P.TypeArg extra in instance.Source.Types.Where(i => !resolved.Types.Contains(i.Name.Value)))
					errors.Add(extra.Name.At, $"block {resolved.Name} has no type '{extra.Name.Value}'{Spelling.Suggest(extra.Name.Value, resolved.Types)}");
				foreach (string type in resolved.Types)
				{
					P.TypeArg typed = instance.Source.Types.FirstOrDefault(i => i.Name.Value == type);
					if (typed == null)
					{
						errors.Add(instance.Source.At, $"block {resolved.Name} takes a type, {type}, so {node}'s {instance.Name} gives it, as types: {{ {type}: f32 }}");
						return null;
					}
					DataType argument = Type(typed.Type, typed.Type.At.File, null);
					if (argument == null)
						return null;
					if (!argument.IsScalar)
					{
						errors.Add(typed.Type.At, $"'{typed.Type.Value}' is given for {resolved.Name}'s type {type}; a type given to a block is one primitive, enum or typedef");
						return null;
					}
					arguments.Add(argument);
				}
				if (arguments.Count > 0)
				{
					DataType Given(DataType port) => port.Variable == null ? port : arguments[resolved.Types.IndexOf(port.Variable)] with { Extents = port.Extents, IsList = port.IsList };
					resolved = resolved with
					{
						Inputs = resolved.Inputs.Select(i => i with { Type = Given(i.Type) }).ToList(),
						Outputs = resolved.Outputs.Select(i => i with { Type = Given(i.Type) }).ToList(),
						State = resolved.State.Select(i => i with { Type = Given(i.Type) }).ToList()
					};
				}
				List<string> locals = resolved.Params.Select(i => i.Name).Concat(resolved.Inputs.Select(i => i.Name)).Concat(resolved.Outputs.Select(i => i.Name)).ToList();
				List<Bind> binds = [];
				Dictionary<string, Value> given = [];
				foreach (P.Bind bind in instance.Binds)
				{
					string local = bind.Local.Value;
					Param param = resolved.Params.FirstOrDefault(i => i.Name == local);
					if (param != null)
					{
						Value value = ParamValue(bind.Value, param.Type, bind.Local.At.File, $"param '{local}'");
						if (value != null)
							given[local] = value;
						continue;
					}
					if (!locals.Contains(local))
					{
						errors.Add(bind.Local.At, $"block {resolved.Name} has no port or param '{local}'{Spelling.Suggest(local, locals)}");
						continue;
					}
					try
					{
						binds.Add(Scalar.Bind(local, bind.Value, (expr, at) => _evaluator.Untyped(expr, at.File)));
					}
					catch (ScalarError e)
					{
						errors.Add(bind.Value.At, e.Message);
					}
				}
				List<Value> values = [];
				foreach (Param param in resolved.Params)
				{
					Value value = given.GetValueOrDefault(param.Name) ?? param.Default;
					if (value == null)
					{
						if (!instance.Binds.Any(i => i.Local.Value == param.Name))
							errors.Add(instance.Source.At, $"{node}'s {instance.Name} leaves {resolved.Name}'s param '{param.Name}' unset, and it has no default");
						return null;
					}
					values.Add(value);
				}
				return new BlockInstance(instance.Name, resolved, definition, arguments, values, binds, instance.Source.At);
			}

			private Node Node(C.Node node, C.Node host)
			{
				BigInteger? period = _evaluator.Whole(node.Period, node.Definition.Path, $"{node.Kind}'s period");
				if (period == null)
					return null;
				if (period < 1 || period > long.MaxValue)
				{
					errors.Add(node.Period.At, $"{node.Kind}'s period is {period}; a period is a time in nanoseconds, more than none");
					return null;
				}
				string full = host == null ? node.Name : $"{host.Name}.{node.Name}";

				List<Block> dispatch = [];
				foreach (C.Block block in node.Dispatch)
				{
					switch (block)
					{
						case C.MachineInstance machine:
						{
							Machine expanded = Machine(machine.Machine);
							if (expanded != null)
								dispatch.Add(expanded);
							break;
						}
						case C.BlockInstance listed:
						{
							BlockInstance expanded = Instance(listed, full);
							if (expanded != null)
								dispatch.Add(expanded);
							break;
						}
						case C.ShareBlock route:
						{
							Message share = Message(route.Share);
							if (share != null)
								dispatch.Add(new ShareBlock(route.Tx, route.Peer, route.Task, share, route.At));
							break;
						}
						case C.TelemetryBlock sent:
						{
							Message telemetry = Message(sent.Telemetry);
							if (telemetry != null)
								dispatch.Add(new TelemetryBlock(telemetry, sent.At));
							break;
						}
						case C.AlarmsBlock listed:
						{
							AlarmsBlock alarms = Alarms(listed, full);
							if (alarms != null)
								dispatch.Add(alarms);
							break;
						}
						case C.CommandsBlock taken:
						{
							CommandSet commands = Commands(taken.Commands);
							if (commands != null)
								dispatch.Add(commands);
							break;
						}
					}
				}

				List<Node> tasks = node.Tasks.Select(i => Node(i, node)).Where(i => i != null).ToList();
				return new Node(node.Name, node.Kind, node.Host, (long)period, node.Mux == null ? null : Definition(node.Mux), dispatch, tasks, node.Definition.Path, node.At);
			}
		}
	}
}
