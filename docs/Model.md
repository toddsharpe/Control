# The model

A model is a `configs` directory of YAML files. A file is named `<name>_<kind>.yaml`, its kind saying what it
holds, and is one YAML document: a mapping of named properties. A property its kind does not take is an error, and
so is one it needs and lacks. A `#` starts a comment.
- **A scalar** holds an expression, a type or a field's name, as `period: TelemetryPeriod / 2`.
- **A YAML list** is a list value, a struct's members or an array's elements, as `default: [0, 0, G]`.
- **A type with extents** is quoted inside braces, where YAML would read its brackets as a list:
  `{ name: Imu.Accel, type: "f32[3]" }`.
- **An error** names the file and the line of the property or item it is about.

## How ctrlgen finds the files

ctrlgen never looks through a directory. It starts from one file and reads only what that file names, and what
those files name in turn:
- **The vehicle's manifest** is the root of a whole build. It names its nodes, each node's file names the commands,
  machines, telemetry, shares and calcs it has, and each of those names the files it imports.
- **A name fixes where to look.** A file no one node owns is at `<kind>/<name>_<kind>.yaml` under the configs, so
  `share_tx: [Fc_to_Pyro]` is `share/Fc_to_Pyro_share.yaml`. The manifest sits at the top of the configs.
- **A node's folder comes first.** A node's file is at `<Node>/<Node>_node.yaml`, or else `node/<Node>_node.yaml`.
  A name in a node's file, or in a file in that node's folder, is looked for in the node's folder first and in its
  kind's folder after, so Fc's `calcs: [{ calc: Nav }]` is `Fc/Nav_calc.yaml`, or else `calc/Nav_calc.yaml`. A name
  with no file in either is an error where it is named.
- **What is shared stays in its kind's folder:** every share, which two nodes name, and any file several nodes use or
  a shared file imports, such as the services and a telemetry several nodes send. A file one node uses goes in its
  folder, where no other node looks.
- **A file's `name` is its file's**, `name: Fc_to_Pyro` in `Fc_to_Pyro_share.yaml`, since the name is how it is
  found.
- **A file sees what it declares and what it imports.** `imports: [services_svc, Rocket_const, Fc_node]` names the
  services, constants, types, enum, struct and node files whose declarations the file names, each by its name and
  kind, and their imports in turn. Naming a service, constant, typedef, struct or enum another file declares without
  importing it is an error naming the import, and so is naming a node's enum, `Fc.Flight_State`, without importing
  the node. So every file that stands alone renders from its imports alone.
- **A file nothing names is never read**, whatever it holds.

```
demo/configs/
  Rocket_manifest.yaml
  svc/      services_svc.yaml
  const/    Rocket_const.yaml
  type/     units_type.yaml
  struct/   Axes_struct.yaml
  share/    Fc_to_Motor_share.yaml  Fc_to_Pyro_share.yaml  Motor_to_Fc_share.yaml  Pyro_to_Fc_share.yaml
  Fc/       Fc_node.yaml  FcCommands_cmd.yaml  Flight_sm.yaml  FcTelemetry_telem.yaml  FcRadio_telem.yaml  FcLog_telem.yaml
            Vehicle_calc.yaml  Nav_calc.yaml  Guide_calc.yaml  Pid_calc.yaml  *Detect_calc.yaml
  Motor/    Motor_node.yaml  Drive_sm.yaml  MotorTelemetry_telem.yaml  Actuator_calc.yaml
  Pyro/     Pyro_node.yaml  PyroCommands_cmd.yaml  Seq_sm.yaml  PyroTelemetry_telem.yaml
            BoardRead_calc.yaml  Latch_calc.yaml  BoardWrite_calc.yaml  BoardInputs_struct.yaml  BoardOutputs_struct.yaml
  Ground/   Ground_node.yaml  Print_calc.yaml
```

