# Docs

Each is a short read.

| | |
|---|---|
| [Model.md](Model.md) | the YAML format, its file names and how ctrlgen finds them: services, calcs and the nodes that instance them, the vehicle's manifest, fields, enums, telemetry, shares, commands, machines and `*.gen` files |
| [Generator.md](Generator.md) | what `ctrlgen` checks, its stages, and the C++ it writes per node |
| [Frames.md](Frames.md) | the telemetry frame every message uses, and the command frame |
| [StateMachines.md](StateMachines.md) | the machine's cycle, and how it matches Orion's |
| [Runtime.md](Runtime.md) | `src/control`: the portable runtime, its concepts and the node loop; and `src/sim`, simulation |
| [Platforms.md](Platforms.md) | `src/platform`: what a platform defines, its `main`, and the program header it runs |
| [Demo.md](Demo.md) | the demo flight, in one process and over UDP |

Where each mistake is caught:

| Mistake | Caught by |
|---|---|
| A property a file's kind does not take, or one it needs left out | ctrlgen, at its file and line |
| A file named but missing from its path, or a `name` that is not its file's | ctrlgen, where it is named |
| A service, constant, type or node enum a file names without importing what declares it | ctrlgen, naming the import |
| A misspelt field, type or enum member in a model file | ctrlgen, at its file and line; a misspelt field gets the nearest name |
| Sender and receiver disagreeing on a field's type | nothing to catch: a receiver's copy takes the sender's type |
| Two calc instances wired to one field, or one wired to a command's or machine's | ctrlgen, naming both writers |
| Two messages writing one received field | ctrlgen |
| A field renamed or retyped without its readers | ctrlgen, at each wire's line; at a calc's `Run` the C++ compiler |
| An instance wiring a port its calc lacks, an output to an element, or an input to an element out of range | ctrlgen, with the nearest port's name |
| A calc reading a field written later in the cycle without `prev`, or `prev` on one written earlier | ctrlgen, as Orion checks `#prev` |
| A phase naming no calc instance and no flag anything reads | ctrlgen, with the nearest instance's name |
| A manifest listing a node no file defines, or an override of a calc the node lacks | ctrlgen, with the nearest name |
| A manifest naming a physical node, a name too long for a frame, or a node in no manifest | ctrlgen |
| An exe recipe or the build's exe list out of step with the manifest | `./build.sh`, which rewrites them from it; `tools/manifest.py --check` reports it |
| A trigger ordering an enum or a bool, or a node's enum hiding the model's | ctrlgen |
| An enum command's ordinal that no member has | the receiver, which refuses it and counts it invalid |
| A frame past the MTU or its service's `max`, a console frame among them | ctrlgen |
| A share on a sink no node hears, a gate that is not a bool field of the sender, or a phase outside its period or between the sender's cycles | ctrlgen |
| Two names that collide once dots become underscores | ctrlgen |
| A telemetry, share or commands block on no service the model has, two services on one port, or a unicast service two nodes listen on | ctrlgen |
| A telemetry or share no node sends, one listed but never defined, or two in one file | ctrlgen |
| A share named for no route, or listed in the `share_tx` or `share_rx` of a node its name does not say sends or receives it | ctrlgen |
| A field a telemetry or share names that a node sending it lacks, or holds as another type | ctrlgen, at the file's line |
| A period that is not a whole number of the sender's cycles | ctrlgen |
| A broken state machine: an unreachable state, a command no state acts on | ctrlgen, as Orion checks one |
| A calc's code misspelling a field or using it as the wrong type | the C++ compiler |
| A calc's code writing a field it only reads, or any it does not declare | the C++ compiler: its inputs are `const` references and it sees no other field |
| A calc no node's sources define | the linker |
| The generator and the runtime disagreeing on a type's size | the C++ compiler, by a `static_assert` per type |
| Two nodes built from different models | the receiver, which refuses the frame by its schema's hash and counts it |
| A frame for another node on a service several share | the receiver, which ignores it without counting |
| A link gone quiet | the node's code, from each message's receive time |
