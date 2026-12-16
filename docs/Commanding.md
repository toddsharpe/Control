# Commanding

## Overview

An operator changes a node's fields by sending commands, one field per frame. Every node takes exactly one command set: the set says which fields of its own the node takes, and the node's file names it under `commands`. The block that takes them also carries the operator's overrides, with nothing more to write: every value a block or a state machine produces on a node can be replaced by a value the operator sends.

## Details

### The command set

The file is `nodes/<node>/commands/<node>_commands.yaml`. Its name ends in `_commands` and is the file's name.

| Key | Meaning |
|---|---|
| `name` | the set's name |
| `service` | the service its frames arrive on |
| `commands` | the fields a command may set, each a name and one scalar type; left out when the node takes none of its own |

A node's file names its one command set, as `commands: <node>_commands`, a key beside its dispatch and never a block in it. A node whose file names none fails the build. Each cycle the node takes its commands right after its `Cycle` block and before its shares, so every block reads what the operator sent by then. A task names none.

### A command frame

A command is 40 bytes, all integers little-endian. Its first 20 bytes are the ones every frame starts with, see [Telemetry](Telemetry.md), and the whole frame is a C struct, `Control::command_frame_t` in `inc/runtime/Command.h`.

| Offset | Bytes | Content |
|---|---|---|
| 0 | 4 | the magic, `NMP1` |
| 4 | 2 | the frame's type, 2 for a command |
| 6 | 2 | the id of the physical node it is for |
| 8 | 8 | the sender's timestamp |
| 16 | 4 | the vehicle's serial |
| 20 | 2 | the sender's sequence number |
| 22 | 1 | the value's type code |
| 23 | 1 | reserved, zero |
| 24 | 8 | the hash of the field's name: the first eight bytes of its MD5 |
| 32 | 8 | the value |

A node checks neither the serial nor the sequence number yet.

### What the block does each cycle

1. It reads the frames that wait on its service, up to one for every command of every node on that service. Its socket holds as many, so a burst that sets each command once arrives whole; a longer one is cut short without a count.
2. A frame that is not a command adds one to `commands.rx_rejected`.
3. A command for another node is ignored. Nodes of one kind share a service, so each sees the others' commands.
4. A command whose hash is one of the node's fields, and whose type code is that field's, sets the field and adds one to `commands.rx_valid`. An enum's value must also be one of its members.
5. Any other command adds one to `commands.rx_invalid`.

A command sets its field once. The field keeps that value until another command changes it.

### Operator overrides

On a node, each overridable field `X` becomes four fields and two commands:

| Field | Written by | Meaning |
|---|---|---|
| `X_ctrl` | the block or machine | what it computed |
| `X_override` | a command | whether the operator's value is used |
| `X_operator` | a command | the operator's value |
| `X` | a `Mux` block | what every reader sees |

A `Mux` block runs right after the writer, every cycle, and sets `X` to `X_operator` while `X_override` is true and to `X_ctrl` otherwise. The writer itself does not change: it writes its output as before, and the generator points that output at `X_ctrl`.

What is overridable:

- every scalar output of a hand-written block;
- every output a state machine declares.

What is not: arrays, a block's state, a machine's own state such as `current_state`, and received fields. An alarm is not overridable either; it has an inhibit command, a reset command and overridable limits instead, see [Alarms](Alarms.md).

`Mux` is a block of the model, not of the generator: `blocks/Mux_block.yaml` and `blocks/Mux.cpp`. A node with overridable fields and no such block fails the build.

A telemetry that carries `X` must also carry `X_ctrl`, `X_operator` and `X_override`, so a listener can always tell a computed value from an overridden one.

A task takes no commands, so its fields get no overrides.

## Implementation

The pad takes one command of its own, which starts the countdown:

```yaml
# src_falcon/nodes/pad/commands/pad_commands.yaml
name: pad_commands
imports:
  - services_svc
service: cmd_pad
commands:
  - { name: cmd.start, type: bool }
```

```yaml
# src_falcon/nodes/pad/pad_node.yaml
commands: pad_commands
```

Every node's commands are taken by one block of the runtime, `Control::Commands` in `inc/runtime/Command.h`. What the generator writes for a node is the table that block reads: one entry for each command, its own and each override's, giving the command's hash and the field it sets. The table is one of the node's views, a constant like the rest of them:

```cpp
// build/gen/falcon/pad1/pad1.cpp
.Commands_table
{
	{ 0x18d423171cfad3adu, state.cmd.start },
	{ 0xc6165ab1c5fcb275u, state.CycleTime_override },
	{ 0xb2c42ee11cb1c2c7u, state.CycleTime_operator },
	// ...
},
.Commands_in{},
.Commands_out{ views.Commands_table, state.commands.rx_valid, state.commands.rx_invalid, state.commands.rx_rejected },
```

