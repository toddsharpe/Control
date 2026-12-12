using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The nodes and the vehicle: each node's and task's definition, every physical node the manifest lists written out from it, and the tasks each runs beside it.
public sealed partial class Builder
{
	//Makes each node's and task's definition, then writes out every physical node the manifest lists, by the name its entry gives it.
	private void Definitions()
	{
		foreach (NodeDecl d in _declarations.Nodes)
		{
			NodeDefinition first = _model.Definitions.FirstOrDefault(i => i.Name == d.Name);
			if (first != null)
			{
				_d.Error(d.Location, first.Task || d.Task ? $"'{d.Name}' names both a node and a task, the first at {first.Location}" : $"node '{d.Name}' is defined twice, first at {first.Location}");
				continue;
			}

			NodeDefinition definition = new() { Name = d.Name, Location = d.Location, Task = d.Task, Isolated = d.Isolated, Period = Period(d.Period, $"{(d.Task ? "task" : "node")} {d.Name}'s period", d.Location) };
			_declared[definition] = d;
			_model.Definitions.Add(definition);
		}

		foreach (VehicleDecl v in _declarations.Vehicles.Skip(1))
			_d.Error(v.Location, $"the model has two vehicles, the first at {_declarations.Vehicles[0].Location}; a model's manifest lists one");
		if (_declarations.Vehicles.Count > 0)
			_vehicle = _declarations.Vehicles[0];

		foreach (EntryDecl entry in _declarations.Entries)
		{
			NodeDefinition definition = _model.Definitions.FirstOrDefault(i => i.Name == entry.Node && !i.Task);
			if (definition == null)
				continue;
			_manifest.Add(entry.Name);
			_written.Add(WriteOut(entry, definition, entry.Name));
		}
	}

	//A physical node as if written out: its node's dispatch, its manifest entry overriding calc instances' binds, then the entry's own steps.
	private Written WriteOut(EntryDecl entry, NodeDefinition definition, string name)
	{
		NodeDecl d = _declared[definition];
		Written written = new() { Name = name, Definition = definition, Location = entry.Location };
		foreach (OverrideDecl o in entry.Overrides.Where(o => !d.Instances.Any(u => u.Called == o.Instance)))
			_d.Error(o.Bind.Location, $"{definition.Name} has no calc instance '{o.Instance}'{Spelling.Suggest(o.Instance, d.Instances.Select(u => u.Called))}");
		foreach (StepDecl step in d.Dispatch)
		{
			InstanceDecl u = step.Instance;
			if (u == null)
			{
				written.Dispatch.Add(step);
				continue;
			}
			List<BindDecl> mine = entry.Overrides.Where(o => o.Instance == u.Called).Select(o => o.Bind).ToList();
			List<BindDecl> binds = u.Binds.Where(b => !mine.Any(i => i.Local == b.Local)).Concat(mine).ToList();
			written.Dispatch.Add(new StepDecl(u with { Binds = binds }, null));
		}
		written.Dispatch.AddRange(entry.Dispatch);
		return written;
	}

	//Makes each physical node the manifest lists, in name order, each with its place in it.
	private void Nodes()
	{
		Dictionary<string, Written> seen = new();
		foreach (Written w in _written)
		{
			if (seen.TryGetValue(w.Name, out Written first))
			{
				_d.Error(w.Location, $"node '{w.Name}' is declared twice, first at {first.Location}");
				continue;
			}
			seen[w.Name] = w;

			Node node = new() { Name = w.Name, Period = Math.Max(w.Definition.Period, 1), Location = w.Location, Definition = w.Definition };
			w.Definition.Instances.Add(node);
			_model.Nodes.Add(node);
		}

		if (_vehicle != null)
		{
			_model.Vehicle = new Vehicle { Name = _vehicle.Name, Location = _vehicle.Location };
			_model.Vehicle.Nodes.AddRange(_manifest.Select(i => _model.Find(i)).Where(i => i != null).Distinct());
		}

		_model.Nodes.Sort((i, j) => string.CompareOrdinal(i.Name, j.Name));
		for (int i = 0; i < _model.Nodes.Count; i++)
			_model.Nodes[i].Index = i;
	}

	//Makes each task a node lists run beside every physical node of it, as if written out, named for both, as fc1.fc_ctrl; a task runs beside one node.
	private void Tasks()
	{
		foreach (NodeDefinition definition in _model.Definitions.Where(i => !i.Task))
		{
			HashSet<string> listed = new();
			foreach (NameRef r in _declared[definition].Tasks)
			{
				NodeDefinition task = _model.Definitions.FirstOrDefault(i => i.Name == r.Name && i.Task);
				if (task == null)
					continue;
				if (!listed.Add(r.Name))
				{
					_d.Error(r.Location, $"{definition.Name} lists task '{r.Name}' twice");
					continue;
				}
				if (task.Host != null)
				{
					_d.Error(r.Location, $"task '{r.Name}' runs beside {task.Host.Name} already; a task runs beside one node, sharing with it alone");
					continue;
				}
				task.Host = definition;
			}
		}

		foreach (NodeDefinition task in _model.Definitions.Where(i => i.Task))
		{
			NodeDecl t = _declared[task];
			if (task.Host == null)
				continue;

			foreach (Node host in task.Host.Instances)
			{
				Node node = new() { Name = $"{host.Name}.{task.Name}", Period = Math.Max(task.Period, 1), Location = t.Location, Definition = task, Host = host };
				task.Instances.Add(node);
				host.Tasks.Add(node);

				Written written = new() { Name = node.Name, Definition = task, Location = t.Location, Task = true };
				written.Dispatch.AddRange(t.Dispatch);
				_written.Add(written);
			}
		}
	}
}
