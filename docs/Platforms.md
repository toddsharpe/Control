# Platforms

Everything that touches an operating system or a board lives in `src_demo/platform/<platform>`:
[src_demo/platform/linux](../src_demo/platform/linux) and [src_demo/platform/stm32h7](../src_demo/platform/stm32h7),
which no exe builds yet. The code above it, `src_demo/runtime`, the calcs' bodies beside their files, `src_demo/sim` and
everything ctrlgen writes, is portable C++20. It compiles for a Cortex-M7 with `arm-none-eabi-g++` as it is,
linking nothing.

## What a platform supplies

| | |
|---|---|
| `runtime/Platform.h` | its definitions of `Init`, `Write` (the console a machine's trace lands on), `ReadConsole` (what the console took, for a node's console frames; nothing where it is a terminal), `GetTime`, `SleepUntil`, `SpinUntil` (polling the clock without yielding the core, for an isolated node) and `Stopping` |
| a `Transport` | a link to the model's services: Linux's is `Udp`, beside `Shared` for its shared-memory services, the two joined by `Control::Split` |
| a triple buffer | a template on what it holds meeting `Control::TripleBuffer`, which a node and its tasks share through: Linux's trades slots by atomic exchange between threads, the STM32H7's with interrupts masked for its two instructions |
| `main` | the program's entry: one that runs a node on the platform's link and drives each task beside it, and one that runs a simulation |
| `boards/<board>/` | each board's hardware as the calcs reach it: `boards/pyro/Board.cpp` defines the pyro board's `Read` and `Write`, which [src_demo/nodes/pyro/Board.h](../src_demo/nodes/pyro/Board.h) declares, and `Control::Board::PreCycle` and `PostCycle`, which `runtime/Board.h` declares and `Pace` calls around each of a node's cycles |

The platform owns `main`; a program owns only its model, its nodes' code, and a program header.

## The program header

A build names the program's header with `-D CONTROL_PROGRAM="<header>"`,
and the `main` it builds with includes it, the platform's for a node and [src_demo/sim/Main.cpp](../src_demo/sim/Main.cpp) for a simulation. There are two kinds:

| Header | Gives namespace `program` | Run by |
|---|---|---|
| ctrlgen's `<namespace>/<node>/Program.h`, one per node | `node_t`, the node, fixed when the exe builds; `links_t<T_buffer>`, its `Links` on a platform's triple buffer, or `NoLinks`; and `tasks_t`, a `TaskList` of the tasks it runs beside it | the `main` for one node |
| the program's own, such as [src_demo/sim/Program.h](../src_demo/sim/Program.h) | `SIM_DURATION`, and `Simulate(duration)`, which runs every node in one process on simulated time | the `main` for a simulation |

A node's exe builds `Control::Node<Program::node_t, its link, Program::links_t<its triple buffer>>`, so it knows
which node it is when it compiles and has no other node to choose, and drives each of `Program::tasks_t` beside it:
Linux's `main` gives each a thread of its own, and a board's would give each a timer's interrupt that calls its
`Cycle`.

## Linux

| File | |
|---|---|
| `Platform.cpp` | the monotonic clock, `clock_nanosleep` and a spin on the clock with the CPU's pause instruction, stdout, and Ctrl-C and SIGTERM asking a run to stop |
| `Console.h` | `KeepConsole`, which has stdout keep a copy for a node's console frames, as a board without a terminal sends its console; a node's exe asks for it when its node lists a console |
| `Udp.h`, `Udp.cpp` | a nonblocking socket per service the node sends on and per service it listens on, joining each multicast group, a listening one holding two of its service's longest frames; `Receive` says which service's socket a frame came in on; it leaves shared-memory services alone |
| `Shared.h`, `Shared.cpp` | `Shared`, a POSIX shared memory object per shared service, `/control.<service>`, holding a `TripleBuffer` of its newest frame, which two processes map; the first to open one starts it under a lock, and the objects stay for the next run |
| `TripleBuffer.h` | `TripleBuffer`, three slots its writer and reader trade through one `std::atomic` exchange each |
| `Main.cpp` | `main` for one node: its exe's program names the node, its link is `Udp` and `Shared` under `Split`, and each task it runs beside it gets a thread, paced on the same clock from the node's start |
| `boards/pyro/Board.cpp` | the pyro board, simulated: the bus sags while the igniter draws, and the bridge wire burns through after 100 ms; its `PreCycle` and `PostCycle` do nothing |
| `tests/` | the host tests, and in `tests/configs` the model they generate |

## STM32H7

| File | |
|---|---|
| `TripleBuffer.h` | `TripleBuffer`, three slots its writer and reader trade with interrupts masked, for a task in a timer's interrupt beside its node on the one core; a dual-core part's shared memory needs a buffer whose trade is one step to both cores, such as one taken under a hardware semaphore |
| `boards/pyro/Board.cpp` | the pyro board's `Read` and `Write`, empty until its drivers are written; each returns false, and its `PreCycle` and `PostCycle` do nothing |

```
build/exe/Linux/rocket/<node>/<node> [seconds]   one node over UDP on the model's services, until Ctrl-C with no length
build/exe/Linux/Demo/Demo [seconds]              every node in one process, on simulated time
```

`Udp` takes the generated `Node::SERVICES`, `Node::SENDS` and `Node::LISTENS`.
- **Sockets:** one per service the node sends on and one per service it listens on, each nonblocking. `Send` to a
  service the node does not send on returns false.
- **Receive buffer:** a listening socket holds two of its service's longest frames and drops what comes past them, so
  a node that falls behind takes the newest. Linux doubles what it is asked for, so `Udp` asks for one frame, and it
  holds no less than 2304 bytes, so a service whose frames are shorter than about 600 bytes keeps three.
- **Interface:** multicast goes out and joins on `CONTROL_MULTICAST_IF` (127.0.0.1 when unset).
- **TTL:** `CONTROL_MULTICAST_TTL` (0 when unset). So by default every frame stays on the host, and nodes on
  several hosts need both set.

The demo's [Makefile](../src_demo/Makefile) follows the same split: `BASE` is the platform, the portable runtime being headers alone, and each program
adds its own sources and names its program header with `CONTROL_PROGRAM`. A vehicle's nodes share every calc body,
which the linker trims to the calcs each node runs, and each compiles `Main.cpp` naming its own program. The
nodes come from the `model.json` ctrlgen writes, so the build makes an exe for each node the manifest lists. Whenever
the model changes, it runs [tools/scripts/budget.sh](../tools/scripts/budget.sh), which fails the build when a service
is past its `limit` ([Generator.md](Generator.md#link-budgets)).
