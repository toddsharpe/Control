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

## The stages

A front end that knows no language turns the files into a checked model, which decides everything about the
vehicle; a language only spells it. Each stage is a folder of [tools/ctrlgen](../tools/ctrlgen):

| Stage | Where | What it does |
|---|---|---|
| Source | `Source/` | the kinds of file there are, in the one table every other stage goes by (`Kinds.cs`), where each is under the configs (`Layout.cs`), and the load (`Loader.cs`): the root file, then each file it names at the path its kind and name fix, in its kind's folder in the naming node's folder first, then its kind's folder and `imports/` at the top, running a `*.yaml.gen` where only that is there (`Sources.cs`), until nothing names a file unread |
| Syntax | `Syntax/` | each file's YAML, read by YamlDotNet, into declarations (`Syntax.cs`) by `Reader.cs`, each kind's properties from one table (`Shapes.cs`), which `--schemas` writes too, and each scalar's expression, type or condition by `Scalars.cs` |
| Analysis | `Analysis/` | the model, in stages a file each: `Analyzer.Declarations.cs` the services, constants, types and enums; `.Nodes.cs` the nodes, the physical nodes the manifest lists and what each listens on; `.Calcs.cs`, `.Machines.cs`, `.Commands.cs` and `.Messages.cs` each node's parts and what travels between them; `.Names.cs` what spans the whole model; `.Views.cs` the views each node binds. `Analyzer.cs` runs them in order and holds what they share, and `Evaluator.cs` evaluates each expression exactly |
| Model | `Model/` | what the vehicle is, which every language reads (`Model.cs`), its types and values (`Types.cs`) and each frame's schema, MD5 and stream (`Frame.cs`) |
| Outputs | `Outputs/` | what every language shares: `model.json` (`ModelJson.cs`), a diagram per machine (`Graph.cs`), the link budget (`Budget.cs`), and which round trips there are, with the values each packs (`RoundTrips.cs`) |
| Languages | `Languages/` | a folder per language, `Cpp/` the one yet, C++20: `Emitter.*.cs` writes each header straight from the model as declarations already spelled, each in a scope (`Scope.cs`), the namespace or type it is written in, which decides what no header then chooses line by line: a generated name is bare only at the namespace scope of its own namespace and in full inside every type, where a member could hide it (`Speller.cs`), and what a type declares is a static member. It writes data alone, types, constants and lists of them, and no function but a calc's declarations ([Data, not code](#data-not-code)). `Header.cs` keeps the includes a header's spelling has needed, and `Code.cs` lays the declarations out as C++ |

**A language decides nothing.** It is an `ILanguage` (`Languages/Language.cs`): its name, which `--lang` takes, the
words it keeps, the files a whole vehicle generates and the files a render of one file writes. What it spells, the
model has already settled, so a second language says the same thing as the first:
- **Each frame:** its schema, hash and size, each device's offset and the parts a view reaches it by
  (`MessageDefinition.Parts`), and each sender's divider, slot and service.
- **Each node's views** (`Node.Views`): everything reaches a node's fields through one, and the model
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

It reads nothing but the model, so no stage before it changes: `Cpp/` is the worked example, and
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

## Data, not code

