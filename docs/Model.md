# The model

A model is a `configs` directory of text files, its subfolders' included, read in path order. A line holds one
statement, a `#` starts a comment, and indentation is only for the reader. A block starts with `node`, `calc`,
`telemetry`, `share`, `commands` or `machine` and runs until the next one; a file starts outside any block.

By convention:
- **A subfolder per node type** holds that node's files: its `.node`, `.cmd`, machines and calcs, and the telemetry
  and shares it sends.
- **The configs root** holds what no one node owns: the services, and any calc, telemetry or share several node
  types list.

```
demo/configs/
  services.svc
  fc/        fc.node  fc.cmd  fc.sm  Vehicle.calc  Nav.calc  Guide.calc  Control.calc  *Detect.calc
             FcTelemetry.telem  GimbalCommand.share  FcStatus.share
  motor/     motors.node.gen  motors.sm.gen  Actuator.calc  MotorTelemetry.telem  MotorStatus.share
  pyro/      pyro.node  pyro.cmd  pyro.sm  Latch.calc  PyroTelemetry.telem  PyroStatus.share
  ground/    ground.node  Print.calc
```

Two nodes of one type, such as the demo's two motor controllers, share a folder: a loop in a `.gen` writes a node
for each, and both list the same calcs, telemetry and shares.

| File | Holds |
|---|---|
| `<node>.node` | a node's enums, and the calcs it runs and the telemetry and shares it sends, by name |
| `<Name>.calc` | one calc |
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

## Nodes and calcs

```
# fc.node
node fc 100Hz

enum Mode { Idle Run Halt }

calc Vehicle
calc Nav
calc Guide

# Nav.calc
calc Nav

input  f32     Baro.Altitude
input  f32[2]  Imu.Gyro
output f32     Nav.Altitude
output f32[2]  Nav.Angle
output fc.Mode Nav.Mode = Idle
state  f32     Last

# Actuator.calc, which motor1 lists as calc Actuator Gimbal=0 Start=2.0
calc Actuator

param  u32     Gimbal
param  f32     Start
input  f32[2]  fc.Gnc.Gimbal
prev   bool    Detect.Stall
output f32     Axis.Position = Start
```

- **A node** has a name of at most seven characters, which every frame's header carries, and a rate whose
  period is a whole number of nanoseconds. Its file lists its enums, then the calcs it runs, in the order it runs
  them. It declares no fields: its fields are its calcs' outputs.
- **A calc** is defined once, in a `.calc` file of its own, and each node listing it runs its own copy, with its
  own fields and its own state. Its lines:
  - `output` declares a field of each node running the calc, which only that calc writes. Two calcs writing
    one field, or a calc writing one a command or machine also declares, is an error naming both.
  - `input` reads a field the node holds by its exact name and type: another calc's output, a peer's copy, a
    receipt, a command or a machine's field. A rename that misses a reader, or a type that changes under one,
    fails at the reader's line.
  - `prev` reads a field whose writer runs later in the cycle, a later calc or an `after` machine, so it holds
    last cycle's value. An `input` on such a field is an error, and so is a `prev` on one written earlier. The
    code is the same either way: as with Orion's `#prev`, it is a checked claim about the order.
  - `state` is what the calc keeps between cycles, apart on each node.
  - `param` is a value each listing sets, as `calc Actuator Gimbal=0`, or leaves at its default. An output may
    start at a param, as `Axis.Position = Start` does.
- **Each cycle** a node runs its calcs in its file's order, a calc a machine's phase names only while that phase
  is current ([Machines](#machines)).
- **A field** is a type, a dotted name and an optional default. The dots become nested structs:
  `state.Baro.Altitude`.
- **Types** are `bool`, `u8` to `u64`, `i8` to `i64`, `f32` and `f64`, an enum, or any of them with extents,
  `f32[3]` or `f32[3,3]`. A calc, which no one node owns, names an enum by its node, `<node>.<Enum>`, a machine's
  `<Machine>_State` among them; a machine's output may name its own node's by name alone.
- **A default** is `true` or `false`, a number (hex as `0xff`), an enum member, or for an array a braced list
  with one value per element, row by row. One value fills every element; no default is zero, false or the
  first member.
- **Names** are C++ identifiers that are not keywords and do not end in `_t`. A field's first part may not be
  `Rx`, a node's name or one of the node's machines, which name the fields generated code adds. A calc may not be
  called `Inputs`, `Outputs`, `State`, `Params` or `Run`, which its header declares, and no node may be called
  `calc`.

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

phase Pad:
phase Coast: ApogeeDetect
```

See [StateMachines.md](StateMachines.md). A phase lists calcs of the node, each of which then runs only while a
state in that phase is current; any other name is a flag, `in.Flight.Enabled.<name>`, that a calc reads. A flag
nothing reads is an error, since it is most likely a calc's name misspelled. `machine <Name> <node> after` runs
the machine after the node's calcs rather than before them.

## Generating the text

A file named `<name>.<ext>.gen` is any program, given a `#!` line and made executable. ctrlgen runs it from its own
folder and reads what it prints as `<name>.<ext>`. The expanded file lands at the same place under
`build/gen/<namespace>/configs/`, where errors point and where it can be read:

```sh
#!/bin/sh
# Writes motors.node: two motor controllers, alike but for the gimbal each drives and where it starts.
for unit in 1:0:2.0 2:1:-1.5; do
	rest=${unit#*:}
	cat <<NODE
node motor${unit%%:*} 100Hz
telemetry MotorTelemetry
share MotorStatus
calc Actuator Gimbal=${rest%%:*} Start=${rest#*:}
NODE
done
```
