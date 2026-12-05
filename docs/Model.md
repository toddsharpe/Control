# The model

A model is a directory of text files, read in name order. A line holds one statement, a `#` starts a comment,
and indentation is only for the reader. A block starts with `node`, `message`, `telemetry`, `commands` or
`machine` and runs until the next one; a file starts outside any block. By convention a node's fields go in
`<node>.node`, messages in `*.msg`, telemetry in `<node>.telem`, commands in `<node>.cmd` and machines in
`*.sm`, and any other extension is an error.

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

## Messages and telemetry

```
message Status fc -> pyro, ground 50Hz
	Flight.CurrentState
	Baro.*

telemetry fc 10Hz
	*
	pyro.Seq.CurrentState
	Rx.pyro.Status.Count
```

- **A message** goes from a sender to one or more receivers at a rate that divides the sender's. Its name is
  the sender's to give: `fc.Status` and `pyro.Status` are two messages.
- **Telemetry** is a message named `Telemetry` to the node called `ground`, which the model must have.
- **Each line names fields** of the sender:
  - A name, exactly.
  - `*` alone: every field the sender's own code writes.
  - `X.*`: every field under `X.`, those generated code writes included.
  
  Frame order is line order, and a field named twice travels once.
- **A receiver keeps a copy** of each field under the sender's name, `in.fc.Baro.Altitude`, with the sender's
  type and default. It also gets a receipt per message, `in.Rx.fc.Status.Count`, `.Time` (when it came) and
  `.Stamp` (when it was sent), and `in.Rx.Rejected`, which counts frames nothing took.
- **A received field can be sent on**: `pyro.Seq.CurrentState` above forwards what pyro told fc, and the ground
  gets it as `fc.pyro.Seq.CurrentState`.

## Commands

```
commands fc
bool Cmd.Arm
f32  Cmd.Delay = 2
```

Each command is a channel the ground sets by name: one primitive, no enum and no array, held in `in.Cmd.Arm`
until the next. A node takes one commands block. It gets `in.Rx.Commands.Valid` and `.Invalid`, and a tag per
command that `control::SendCommand` packs a frame from.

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

A file named `<name>.<ext>.gen` is any program, given a `#!` line and made executable. ctlgen runs it from the
model directory and reads what it prints as `<name>.<ext>`. The expanded file lands in
`build/gen/<namespace>/model/`, where errors point and where it can be read:

```sh
#!/bin/sh
echo "node pyro 50Hz"
for channel in 0 1 2 3; do
	echo "bool Channel$channel.Continuity = true"
	echo "bool Channel$channel.Fired"
done
```
