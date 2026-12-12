# The model

A model is a directory of YAML files, its configs, which the demo keeps in `src_demo/` beside its C++. A file is named `<name>_<kind>.yaml`, its kind saying what it
holds, and is one YAML document: a mapping of named properties. A property its kind does not take is an error, and
so is one it needs and lacks. A `#` starts a comment.
- **A scalar** holds an expression, a type or a field's name, as `period: TelemetryPeriod / 2`.
- **A list of entries**, such as a node's `tasks` or a file's `imports`, goes one entry per line, `- fc_ctrl`.
  A value that is a list, a struct's members or an array's elements, stays on its field's line, as
  `default: [0, 0, G]`. ctrlgen reads either form either way.
- **A type with extents** is quoted inside braces, where YAML would read its brackets as a list:
  `{ name: imu.accel, type: "f32[3]" }`.
- **An error** names the file and the line of the property or item it is about.

## Editors

[tools/schemas](../tools/schemas) holds a JSON Schema per kind of file, which `ctrlgen --schemas <dir>` writes from
the table its reader goes by, so an editor checks and completes each file's properties as ctrlgen will read them. With
VS Code's YAML extension:

```json
"yaml.schemas": {
  "tools/schemas/manifest.schema.json": "**/*_manifest.yaml",
  "tools/schemas/node.schema.json": "**/*_node.yaml",
  "tools/schemas/task.schema.json": "**/*_task.yaml",
  "tools/schemas/calc.schema.json": "**/*_calc.yaml",
  "tools/schemas/sm.schema.json": "**/*_sm.yaml",
  "tools/schemas/telem.schema.json": "**/*_telem.yaml",
  "tools/schemas/share.schema.json": "**/*_share.yaml",
  "tools/schemas/devices.schema.json": "**/*_devices.yaml",
  "tools/schemas/cmd.schema.json": "**/*_cmd.yaml",
  "tools/schemas/svc.schema.json": "**/*_svc.yaml",
  "tools/schemas/const.schema.json": "**/*_const.yaml",
  "tools/schemas/type.schema.json": "**/*_type.yaml",
  "tools/schemas/enum.schema.json": "**/*_enum.yaml",
  "tools/schemas/struct.schema.json": "**/*_struct.yaml"
}
```

## How ctrlgen finds the files

ctrlgen never looks through a directory. It starts from one file and reads only what that file names, and what
those files name in turn:
- **The vehicle's manifest** is the root of a whole build. It names its nodes, each node's file names the commands
  it takes, the tasks it runs beside it and the calcs, machines, telemetry and shares its dispatch runs, a telemetry
  or share the device lists it includes, and each of those names the files it imports.
- **A name fixes where to look.** The manifest sits at the top of the configs, the demo's `src_demo/`. A file no one
  node owns is in its kind's folder there, `<kind>/<name>_<kind>.yaml`, as `calc/Pid_calc.yaml` is, or else in
  `imports/`, as the demo keeps its constants, types, structs and shares: `{ node: pyro1, share: fc_to_pyro }` is
  `share/fc_to_pyro_share.yaml`, or else `imports/fc_to_pyro_share.yaml`.
- **A node's folder comes first.** A node's file is at `nodes/<node>/<node>_node.yaml`, as fc's is
  `nodes/fc/fc_node.yaml`, or else `node/<node>_node.yaml`. The node's folder holds a folder per kind. A name in a
  node's file, or in a file in that node's folder, is looked for in its kind's folder in the node's folder first,
  then at the top, so fc_gnc's `dispatch: [{ calc: Nav }]` is `nodes/fc_gnc/calc/Nav_calc.yaml`, or else
  `calc/Nav_calc.yaml` or `imports/Nav_calc.yaml`. A name with no file in any of them is an error where it is
  named, listing each.
- **A machine in a node's folder is that node's alone.** Two nodes may each keep a machine of one name in their own
  folders, `nodes/<node>/sm/<Machine>_sm.yaml`, each with its own states and its node's enums. One at the top, in
  `sm/` or `imports/`, is one machine, which every node listing it that keeps none of its own runs.
- **What is shared stays at the top:** every share between nodes, which two nodes name, any file several nodes use or a shared
  file imports, such as the services and a telemetry several nodes send, and a calc any node may run, such as
  `Pid`, however many run it now. A file only one node will use goes in its folder, where no other node looks.
- **A calc's code sits beside it:** each calc's `<Name>.cpp`, its `Init` and `Run`, is next to its
  `<Name>_calc.yaml`, as `nodes/fc_gnc/calc/Nav.cpp` beside `Nav_calc.yaml`. ctrlgen never reads it; the build does.
- **A file's `name` is its file's**, `name: fc_to_pyro` in `fc_to_pyro_share.yaml`, since the name is how it is
  found.
- **A file sees what it declares and what it imports.** `imports: [services_svc, rocket_const, fc_node]` names the
  services, constants, types, enum, struct and node files whose declarations the file names, each by its name and
  kind, and their imports in turn. Naming a service, constant, typedef, struct or enum another file declares without
  importing it is an error naming the import, and so is naming a node's enum, `fc.flight_State`, without importing
  the node. So every file that stands alone renders from its imports alone.
- **A file nothing names is never read**, whatever it holds.

