# Control

A system of nodes, written down as text and generated as C++ ahead of time. Each node's calcs and the fields
they write, the messages nodes send one another, the telemetry each sends the ground, the commands each takes and
the state machines it runs are declared in small text files. A generator, `ctrlgen`, checks the whole system at once and writes the C++
that holds and moves it, so a misspelt field, a type two nodes disagree on or a message nobody can tell apart is
a build error, never a surprise on a running node.

```
services.svc, fc.node, Nav.calc, FcTelemetry.telem, fc.cmd, fc.sm  ──►  ctrlgen  ──►  demo/calc/Nav.h, demo/fc/State.h, ...
motors.node.gen ──► motor1, motor2                                    (C#)      each calc's Run + runtime ──► a program
```

Every frame on the wire, a message between nodes or telemetry to the ground, is Nighthawk's telemetry frame:
a 52-byte header carrying the schema's MD5 and a fragment of the schema itself, so [`tools/decode.py`](tools/decode.py)
reads any of them knowing nothing in advance. Commands are Nighthawk's command frame.

## Try it

```
./test.sh                          # the generator's tests, a build, the C++ tests and the demo's flight
build/exe/Linux/Demo/Demo sim      # fly the demo in one process, on simulated time
tools/scripts/demo_udp.sh          # fly it as three processes over UDP, on multicast kept to this host
tools/scripts/demo_udp.sh 8 --decode   # with decode.py listening beside the ground
```

`./build.sh` builds with [UBuild](https://github.com/toddsharpe/UBuild), fetching a release into `build/` when no
checkout sits beside this one. It needs g++ with C++20, the .NET 10 SDK and zlib's headers; the tools need
Python 3, and Graphviz draws each machine as a PDF when it is installed.

## A model

```
# services.svc
service Links      239.255.47.1:47200
service Telemetry  239.255.47.2:47201
service Commands   239.255.47.3:47202

# fc.node: the calcs it runs, in order, and everything it sends
node fc 100Hz
telemetry FcTelemetry
share FcStatus
calc Vehicle
calc ApogeeDetect

# ApogeeDetect.calc: the fields it reads and the field it writes, which nothing else can
calc ApogeeDetect
input  f32   Nav.Velocity
output bool  Detect.Apogee

# FcTelemetry.telem: every 100 ms, each field written out
telemetry FcTelemetry 100_000_000ns
	Detect.Apogee
	pyro.Seq.CurrentState

# FcStatus.share: every 20 ms
share FcStatus -> pyro 20_000_000ns on Links
	Flight.CurrentState

# fc.cmd
commands fc on Commands
bool Cmd.Arm
```

Each calc's `Run` is the only hand-written code, and it gets references to exactly what its file declares,
nested as the names are dotted:

```cpp
void demo::calc::ApogeeDetect::Run(const Inputs& in, const Outputs& out, const control::cycle_t&)
{
	out.Detect.Apogee = in.Nav.Velocity < 0.0f;
}
```

`in` is read-only and `out` holds only the calc's own fields, so every field has one writer: a calc, a message
or a machine. A rename that misses a reader fails at that reader, in ctrlgen or the compiler. See
[docs/](docs/README.md).

## Layout

| | |
|---|---|
| [docs/](docs/README.md) | the model format, the generator, the frames, state machines, the runtime and the demo |
| [src/control/](src/control) | the portable runtime: wire packing, frames, commands, and the node and run loops |
| [src/sim/](src/sim) | what only a simulation uses: the in-process bus and simulated time |
| [demo/](demo) | the demo: its configs, a folder per node type with its calcs' code, the code they share, its program header and its transcript |
| [src/platform/Linux/](src/platform/Linux) | the Linux platform: its clock, console and stop, the UDP link, `main`, and the host tests with their configs |
| [tools/ctrlgen/](tools/ctrlgen) | the generator, in C# |
| [tools/ctrlgen.tests/](tools/ctrlgen.tests) | the generator's tests |
| [tools/](tools) | `decode.py`, `command.py`, and the scripts the build and demo run |
| `Env_build.json`, [exes/](exes) | the UBuild recipes |
