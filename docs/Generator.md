# The generator

`ctrlgen` is a C# program in [tools/ctrlgen](../tools/ctrlgen):

```
ctrlgen <configs-dir> [--calcs <calcs-dir>] -o <out-dir> -n <Namespace> [--mtu <bytes>]
```

The calcs are read from `--calcs`, or by default from the `calcs` directory beside the configs, when there is one.

It writes `<out-dir>/<namespace>/`, the namespace lowercased, and the build includes it as `"demo/fc1/Node.h"`.

Every namespace is PascalCase, as C#'s are, while folders stay lowercase:

| Namespace | Holds |
|---|---|
| `Demo` | the model's own: `-n Demo`, its enums, services and node list |
| `Demo::Fc1` | a physical node's code: its name, `fc1`, in PascalCase, with `Field` and `Command` tags inside |
| `Demo::Motor` | a node's enums, its machines' among them, which its physical nodes share |
| `Demo::Calc` | every calc |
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
| Expand | `Expander.cs` | runs each `*.gen` and reads every model file below the configs directory, then every calc below the calcs directory, each in path order |
| Parse | `Lexer.cs`, `Parser.cs` | one statement per line into declarations, `Syntax.cs` |
| Resolve | `Resolver.cs` | types every field, makes each node's fields from its calc instances' outputs and wires their inputs, makes each receiver's copies and receipts, checks every rule, `Model.cs` |
| Lower | `Ir/Lowering.cs` | the model as units of declarations, statements and expressions, `Ir/Nodes.cs` |
| Codegen | `Cpp/Codegen.cs` | the IR spelled as C++: names qualified where a member could hide them, runtime types, includes, `Cpp/Nodes.cs` |
| Render | `Render/CppRenderer.cs` | the C++ laid out as Nighthawk writes it |

The schema text, its MD5 and its DEFLATE'd stream are computed while resolving (`Schema.cs`). Machine diagrams
(`Graph.cs`) and `model.json` (`ModelJson.cs`) are written beside the headers.

## What it checks

Everything [Model.md](Model.md) says a model must be, and these across the whole system:

- **Fields:** every field a telemetry or share names is a field of each node listing it, named once and in full, and a misspelling gets the nearest name.
- **Definitions:** every telemetry and share is alone in its file, defined once, listed by some node, and sent every whole number of that node's cycles.
- **One writer per field:** a node's own fields are its calc instances' outputs, so two instances wired to one
  field, or one wired to a field a command or machine declares, are refused, naming both. Two messages carrying
  the same field to the same receiver are refused too.
- **Wires read what exists:** every input is wired to a field of its node, a member of a struct field or an element
  in range, with the port's type, a typedef's name included, so a rename or retype fails at every wire. An input written later in the cycle needs `prev`, and
  `prev` on one written earlier is refused.
- **Calcs are defined and instanced:** each calc is alone in its file in the calcs directory, defined once and
  instanced by some node. Each instance has a name of its own on its node, wires only ports and params its calc
  has, wires an output to a whole field, and sets every param without a default.
- **Constants:** each is declared once and evaluates exactly, with no loop through others, and no constant takes
  an enum member's name. A value is checked against the type where it is used, and a time goes only where a
  period or a tick does.
- **Structs and typedefs:** each is declared once, a struct alone in its `.struct` file, and named apart from every
  enum, primitive, node and generated name; no struct or typedef holds itself, or names a node's enum; a typedef
  names one value; and a struct is never a command.
- **Enums:** the model's are each alone in a `.enum` file, defined once, and named apart from every node, node
  type and generated name in the model's namespace, and no node's enum hides one. A trigger compares an enum or a
  bool only for equality, and an enum command's default is one of its members.
- **Machines and commands:** each is alone in its file, defined once and listed by some node, and a node lists one
  commands block at most.
- **Nodes and the vehicle:** each node is defined once and listed by the manifest, which a model has one of at
  most, alone in its file. The manifest lists physical nodes of nodes that exist, one at least per line, and names
  none; the names it gives them fit a frame's header and clash with no other. Each line under a manifest's node line
  overrides a calc instance its node has.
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
| `Specs.h` | the node's index, header name and `LISTENS`, a spec per telemetry and share it sends (schema, hash, size, divider, service), and a tag per command |
| `Messages.h` | a `static_assert` per type it packs, `Pack<Message>` per message, `Send`, `Receive` and `ReceiveCommand` |
| `Machines.h` | `Run<Machine>` per machine |
| `Calcs.h` | `Memory`, what each of its calc instances keeps, and `Run<Instance>` per instance, which binds the calc's views to the fields the instance is wired to and calls the calc's `Run` with the instance's params and memory |
| `Node.h` | `Node`, which `Control::Node` runs: its types, period, `Receive`, `Run` and `Send` |
| `Program.h` | `Program::node_t`, the node, which the node's own exe names as its program so it knows which node it is when it builds |

And per model, `Types.h`, in the namespace `<Namespace>`: the model's own enums.

And per node, `<Node>/Types.h`, in the namespace `<Namespace>::<Node>`: the enums the node declares, its
machines' among them, which every physical node of it shares.

And per calc, `calc/<Calc>.h`, in the namespace `<Namespace>::Calc`:
- `Inputs`, a `const` reference per input, and `Outputs`, a reference per output, each by the calc's own name for
  the port. A calc sees no other field, so it can write nothing else.
- `State`, what each instance keeps between cycles, and `Params`, what each instance sets.
- The declaration of `Run`, which the calc's sources define, taking only the parts the calc has:
  `Run(const Inputs& in, const Outputs& out, State& self, const Params& param, const Control::cycle_t& cycle)`.

Since a calc's views name no node and no field, one `Run` serves every instance, on any node, and a test can run
it on values of its own.

And per model: `Services.h` (an index per service and the `SERVICES` table), `Model.h` (every node, `NODE_COUNT`, `NODE_NAMES`, and `Nodes`, every node as one type), `RoundTrip.h`, `model.json`, and a `.dot`
per machine (with a `.pdf` beside it when Graphviz is installed).

`RoundTrip.h` holds a check per message and receiver and per command. Each packs values unlike every default,
receives them and compares them bit for bit. The tests run every one, so each message is exercised by
construction.

## Tests

`dotnet test tools/ctrlgen.tests` covers the parser, every check, calcs, nodes and the manifest, services, definitions, the model's copies,
the three emit stages and `*.gen` files. The C++ tests in [src/platform/Linux/tests](../src/platform/Linux/tests) compile a model that uses every type
and feature, and run it.