```
src_demo/
  rocket_manifest.yaml
  svc/        services_svc.yaml
  imports/    rocket_const.yaml  units_type.yaml  axes_struct.yaml
              fc_to_motor_share.yaml  fc_to_pyro_share.yaml  motor_to_fc_share.yaml  pyro_to_fc_share.yaml
              fc_to_fc_gnc_share.yaml  fc_gnc_to_fc_share.yaml  fc_to_pad_share.yaml  fc_radio_share.yaml
  calc/       Pid_calc.yaml  Pid.cpp  All_calc.yaml  All.cpp
  nodes/
    fc/       fc_node.yaml
      sm/     flight_sm.yaml
      task/   fc_ctrl_task.yaml
      share/  fc_to_fc_ctrl_share.yaml  fc_ctrl_to_fc_share.yaml
      telem/  fc_telemetry_telem.yaml  fc_log_telem.yaml
      calc/   Vehicle_calc.yaml  Vehicle.cpp  *Detect_calc.yaml  *Detect.cpp
    fc_gnc/   fc_gnc_node.yaml
      calc/   Nav_calc.yaml  Nav.cpp  Guide_calc.yaml  Guide.cpp
    motor/    motor_node.yaml
      sm/     drive_sm.yaml
      telem/  motor_telemetry_telem.yaml
      calc/   Actuator_calc.yaml  Actuator.cpp
    pyro/     pyro_node.yaml  Board.h
      cmd/    pyro_commands_cmd.yaml
      sm/     seq_sm.yaml
      telem/  pyro_telemetry_telem.yaml
      calc/   BoardRead_calc.yaml  BoardRead.cpp  Latch_calc.yaml  Latch.cpp  BoardWrite_calc.yaml  BoardWrite.cpp
      struct/ board_inputs_struct.yaml  board_outputs_struct.yaml
    pad/      pad_node.yaml
      cmd/    pad_commands_cmd.yaml
      sm/     launch_sm.yaml
  runtime/  platform/  sim/    the C++ beside the model, which ctrlgen never reads
```

