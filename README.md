# Control

A vehicle's nodes described in YAML: the blocks each runs, the state machines that sequence them, the alarms that
watch them, the shares nodes send each other, the telemetry they send whatever listens, the commands they take and
the console that carries what they print.
`ctrlgen` checks the whole vehicle at once and generates the C++ that holds and moves it, so a misspelt field or two
nodes disagreeing on a type fails the build. Every frame carries its schema, so
[`tools/decode.py`](tools/decode.py) reads any of them from the frame alone.

## Overview

```mermaid
flowchart LR
  manifest["vehicle manifest<br>*_manifest.yaml"] --> ctrlgen(["ctrlgen"])
  node["nodes<br>*_node.yaml"] --> ctrlgen
  rest["blocks, machines, alarms,<br>shares, telemetry, commands"] --> ctrlgen
  ctrlgen -- ".h / .cpp" --> build["build system"]
  code["block code<br>*.cpp"] --> build
  build --> pad1["pad1"] & s1["s1_fc, s1_gnc,<br>m1 to m9, fin1, fin2,<br>s1_mech, s1_afts"] & s2["s2_fc, s2_gnc, mvac,<br>s2_mech, s2_afts"] & sim1["sim1"]
```

```
./build.sh                              # generate each vehicle's model, then build an exe per node
./test.sh                               # ctrlgen's tests, then the build
python3 tools/fly.py                    # fly the Falcon 9: start every node, start the countdown, report the flight
tools/scripts/demo_udp.sh               # fly the small rocket: start its nodes, arm it and launch it
python3 tools/decode.py -n falcon --port 27201 --node m1   # read one node's telemetry off the wire, from the frames alone
python3 tools/command.py -n falcon pad1 cmd.start=true  # command a node as an operator
python3 tools/files.py                  # write out the files the rocket's nodes stream, and print their consoles
```

The build needs GNU make, g++ with C++20 and the .NET 11 SDK. The tools need Python 3.

## The two vehicles

Two vehicles are modelled here, each in its own folder with its own Makefile, built into its own namespace:
`build/gen/<namespace>` and `build/exe/<namespace>/<node>`. They share one runtime, [inc/runtime/](inc/runtime), and
one platform, [src/platform/](src/platform).

[src_demo/](src_demo), namespace `demo`, is a small rocket of six nodes: the flight computer `fc1` with its 1 kHz
control task, its guidance `fc_gnc1`, the pyro board `pyro1`, two gimbal motors and the pad. It is the shortest
whole example, and the one with a task, a radio link with a budget, and blocks a phase switches on and off.

[src_falcon/](src_falcon), namespace `falcon`, is a Falcon 9, scaled so the whole mission flies in about a minute
and a half: twenty-two nodes, each its own program, talking over UDP on the loopback and, between a stage's flight
computer and its guidance, over shared memory. The examples on this page and in [docs/](docs) are from it.

| Node | Physical nodes | What it does |
|---|---|---|
| `pad` | `pad1` | counts down, starts the engines, releases the hold-down clamps |
| `boost_fc` | `s1_fc` | sequences stage 1 from the pad to landed |
| `boost_gnc` | `s1_gnc` | stage 1's navigation, guidance and control, beside `s1_fc` on one computer |
| `merlin` | `m1` to `m9` | an engine controller each: start, run, shut down |
| `fin` | `fin1`, `fin2` | a grid fin controller each, two fins apiece |
| `boost_mech` | `s1_mech` | stage separation and the landing legs |
| `upper_fc` | `s2_fc` | sequences stage 2 to engine cutoff |
| `upper_gnc` | `s2_gnc` | stage 2's navigation, guidance and control, beside `s2_fc` |
| `merlin_vac` | `mvac` | stage 2's engine controller |
| `upper_mech` | `s2_mech` | fairing separation |
| `afts` | `s1_afts`, `s2_afts` | a flight termination system per stage |
| `sim` | `sim1` | the physics of both stages, reached only through each node's board |

