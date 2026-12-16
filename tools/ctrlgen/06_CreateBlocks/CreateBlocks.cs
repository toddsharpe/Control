using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ctrlgen.CreateBlocks;
using C = ctrlgen.CreateBlocks;
using E = ctrlgen.EvalExpressions;
using P = ctrlgen.ParseConfig;

namespace ctrlgen.Phases
{
	public static class CreateBlocks
	{
		public static Vehicle Run(E.Vehicle vehicle, (string File, string Service)? rides, Errors errors) => new Creator(vehicle, rides, errors).Run();

		private sealed class Creator(E.Vehicle vehicle, (string File, string Service)? rides, Errors errors)
		{
			private readonly Dictionary<string, Message> _messages = [];

			public Vehicle Run()
			{
				List<Node> nodes = vehicle.Nodes.Select(i => Node(i, null)).ToList();
				if (rides != null)
					Alone(vehicle.Messages.FirstOrDefault(i => i.File == rides.Value.File), rides.Value.Service);
				foreach (E.Message message in vehicle.Messages)
					Message(message, null);
				return new Vehicle(vehicle.Name, vehicle.Services, vehicle.Constants, vehicle.Enums, vehicle.Typedefs, vehicle.Definitions, _messages.Values.ToList(), nodes);
			}

			private static Port Out(string local, string field, E.DataType type, P.Source at) => new(local, field, type, [], at);

			private void Alone(E.Message share, string name)
			{
				if (share == null)
					return;
				E.Service service = vehicle.Services.FirstOrDefault(i => i.Name == name);
				string link = share.Link == null ? "" : $"_{share.Link}";
				int ends = name.IndexOf("_to_", StringComparison.Ordinal);
				if (service == null)
					errors.Add(share.At, $"{share.Name} is to ride '{name}', which the model's services do not declare{Spelling.Suggest(name, vehicle.Services.Select(i => i.Name))}");
				else if (ends < 1 || !name.EndsWith(link, StringComparison.Ordinal) || ends + "_to_".Length >= name.Length - link.Length)
					errors.Add(share.At, $"{share.Name} rides a service named for its two ends, <sender>_to_<receiver>{link}, which '{name}' is not");
				else
					Carried(share, service, share.At);
			}

