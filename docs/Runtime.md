# The runtime

[src/control](../src/control) is what generated code calls and what runs a node. It allocates nothing and uses
no exceptions or RTTI, so it can move to a microcontroller with only the transport and the run loop new.

| File | |
|---|---|
| `Time.h` | `nano_t`, and `MICROSECOND`, `MILLISECOND`, `SECOND` |
| `Wire.h` | `Put`, `Get` and `Same` for every field type, and `WIRE_SIZE<T>`, which generated code checks against ctlgen's count |
| `Frame.h` | the telemetry frame's layout, `frame_spec_t`, `WriteHeader`, `Matches` and `Received` |
| `Command.h` | the command frame, `TypeCode<T>`, `TakeCommand`, `PackCommand` and `SendCommand` |
| `Field.h` | `field_t`, which the field tables are made of, and `Format`, which prints a field by its table entry |
| `Print.h` | `Print` and `PrintText`, which a machine's trace uses |
| `Transport.h` | `Transport`: send a frame to a node's index, take the next frame waiting |
| `Bus.h` | every node's inbox in one process, for simulation and tests |
| `Udp.h` | UDP on 127.0.0.1: node *i* listens on a base port plus *i* |
| `Node.h` | `Runner`, and `Node<T>`, which runs a generated node |
| `Sim.h` | `Simulate`: nodes on simulated time, each on its period, so a run repeats exactly |
| `Linux.h` | `posix::Run`: one node on the monotonic clock, each deadline from the schedule, until Ctrl-C |

## A node's cycle

`control::Node<demo::fc::Node>` holds the node's `State` and `Inputs` and counts its cycles. Each cycle:

1. takes in every waiting frame through the generated `Receive`
2. runs the machines declared to go before `Step`, then `Step`, then those that go after it
3. sends each message whose divider the cycle count meets

A message is sent on cycles where `cycle % DIVIDER == 0`, and its fragment index is `(cycle / DIVIDER) %
fragments`. Neither needs state of its own.

## Commanding a node

```cpp
control::SendCommand<demo::fc::command::Cmd_Arm>(transport, true, now);
```

The tag carries the node's index and name, the command's CRC-32 and its type, so a value of the wrong type
does not compile.
