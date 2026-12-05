# Docs

Each is a short read.

| | |
|---|---|
| [Model.md](Model.md) | the text format: nodes, fields, enums, messages, telemetry, commands, machines and `*.gen` files |
| [Generator.md](Generator.md) | what `ctlgen` checks, its stages, and the C++ it writes per node |
| [Frames.md](Frames.md) | the telemetry frame every message uses, and the command frame |
| [StateMachines.md](StateMachines.md) | the machine's cycle, and how it matches Orion's |
| [Runtime.md](Runtime.md) | `src/control`: the portable runtime, its concepts, the node loop and simulation |
| [Platforms.md](Platforms.md) | `src/platform`: what a platform defines, its `main`, and the program header it runs |
| [Demo.md](Demo.md) | the demo flight, in one process and over UDP |

Where each mistake is caught:

| Mistake | Caught by |
|---|---|
| A misspelt field, type or enum member in a model file | ctlgen, at its file and line; a misspelt field gets the nearest name |
| Sender and receiver disagreeing on a field's type | nothing to catch: a receiver's copy takes the sender's type |
| Two messages writing one received field | ctlgen |
| A frame past the MTU, or a rate that does not divide its node's | ctlgen |
| Two names that collide once dots become underscores | ctlgen |
| A broken state machine: an unreachable state, a command no state acts on | ctlgen, as Orion checks one |
| Node code misspelling a field or using it as the wrong type | the C++ compiler |
| Node code writing a received field, a command or a machine's state | the C++ compiler, since `Inputs` is `const` |
| The generator and the runtime disagreeing on a type's size | the C++ compiler, by a `static_assert` per type |
| Two nodes built from different models | the receiver, which refuses the frame by its schema's hash and counts it |
| A link gone quiet | the node's code, from each message's receive time |
