# Control

A vehicle's nodes described in YAML: the blocks each runs, the state machines that sequence them, the alarms that
watch them, the shares nodes send each other, the telemetry they send whatever listens, and the commands they take.
`ctrlgen` checks the whole vehicle at once and generates the C++ that holds and moves it, so a misspelt field or two
nodes disagreeing on a type fails the build. Every frame carries its schema, so
[`tools/decode.py`](tools/decode.py) reads any of them from the frame alone.

```mermaid
flowchart LR
  manifest["vehicle manifest<br>*_manifest.yaml"] --> ctrlgen(["ctrlgen"])
  node["nodes<br>*_node.yaml"] --> ctrlgen
  rest["blocks, machines, alarms,<br>shares, telemetry, commands"] --> ctrlgen
  ctrlgen -- ".h / .cpp" --> build["make"]
  code["block code<br>*.cpp"] --> build
  build --> linux["Linux programs<br>pyro1, pyro_co1, fc1, fc_gnc1, motor1, motor2"]
```

```
./bootstrap.sh                              # fetch the latest release of ctrlgen, to build without .NET
tools/scripts/publish.sh                    # or build ctrlgen from source, to the same place
./build_rocket.sh                           # build the rocket: ctrlgen, its model, then a Linux program per node
./build_singles.sh                          # render each model file in src/nighthawk/singles alone, into build/gen/nighthawk/singles
./test.sh                                   # ctrlgen's tests, then the build
tools/scripts/rocket.sh --launch            # fly the rocket on this computer, every node a program of its own
python3 tools/command.py fc1 cmd.launch=true  # command a node as an operator
python3 tools/decode.py --node fc1          # read one node's telemetry off the wire, from the frames alone
```

The build needs GNU make and g++ with C++20. Building ctrlgen from source needs clang, zlib's headers and the .NET 11
SDK; without them, `./bootstrap.sh` fetches the latest release, which the builds then use instead. The tests need the
SDK either way, and the tools need Python 3.

## The rocket

[src/nighthawk/rocket/](src/nighthawk/rocket), namespace `nighthawk`, is a small rocket of six physical nodes, each
its own Linux program. Each boots to `IDLE`, each runs an alarms block and a state machine, and each machine prints its
transitions, `trace: true`, so the whole sequence reads on standard output.

| Node | Physical node | What it does |
|---|---|---|
| `fc` | `fc1` | the flight computer: takes the launch command, runs the checks, sequences the flight; until the rocket has sensors it also flies it, in `FlightSim` |
| `fc_gnc` | `fc_gnc1` | navigation and a PD loop per axis; it and `fc1` trade fields through shared memory, two `local: true` services |
| `pyro` | `pyro1` | lights the motor: asks `pyro_co1` to arm, then drives the fire line for half a second |
| `pyro_co` | `pyro_co1` | the arming interlock: drives the arm line while `pyro1` asks and its link to `pyro1` holds; the two trade through shared memory |
| `motor` | `motor1`, `motor2` | a fin controller each, for two fins that face each other: `motor1` the pitch pair, `motor2` the yaw pair, both rolling |

The launch, as the machines run it:

1. The operator sends `fc1` `cmd.launch=true`, and `fc1` goes from `IDLE` to `CHECKS`, asking for `arm` and `test`.
2. `pyro1` asks `pyro_co1` to arm and goes `ARMED` once the arm line is up and the igniter has continuity; each
   motor sweeps its fins, +10°, −10°, 0, and goes `READY` unless a fin fails to follow; `fc_gnc1` aligns and goes `READY`.
3. With all four ready and no link alarm, `fc1` goes to `IGNITION` and asks for `fire` and `control`: `pyro1` fires,
   the motors go `ACTIVE` and steer the fins by `fc_gnc1`'s commands. A link alarm, a fault, or 5 s without all four
   ready aborts instead; so does `cmd.launch=false`, which also takes `fc1` from `ABORT` back to `IDLE`.