A node file defines a node, and the vehicle's manifest lists the physical nodes, two of `motor` for the demo's two
motor controllers ([Nodes and the vehicle](#nodes-and-the-vehicle)).

Each kind's folder is `<kind>/`, and `imports/` may hold any shared file; a file one node uses may sit in
`nodes/<node>/<kind>/` instead, a share between nodes never, though one between a node and its task, which only
they name, may.

| File | Holds | Named by |
|---|---|---|
| `<Vehicle>_manifest.yaml` | the vehicle and its physical nodes, by node ([Nodes and the vehicle](#nodes-and-the-vehicle)) | the command line |
| `nodes/<node>/<Node>_node.yaml` | a node: its enums, calc instances, tasks, and the telemetry and shares it sends and receives | the manifest |
| `task/<Name>_task.yaml` | a task, which runs beside each physical node of the node naming it ([Tasks](#tasks)) | a node's `tasks` |
| `const/<name>_const.yaml` | constants, any number ([Constants and expressions](#constants-and-expressions)) | imports |
| `enum/<Name>_enum.yaml` | one enum of the model's ([Enums](#enums)) | imports |
| `type/<name>_type.yaml` | typedefs, any number ([Structs and typedefs](#structs-and-typedefs)) | imports |
| `struct/<Name>_struct.yaml` | one struct of the model's ([Structs and typedefs](#structs-and-typedefs)) | imports |
| `calc/<Name>_calc.yaml` | one calc | a node's `dispatch` |
| `telem/<Name>_telem.yaml` | one telemetry | a node's `dispatch`, `telemetry: <Name>` |
| `share/<Name>_share.yaml` | one share | a node's `dispatch`, `share_tx` and `share_rx` |
| `cmd/<Name>_cmd.yaml` | one commands block, which each node naming it takes | a node's `commands` |
| `sm/<Name>_sm.yaml` | one state machine, which each node listing it runs | a node's `dispatch` |
| `svc/<name>_svc.yaml` | the services | imports |

## Services

```yaml
# src_demo/svc/services_svc.yaml
services:
  - { name: telem_general, address: 239.255.47.2, port: 47201, limit: show }
  - { name: telem_log, address: 239.255.47.5, port: 47204, limit: show }
  - { name: fc1_to_motor1, address: 239.255.48.1, port: 47300 }
  - { name: fc1_to_motor2, address: 239.255.48.2, port: 47301 }
  - { name: motor1_to_fc1, address: 239.255.48.3, port: 47302 }
  - { name: motor2_to_fc1, address: 239.255.48.4, port: 47303 }
  - { name: fc1_to_pad1, address: 239.255.48.8, port: 47307 }
  - { name: fc1_to_pad1_radio, address: 239.255.47.4, port: 47203, max: 223, limit: 9600 }
  - { name: cmd_pad, address: 239.255.49.1, port: 47400 }
  - { name: cmd_pyro, address: 239.255.49.2, port: 47401 }
  - { name: cmd_fc, address: 239.255.49.3, port: 47402 }
  - { name: cmd_fc_gnc, address: 239.255.49.4, port: 47403 }
  - { name: cmd_motor, address: 239.255.49.5, port: 47404 }
  - { name: fc1_to_fc_gnc1, shared: true }
  - { name: fc_gnc1_to_fc1, shared: true }
  - { name: fc1_to_fc_ctrl, shared: true }
  - { name: fc_ctrl_to_fc1, shared: true }
```

A service is where frames go: a `name`, then an IPv4 `address` and a `port`, or `shared: true` with neither.
- **A multicast group** (224.0.0.0 to 239.255.255.255) can have any number of nodes listening, and several can
  send to it.
- **A unicast address** can have one node listening, which binds it.
- **Ports:** each service has a port of its own, since a socket bound to a port hears every group joined on it.
- **`max`** limits every frame on the service, in bytes, its header included, as a radio's packet does: a
  telemetry or share frame past it is an error. Every frame also fits the MTU.
- **`shared: true`** marks shared memory between two nodes of one machine, as a dual-core part's two cores, each
  core a node of its own built as an exe of its own. It keeps the newest frame of the one share it carries in a
  triple buffer, which the sender's node writes and the receiver's reads, so it carries one share, from one physical
  node to one other, and no telemetry or commands, which a buffer keeping only the newest frame could
  lose. Frames on it are the frames a socket carries, header and all, so a node's code is the same whichever its
  peer is, and moving the peer to another board changes only the service. The demo's fc1 and fc_gnc1 share
  through two, one each way. A share between a node and its task goes on one too, as if the task were another node,
  though its triple buffer sits in the node's own memory ([Tasks](#tasks)).
- **`limit`** asks for the service's link budget, which `ctrlgen --budget` and the vehicle's build work out
  ([Generator.md](Generator.md#link-budgets)): `limit: show` reports what it carries each second, and a number,
  `limit: 10000000` for 10 Mbit/s, is the bits per second it carries at most, which a budget past it fails. The demo
  shows the telemetry and the log, and holds fc1's radio to the pad, whose packet holds 223 bytes, to 9600 bit/s.

A telemetry or commands block names the `service` it goes on in its file, the same for every node sending or taking
it; the file naming a service imports the services file declaring it. A share names none: it goes from its sender to
each receiver on the service named for the two, `<sender>_to_<receiver>`, a physical node by its name and a task by
its file's, as `fc1_to_motor1`, `motor1_to_fc1` and `fc1_to_fc_ctrl`, which the model's services must declare. So
fc1 sends `fc_to_motor` on `fc1_to_motor1` and `fc1_to_motor2`, a frame each, and takes `motor_to_fc` from each
motor on its own; and every share between two nodes goes on the one service between them, but for a share whose
file names a `link`, which goes on that link's, `<sender>_to_<receiver>_<link>`: fc1's `fc_to_pad` goes on
`fc1_to_pad1`, and its `fc_radio`, `link: radio`, on `fc1_to_pad1_radio`. The demo gives every commanded node a
group of its own.

Each node listens on every service that carries a frame for it: the services of the messages it receives and of its
commands, each on a socket of its own. A frame is handled by the service it came in on: that service's handler takes
the commands addressed to the node when it is the node's commands service, and the messages it receives there. A frame on it meant for another node, as a
command addressed to another or a telemetry another sends there, is ignored and not counted; anything else, a command on another service among them, is counted
in `rx.rejected`.

## Calcs and nodes

A calc is a recipe: its ports by names of its own, and the code its `Run` gives them. A node or task instances it,
wiring each port to one of its fields, as often as it likes; the demo's flight computer's control task runs one PID
as two loops.

```yaml
# src_demo/calc/Pid_calc.yaml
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

# src_demo/nodes/fc/task/fc_ctrl_task.yaml, the flight computer's control loop
name: fc_ctrl
imports:
  - rocket_const
period: 1_000_000
dispatch:
  - calc: Pid
    name: PitchPid
    bind:
      Kp: PidKp
      Kd: PidKd
      Limit: GimbalLimit
      Active: flight.enabled.Guide
      Setpoint: gnc.target.pitch
      Measurement: nav.angle.pitch
      Rate: nav.rate.pitch
      Command: gnc.gimbal.pitch
  - calc: Pid
    name: YawPid
    bind:
      ...
      Command: gnc.gimbal.yaw
```

- **A calc** is defined in a `_calc.yaml` file of its own: its `name` and its ports, each a `name`, a `type` and an
  optional `default`.
  - `outputs` are fields it writes, which only it writes. Two instances wired to one field, or one wired to a
    field a command or machine also declares, is an error naming both. A calc with none is a sink, as the demo's
    `BoardWrite` drives its board's hardware and writes no field.
  - `inputs` are fields it reads: another instance's output, a peer's copy, a receipt, a command or a machine's
    field, of the type the port says. An input takes no default, since the field's writer gives it one.
  - `prev: true` marks an input whose writer runs later in the cycle, a calc, machine or `share_rx` later in the dispatch, so it
    holds last cycle's value. An input on such a field without it is an error, and so is `prev` on one written
    earlier. The code is the same either way: as with Orion's `#prev`, it is a checked claim about the order.
  - An input may be a list, `bool[]`, which each instance wires to as many fields as it names ([Lists](#lists)).
  - `state` is what it keeps between cycles, apart for each instance.
  - `params` are values each instance sets or leaves at their defaults. An output may start at a param, as the
    demo's `Actuator` does with `{ name: Position, type: f32, default: Start }`.
- **Its code** is C++ the calc's sources define: `Init`, which each instance runs once before its node's first cycle,
  in the node's order, as the demo's `BoardWrite` drives its board safe, and `Run`, each taking only the parts the
  calc has, `Init` all but the cycle. Every calc has both and its file says nothing of either: a calc whose sources
  leave one out fails to link, or with params to compile. A calc with params takes them as its functions' template argument, an instance's own values constant where
  it compiles, so `if constexpr (param.Ki != 0.0f)` leaves out what an instance never does:

  ```cpp
  template <demo::Calc::Pid::Params param>
  void demo::Calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
  {
  	...
  }

  #include "demo/calc/instances/Pid.h"
  ```

  ctrlgen writes `calc/instances/<Calc>.h`, which instances `Init` and `Run` for each set of params the model's
  instances give, once however many share it; the sources include it after defining them. A test may instance
  them for values of its own the same way.
- **An instance**, a step of a node's `dispatch`, names its `calc`, and may give it a `name` and a `bind` mapping,
  `<local>: <global>`:
  - **A port** is wired to the node's field by name. An input may read one element of an array field, as
    `imu.gyro[0]`, or one member of a struct field, as `nav.angle.pitch`. An output writes a whole field, so it
    takes no index or member. A port left out is wired to the field of its own name, which suits a calc written
    for one node, such as `Nav`.
  - **An input may take a constant** in place of a field, so one calc serves nodes that wire different parts of
    it: a value of its type, as a param takes, `Record: false`, `Gain: 2 * G` or `Gains: [1, 2]`, or a lone name
    the node has no field of that is a constant, an enum member, `true` or `false`, `Mode: Idle`. A lone name is
    a field first, so a wire that names one means what it always has. The node's `Views` holds each constant as a
    `static constexpr` member the input reads, `value_<Instance>_<input>`, and nothing writes it, so no order or
    `prev` applies.
  - **A param** is given a value of its type ([Constants and expressions](#constants-and-expressions)).
  - **The name** is the calc's when left out, and must be given to instance a calc twice. Each instance gets a
    step of its node's generated `run_t`, which runs the calc's `Run` with its params on views bound to its wiring
    once, before its first cycle, and one of its `init_t`, which runs its `Init` alike, and keeps its own state.
  - **A wire is checked:** each field must exist on the node with the port's type, so a rename or retype that
    misses a wire fails at the wire's line, or at the port's line when it is wired by name.
- **A node** has a `period`, how long each of its cycles is in nanoseconds, `10_000_000` for 100 a second, and its physical nodes have names of at
  most seven characters, which every frame's header carries. Its `dispatch` lists its calc instances, machines,
  telemetry and shares in the order it runs them. It declares no fields: its fields are its instances' outputs. A task's `period` and
  `dispatch` are a node's ([Tasks](#tasks)).
- **Each cycle** a node runs its dispatch in order: each machine, `- machine: flight`; each calc instance, one
  a machine's phase names only while that phase is current ([Machines](#machines)); each share it takes,
  `- share_rx: { node: pyro1, share: pyro_to_fc }`; and each share and telemetry it sends,
  `- share_tx: { node: pyro1, share: fc_to_pyro }` and `- telemetry: fc_telemetry`, on the cycles it is due
  ([Telemetry and shares](#telemetry-and-shares)).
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
  `Rx`, which holds the receive counts, `Cycle`, which holds a node's cycle figures
  ([Runtime.md](Runtime.md#cycle-figures)), a physical node's name, as `motor1`, under which a node keeps what that
  node sends, or one of the node's machines, which name its enums and the fields ctrlgen adds. A node's
  name may begin one, as `motor.Torque`, since the node's namespace holds only its enums. A calc may not be
  called `Inputs`, `Outputs`, `State`, `Params`, `Init` or `Run`, which its header declares, no node may be called
  `calc`, and a node's instances have names of their own.

### Lists

A calc's input may be a list, which each instance wires to as many fields as it names, so one calc reads two motors
or ten. The demo's flight computer rolls up every motor's health into one flag, which arming waits for.

```yaml
# src_demo/calc/All_calc.yaml
name: All
inputs:
  - { name: Flags, type: "bool[]" }
outputs:
  - { name: Result, type: bool }

# src_demo/nodes/fc/fc_node.yaml
dispatch:
  ...
  - calc: All
    name: MotorsHealthy
    bind:
      Flags: [motor1.axis.is_healthy, motor2.axis.is_healthy]
      Result: health.motors_healthy
```

- **A list** is a calc input's type with empty brackets, `bool[]`, of a primitive, enum, typedef or struct. No other
  port, field, device or command is one.
- **Its wire** is a field, or a sequence of them, `[motor1.axis.is_healthy, detect.liftoff]`, each read as a lone
  input reads one: of the list's element type, perhaps one element or member of a field, with `prev` exactly when its
  writer runs later in the cycle, or a constant, `[motor1.axis.is_healthy, true]`.
- **Each field is named**, a physical node's by its name, so a third motor in the manifest is a third flag only once
  the instance names `motor3.axis.is_healthy` too. A node's name, `motor`, names no field.
- **Its code** reads a `Control::List`, which fc1's `Views` binds once, as the program compiles, to a table of the
  fields' addresses, so nothing is copied each cycle and `Run` loops over however many there are, each as it stands:

  ```cpp
  void demo::Calc::All::Run(const Inputs& in, const Outputs& out, const Control::cycle_t&)
  {
  	out.result = std::ranges::all_of(in.flags, [](const bool flag) { return flag; });
  }
  ```

## Constants and expressions

```yaml
# src_demo/imports/rocket_const.yaml
constants:
  TelemetryPeriod: 100_000_000
  PidKp: 1.0
  G: 9.81

# src_demo/nodes/fc/calc/Vehicle_calc.yaml
imports:
  - rocket_const
outputs:
  - { name: imu.accel, type: "f32[3]", default: [0, 0, G] }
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
- **A time** is a whole number of nanoseconds, `20_000_000`, with no unit: no number takes one, so `20ms` and
  `100Hz` are refused. A node's or task's period, a message's period and phase and a sequence's time each take one,
  and refuse a value that is not a whole number, as `Fast / 3` can be. A time is an integer like any other, so a
  constant holding one may also set a field.
- **Checks:** a constant is declared once, defines no loop through others, and never takes the name of an enum's
  member, since a value naming it could then mean either. Each constant's own errors are reported at its line,
  even when nothing uses it.

## Enums

```yaml
# imports/band_enum.yaml, as the test model keeps it
name: Band
members:
  - Low
  - Mid
  - High

# src_demo/nodes/fc/fc_node.yaml
enums:
  - name: Mode
    members:
      - Idle
      - Run
      - Halt
```

An enum is a type like any other: a field, a calc's port or param, a machine's output or a command can be one, and
each frame names it in its schema.
- **The model's own**, in an `_enum.yaml` file of its own, is named alone by any file that imports it: `band`. A
  node's enum may not take its name, since it would hide it.
- **A node's**, in its file's `enums`, its machines' among them, is named alone in its node's machines and as
  `<Node>.<Enum>` elsewhere, a calc, telemetry, share or commands block among them, which imports the node: `fc.Mode`.
  Every physical node of the node shares it ([Nodes and the vehicle](#nodes-and-the-vehicle)).
- **A machine's** states, commands and phases are its node's enums `<Machine>_State`,
  `<Machine>_Command` and `<Machine>_Phase`.
- **On the wire** an enum travels as its u32 ordinal, in a frame or a command, and the schema spells its members,
  so a decoder names every value. A command's ordinal that no member has is refused.
- **In a trigger** an enum, like a bool, compares only by `==` or `!=`: its members have no order.
- **In C++** it is an `enum class` of `uint32_t` in its owner's namespace, and a `Control::Enum` holding a constexpr table of its members' names, which `Control::to_str()` names a value from.

## Structs and typedefs

```yaml
# src_demo/imports/axes_struct.yaml
name: axes
members:
  - { name: pitch, type: f32 }
  - { name: yaw, type: f32 }

# src_demo/imports/units_type.yaml
types:
  meters: f32

# src_demo/nodes/fc_gnc/calc/Nav_calc.yaml
imports:
  - units_type
  - axes_struct
inputs:
  - { name: baro.altitude, type: meters }
outputs:
  - { name: nav.altitude, type: meters }
  - { name: nav.angle, type: axes }
```

A struct is a type of the model's: its `members`, each a name, a type and an optional default.
- **Defined once,** in a `_struct.yaml` file of its own, and named alone by any file that imports it. A member is a
  primitive, or an enum, typedef or struct of the model's its file imports, perhaps with extents. No struct holds itself, through any number of
  others.
- **A whole field:** a struct is a field's type, a port's, a param's or a machine output's, and a calc writes it
  whole. An input or a trigger may read one member, `nav.angle.pitch`. A command is never a struct, since its
  frame carries one value.
- **Fields beside its members:** a struct field is the one field that may also be a group, holding fields other
  writers own beside its members, as `BoardRead` writes `Sensors.Baro1`, a `Baro`, and `BaroBias` writes
  `Sensors.Baro1.Calibrated`. None takes a member's name, and an array of structs holds none. A frame may carry
  both under the same rule, but one calc declares only one of them, since its ports are references. In C++ the
  group is a struct deriving from the field's, `struct Baro1_t : Baro { bool Calibrated; } Baro1;`, so a calc's
  `Baro&` binds to it, it assigns and packs as a `Baro`, and `state.Sensors.Baro1.Calibrated` reads as the model
  names it. Its holder is then not standard-layout, so the field table that walks it with `offsetof` turns off
  GCC's `-Winvalid-offsetof` around itself; GCC and Clang support it for a base that is not virtual.
- **On the wire** its members run end to end in order, with no padding, so `axes` is 8 bytes. A frame's schema
  declares it as `s:[f32:Pitch,f32:Yaw]:axes` before its fields, and decode.py shows each member.
- **In C++** it is a struct in the model's namespace, each member at its default, with a generated `members_t` that
  lists its members in the order a frame packs them. `Control::Put`, `Get`, `Same` and `Print`
  walk a struct through it, and a field table gives each member a row of its own, `fc1.nav.angle.pitch`.

A typedef, `<Name>: <type>` in a `_type.yaml` file's `types`, is another name for one primitive, enum or struct of
the model's.
- **Declared once,** in a `_type.yaml` file, which holds any number. It names one value; the field it types gives
  any extents.
- **A port reads it by name:** a `meters` input reads a `meters` field, never a bare `f32`, so a wire between
  quantities of different kinds fails at the wire. Its value is its target's, and a `meters` command travels as
  an `f32`.
- **On the wire** it travels as its target, and the schema declares it, as `t:f32:meters`. In C++ it is a
  `using` in the model's namespace.

## Nodes and the vehicle

```yaml
# src_demo/nodes/motor/motor_node.yaml
name: motor
period: 10_000_000
dispatch:
  - share_rx: { node: fc1, share: fc_to_motor }
  - machine: drive
  - calc: Actuator
    bind:
      Home: drive.enabled.home
      Position: axis.position
  - share_tx: { node: fc1, share: motor_to_fc }
  - telemetry: motor_telemetry

# src_demo/rocket_manifest.yaml, the vehicle's root
vehicle: rocket
nodes:
  - node: fc
    name: fc1
  - node: pyro
    name: pyro1
  - node: motor
    name: motor1
    overrides:
      Actuator:
        Start: 2.0
        Command: fc1.gnc.gimbal.pitch
  - node: motor
    name: motor2
    overrides:
      Actuator:
        Start: -1.5
        Command: fc1.gnc.gimbal.yaw
  - node: pad
    name: pad1
```

A node is a definition, never an instance: its file says what a node of it is, and the vehicle's manifest says how
many of it the vehicle has.
- **A node,** a `_node.yaml` file's `name` and `period`, points at every config the node has: the commands block it
  takes (`commands: pad_commands`), its enums, and its `dispatch`, the machines and calc instances it runs, the
  shares it takes (`share_rx`) and the shares and telemetry it sends (`share_tx` and `telemetry`), each share step
  naming the node on the other end, in the order it runs them. Each physical node of it gets all of them.
- **The manifest,** a `_manifest.yaml` file at the top of the configs and the root ctrlgen starts from, names the
  `vehicle` and lists its physical nodes as its `nodes`, each entry one: its `node` and its `name`. An entry's `overrides`,
  `<Instance>: { <local>: <value> }`, replace the node file's binding for that port or param of that calc instance,
  or add one. The entry's own `dispatch` runs after its node's: calc instances, telemetry and shares of its own, as
  two motors sharing with each other name each other there. An entry's dispatch lists no machine, since a node's
  machines share its enums.
- **A physical node's name** is the one its entry gives it, any name of seven characters at most that no other
  physical node, node or generated name takes: the demo's are `fc1`, `fc_gnc1`, `pyro1`, `motor1`, `motor2` and
  `pad1`, though motor2 could as well be `motor_y`. The rest of the model names it so, as `fc1.gnc.gimbal.pitch`, and
  every frame's header carries it.
- **Shared enums:** a node's enums, its machines' among them, are declared once, in the node's own namespace, so
  `motor.drive_State` is every motor's state. A calc reads any motor's with one input type, and frames carry the
  enum as `motor.drive_State`. In a machine a physical node's name finds them too, as `motor1.drive_State`, but a
  calc, telemetry, share or commands block stands alone, so it names them by their node.
- **Names:** a node's name is a namespace of its own, and so is each physical node's.
- **Checks:** each physical node is checked as if written out in full. An error on a line of its node's file is
  reported at that line, once for all its physical nodes unless it names the one it is about. A node in no
  manifest is an error.
- **An exe per physical node:** ctrlgen writes each a `<namespace>/<node>/Program.h` naming it as the program's
  node. The demo's Makefile reads the vehicle's nodes from `model.json` and compiles `platform/linux/Main.cpp` for each, naming that
  header, so a build builds an exe per physical node the manifest lists, each knowing which it is when it compiles.

## Tasks

A task is computation a node runs beside it on a clock of its own, such as a control loop a timer's interrupt runs
faster than the node: calcs and machines of its own and the fields they write, and nothing else. It sends no frame
and takes no command; it shares with its node only through shares, each through a triple buffer on its period.

```yaml
# src_demo/nodes/fc/task/fc_ctrl_task.yaml
name: fc_ctrl
imports:
  - rocket_const
period: 1_000_000
dispatch:
  - share_rx: { node: fc, share: fc_to_fc_ctrl }
  - calc: Pid
    name: PitchPid
    bind: ...
  - share_tx: { node: fc, share: fc_ctrl_to_fc }

# src_demo/nodes/fc/share/fc_to_fc_ctrl_share.yaml, every cycle of fc's
name: fc_to_fc_ctrl
imports:
  - axes_struct
period: 10_000_000
devices:
  - { name: gnc.target, type: axes }
  - { name: nav.angle, type: axes }
  - { name: nav.rate, type: axes }
  - { name: flight.enabled.Guide, type: bool }

# src_demo/nodes/fc/share/fc_ctrl_to_fc_share.yaml, every tenth cycle of fc_ctrl's, once each of fc's
name: fc_ctrl_to_fc
period: 10_000_000
devices:
  - { name: gnc.gimbal.pitch, type: f32 }
  - { name: gnc.gimbal.yaw, type: f32 }

# src_demo/nodes/fc/fc_node.yaml
tasks:
  - fc_ctrl
dispatch:
  - share_rx: { node: fc_ctrl, share: fc_ctrl_to_fc }
  ...
  - share_tx: { node: fc_ctrl, share: fc_to_fc_ctrl }
```

- **A task** is a `_task.yaml` file: its `name`, a `period`, its own `enums` and its `dispatch`, the shares it takes
  and gives, `share_rx` and `share_tx`, among its steps. It sends no telemetry and takes no commands, and
  a machine it runs may not trace, since a task may run in an interrupt where nothing prints.
- **A node lists it** in `tasks`, and each of the node's physical nodes runs one beside it, as `fc1.fc_ctrl`. No
  manifest lists a task and no exe is built for one: the platform drives it a cycle at a time
  ([Platforms.md](Platforms.md)). A task runs beside one node.
- **A share between them** is one whose steps name each other by their files' names, `{ node: fc_ctrl, ... }` in
  fc's file and `{ node: fc, ... }` in fc_ctrl's, since each physical node runs its own task beside it. It has a
  `period`, and any `phase` and `gates`, of its own, and goes on the shared-memory service named for the two, as one
  between two nodes of one machine does, `fc1_to_fc_ctrl` and `fc_ctrl_to_fc1`, though its triple buffer is the
  node's own, in its `Links`. At its sender's `share_tx` step, on each of the
  sender's cycles it is due, every whole number of them as a frame is, it fills its triple buffer's back slot and
  publishes it whole, so it need not go at the sender's full rate; at its reader's `share_rx` step, each cycle the
  reader runs, it takes the newest slot published, never one half written, and keeps its copies as they were when
  nothing newer came. The reader counts each take in a
  receipt, as a frame's receiver does, calling a task by its file's name and a node by its physical node's:
  fc1's `rx.fc_ctrl.fc_ctrl_to_fc` and fc_ctrl's `rx.fc1.fc_to_fc_ctrl`, each `.count`, `.time`, when it was taken,
  `.stamp`, when it was published, and `.connected`, whether the slot due by this cycle came. A task naming any node but its own,
  a node naming another's task, and a share between a node and its task that also goes elsewhere are each an error,
  and so is one on a socket or on a shared-memory service something else uses.
- **A field keeps its name** through one: fc_ctrl's copy of fc1's `nav.angle` is `nav.angle`, and fc1's copy of
  fc_ctrl's `gnc.gimbal.pitch` is `gnc.gimbal.pitch`. So a calc moves between a node and its task with its bindings
  as they were, and fc1's telemetry and its share to the motors send fc1's copy of each gimbal command as they sent
  its own. A copy the reader also writes is an error naming both writers.
- **Its files** sit in its node's folder, `nodes/fc/task/` and the shares only the two name in `nodes/fc/share/`. A
  name in a task's file is looked for in its node's folder first, so fc_ctrl finds `Pid` at the top, and a calc of
  fc's own beside fc's.

## Telemetry and shares

```yaml
# src_demo/nodes/fc/telem/fc_telemetry_telem.yaml
name: fc_telemetry
imports:
  - services_svc
  - rocket_const
  - units_type
  - fc_node
  - pyro_node
period: TelemetryPeriod
service: telem_general
devices:
  - { name: flight.current_state, type: fc.flight_State }
  - { name: nav.altitude, type: meters }
  - { name: pyro1.seq.current_state, type: pyro.seq_State }
  - { name: rx.pyro1.pyro_to_fc.count, type: u32 }

# src_demo/imports/fc_to_pyro_share.yaml
name: fc_to_pyro
imports:
  - fc_node
period: 20_000_000
devices:
  - { name: flight.current_state, type: fc.flight_State }

# src_demo/imports/fc_radio_share.yaml
name: fc_radio
link: radio
imports:
  - rocket_const
  - units_type
  - fc_node
  - pyro_node
period: TelemetryPeriod
phase: TelemetryPeriod / 2
gates:
  - flight.radio.enabled
devices:
  - { name: flight.current_state, type: fc.flight_State }
  - { name: fc_gnc1.nav.altitude, type: meters }
  - { name: fc_gnc1.nav.angle.pitch, type: f32 }
  - { name: fc_gnc1.nav.angle.yaw, type: f32 }
  - { name: pyro1.seq.current_state, type: pyro.seq_State }
```

Each telemetry and each share is defined once, in a `_telem.yaml` or `_share.yaml` file of its own, and the two
take the same properties, its `name`, `period`, an optional `phase`, optional `gates` and its `devices`, but for the
`service` a telemetry goes on, which a share has none of, and the `link` a share may go over.
- **A telemetry** goes to no node of the model: it goes out on its service for whatever listens outside it, a ground
  station or a log, which reads it by the schema its frame carries, as `tools/decode.py` does. A node that is to
  hear another takes a share, as the pad takes fc1's `fc_radio`.
- **A share** goes from each physical node whose dispatch sends it in a `share_tx` step to the one node that step
  names, `{ node: pyro1, share: fc_to_pyro }`, on the service named for the two, `fc1_to_pyro1`; a share to two
  nodes is two steps, `{ node: motor1, share: fc_to_motor }` and `{ node: motor2, share: fc_to_motor }`, a frame
  each on a service of its own. Each receiver takes it back in a `share_rx` step of its own naming the sender, one
  per sender. The share's name is only a name, though the demo's say their route, `fc_to_pyro`, and a node's name,
  `motor`, names no physical node, so a third motor is a third step. A step naming no physical node or the node
  itself, a list of nodes, the same node twice, a step the other side does not take back, and a route whose service
  the model lacks are each an error.
- **The link**, `link: radio`, is for a share that goes between two nodes another way than their other shares, as
  fc1's radio to the pad beside its link: every route of the share goes on the service named for the two and the
  link, `fc1_to_pad1_radio`, which the model's services must declare as they do any other.
- **The period** is a time in nanoseconds, `20_000_000` or `TelemetryPeriod`, and must be a whole number of the sending node's cycles and
  of each receiving node's, so its rate is a harmonic of each node's, never faster: a 10 Hz node sends or takes one at 10, 5
  or 2 Hz, never 7 or 20. A share between a node and its task goes through a triple buffer on its period ([Tasks](#tasks)).
- **The phase**, `phase: 50_000_000`, is how far into each period it goes, so frames sharing a period can take turns: a
  time less than the period, a whole number of the sender's cycles. It is 0 when left out, and its header names it
  `PHASE`.
- **The gates**, `gates: [flight.radio.enabled]`, are bool fields of the sender, members of one or copies of a
  peer's: the frame goes only on cycles they are all true, as a radio goes once armed or a log once recording.
- **Each device is written out**, by its name and type, once: no wildcards, so the file says exactly what
  travels. Frame order is list order, but for its bools, which come last, after every other device, a device
  list's where it is included: a frame packs them eight to a byte at its end ([Frames.md](Frames.md)), and a bool
  listed before another device is an error. A device may be one member of a struct field, `nav.angle.pitch`, and its
  receivers keep a copy of that member alone, or fill that member of the whole field's copy when another of the
  sender's frames brings it; a frame cannot carry both a field and a member of it.
- **A device list** holds devices several frames carry, in a `<Name>_devices.yaml` of its own, its `name` and
  `devices`, as a frame writes them. An entry `- include: <Name>` in a telemetry's, share's or list's `devices`
  puts the list's devices there, in its order. A list
  may include another, but not itself through any number of others, and a device it brings counts as written where
  it is included, so the frame's schema and hash are what writing them out would give, and one written twice is an
  error. Each device is typed by its own file's imports, so a frame including a list need not import what the list
  names. A list is found as a telemetry is, in its kind's folder, `devices/`, or `imports/`:
  ```yaml
  # src_demo/platform/linux/tests/configs/imports/receipts_devices.yaml
  name: Receipts
  devices:
    - { name: rx.rejected, type: u32 }

  # src_demo/platform/linux/tests/configs/nodes/beta/telem/beta_telemetry_telem.yaml
  devices:
    - include: Receipts
    - { name: count, type: u32 }
  ```
- **The file stands alone.** It names types as a calc does, the model's alone and a node's enum by its node,
  `fc.flight_State`, so its frame's schema, hash and size come from the file and the declarations it names,
  whichever node sends it. `ctrlgen --telem` and `--share` render it alone ([Generator.md](Generator.md#one-file-alone)),
  to `message/fc_telemetry.h`, with a `Payload` struct of its devices that `Control::Put` and `Get` pack and read.
- **No two of a sender's frames may carry the same devices**, since a frame names only its sender and its schema's
  hash.

A physical node sends and takes what its node's dispatch lists, where it lists it, so `fc_node.yaml` holds every
telemetry and share fc1 sends and every share it takes, each a step of its cycle:

```yaml
name: fc
period: 10_000_000
dispatch:
  - share_rx: { node: pyro1, share: pyro_to_fc }
  - share_rx: { node: motor1, share: motor_to_fc }
  - share_rx: { node: motor2, share: motor_to_fc }
  - machine: flight
  - calc: Vehicle
  ...
  - share_tx: { node: motor1, share: fc_to_motor }
  - share_tx: { node: motor2, share: fc_to_motor }
  - share_tx: { node: pyro1, share: fc_to_pyro }
  - share_tx: { node: pad1, share: fc_radio }
  - telemetry: fc_telemetry
  - telemetry: fc_log
```

- **A step runs where it stands.** A `share_rx` step takes the newest valid frame of the share that came from its
  sender since the step last took one, held from the cycle's start, or the newest slot of its triple buffer, into
  the node's copies, so a calc before it reads last cycle's copy and must say so with `prev`. A `telemetry` or
  `share_tx` step sends on the cycles the message is due, from the node's fields as they stand then, so a step
  sending a field, or reading a gate, that a later step writes is an error: send it after its writer. The demo's
  nodes take first and send last, their shares before their telemetry.

- **Every definition is sent by some node.** A telemetry listed by several, such as a health telemetry, is each
  one's own message, the frame its file defines, sent from that node's fields.
- **Each node sending it is checked against it:** the node must hold every device the file names, with the type the
  file gives, a typedef's name included, so a rename or retype on the node fails at the file's line.
- **The message takes the definition's name** under its sender: `fc1.fc_to_pyro`.
- **A receiver keeps a copy** of each device under the sender's name, `in.fc1.Flight.current_state`, with the
  sender's type and default. Two of one sender's frames carrying the same field fill the one copy, the later step's
  value standing. It also gets a receipt
  per message, which tells the frames apart, as the pad's countdown checks `rx.fc1.fc_radio` alone:
  - `in.rx.fc1.fc_to_pyro.count`, how many its step has taken, the newest of any that came since the last
  - `.time`, when its step took it
  - `.stamp`, when it was sent
  - `.connected`, whether the frame due by this cycle came, valid: its hash matched. Its step sets it as it takes
    one, and clears it on the receiver's cycle one was due on, a period after the last, when none came, so it
    holds through the cycles between a slower message's frames and is false until the first. A frame its gates
    keep back is one that did not come.

  `in.rx.rejected` counts frames nothing in the model sent.
- **A node's cycle figures** go out as any field does: `cycle.control_time` and `cycle.max_cycle_time`, each an `i64`,
  and `cycle.skipped_cycles`, a `u32`, which every physical node holds and the runtime writes
  ([Runtime.md](Runtime.md#cycle-figures)). The demo's telemetries end with them.
- **A received field can be sent on**: `pyro1.seq.current_state` in `fc_radio` forwards what pyro1 told fc1, and the
  pad gets it as `fc1.pyro1.seq.current_state`.

## Isolated nodes

```yaml
# src_demo/platform/linux/tests/configs/nodes/alpha/alpha_node.yaml
period: 10_000_000
isolated: true
```

A node whose file says `isolated: true` spins until each cycle is due: its loop polls the clock without giving up
the core, for a node pinned to a core of its own, so it wakes when the cycle is due rather than when the kernel next
schedules it. `isolated: false`, or none, sleeps until then and hands the core to the kernel, as Linux's
`clock_nanosleep` does.
- **The generated `Node`** says which as `ISOLATED`, and `Pace` waits with `Platform::SpinUntil` or
  `Platform::SleepUntil` by it.
- **A task's file** takes no `isolated`, and a thread running a task sleeps. A simulation never waits, so it ignores
  the flag.

## Commands

```yaml
# src_demo/nodes/pad/cmd/pad_commands_cmd.yaml
name: pad_commands
commands:
  - { name: cmd.arm, type: bool }
  - { name: cmd.launch, type: bool }

# src_demo/nodes/pad/pad_node.yaml
commands: pad_commands
```

Each command is a channel the operator sets by name: one primitive or one enum, or a typedef of one, no array or
struct, held in `in.Cmd.Arm` until the next. A commands block stands alone, as a telemetry does, so it names a
node's enum by its node, and `ctrlgen --cmd` renders its tags alone, to `command/pad_commands.h`. An enum command
travels as its ordinal, and `tools/command.py` takes a member's name for it. A commands block is defined once, in a
`_cmd.yaml` file of its own: its `name`, the `service` the operator sends them on, which the demo gives each
commanded node's block a group of its own, and its `commands`, each a name, a type and an optional default. A node names the one block it takes as its `commands`, and a node writing a field the operator may override takes one, even one listing none ([Operator overrides](#operator-overrides)). Every command comes
from the operator, outside the model, and each physical node taking them counts them in `in.rx.Commands.valid` and
`.Invalid`.
It takes them through the block's `Outputs`, a view of its commands and those counts, and gets a tag per command
that `Control::SendCommand` packs a frame from; ctrlgen generates nothing that sends one.

## Operator overrides

```
# motor1, whose Actuator calc writes axis.position, as generated
axis.position_ctrl        what Actuator writes
axis.position_override    a command: whether the operator overrides it
axis.position_operator    a command: the operator's value
axis.position             axis.position_override ? axis.position_operator : axis.position_ctrl
```

The operator may override each field a physical node's calc instances or machines write, so a field can be held
at a value of their choosing while the rest of the vehicle runs.
- **Which fields:** each calc output and machine output that is one primitive or enum, or a typedef of one. A
  machine's state, phase and flags are left to its transitions, and a struct or array, which no one command
  carries, is left alone, as is every field of a task, which takes no commands.
- **Silently:** the files are unchanged. The writer writes `X_ctrl` in the field's place, its view and a machine's
  `set` keeping the names they had, and everything else reads `X`: later calcs and machines, telemetry and shares.
- **The mux:** right after the step that writes the field, each cycle whether or not a gated calc ran, and after
  each calc's Init, a `Control::Override` step sets `X` to `X_operator` while `X_override` holds, and to `X_ctrl`
  otherwise. The step writes `X`, so it is one of the node's `Inputs`, and `X_ctrl` stays where the writer
  keeps it.
- **The commands:** `X_override`, a bool starting false, and `X_operator`, of the field's type and starting at its
  default, are commands the node takes beside its block's, on the block's service, so a node writing such a field
  names a commands block. Its `Specs.h` tags them, and its `receive_t` takes them through the step's
  `<step>_override` view; the block's own header stays what its file alone makes. `tools/command.py` sends them as
  any other: `command.py motor1 axis.position_operator=0.1 axis.position_override=1`.
- **Telemetry:** a telemetry carrying `X` carries `X_ctrl`, `X_override` and `X_operator` too, which ctrlgen
  checks, `X_override` among the bools last. A share carries what it likes.

## Machines

```yaml
# src_demo/nodes/fc/sm/flight_sm.yaml
name: flight
outputs:
  - { name: recovery.beacon, type: bool }
triggers:
  - name: arm
    command: ARM
    when:
      - cmd.arm == true
      - pyro1.seq.current_state == Armed
  - name: apogee
    command: APOGEE
    when:
      - detect.apogee == true
states:
  - { name: Pad, phase: Pad, transitions: { ARM: Armed } }
  - name: Landed
    transitions: { SAFE: Safed }
    sequence:
      - { time: 0, set: { recovery.beacon: true } }
      - { time: 3_000_000_000, timeout: SAFE }
phases:
  Pad: []
  Coast:
    - ApogeeDetect
```

See [StateMachines.md](StateMachines.md). A machine is defined once, in a `_sm.yaml` file of its own, and a node
lists each machine it runs in its `dispatch`, `- machine: flight` in `fc_node.yaml`, so every physical node of it
runs one where the dispatch puts it. One in a node's own folder is that node's alone, so two nodes may each keep a
machine of one name; one at the top is the one machine every node listing it runs
([How ctrlgen finds the files](#how-ctrlgen-finds-the-files)). Each output the machine declares is its own field,
`<Machine>.<output>`, which a calc reads as it reads any other, by binding an input to it:

```yaml
dispatch:
  - machine: seq
  - calc: PyroWrite
    bind:
      Fire0: seq.drogue.fire
```

A phase lists calc instances of the node, each of which then runs only while a state in that phase is
current; any other name is a flag, `in.flight.enabled.<name>`, that a calc reads. A flag nothing reads is an error,
since it is most likely an instance's name misspelled.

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
