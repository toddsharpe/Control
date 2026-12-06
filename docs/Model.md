# The model

A model is a `configs` directory of text files and, beside it, a `calcs` directory of the calcs its nodes
instance, their subfolders' included, each read in path order. A line holds one statement, a `#` starts a comment,
and indentation is only for the reader. A block starts with `vehicle`, `node`, `struct`, `calc`, `telemetry`,
`share`, `commands` or `machine` and runs until the next one; a file starts outside any block.

By convention:
- **A subfolder per node** holds that node's files: its `.node`, its commands and machines, and the telemetry it
  sends.
- **`share/`** holds every share, each named for its route, `<Sender>_to_<Receiver>`, with the nodes' names as
  their files write them: `Fc_to_Pyro.share` defines `share Fc_to_Pyro -> Pyro`.
- **The configs root** holds what no one node owns: the services, the vehicle's manifest, the model's constants,
  enums, typedefs and structs, and any telemetry several nodes list.
- **The calcs directory** holds every calc, a recipe no node owns, which any node may instance.

```
demo/configs/
  services.svc  Rocket.manifest  Rocket.const  units.type  Axes.struct  BoardInputs.struct  BoardOutputs.struct
  fc/        Fc.node  FcCommands.cmd  Flight.sm  FcTelemetry.telem  FcRadio.telem  FcLog.telem
  motor/     Motor.node  Drive.sm  MotorTelemetry.telem
  pyro/      Pyro.node  PyroCommands.cmd  Seq.sm  PyroTelemetry.telem
  ground/    Ground.node
  share/     Fc_to_Motor.share  Fc_to_Pyro.share  Motor_to_Fc.share  Pyro_to_Fc.share
demo/calcs/
  Vehicle.calc  Nav.calc  Guide.calc  Pid.calc  *Detect.calc  Actuator.calc  BoardRead.calc  Latch.calc  BoardWrite.calc  Print.calc
```

