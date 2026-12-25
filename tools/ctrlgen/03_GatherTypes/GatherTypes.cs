using System.Collections.Generic;
using System.Linq;
using ctrlgen.FindDeps;
using ctrlgen.GatherTypes;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class GatherTypes
	{
		public static Symbols Run(Files files, Errors errors)
		{
			Dictionary<string, HashSet<string>> runners = [];
			foreach (File file in files.Of("node").Concat(files.Of("task")))
			{
				foreach (P.Block block in Dispatch(file))
				{
					if (block is P.MachineBlock listed && files.Find(file.Path, "sm", listed.Machine.Value) is File machine)
					{
						if (!runners.TryGetValue(machine.Path, out HashSet<string> nodes))
							runners[machine.Path] = nodes = [];
						nodes.Add(file.Path);
					}
				}
			}
			Dictionary<string, HashSet<string>> imports = [];
			foreach (File file in files.ByPath.Values)
			{
				HashSet<string> seen = [];
				Stack<string> pending = new();
				pending.Push(file.Path);
				while (pending.Count > 0)
				{
					foreach (string import in files.ByPath[pending.Pop()].Imports)
					{
						if (seen.Add(import))
							pending.Push(import);
					}
				}
				imports[file.Path] = seen;
			}

			List<Constant> constants = [];
			foreach (File file in files.Of("const").Concat(files.Of("alarms")))
			{
				List<P.Constant> declared = file.Model switch
				{
					P.ConstantsFile c => c.Constants ?? [],
					P.AlarmSet a => a.Constants ?? [],
					_ => []
				};
				foreach (P.Constant constant in declared)
					constants.Add(new Constant(constant.Name, constant.Value, file.Path));
			}

			Dictionary<string, Typedef> typedefs = [];
			foreach (File file in files.Of("type"))
			{
				foreach (P.Typedef typedef in ((P.TypesFile)file.Model)?.Types ?? [])
				{
					if (typedefs.TryGetValue(typedef.Name.Value, out Typedef first))
						errors.Add(typedef.Name.At, $"typedef '{typedef.Name.Value}' is declared twice, first at {first.Name.At.File}:{first.Name.At.Line}");
					else
						typedefs[typedef.Name.Value] = new Typedef(typedef.Name, typedef.Type, file.Path);
				}
			}

			List<EnumType> enums = [];
			void Add(string owner, string name, List<string> members, string file, P.Source at)
			{
				if (members.Count == 0)
					errors.Add(at, $"enum '{name}' has no members");
				if (Spelling.Written(Lower.Typed(name)))
					errors.Add(at, $"enum '{name}' renders as {Lower.Typed(name)}, a type the generated code is written with; name it apart");
				if (members.Contains(Lower.Last(name)))
					errors.Add(at, $"enum '{name}' lists '{Lower.Last(name)}', the name ctrlgen gives the value past its last member; name it apart");
				string twice = members.GroupBy(i => i).FirstOrDefault(i => i.Count() > 1)?.Key;
				if (twice != null)
					errors.Add(at, $"enum '{name}' lists '{twice}' twice");
				enums.Add(new EnumType(owner, name, members, file, at));
			}

			foreach (File file in files.Of("enum"))
			{
				if (file.Model is P.Enumeration e)
					Add(null, e.Name.Value, e.Members.Select(i => i.Value).ToList(), file.Path, e.At);
			}

			foreach (File file in files.Of("node").Concat(files.Of("task")))
			{
				(string owner, List<P.Enumeration> own, List<P.Block> dispatch) = file.Model switch
				{
					P.Node node => (node.Name.Value, node.Enums, node.Steps.Dispatch),
					P.NodeTask task => (task.Name.Value, task.Enums, task.Steps.Dispatch),
					_ => (null, [], [])
				};
				if (owner == null)
					continue;
				foreach (P.Enumeration e in own)
					Add(owner, e.Name.Value, e.Members.Select(i => i.Value).ToList(), file.Path, e.At);
				HashSet<string> machines = [];
				foreach (P.Block block in dispatch)
				{
					if (block is P.MachineBlock listed && files.Find(file.Path, "sm", listed.Machine.Value)?.Model is P.Machine machine && !machines.Add(machine.Name.Value))
						errors.Add(listed.At, $"{owner} lists machine '{machine.Name.Value}' twice");
				}
			}

			foreach (File file in files.Of("sm"))
			{
				if (file.Model is not P.Machine machine)
					continue;
				string owner = file.Owner;
				string name = machine.Name.Value;
				if (machine.States.Count == 0)
				{
					errors.Add(machine.At, $"machine {name} has no states; a machine is always in one, so give it one at least");
					continue;
				}
				foreach (IGrouping<string, P.State> same in machine.States.GroupBy(i => i.Name.Value).Where(i => i.Count() > 1))
					errors.Add(same.ElementAt(1).Name.At, $"machine {name} names state '{same.Key}' twice");
				foreach (P.Text command in machine.Triggers.Select(i => i.Command).Concat(machine.States.SelectMany(i => i.Transitions).Select(i => i.Command)).Where(i => i.Value == Lower.Noop))
					errors.Add(command.At, $"machine {name} has a command named '{Lower.Noop}', which is the name of no command at all; name it apart");
				foreach (P.Text phase in machine.Phases.Select(i => i.Name).Concat(machine.States.Select(i => i.Phase).Where(i => i != null)).Where(i => i.Value == "None"))
					errors.Add(phase.At, $"machine {name} has a phase named 'None', which is the name of no phase at all; name it apart");
				List<string> commands = [Lower.Noop];
				foreach (string command in machine.Triggers.Select(i => i.Command.Value).Concat(machine.States.SelectMany(i => i.Transitions).Select(i => i.Command.Value)))
				{
					if (!commands.Contains(command))
						commands.Add(command);
				}
				Add(owner, $"{name}_state", machine.States.Select(i => i.Name.Value).Distinct().ToList(), file.Path, machine.At);
				Add(owner, $"{name}_command", commands, file.Path, machine.At);
				if (machine.Phases.Count > 0)
				{
					List<string> phases = ["None"];
					foreach (P.State state in machine.States)
					{
						if (state.Phase != null && !phases.Contains(state.Phase.Value))
							phases.Add(state.Phase.Value);
					}
					Add(owner, $"{name}_phase", phases, file.Path, machine.At);
				}
			}

			foreach (Constant constant in constants)
			{
				EnumType clash = enums.FirstOrDefault(i => i.Members.Contains(constant.Name.Value));
				if (clash != null)
					errors.Add(constant.Name.At, $"constant '{constant.Name.Value}' takes the name of a member of enum {clash.SchemaName}, so a value naming it could mean either");
				Constant imported = files.ByPath[constant.File].Kind == "alarms" ? constants.FirstOrDefault(i => i.Name.Value == constant.Name.Value && imports[constant.File].Contains(i.File)) : null;
				if (imported != null)
					errors.Add(constant.Name.At, $"constant '{constant.Name.Value}' takes the name of one this file imports, at {imported.Name.At.File}:{imported.Name.At.Line}, so a value naming it could mean either; name it apart");
			}

			Dictionary<string, string> names = Names(files, enums, typedefs, errors);
			return new Symbols(files, constants, enums, typedefs, imports, runners, names);
		}

		private static Dictionary<string, string> Names(Files files, List<EnumType> enums, Dictionary<string, Typedef> typedefs, Errors errors)
		{
			Dictionary<string, string> hidden = [];
			if (files.Manifest != null)
			{
				foreach (string name in Lower.Declared.Concat(Lower.Members))
					hidden[name] = $"'{name}', a name every node's generated code declares for itself, which a node's code would find instead";
				foreach (File file in files.Of("task"))
				{
					if (file.Model is P.NodeTask task)
						hidden.TryAdd(task.Name.Value, $"task '{task.Name.Value}' at {task.Name.At.File}:{task.Name.At.Line}, which the code of the node it runs beside would find instead");
				}
			}

			Dictionary<string, string> names = [];
			void Declare(string name, string what, P.Source at, bool named = true)
			{
				if (named && hidden.TryGetValue(name, out string taken))
					errors.Add(at, $"{what} takes the name of {taken}; name it apart");
				else if (names.TryGetValue(name, out string first))
					errors.Add(at, $"{what} takes the name of {first}, and the generated code declares both in the one namespace; name one of them apart");
				else
					names[name] = at == null ? what : $"{what} at {at.File}:{at.Line}";
			}

			foreach (string function in (string[])[Lower.IsValid, Lower.ToStr])
				names[function] = $"{function}, a function ctrlgen gives every enum";
			if (files.Manifest?.Model is P.Vehicle vehicle)
			{
				HashSet<string> physical = [];
				foreach (P.Entry entry in vehicle.Nodes)
				{
					if (physical.Add(entry.Name.Value))
						Declare(entry.Name.Value, $"physical node '{entry.Name.Value}'", entry.Name.At);
				}
			}
			foreach (EnumType e in enums)
			{
				File file = files.ByPath[e.File];
				Declare(Lower.Typed(e.Name), file.Kind == "sm" ? $"enum '{e.Name}', which machine {file.Name} makes for itself," : e.Owner == null ? $"enum '{e.Name}'" : $"{e.Owner}'s enum '{e.Name}'", e.At);
			}
			foreach (Typedef typedef in typedefs.Values)
				Declare(typedef.Name.Value, $"typedef '{typedef.Name.Value}'", typedef.Name.At);
			foreach (File file in files.Of("const").OrderBy(i => i.Path, System.StringComparer.Ordinal))
				Declare(file.Name, $"constants file '{file.Name}'", new P.Source(file.Path, 1), false);
			foreach (File file in files.ByPath.Values.OrderBy(i => i.Path, System.StringComparer.Ordinal))
			{
				(P.Text name, string kind) = file.Model switch
				{
					P.BlockDefinition block => (block.Name, "block"),
					P.Share share => (share.Name, "share"),
					P.Telemetry telemetry => (telemetry.Name, "telemetry"),
					P.AlarmSet alarms => (alarms.Name, "alarms"),
					P.CommandSet commands => (commands.Name, "command set"),
					P.Machine machine => (machine.Name, "machine"),
					_ => (null, null)
				};
				if (name != null)
					Declare(name.Value, $"{kind} '{name.Value}'", name.At);
				if (file.Model is P.ServicesFile services)
				{
					foreach (P.Service service in services.Services)
						Declare(service.Name.Value, $"service '{service.Name.Value}'", service.Name.At);
				}
			}
			foreach ((string name, string what) in hidden)
				names.TryAdd(name, what);
			return names;
		}

		private static List<P.Block> Dispatch(File file) => file.Model switch
		{
			P.Node node => node.Steps.Dispatch,
			P.NodeTask task => task.Steps.Dispatch,
			_ => []
		};
	}
}