```
$ python3 tools/fly.py
T+  0.05  pad: Liftoff
T+ 22.95  stage 1: Meco
T+ 24.05  sim: separated  s1 x=2100 z=2436 vx=307.7 vz=211.6  s2 x=2100 z=2436 vx=308.8 vz=212.2
T+ 26.05  stage 2: Burn
T+ 34.05  sim: fairing  s1 x=5115 z=4048 vx=299.5 vz=113.8  s2 x=5431 z=4143 vx=374.8 vz=127.7
T+ 69.85  stage 1: EntryBurn
T+ 82.25  stage 2: Orbit
T+ 85.25  stage 1: LandingBurn
T+ 92.55  stage 1: Landed
touchdown: 2.21 m/s down, 0.21 m/s across, 0.22 deg tilt, 17620 m downrange, 584 kg left, max q 2.9 kPa
stage 2: vx=1307.1 vz=-4.0 z=4562, 210 kg left, in orbit
```

## Invoking ctrlgen

ctrlgen reads a vehicle's manifest and everything the manifest reaches, each file at the path its kind and name fix.

```
tools/scripts/ctrlgen.sh src_falcon/falcon9_manifest.yaml -o build/gen -n falcon
```

| Option | Meaning |
|---|---|
| `-o`, `--out` | the directory the generated code goes in, under a folder named for the namespace |
| `-n`, `--namespace` | the C++ namespace of the generated code |
| `--service` | the service a share file rides, when the share is rendered alone |

| Writes | What |
|---|---|
| `svc/`, `imports/`, `share/`, `blocks/`, `nodes/<node>/` | a header per model file, at the file's own place in the model: `share/boost_to_merlin_share.yaml` is `share/boost_to_merlin_share.h` |
| `nodes/<node>/<node>_node.h` | a kind of node's own enums, and its machines' |
| `<node>/` | every physical node, a folder each: its state and dispatch in `<node>.h` and `<node>.cpp`, and its machines, alarms and tasks |
| `<node>/<machine>.dot`, `budget.txt` | a diagram per state machine, and the link budget of each service that names a `limit` |
| `<node>/node_graph.dot`, `node_state.txt`, `node_blocks.txt` | per node: its data graph, its fields with their types, and each block's inputs, state and outputs |
| `<node>/node_commands.txt` | per node: each command with its type, and the service they arrive on |
| `node_ids.txt` | every member of the `node_id` enum with its id, which the tools name a frame's sender by |

### One file alone

Given any other file of a model, ctrlgen renders that one file as one header, reading only the files it reaches.
The model's folder is the nearest one above the file that holds a manifest. Without `-o` the header is printed;
with it, it is written where the vehicle's build puts it, and nothing else is touched.

```
tools/scripts/ctrlgen.sh src_falcon/svc/services_svc.yaml -n falcon
tools/scripts/ctrlgen.sh src_falcon/share/boost_to_merlin_share.yaml --service s1_fc_to_m1 -n falcon -o build/gen
```

A share's file does not name the service it rides, since that is named for the two physical nodes, so a share
rendered alone is told one with `--service`. The service says whether the share goes by socket or through shared
memory, and its header names the runtime's sender and receiver for that kind.

The header is the one the vehicle's build writes, byte for byte: a vehicle is each of its files rendered this way,
and the code of each physical node on top, which names the header and gives it what only a node knows.

The header sits under the namespace's folder where its file sits in the model, with the same name:
`src_falcon/nodes/merlin/telem/merlin_telemetry_telem.yaml` renders
`build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h`.

| File | Renders |
|---|---|
| `<name>_svc.yaml` | a namespace of constants, an endpoint for each service with an address and the name of each shared-memory one |
| `<name>_const.yaml` | a namespace of constants, a whole number an `int64_t`, any other number a `double`, a flag a `bool` |
| `<name>_type.yaml`, `<name>_enum.yaml` | its typedefs, or its enum |
| `<name>_telem.yaml` | its frames and how they are packed, and the name of the runtime's block that sends them, which is given its sender's id |
| `<name>_share.yaml` | its frame and how it is packed and unpacked, and the names of the runtime's sender and receiver, which are given the sender's id and the service |
| `<Name>_block.yaml` | the block's views and params, for its hand-written code |

