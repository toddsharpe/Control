using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//Commands blocks from their files, and each physical node's commands, each a field under its name, on the service the node takes them on.
public sealed partial class Builder
{
	//Makes each commands block from its file alone: each command typed with no node in view, the value it starts at and the CRC-32 its frames name it by.
	private void CommandBlocks()
	{
		foreach (CommandsDecl c in _declarations.Commands)
		{
			CommandBlock first = _model.CommandBlocks.FirstOrDefault(i => i.Name == c.Name);
			if (first != null)
			{
				_d.Error(c.Location, $"commands '{c.Name}' are defined twice, first at {first.Location}");
				continue;
			}

			CommandBlock block = new() { Name = c.Name, Service = c.Service, Location = c.Location };
			foreach (FieldDecl f in c.Commands)
			{
				string flattened = f.Name.Replace('.', '_');
				Command flat = block.Commands.FirstOrDefault(i => i.Flat == flattened);
				if (flat != null)
				{
					_d.Error(f.Location, flat.Name == f.Name ? $"commands '{c.Name}' list '{f.Name}' twice" : $"'{f.Name}' and '{flat.Name}' both flatten to {flat.Flat}, which names a command's tag");
					continue;
				}

				DataType type = ResolveDefined(f.Type, "commands block");
				if (type == null)
					continue;
				if (!type.IsScalar)
				{
					_d.Error(f.Location, $"command '{f.Name}' is a {type}; a command is one value, a primitive or an enum");
					continue;
				}

				Value value = ValueOrDefault(f.Default, type, f.Name);
				if (value == null)
					continue;

				uint hash = Schema.Crc32(f.Name);
				block.Commands.Add(new Command(f.Name, type, value, hash, f.Location));
			}
			_model.CommandBlocks.Add(block);
		}
	}

	//Gives each node's physical nodes the commands block its file lists, one at most, each command a field under the name the block gives it.
	private void Commands()
	{
		List<(CommandBlock, Node)> taking = new();
		foreach (NodeDefinition definition in _model.Definitions)
		{
			List<NameRef> named = _declared[definition].Commands;
			if (named.Count > 1)
				_d.Error(named[1].Location, $"{definition.Name} lists commands '{named[0].Name}' and '{named[1].Name}'; a node takes one commands block");
			NameRef r = named.FirstOrDefault();
			if (r == null)
				continue;
			CommandBlock block = _model.CommandBlocks.FirstOrDefault(i => i.Name == r.Name);
			if (block == null)
				continue;
			taking.AddRange(definition.Instances.Select(i => (block, i)));
		}

		foreach ((CommandBlock block, Node node) in taking)
		{
			node.CommandBlock = block;
			node.CommandService = FindService(block.Service, block.Location, $"{node.Name}'s commands");
			foreach (Command command in block.Commands)
			{
				Field field = new() { Name = command.Name, Type = command.Type, Default = command.Default, Kind = FieldKind.Command, Location = command.Location, Node = node, Hash = command.Hash };
				node.Commands.Add(field);
				node.Inputs.Add(field);
			}
		}
	}
}