4. `fc1` goes through `BOOST`, `COAST`, `DESCENT`, where it opens the parachute and lets go of the fins, and `LANDED`.

```
$ tools/scripts/rocket.sh --launch
fc1 | flight: IDLE -> CHECKS on LAUNCH
motor1 | drive: IDLE -> TEST on TEST
pyro1 | seq: IDLE -> ARMING on ARM
pyro_co1 | interlock: IDLE -> ARMED on ARM
pyro1 | seq: ARMING -> ARMED on ARMED
fc_gnc1 | fc_gnc1 gnc: ALIGN -> READY on ALIGNED
motor1 | motor1 drive: TEST -> READY on PASS
fc1 | fc1 flight: CHECKS -> IGNITION on GO
pyro1 | pyro1 seq: ARMED -> FIRING on FIRE
motor1 | motor1 drive: READY -> ACTIVE on CONTROL
pyro1 | igniter fired
fc1 | motor lit
fc1 | fc1 flight: IGNITION -> BOOST on LIFTOFF
fc1 | fc1 flight: BOOST -> COAST on BURNOUT
fc1 | fc1 flight: COAST -> DESCENT on APOGEE
fc1 | fc1 flight: DESCENT -> LANDED on LANDED
```

Each node's board is simulated in [src/platform/linux/boards/nighthawk/](src/platform/linux/boards/nighthawk): the
pyro board models the igniter's continuity, which burns open once both lines are up, and each motor's board models a
fin as a servo that slews at 150°/s. Every node, `tools/decode.py` and `tools/command.py` join and send each multicast
group on the interface Linux's routing table gives it, at one hop; `ip route get 239.1.1.1` shows which. To keep a run
on this computer, route the groups to the loopback: `sudo ip route add 224.0.0.0/4 dev lo`.

An operator can fail a check: overriding a motor's `fin.a.error` past 3° for 0.3 s trips its `fin_a_tracking` alarm
and faults the motor, and a launch then aborts in `CHECKS`, before anything is armed. Taking the override off drops the
alarm; a reset after that, `alarm.fin_a_tracking_reset` from false to true, clears its latch and the motor goes back
to `IDLE`. A reset sent while the alarm is still up is spent.

A number an alarm compares against is a field of its node, `alarm.<alarm>_<condition>_value<1 or 2>`, named for its
condition, counted from 1, and the side its file wrote it on. It starts as the file wrote it, a telemetry may list it, and
it is overridden as a block's output is: `alarm.fin_a_tracking_1_value2_operator` and `_override` move the 3° above.

```
python3 tools/command.py motor1 fin.a.error_operator=5 fin.a.error_override=true
python3 tools/command.py motor1 fin.a.error_override=false
python3 tools/command.py motor1 alarm.fin_a_tracking_reset=false alarm.fin_a_tracking_reset=true
```

## Invoking ctrlgen

