using System;
using System.Collections.Generic;
using System.Linq;

namespace Ctrlgen;

//The nodes and the vehicle: each node's and task's definition, every physical node the manifest lists written out from it, and the tasks each runs beside it.
public sealed partial class Analyzer
{
	//Checks each node's and task's definition, then writes out every physical node the manifest lists, numbered by its node in the manifest's order so motor1 is the first Motor it lists.
	private void Definitions()
	{
		foreach (NodeDecl d in _declarations.Nodes)
		{
			if (!CheckIdentifier(d.Name, d.Location, "node name"))
				continue;
			NodeDefinition first = _model.Definitions.FirstOrDefault(i => i.Name == d.Name);
			if (first != null)
			{
				_d.Error(d.Location, first.Task || d.Task ? $"'{d.Name}' names both a node and a task, the first at {first.Location}" : $"node '{d.Name}' is defined twice, first at {first.Location}");
				continue;
			}
			if (Node.Pascal(d.Name) is "Calc" or "Message" or "Command" or "Service" or "Program" || d.Name == "Rx")
			{
				_d.Error(d.Location, $"node '{d.Name}' takes a name the generated code already uses; a node names a namespace of its own, {Node.Pascal(d.Name)}");
				continue;
			}
			NodeDefinition same = _model.Definitions.FirstOrDefault(i => Node.Pascal(i.Name) == Node.Pascal(d.Name));
			if (same != null)
			{
				_d.Error(d.Location, $"nodes '{same.Name}' and '{d.Name}' would share the namespace {Node.Pascal(d.Name)}");
				continue;
			}

			NodeDefinition definition = new() { Name = d.Name, Location = d.Location, Task = d.Task, Period = Period(d.Period, $"{(d.Task ? "task" : "node")} {d.Name}'s period", d.Location) };
			_declared[definition] = d;
			_model.Definitions.Add(definition);
		}

		foreach (VehicleDecl v in _declarations.Vehicles.Skip(1))
			_d.Error(v.Location, $"the model has two vehicles, the first at {_declarations.Vehicles[0].Location}; a model's manifest lists one");
		if (_declarations.Vehicles.Count > 0 && CheckIdentifier(_declarations.Vehicles[0].Name, _declarations.Vehicles[0].Location, "vehicle name"))
			_vehicle = _declarations.Vehicles[0];

		Dictionary<NodeDefinition, int> numbered = new();
		foreach (EntryDecl entry in _declarations.Entries)
		{
			NodeDefinition definition = _model.Definitions.FirstOrDefault(i => i.Name == entry.Node && !i.Task);
			if (definition == null)
				continue;

			for (int i = 0; i < entry.Count; i++)
			{
				numbered[definition] = numbered.GetValueOrDefault(definition) + 1;
				string name = $"{definition.Name.ToLowerInvariant()}{numbered[definition]}";
				_manifest.Add(name);
				_written.Add(WriteOut(entry, definition, name));
			}
		}
	}

	//A physical node as if written out: its node's dispatch, its manifest entry overriding calc instances' binds, then the entry's own calc instances, and its node's and entry's telemetry and shares.
	private Written WriteOut(EntryDecl entry, NodeDefinition definition, string name)
	{
		NodeDecl d = _declared[definition];
		Written written = new() { Name = name, Definition = definition, Location = entry.Location, Console = d.Console };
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
		written.Services.AddRange(entry.Services);
		written.Telemetry.AddRange(d.Telemetry.Concat(entry.Telemetry));
		written.ShareTx.AddRange(d.ShareTx.Concat(entry.ShareTx));
		written.ShareRx.AddRange(d.ShareRx.Concat(entry.ShareRx));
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

			CheckIdentifier(w.Name, w.Location, "node name");
			if (w.Name.Length > Frame.NodeSize)
				_d.Error(w.Location, $"node name '{w.Name}' is longer than the {Frame.NodeSize} characters a frame header carries");

			NodeDefinition clash = _model.Definitions.FirstOrDefault(i => Node.Pascal(i.Name) == Node.Pascal(w.Name));
			if (clash != null)
				_d.Error(w.Location, $"node '{w.Name}' would share the namespace {Node.Pascal(w.Name)} with node '{clash.Name}'");
			Node node = new() { Name = w.Name, Period = Math.Max(w.Definition.Period, 1), Location = w.Location, Definition = w.Definition };
			w.Definition.Instances.Add(node);
			_model.Nodes.Add(node);
		}