			private Message Message(E.Message message, E.Service carrier)
			{
				if (_messages.TryGetValue(message.File, out Message known))
					return known;
				bool packBools = message.PackBools;
				E.Service service = message.Service == null ? carrier : vehicle.Services.First(i => i.Name == message.Service);
				int carried = message.Service == null ? int.MaxValue : Limit(service);
				int limit = message.SamplePeriod > 0 ? int.MaxValue : carried;
				List<Part> parts = [];
				List<Device> devices = [];
				int used = 0;
				void Close()
				{
					parts.Add(new Part(devices, Frame.HeaderSize + used));
					devices = [];
					used = 0;
				}
				foreach (E.Field field in message.Devices.Where(i => !packBools || !i.Type.IsBool))
				{
					if (used > 0 && used + field.Type.Size > limit - Frame.HeaderSize)
						Close();
					devices.Add(new Device(field.Name, field.Type, Frame.HeaderSize + used, -1, field.At));
					used += field.Type.Size;
				}
				List<E.Field> bits = message.Devices.Where(i => packBools && i.Type.IsBool).ToList();
				int start = -1;
				for (int i = 0; i < bits.Count; i++)
				{
					if (i % 8 == 0 && used > 0 && used >= limit - Frame.HeaderSize)
					{
						Close();
						start = -1;
					}
					if (start < 0)
						start = i / 8;
					if (i % 8 == 0)
						used++;
					devices.Add(new Device(bits[i].Name, bits[i].Type, Frame.HeaderSize + used - 1 - (i / 8 - start), i - 8 * start, bits[i].At));
				}
				Close();
				if (parts.Any(i => i.Size > limit))
				{
					Device big = parts.First(i => i.Size > limit).Devices[0];
					errors.Add(big.At, $"{message.Name}'s device '{big.Name}' alone makes a {Schema.FrameSize([new E.Field(big.Name, big.Type, big.At)], packBools)}-byte frame, past the {limit} bytes its service carries");
				}
				if (parts.Count > Frame.MaxParts)
					errors.Add(message.At, $"{message.Name} goes as {parts.Count} frames, past the {Frame.MaxParts} a set of them holds");
				int samples = 0;
				if (message.SamplePeriod > 0)
				{
					int fit = (carried - Frame.HeaderSize) / Math.Max(1, parts[0].Size - Frame.HeaderSize);
					if (fit == 0)
						errors.Add(message.At, $"one sample of {message.Name} makes a {parts[0].Size}-byte frame, past the {carried} bytes its service carries; a frame carries whole samples, so only a telemetry with no sample_period is split");
					samples = (int)Math.Clamp(message.Period / message.SamplePeriod, 1, Math.Clamp(fit, 1, ushort.MaxValue));
				}

				string[] kept = [C.Message.Rejected, C.Message.Receipt[0].Local.Split('.')[0]];
				foreach (E.Field device in message.Devices.Where(i => !message.Telemetry && kept.Contains(i.Name.Split('.')[0])))
					errors.Add(device.At, $"{message.Name}'s device '{device.Name}' takes a name its receiver keeps for what it counts, {kept[0]} and {kept[1]}; name it apart");

				string text = Schema.Text(message.Devices, packBools);
				byte[] stream = Schema.Stream(text);
				if (stream.Length / Frame.FragmentSize > Frame.MaxFragments)
					errors.Add(message.At, $"{message.Name}'s schema needs {stream.Length / Frame.FragmentSize} fragments, past the {Frame.MaxFragments} a decoder accepts");
				return _messages[message.File] = new Message(message.Name, message.Telemetry, message.Period, message.Phase, message.SamplePeriod, samples, parts, text, MD5.HashData(Encoding.ASCII.GetBytes(text)), stream, Schema.FrameSize(message.Devices, packBools), service, message.Gates, message.File, message.At);
			}

			private Message Carried(E.Message share, E.Service service, P.Source at)
			{
				Message message = Message(share, service);
				if (message.Service.Shared != service.Shared)
				{
					string Way(E.Service i) => i.Shared ? $"through shared memory on '{i.Name}'" : $"by socket on '{i.Name}'";
					errors.Add(at, $"{message.Name} goes {Way(message.Service)} and {Way(service)}; a share's file renders one sender and one receiver, for one kind of service, so give the other kind a share file of its own");
					return null;
				}
				int limit = Limit(service);
				if (message.Size <= limit)
					return message;
				C.Device big = message.Devices.FirstOrDefault(i => Schema.FrameSize([new E.Field(i.Name, i.Type, i.At)], share.PackBools) > limit);
				errors.Add(big?.At ?? at, big != null
					? $"{message.Name}'s device '{big.Name}' alone makes a {Schema.FrameSize([new E.Field(big.Name, big.Type, big.At)], share.PackBools)}-byte frame, past the {limit} bytes its service carries"
					: $"{message.Name} is a {message.Size}-byte frame, past the {limit} bytes its service carries; a share goes whole, so only a telemetry is split");
				return null;
			}