A telemetry or share kept in a node's folder is in that node's namespace. A state machine and an alarms file do not render alone yet,
since each takes part of its shape from the node that runs it; they render with the vehicle, as a node and a task do.
A commands file renders nothing of its own, since one block of the runtime takes every node's commands. ctrlgen says so when given one of these.

It works in twelve passes. Each reports every error it finds as `file:line: error: message`, and the run stops after
the first pass that found any. A generated file whose content has not changed is left alone, so only what depends on
a change recompiles, and a file ctrlgen generated before and no longer does is removed.

## Model

A node's files sit in `nodes/<node>/<kind>/`, and what several nodes share in `blocks/`, `share/`, `sm/`, `svc/` and
`imports/`. A file imports what declares the names it uses.

```yaml
# svc/services_svc.yaml
services:
  - { name: telem_general, address: 239.255.47.2, port: 27201, limit: show }   # report its link budget
  - { name: s1_fc_to_m1, address: 239.255.48.7, port: 27307 }   # every share from s1_fc to m1, named for the two
  - { name: cmd_pad, address: 239.255.49.1, port: 27401 }
  - { name: s1_fc_to_s1_gnc, shared: true }   # shared memory, between two programs on one computer

# blocks/Pid_block.yaml: a recipe, its ports by its own names, which any node may instance
name: Pid
params:
  - { name: Kp, type: f32 }
  - { name: Ki, type: f32, default: 0 }
  - { name: Kd, type: f32 }
  - { name: Limit, type: f32 }
  - { name: Period, type: i64 }
inputs:
  - { name: Active, type: bool }
  - { name: Setpoint, type: f32 }
  - { name: Measurement, type: f32 }
  - { name: Rate, type: f32 }
outputs:
  - { name: Command, type: f32 }
state:
  - { name: Integral, type: f32 }

# nodes/boost_gnc/boost_gnc_node.yaml: the commands and shares it takes, its dispatch, every block it runs each cycle in order, and what it sends
name: boost_gnc
imports:
  - falcon_const
cycle:
  period: 10_000_000
commands: boost_gnc_commands
share_rx:
  - { node: s1_fc, share: boost_fc_to_gnc }
dispatch:
  - block: GncRead
  - block: BoostGuide
  - block: Pid
    name: GimbalPid
    bind:
      Kp: GimbalKp
      Kd: GimbalKd
      Limit: GimbalLimit
      Period: period
      Active: guide.burn
      Setpoint: guide.pitch
      Measurement: nav.pitch
      Rate: nav.rate
      Command: ctrl.gimbal
  - block: GncWrite
    bind:
      Rcs: ctrl.rcs
share_tx:
  - { node: s1_fc, share: boost_gnc_to_fc }
telemetry:
  - boost_gnc_telemetry

# imports/falcon_const.yaml and imports/units_type.yaml: a value named once, and a type of the model's
constants:
  GimbalKp: 0.7

types:
  meters: f32

# nodes/merlin/telem/merlin_telemetry_telem.yaml: every 100 ms, each field by its name and type
name: merlin_telemetry
imports:
  - services_svc
  - falcon_const
  - merlin_node
period: TelemetryPeriod
service: telem_general
devices:
  - { name: engine.current_state, type: merlin.engine_State }
  - { name: chamber.pressure, type: f32 }

# share/boost_fc_to_gnc_share.yaml: from s1_fc to s1_gnc, on s1_fc_to_s1_gnc, through a triple buffer, every 10 ms
name: boost_fc_to_gnc
period: 10_000_000
devices:
  - { name: flight.enabled.ascent, type: bool }
  - { name: flight.enabled.landing, type: bool }

# share/merlin_to_boost_share.yaml: every 10 ms, from each merlin to s1_fc, on the service named for the two, m1_to_s1_fc
name: merlin_to_boost
imports:
  - merlin_node
period: 10_000_000
devices:
  - { name: engine.current_state, type: merlin.engine_State }
  - { name: chamber.pressure, type: f32 }

# nodes/pad/commands/pad_commands.yaml: what the operator sets on the pad, and the service they arrive on
name: pad_commands
imports:
  - services_svc
service: cmd_pad
commands:
  - { name: cmd.start, type: bool }

# nodes/afts/alarms/afts_alarms.yaml: a bool per alarm, true while its conditions hold
name: afts_alarms
alarms:
  - name: falling
    when_all:
      - { value1: nav.climb, op: lt, value2: FallRate, persistence: 20 }

# falcon9_manifest.yaml: the physical nodes, each a node and its own name
vehicle: falcon9
nodes:
  - { node: boost_fc, name: s1_fc }
  - { node: boost_gnc, name: s1_gnc }
  - { node: merlin, name: m4 }

# imports/node_id_enum.yaml: every node the vehicle may have, each one's place here the id its frames carry
name: node_id
members:
  - pad1
  - s1_fc
  - s1_gnc
```