		foreach (NodeDefinition definition in _model.Definitions.Where(i => i.Instances.Count == 0 && !i.Task))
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

	//Makes each task a node lists run beside every physical node of it, as if written out, named for both, as fc1.FcCtrl; a task runs beside one node.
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
			{
				_d.Error(t.Location, $"task '{task.Name}' is listed by no node; add it to the tasks of the node it runs beside");
				continue;
			}

			foreach (Node host in task.Host.Instances)
			{
				Node node = new() { Name = $"{host.Name}.{task.Name}", Period = Math.Max(task.Period, 1), Location = t.Location, Definition = task, Host = host };
				task.Instances.Add(node);
				host.Tasks.Add(node);

				Written written = new() { Name = node.Name, Definition = task, Location = t.Location, Task = true };
				written.Dispatch.AddRange(t.Dispatch);
				written.ShareTx.AddRange(t.ShareTx);
				written.ShareRx.AddRange(t.ShareRx);
				_written.Add(written);
			}
		}
	}

	//Gives each physical node its cycle figures among its inputs, which the runtime writes as each cycle runs.
	private void CycleFields()
	{
		foreach (Node node in _model.Nodes)
		{
			foreach (Slot figure in Node.CycleFigures)
				node.Inputs.Add(new Field { Name = figure.Name, Type = figure.Type, Default = Value.Default(figure.Type), Kind = FieldKind.Cycle, Location = node.Location, Node = node });
		}
	}

	//Each node listens on every service carrying a frame for it and sends on every one it puts a frame on, each service's longest frame is its messages', commands' or consoles' longest, and a unicast service can have only one listener.
	private void Listens()
	{
		foreach (Node node in _model.Nodes)
		{
			IEnumerable<Service> carrying = node.Receives.Select(i => i.Service).Append(node.CommandService).Where(i => i != null);
			node.Listens.AddRange(carrying.Distinct().OrderBy(i => i.Index));
			IEnumerable<Service> putting = node.Sends.Select(i => i.Service).Append(node.ConsoleService).Where(i => i != null);
			node.SendsOn.AddRange(putting.Distinct().OrderBy(i => i.Index));
		}

		foreach (Service service in _model.Services)
		{
			IEnumerable<int> frames = _model.Messages.Where(i => i.Service == service).Select(i => i.FrameSize);
			if (_model.Nodes.Any(i => i.CommandService == service))
				frames = frames.Append(Frame.CommandSize);
			if (_model.Nodes.Any(i => i.ConsoleService == service))
				frames = frames.Append(Frame.ConsoleSize);
			service.Longest = frames.DefaultIfEmpty(0).Max();
		}

		foreach (Service service in _model.Services.Where(i => !i.IsMulticast && !i.Shared))
		{
			List<Node> listeners = _model.Nodes.Where(i => i.Listens.Contains(service)).ToList();
			if (listeners.Count > 1)
				_d.Error(service.Location, $"'{service.Name}' is unicast at {service.Endpoint}, so only one node can listen on it, but {string.Join(" and ", listeners.Select(i => i.Name))} receive on it; give it a multicast group");
		}
	}

	//Gives each node a handler per service it listens on: what it takes there, what it leaves there, and whose consoles come there.
	private void Handlers()
	{
		foreach (Node node in _model.Nodes)
		{
			foreach (Service service in node.Listens)
			{
				Handler handler = new()
				{
					Service = service,
					CarriesCommands = _model.Nodes.Any(i => i.CommandService == service),
					TakesCommands = service == node.CommandService && node.Commands.Count > 0
				};
				handler.Heard.AddRange(_model.Nodes.Where(i => i.ConsoleService == service));
				handler.Taken.AddRange(node.Receives.Where(i => i.Service == service));
				handler.Left.AddRange(_model.Messages.Where(i => i.Service == service && !node.Receives.Contains(i)));
				node.Handlers.Add(handler);
			}
		}
	}
}
