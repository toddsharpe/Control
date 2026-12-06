using System;
using System.Linq;
using System.Text.Json;

namespace Ctrlgen;

//The resolved model as JSON, for tools such as command.py that need its nodes, commands and frames without parsing C++.
public static class ModelJson
{
	private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

	public static string Write(Model model)
	{
		var document = new
		{
			@namespace = model.Namespace,
			vehicle = model.Vehicle == null ? null : new { name = model.Vehicle.Name, nodes = model.Vehicle.Nodes.Select(i => i.Name) },
			services = model.Services.Select(service => new
			{
				name = service.Name,
				index = service.Index,
				address = string.Join(".", service.Address),
				port = service.Port,
				multicast = service.IsMulticast,
				max = service.Max == 0 ? (int?)null : service.Max,
				sink = service.Sink
			}),
			enums = model.Enums.Concat(model.Definitions.SelectMany(i => i.Scope.Enums)).Concat(model.Nodes.SelectMany(i => i.Enums)).Select(i => new { name = i.SchemaName, members = i.Members }),
			types = model.Aliases.Select(i => new { name = i.Name, type = i.Target.Schema }),
			structs = model.Structs.Select(i => new { name = i.Name, members = i.Members.Select(j => new { name = j.Name, type = j.Type.Schema }) }),
			nodes = model.Nodes.Select(node => new
			{
				name = node.Name,
				definition = node.Definition.Name,
				index = node.Index,
				rate = node.Rate,
				listens = node.Listens.Select(i => i.Name),
				command_service = node.CommandService?.Name,
				console_service = node.ConsoleService?.Name,
				fields = node.Fields.Select(field => new { name = field.Name, type = field.Type.Schema, kind = field.Kind.ToString().ToLowerInvariant() }),
				calcs = node.Calcs.Select(use => new { name = use.Name, calc = use.Calc.Name, gate = use.Gate?.Name }),
				commands = node.Commands.Select(command => new
				{
					name = command.Name,
					type = command.Type.Schema,
					code = Primitives.Code(command.Type.Primitive),
					members = command.Type.Enum?.Members,
					hash = command.Hash
				}),
				machines = node.Machines.Select(machine => new
				{
					name = machine.Name,
					states = machine.States.Members,
					after = machine.After
				})
			}),
			messages = model.Messages.Select(message => new
			{
				name = message.FullName,
				sender = message.Sender.Name,
				receivers = message.Receivers.Select(i => i.Name),
				telemetry = message.Telemetry,
				service = message.Service.Name,
				period = message.Period,
				phase = message.Definition.Phase,
				gates = message.Gates.Select(i => i.Path),
				size = message.FrameSize,
				fragments = message.Fragments,
				hash = Convert.ToHexString(message.Hash).ToLowerInvariant(),
				schema = message.Schema
			})
		};

		return JsonSerializer.Serialize(document, Options) + "\n";
	}
}