			private Node Node(E.Node node, E.Node host)
			{
				string full = host == null ? node.Name : $"{host.Name}.{node.Name}";
				List<Block> blocks = [];
				List<E.Machine> machines = node.Dispatch.Select(i => i is E.Machine m ? m : null).Where(i => i != null).ToList();

				foreach (E.Block block in node.Dispatch)
				{
					switch (block)
					{
						case E.ShareBlock { Tx: false } route:
						{
							E.Service service = Service(route, node, host);
							Message message = service == null ? null : Carried(route.Share, service, route.At);
							if (message == null)
								break;
							if (route.Share.Period % node.Period != 0)
							{
								errors.Add(route.At, $"{route.Share.Name} goes every {route.Share.Period} ns, which is not a whole number of {full}'s cycles of {node.Period} ns");
								break;
							}
							bool beside = route.Task || host != null;
							string receipt = $"rx.{route.Peer}.{route.Share.Name}";
							List<Port> outputs = message.Devices.Select(i => Out(i.Name, beside ? i.Name : $"{route.Peer}.{i.Name}", i.Type, i.At)).ToList();
							outputs.AddRange(C.Message.Receipt.Select(i => Out(i.Local, $"{receipt}.{i.Local.Split('.')[1]}", i.Type, route.At)));
							if (!service.Shared)
								outputs.Add(Out(C.Message.Rejected, "rx.rejected", E.DataType.U32, route.At));
							blocks.Add(new ReceiveBlock($"Rx_{route.Peer}_{route.Share.Name}", route.Peer, message, service, outputs, route.At));
							break;
						}
						case E.ShareBlock route:
						{
							E.Service service = Service(route, node, host);
							Message message = service == null ? null : Carried(route.Share, service, route.At);
							if (message != null && Timing(route.Share, node, full, route.At))
								blocks.Add(new SendBlock($"Tx_{route.Peer}_{route.Share.Name}", route.Peer, message, service, route.At));
							break;
						}
						case E.TelemetryBlock sent:
						{
							E.Message telemetry = sent.Telemetry;
							if (!Timing(telemetry, node, full, sent.At))
								break;
							Message message = Message(telemetry, null);
							blocks.Add(new SendBlock($"Tx_{message.Name}", null, message, message.Service, telemetry.At));
							break;
						}
						case E.CommandSet commandSet:
						{
							E.Service service = vehicle.Services.FirstOrDefault(i => i.Name == commandSet.Service);
							List<Command> commands = commandSet.Commands.Select(i => new Command(i.Name, i.Type, Schema.CommandHash(i.Name), i.At)).ToList();
							List<Port> outputs = commands.Select(i => Out(i.Field, i.Field, i.Type, i.At)).ToList();
							outputs.Add(Out("Receipt.valid", "rx.commands.valid", E.DataType.U32, commandSet.At));
							outputs.Add(Out("Receipt.invalid", "rx.commands.invalid", E.DataType.U32, commandSet.At));
							outputs.Add(Out("Rejected", "rx.rejected", E.DataType.U32, commandSet.At));
							if (service != null)
								blocks.Add(new CommandsBlock("Commands", service, commands, outputs));
							break;
						}
						case E.ConsoleBlock console:
						{
							E.Service service = vehicle.Services.First(i => i.Name == console.Service);
							List<Port> outputs =
							[
								Out("Written", "console.written", E.DataType.Of(E.Primitive.U64), console.At),
								Out("Dropped", "console.dropped", E.DataType.U32, console.At)
							];
							blocks.Add(new ConsoleBlock("Console", service, Limit(service), outputs, console.At));
							break;
						}
						case E.AlarmSet set:
						{
							List<Port> outputs = set.Alarms.Select(i => Out(E.AlarmSet.Field(i.Name), E.AlarmSet.Field(i.Name), E.DataType.Bool, i.At)).ToList();
							outputs.AddRange(set.Alarms.Select(i => Out(E.AlarmSet.LatchLocal(i.Name), E.AlarmSet.Latch(i.Name), E.DataType.Bool, i.At)));
							foreach (E.Alarm alarm in set.Alarms)
							{
								for (int i = 0; i < alarm.Conditions.Count; i++)
								{
									if (alarm.Conditions[i].Persistence > 1)
										outputs.Add(Out(E.AlarmSet.CountLocal(alarm.Name, i + 1), $"alarm.{alarm.Name}_{i + 1}_count", E.DataType.U32, alarm.Conditions[i].At));
								}
							}
							blocks.Add(new AlarmsBlock(set.Name, set, outputs, false, []));
							break;
						}
						case E.Machine machine:
						{
							string name = machine.Name;
							if (machine.StateEnum == null)
								break;
							List<Port> outputs =
							[
								Out("current_state", $"{name}.current_state", E.DataType.Of(machine.StateEnum), machine.At),
								Out("previous_state", $"{name}.previous_state", E.DataType.Of(machine.StateEnum), machine.At),
								Out("pending", $"{name}.pending", E.DataType.Of(machine.CommandEnum), machine.At),
								Out("tick", $"{name}.tick", E.DataType.U32, machine.At),
								Out("state_entry_time", $"{name}.state_entry_time", E.DataType.I64, machine.At)
							];
							if (machine.PhaseEnum != null)
							{
								outputs.Add(Out("current_phase", $"{name}.current_phase", E.DataType.Of(machine.PhaseEnum), machine.At));
								foreach (string enabled in machine.Phases.SelectMany(i => i.Blocks).Distinct())
									outputs.Add(Out($"enabled.{enabled}", $"{name}.enabled.{enabled}", E.DataType.Bool, machine.At));
							}
							outputs.AddRange(machine.Outputs.Select(i => Out(i.Name, $"{name}.{i.Name}", i.Type, i.At)));
							blocks.Add(new MachineBlock(name, machine, outputs));
							break;
						}
						case E.BlockInstance instance:
						{
							List<Port> outputs = [];
							foreach (E.Field output in instance.Resolved.Outputs)
							{
								E.Bind bind = instance.Binds.FirstOrDefault(i => i.Local == output.Name);
								if (bind != null && (bind.Path == null || bind.Indices.Count > 0))
								{
									errors.Add(bind.At, $"{full}'s {instance.Name} binds output '{output.Name}' to more than a field's name; an output writes a whole field, so it takes no index or value");
									continue;
								}
								outputs.Add(Out(output.Name, bind?.Path ?? output.Name, output.Type, bind?.At ?? output.At));
							}
							outputs.AddRange(instance.Resolved.State.Select(i => Out(i.Name, $"{instance.Name}.{i.Name}", i.Type, i.At)));
							List<string> gates = machines.Where(i => i.Phases.Any(j => j.Blocks.Contains(instance.Name))).Select(i => $"{i.Name}.enabled.{instance.Name}").ToList();
							blocks.Add(new DefinedBlock(instance.Name, instance, outputs, gates));
							break;
						}
					}
				}

				List<Node> tasks = node.Tasks.Select(i => Node(i, node)).ToList();
				return new Node(node.Name, node.Kind, host?.Name, node.Period, node.Mux, blocks, tasks, node.File, node.At);
			}