A node file defines a node, and the vehicle's manifest lists the physical nodes, two of `Motor` for the demo's two
motor controllers ([Nodes and the vehicle](#nodes-and-the-vehicle)).

Each kind's folder is `<kind>/`; a file one node uses may sit in `<Node>/` instead, a share never.

| File | Holds | Named by |
|---|---|---|
| `<Vehicle>_manifest.yaml` | the vehicle and its physical nodes, by node ([Nodes and the vehicle](#nodes-and-the-vehicle)) | the command line |
| `<Node>/<Node>_node.yaml` | a node: its enums, calc instances, and the telemetry and shares it sends and receives | the manifest |
| `const/<name>_const.yaml` | constants, any number ([Constants and expressions](#constants-and-expressions)) | imports |
| `enum/<Name>_enum.yaml` | one enum of the model's ([Enums](#enums)) | imports |
| `type/<name>_type.yaml` | typedefs, any number ([Structs and typedefs](#structs-and-typedefs)) | imports |
| `struct/<Name>_struct.yaml` | one struct of the model's ([Structs and typedefs](#structs-and-typedefs)) | imports |
| `calc/<Name>_calc.yaml` | one calc | a node's `calcs` |
| `telem/<Name>_telem.yaml` | one telemetry | a node's `telemetry` |
| `share/<Sender>_to_<Receiver>[_<Label>]_share.yaml` | one share, named for its route | a node's `share_tx` and `share_rx` |
| `cmd/<Name>_cmd.yaml` | one commands block, which each node naming it takes | a node's `commands` |
| `sm/<Name>_sm.yaml` | one state machine, which each node listing it runs | a node's `machines` |
| `svc/<name>_svc.yaml` | the services | imports |

## Services

```yaml
# configs/svc/services_svc.yaml
services:
  - { name: Links, address: 239.255.47.1, port: 47200 }
  - { name: Telemetry, address: 239.255.47.2, port: 47201 }
  - { name: Commands, address: 239.255.47.3, port: 47202 }
  - { name: Radio, address: 239.255.47.4, port: 47203, max: 223, sink: true }
  - { name: Log, address: 239.255.47.5, port: 47204, sink: true }
```

A service is where frames go: a `name`, then an IPv4 `address` and a `port`.
- **A multicast group** (224.0.0.0 to 239.255.255.255) can have any number of nodes listening, and several can
  send to it.
- **A unicast address** can have one node listening, which binds it.
- **Ports:** each service has a port of its own, since a socket bound to a port hears every group joined on it.
- **`max`** limits every frame on the service, in bytes, its header included, as a radio's packet does: a
  telemetry, share or console frame past it is an error. Every frame also fits the MTU.
- **`sink: true`** marks a service no node of the model hears, such as a flash log or a radio whose receiver is
  outside the model. A telemetry or console on a sink goes to no node, and needs no ground; a share, which has a
  receiver, cannot go on one.

Every telemetry, share and commands block names the `service` it goes on, and a console goes on the service named
`Telemetry` unless it names another; each imports the services file declaring it. Each node listens on every service that carries a frame for it: the services
of the messages it receives, of the consoles it shows, and of its commands. A frame on a shared service meant for
another node, its own echo among them, is ignored and not counted.

## Calcs and nodes

A calc is a recipe: its ports by names of its own, and the code its `Run` gives them. A node instances it, wiring
each port to one of its fields, as often as it likes; the demo's flight computer runs one PID as two loops.

```yaml
# configs/Fc/Pid_calc.yaml
name: Pid
params:
  - { name: Kp, type: f32 }
  - { name: Ki, type: f32, default: 0 }
  - { name: Kd, type: f32 }
  - { name: Limit, type: f32 }
inputs:
  - { name: Active, type: bool }
  - { name: Setpoint, type: f32 }
  - { name: Measurement, type: f32 }
  - { name: Rate, type: f32 }
outputs:
  - { name: Command, type: f32 }
state:
  - { name: Integral, type: f32 }

# configs/Fc/Fc_node.yaml
name: Fc
rate: 100Hz
imports: [Rocket_const]
enums:
  - { name: Mode, members: [Idle, Run, Halt] }
calcs:
  - calc: Nav
  - calc: Guide
  - calc: Pid
    name: PitchPid
    bind:
      Kp: PidKp
      Kd: PidKd
      Limit: GimbalLimit
      Active: Flight.Enabled.Guide
      Setpoint: Gnc.Target.Pitch
      Measurement: Nav.Angle.Pitch
      Rate: Nav.Rate.Pitch
      Command: Gnc.Gimbal.Pitch
  - calc: Pid
    name: YawPid
    bind:
      ...
      Command: Gnc.Gimbal.Yaw
```

- **A calc** is defined in a `_calc.yaml` file of its own: its `name` and its ports, each a `name`, a `type` and an
  optional `default`.
  - `outputs` are fields it writes, which only it writes. Two instances wired to one field, or one wired to a
    field a command or machine also declares, is an error naming both.
  - `inputs` are fields it reads: another instance's output, a peer's copy, a receipt, a command or a machine's
    field, of the type the port says. An input takes no default, since the field's writer gives it one.
  - `prev: true` marks an input whose writer runs later in the cycle, a later instance or an `after` machine, so it
    holds last cycle's value. An input on such a field without it is an error, and so is `prev` on one written
    earlier. The code is the same either way: as with Orion's `#prev`, it is a checked claim about the order.
  - `state` is what it keeps between cycles, apart for each instance.
  - `params` are values each instance sets or leaves at their defaults. An output may start at a param, as the
    demo's `Actuator` does with `{ name: Position, type: f32, default: Start }`.
  - `init: true` gives the calc an `Init`, which each instance runs once before its node's first cycle, in the
    node's order, as the demo's `BoardWrite` drives its board safe.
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
- **An instance**, an item of a node's `calcs`, names its `calc`, and may give it a `name` and a `bind` mapping,
  `<local>: <global>`:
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
- **A node** has a `rate` whose period is a whole number of nanoseconds, and its physical nodes have names of at
  most seven characters, which every frame's header carries. Its `calcs` list its instances in the order it runs
  them. It declares no fields: its fields are its instances' outputs.
- **Each cycle** a node runs its instances in its file's order, one a machine's phase names only while that
  phase is current ([Machines](#machines)).
- **A field** is a type, a dotted name and an optional default. The dots become nested structs:
  `state.Baro.Altitude`.
- **Types** are `bool`, `u8` to `u64`, `i8` to `i64`, `f32` and `f64`, an enum ([Enums](#enums)), a typedef or
  struct of the model's ([Structs and typedefs](#structs-and-typedefs)), or any of them with extents, `f32[3]` or
  `f32[Rows, 3]`. An output's field takes its port's type.
- **A default** is a value of the field's type: `true` or `false`, an expression, an enum member, or a list. An
  array's list has one value per element, row by row, or a list per row. A struct's list has one value per
  member. One value fills every element of an array; no default is zero, false, the first member or each struct
  member's own default.
- **Names** are C++ identifiers that are not keywords and do not end in `_t`. A field's first part may not be
  `Rx`, a node's name or one of the node's machines, which name the fields generated code adds. A calc may not be
  called `Inputs`, `Outputs`, `State`, `Params`, `Init` or `Run`, which its header declares, no node may be called
  `calc`, and a node's instances have names of their own.

## Constants and expressions

```yaml
# configs/const/Rocket_const.yaml
constants:
  TelemetryPeriod: 100ms
  PidKp: 1.0
  G: 9.81

# configs/Fc/Vehicle_calc.yaml
imports: [Rocket_const]
outputs:
  - { name: Imu.Accel, type: "f32[3]", default: [0, 0, G] }
```

A constant names an exact value once, so every config that uses it says so. A `_const.yaml` file's `constants`
mapping holds any number of them, and an expression names any constant its file imports, in any order.
- **An expression** is a number, a name or `true`/`false`, joined by `+`, `-`, `*`, `/` and `%`, with
  parentheses. One goes wherever a value does: a default, a param, an array's extent, a trigger's threshold, a
  sequence's time and value, and a message's period and phase.
- **Arithmetic is exact.** Integers never overflow, and `/` gives an integer only when it divides evenly, so
  `10 / 4` is 2.5 and refused by an integer field rather than truncated to 2. `%` takes whole numbers.
- **A constant has no type of its own.** It takes the type of wherever it is used, and is checked there:
  `Big: 300` fits a `u16` and is refused by a `u8`, at the line that uses it. A name no constant has may still be an
  enum's member, as `Start: High`; any other is refused, with the closest constant suggested.
- **A time** is a number with a unit: `ns`, `us`, `ms` or `s`, as `20ms` or `1.5s`. Times add and subtract,
  scale by numbers and divide to a number, and must come to whole nanoseconds. Only a message's period and phase
  and a sequence's time take one; anywhere else a time is refused, and so is a number where a period wants a time.
- **Checks:** a constant is declared once, defines no loop through others, and never takes the name of an enum's
  member, since a value naming it could then mean either. Each constant's own errors are reported at its line,
  even when nothing uses it.

## Enums

```yaml
# configs/enum/Band_enum.yaml
name: Band
members: [Low, Mid, High]

# configs/Fc/Fc_node.yaml
enums:
  - { name: Mode, members: [Idle, Run, Halt] }
```

An enum is a type like any other: a field, a calc's port or param, a machine's output or a command can be one, and
each frame names it in its schema.
- **The model's own**, in an `_enum.yaml` file of its own, is named alone by any file that imports it: `Band`. A
  node's enum may not take its name, since it would hide it.
- **A node's**, in its file's `enums`, its machines' among them, is named alone in its node's machines and as
  `<Node>.<Enum>` elsewhere, a calc, telemetry, share or commands block among them, which imports the node: `Fc.Mode`.
  Every physical node of the node shares it ([Nodes and the vehicle](#nodes-and-the-vehicle)).
- **A machine's** states, commands and phases are its node's enums `<Machine>_State`,
  `<Machine>_Command` and `<Machine>_Phase`.
- **On the wire** an enum travels as its u32 ordinal, in a frame or a command, and the schema spells its members,
  as Nighthawk's does, so a decoder names every value. A command's ordinal that no member has is refused.
- **In a trigger** an enum, like a bool, compares only by `==` or `!=`: its members have no order.
- **In C++** it is an `enum class` of `uint32_t` in its owner's namespace, with its members' names and a `Name()`.

## Structs and typedefs

```yaml
# configs/struct/Axes_struct.yaml
name: Axes
members:
  - { name: Pitch, type: f32 }
  - { name: Yaw, type: f32 }

# configs/type/units_type.yaml
types:
  Meters: f32

# configs/Fc/Nav_calc.yaml
imports: [units_type, Axes_struct]
inputs:
  - { name: Baro.Altitude, type: Meters }
outputs:
  - { name: Nav.Altitude, type: Meters }
  - { name: Nav.Angle, type: Axes }
```

A struct is a type of the model's: its `members`, each a name, a type and an optional default.
- **Defined once,** in a `_struct.yaml` file of its own, and named alone by any file that imports it. A member is a
  primitive, or an enum, typedef or struct of the model's its file imports, perhaps with extents. No struct holds itself, through any number of
  others.
- **A whole field:** a struct is a field's type, a port's, a param's or a machine output's, and a calc writes it
  whole. An input or a trigger may read one member, `Nav.Angle.Pitch`. A command is never a struct, since its
  frame carries one value.
- **On the wire** its members run end to end in order, with no padding, so `Axes` is 8 bytes. A frame's schema
  declares it as `s:[f32:Pitch,f32:Yaw]:Axes` before its fields, and decode.py shows each member.
- **In C++** it is a struct in the model's namespace, each member at its default, with a generated `Each` that
  hands every member to a function in the order a frame packs them. `Control::Put`, `Get`, `Same` and `Print`
  walk a struct through it, and a field table gives each member a row of its own, `fc1.Nav.Angle.Pitch`.

A typedef, `<Name>: <type>` in a `_type.yaml` file's `types`, is another name for one primitive, enum or struct of
the model's.
- **Declared once,** in a `_type.yaml` file, which holds any number. It names one value; the field it types gives
  any extents.
- **A port reads it by name:** a `Meters` input reads a `Meters` field, never a bare `f32`, so a wire between
  quantities of different kinds fails at the wire. Its value is its target's, and a `Meters` command travels as
  an `f32`.
- **On the wire** it travels as its target, and the schema declares it, as `t:f32:Meters`. In C++ it is a
  `using` in the model's namespace.

## Nodes and the vehicle

```yaml
# configs/Motor/Motor_node.yaml
name: Motor
rate: 100Hz
machines: [Drive]
telemetry: [MotorTelemetry]
share_tx: [Motor_to_Fc]
share_rx: [Fc_to_Motor]
calcs:
  - calc: Actuator
    bind:
      Home: Drive.Enabled.home
      Position: Axis.Position

# configs/Rocket_manifest.yaml, the vehicle's root
vehicle: Rocket
nodes:
  - node: Fc
  - node: Pyro
  - node: Motor
    overrides:
      Actuator:
        Start: 2.0
        Command: fc1.Gnc.Gimbal.Pitch
  - node: Motor
    overrides:
      Actuator:
        Start: -1.5
        Command: fc1.Gnc.Gimbal.Yaw
  - node: Ground
```

A node is a definition, never an instance: its file says what a node of it is, and the vehicle's manifest says how
many of it the vehicle has.
- **A node,** a `_node.yaml` file's `name` and `rate`, points at every config the node has: the commands block it
  takes (`commands: FcCommands`), the machines it runs (`machines: [Flight]`), the telemetry it sends, the shares it
  sends and receives (`share_tx` and `share_rx`), and its calc instances, with its enums. Each physical node of it
  gets all of them.
- **The manifest,** a `_manifest.yaml` file at the top of the configs and the root ctrlgen starts from, names the
  `vehicle` and lists its physical nodes as its `nodes`, each a `node` and an optional `count`. An entry's `overrides`,
  `<Instance>: { <local>: <value> }`, replace the node file's binding for that port or param of that calc instance,
  or add one; any `calcs`, `telemetry`, `share_tx` or `share_rx` the entry lists are that entry's own.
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

```yaml
# configs/Fc/FcTelemetry_telem.yaml
name: FcTelemetry
imports: [services_svc, Rocket_const, units_type, Fc_node, Pyro_node]
period: TelemetryPeriod
service: Telemetry
devices:
  - { name: Flight.CurrentState, type: Fc.Flight_State }
  - { name: Nav.Altitude, type: Meters }
  - { name: pyro1.Seq.CurrentState, type: Pyro.Seq_State }
  - { name: Rx.pyro1.Pyro_to_Fc.Count, type: u32 }

# configs/share/Fc_to_Pyro_share.yaml
name: Fc_to_Pyro
imports: [services_svc, Fc_node]
period: 20ms
service: Links
devices:
  - { name: Flight.CurrentState, type: Fc.Flight_State }

# configs/Fc/FcRadio_telem.yaml
name: FcRadio
imports: [services_svc, Rocket_const, units_type, Fc_node, Pyro_node]
period: TelemetryPeriod
phase: TelemetryPeriod / 2
service: Radio
gates: [Flight.Radio.Enabled]
devices:
  - { name: Flight.CurrentState, type: Fc.Flight_State }
  - { name: Nav.Angle.Pitch, type: f32 }
  - { name: Nav.Angle.Yaw, type: f32 }
```

Each telemetry and each share is defined once, in a `_telem.yaml` or `_share.yaml` file of its own, and the two
take the same properties: its `name`, `period`, an optional `phase`, the `service` it goes on, optional `gates` and
its `devices`.
- **A telemetry** goes to every physical node of the node called `Ground`, which the model must have; on a sink it
  goes to no node.
- **A share** goes along the route its name says, `<Sender>_to_<Receiver>`, each a node's name as its file writes
  it: from each physical node of the sender, whose file lists it in `share_tx`, to every physical node of the
  receiver, whose file lists it in `share_rx`, but the sender itself. Another share on the route takes a label
  after the receiver, `Fc_to_Pyro_Status`, and a file of its own, with its own period, phase and gates. A name that
  is no route or could be two, a node listing a share whose name says another sends or receives it, and a receiver
  whose file does not list it are each an error.
- **The period** is a time, `20ms` or `TelemetryPeriod`, and must be a whole number of the sending node's cycles.
- **The phase**, `phase: 50ms`, is how far into each period it goes, so frames sharing a period can take turns: a
  time less than the period, a whole number of the sender's cycles. It is 0 when left out, and its header names it
  `PHASE`.
- **The gates**, `gates: [Flight.Radio.Enabled]`, are bool fields of the sender, members of one or copies of a
  peer's: the frame goes only on cycles they are all true, as a radio goes once armed or a log once recording.
- **Each device is written out**, by its name and type, once: no wildcards, so the file says exactly what
  travels. Frame order is list order. A device may be one member of a struct field, `Nav.Angle.Pitch`, and its
  receivers keep a copy of that member alone; a frame cannot carry both a field and a member of it.
- **The file stands alone.** It names types as a calc does, the model's alone and a node's enum by its node,
  `Fc.Flight_State`, so its frame's schema, hash and size come from the file and the declarations it names,
  whichever node sends it. `ctrlgen --telem` and `--share` render it alone ([Generator.md](Generator.md#one-file-alone)),
  to `message/FcTelemetry.h`, with a `Payload` struct of its devices that `Control::Put` and `Get` pack and read.
- **No two of a sender's frames may carry the same devices**, since a frame names only its sender and its schema's
  hash.

A physical node sends what its node's file lists, so `Fc_node.yaml` holds every telemetry and share fc1 sends, and
every share it receives:

```yaml
name: Fc
rate: 100Hz
telemetry: [FcTelemetry, FcRadio, FcLog]
share_tx: [Fc_to_Motor, Fc_to_Pyro]
share_rx: [Pyro_to_Fc, Motor_to_Fc]
```

- **Every definition is sent by some node.** A telemetry listed by several, such as a health telemetry, is each
  one's own message, the frame its file defines, sent from that node's fields.
- **Each node sending it is checked against it:** the node must hold every device the file names, with the type the
  file gives, a typedef's name included, so a rename or retype on the node fails at the file's line.
- **The message takes the definition's name** under its sender: `fc1.Fc_to_Pyro`.
- **A receiver keeps a copy** of each device under the sender's name, `in.fc1.Flight.CurrentState`, with the
  sender's type and default. It also gets a receipt per message:
  - `in.Rx.fc1.Fc_to_Pyro.Count`
  - `.Time`, when it came
  - `.Stamp`, when it was sent

  `in.Rx.Rejected` counts frames nothing in the model sent.
- **A received field can be sent on**: `pyro1.Seq.CurrentState` above forwards what pyro1 told fc1, and the ground
  gets it as `fc1.pyro1.Seq.CurrentState`.

## Consoles

```yaml
# configs/Pyro/Pyro_node.yaml
name: Pyro
rate: 50Hz
imports: [services_svc]
console: true
```

A node whose file says `console: true` sends what its console is written, a machine's trace or a calc's
`Control::PrintText`, to the ground as Nighthawk's console frame, as a board with no terminal sends its printf
([Frames.md](Frames.md#the-console-frame)).
- **It goes** on the `Telemetry` service unless `console: <Service>` names another, to every physical node of
  `Ground`, which shows each line after the sender's name, `pyro1: igniter fired`; on a sink it goes to no node.
  `console: false`, or none, sends nothing.
- **Each cycle** the node's text since the last cycle goes as one 1423-byte frame, and a cycle with none sends none.
- **The platform decides** what its console keeps: Linux's writes to the terminal, and keeps a copy for frames only
  in a node's own exe, which `NodeMain` asks for when the node has a console. A whole flight in one process keeps
  none, so its transcript is the terminal's alone.

## Commands

```yaml
# configs/Fc/FcCommands_cmd.yaml
name: FcCommands
imports: [services_svc]
service: Commands
commands:
  - { name: Cmd.Arm, type: bool }
  - { name: Cmd.Launch, type: bool }

# configs/Fc/Fc_node.yaml
commands: FcCommands
```

Each command is a channel the ground sets by name: one primitive or one enum, or a typedef of one, no array or
struct, held in `in.Cmd.Arm` until the next. A commands block stands alone, as a telemetry does, so it names a
node's enum by its node, and `ctrlgen --cmd` renders its tags alone, to `command/FcCommands.h`. An enum command
travels as its ordinal, and `tools/command.py` takes a member's name for it. A commands block is defined once, in a
`_cmd.yaml` file of its own: its `name`, the `service` the ground sends them on, and its `commands`, each a name, a
type and an optional default. A node names the one block it takes as its `commands`. Each of its physical nodes
gets `in.Rx.Commands.Valid` and `.Invalid`, and a tag per command that `Control::SendCommand` packs a frame from.

## Machines

```yaml
# configs/Fc/Flight_sm.yaml
name: Flight
outputs:
  - { name: Recovery.Beacon, type: bool }
triggers:
  - { name: arm, command: ARM, when: [Cmd.Arm == true, pyro1.Seq.CurrentState == Armed] }
  - { name: apogee, command: APOGEE, when: [Detect.Apogee == true] }
states:
  - { name: Pad, phase: Pad, transitions: { ARM: Armed } }
  - name: Landed
    transitions: { SAFE: Safed }
    sequence:
      - { time: 0, set: { Recovery.Beacon: true } }
      - { time: 3s, timeout: SAFE }
phases:
  Pad: []
  Coast: [ApogeeDetect]
```

See [StateMachines.md](StateMachines.md). A machine is defined once, in a `_sm.yaml` file of its own, and a node
lists each machine it runs in its `machines`, `machines: [Flight]` in `Fc_node.yaml`, so every physical node of it
runs one. A phase lists calc instances of the node, each of which then runs only while a state in that phase is
current; any other name is a flag, `in.Flight.Enabled.<name>`, that a calc reads. A flag nothing reads is an error,
since it is most likely an instance's name misspelled. `after: true` runs the machine after the node's calcs rather
than before them.

## Generating the text

A manifest and constants cover what most models would loop for. For anything else, where a file would be, a file
named `<name>_<kind>.yaml.gen` may be instead: any program, given a `#!` line and made executable. When ctrlgen
looks for `calc/Channels_calc.yaml` and finds only `calc/Channels_calc.yaml.gen`, it runs that from its own folder
and reads what it prints. The expanded file lands at the same path under `build/gen/<namespace, lowercased>/configs/`,
where errors point and where it can be read:

```sh
#!/bin/sh
# Writes Channels_calc.yaml: a calc with a fired output per pyro channel.
echo "name: Channels"
echo "outputs:"
for n in 0 1 2 3; do
	echo "  - { name: Ch$n.Fired, type: bool }"
done
```