A `.node` file defines a node, and the vehicle's manifest lists the physical nodes, two of `Motor` for the demo's
two motor controllers ([Nodes and the vehicle](#nodes-and-the-vehicle)).

| File | Holds |
|---|---|
| `<Vehicle>.manifest` | the vehicle and its physical nodes, by node ([Nodes and the vehicle](#nodes-and-the-vehicle)) |
| `<Node>.node` | a node: its enums, calc instances, and the telemetry and shares it sends |
| `*.const` | constants, any number ([Constants and expressions](#constants-and-expressions)) |
| `<Name>.enum` | one enum of the model's ([Enums](#enums)) |
| `*.type` | typedefs, any number ([Structs and typedefs](#structs-and-typedefs)) |
| `<Name>.struct` | one struct of the model's ([Structs and typedefs](#structs-and-typedefs)) |
| `calcs/<Name>.calc` | one calc; a `.calc` in the configs, or anything else in the calcs, is an error |
| `<Name>.telem` | one telemetry |
| `<Sender>_to_<Receiver>.share` | one share, named for its route |
| `<Name>.cmd` | one commands block, which each node listing it takes |
| `<Name>.sm` | one state machine, which each node listing it runs |
| `*.svc` | the services |

Any other extension is an error.

## Services

```
service Links      239.255.47.1:47200
service Telemetry  239.255.47.2:47201
service Commands   239.255.47.3:47202
service Radio      239.255.47.4:47203 max 223 sink
service Log        239.255.47.5:47204 sink
```

A service is where frames go: a name, then an IPv4 address and port.
- **A multicast group** (224.0.0.0 to 239.255.255.255) can have any number of nodes listening, and several can
  send to it.
- **A unicast address** can have one node listening, which binds it.
- **Ports:** each service has a port of its own, since a socket bound to a port hears every group joined on it.
- **`max <bytes>`** limits every frame on the service, its header included, as a radio's packet does: a
  telemetry, share or console frame past it is an error. Every frame also fits the MTU.
- **`sink`** marks a service no node of the model hears, such as a flash log or a radio whose receiver is outside
  the model. A telemetry or console on a sink goes to no node, and needs no ground; a share, which names its
  receivers, cannot go on one.

Every share and every commands block names the service it goes on, and a telemetry or console goes on the service
named `Telemetry` unless it names another. Each node listens on every service that carries a frame for it: the
services of the messages it receives, of the consoles it shows, and of its commands. A frame on a shared
service meant for another node, its own echo among them, is ignored and not counted.

## Calcs and nodes

A calc is a recipe: its ports by names of its own, and the code its `Run` gives them. A node instances it, wiring
each port to one of its fields, as often as it likes; the demo's flight computer runs one PID as two loops.

```
# calcs/Pid.calc
calc Pid

param  f32   Kp
param  f32   Ki = 0
param  f32   Kd
param  f32   Limit

input  bool  Active
input  f32   Setpoint
input  f32   Measurement
input  f32   Rate
output f32   Command
state  f32   Integral

# configs/fc/Fc.node
node Fc 100Hz

enum Mode { Idle Run Halt }

calc Nav
calc Guide

calc Pid PitchPid
	Kp = PidKp
	Kd = PidKd
	Limit = GimbalLimit
	Active = Flight.Enabled.Guide
	Setpoint = Gnc.Target.Pitch
	Measurement = Nav.Angle.Pitch
	Rate = Nav.Rate.Pitch
	Command = Gnc.Gimbal.Pitch

calc Pid YawPid
	...
	Command = Gnc.Gimbal.Yaw
```

- **A calc** is defined once, in a `.calc` file of its own in the calcs directory. Its lines:
  - `output` is a field it writes, which only it writes. Two instances wired to one field, or one wired to a
    field a command or machine also declares, is an error naming both.
  - `input` is a field it reads: another instance's output, a peer's copy, a receipt, a command or a machine's
    field, of the type the line says.
  - `prev` is an input whose writer runs later in the cycle, a later instance or an `after` machine, so it holds
    last cycle's value. An `input` on such a field is an error, and so is a `prev` on one written earlier. The
    code is the same either way: as with Orion's `#prev`, it is a checked claim about the order.
  - `state` is what it keeps between cycles, apart for each instance.
  - `param` is a value each instance sets or leaves at its default. An output may start at a param, as the
    demo's `Actuator` does with `output f32 Position = Start`.
  - `init`, a line alone, gives the calc an `Init`, which each instance runs once before its node's first cycle,
    in the node's order, as the demo's `BoardWrite` drives its board safe.
- **Its code** is C++ the calc's sources define: `Run`, and `Init` with `init`, each taking only the parts the calc
  has. A calc with params takes them as its functions' template argument, an instance's own values constant where
  it compiles, so `if constexpr (param.Ki != 0.0f)` leaves out what an instance never does:

  ```cpp
  template <Demo::Calc::Pid::Params param>
  void Demo::Calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
  {
  	...
  }

  #include "demo/calc/instances/Pid.h"
  ```

  ctrlgen writes `calc/instances/<Calc>.h`, which instances `Init` and `Run` for each set of params the model's
  instances give, once however many share it; the sources include it after defining them. A test may instance
  them for values of its own the same way.
- **An instance**, `calc <Calc> [<Name>]` in a node's file, is followed by its lines, `<local> = <global>`:
  - **A port** is wired to the node's field by name. An input may read one element of an array field, as
    `Imu.Gyro[0]`, or one member of a struct field, as `Nav.Angle.Pitch`. An output writes a whole field, so it
    takes no index or member. A port left out is wired to the field of its own name, which suits a calc written
    for one node, such as `Nav`.
  - **A param** is given a value of its type ([Constants and expressions](#constants-and-expressions)).
  - **The name** is the calc's when left out, and must be given to instance a calc twice. Each instance gets a
    generated function, `RunPitchPid`, which binds its wiring and calls the calc's `Run` with its params, and with
    `init` an `InitPitchPid`, and keeps its own state.
  - **A wire is checked:** each field must exist on the node with the port's type, so a rename or retype that
    misses a wire fails at the wire's line, or at the port's line when it is wired by name.
- **A node** has a rate whose period is a whole number of nanoseconds, and its physical nodes have names of at most
  seven characters, which every frame's header carries. Its file lists its enums, then its calc instances, in the
  order it runs them. It declares no fields: its fields are its instances' outputs.
- **Each cycle** a node runs its instances in its file's order, one a machine's phase names only while that
  phase is current ([Machines](#machines)).
- **A field** is a type, a dotted name and an optional default. The dots become nested structs:
  `state.Baro.Altitude`.
- **Types** are `bool`, `u8` to `u64`, `i8` to `i64`, `f32` and `f64`, an enum ([Enums](#enums)), a typedef or
  struct of the model's ([Structs and typedefs](#structs-and-typedefs)), or any of them with extents, `f32[3]` or
  `f32[Rows, 3]`. An output's field takes its port's type.
- **A default** is a value of the field's type: `true` or `false`, an expression, an enum member, or a braced
  list. An array's list has one value per element, row by row, or a list per row. A struct's list has one
  value per member. One value fills every element of an array; no default is zero, false, the first member or
  each struct member's own default.
- **Names** are C++ identifiers that are not keywords and do not end in `_t`. A field's first part may not be
  `Rx`, a node's name or one of the node's machines, which name the fields generated code adds. A calc may not be
  called `Inputs`, `Outputs`, `State`, `Params`, `Init` or `Run`, which its header declares, no node may be called
  `calc`, and a node's instances have names of their own.

## Constants and expressions

```
# configs/Rocket.const
const TelemetryPeriod = 100ms
const PidKp = 1.0
const G = 9.81

# calcs/Vehicle.calc
output f32[3]  Imu.Accel = { 0, 0, G }
```

A constant names an exact value once, so every config that uses it says so. `.const` files hold any number of
them, and any expression names any constant, in any order.
- **An expression** is a number, a name or `true`/`false`, joined by `+`, `-`, `*`, `/` and `%`, with
  parentheses. One goes wherever a value does: a default, a param, an array's extent, a trigger's threshold, an
  event's tick and value, and a message's period.
- **Arithmetic is exact.** Integers never overflow, and `/` gives an integer only when it divides evenly, so
  `10 / 4` is 2.5 and refused by an integer field rather than truncated to 2. `%` takes whole numbers.
- **A constant has no type of its own.** It takes the type of wherever it is used, and is checked there:
  `const Big = 300` fits a `u16` and is refused by a `u8`, at the line that uses it. A name no constant has may
  still be an enum's member, as `const Start = High`; any other is refused, with the closest constant suggested.
- **A time** is a number with a unit: `ns`, `us`, `ms` or `s`, as `20ms` or `1.5s`. Times add and subtract,
  scale by numbers and divide to a number, and must come to whole nanoseconds. Only a message's period and an
  event's tick take one; anywhere else a time is refused, and so is a number where a period wants a time.
- **Checks:** a constant is declared once, defines no loop through others, and never takes the name of an enum's
  member, since a value naming it could then mean either. Each constant's own errors are reported at its line,
  even when nothing uses it.

## Enums

```
# configs/Band.enum
enum Band { Low Mid High }

# fc.node
enum Mode { Idle Run Halt }
```

An enum is a type like any other: a field, a calc's port or param, a machine's output or a command can be one, and
each frame names it in its schema.
- **The model's own**, in a `.enum` file of its own at the configs root, is named alone anywhere: `Band`. A node's
  enum may not take its name, since it would hide it.
- **A node's**, its machines' among them, is named alone in its node's machines and as `<Node>.<Enum>` elsewhere,
  a calc, telemetry, share or commands block among them: `Fc.Mode`. Every physical node of the node shares it
  ([Nodes and the vehicle](#nodes-and-the-vehicle)).
- **A machine's** states, commands and phases are its node's enums `<Machine>_State`,
  `<Machine>_Command` and `<Machine>_Phase`.
- **On the wire** an enum travels as its u32 ordinal, in a frame or a command, and the schema spells its members,
  as Nighthawk's does, so a decoder names every value. A command's ordinal that no member has is refused.
- **In a trigger** an enum, like a bool, compares only by `==` or `!=`: its members have no order.
- **In C++** it is an `enum class` of `uint32_t` in its owner's namespace, with its members' names and a `Name()`.

## Structs and typedefs

```
# configs/Axes.struct
struct Axes
	f32 Pitch
	f32 Yaw

# configs/units.type
type Meters = f32

# calcs/Nav.calc
input  Meters  Baro.Altitude
output Meters  Nav.Altitude
output Axes    Nav.Angle
```

A struct is a type of the model's: its members, one per line, each a type, a name and an optional default.
- **Defined once,** in a `.struct` file of its own, and named alone anywhere. A member is a primitive, or an
  enum, typedef or struct of the model's, perhaps with extents. No struct holds itself, through any number of
  others.
- **A whole field:** a struct is a field's type, a port's, a param's or a machine output's, and a calc writes it
  whole. An input or a trigger may read one member, `Nav.Angle.Pitch`. A command is never a struct, since its
  frame carries one value.
- **On the wire** its members run end to end in order, with no padding, so `Axes` is 8 bytes. A frame's schema
  declares it as `s:[f32:Pitch,f32:Yaw]:Axes` before its fields, and decode.py shows each member.
- **In C++** it is a struct in the model's namespace, each member at its default, with a generated `Each` that
  hands every member to a function in the order a frame packs them. `Control::Put`, `Get`, `Same` and `Print`
  walk a struct through it, and a field table gives each member a row of its own, `fc1.Nav.Angle.Pitch`.

A typedef, `type <Name> = <type>`, is another name for one primitive, enum or struct of the model's.
- **Declared once,** in a `.type` file, which holds any number. It names one value; the field it types gives any
  extents.
- **A port reads it by name:** a `Meters` input reads a `Meters` field, never a bare `f32`, so a wire between
  quantities of different kinds fails at the wire. Its value is its target's, and a `Meters` command travels as
  an `f32`.
- **On the wire** it travels as its target, and the schema declares it, as `t:f32:Meters`. In C++ it is a
  `using` in the model's namespace.

## Nodes and the vehicle

```
# configs/motor/Motor.node
node Motor 100Hz

telemetry MotorTelemetry
share Motor_to_Fc

calc Actuator
	Home = Drive.Enabled.home
	Position = Axis.Position

# configs/motor/Drive.sm
machine Drive
...

# configs/Rocket.manifest
vehicle Rocket

node Fc
node Pyro
node Motor
	Actuator.Start = 2.0
	Actuator.Command = fc1.Gnc.Gimbal.Pitch
node Motor
	Actuator.Start = -1.5
	Actuator.Command = fc1.Gnc.Gimbal.Yaw
node Ground
```

A node is a definition, never an instance: its file says what a node of it is, and the vehicle's manifest says how
many of it the vehicle has.
- **A node,** `node <Name> <rate>Hz` in a `.node` file, points at every config the node has: the commands it takes
  (`commands FcCommands`), the machines it runs (`machine Flight`), the telemetry and shares it sends, and its
  calc instances, with its enums. Each physical node of it gets all of them, and a share to the node, `-> Motor`,
  goes to each but the sender.
- **The manifest,** a `.manifest` file of its own and one per model, names the vehicle and lists its physical nodes,
  each `node <Name> [<count>]`. The lines under one, `<Instance>.<local> = ...`, replace the node file's line for
  that port or param of that calc instance, or add one; any calcs, telemetry or shares listed after them are that
  line's own.
- **A physical node's name** is its node's, lowercased, and its place among that node's in the manifest's order:
  `fc1`, `pyro1`, `motor1`, `motor2`, `ground1`. The rest of the model names it so, as `fc1.Gnc.Gimbal.Pitch`, and
  every frame's header carries it.
- **Shared enums:** a node's enums, its machines' among them, are declared once, in the node's own namespace, so
  `Motor.Drive_State` is every motor's state. A calc reads any motor's with one input type, and frames carry the
  enum as `Motor.Drive_State`. In a machine a physical node's name finds them too, as `motor1.Drive_State`, but a
  calc, telemetry, share or commands block stands alone, so it names them by their node.
- **Names:** a node's name is a namespace of its own, and so is each physical node's.
- **Checks:** each physical node is checked as if written out in full. An error on a line of its node's file is
  reported at that line, once for all its physical nodes unless it names the one it is about. A node in no
  manifest is an error.
- **An exe per physical node:** ctrlgen writes each a `<namespace>/<node>/Program.h` naming it as the program's
  node, and `tools/manifest.py` writes each a UBuild recipe, `exes/Linux/<Vehicle>/<node>_exe.json`, naming that
  header, and lists them in the vehicle's project in `Env_build.json`. `./build.sh` runs both before UBuild, so a
  build builds an exe per physical node the manifest lists, each knowing which it is when it compiles.

## Telemetry and shares

```
# FcTelemetry.telem
telemetry FcTelemetry 100ms
	Fc.Flight_State Flight.CurrentState
	Meters          Baro.Altitude
	Pyro.Seq_State  pyro1.Seq.CurrentState
	u32             Rx.pyro1.Pyro_to_Fc.Count

# share/Fc_to_Pyro.share
share Fc_to_Pyro -> Pyro 20ms on Links
	Fc.Flight_State Flight.CurrentState
	Meters          Baro.Altitude

# FcRadio.telem
telemetry FcRadio TelemetryPeriod at TelemetryPeriod / 2 on Radio when Flight.Radio.Enabled
	Fc.Flight_State Flight.CurrentState
	f32             Nav.Angle.Pitch
	f32             Nav.Angle.Yaw
```

Each telemetry and each share is defined once, in a `.telem` or `.share` file of its own:
`telemetry <Name> <period> [at <offset>] [on <Service>] [when <gate>]`, or for a share
`share <Name> -> <receivers> <period> [at <offset>] on <Service> [when <gate>]`.
- **A telemetry** goes to every physical node of the node called `Ground`, on the service called `Telemetry` unless
  it names another; the model must have both. On a sink it goes to no node.
- **A share** goes to the physical nodes after `->`, on the service its `on <Service>` names. A node's name there,
  `-> Motor`, stands for every physical node of it but the sender.
- **The period** is a time, `20ms` or `TelemetryPeriod`, and must be a whole number of the sending node's cycles.
- **The offset**, `at 50ms`, is how far into each period it goes, so frames sharing a period can take turns: a time
  less than the period, a whole number of the sender's cycles. It is 0 when left out.
- **The gate**, `when Flight.Radio.Enabled`, is a bool field of the sender, a member of one or a copy of a peer's:
  the frame goes only on cycles it is true, as a radio goes once armed or a log once recording.
- **Each field is written out**, by its type and full name, once: no wildcards, so the file says exactly what
  travels. Frame order is line order. A field may be one member of a struct field, `Nav.Angle.Pitch`, and its
  receivers keep a copy of that member alone; a frame cannot carry both a field and a member of it.
- **The file stands alone.** It names types as a calc does, the model's alone and a node's enum by its node,
  `Fc.Flight_State`, so its frame's schema, hash and size come from the file and the declarations it names,
  whichever node sends it. `ctrlgen --telem` and `--share` render it alone ([Generator.md](Generator.md#one-file-alone)),
  to `message/FcTelemetry.h`, with a `Payload` struct of its fields that `Control::Put` and `Get` pack and read.
- **No two of a sender's frames may carry the same fields**, since a frame names only its sender and its schema's
  hash.

A physical node sends what its node's file lists, so `Fc.node` holds every telemetry and share fc1 has:

```
node Fc 100Hz

telemetry FcTelemetry
share Fc_to_Pyro
```

- **Every definition is listed by some node.** One listed by several, such as a health telemetry, is each one's
  own message, the frame its file defines, sent from that node's fields.
- **Each node listing it is checked against it:** the node must hold every field the file names, with the type the
  file gives, a typedef's name included, so a rename or retype on the node fails at the file's line.
- **The message takes the definition's name** under its sender: `fc1.Fc_to_Pyro`.
- **A receiver keeps a copy** of each field under the sender's name, `in.fc1.Baro.Altitude`, with the sender's
  type and default. It also gets a receipt per message:
  - `in.Rx.fc1.Fc_to_Pyro.Count`
  - `.Time`, when it came
  - `.Stamp`, when it was sent

  `in.Rx.Rejected` counts frames nothing in the model sent.
- **A received field can be sent on**: `pyro1.Seq.CurrentState` above forwards what pyro1 told fc1, and the ground
  gets it as `fc1.pyro1.Seq.CurrentState`.

## Consoles

```
# Pyro.node
node Pyro 50Hz
console
```

A node whose file lists `console` sends what its console is written, a machine's trace or a calc's
`Control::PrintText`, to the ground as Nighthawk's console frame, as a board with no terminal sends its printf
([Frames.md](Frames.md#the-console-frame)).
- **It goes** on the `Telemetry` service unless `console on <Service>` names another, to every physical node of
  `Ground`, which shows each line after the sender's name, `pyro1: igniter fired`; on a sink it goes to no node.
- **Each cycle** the node's text since the last cycle goes as one 1423-byte frame, and a cycle with none sends none.
- **The platform decides** what its console keeps: Linux's writes to the terminal, and keeps a copy for frames only
  in a node's own exe, which `NodeMain` asks for when the node lists a console. A whole flight in one process keeps
  none, so its transcript is the terminal's alone.

## Commands

```
# FcCommands.cmd
commands FcCommands on Commands
bool Cmd.Arm
f32  Cmd.Delay = 2

# Fc.node
node Fc 100Hz
commands FcCommands
```

Each command is a channel the ground sets by name: one primitive or one enum, or a typedef of one, no array or
struct, held in `in.Cmd.Arm`
until the next. A commands block stands alone, as a telemetry does, so it names a node's enum by its node, and
`ctrlgen --cmd` renders its tags alone, to `command/FcCommands.h`. An enum command travels as its ordinal, and `tools/command.py` takes a member's name for it. A
commands block is defined once, in a `.cmd` file of its own, on the service the ground sends them to, and a node
lists the one block it takes. Each of its physical nodes gets
`in.Rx.Commands.Valid` and `.Invalid`, and a tag per command that `Control::SendCommand` packs a frame from.

## Machines

```
# Flight.sm
machine Flight

output bool Recovery.Beacon

trigger arm    -> ARM     when Cmd.Arm == true and pyro.Seq.CurrentState == Armed
trigger apogee -> APOGEE  when Detect.Apogee == true

state Pad phase Pad
	ARM -> Armed

state Landed
	SAFE -> Safed
	at 0 Recovery.Beacon = true
	at 3s timeout SAFE

phase Pad:
phase Coast: ApogeeDetect
```

See [StateMachines.md](StateMachines.md). A machine is defined once, in a `.sm` file of its own, and a node lists
each machine it runs, `machine Flight` in `Fc.node`, so every physical node of it runs one.
A phase lists calc instances of the node, each of which then runs only
while a state in that phase is current; any other name is a flag, `in.Flight.Enabled.<name>`, that a calc reads. A
flag nothing reads is an error, since it is most likely an instance's name misspelled. `machine <Name> after` runs
the machine after the node's calcs rather than before them.

## Generating the text

A manifest and constants cover what most models would loop for. For anything else, a file named `<name>.<ext>.gen` is any
program, given a `#!` line and made executable. ctrlgen runs it from its own folder and reads what it prints as
`<name>.<ext>`. The expanded file lands at the same place under `build/gen/<namespace, lowercased>/configs/`, or `calcs/` for a
`.calc.gen`, where errors point and where it can be read:

```sh
#!/bin/sh
# Writes channels.calc: a calc with a fired output per pyro channel.
echo "calc Channels"
for n in 0 1 2 3; do
	echo "output bool Ch$n.Fired"
done
```
