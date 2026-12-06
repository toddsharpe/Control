# Platforms

Everything that touches an operating system or a board lives in `src/platform/<Platform>`: today
[src/platform/Linux](../src/platform/Linux), and one day `src/platform/Stm32h7`. The code above it, `src/control`,
`src/sim`, `demo` and everything ctrlgen writes, is portable C++20. It compiles for a Cortex-M7 with
`arm-none-eabi-g++` as it is, linking nothing.

## What a platform supplies

| | |
|---|---|
| `control/Platform.h` | its definitions of `Init`, `Write` (the console a machine's trace lands on), `GetTime`, `SleepUntil` and `Stopping` |
| a `Transport` | a link to the model's services: Linux's is `Udp` |
| `main` | the program's entry, which builds a node on the platform's link and runs it |

The platform owns `main`; a program owns only its model, its nodes' code, and a program header.

## The program header

A build names the program's header with `-D CONTROL_PROGRAM="demo/Program.h"`, as Nighthawk's Linux tests name
theirs, and the platform's `main` includes it. The header gives namespace `program`:

| | |
|---|---|
| `nodes_t` | the nodes the program can run, the model's generated `Nodes`: a `control::NodeList` |
| `SIM_DURATION` | how long a simulated run lasts when it is given no length |
| `Simulate(duration)` | runs every node in one process on simulated time |

`NodeList::With(name, visitor)` calls the visitor with the named node's type as its template argument. So `main`
builds `control::Node<T_node, its link>` for whichever node it is asked for, with no virtual call and no table of
pointers.

## Linux

| File | |
|---|---|
| `Platform.cpp` | the monotonic clock, `clock_nanosleep`, stdout, and Ctrl-C and SIGTERM asking a run to stop |
| `Udp.h`, `Udp.cpp` | a socket per service the node listens on, joining each multicast group, and one to send to any service |
| `Main.cpp` | `main` |
| `tests/` | the host tests, and in `tests/configs` the model they generate |

```
build/exe/Linux/Demo/Demo sim [seconds]      every node in one process, on simulated time
build/exe/Linux/Demo/Demo <node> [seconds]   one node over UDP on the model's services, until Ctrl-C with no length
```

`Udp` takes the generated `Node::SERVICES` and `Node::LISTENS`.
- **Interface:** multicast goes out and joins on `CONTROL_MULTICAST_IF` (127.0.0.1 when unset).
- **TTL:** `CONTROL_MULTICAST_TTL` (0 when unset). So by default every frame stays on the host, and nodes on
  several hosts need both set.

The recipes follow the same split: [exes/Base_exe.json](../exes/Base_exe.json) is the portable runtime,
[exes/Linux/Base_exe.json](../exes/Linux/Base_exe.json) adds the platform, and each program under
[exes/Linux](../exes/Linux) adds its own sources and names its program header.
