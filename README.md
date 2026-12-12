# Control

A vehicle's nodes described in YAML: the calcs each runs, the state machines that sequence them, the shares nodes
send each other, the telemetry they send whatever listens and the commands they take. `ctrlgen` checks the whole vehicle
at once and generates the C++ that holds it and the data saying how it moves, which the runtime's templates turn
into code as the program compiles, so a misspelt field or two nodes disagreeing on a type fails the build. Every frame carries its schema, so [`tools/decode.py`](tools/decode.py) reads any of them from the
frame alone.

## Overview

```mermaid
flowchart LR
  telem["telem<br>*_telem.yaml"] --> ctrlgen(["ctrlgen"])
  node["node<br>*_node.yaml"] --> ctrlgen
  manifest["vehicle manifest<br>*_manifest.yaml"] --> ctrlgen
  ctrlgen -- ".h / .cpp" --> build["build system"]
  build --> fc1["fc1.elf"] & fc_gnc1["fc_gnc1.elf"] & pyro1["pyro1.elf"] & motor1["motor1.elf"] & motor2["motor2.elf"] & pad1["pad1.elf"]
```

```
./build.sh                             # generate the vehicle's model, then build the demo and an exe per node
./test.sh                              # ctrlgen's tests, the build, the C++ tests and the demo's flight
build/exe/Linux/Demo/Demo              # fly the demo in one process, on simulated time
tools/scripts/demo_udp.sh 8 --decode   # fly it as an exe per node over UDP, decode.py listening
```