			private int Limit(E.Service service) => service.Shared ? int.MaxValue : service.Max > 0 ? service.Max : Frame.Mtu;

			private bool Timing(E.Message message, E.Node node, string full, P.Source at)
			{
				if (message.Period % node.Period != 0)
				{
					errors.Add(at, $"{message.Name} goes every {message.Period} ns, which is not a whole number of {full}'s cycles of {node.Period} ns");
					return false;
				}
				if (message.Phase % node.Period != 0)
				{
					errors.Add(at, $"{message.Name}'s phase of {message.Phase} ns is not a whole number of {full}'s cycles of {node.Period} ns");
					return false;
				}
				if (message.SamplePeriod % node.Period != 0)
				{
					errors.Add(at, $"{message.Name} takes a sample every {message.SamplePeriod} ns, which is not a whole number of {full}'s cycles of {node.Period} ns");
					return false;
				}
				return true;
			}

			private E.Service Service(E.ShareBlock route, E.Node node, E.Node host)
			{
				string me = node.Name;
				string name = (route.Tx ? $"{me}_to_{route.Peer}" : $"{route.Peer}_to_{me}") + (route.Share.Link == null ? "" : $"_{route.Share.Link}");
				E.Service service = vehicle.Services.FirstOrDefault(i => i.Name == name);
				string way = route.Tx ? $"from {me} to {route.Peer}" : $"from {route.Peer} to {me}";
				if (service == null)
				{
					errors.Add(route.At, $"{route.Share.Name} goes {way} on service '{name}', which the model's services do not declare{Spelling.Suggest(name, vehicle.Services.Select(i => i.Name))}");
					return null;
				}
				if ((route.Task || host != null) && !service.Shared)
				{
					errors.Add(route.At, $"{route.Share.Name} goes {way}, a node and its task, so service '{name}' is shared memory, shared: true");
					return null;
				}
				return service;
			}
		}
	}
}
