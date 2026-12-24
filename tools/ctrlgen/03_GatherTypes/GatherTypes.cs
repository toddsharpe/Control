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
					if (typedef.Name.Value is Lower.IsValid or Lower.ToStr)
						errors.Add(typedef.Name.At, $"typedef '{typedef.Name.Value}' takes the name of a function ctrlgen gives every enum; name it apart");
					else if (typedefs.TryGetValue(typedef.Name.Value, out Typedef first))
						errors.Add(typedef.Name.At, $"typedef '{typedef.Name.Value}' is declared twice, first at {first.Name.At.File}:{first.Name.At.Line}");
					else
						typedefs[typedef.Name.Value] = new Typedef(typedef.Name, typedef.Type, file.Path);
				}
			}

			List<EnumType> enums = [];
			void Add(string owner, string name, List<string> members, string file, P.Source at)
			{
				EnumType first = enums.FirstOrDefault(i => i.Owner == owner && i.Name == name);
				if (first != null)
				{
					errors.Add(at, $"enum '{(owner == null ? name : $"{owner}.{name}")}' is declared twice, first at {first.At.File}:{first.At.Line}");
					return;
				}
				if (members.Count == 0)
					errors.Add(at, $"enum '{name}' has no members");
				if (name is Lower.IsValid or Lower.ToStr)
					errors.Add(at, $"enum '{name}' takes the name of a function ctrlgen gives every enum; name it apart");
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
				{
					if (enums.Any(i => i.Owner == null && i.Name == e.Name.Value))
						errors.Add(e.Name.At, $"{owner}'s enum '{e.Name.Value}' takes the name of one of the model's own, which it would hide");
					Add(owner, e.Name.Value, e.Members.Select(i => i.Value).ToList(), file.Path, e.At);
				}
				HashSet<string> machines = [];
				foreach (P.Block block in dispatch)
				{
					if (block is P.MachineBlock listed && files.Find(file.Path, "sm", listed.Machine.Value)?.Model is P.Machine machine && !machines.Add(machine.Name.Value))
						errors.Add(listed.At, $"{owner} lists machine '{machine.Name.Value}' twice");
				}
			}

			string[] spaces = ["Block", "Constant", "Message", "Service", "Share", "Telemetry"];
			foreach (File file in files.Of("sm"))
			{
				if (file.Model is not P.Machine machine)
					continue;
				string owner = file.Owner;
				string name = machine.Name.Value;
				List<string> made = machine.Phases.Count > 0 ? [$"{name}_state", $"{name}_command", $"{name}_phase"] : [$"{name}_state", $"{name}_command"];
				EnumType taken = enums.FirstOrDefault(i => owner != null && i.Owner == owner && made.Contains(i.Name) && files.ByPath[i.File].Kind is "node" or "task");
				if (taken != null)
				{
					errors.Add(taken.At, $"{owner}'s enum '{taken.Name}' takes the name of an enum that machine {name} makes for itself; name one of them apart");
					continue;
				}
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

			foreach (File file in files.Of("sm"))
			{
				if (file.Model is not P.Machine machine)
					continue;
				string name = machine.Name.Value;
				string space = file.Owner == null ? "the model's namespace" : $"{file.Owner}'s namespace";
				EnumType clash = enums.FirstOrDefault(i => i.Owner == file.Owner && i.Name == name);
				File alarms = files.Of("alarms").Concat(files.Of("commands")).FirstOrDefault(i => i.Owner == file.Owner && System.IO.Path.GetFileNameWithoutExtension(i.Path) == name);
				if (spaces.Contains(name))
					errors.Add(machine.Name.At, $"machine {name} takes the name of a namespace ctrlgen makes in {space}, where the machine's code goes; name it apart");
				else if (clash != null)
					errors.Add(machine.Name.At, $"machine {name} takes the name of enum '{clash.SchemaName}', and its code goes beside that enum in {space}; name one of them apart");
				else if (file.Owner == null && typedefs.TryGetValue(name, out Typedef hides))
					errors.Add(machine.Name.At, $"machine {name} takes the name of the typedef at {hides.Name.At.File}:{hides.Name.At.Line}, and its code goes beside it in {space}; name one of them apart");
				else if (alarms != null)
					errors.Add(machine.Name.At, $"machine {name} takes the name of the {(alarms.Kind == "alarms" ? "alarms" : "command set")} in {alarms.Path}, and its code goes beside it in {space}; name one of them apart");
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

			return new Symbols(files, constants, enums, typedefs, imports, runners);
		}

		private static List<P.Block> Dispatch(File file) => file.Model switch
		{
			P.Node node => node.Steps.Dispatch,
			P.NodeTask task => task.Steps.Dispatch,
			_ => []
		};
	}
}
