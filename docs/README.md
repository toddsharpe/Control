# Docs

Each is a short read.

| | |
|---|---|
| [Model.md](Model.md) | the YAML format, its file names and how ctrlgen finds them: services, calcs and the nodes that instance them, the vehicle's manifest, tasks, fields, enums, telemetry, shares, commands, machines and `*.gen` files |
| [Generator.md](Generator.md) | what `ctrlgen` checks, its stages, and the C++ it writes per node |
| [Frames.md](Frames.md) | the telemetry frame every message uses, and the command frame |
| [StateMachines.md](StateMachines.md) | the machine's cycle, and how it matches Orion's |
| [Runtime.md](Runtime.md) | `src_demo/runtime`: the portable runtime, its concepts, the node's cycle and a task's; and `src_demo/sim`, simulation |
| [Platforms.md](Platforms.md) | `src_demo/platform`: what a platform defines, its `main`, its boards, and the program header it runs |
| [Demo.md](Demo.md) | the demo flight, in one process and over UDP |
| [details/StateMachine.md](details/StateMachine.md) | pyro1's `seq` machine: its YAML and the C++ generated from it |
| [details/Telemetry.md](details/Telemetry.md) | pyro1 sending `pyro_telemetry`: its YAML and the C++ generated from it |
| [details/Node.md](details/Node.md) | pyro1's init and dispatch: its YAML and the C++ generated from it |

Where each mistake is caught:

| Mistake | Caught by |
|---|---|
| A property a file's kind does not take, or one it needs left out | ctrlgen, at its file and line |
| A file named but missing from its path, or a `name` that is not its file's | ctrlgen, where it is named |
| A service, constant, type or node enum a file names without importing what declares it | ctrlgen, naming the import |
| A misspelt field, type or enum member in a model file | ctrlgen, at its file and line; a misspelt field gets the nearest name |
| Sender and receiver disagreeing on a field's type | nothing to catch: a receiver's copy takes the sender's type |
| Two calc instances wired to one field, or one wired to a command's or machine's | ctrlgen, naming both writers |
| Two senders writing one received field, as two tasks sending their node the same field | ctrlgen |
| A field renamed or retyped without its readers | ctrlgen, at each wire's line; at a calc's `Run` the C++ compiler |
| An instance wiring a port its calc lacks, an output to an element, or an input to an element out of range | ctrlgen, with the nearest port's name |
| A calc reading a field its dispatch writes later in the cycle without `prev`, a copy a later `share_rx` step takes among them, or `prev` on one written earlier | ctrlgen, as Orion checks `#prev` |
| A `telemetry` or `share_tx` step sending a field, or reading a gate, that a later step writes | ctrlgen, at the step's line |
| A list input wired to no field | ctrlgen, at the wire's line |
| A phase naming no calc instance and no flag anything reads | ctrlgen, with the nearest instance's name |
| A manifest listing a node no file defines, or an override of a calc the node lacks | ctrlgen, with the nearest name |
| A manifest naming a physical node, a name too long for a frame, or a node in no manifest | ctrlgen |
| A trigger ordering an enum or a bool, or a node's enum hiding the model's | ctrlgen |
| An enum command's ordinal that no member has | the receiver, which refuses it and counts it invalid |
| A frame past the MTU or its service's `max`, a console frame among them | ctrlgen |
| A gate that is not a bool field of the sender, or a phase outside its period or between the sender's cycles | ctrlgen |
| Two names that collide once dots become underscores | ctrlgen |
| A telemetry, share or commands block on no service the model has, two services on one port, or a unicast service two nodes listen on | ctrlgen |
| A telemetry or share no node sends, one listed but never defined, or two in one file | ctrlgen |
| A share step naming no physical node, a node's name, as `motor`, or a node that does not take it back, or a share sent in two steps | ctrlgen, at the step's line |
| A field a telemetry or share names that a node sending it lacks, or holds as another type | ctrlgen, at the file's line |
| A period that is not a whole number of the sender's cycles, or of a receiver's | ctrlgen |
| A service carrying more bits per second than its `limit` | `ctrlgen --budget`, which the vehicle's build runs once every node has built |
| A shared-memory service given an address, or carrying telemetry, commands, a console, two shares or a share to two nodes | ctrlgen |
| A task no node lists or two do, a share between a task and a node not its own, or a service given one between a node and its task | ctrlgen |
| A node that runs tasks made without their links, or one running none made with links | the C++ compiler, by a `static_assert` in `Control::Node` |
| A broken state machine: an unreachable state, a command no state acts on | ctrlgen, as Orion checks one |
| A calc's code misspelling a field or using it as the wrong type | the C++ compiler |
| A calc's code writing a field it only reads, or any it does not declare | the C++ compiler: its inputs are `const` references and it sees no other field |
| A calc no node's sources define, or whose sources leave out its `Init` or `Run` | the linker, or the C++ compiler for a calc with params |
| The generator and the runtime disagreeing on a type's size | the C++ compiler, by a `static_assert` per type |
| Two nodes built from different models | the receiver, which refuses the frame by its schema's hash and counts it |
| A frame for another node on a service several share | the receiver, which ignores it without counting |
| A link gone quiet | the node's code, from each message's receive time |