ctrlgen reads a vehicle's manifest and everything the manifest reaches, each file found by its kind and name in the
[levels](#where-a-file-is-found) the file naming it sees.

It is one native executable, which needs no .NET to run, `build/release/<runtime>/ctrlgen`, put there one of two ways:

- [tools/scripts/publish.sh](tools/scripts/publish.sh) builds it from source. The Linux Makefile and `./build_singles.sh`
  run it too, so a change to ctrlgen's sources takes effect on the next build.
- [bootstrap.sh](bootstrap.sh) fetches the latest release, checked against the release's `SHA256SUMS`, and keeps those
  sums beside it, so a later run fetches again only when the release's have changed. While they are there the builds run
  the release as it is and build nothing from source.

Either replaces what the other left: `tools/scripts/publish.sh` over a fetched release removes its sums, and the builds keep
ctrlgen current with its sources from then on, until `./bootstrap.sh` fetches a release again.

Releases are built for `linux-x64`, and each carries the runtime's headers, `ctrl_rt/`, beside `ctrlgen`, for a build
outside this repository to compile the code it generates with; `bootstrap.sh` takes only `ctrlgen`, since this repository
has its own.

```
build/release/linux-x64/ctrlgen src/nighthawk/rocket/rocket_manifest.yaml -o build/gen -n nighthawk
```

| Option | Meaning |
|---|---|
| `-o`, `--out` | the directory the generated code goes in, under a folder named for the namespace and in it one named for the model's folder, `build/gen/nighthawk/rocket` |
| `-n`, `--namespace` | the C++ namespace of the generated code |
| `--service` | the service a share file rides, when the share is rendered alone |
| `--side` | `tx` or `rx`: the one end of a share rendered alone to render, its sender or its receiver; left out, both |

What a vehicle takes from its company goes in the vehicle's own folder too, under the namespace's name again,
`build/gen/nighthawk/rocket/nighthawk/blocks/Pid_block.h`, since a block's instances and a share's link are the vehicle's;
each vehicle so has its own copy, and generating one never touches another's.

Each path below is under the model's folder of the namespace's, `build/gen/nighthawk/rocket/` for the rocket:

| Writes | What |
|---|---|
| `svc/`, `imports/`, `share/`, `blocks/`, `nodes/<node>/` | a header per model file but a command set's, at the file's own place in the model: `share/fc_to_pyro_share.yaml` is `share/fc_to_pyro_share.h` |
| `nodes/<node>/sm/<machine>_sm.h` | a machine whole, its enums and its code, which every physical node of the kind runs; a machine file renders alone as this header |
| `nodes/<node>/<node>_node.h` | a kind of node's own enums, when its node file declares any |
| `<node>/` | every physical node, a folder each: its state and dispatch in `<node>.h` and `<node>.cpp`, its tasks, and a header per command set it takes, `fc1/fc_commands.h`, with every command the node takes: those the set lists, and those that override its fields, inhibit and reset its alarms |
| `<node>/<machine>.dot`, `budget.txt` | a diagram per state machine, and the link budget of each service that names a `limit` |
| `<node>/node_graph.dot`, `node_state.txt`, `node_blocks.txt` | per node: its data graph, its fields with their types, and each block's inputs, state and outputs |
| `<node>/node_commands.txt` | per node: each command with its type, and the service they arrive on |
| `node_ids.txt` | every member of the `node_id` enum with its id, which the tools name a frame's sender by |
| `telemetry.txt` | every telemetry's schema hash with its name, which the ground names a frame's telemetry by |

The generated code includes the runtime's headers under the runtime's folder, [src/ctrl_rt/](src/ctrl_rt), as
`#include "ctrl_rt/Frame.h"`, so a build puts `src` on its include path. It includes its own headers by their path under
`-o`'s directory, `#include "nighthawk/rocket/nodes/fc/blocks/Detect_block.h"`, as a block's hand-written code does, and
its company's by their path in the company, `#include "nighthawk/blocks/Pid_block.h"`, so a build puts both the vehicle's
generated folder, `build/gen/nighthawk/rocket`, and then that directory on its include path. Two models of one namespace generate side by side, the rocket into
`build/gen/nighthawk/rocket` and the singles into `build/gen/nighthawk/singles`, and a vehicle generated again removes what
it generated before and no longer does from its own folder alone.

Everything the model's files make is declared in the namespace `-n` names, `nighthawk`, wherever the file sits, so no two
of them may share a name, and ctrlgen refuses a second, naming both files. Each block, share, telemetry, machine and
alarms is a namespace of its own named for it under that one, `nighthawk::Detect`, holding its `Inputs`,
`Outputs`, `Init` and `Run`, or a share's or telemetry's `Frame`, the packet's schema, fields and codec, with the
runtime's ends for it, `Tx` and, for a share, `Rx`; a block that takes a type puts it on each of those, `Mux::Inputs<bool>`,
`Mux::Run<bool>`. A constants file's constants are in a namespace named for the file, `nighthawk::rocket::FinLimit`, so each
node's own may keep a name another's has. Each physical node's own code, its `State`, `Views` and `Node`, and the
`tasks_t` of its `Program.h`, is in a namespace of its own, `nighthawk::fc1`, with its tasks and its command sets under
it in turn, `nighthawk::fc1::fc_commands`; the Linux Makefile builds each node's `main` with
`-DCONTROL_NODE=nighthawk::fc1`, the namespace it runs, and that `main` takes the node's id as its one argument,
`build/exe/nighthawk/rocket/fc1 4`, which `tools/scripts/rocket.sh` gives each node from `node_ids.txt`. The generated
code names what the model makes bare, `Detect::Inputs`, and writes `::nighthawk::mode` whole only where a member around
it would hide the name. An enum is its name with `_t`, `fin_mode_t`, a machine's `flight_state_t` and
`flight_command_t`, and `node_id_t`; a schema keeps the model's name, `fc.flight_state`, so no frame's hash changes with
it.

The runtime is a header per feature in [src/ctrl_rt/](src/ctrl_rt), each in `Control`: `Frame.h`, the header every
frame starts with and packing; `Share.h`; `Telemetry.h`, with the sampled frame's format; `Commanding.h`, with the
command frame's; `Alarms.h`, `StateMachine.h`, `List.h`, `Block.h` and `Time.h`. `Net.h` keeps an address and an endpoint
in `Net`, `Platform.h` what a platform gives the code above it in `Platform`, its clock, waits, stop, sockets and triple
buffer, and `Error.h` the `RET_IF_NOT` macro. The runtime holds no platform's code: `Platform.h` includes
`PlatformTypes.h`, which each platform supplies on its include path, defining `Platform::UdpRx`, `Platform::UdpTx` and
`Platform::TripleBuffer<T>`, and checks them against its concepts `udp_receiver`, `udp_sender` and `triple_buffer`, so a
type that misses one is refused by name. Linux's is [src/platform/linux/PlatformTypes.h](src/platform/linux/PlatformTypes.h),
which its Makefile puts on the include path, and the tests' is
[tools/ctrlgen.tests/PlatformTypes.h](tools/ctrlgen.tests/PlatformTypes.h). A platform also defines
`Platform::GetNodeId()`, the id of the node it runs: each telemetry, share sender and command set takes it at `Init` into
a `node_id` of its own in the node's state, `pyro_log.node_id`, `fc1.pyro_to_fc.node_id` or `commands.node_id`, so every
frame it sends carries it and its command sets take only the commands addressed to it, and one image, a bootloader on every
board, works under the id of the board it finds itself on. The generated code holds no node's id, so a share's receiver
takes its share's frames from whichever node sends them on its service.

A share needs only its own end in a vehicle. Its other end may be a node the manifest does not list, of another vehicle or
of none, or one that lists no matching `share_rx` or `share_tx`, and ctrlgen does not say so: a receiver nothing sends to
never connects, its `rx_connected` false, and a sender nothing takes from sends all the same. The service the share rides,
`<sender>_to_<receiver>`, is declared either way, so a node's name misspelt is still refused.

Given any other file of a model, ctrlgen renders that one file as one header, reading only the files it reaches.
The model's folder is the nearest one above the file that holds a manifest. A file of a company's, in a folder of its
kind beside the company's vehicles, renders at its place in the company, `nighthawk/blocks/Pid_block.h`; any other file
under no manifest renders from its own folder, finding what it names beside it or in the company the folder sits in, as
those in [src/nighthawk/singles/](src/nighthawk/singles) do.
Without `-o` the header is printed; with it, it is written at the file's own place in the model, where the vehicle's
build puts all but a command set's, and nothing else is touched. A command set rendered alone takes the commands its
file lists and no others, since the rest are a node's. A share rendered alone is told the service it rides with
`--service`, since that is named for the two physical nodes; under no manifest, it finds that service among the services
files it imports. Told `--side tx` or `--side rx`, it renders only its sender's or only its receiver's half of the
packet, into a header named for that end, `share/fc_to_pyro_share_rx.h`.

```
build/release/linux-x64/ctrlgen src/nighthawk/rocket/svc/services_svc.yaml -n nighthawk
build/release/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 -n nighthawk -o build/gen
build/release/linux-x64/ctrlgen src/nighthawk/rocket/share/fc_to_pyro_share.yaml --service fc1_to_pyro1 --side rx -n nighthawk -o build/gen
```

It works in twelve passes, [a numbered folder each](tools/ctrlgen). Each reports every error it finds as
`file:line: error: message`, and the run stops after the first pass that found any. A generated file whose content
has not changed is left alone, so only what depends on a change recompiles, and a file ctrlgen generated before and
no longer does is removed.

### Where a file is found

A model has three levels, each a folder laid out alike, with a folder per kind of file, `blocks/`, `share/`, `sm/`, and
`imports/` for the kinds a file imports:

| Level | Folder | What it is |
|---|---|---|
| company | `src/nighthawk/` | the folder the vehicle's sits in, which every vehicle in it shares |
| vehicle | `src/nighthawk/rocket/` | the folder that holds the manifest |
| node | `src/nighthawk/rocket/nodes/fc/` | one kind of node's own; a company may have `nodes/` too, for a kind several vehicles run |

A file sees its own level and every one above it, so a node's sees the node's, the vehicle's and the company's, but never
a level below its own or another node's or vehicle's, so a company's file means the same in every vehicle. What a
manifest gives a physical node, in its entry's `dispatch`, is looked for in the node's level and in the manifest's.

No file hides another: a name found twice among the levels a file sees is refused, naming both files, and no two blocks
share a name anywhere in a vehicle and its company. A name that is not found is refused with the folders it was looked for
in, and with the file of that name that sits where it cannot be seen, if there is one.

## Layout

| | |
|---|---|
| [src/nighthawk/blocks/](src/nighthawk/blocks) | the blocks every vehicle of the company shares: `Cycle`, `Mux` and `Pid`; a vehicle's build compiles those it runs, each `<Name>.cpp` beside its `<Name>_block.yaml` |
| [src/nighthawk/rocket/](src/nighthawk/rocket) | the rocket: its manifest, services, `imports/`, shared `share/`, and a folder per node under `nodes/` with its node file, blocks, commands, alarms, machine, telemetry and board interface |
| [src/nighthawk/singles/](src/nighthawk/singles) | model files no node lists, under no manifest, each rendered alone to inspect what ctrlgen makes of it |
| [src/ctrl_rt/](src/ctrl_rt) | the portable runtime, a header per feature: frames, telemetry, shares, commanding, state machines, alarms, addresses, time, the error macro, and the platform's interface |
| [src/platform/linux/](src/platform/linux) | the Linux platform: its clock and stop, the UDP receiver and sender, its shared-memory triple buffer and `main`; the Makefile that builds a vehicle's nodes into `build/exe/<namespace>/<vehicle>`; and the rocket's simulated boards in `boards/nighthawk/` |
| [tools/ctrlgen/](tools/ctrlgen) | the generator, in C#, a numbered folder per pass |
| [tools/ctrlgen.tests/](tools/ctrlgen.tests) | the generator's tests, a model fixture and the generated code pinned against it |
| [tools/schemas/](tools/schemas) | a JSON Schema per kind of model file, for an editor to check a file as it is written |
| [tools/](tools) | `command.py`, `decode.py`, `golden.py`, which checks a ctrlgen build against the pinned code, and in `scripts/` what publishes ctrlgen and what runs the rocket |