ctrlgen writes what the vehicle is and never how it runs: every generated header holds only types, constants and
lists of them, and the only functions it declares are a calc's `Init` and `Run`, which the calc's sources define.
The templates of [src_demo/runtime](../src_demo/runtime) turn each list into the code a hand would have written, as
the program compiles ([Runtime.md](Runtime.md#generated-data)):

| Generated | Says | The runtime's |
|---|---|---|
| `Views::wires_t` | the field, constant or table each reference of a node's views is bound to | `Control::Bound`, in `Place.h` |
| `Node::init_t`, `Node::run_t` | each step of a node's dispatch: its calc and the views, memory, held frame, service or triple buffer it runs on | `Control::Steps`, in `Dispatch.h` |
| `Node::receive_t` | per service, the commands a node takes, the messages it holds and those it leaves | `Control::Handlers`, in `Receive.h` |
| a message's `send_t`, `take_t`, `gates_t` | where each part starts in the frame and is in the payload, and which fields gate it | `Control::Send` and `Control::Take`, in `Message.h` |
| a machine's `triggers_t`, `states_t` | its triggers' comparisons, and each state's phase, moves and events | `Control::Machine`, in `Machine.h` |
| a struct's or payload's `members_t` | its members in a frame's order | `Control::Put`, `Get`, `Same` and `Print` |
| `RoundTrips` | each message and receiver, and each command, to check, and the values each packs | `Control::Trips`, in `Trip.h` |

Each list names fields by pointers to members and types by name, so the compiler checks every one: a step whose
views are not its calc's, a part that is not its view's type or a command whose value is not its field's does not
compile. A machine, a message sent and a message taken are each a calc of the runtime's, so a dispatch is one
list of one kind of step.

## What it writes, per physical node

| File | Holds |
|---|---|
| `State.h` | `State`, what the node's calc instances write, and `Inputs`, what everything else writes for it, and a tag per field: its type, its name and `place_t`, where it is in its record |
| `Fields.h` | `STATE_FIELDS` and `INPUT_FIELDS`, a table of each record's fields by name, type and offset, of `sim/Field.h`'s rows, which only a simulation and the tests walk, so no node's own code includes it |
| `Specs.h` | the node's index, header name, `LISTENS` and `SENDS`, the services it puts a frame on, a spec per telemetry and share it sends, deriving from the file's own header and adding its name, `DIVIDER`, `SLOT` (its phase in cycles) and `SPEC`, a spec per share it publishes for its tasks, adding its name, `DIVIDER` and `SLOT`, a tag per command, deriving from its commands block's and adding its service and the node's name |
| `Messages.h` | a `static_assert` per type it packs, and `Inbox`, a `Control::held_t` per message it takes from each sender, its newest valid frame held until the step taking it |
| `Machines.h` | a struct per machine: its `Inputs`, what its triggers compare, and its `Outputs`, its state, the state it left, its pending command, tick, entry time, phase, block flags and outputs, each a view by place; `OUTPUTS`, its outputs' names, which a trace prints; `triggers_t`, the command each trigger raises and its comparisons; and `states_t`, each state's phase, the state each command moves it to and what each tick of it sets and raises |
| `Calcs.h` | `Memory`, what each of its calc instances keeps; `Receiver`, whose `Outputs` hold `rx.rejected`; `Overrides`, a view per step writing a field the operator may override; `Views`, through which everything reaches the node's fields: each instance's and machine's `Inputs` and `Outputs`, the `Inputs` of each message it sends or publishes and the `Outputs` of each it takes from each sender, frame or triple buffer, named `<Name>_in` and `<sender>_<Name>_out` as an instance's are, each overridden step's `<Name>_override`, its commands' `Outputs`, `<Commands>_out`, `Receiver_out`, and `Cycle_out`, a `Control::cycle_view_t` the runtime writes the node's cycle figures through; and its `wires_t`, a wire per reference in the order the views declare them, the place of a field in `State` or `Inputs`, a constant the views hold or a list input's table of its fields' addresses, by which `Control::Bound<Views>` binds each once, as the program compiles for a node, whose fields are static, and as a task starts |
| `Node.h` | `Node`, which `Control::Node` runs: its types, period, `ISOLATED`, `HAS_TASKS`, `init_t`, a step per calc instance to start, in the node's order, `run_t`, its dispatch, a step per machine, calc instance and message in the order it lists them, each its calc and what it runs on, a calc instance's with its params, a gated one's in `Control::Gated` with its machine's view and its flag's place, a message's ending in the frame it holds, the service it goes on or a task's triple buffer, and `receive_t`, a handler per service it listens on: where each command's value goes, the messages it holds and those it leaves |
| `Program.h` | `Program::node_t`, the node, which the node's own exe names as its program so it knows which node it is when it builds; `links_t`, its `Links` on the platform's triple buffer or `Control::NoLinks`; and `tasks_t`, a `Control::TaskList` of its tasks |
| `Links.h` | when it runs tasks, `Links`, a template over the platform's triple buffer, `Control::Links` of each share between it and its tasks, each buffer a `Control::stamped_t` of the share's `Payload` and when it was published |

And per task beside a physical node, in `<node>/<Task>/` and the namespace `<Namespace>::<Node>::<Task>`, as
`demo/fc1/fc_ctrl/`: its own `State.h`, `Fields.h`, `Machines.h` and `Calcs.h`, as a node's, `Specs.h`, a spec per share it
publishes for its node, with its `DIVIDER` and `SLOT`, and `Task.h`, `Task`, which `Control::Task` runs: its types,
period and rate, `init_t` and `run_t`, each share's step ending in its triple buffer, `Control::LINK<Share>`.

And per model, `Types.h`, in the namespace `<Namespace>`: the model's own enums, each with its members' names in a
`Control::Enum`, and its structs, each with `members_t`, its members in a frame's order.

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
- `Payload`, a struct of its fields, each at its default and nested by its dotted name, with `members_t`, where
  each is in the frame's order, so `Control::Put` and `Control::Get` pack and read a frame's payload through it.
  A `static_assert` checks the runtime packs it in the bytes ctrlgen counted.
- `Inputs`, a view of what a sender packs, its gates after them, and `Outputs`, a view of what a receiver unpacks
  and then the receipt counting it in, each a reference per part by place, which each node's `Views` binds once to
  its fields. A struct holding fields beside its members is reached a member at a time, since no reference holds
  both.
- `send_t`, a `Control::Part` per part of the sender's view, where it starts in the frame and where it is in the
  payload, a bool a `Control::Bit` among the frame's bools; `take_t`, the same for a receiver's; and `gates_t`,
  where the sender's view holds each gate.
- A share between a node and its task goes in no frame, and its triple buffer holds its `Payload` and when it was
  published, which its reader's `Outputs` receipt counts in; its header is
  the same, since its file alone cannot say where it goes.

And per commands block, `command/<Name>.h`, in the namespace `<Namespace>::Command::<Name>`: a tag per command,
its `type`, `NAME` and `HASH`, and `Outputs`, a view of each command's field and then the two counts of commands taken, valid and
not.

And per model: `Services.h` (an index per service and the `SERVICES` table, which says which are shared memory and how long each one's longest frame is), `Model.h` (every node, `NODE_COUNT` and `NODE_NAMES`), `RoundTrip.h`, `model.json`, and a `.dot`
per machine (with a `.pdf` beside it when Graphviz is installed).

`RoundTrip.h` lists a check per message and receiver and per command, which `Control::Trips` runs. Each packs
values unlike every default, receives them and compares them bit for bit. The tests run every one, so each message is exercised by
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
