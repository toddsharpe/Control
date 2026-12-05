# The runtime

[src/control](../src/control) is what generated code calls and what runs a node. It is portable: it allocates
nothing, uses no exceptions, RTTI or virtual functions, and reaches the system only through `Platform.h`, which
each platform under [src/platform](../src/platform) defines ([Platforms.md](Platforms.md)).

| File | |
|---|---|
| `Time.h` | `nano_t`, and `MICROSECOND`, `MILLISECOND`, `SECOND` |
| `Wire.h` | `Put`, `Get` and `Same` for every field type, and `WIRE_SIZE<T>`, which generated code checks against ctrlgen's count |
| `Frame.h` | the telemetry frame's layout, `frame_spec_t`, `WriteHeader`, `Matches` and `Received` |
| `Command.h` | the command frame, `TypeCode<T>`, `TakeCommand`, `PackCommand` and `SendCommand` |
| `Field.h` | `field_t`, which the field tables are made of, and `Format`, which prints a field by its table entry |
| `Print.h` | `Print` and `PrintText`, which a machine's trace uses |
| `Platform.h` | what a platform defines: `Init`, `Write`, `GetTime`, `SleepUntil` and `Stopping` |
| `Service.h` | `service_t`, a service's name, address and port, which the generated `SERVICES` table holds |
| `Transport.h` | the `Transport` concept: send a frame to a service's index, take the next frame waiting |
| `Bus.h` | every node's inbox in one process, for simulation and tests: a frame sent to a service lands in each inbox subscribed to it |
| `Node.h` | the `Runner` concept, and `Node<T_node, T_transport>`, which runs a generated node on a link |
| `NodeList.h` | `NodeList`, a model's nodes as one type, which a platform's `main` picks a node from by name |
| `Run.h` | `Run`: one node on the platform's clock, each deadline from the schedule, until the platform stops it |
| `Sim.h` | `Simulate`: nodes on simulated time, each on its period, so a run repeats exactly |

## Concepts, not base classes

Every call is resolved at compile time: a link's or a node's type is a template parameter rather than a base
class.

- **`Transport`** is anything with `bool Send(service, frame, length)` and `size_t Receive(buffer, length)`.
  `Bus::Port` and Linux's `Udp` are two. A generated node's `Send` and `control::SendCommand` take any of them.
- **`Runner`** is anything with `Cycle(now)` and a `static constexpr PERIOD`, as every `control::Node` has.
- **`Simulate(duration, tick, nodes...)`** takes its nodes as a pack. It finds the step from their periods when
  it compiles, and cycles them in the order given.
- **`Run(node, duration)`** is a template over the node.

```cpp
bus_t::Port fc_port = bus.Attach(demo::fc::INDEX, demo::fc::LISTENS);   // subscribed to fc's services
auto fc = control::MakeNode<demo::fc::Node>(fc_port);       // control::Node<demo::fc::Node, bus_t::Port>
auto pyro = control::MakeNode<demo::pyro::Node>(pyro_port);
control::Simulate(60 * control::SECOND, operate, fc, pyro);
```

## A node's cycle

`control::Node<demo::fc::Node, T_transport>` holds the node's `State` and `Inputs` and counts its cycles. Each cycle:

1. takes in every waiting frame through the generated `Receive`
2. runs the machines declared to go before `Step`, then `Step`, then those that go after it
3. sends each message whose divider the cycle count meets

A message is sent on cycles where `cycle % DIVIDER == 0`, and its fragment index is `(cycle / DIVIDER) %
fragments`. Neither needs state of its own.

## Commanding a node

```cpp
control::SendCommand<demo::fc::command::Cmd_Arm>(transport, true, now);
```

The tag carries the node's name, its commands service, the command's CRC-32 and its type, so a value of the wrong type
does not compile.