### A block

A block's `Init` and `Run` are the only hand-written code, `blocks/Pid.cpp` beside its file, written once however
many instances run it. ctrlgen gives it references to exactly the ports its file declares, read-only for inputs, and
its params as a template argument, constant where it compiles:

```cpp
// blocks/Pid.cpp
template <falcon::Block::Pid::Params param>
void falcon::Block::Pid::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Active)
	{
		out.Integral = 0.0f;
		out.Command = 0.0f;
		return;
	}

	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
	{
		out.Integral += error * (static_cast<float>(param.Period) / Control::SECOND);
		command += param.Ki * out.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}
```

Each instance's ports are wired to the node's fields as the node compiles, in its generated `views`, a constant, and
the dispatch runs it on them with its params:

```cpp
// build/gen/falcon/s1_gnc/s1_gnc.cpp
constinit const falcon::s1_gnc::Views falcon::s1_gnc::Node::views =
{
	...
	.GimbalPid_in{ state.guide.burn, state.guide.pitch, state.nav.pitch, state.nav.rate },
	.GimbalPid_out{ state.ctrl.gimbal_ctrl, state.GimbalPid.Integral },
	...

::falcon::Block::Pid::Run<::falcon::Block::Pid::Params{ 0.7f, 0.0f, 0.45f, 5.0f, 10000000LL }>(views.GimbalPid_in, views.GimbalPid_out);
```

### A node's cycle

A node's generated `Dispatch` runs its `Cycle` block, its commands, the shares it takes, its dispatch list and then
what it sends, one call per block. Every block, generated or hand-written, has the same shape and reaches the node's
fields only through its two views. A `Mux` after a block lets the operator override what it wrote, and a block a
machine's phase names runs only while that phase is on:

```cpp
// build/gen/falcon/m1/m1.cpp
void falcon::m1::Node::Dispatch()
{
	::falcon::Block::Cycle::Run<::falcon::Block::Cycle::Params{ false, 10000000LL }>(views.Cycle_in, views.Cycle_out);
	...
	::Control::Commands::Run<::Control::Commands::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::cmd_merlin, 216 }>(views.Commands_in, views.Commands_out);
	::falcon::Share::boost_to_merlin::Rx::Run<::falcon::Share::boost_to_merlin::Rx::Params{ static_cast<Control::node_id_t>(::falcon::node_id::s1_fc), ::falcon::Service::s1_fc_to_m1 }>(views.Rx_s1_fc_boost_to_merlin_in, views.Rx_s1_fc_boost_to_merlin_out);
	::falcon::m1::engine::Run(views.engine_in, views.engine_out);
	...
	::falcon::Block::EngineRead::Run(views.EngineRead_in, views.EngineRead_out);
	::falcon::Block::Mux<float>::Run(views.chamber_pressure_mux_in, views.chamber_pressure_mux_out);
	...
	::falcon::Block::EngineWrite::Run(views.EngineWrite_in, views.EngineWrite_out);
	::falcon::Share::merlin_to_boost::Tx::Run<::falcon::Share::merlin_to_boost::Tx::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::m1_to_s1_fc }>(views.Tx_s1_fc_merlin_to_boost_in, views.Tx_s1_fc_merlin_to_boost_out);
	::falcon::merlin::Telemetry::merlin_telemetry::Run<::falcon::merlin::Telemetry::merlin_telemetry::Params{ ::falcon::m1::NODE_ID }>(views.Tx_merlin_telemetry_in, views.Tx_merlin_telemetry_out);
}
```

