# The model

A model is a `configs` directory of text files, its subfolders' included, read in path order. A line holds one
statement, a `#` starts a comment, and indentation is only for the reader. A block starts with `node`,
`telemetry`, `share`, `commands` or `machine` and runs until the next one; a file starts outside any block.

By convention:
- **A subfolder per node type** holds that node's files: its `.node`, `.cmd` and machines, and the telemetry and
  shares it sends.
- **The configs root** holds what no one node owns: the services, and any telemetry or share several nodes list.

```
demo/configs/
  services.svc
  fc/        fc.node  fc.cmd  fc.sm  FcTelemetry.telem  GimbalCommand.share  FcStatus.share
  motor/     motors.node.gen  motors.sm.gen  MotorTelemetry.telem  MotorStatus.share
  pyro/      pyro.node  pyro.cmd  pyro.sm  PyroTelemetry.telem  PyroStatus.share
  ground/    ground.node
```

Two nodes of one type, such as the demo's two motor controllers, share a folder: a loop in a `.gen` writes a node
for each, and both list the same telemetry and shares.

| File | Holds |
|---|---|
| `<node>.node` | a node's fields, and the telemetry and shares it sends, by name |
| `<Name>.telem` | one telemetry |
| `<Name>.share` | one share |
| `<node>.cmd` | a node's commands |
| `*.sm` | state machines |
| `*.svc` | the services |

Any other extension is an error.

## Services

```
service Links      239.255.47.1:47200
service Telemetry  239.255.47.2:47201
service Commands   239.255.47.3:47202
```

A service is where frames go: a name, then an IPv4 address and port.
- **A multicast group** (224.0.0.0 to 239.255.255.255) can have any number of nodes listening, and several can
  send to it.
- **A unicast address** can have one node listening, which binds it.
- **Ports:** each service has a port of its own, since a socket bound to a port hears every group joined on it.

Every share and every commands block names the service it goes on, and all telemetry goes on the service named
`Telemetry`. Each node listens on every service that carries a frame for it: the services of the messages it
receives, and of its commands. A frame on a shared
service meant for another node, its own echo among them, is ignored and not counted.

## Nodes and fields

```
node fc 100Hz

enum Mode { Idle Run Halt }

f32       Baro.Altitude
f32[3]    Imu.Accel = { 0, 0, 9.81 }
Mode      Flight.Mode = Idle
pyro.Seq_State  Shown.Seq
```

- **A node** has a name of at most seven characters, which every frame's header carries, and a rate whose
  period is a whole number of nanoseconds.
- **A field** is a type, a dotted name and an optional default. The dots become nested structs:
  `state.Baro.Altitude`.
- **Types** are `bool`, `u8` to `u64`, `i8` to `i64`, `f32` and `f64`, an enum the node declares, or another
  node's as `<node>.<Enum>`, a machine's `<Machine>_State` among them. Any of them takes extents, `f32[3]`
  or `f32[3,3]`.
- **A default** is `true` or `false`, a number (hex as `0xff`), an enum member, or for an array a braced list
  with one value per element, row by row. One value fills every element; no default is zero, false or the
  first member.
- **Names** are C++ identifiers that are not keywords and do not end in `_t`. A field's first part may not be
  `Rx`, a node's name or one of the node's machines, which name the fields generated code adds.

## Telemetry and shares

```
# FcTelemetry.telem
telemetry FcTelemetry 100_000_000ns
	Flight.CurrentState
	Baro.Altitude
	pyro.Seq.CurrentState
	Rx.pyro.PyroStatus.Count

# FcStatus.share
share FcStatus -> pyro, ground 20_000_000ns on Links
	Flight.CurrentState
	Baro.Altitude
```

Each telemetry and each share is defined once, in a `.telem` or `.share` file of its own.
- **A telemetry** goes to the node called `ground`, on the service called `Telemetry`; the model must have both.
- **A share** goes to the nodes after `->`, on the service its `on <Service>` names.
- **The period** is in nanoseconds and must be a whole number of the sending node's cycles. An underscore may
  separate digits.
- **Each field is written out**, by its full name, once: no wildcards, so the file says exactly what travels.
  Frame order is line order.
- **No two of a sender's frames may carry the same fields**, since a frame names only its sender and its schema's
  hash.

A node sends what its node file lists, so `fc.node` holds every telemetry and share fc has:

```
node fc 100Hz

telemetry FcTelemetry
share FcStatus
```

- **Every definition is listed by some node.** One listed by several, such as a health telemetry, is each one's
  own message, made from that node's fields.
- **The message takes the definition's name** under its sender: `fc.FcStatus`.
- **A receiver keeps a copy** of each field under the sender's name, `in.fc.Baro.Altitude`, with the sender's
  type and default. It also gets a receipt per message:
  - `in.Rx.fc.FcStatus.Count`
  - `.Time`, when it came
  - `.Stamp`, when it was sent

  `in.Rx.Rejected` counts frames nothing in the model sent.
- **A received field can be sent on**: `pyro.Seq.CurrentState` above forwards what pyro told fc, and the ground
  gets it as `fc.pyro.Seq.CurrentState`.

## Commands

```
commands fc on Commands
bool Cmd.Arm
f32  Cmd.Delay = 2
```

Each command is a channel the ground sets by name: one primitive, no enum and no array, held in `in.Cmd.Arm`
until the next. A node takes one commands block, on the service the ground sends them to. It gets
`in.Rx.Commands.Valid` and `.Invalid`, and a tag per command that `control::SendCommand` packs a frame from.

## Machines

```
machine Flight fc

output bool Recovery.Beacon

trigger arm    -> ARM     when Cmd.Arm == true and pyro.Seq.CurrentState == Armed
trigger apogee -> APOGEE  when Detect.Apogee == true

state Pad phase Pad
	ARM -> Armed

state Landed
	SAFE -> Safed
	at 0 Recovery.Beacon = true
	at 300 timeout SAFE

phase Pad: pad
```

See [StateMachines.md](StateMachines.md). `machine <Name> <node> after` runs the machine after the node's Step
rather than before it.

## Generating the text

A file named `<name>.<ext>.gen` is any program, given a `#!` line and made executable. ctrlgen runs it from its own
folder and reads what it prints as `<name>.<ext>`. The expanded file lands at the same place under
`build/gen/<namespace>/configs/`, where errors point and where it can be read:

```sh
#!/bin/sh
# Writes motors.node: two motor controllers, alike but for where each starts.
for unit in 1:2.0 2:-1.5; do
	cat <<NODE
node motor${unit%%:*} 100Hz
telemetry MotorTelemetry
share MotorStatus
f32   Axis.Position = ${unit#*:}
NODE
done
```
