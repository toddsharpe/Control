# The generator

`ctrlgen` is a C# program in [tools/ctrlgen](../tools/ctrlgen):

```
ctrlgen [--telem|--share|--cmd|--calc] <file> -o <out-dir> -n <Namespace> [--mtu <bytes>]
```

The file is where ctrlgen starts, and it reads only what that file names, and what those name in turn, each at the
path its kind and name fix ([Model.md](Model.md#how-ctrlgen-finds-the-files)). It never looks through a directory.
- **A manifest** generates the whole vehicle: every node it lists and every file they name.
- **A node file** renders each telemetry, share, commands block and calc the node names, as each would render alone.
- **A telemetry, share, commands block or calc** renders alone. `--telem`, `--share`, `--cmd` or `--calc` before it
  says which kind it must be.

## One file alone

A telemetry, share, commands block or calc stands alone: its file types everything it names and imports what
declares those types, so its header needs no manifest. ctrlgen renders it to the header the whole vehicle writes for
it, byte for byte:

```
ctrlgen demo/configs/Fc/FcTelemetry_telem.yaml -o build/gen -n Demo   # writes build/gen/demo/message/FcTelemetry.h
ctrlgen demo/configs/Fc/Fc_node.yaml -o build/gen -n Demo            # writes the header of each file Fc names
```

- **It reads the file and what it imports**, and theirs in turn: the services, constants, types, enums and structs
  it names, and the node files whose enums it names, as `Fc.Flight_State`. A file naming only primitives and
  numbers imports nothing; one importing its services is checked against its service's `max`.
- **Only the file is checked**, and the declarations it names; a share's route is a name until the nodes list it.
  Every node naming it is checked against it when the whole vehicle builds.
- **It writes only that header**, which includes the type headers the whole vehicle writes for what it names.

It writes `<out-dir>/<namespace>/`, the namespace lowercased, and the build includes it as `"demo/fc1/Node.h"`.

Every namespace is PascalCase, as C#'s are, while folders stay lowercase:

| Namespace | Holds |
|---|---|
| `Demo` | the model's own: `-n Demo`, its enums, services and node list |
| `Demo::Fc1` | a physical node's code: its name, `fc1`, in PascalCase, with `Field` and `Command` tags inside |
| `Demo::Motor` | a node's enums, its machines' among them, which its physical nodes share |
| `Demo::Calc` | every calc |
| `Demo::Message` | every telemetry and share, as its file alone defines it |
| `Demo::Command` | every commands block, as its file alone defines it |
| `Demo::Service` | an index per service |
| `Program` | a node's program, which its exe's `main` runs |
| `Control`, `Sim` | the runtime, and what only a simulation uses |
[tools/scripts/generate.sh](../tools/scripts/generate.sh) builds it when its sources change and runs it before
each exe compiles; exes build at once, so the script holds a lock. A model with errors prints every one as
`file:line: error: ...` and writes nothing.

## The stages

Orion's backend lowers its program to a structured IR that names no target, spells that as a target's code, then
renders text. ctrlgen keeps the same three steps after its front end:

| Stage | Where | What it does |
|---|---|---|
| Load | `Expander.cs` | reads the root file, then each file it names at the path its kind and name fix, in the naming node's folder first, running a `*.yaml.gen` where only that is there, until nothing names a file unread |
| Parse | `Parser.cs`, `Lexer.cs` | each file's YAML, read by YamlDotNet, into declarations, its scalars' expressions and types by the lexer, `Syntax.cs` |
| Resolve | `Resolver.cs` | types every field, makes each node's fields from its calc instances' outputs and wires their inputs, makes each receiver's copies and receipts, checks every rule, `Model.cs` |
| Lower | `Ir/Lowering.cs` | the model as units of declarations, statements and expressions, `Ir/Nodes.cs` |
| Codegen | `Cpp/Codegen.cs` | the IR spelled as C++: names qualified where a member could hide them, runtime types, includes, `Cpp/Nodes.cs` |
| Render | `Render/CppRenderer.cs` | the C++ laid out as Nighthawk writes it |

The schema text, its MD5 and its DEFLATE'd stream are computed while resolving (`Schema.cs`). Machine diagrams
(`Graph.cs`) and `model.json` (`ModelJson.cs`) are written beside the headers.

## What it checks

Everything [Model.md](Model.md) says a model must be, and these across the whole system:

- **Files:** every file a file names is at its path, every file's `name` is its file's, and every service, constant,
  type and node enum a file names is declared in the file or one it imports, through any number of others.

- **Fields:** every field a telemetry or share names is a field of each node listing it, or a member of one, named
  once and in full, of the type the file gives it, a typedef's name included, and a misspelling gets the nearest
  name. No frame carries a field and a member of it.
- **Definitions:** every telemetry and share is alone in its file, defined once, sent by some node, and sent every
  whole number of that node's cycles, at a phase within its period that is a whole number of them too, and only
  while its gates, bool fields of the sender, are all true. A share is named for its route, `<Sender>_to_<Receiver>`,
  which the sender's `share_tx` and the receiver's `share_rx` agree with.
- **Services:** every frame fits its service's `max`, a console's 1423 bytes among them, and a share never goes on
  a sink, which no node hears.
- **Consoles:** a node has one at most, in its node file, on a service the model has, to a ground the manifest
  lists unless it goes on a sink.
- **Files that stand alone:** a calc, telemetry, share or commands block types everything it names, and names a
  node's enum by its node, `Fc.Flight_State`, never by a physical node, which only the manifest knows.
- **One writer per field:** a node's own fields are its calc instances' outputs, so two instances wired to one
  field, or one wired to a field a command or machine declares, are refused, naming both. Two messages carrying
  the same field to the same receiver are refused too.
- **Wires read what exists:** every input is wired to a field of its node, a member of a struct field or an element
  in range, with the port's type, a typedef's name included, so a rename or retype fails at every wire. An input written later in the cycle needs `prev`, and
  `prev` on one written earlier is refused.
- **Calcs are defined and instanced:** each calc is alone in its file, defined once and instanced by some node. Each instance has a name of its own on its node, wires only ports and params its calc
  has, wires an output to a whole field, and sets every param without a default.
- **Constants:** each is declared once and evaluates exactly, with no loop through others, and no constant takes
  an enum member's name. A value is checked against the type where it is used, and a time goes only where a
  period, a phase or a sequence's time does.
- **Structs and typedefs:** each is declared once, a struct alone in its `_struct.yaml` file, and named apart from every
  enum, primitive, node and generated name; no struct or typedef holds itself, or names a node's enum; a typedef
  names one value; and a struct is never a command.
- **Enums:** the model's are each alone in an `_enum.yaml` file, defined once, and named apart from every node, node
  type and generated name in the model's namespace, and no node's enum hides one. A trigger compares an enum or a
  bool only for equality, and an enum command's default is one of its members.
- **Machines and commands:** each is alone in its file, defined once and listed by some node, and a node lists one
  commands block at most.
- **Nodes and the vehicle:** each node is defined once and listed by the manifest, which a model has one of at
  most, alone in its file. The manifest lists physical nodes of nodes that exist, one at least per entry, and names
  none; the names it gives them fit a frame's header and clash with no other. Each of a manifest entry's overrides
  is of a calc instance its node has.
- **Phases:** each instance a phase names is gated by one machine, and any other name a phase enables is read by
  something.
- **Distinct frames:** a receiver can tell every message it takes apart by its schema's hash.
- **Frame size:** every frame fits the MTU (1472 bytes by default), and every schema fits the fragments
  decode.py accepts.
- **Distinct names:** within a node, no two fields share a name, or spell one name once dots become
  underscores, and no field is also a group. No enum, message or machine takes a name the node's namespace
  already holds.
- **Commands:** no two of a node's commands share a CRC-32.
- **State machines:** every rule in [StateMachines.md](StateMachines.md).
- **Forwarding:** fields forwarded between nodes settle; ones that forward each other in a loop are refused.

## What it writes, per physical node

| File | Holds |
|---|---|
| `State.h` | `State`, what the node's calc instances write, and `Inputs`, what generated code writes. Also a table of each one's fields, and a tag per field |
| `Specs.h` | the node's index, header name and `LISTENS`, a spec per telemetry and share it sends, deriving from the file's own header and adding its name, `DIVIDER`, `SLOT` (its phase in cycles), service and `SPEC`, a tag per command, deriving from its commands block's and adding its service and the node's name, and with a console a `Console` tag naming its service |
| `Messages.h` | a `static_assert` per type it packs, `Pack<Message>` per message; `Send`, which sends each message in its slot while its gates hold, then a console frame; `Receive`, which takes messages and commands and shows the consoles that come to it; and `ReceiveCommand` |
| `Machines.h` | `Run<Machine>` per machine |
| `Calcs.h` | `Memory`, what each of its calc instances keeps, and `Run<Instance>` per instance, which binds the calc's views to the fields the instance is wired to and calls the calc's `Run` with its memory and its params as the template argument; and `Init<Instance>` likewise for a calc with `init` |
| `Node.h` | `Node`, which `Control::Node` runs: its types, period, `CONSOLE`, `Init`, which starts each instance with an `Init` in the node's order, `Receive`, `Run` and `Send` |
| `Program.h` | `Program::node_t`, the node, which the node's own exe names as its program so it knows which node it is when it builds |

And per model, `Types.h`, in the namespace `<Namespace>`: the model's own enums.

And per node, `<Node>/Types.h`, in the namespace `<Namespace>::<Node>`: the enums the node declares, its
machines' among them, which every physical node of it shares.

And per calc, `calc/<Calc>.h`, in the namespace `<Namespace>::Calc`:
- `Inputs`, a `const` reference per input, and `Outputs`, a reference per output, each by the calc's own name for
  the port. A calc sees no other field, so it can write nothing else.
- `State`, what each instance keeps between cycles, and `Params`, what each instance sets.
- The declaration of `Run`, which the calc's sources define, taking only the parts the calc has, and with `init`
  of `Init`, which takes the same but the cycle. With params each is a template on them:
  `template <Params param> static void Run(const Inputs& in, const Outputs& out, State& self, const Control::cycle_t& cycle)`.

Since a calc's views name no node and no field, one `Run` serves every instance, on any node, and a test can run
it on values of its own.

And per calc with params, `calc/instances/<Calc>.h`: an explicit instantiation of `Init` and `Run` for each set of
params the model's instances give, once however many instances share it, which the calc's sources include after
they define the templates. It is the whole model's, so a render of the calc alone writes none.

And per telemetry and share, `message/<Name>.h`, in the namespace `<Namespace>::Message`, from its file alone:
- `NAME`, `SCHEMA_TEXT`, `SCHEMA` (the DEFLATE'd stream), `HASH`, `FRAGMENTS`, `SIZE`, `PERIOD` and `PHASE`, the
  same whichever node sends it.
- `Payload`, a struct of its fields, each at its default and nested by its dotted name, with an `Each` that hands
  them out in the frame's order, so `Control::Put` and `Control::Get` pack and read a frame's payload through it.
  A `static_assert` checks the runtime packs it in the bytes ctrlgen counted.

And per commands block, `command/<Name>.h`, in the namespace `<Namespace>::Command::<Name>`: a tag per command,
its `type`, `NAME` and `HASH`.

And per model: `Services.h` (an index per service and the `SERVICES` table), `Model.h` (every node, `NODE_COUNT`, `NODE_NAMES`, and `Nodes`, every node as one type), `RoundTrip.h`, `model.json`, and a `.dot`
per machine (with a `.pdf` beside it when Graphviz is installed).

`RoundTrip.h` holds a check per message and receiver and per command. Each packs values unlike every default,
receives them and compares them bit for bit. The tests run every one, so each message is exercised by
construction.

## Tests

`dotnet test tools/ctrlgen.tests` covers the parser, loading and imports, every check, calcs, nodes and the manifest, services, definitions, the model's copies,
the three emit stages and `*.gen` files. The C++ tests in [src/platform/Linux/tests](../src/platform/Linux/tests) compile a model that uses every type
and feature, and run it.