A share and a telemetry are each one block for every node that runs them: the runtime's sender or receiver,
compiled for the frame their file renders once. The node gives each what only it knows, as a block's params: its
own id to what it sends, and to a share the sender's id and the service, which is named for the two physical nodes.

### Two programs on one computer

A stage's flight computer and its guidance are two nodes, so two programs, on the two cores of one computer. Their
shares go on a `shared: true` service: a triple buffer in memory both programs map, with no socket. The header of a
share that rides one names the runtime's sender and receiver for the buffer, `Control::Shared`, where another
share's names the ones for a socket, `Control::Share`. Each end opens the buffer by the service's name, and the
receiver takes the newest frame whenever it runs:

```cpp
// build/gen/falcon/svc/services_svc.h
inline constexpr char s1_fc_to_s1_gnc[] = "falcon.s1_fc_to_s1_gnc";

// build/gen/falcon/share/boost_fc_to_gnc_share.h
using boost_fc_to_gnc = Control::Shared<::falcon::Message::boost_fc_to_gnc>;

// inc/runtime/Share.h
struct Rx
{
	...
	template <Params param>
	static bool Init(const Inputs&, const Outputs&)
	{
		RET_IF_NOT(link<param.Service>.Init(param.Service), false);
		link<param.Service>.Take();
		return true;
	}

	template <Params param>
	static void Run(const Inputs& in, const Outputs& out)
	{
		if (link<param.Service>.Take())
		{
			const uint8_t* const frame = link<param.Service>.Front().bytes;
			M::Unpack(&frame[HEADER_SIZE], out);
			out.Receipt.stamp = GetStamp(frame);
			out.Receipt.count++;
			...
};

// build/gen/falcon/s1_gnc/s1_gnc.cpp
::falcon::Share::boost_fc_to_gnc::Rx::Run<::falcon::Share::boost_fc_to_gnc::Rx::Params{ ::falcon::Service::s1_fc_to_s1_gnc }>(views.Rx_s1_fc_boost_fc_to_gnc_in, views.Rx_s1_fc_boost_fc_to_gnc_out);
```

### Boards and the sim

A node reaches its hardware through its board, an interface its read and write blocks call and each platform
defines. On Linux every board exchanges datagrams with the `sim` node, whose own board is the other end of all of
them, so the simulated rocket is reached only by board reads and writes:

```cpp
// blocks/engine/EngineRead.cpp
void falcon::Block::EngineRead::Run(const Inputs&, const Outputs& out)
{
	falcon::EngineBoard::Inputs read;
	if (!falcon::EngineBoard::Read(read))
		return;

	out.chamber.pressure = read.pressure;
	out.gimbal.position = read.gimbal;
}

// src/platform/linux/boards/falcon/Engine.cpp
bool falcon::EngineBoard::Read(Inputs& in)
{
	return Control::Linux::SimLink::Receive(in);
}
```

### Telemetry

A telemetry file renders to one header, the same whichever node sends it. It holds the frame, which is its schema,
MD5 and size:

```cpp
// build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h
struct merlin_telemetry
{
	static constexpr const char* NAME = "merlin_telemetry";
	static constexpr const char* SCHEMA_TEXT = "...;merlin.engine_State:engine.current_state;f32:chamber.pressure;...";
	static constexpr Control::hash_t HASH = { 0xe3, 0x13, 0xb1, 0xd7, ... };
	static constexpr size_t SIZE = 177;
	static constexpr Control::nano_t PERIOD = 100000000;
	...
};
```

It holds how the frame is packed too, from the sender's fields at the offsets ctrlgen worked out, each counted from
the end of the frame's header:

```cpp
struct merlin_telemetry
{
	...
	[[gnu::always_inline]] static void Pack(uint8_t* const payload, const Sent& in)
	{
		Control::Put(&payload[0], in.engine.current_state);
		Control::Put(&payload[4], in.chamber.pressure);
		Control::Put(&payload[8], in.chamber.pressure_ctrl);
		...
	}
};
```

