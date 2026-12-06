# Platforms

Everything that touches an operating system or a board lives in `src/platform/<Platform>`: today
[src/platform/Linux](../src/platform/Linux), and one day `src/platform/Stm32h7`. The code above it, `src/control`,
`src/sim`, `demo` and everything ctrlgen writes, is portable C++20. It compiles for a Cortex-M7 with
`arm-none-eabi-g++` as it is, linking nothing.

## What a platform supplies

| | |
|---|---|
| `control/Platform.h` | its definitions of `Init`, `Write` (the console a machine's trace lands on), `ReadConsole` (what the console took, for a node's console frames; nothing where it is a terminal), `GetTime`, `SleepUntil` and `Stopping` |
| a `Transport` | a link to the model's services: Linux's is `Udp` |
| `main` | the program's entry: one that runs a node on the platform's link, and one that runs a simulation |

The platform owns `main`; a program owns only its model, its nodes' code, and a program header.

## The program header

A build names the program's header with `-D CONTROL_PROGRAM="<header>"`, as Nighthawk's Linux tests name theirs,
and the platform's `main` includes it. There are two kinds:

| Header | Gives namespace `program` | Run by |
|---|---|---|
| ctrlgen's `<namespace>/<node>/Program.h`, one per node | `node_t`, the node, fixed when the exe builds | the `main` for one node |
| the program's own, such as [demo/Program.h](../demo/Program.h) | `SIM_DURATION`, and `Simulate(duration)`, which runs every node in one process on simulated time | the `main` for a simulation |

A node's exe builds `Control::Node<Program::node_t, its link>`, so it knows which node it is when it compiles and
has no other node to choose.

## Linux

| File | |
|---|---|
| `Platform.cpp` | the monotonic clock, `clock_nanosleep`, stdout, and Ctrl-C and SIGTERM asking a run to stop |
| `Console.h` | `KeepConsole`, which has stdout keep a copy for a node's console frames, as a board without a terminal sends its console; a node's exe asks for it when its node lists a console |
| `Udp.h`, `Udp.cpp` | a socket per service the node listens on, joining each multicast group, and one to send to any service |
| `NodeMain.cpp` | `main` for one node: its exe's program names the node |
| `Main.cpp` | `main` for a simulation |
| `tests/` | the host tests, and in `tests/configs` the model they generate |

```
build/exe/Linux/Rocket/<node>/<node> [seconds]   one node over UDP on the model's services, until Ctrl-C with no length
build/exe/Linux/Demo/Demo [seconds]              every node in one process, on simulated time
```

`Udp` takes the generated `Node::SERVICES` and `Node::LISTENS`.
- **Interface:** multicast goes out and joins on `CONTROL_MULTICAST_IF` (127.0.0.1 when unset).
- **TTL:** `CONTROL_MULTICAST_TTL` (0 when unset). So by default every frame stays on the host, and nodes on
  several hosts need both set.

The recipes follow the same split: [exes/Base_exe.json](../exes/Base_exe.json) is the portable runtime,
[exes/Linux/Base_exe.json](../exes/Linux/Base_exe.json) adds the platform, and each program under
[exes/Linux](../exes/Linux) adds its own sources and names its program header. A vehicle's nodes share
[exes/Linux/Rocket_exe.json](../exes/Linux/Rocket_exe.json), every calc body and `NodeMain.cpp`, which the linker trims
to the calcs each node runs; `tools/manifest.py` writes each node's own recipe, naming its program, from the manifest.
