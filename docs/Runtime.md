# The runtime

[src/control](../src/control) is what generated code calls and what runs a node. It is portable: it allocates
nothing, uses no exceptions, RTTI or virtual functions, and reaches the system only through `Platform.h`, which
each platform under [src/platform](../src/platform) defines ([Platforms.md](Platforms.md)). What only a simulation
uses is apart, in [src/sim](../src/sim) ([Simulation](#simulation)).

| File | |
|---|---|
| `Time.h` | `nano_t`, and `MICROSECOND`, `MILLISECOND`, `SECOND` |
| `Calc.h` | `cycle_t`, the time and period every calc's `Run` is given, and its `Dt()` in seconds |
| `Wire.h` | `Put`, `Get` and `Same` for every field type, a struct or a frame's `Payload` through its generated `Each`, and `WIRE_SIZE<T>`, which generated code checks against ctrlgen's count |
| `Frame.h` | the telemetry frame's layout, `frame_spec_t`, `WriteHeader`, `Matches` and `Received` |
| `Command.h` | the command frame, `TypeCode<T>`, `TakeCommand`, `PackCommand` and `SendCommand` |
| `Console.h` | the console frame, `PackConsole`, `IsConsole`, `SendConsole`, which sends what the platform's console took, and `ShowConsole`, which writes a received one after its sender's name |
| `Field.h` | `field_t`, which the field tables are made of, and `Format`, which prints a field by its table entry |
| `Print.h` | `Print` and `PrintText`, which a machine's trace uses, a struct as `{a,b}` |
| `Platform.h` | what a platform defines: `Init`, `Write`, `ReadConsole`, which gives what the console took since last asked or nothing where it is a terminal, `GetTime`, `SleepUntil` and `Stopping` |
| `Service.h` | `service_t`, a service's name, address and port, which the generated `SERVICES` table holds |
| `Transport.h` | the `Transport` concept: send a frame to a service's index, take the next frame waiting |
| `Node.h` | the `Runner` concept, and `Node<T_node, T_transport>`, which runs a generated node on a link, starting its calc instances' `Init`s when it is made |
| `NodeList.h` | `NodeList`, a model's nodes as one type, which code generic over every node can walk |
| `Run.h` | `Run`: one node on the platform's clock, each deadline from the schedule, until the platform stops it |

## Concepts, not base classes

Every call is resolved at compile time: a link's or a node's type is a template parameter rather than a base
class.

- **`Transport`** is anything with `bool Send(service, frame, length)` and `size_t Receive(buffer, length)`.
  `Sim::Bus::Port` and Linux's `Udp` are two. A generated node's `Send` and `Control::SendCommand` take any of them.
- **`Runner`** is anything with `Cycle(now)` and a `static constexpr PERIOD`, as every `Control::Node` has.
- **`Run(node, duration)`** is a template over the node.

## Simulation

[src/sim](../src/sim) holds what only a simulation uses, in the namespace `sim`: every node in one process, on
simulated time, so a run repeats exactly. Nothing a node runs on a board includes it.

| File | |
|---|---|
| `Bus.h` | `Bus`, every node's inbox in one process: a frame sent to a service lands in each inbox subscribed to it, and each `Bus::Port` is a `Transport` |
| `Sim.h` | `Simulate`, which cycles nodes on simulated time, each on its period, and `Gcd`, which finds the step from their periods |

`Simulate(duration, tick, nodes...)` takes its nodes as a pack. It finds the step from their periods when it
compiles, and cycles them in the order given.

```cpp
bus_t::Port fc_port = bus.Attach(Demo::Fc1::INDEX, Demo::Fc1::LISTENS);   // subscribed to fc's services
auto fc = Control::MakeNode<Demo::Fc1::Node>(fc_port);       // Control::Node<Demo::Fc1::Node, bus_t::Port>
auto pyro = Control::MakeNode<Demo::Pyro1::Node>(pyro_port);
Sim::Simulate(60 * Control::SECOND, operate, fc, pyro);
```

## A node's cycle

`Control::Node<Demo::Fc1::Node, T_transport>` holds the node's `State`, its `Inputs` and its `Memory`, what each
calc instance keeps, and counts its cycles. Each cycle:

1. takes in every waiting frame through the generated `Receive`
2. runs the machines declared to go before the calcs, then each calc instance in the node's order, a gated one
   only while its phase's flag is set, then the machines that go after
3. sends each message whose divider the cycle count meets

An instance runs through a generated `Run<Instance>`, which binds the calc's views to the fields the instance is
wired to and calls the calc's `Run`. The views are references, so nothing is copied and the node's `State` stays the one record its frames
are packed from.

A message is sent on cycles where `cycle % DIVIDER == 0`, and its fragment index is `(cycle / DIVIDER) %
fragments`. Neither needs state of its own.

## Commanding a node

```cpp
Control::SendCommand<Demo::Fc1::Command::Cmd_Arm>(transport, true, now);
```

The tag carries the node's name, its commands service, the command's CRC-32 and its type, so a value of the wrong type
does not compile.