An entry takes its type from the field it names, so a table cannot give a field the wrong one. An entry for an enum also counts the enum's members:

```cpp
// build/gen/falcon/s1_fc/s1_fc.cpp
{ 0xac04dcb3b6fc6201u, state.alarm.engine_out_1_value2_operator, 12u },
```

The node runs the block with its own id, its commands service and the frames a cycle may take, one for each command on the service:

```cpp
::Control::Commands::Run<::Control::Commands::Params{ ::falcon::pad1::NODE_ID, ::falcon::Service::cmd_pad, 19 }>(views.Commands_in, views.Commands_out);
```

The block finds a frame's hash in the table and stores the value as the entry's type:

```cpp
// inc/runtime/Command.h
template <Params param>
static void Run(const Inputs&, const Outputs& out)
{
	alignas(command_frame_t) uint8_t frame[MAX_FRAME];
	for (size_t i = 0; i < param.Frames; i++)
	{
		const size_t length = udp<param>.Read(frame, sizeof(frame));
		if (length == 0)
			break;
		if (!IsCommand(frame, length))
		{
			out.rx_rejected++;
			continue;
		}

		const command_frame_t& command = *reinterpret_cast<const command_frame_t*>(frame);
		if (command.node != param.Node)
			continue;

		if (Take(command, out.Table))
			out.rx_valid++;
		else
			out.rx_invalid++;
	}
}
```

A command set renders no file of its own, so `ctrlgen` refuses one given alone and says so.

An engine's machine declares the output `valve`. In the engine node's state it is four fields:

```cpp
struct engine_t
{
	// ...
	bool valve_ctrl;
	bool valve_override;
	bool valve_operator;
	bool valve;
	// ...
} engine;
```

The node wires the machine to `valve_ctrl` and a `Mux` to all four, and runs the `Mux` right after the machine:

```cpp
// build/gen/falcon/m1/m1.cpp
.engine_out{ state.engine.current_state, /* ... */ state.engine.ready_ctrl, state.engine.valve_ctrl, state.engine.igniter_ctrl },
.engine_valve_mux_in{ state.engine.valve_ctrl, state.engine.valve_operator, state.engine.valve_override },
.engine_valve_mux_out{ state.engine.valve },

::falcon::m1::engine::Run(views.engine_in, views.engine_out);
// ...
::falcon::Block::Mux<bool>::Run(views.engine_valve_mux_in, views.engine_valve_mux_out);
```

The `Mux` block itself:

```yaml
# src_falcon/blocks/Mux_block.yaml
name: Mux
types:
  - T
inputs:
  - { name: Value1, type: T }
  - { name: Value2, type: T }
  - { name: Select, type: bool }
outputs:
  - { name: Value, type: T }
```

```cpp
// src_falcon/blocks/Mux.cpp
template <typename T>
void falcon::Block::Mux<T>::Run(const Inputs& in, const Outputs& out)
{
	out.Value = in.Select ? in.Value2 : in.Value1;
}
```

A sender packs a command from the hash of its name and a value of its type:

```cpp
Control::command_frame_t command;
Control::PackCommand(command, falcon::pad1::NODE_ID, 0x18d423171cfad3adu, true, now);
udp.Write(reinterpret_cast<const uint8_t*>(&command), sizeof(command));
```

The generator lists each node's commands beside its code, in `node_commands.txt`: the commands service with its address, then each command with its type, and an enum's members after it:

```
// build/gen/falcon/pad1/node_commands.txt
cmd_pad 239.255.49.1:27401
cmd.start                    bool
CycleTime_override           bool
CycleTime_operator           i64
```

`tools/command.py` sends the same frame from a shell. It reads the service and each command's type from that listing and the node's id from `node_ids.txt` beside the nodes' folders, and checks every command of a call before it sends the first, so a call with a mistake in it sends nothing:

```
$ python3 tools/command.py -n falcon pad1 cmd.start=true
pad1: cmd.start = True (bool) -> 239.255.49.1:27401
$ python3 tools/command.py -n falcon m5 cmd.run_operator=false cmd.run_override=true
m5: cmd.run_operator = False (bool) -> 239.255.49.4:27404
m5: cmd.run_override = True (bool) -> 239.255.49.4:27404
```

The second line shuts engine 5 down whatever the flight computer asks of it. In a test flight, overriding stage 2's flight termination system's `nav.rate` to 60 raised its `tumbling` alarm and destroyed the stage.
