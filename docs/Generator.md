# The generator

`ctrlgen` is a C# program in [tools/ctrlgen](../tools/ctrlgen):

```
ctrlgen [--telem|--share|--cmd|--calc] <file> -o <out-dir> [-n <Namespace>] [--lang cpp] [--mtu <bytes>]
ctrlgen --budget [--telem|--share] <file>
ctrlgen --schemas <dir>
```

The file is where ctrlgen starts, and it reads only what that file names, and what those name in turn, each at the
path its kind and name fix ([Model.md](Model.md#how-ctrlgen-finds-the-files)). It never looks through a directory.
- **A manifest** generates the whole vehicle: every node it lists and every file they name.
- **A node file** renders each telemetry, share, commands block and calc the node names, as each would render alone.
- **A telemetry, share, commands block or calc** renders alone. `--telem`, `--share`, `--cmd` or `--calc` before it
  says which kind it must be.
- **`-n`** names the root namespace every generated name goes in, as the build's `-n demo`. Every run needs it;
  ctrlgen assumes none.
- **`--lang`** names the languages to write, a comma between them; `cpp` is the only one yet, and the one written
  when none is named.
- **`--budget`** works out link budgets from any of those files, writing nothing ([Link budgets](#link-budgets)).
- **`--schemas`** writes a JSON Schema per kind of file, as [tools/schemas](../tools/schemas) holds
  ([Model.md](Model.md#editors)).

## Link budgets

`ctrlgen --budget <file>` works out the link budget of each service whose entry names a `limit`
([Model.md](Model.md#services)): what it carries each second, each frame counted as the datagram its address
carries, its 28 bytes of IPv4 and UDP headers with it, and a link's own framing, Ethernet's or a radio's, not.

```
fc1_to_pad1_radio, 239.255.47.4:47203, limit 9600 bit/s
  fc1.fc_radio            every 100 ms      76 B     10/s    8.3 kbit/s  while flight.radio.enabled
  total                                              10/s    8.3 kbit/s  87% of its limit
```

- **From a manifest** it counts every frame each physical node sends on each limited service, so two motors'
  telemetry counts twice.
- **From a node or telemetry file** it counts each frame once, as one sender sends it, on the limited services
  the file names; a share names none, since it goes on the service named for each sender and receiver.
- **A frame goes as if its gates hold**, so a budget is what a service carries at most; its gates end its row.
- **Every row's columns line up** across the services, so one service's load reads against another's.
- **Commands** go when the operator sends them, so they are listed but not counted.
- **A limit in bits per second** fails a budget past it: ctrlgen prints the budget, names each service past its
  limit and exits 1. `limit: show` only reports.

[tools/scripts/budget.sh](../tools/scripts/budget.sh) runs it on any of those files and keeps the report in
`build/budget/<file>.txt`. The demo's Makefile runs it on the manifest whenever the model changes, so a vehicle's build fails
when one of its services is past its limit.

## One file alone

A telemetry, share, commands block or calc stands alone: its file types everything it names and imports what
declares those types, so its header needs no manifest. ctrlgen renders it to the header the whole vehicle writes for
it, byte for byte:

```
ctrlgen src_demo/nodes/fc/telem/fc_telemetry_telem.yaml -o build/gen -n demo   # writes build/gen/demo/message/fc_telemetry.h
ctrlgen src_demo/nodes/fc/fc_node.yaml -o build/gen -n demo                    # writes the header of each file fc names
```

- **It finds the configs** from where the file is: a node's file in `nodes/<node>/` or `node/`, a file in a kind's
  folder in `nodes/<node>/`, as `nodes/fc/telem/`, and any other in its kind's folder or `imports/` at the top. A
  file anywhere else is an error saying where it goes.

- **It reads the file and what it imports**, and theirs in turn: the services, constants, types, enums and structs
  it names, and the node files whose enums it names, as `fc.flight_State`. A file naming only primitives and
  numbers imports nothing; one importing its services is checked against its service's `max`.
- **Only the file is checked**, and the declarations it names; where a share goes is up to the nodes' entries.
  Every node naming it is checked against it when the whole vehicle builds.
- **It writes only that header**, which includes the type headers the whole vehicle writes for what it names.

It writes `<out-dir>/<namespace>/`, the namespace lowercased, and the build includes it as `"demo/fc1/Node.h"`.

Every namespace below `-n`'s is a name as the model writes it, never recased:

| Namespace | Holds |
|---|---|
| `Demo` | the model's own: `-n demo`, its enums, services and node list |
| `demo::fc1` | a physical node's code: its name, `fc1`, with `Field` and `Command` tags inside |
| `demo::motor` | a node's enums, its machines' among them, which its physical nodes share |
| `demo::Calc` | every calc |
| `demo::Message` | every telemetry and share, as its file alone defines it |
| `demo::Command` | every commands block, as its file alone defines it |
| `demo::Service` | an index per service |
| `Program` | a node's program, which its exe's `main` runs |
| `Control`, `Sim` | the runtime, and what only a simulation uses |
[tools/scripts/publish.sh](../tools/scripts/publish.sh) publishes it natively with NativeAOT, built for size: one
executable of about 5 MB that needs no .NET. Pushing a `v*` tag runs [release.yml](../.github/workflows/release.yml),
which builds it for Linux x64 and arm64, macOS arm64 and Windows x64, checks each build generates the demo and the
test model byte for byte, and publishes the archives, with their SHA-256 sums, as the tag's release; a pull request
changing ctrlgen builds and checks them without releasing. [tools/scripts/generate.sh](../tools/scripts/generate.sh) builds it when its sources change and runs it as
the first step of the demo's Makefile, before anything compiles. Building the tests under `make -j` generates the test model beside the vehicle's, so the script holds a lock. A model with errors prints every one as
`file:line: error: ...` and writes nothing.

## The phases

A front end that knows no language turns the files into a checked model, which decides everything about the
vehicle; a language only spells it. `Generator.cs` runs five phases in order, each a folder or two of
[tools/ctrlgen](../tools/ctrlgen), and writes nothing unless the first four report no error:

| Phase | Where | What it does |
|---|---|---|
| 1. Parse | `Source/` | the kinds of file there are, in the one table every other phase goes by (`Kinds.cs`), where each is under the configs (`Layout.cs`), and the load (`Loader.cs`): the root file, then each file it names at the path its kind and name fix, in its kind's folder in the naming node's folder first, then its kind's folder and `imports/` at the top, running a `*.yaml.gen` where only that is there (`Sources.cs`), until nothing names a file unread |
| | `Syntax/` | each file's YAML, read by YamlDotNet, into declarations (`Syntax.cs`) by `Reader.cs`, each kind's properties from one table (`Shapes.cs`), which `--schemas` writes too, and each scalar's expression, type or condition by `Scalars.cs` |
| 2. Build | `Build/` | the model as the files declare it, a step a file: `Builder.Declarations.cs` the services, constants, types and enums; `.Nodes.cs` the nodes, the physical nodes the manifest lists and their tasks; `.Calcs.cs`, `.Machines.cs`, `.Commands.cs` and `.Messages.cs` each node's parts and what travels between them. `Builder.cs` runs them in order, `Evaluator.cs` evaluates each expression exactly and `Visibility.cs` says what each file sees. It reports only what stops it making a thing: a name that resolves to nothing, a value that does not evaluate, an import that hides something, or a second thing of one name. It hands on a `Draft`, the model and what the files write of fields that do not exist yet |
| 3. Add | `Add/` | everything the model holds that no file writes: `Adder.Fields.cs` each frame's schema, each machine's own fields, the operator's overrides and each node's cycle figures; `.Copies.cs` what each message carries, each receiver's copies and receipts; `.Readers.cs` each trigger's conditions and each calc instance's inputs, connected to the fields they name; `.Services.cs` what each node listens and sends on; `.Views.cs` the views each node binds. Only `.Readers.cs` reports, where a name finds no field once the copies exist |
| 4. Validate | `Validate/` | every rule that can be stated over the finished model, which it reads and never writes: `Validator.Declarations.cs`, `.Calcs.cs`, `.Machines.cs`, `.Commands.cs` and `.Messages.cs` the rules over each part, `.Names.cs` the names that would collide in generated code, and `Identifiers.cs` what a name must be to be spelled in each language written |
| 5. Generate | `Languages/` | a folder per language, `Cpp/` the one yet, C++20: `Emitter.*.cs` writes each header straight from the model as declarations already spelled, each in a scope (`Scope.cs`), the namespace or type it is written in, which decides what no header then chooses line by line: a generated name is bare only at the namespace scope of its own namespace and in full inside every type, where a member could hide it (`Speller.cs`), what a type declares is a static member, and a parameter is marked unused exactly when its body never names it. `Header.cs` keeps the includes a header's spelling has needed, and `Code.cs` lays the declarations out as C++ |
| | `Outputs/` | what every language shares: `model.json` (`ModelJson.cs`), a diagram per machine (`Graph.cs`), the link budget (`Budget.cs`), and which round trips there are, with the values each packs (`RoundTrips.cs`) |

`Model/` is what the phases pass between them and every language reads: what the vehicle is (`Model.cs`), its types
and values (`Types.cs`), each frame's schema, MD5 and stream (`Frame.cs`), and how a path reaches a node's field
(`Lookup.cs`).

**A language decides nothing.** It is an `ILanguage` (`Languages/Language.cs`): its name, which `--lang` takes, the
words it keeps, the files a whole vehicle generates and the files a render of one file writes. What it spells, the
model has already settled, so a second language says the same thing as the first:
- **Each frame:** its schema, hash and size, each device's offset and the parts a view reaches it by
  (`MessageDefinition.Parts`), and each sender's divider, slot and service.
- **Each node's views** (`Node.Views`): everything generated reaches a node's fields through one, and the model
  binds each, slot by slot, to the field, member, element or constant it is wired to, so no language works a wire
  out for itself.
- **Each node's handlers** (`Node.Handlers`): per service it listens on, whether its commands come there, and
  the messages it takes and leaves.
- **Each node's dispatch** (`Node.Dispatch`), its calc instances' params, each distinct set of them once
  (`Calc.DistinctParams`), and its machines' states, transitions, sequences and phases.
- **Each round trip** (`RoundTrips`): the message and receiver, or the command, it checks, and the values it packs.

### Adding a language

A language is a folder beside `Languages/Cpp/` and one line:
1. **Write an `ILanguage`:** its `Name`, as `rust`, what an error calls it, `Rust`, its `Keywords`, and `Vehicle` and
   `Standalone`, each giving files by their path under the out-dir and their text, from the `Model` alone.
2. **List it** in `Languages.All`. `--lang rust` then writes it, `--lang cpp,rust` writes both into one out-dir from
   one model, and the usage line names it.

It reads nothing but the model, so no phase before it changes: `Cpp/` is the worked example, and
`CodeWriter` and `NameTree`, which lay out indented text and nest dotted names, are any language's to use. A model is
checked the same whatever is written, but for one rule: a name is refused as a keyword only of the languages the run
writes, so a model need not avoid the keywords of a language it is never written in.

## What it checks

Everything [Model.md](Model.md) says a model must be, and these across the whole system:

- **Files:** every file a file names is at its path, every file's `name` is its file's, and every service, constant,
  type and node enum a file names is declared in the file or one it imports, through any number of others.

- **Fields:** every field a telemetry or share names is a field of each node listing it, or a member of one, named
  once and in full, of the type the file gives it, a typedef's name included, and a misspelling gets the nearest
  name. No frame carries a field and a member of it.
- **Definitions:** every telemetry and share is alone in its file, defined once, sent by some node, and sent every
  whole number of that node's cycles and taken every whole number of each receiver's, at a phase within its period
  that is a whole number of the sender's cycles too, and only while its gates, bool fields of the sender, are all
  true. A share goes to the one physical node each of its sender's `share_tx` steps names, on the service the model
  declares for the two, `<sender>_to_<receiver>`, or for the two and its link, `<sender>_to_<receiver>_<link>`, when
  its file names one, each receiver naming the sender back in a `share_rx` step of its
  own, and a node's name stands for none of them.
- **Overrides:** a physical node writing a field the operator may override names a commands block, whose service
  its override commands come on, and a telemetry carrying such a field carries its `_ctrl`, `_override` and
  `_operator` beside it ([Model.md](Model.md#operator-overrides)).
- **Order:** no `telemetry` or `share_tx` step sends a field, or reads a gate, that a later step of its node's
  dispatch writes, and an input reads with `prev` exactly the copies a later `share_rx` step takes.
- **Services:** every frame fits its service's `max`. A shared-memory service has no address or port and carries one share, from one
  physical node to one other, and no telemetry or commands.
- **Files that stand alone:** a calc, telemetry, share or commands block types everything it names, and names a
  node's enum by its node, `fc.flight_State`, never by a physical node, which only the manifest knows.
- **One writer per field:** a node's own fields are its calc instances' outputs, so two instances wired to one
  field, or one wired to a field a command or machine declares, are refused, naming both. Two of one sender's
  messages carrying the same field to a receiver fill its one copy, each with a receipt of its own; a receiver's
  copy is named for its sender, so no two senders' meet, but two tasks sending one field to their node are refused.
- **Wires read what exists:** every input is wired to a field of its node, a member of a struct field or an element
  in range, with the port's type, a typedef's name included, so a rename or retype fails at every wire, or is given
  a constant of its type. An input written later in the cycle needs `prev`, and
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
  commands block at most. A machine is defined once at the top and once in each node's folder, where it is that
  node's alone. No command takes the name `Outputs` or starts with `Receipt`, which the block's view uses. No calc instance, machine or message
  takes another's view's name in its node's `Views`.
- **Nodes and the vehicle:** each node is defined once and listed by the manifest, which a model has one of at
  most, alone in its file. The manifest lists physical nodes of nodes that exist, one per entry, each by the name
  the entry gives it, which fits a frame's header and clashes with no other. Each of a manifest entry's overrides
  is of a calc instance its node has.
- **Phases:** each instance a phase names is gated by one machine, and any other name a phase enables is read by
  something.
- **Tasks:** each task is alone in its file and runs beside one node, which lists it once; it takes no telemetry
  or commands, and its machines do not trace. A share between a node and its task goes every whole number of its
  sender's cycles, as a frame does, on a shared-memory service no other share uses, but for the same share between
  another physical node of the node and its own task, and none goes between a task and a node not its own or between
  two tasks. A copy a share between them makes keeps its field's name, so one the reader also writes is refused.
- **Distinct frames:** a receiver can tell every message it takes apart by its schema's hash.
- **Frame size:** every frame fits the MTU (1472 bytes by default), and every schema fits the fragments
  decode.py accepts.
- **Distinct names:** within a node, no two fields share a name, or spell one name once dots become
  underscores, and no field is also a group but a struct field, whose fields beside its members take none of
  their names. No enum, message or machine takes a name the node's namespace already holds.
- **Commands:** no two of a node's commands share a CRC-32.
- **State machines:** every rule in [StateMachines.md](StateMachines.md).
- **Forwarding:** fields forwarded between nodes settle; ones that forward each other in a loop are refused.

## What it writes, per physical node

| File | Holds |
|---|---|
| `State.h` | `State`, what the node's calc instances write, and `Inputs`, what generated code writes, and a tag per field |
| `Fields.h` | `STATE_FIELDS` and `INPUT_FIELDS`, a table of each record's fields by name, type and offset, of `sim/Field.h`'s rows, which only a simulation and the tests walk, so no node's own code includes it |
| `Specs.h` | the node's index, header name, `LISTENS` and `SENDS`, the services it puts a frame on, a spec per telemetry and share it sends, deriving from the file's own header and adding its name, `DIVIDER`, `SLOT` (its phase in cycles) and `SPEC`, a spec per share it publishes for its tasks, adding its name, `DIVIDER` and `SLOT`, a tag per command, deriving from its commands block's and adding its service and the node's name |
| `Messages.h` | a `static_assert` per type it packs; `Inbox`, a `Control::held_t` per message it takes from each sender, its newest valid frame held until the step taking it; `Pack<Message>` per message it sends, from the message's `Inputs`, and `Send<Message>`, its step, which sends it on the service the step's route names in its slot while its gates hold, reading both through the message's view in `Views`; `Unpack<Message>` per message it takes, into the frame it holds; `Take<sender>_<Message>` per message it takes from each sender, its step, which copies the newest frame held into the message's `Outputs`, counts it in and clears the receipt's `connected` when one was due and did not come; `Receive_<Service>` per service the node listens on, which holds the messages and takes the commands that come to it there,; `Receive`, which hands a frame to the handler of the service it came in on, counting what nothing in the model sends through `Receiver_out`; and `ReceiveCommand`, which takes a command through the block's `Outputs` and counts it in, valid or not |
| `Machines.h` | a struct per machine, as a calc's header is: its `Inputs`, what its triggers compare, its `Outputs`, its state, pending command, tick, entry time, phase, block flags and outputs by its own names, and `Run` on them |
| `Calcs.h` | `Memory`, what each of its calc instances keeps; `Receiver`, whose `Outputs` hold `rx.rejected`; `Views`, through which everything generated reaches the node's fields: each instance's and machine's `Inputs` and `Outputs`, the `Inputs` of each message it sends or publishes and the `Outputs` of each it takes from each sender, frame or triple buffer, named `<Name>_in` and `<sender>_<Name>_out` as an instance's are, its commands' `Outputs`, `<Commands>_out`, `Receiver_out`, and `Cycle_out`, a `Control::cycle_view_t` the runtime writes the node's cycle figures through, which its `constexpr` constructor binds once to the fields the instance is wired to, as the program compiles for a node, whose fields are static, and as a task starts, a list input's to a table of their addresses; and `Run<Instance>` per instance, which calls the calc's `Run` with its views, its memory and its params as the template argument, and `Init<Instance>` likewise |
| `Node.h` | when it runs tasks, `Take<Task>_<Share>` per share it takes from one, which copies the newest slot through the share's `Outputs`, counts it in and clears the receipt's `connected` when one was due and did not come, and `Publish<Share>` per share it gives one, which fills its buffer through the share's `Inputs` on its cycles, stamps it and publishes it; and `Node`, which `Control::Node` runs: its types, period, `ISOLATED`, `HAS_TASKS`, `Init`, which starts each instance in the node's order, `Receive`, and `Run`, which runs its dispatch, each machine, calc instance and message step in the order it lists them |
| `Program.h` | `Program::node_t`, the node, which the node's own exe names as its program so it knows which node it is when it builds; `links_t`, its `Links` on the platform's triple buffer or `Control::NoLinks`; and `tasks_t`, a `Control::TaskList` of its tasks |
| `Links.h` | when it runs tasks, `Links`, a template over the platform's triple buffer holding one per share between it and its tasks, each a `Control::stamped_t` of the share's `Payload` and when it was published |

And per task beside a physical node, in `<node>/<Task>/` and the namespace `<Namespace>::<Node>::<Task>`, as
`demo/fc1/fc_ctrl/`: its own `State.h`, `Fields.h`, `Machines.h` and `Calcs.h`, as a node's, `Specs.h`, a spec per share it
publishes for its node, with its `DIVIDER` and `SLOT`, and `Task.h`, a `Take` and a `Publish` per share as a node's,
and `Task`, which `Control::Task` runs: its types, period and rate, `Init` and `Run`.

And per model, `Types.h`, in the namespace `<Namespace>`: the model's own enums.

And per node and task, `<Node>/Types.h`, in the namespace `<Namespace>::<Node>`: the enums it declares, its
machines' among them, which every physical node of it, or every one it runs beside, shares.

And per calc, `calc/<Calc>.h`, in the namespace `<Namespace>::Calc`:
- `Inputs`, a `const` reference per input, or a `Control::List` per list input, reading each field through its
  address, and `Outputs`, a reference per output, each by the calc's own name for the port. A calc sees no other
  field, so it can write nothing else.
- `State`, what each instance keeps between cycles, and `Params`, what each instance sets.
- The declarations of `Init` and `Run`, which the calc's sources define, `Run` taking only the parts the calc has
  and `Init` the same but the cycle. With params each is a template on them:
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
- `Inputs`, a view of what a sender packs, its gates among them, and `Outputs`, a view of what a receiver unpacks
  and the `Receipt` counting it in, each a reference by the message's own names, which each node's `Views` binds
  once to its fields. A struct holding fields beside its members is reached a member at a time, since no
  reference holds both. So no device may start with `Receipt`, nor a message be named `Inputs` or `Outputs`.
- A share between a node and its task goes in no frame, and its triple buffer holds its `Payload` and when it was
  published, which its reader's `Outputs` receipt counts in; its header is
  the same, since its file alone cannot say where it goes.

And per commands block, `command/<Name>.h`, in the namespace `<Namespace>::Command::<Name>`: a tag per command,
its `type`, `NAME` and `HASH`.

And per model: `Services.h` (an index per service and the `SERVICES` table, which says which are shared memory and how long each one's longest frame is), `Model.h` (every node, `NODE_COUNT` and `NODE_NAMES`), `RoundTrip.h`, `model.json`, and a `.dot`
per machine (with a `.pdf` beside it when Graphviz is installed).

`RoundTrip.h` holds a check per message and receiver and per command. Each packs values unlike every default,
receives them and compares them bit for bit. The tests run every one, so each message is exercised by
construction.

## Tests

`dotnet test tools/ctrlgen.tests` covers the reader, loading and imports, every check, calcs, nodes and the manifest, services, definitions, the model's copies,
what the C++ language writes, a second language written beside it and `*.gen` files.
- **The golden list,** [golden.sha256](../tools/ctrlgen.tests/golden.sha256), holds the SHA-256 of every file the
  demo and the test model generate, so a change that moves any generated byte fails, naming the file; a change
  meant to rewrites it with `CTRLGEN_GOLDEN=update dotnet test tools/ctrlgen.tests`, and `sha256sum -c`, or
  [tools/golden.py](../tools/golden.py) where there is none, checks a tree in `build/gen` against it.
- **The schemas** in [tools/schemas](../tools/schemas) are checked to be the ones ctrlgen writes, and the same
  variable rewrites them. The C++ tests in [src_demo/platform/linux/tests](../src_demo/platform/linux/tests) compile a model that uses every type
and feature, and run it.