The build needs GNU make, g++ with C++20, Python 3, the .NET 10 SDK (10.0.115 or later) and zlib's headers.
[Releases](https://github.com/toddsharpe/Control/releases) carry ctrlgen as one native executable per platform,
about 2 MB to download, that needs no .NET.

## Invoking ctrlgen

ctrlgen reads the file it is given and only what that file names, each at the path its kind and name fix.

```
ctrlgen src_demo/nodes/fc/telem/fc_telemetry_telem.yaml -o out -n demo   # one file
ctrlgen src_demo/nodes/fc/fc_node.yaml -o out -n demo                   # a node
ctrlgen src_demo/rocket_manifest.yaml -o out -n demo                    # the whole vehicle
```

| Given | Writes |
|---|---|
| a telemetry, share, commands block or calc | its header alone, `out/demo/message/fc_telemetry.h`, the same one the whole vehicle writes |
| a node file | the header of each telemetry, share, commands block and calc the node and its tasks name |
| the manifest | every physical node's code, every header, `model.json` and a diagram per machine |

`-n` names the C++ namespace, and the manifest's vehicle name when left out. `--lang cpp` picks the language,
`ctrlgen --budget <file>` works out, from any of the three, the link budget of each service whose entry names a
`limit`: `show`, or the bits per second it carries at most, which the vehicle's build checks once every node has
built. `ctrlgen --schemas <dir>` writes a JSON Schema per kind of file for an editor, and `ctrlgen --version` says
which release it is.

## Model

A node's files sit in `nodes/<node>/<kind>/`, and what several nodes share in `calc/`, `imports/` and `svc/`. A file
imports what declares the names it uses.

```yaml
# svc/services_svc.yaml
services:
  - { name: telem_general, address: 239.255.47.2, port: 47201, limit: show }   # report its link budget
  - { name: fc1_to_pyro1, address: 239.255.48.5, port: 47304 }   # every share from fc1 to pyro1, named for the two
  - { name: cmd_pad, address: 239.255.49.1, port: 47400 }
  - { name: fc_gnc1_to_fc1, shared: true }   # shared memory between two nodes on one machine, as a dual-core part's

# calc/Pid_calc.yaml: a recipe, its ports by its own names, which any node may instance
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

# nodes/fc/fc_node.yaml: what the node has, and its dispatch, the shares it takes, the machines and calcs it runs and what it sends, in order
name: fc
period: 10_000_000
tasks:
  - fc_ctrl
dispatch:
  - share_rx: { node: pyro1, share: pyro_to_fc }
  - share_rx: { node: fc_ctrl, share: fc_ctrl_to_fc }
  - share_rx: { node: fc_gnc1, share: fc_gnc_to_fc }
  - machine: flight
  - calc: Vehicle
  - share_tx: { node: pyro1, share: fc_to_pyro }
  - share_tx: { node: fc_ctrl, share: fc_to_fc_ctrl }
  - telemetry: fc_telemetry

# nodes/fc/task/fc_ctrl_task.yaml: a task fc1 runs beside it, a cycle at a time, as from a timer's interrupt
name: fc_ctrl
imports:
  - rocket_const
period: 1_000_000
dispatch:
  - share_rx: { node: fc, share: fc_to_fc_ctrl }
  - calc: Pid
    name: PitchPid
    bind:
      Kp: PidKp
      Kd: PidKd
      Limit: GimbalLimit
      Active: flight.enabled.Guide
      Setpoint: fc_gnc1.gnc.target.pitch
      Measurement: fc_gnc1.nav.angle.pitch
      Rate: fc_gnc1.nav.rate.pitch
      Command: gnc.gimbal.pitch
  - calc: Pid
    name: YawPid
    bind: { Kp: PidKp, Kd: PidKd, Limit: GimbalLimit, Active: flight.enabled.Guide, Setpoint: fc_gnc1.gnc.target.yaw, Measurement: fc_gnc1.nav.angle.yaw, Rate: fc_gnc1.nav.rate.yaw, Command: gnc.gimbal.yaw }
  - share_tx: { node: fc, share: fc_ctrl_to_fc }

# imports/rocket_const.yaml and imports/axes_struct.yaml: a value named once, and a type of the model's
constants:
  PidKp: 1.0

name: axes
members:
  - { name: pitch, type: f32 }
  - { name: yaw, type: f32 }

# nodes/fc/telem/fc_telemetry_telem.yaml: every 100 ms, each field by its name and type
name: fc_telemetry
imports:
  - services_svc
  - pyro_node
period: 100_000_000
service: telem_general
devices:
  - { name: gnc.gimbal.pitch, type: f32 }
  - { name: pyro1.seq.current_state, type: pyro.seq_State }

# nodes/fc/share/fc_to_fc_ctrl_share.yaml: from fc to its task fc_ctrl, on fc1_to_fc_ctrl, shared memory as if fc_ctrl were another node, so through a triple buffer, every 10 ms
name: fc_to_fc_ctrl
imports:
  - axes_struct
period: 10_000_000
devices:
  - { name: fc_gnc1.nav.angle, type: axes }
  - { name: flight.enabled.Guide, type: bool }

# imports/fc_gnc_to_fc_share.yaml: from fc_gnc to fc, two cores of one machine, through shared memory, fc_gnc1_to_fc1
name: fc_gnc_to_fc
imports:
  - axes_struct
period: 10_000_000
devices:
  - { name: nav.angle, type: axes }
  - { name: gnc.target, type: axes }

# imports/fc_to_pyro_share.yaml: every 20 ms, from fc to pyro as its name says, on the service named for the two, fc1_to_pyro1
name: fc_to_pyro
imports:
  - fc_node
period: 20_000_000
devices:
  - { name: flight.current_state, type: fc.flight_State }

# nodes/pad/cmd/pad_commands_cmd.yaml: what the operator sets on the pad, which counts down and tells fc1 to light the engine, and the group they go on
name: pad_commands
service: cmd_pad
commands:
  - { name: cmd.arm, type: bool }
  - { name: cmd.launch, type: bool }

# rocket_manifest.yaml: the physical nodes, each a node and its own name
vehicle: rocket
nodes:
  - node: fc
    name: fc1
  - node: pad
    name: pad1
```

### A calc

A calc's `Run` is the only hand-written code, `calc/Pid.cpp` beside its file, written once however many instances
run it. ctrlgen gives it references to exactly the ports its file declares, read-only for inputs, and its params as
a template argument, constant where it compiles:

```cpp
// calc/Pid.cpp
template <demo::Calc::Pid::Params param>
void demo::Calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
{
	if (!in.Active)
	{
		self.Integral = 0.0f;
		out.Command = 0.0f;
		return;
	}

	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
	{
		self.Integral += error * cycle.Dt();
		command += param.Ki * self.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}
```

Each instance's ports are wired to the node's or task's fields once, as the program compiles, by its generated
`Views`, which lists a wire per reference, and a step of the node's dispatch names the calc, its params and the
views it runs on:

```cpp
// build/gen/demo/fc1/fc_ctrl/Calcs.h
struct Views
{
	::demo::Calc::Pid::Inputs PitchPid_in;
	::demo::Calc::Pid::Outputs PitchPid_out;
	...
	using wires_t = Control::Wires<
		Control::At<&Inputs::flight, &Inputs::flight_t::enabled, &Inputs::flight_t::enabled_t::Guide>,
		Control::At<&Inputs::fc_gnc1, &Inputs::fc_gnc1_t::gnc, &Inputs::fc_gnc1_t::gnc_t::target, &::demo::axes::pitch>,
		...
		Control::At<&State::gnc, &State::gnc_t::gimbal, &State::gnc_t::gimbal_t::pitch>,
		...
	>;
};

// build/gen/demo/fc1/fc_ctrl/Task.h
Control::Step<Control::With<::demo::Calc::Pid, ::demo::Calc::Pid::Params{ 1.0f, 0.0f, 0.6f, 5.0f }>, &Views::PitchPid_in, &Views::PitchPid_out, &Memory::PitchPid>,
```

Generated headers spell every name in full, `::demo::fc1::fc_ctrl::Inputs::flight`, which these examples shorten.

### Data, not code

ctrlgen generates no function but a calc's declarations, which its author defines: every generated header is types,
constants and lists of them. The runtime's templates in [src_demo/runtime](src_demo/runtime) turn those lists into
the code that binds, runs, packs and receives as the program compiles, so each call is direct, each offset is a
constant and a wire to a field of the wrong type does not compile ([docs/Runtime.md](docs/Runtime.md#generated-data)).

### A node's cycle

A node's generated `run_t` lists its dispatch, each calc gated by its machine's phase where one names it. Every
step is a calc and the views it runs on: a machine steps on its own `Inputs` and `Outputs`, as a calc does, a
gate is read through its machine's outputs, and a message is taken or sent by a calc of the runtime's, on a view
of its own:

```cpp
// build/gen/demo/fc1/Node.h
using run_t = Control::Steps<
	Control::Step<Control::Take<::demo::Message::motor_to_fc>, &Views::motor1_motor_to_fc_out, &Inbox::motor1_motor_to_fc>,
	...
	Control::Step<Control::With<::demo::Calc::Fresh, ::demo::Calc::Fresh::Params{ 1000000000LL }>, &Views::PadLink_in, &Views::PadLink_out>,
	Control::Step<Control::Machine<::demo::fc1::flight>, &Views::flight_in, &Views::flight_out>,
	Control::Step<::demo::Calc::Vehicle, &Views::Vehicle_in, &Views::Vehicle_out>,
	Control::Gated<&Views::flight_out, 6, Control::Step<::demo::Calc::LiftoffDetect, &Views::LiftoffDetect_in, &Views::LiftoffDetect_out>>,
	...
	Control::Step<Control::Send<::demo::fc1::fc_telemetry>, &Views::fc_telemetry_in, Control::FRAME<::demo::Service::telem_general>>,
	...
>;
```

### A task

A task's generated `Task` lists the same: a step taking the newest of what its node published, its dispatch, and a
step publishing what its node takes on each share's period, each share a triple buffer the platform gives, so
whatever the platform drives it with can run it. Each side publishes a share from its `Inputs` and takes it into
its `Outputs`, as a calc reads and writes, the slot stamped when it was published and counted in by a receipt as a
frame is:

```cpp
demo::fc1::Links<Control::Stm32h7::TripleBuffer> links;            // a triple buffer per share between them
auto fc1 = Control::MakeNode<demo::fc1::Node>(transport, links);
auto ctrl = Control::MakeTask<demo::fc1::fc_ctrl::Task>(links);

extern "C" void TIM2_IRQHandler()                                  // at 1 kHz, fc_ctrl::Task::PERIOD
{
	TIM2->SR = 0;
	ctrl.Cycle(now);
}
```

```cpp
// build/gen/demo/fc1/fc_ctrl/Task.h
using run_t = Control::Steps<
	Control::Step<Control::Take<::demo::Message::fc_to_fc_ctrl>, &Views::fc1_fc_to_fc_ctrl_out, Control::LINK<::demo::Message::fc_to_fc_ctrl>>,
	Control::Step<Control::With<::demo::Calc::Pid, ::demo::Calc::Pid::Params{ 1.0f, 0.0f, 0.6f, 5.0f }>, &Views::PitchPid_in, &Views::PitchPid_out, &Memory::PitchPid>,
	Control::Step<Control::With<::demo::Calc::Pid, ::demo::Calc::Pid::Params{ 1.0f, 0.0f, 0.6f, 5.0f }>, &Views::YawPid_in, &Views::YawPid_out, &Memory::YawPid>,
	Control::Step<Control::Send<::demo::fc1::fc_ctrl::fc_ctrl_to_fc>, &Views::fc_ctrl_to_fc_in, Control::LINK<::demo::Message::fc_ctrl_to_fc>>
>;
```

### Telemetry

A telemetry's header comes from its file alone: the frame's schema, its MD5 and its size, the same whichever node
sends it.

```cpp
// build/gen/demo/message/fc_telemetry.h
struct fc_telemetry
{
	static constexpr const char* NAME = "fc_telemetry";
	static constexpr const char* SCHEMA_TEXT = "...;fc.flight_State:flight.current_state;meters:nav.altitude;axes:nav.angle;...";
	static constexpr Control::hash_t HASH = { 0xe3, 0x5d, 0x43, 0x3e, ... };
	static constexpr size_t SIZE = 162;
	static constexpr Control::nano_t PERIOD = 100000000;
	...
};
```

Its header also declares `Inputs`, a view of everything a sender packs it from, and `Outputs`, a view of everything a
receiver unpacks it into, a field per part in the frame's order, which each node's `Views` binds once to its fields
as `<Name>_in` and `<sender>_<Name>_out`, as a calc instance's are. Its `send_t` lists where each part starts in the
frame, at the offsets ctrlgen worked out, a bool a bit among the frame's last bytes:

```cpp
// build/gen/demo/message/fc_telemetry.h
using send_t = Control::Parts<
	Control::Part<52, &Payload::flight, &Payload::flight_t::current_state>,
	Control::Part<56, &Payload::flight, &Payload::flight_t::current_phase>,
	Control::Part<60, &Payload::fc_gnc1, &Payload::fc_gnc1_t::nav, &Payload::fc_gnc1_t::nav_t::altitude>,
	...
	Control::Bit<160, 0, &Payload::flight, &Payload::flight_t::recovery, &Payload::flight_t::recovery_t::beacon>,
	...
>;
```

A sender's `Control::Send` step packs the frame from its `Inputs` by those parts and sends it on its cycles, and a
receiver's `Control::Take` step copies the newest frame held into its `Outputs`, the receipt counting it in among
them. A share with a task goes by the same two calcs and the same parts, through a triple buffer in place of a
frame:

```cpp
// src_demo/runtime/Message.h
template <Transport T_transport>
static void Run(const typename T_spec::Inputs& in, const port_t<T_transport>& port, const cycle_t& cycle)
{
	if (Due(in, cycle))
	{
		uint8_t frame[T_spec::SIZE];
		Pack<T_spec>(frame, in, cycle.now, cycle.count / T_spec::DIVIDER);
		port.transport.Send(port.service, frame, sizeof(frame));
	}
}
```

See [docs/](docs/README.md) for the full model format, the generator, frames, state machines and the runtime.

## Layout

| | |
|---|---|
| [docs/](docs/README.md) | the model format, the generator, the frames, state machines, the runtime and the demo |
| [src_demo/](src_demo) | the demo: its manifest, services, `imports/` and shared `calc/`, each calc's code beside its file |
| [src_demo/nodes/](src_demo/nodes) | a folder per node: its node file, and its own calcs, with their code, commands, machines, telemetry, tasks and the shares with them |
| [src_demo/runtime/](src_demo/runtime) | the portable runtime: wire packing, frames, commands, the node and task runners, the triple buffer's concept, the link splitting shared memory from sockets, and the run loops |
| [src_demo/platform/linux/](src_demo/platform/linux) | the Linux platform: its clock and stop, the UDP link, the shared-memory link, its triple buffer, `main`, which gives each task a thread, the simulated pyro board, and the host tests with their configs |
| [src_demo/platform/stm32h7/](src_demo/platform/stm32h7) | the STM32H7 platform: its triple buffer, for a task in a timer's interrupt, and its pyro board, empty until its drivers are written |
| [src_demo/sim/](src_demo/sim) | what only a simulation uses: the in-process bus and simulated time, the in-process flight, its program header and its transcript |
| [tools/ctrlgen/](tools/ctrlgen) | the generator, in C# |
| [tools/ctrlgen.tests/](tools/ctrlgen.tests) | the generator's tests and the golden list of everything it generates |
| [tools/schemas/](tools/schemas) | a JSON Schema per kind of file, for an editor |
| [tools/](tools) | `decode.py`, `command.py`, `golden.py`, and the scripts the build, demo and releases run |
| [src_demo/Makefile](src_demo/Makefile) | the demo's build: ctrlgen first, then the demo and an exe per node the manifest lists, into `build/`; `tests` adds the test model and the C++ tests |
