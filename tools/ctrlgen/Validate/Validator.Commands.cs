using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The rules over each commands block as its file writes it, and over the commands each physical node takes.
public sealed partial class Validator
{
	//Checks each commands block's name and its commands', which a command frame tells apart by their CRC-32.
	private void CommandBlocks()
	{
		foreach (CommandBlock block in _model.CommandBlocks)
		{
			CheckIdentifier(block.Name, block.Location, "commands name");
			foreach (Command command in block.Commands)
			{
				if (CheckPath(command.Name, command.Location, "command name") && (command.Name.Split('.')[0] == MessageDefinition.Receipt || command.Flat == "Outputs"))
					_d.Error(command.Location, $"command '{command.Name}' takes a name its header gives the view a node takes its commands into, Outputs, or that view's Receipt");
			}
			Distinct(block.Commands.Select(i => (i.Name, i.Hash, i.Location)));
		}
	}

	//Checks no two commands share a CRC-32, by which a command frame names the one it carries.
	private void Distinct(IEnumerable<(string Name, uint Hash, Location Location)> commands)
	{
		Dictionary<uint, string> named = new();
		foreach ((string name, uint hash, Location location) in commands)
		{
			if (!named.TryAdd(hash, name))
				_d.Error(location, $"commands '{named[hash]}' and '{name}' share a CRC-32, so a command frame cannot tell them apart");
		}
	}

	//Checks a node lists each commands block, each command a node takes is named apart from its other fields, and each node writing a field the operator may override takes commands.
	private void Commands()
	{
		foreach (CommandBlock block in _model.CommandBlocks.Where(i => !_model.Nodes.Any(n => n.CommandBlock == i)))
			_d.Error(block.Location, $"commands '{block.Name}' are listed by no node; name it as the commands of each node that takes them");

		HashSet<NodeDefinition> refused = new();
		foreach (Node node in _model.Nodes)
		{
			foreach (Field command in node.Commands.Where(i => i.Overridden == null))
				CheckTopLevel(node, command.Name, command.Location, "command");
			Distinct(node.Commands.Select(i => (i.Name, i.Hash, i.Location)));

			List<Field> written = node.Own.Concat(node.Machines.SelectMany(i => i.Outputs)).Where(i => i.Type.IsScalar).ToList();
			if (written.Count > 0 && node.CommandBlock == null && refused.Add(node.Definition))
				_d.Error(node.Definition.Location, $"{node.Definition.Name} writes '{written[0].Name}', which the operator may override, so it takes commands; name its commands block in its file");
		}
	}
}