The block that sends it is the runtime's, `Control::Telemetry`, written once for every telemetry and compiled for
this one's frame, with the packing placed in it as if it were written there. The node that runs it gives its id as
the block's param, so nine Merlins share this one:

```cpp
// build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h
using merlin_telemetry = Control::Telemetry<::falcon::merlin::Message::merlin_telemetry>;

// inc/runtime/Telemetry.h
template <Params param>
static void Run(const Inputs& in, const Outputs&)
{
	if (in.CycleTime % M::PERIOD != M::PHASE)
		return;
	...
	frame_t<M::SIZE> frame;
	WriteHeader(frame.bytes, SPEC<param>, in.CycleTime, in.CycleTime / M::PERIOD);
	M::Pack(&frame.bytes[HEADER_SIZE], in);
	udp<param>.Write(frame.bytes, sizeof(frame.bytes));
}
```

A share is the same frame with a receiver in the model, which unpacks it into its own fields and keeps a receipt:

```cpp
// build/gen/falcon/share/merlin_to_boost_share.h
[[gnu::always_inline]] static void Unpack(const uint8_t* const payload, const Taken& out)
{
	Control::Get(&payload[0], out.engine.current_state);
	Control::Get(&payload[4], out.chamber.pressure);
	Control::Get(&payload[8], out.engine.ready);
	Control::Get(&payload[9], out.chamber.ok);
}

// inc/runtime/Share.h
M::Unpack(&frame.bytes[HEADER_SIZE], out);
out.Receipt.stamp = GetStamp(frame.bytes);
```

See [docs/](docs) for a page on each part: the [vehicle](docs/Vehicle.md), a [node](docs/Node.md),
[blocks](docs/Blocks.md), [commanding](docs/Commanding.md), [shares](docs/Share.md),
[telemetry](docs/Telemetry.md), the [console](docs/Console.md), [state machines](docs/StateMachine.md),
[alarms](docs/Alarms.md) and the [platform and boards](docs/Platform.md).

## Layout

| | |
|---|---|
| [docs/](docs) | a page per part of the model: what it does, in what order, and the YAML and generated C++ |
| [src_demo/](src_demo) | the small rocket: its model and blocks, laid out as `src_falcon` is |
| [src_falcon/](src_falcon) | the Falcon 9: its manifest, services, `imports/`, shared `share/`, `sm/` and `blocks/`, each block's code beside its file |
| [src_falcon/nodes/](src_falcon/nodes) | a folder per node: its node file, and its own blocks, with their code, commands, alarms, machines and telemetry |
| [src_falcon/boards/](src_falcon/boards) | each kind of board's interface: what its node reads and drives |
| [inc/runtime/](inc/runtime) | the portable runtime both vehicles use, sixteen headers: wire packing, frames, frames of several samples, what sends a telemetry and what sends and takes a share, commands, file streams, the console and what is printed to it, what every state machine and every alarm does, addresses, the list a block input may be, time, the error macro, and the platform's interface |
| [src/platform/linux/](src/platform/linux) | the Linux platform both vehicles use: its clock and stop, the UDP receiver and sender, its shared-memory triple buffer and `main`; each vehicle's boards in `boards/<namespace>/`, the rocket's simulated pyro board and the Falcon 9's links to its sim; and a second, small model in `tests/configs` |
| [src/platform/stm32h7/](src/platform/stm32h7) | the start of an STM32H7 platform: a triple buffer and an empty pyro board |
| [tools/ctrlgen/](tools/ctrlgen) | the generator, in C#, a numbered folder per pass |
| [tools/ctrlgen.tests/](tools/ctrlgen.tests) | the generator's tests, a model fixture and the generated code pinned against it |
| [tools/schemas/](tools/schemas) | a JSON Schema per kind of model file, for an editor to check a file as it is written |
| [tools/](tools) | `fly.py`, `decode.py`, `command.py`, `files.py`, and in `scripts/` what the build runs ctrlgen with and what flies the rocket |
| [src_falcon/Makefile](src_falcon/Makefile), [src_demo/Makefile](src_demo/Makefile) | each vehicle's build, alike but for the manifest and namespace: ctrlgen first, then an exe per node the manifest lists, into `build/exe/<namespace>` |
