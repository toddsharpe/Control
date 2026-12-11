using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ctrlgen;

//The resolved model as JSON, for tools such as command.py that need its nodes, commands and frames without reading generated code, built as nodes rather than by reflection, so a native build writes it.
public static class ModelJson
{
	//Indented, each line ending in \n on every platform, as every other file ctrlgen writes does.
	private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, NewLine = "\n" };

	public static string Write(Model model)
	{
		JsonObject document = new()
		{
			["namespace"] = model.Namespace,
			["vehicle"] = model.Vehicle == null ? null : new JsonObject { ["name"] = model.Vehicle.Name, ["nodes"] = Strings(model.Vehicle.Nodes.Select(i => i.Name)) },
			["services"] = Array(model.Services, service => new JsonObject
			{
				["name"] = service.Name,
				["index"] = service.Index,
				["address"] = service.Shared ? null : string.Join(".", service.Address),
				["port"] = service.Shared ? null : service.Port,
				["multicast"] = service.IsMulticast,
				["max"] = service.Max == 0 ? null : service.Max,
				["shared"] = service.Shared,
				["limit"] = service.Limit == null ? null : service.Limit == 0 ? (JsonNode)"show" : (JsonNode)service.Limit.Value
			}),
			["enums"] = Array(model.AllEnums, i => new JsonObject { ["name"] = i.SchemaName, ["members"] = Strings(i.Members) }),
			["types"] = Array(model.Typedefs, i => new JsonObject { ["name"] = i.Name, ["type"] = i.Target.Schema }),
			["structs"] = Array(model.Structs, i => new JsonObject { ["name"] = i.Name, ["members"] = Array(i.Members, j => new JsonObject { ["name"] = j.Name, ["type"] = j.Type.Schema }) }),
			["nodes"] = Array(model.Nodes, node => new JsonObject
			{
				["name"] = node.Name,
				["definition"] = node.Definition.Name,
				["index"] = node.Index,
				["period"] = node.Period,
				["isolated"] = node.Definition.Isolated,
				["listens"] = Strings(node.Listens.Select(i => i.Name)),
				["command_service"] = node.CommandService?.Name,
				["console_service"] = node.ConsoleService?.Name,
				["fields"] = Fields(node),
				["calcs"] = Calcs(node),
				["dispatch"] = Dispatch(node),
				["commands"] = Array(node.Commands, command => new JsonObject
				{
					["name"] = command.Name,
					["type"] = command.Type.Schema,
					["code"] = Primitives.Code(command.Type.Primitive),
					["members"] = command.Type.Enum == null ? null : Strings(command.Type.Enum.Members),
					["hash"] = command.Hash
				}),
				["machines"] = Machines(node),
				["tasks"] = Array(node.Tasks, task => new JsonObject
				{
					["name"] = task.Name,
					["task"] = task.Definition.Name,
					["period"] = task.Period,
					["fields"] = Fields(task),
					["calcs"] = Calcs(task),
					["dispatch"] = Dispatch(task),
					["machines"] = Machines(task)
				})
			}),
			["messages"] = Array(model.Messages, message => new JsonObject
			{
				["name"] = message.FullName,
				["sender"] = message.Sender.Name,
				["receivers"] = Strings(message.Receivers.Select(i => i.Name)),
				["telemetry"] = message.Telemetry,
				["service"] = message.Service.Name,
				["period"] = message.Period,
				["phase"] = message.Definition.Phase,
				["gates"] = Strings(message.Gates.Select(i => i.Path)),
				["size"] = message.FrameSize,
				["fragments"] = message.Fragments,
				["hash"] = Convert.ToHexString(message.Hash).ToLowerInvariant(),
				["schema"] = message.Schema
			}),
			["links"] = Array(model.Links, link => new JsonObject
			{
				["name"] = link.Name,
				["sender"] = link.Sender.Name,
				["receiver"] = link.Receivers[0].Name,
				["service"] = link.Service.Name,
				["fields"] = Strings(link.Fields.Select(i => i.Path))
			})
		};

		return document.ToJsonString(Options) + "\n";
	}

	//What a physical node and a task both have: fields, calc instances, a dispatch and machines.
	private static JsonArray Fields(Node node) => Array(node.Fields, field => new JsonObject { ["name"] = field.Name, ["type"] = field.Type.Schema, ["kind"] = field.Kind.ToString().ToLowerInvariant() });

	private static JsonArray Calcs(Node node) => Array(node.Calcs, use => new JsonObject { ["name"] = use.Name, ["calc"] = use.Calc.Name, ["gate"] = use.Gate?.Name });

	private static JsonArray Dispatch(Node node) => Array(node.Dispatch, step => new JsonObject { ["kind"] = StepKind(step), ["name"] = step is MessageStep m ? m.Message.FullName : step.Name });

	//What a dispatch's step does, as its node's file names it.
	private static string StepKind(IStep step) => step switch
	{
		Machine => "machine",
		CalcUse => "calc",
		MessageStep { Sends: false } => "share_rx",
		MessageStep { Message.Telemetry: true } => "telemetry",
		_ => "share_tx"
	};

	private static JsonArray Machines(Node node) => Array(node.Machines, machine => new JsonObject { ["name"] = machine.Name, ["states"] = Strings(machine.States.Members) });

	private static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonNode> node) => new(items.Select(node).ToArray());

	private static JsonArray Strings(IEnumerable<string> items) => new(items.Select(i => (JsonNode)i).ToArray());
}
