# Control

A system of nodes, written down as text and generated as C++ ahead of time. Each node's calcs and the fields
they write, the messages nodes send one another, the telemetry each sends the ground, the commands each takes and
the state machines it runs are declared in small YAML files. A generator, `ctrlgen`, checks the whole system at once and writes the C++
that holds and moves it, so a misspelt field, a type two nodes disagree on or a message nobody can tell apart is
a build error, never a surprise on a running node.

```
Rocket_manifest.yaml ─► Fc/Fc_node.yaml ─► share/Fc_to_Pyro_share.yaml ...  ──►  ctrlgen  ──►  demo/calc/Pid.h, demo/fc1/State.h, ...
  node Motor ──► motor1, motor2        each file found by the name that names it    (C#)      an exe per node: fc1, motor1 ...
```

Every frame on the wire, a message between nodes or telemetry to the ground, is Nighthawk's telemetry frame:
a 52-byte header carrying the schema's MD5 and a fragment of the schema itself, so [`tools/decode.py`](tools/decode.py)
reads any of them knowing nothing in advance. Commands are Nighthawk's command frame, and a node's console
reaches the ground as Nighthawk's console frame.

## Try it

```
./test.sh                          # the generator's tests, a build, the C++ tests and the demo's flight
build/exe/Linux/Demo/Demo          # fly the demo in one process, on simulated time
tools/scripts/demo_udp.sh          # fly it as an exe per node over UDP, on multicast kept to this host
tools/scripts/demo_udp.sh 8 --decode   # with decode.py listening beside the ground
```

`./build.sh` builds with [UBuild](https://github.com/toddsharpe/UBuild), fetching a release into `build/` when no
checkout sits beside this one. It needs g++ with C++20, the .NET 10 SDK with runtime 10.0.15 (SDK 10.0.115 or later) and zlib's headers; the tools need
Python 3, and Graphviz draws each machine as a PDF when it is installed.

## A model

Each file is `<kind>/<name>_<kind>.yaml` under the configs, or in `<Node>/` when one node owns it, found by the name
another file gives it, starting from the vehicle's manifest; ctrlgen never looks through a directory. A file imports what declares the names it uses.

```yaml
# svc/services_svc.yaml
services:
  - { name: Links, address: 239.255.47.1, port: 47200 }
  - { name: Telemetry, address: 239.255.47.2, port: 47201 }
  - { name: Commands, address: 239.255.47.3, port: 47202 }

# Fc/Pid_calc.yaml: a recipe, its ports by its own names
name: Pid
params: [{ name: Kp, type: f32 }]
inputs:
  - { name: Setpoint, type: f32 }
  - { name: Measurement, type: f32 }
outputs: [{ name: Command, type: f32 }]
state: [{ name: Integral, type: f32 }]

# Fc/Fc_node.yaml: every config it has, by name, and the calcs it instances, in order, each port bound to a field
name: Fc
rate: 100Hz
imports: [Rocket_const]
commands: FcCommands
machines: [Flight]
telemetry: [FcTelemetry]
share_tx: [Fc_to_Pyro]
share_rx: [Pyro_to_Fc]
calcs:
  - calc: Pid
    name: PitchPid
    bind: { Kp: PidKp, Setpoint: Gnc.Target.Pitch, Measurement: Nav.Angle.Pitch, Command: Gnc.Gimbal.Pitch }
  - calc: Pid
    name: YawPid
    bind: { Kp: PidKp, Setpoint: Gnc.Target.Yaw, Measurement: Nav.Angle.Yaw, Command: Gnc.Gimbal.Yaw }

# const/Rocket_const.yaml and struct/Axes_struct.yaml: a value named once, and a type of the model's
constants:
  PidKp: 1.0

name: Axes
members: [{ name: Pitch, type: f32 }, { name: Yaw, type: f32 }]

# Fc/FcTelemetry_telem.yaml: every 100 ms, each device by its name and type, so the file alone says what its frame is
name: FcTelemetry
imports: [services_svc, Pyro_node]
period: 100ms
service: Telemetry
devices:
  - { name: Gnc.Gimbal.Pitch, type: f32 }
  - { name: pyro1.Seq.CurrentState, type: Pyro.Seq_State }

# share/Fc_to_Pyro_share.yaml: every 20 ms, from Fc to Pyro as its name says, alike a telemetry's file, and shared, so in share/
name: Fc_to_Pyro
imports: [services_svc, Fc_node]
period: 20ms
service: Links
devices:
  - { name: Flight.CurrentState, type: Fc.Flight_State }

# Fc/FcCommands_cmd.yaml, which Fc_node.yaml names as its commands
name: FcCommands
imports: [services_svc]
service: Commands
commands: [{ name: Cmd.Arm, type: bool }]
```

Each calc's `Run`, and its `Init` when it has one, is the only hand-written code, written once however many
instances run it. It gets references to exactly what its file declares, by its own names, and each instance's
generated `RunPitchPid` binds them to the fields that instance is wired to. A calc's params are its template
argument, constant where it compiles, so an instance with no integral gain compiles none:

```cpp
template <Demo::Calc::Pid::Params param>
void Demo::Calc::Pid::Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)
{
	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
		...
}
```

`in` is read-only and `out` holds only the instance's own fields, so every field has one writer: a calc instance,
a message or a machine. A rename that misses a wire fails at that wire, in ctrlgen or the compiler. See
[docs/](docs/README.md).

A telemetry, share, commands block or calc stands alone: its file types everything it names and imports what declares
those types, so `ctrlgen demo/configs/Fc/FcTelemetry_telem.yaml -o out -n Demo` renders its header, the frame's
schema, hash, size and a struct of its fields, with no manifest in view; ctrlgen on a node file renders each file the
node names. Each node sending it must hold each field it names, with
the type it gives.

## Layout

| | |
|---|---|
| [docs/](docs/README.md) | the model format, the generator, the frames, state machines, the runtime and the demo |
| [src/control/](src/control) | the portable runtime: wire packing, frames, commands, and the node and run loops |
| [src/sim/](src/sim) | what only a simulation uses: the in-process bus and simulated time |
| [demo/](demo) | the demo: its configs and calcs, a folder per node with its own calcs' code, the code they share, its program header and its transcript |
| [src/platform/Linux/](src/platform/Linux) | the Linux platform: its clock, console and stop, the UDP link, `main`, and the host tests with their configs |
| [tools/ctrlgen/](tools/ctrlgen) | the generator, in C# |
| [tools/ctrlgen.tests/](tools/ctrlgen.tests) | the generator's tests |
| [tools/](tools) | `decode.py`, `command.py`, `manifest.py`, which writes an exe's recipe per node of the vehicle, and the scripts the build and demo run |
| `Env_build.json`, [exes/](exes) | the UBuild recipes, each node's written from the manifest |
