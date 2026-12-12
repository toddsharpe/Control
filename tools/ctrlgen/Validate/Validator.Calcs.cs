using System;
using System.Collections.Generic;
using System.Linq;
using static Ctrlgen.Lookup;

namespace Ctrlgen;

//The rules over each calc as its file writes it, and over each instance a node or task runs.
public sealed partial class Validator
{
	//Checks each calc's name and its ports', and that no port is also the group holding another of its kind.
	private void Calcs()
	{
		foreach (Calc calc in _model.Calcs)
		{
			if (CheckIdentifier(calc.Name, calc.Location, "calc name") && CalcReserved.Contains(calc.Name))
				_d.Error(calc.Location, $"calc '{calc.Name}' takes a name its own header declares inside it");

			foreach (List<Port> ports in new[] { calc.Params, calc.Inputs, calc.Outputs, calc.State })
			{
				for (int i = 0; i < ports.Count; i++)
				{
					Port port = ports[i];
					string what = port.Role.ToString().ToLowerInvariant();
					if (port.Role == PortRole.Param ? !CheckIdentifier(port.Name, port.Location, "param name") : !CheckPath(port.Name, port.Location, $"{what} name"))
						continue;

					Port group = ports.Take(i).FirstOrDefault(j => j.Name.StartsWith(port.Name + ".", StringComparison.Ordinal) || port.Name.StartsWith(j.Name + ".", StringComparison.Ordinal));
					if (group != null)
						_d.Error(port.Location, $"calc '{calc.Name}' declares '{port.Name}' and '{group.Name}', so one is a field and also the group holding the other");
				}
			}
		}
	}

	//Checks each node's calc instances: its name, the fields its outputs write, and each input read with prev exactly when its writer runs later in the cycle.
	private void CalcUses()
	{
		foreach (CalcUse use in _model.Runners.SelectMany(i => i.Calcs))
		{
			Node node = use.Node;
			CheckIdentifier(use.Name, use.Location, "calc instance name");
			foreach (Field output in use.Outputs)
				CheckTopLevel(node, (output.Overridden ?? output).Name, output.Location, "output");

			for (int i = 0; i < use.Inputs.Count; i++)
			{
				Port input = use.Calc.Inputs[i];
				foreach (Wire wire in use.Inputs[i].Where(w => !w.IsConstant))
				{
					string wired = wire.Indices.Count == 0 ? wire.Path : $"{wire.Path}[{string.Join(", ", wire.Indices)}]";
					string later = WrittenAt(node, wire.Field) is { } writer && writer.Order > use.Order ? writer.What : null;
					if (later != null && !input.Prev)
						_d.Error(wire.Location, $"calc '{use}' reads '{wired}', which {later} writes later in {node.Name}'s cycle; read it with prev for last cycle's value, or run the writer first");
					else if (later == null && input.Prev)
						_d.Error(wire.Location, $"calc '{use}' reads '{wired}' with prev, but on {node.Name} it is written before {use} runs, so it holds this cycle's value; read it with input");
				}
			}
		}

		foreach (Calc calc in _model.Calcs.Where(i => i.Uses.Count == 0))
			_d.Error(calc.Location, $"calc '{calc.Name}' is instanced by no node or task; add it to the dispatch of each that runs it");
	}
}
