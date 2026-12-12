# The runtime

[src_demo/runtime](../src_demo/runtime) is what turns generated data into code and what runs a node and its tasks. It is portable: it allocates
nothing, uses no exceptions, RTTI or virtual functions, and reaches the system only through `Platform.h`, which
each platform under [src_demo/platform](../src_demo/platform) defines ([Platforms.md](Platforms.md)). What only a simulation
uses is apart, in [src_demo/sim](../src_demo/sim) ([Simulation](#simulation)).

| File | |
|---|---|
| `Time.h` | `nano_t`, and `MICROSECOND`, `MILLISECOND`, `SECOND` |
| `Calc.h` | `cycle_t`, the time, period and count every calc's `Run` is given, and its `Dt()` in seconds |
| `Cycle.h` | `cycle_view_t`, the view a physical node's cycle figures are written through, which its generated `Views` holds as `Cycle_out` |
| `Wire.h` | `Put`, `Get` and `Same` for every field type, a struct or a frame's `Payload` through its generated `members_t`, which `Members` and `Devices` list, a payload's bools eight to a byte by `PutBit` and `GetBit`, and `WIRE_SIZE<T>`, which generated code checks against ctrlgen's count |
| `Frame.h` | the telemetry frame's layout, `frame_spec_t`, `WriteHeader`, `Matches` and `Hold`, which holds a valid frame until the step taking it |
| `Receipt.h` | `held_t`, a message's newest valid frame held until the step taking it, `receipt_t`, a message's receipt as that step writes it, `Claim`, which takes a held frame once, `Copy`, which copies a field out of a held frame or into or out of a triple buffer's slot, an array element by element, `Taken`, which counts a frame or slot in, and `Expect`, which clears a receipt's `connected` once its message's period has passed since the last it counted in |
| `Command.h` | the command frame, `TypeCode<T>`, `TakeCommand`, `PackCommand` and `SendCommand` |
| `Tuple.h` | `Types`, a list of types, and `Reads` and `Writes`, a view of a field per type, each a reference read by its place with `Get<I>` |
| `Place.h` | `At`, a field's place in a record as pointers to members and indices, the other wires a view is bound by, `Fixed`, `AddressOf` and `Table`, and `Bound`, a node's generated `Views` bound to its fields by its `wires_t`, each reference only to a field of its own type or a base of it |
| `Enum.h` | `Enum<T>`, an enum's members' names, which generated data specializes, and `to_str`, which names a value |
| `Message.h` | `Part`, `Bit`, `Parts` and `Gates`, a message's layout as generated data lists it, `Pack` and `Unpack`, and `Send` and `Take`, the calcs that send a message and take one, through a frame or a triple buffer |
| `Machine.h` | `Trigger`, `State`, `Move`, `On`, `Set` and `Raise`, a machine as generated data lists it, and `Machine`, the calc stepping one a cycle |
| `Dispatch.h` | `Step`, `With`, `Gated` and `Steps`, a dispatch as generated data lists it, `Override`, the calc muxing an operator's value in, `FRAME` and `LINK`, the service or triple buffer a message's step ends in, `Links`, a node's triple buffers, and `Dispatch<T>`, a node's or task's `Init`, `Receive` and `Run` |
| `Receive.h` | `Handlers`, `Handler`, `Commands`, `Command`, `Refuse`, `Held` and `Left`, what a node does with each frame as generated data lists it |
| `Trip.h` | `Trips`, `MessageTrip` and `CommandTrip`, the round trips the generated `RoundTrip.h` lists, which only the tests run |
| `Print.h` | `Print`, which a machine's trace prints each value to stdout with, a struct as `{a,b}`; its text it prints with `printf` |
| `Platform.h` | what a platform defines: `Init`, `GetTime`, `SleepUntil`, `SpinUntil`, which waits without yielding the core, and `Stopping` |
| `Service.h` | `service_t`, a service's name, address and port, whether it is shared memory and its longest frame, which the generated `SERVICES` table holds |
| `Transport.h` | the `Transport` concept: send a frame to a service's index, take the next frame waiting |
| `Split.h` | `Split`, a `Transport` that sends each frame through one of two links as its service says, shared memory or sockets, and takes frames from both |
| `Node.h` | the `Runner` concept, and `Node<T_node, T_transport, T_links>`, which runs a generated node on a link and, when it runs tasks, their links, starting its calc instances' `Init`s when it is made; and `NoLinks`, the links of a node running none |
| `TripleBuffer.h` | the `TripleBuffer` concept, which each platform's triple buffer meets, and `stamped_t`, a share's slot, its devices and when they were published |
| `Task.h` | `Task<t_task, T_links>`, which runs a generated task a cycle at a time on its node's links, and `TaskList`, a node's tasks as one type, which a platform's `main` walks |
| `Run.h` | `Pace`: one node or task on the platform's clock from a start until the platform stops it, each cycle at its wakeup quantized to the period, spinning until it for an isolated node and sleeping for any other, skipping the periods an overrun ran into, calling a node's `Board::PreCycle` before each cycle and `Board::PostCycle` after, never a task's, and telling a node how long each cycle took; and `Run`, which starts the platform and paces one node from now |
| `Board.h` | what a node's board defines: `PreCycle`, which readies it before each of the node's cycles, and `PostCycle`, which finishes it after |

## Concepts, not base classes

Every call is resolved at compile time: a link's or a node's type is a template parameter rather than a base
class.

- **`Transport`** is anything with `bool Send(service, frame, length)` and `size_t Receive(buffer, length, service)`,
  which says the index of the service the frame came in on.
  `Sim::Bus::Port`, Linux's `Udp` and `Shared`, and `Split` over two of them are four. A node's dispatch and
  `Control::SendCommand` take any of them, so a node's code is the same whether a peer is across a network or on
  the machine's other core.
- **`Runner`** is anything with `Cycle(now)` and a `static constexpr PERIOD`, as every `Control::Node` and
  `Control::Task` has. `Pace` tells one that also has `Took(duration)` how long each cycle took from its wakeup,
  as a `Control::Node` keeps the longest.
- **`TripleBuffer`** is anything with a `value_type`, `Back()` and `Publish()` for its writer, and `Take()` and
  `Front()` for its reader. A node's generated `Links` is a template over one, `Links<Control::Linux::TripleBuffer>`,
  so each platform gives its own ([Platforms.md](Platforms.md)).
- **`Run(node, duration)`** and **`Pace(runner, start, duration)`** are templates over what they run.

## Generated data

ctrlgen generates data alone ([Generator.md](Generator.md#data-not-code)): records, views and lists of types and
constants. Each list is a type the runtime's templates expand into code as the program compiles, so nothing is
looked up, walked or dispatched as it runs:

- **A place** is a path of pointers to members, `Control::At<&State::gnc, &State::gnc_t::gimbal>`, so a field that
  does not exist or has another type fails where it is named.
- **A view** is `Control::Reads<Types<...>>` or `Writes`, a reference per field read by its place, `Get<I>(view)`,
  or a calc's own `Inputs` and `Outputs`, by its ports' names. `Control::Bound<Views>` binds every reference of a
  node's views from its `wires_t`, each only to a field of its own type, as the program compiles when the fields
  are static, and is the size of the generated `Views`.
- **A step** is `Control::Step<T_calc, ENDS...>`: a calc and what it runs on, each end a member of the node's
  `Views`, `Memory` or `Inbox`, a service on its link, `FRAME<SERVICE>`, or a triple buffer, `LINK<Share>`. A step
  of `run_t` calls `T_calc::Run` on them and the cycle, and one of `init_t` calls `T_calc::Init` on them, so a step
  whose ends are not what the calc takes does not compile.
- **Every step is a calc.** A calc instance is the model's calc, `With` its params; a machine is
  `Control::Machine<M>`, which steps `M::triggers_t` and `M::states_t`; a message sent is `Control::Send<Spec>` and
  one taken `Control::Take<Message>`, each on the message's view, a telemetry, a share between nodes and a share with
  a task alike, differing only in the end; and an override is `Control::Override`. `Gated` wraps a step that runs
  only while its machine's flag is set.
- **`Control::Steps<...>`** runs its steps in order by a fold, each call direct and inlined, so a dispatch
  compiles to what its steps written out by hand would.
- **`Control::Handlers<...>`** hands a frame to the handler of the service it came in on, whose rules, in order,
  take a command into its field, hold a message's frame or leave another node's.

## Simulation

[src_demo/sim](../src_demo/sim) holds what only a simulation uses, in the namespace `sim`: every node in one process, on
simulated time, so a run repeats exactly. Nothing a node runs on a board includes it.

| File | |
|---|---|
| `Bus.h` | `Bus`, every node's inbox in one process: a frame sent to a service lands in each inbox subscribed to it, and each `Bus::Port` is a `Transport` |
| `Sim.h` | `Simulate`, which cycles nodes on simulated time, each on its period, and `Gcd`, which finds the step from their periods |
| `Main.cpp` | `main` for a simulation: it runs the program header's `Simulate` for the seconds given, or for its `SIM_DURATION` |
| `Field.h`, `Field.cpp` | `field_t`, the rows of the tables ctrlgen writes in each node's `Fields.h`, an enum field's naming its ordinal through `OrdinalName` and `Control::to_str`, and `Format`, which prints a field by its row, as the flight's end does |

`Simulate(duration, tick, nodes...)` takes its nodes as a pack. It finds the step from their periods when it
compiles, and cycles them in the order given.

```cpp
bus_t::Port fc_port = bus.Attach(demo::fc1::INDEX, demo::fc1::LISTENS);   // subscribed to fc's services
demo::fc1::Links<Control::Linux::TripleBuffer> fc_links;                  // between fc1 and its task
auto fc = Control::MakeNode<demo::fc1::Node>(fc_port, fc_links);          // Control::Node<demo::fc1::Node, bus_t::Port, ...>
auto ctrl = Control::MakeTask<demo::fc1::fc_ctrl::Task>(fc_links);         // a runner of its own, at 1 kHz
auto pyro = Control::MakeNode<demo::pyro1::Node>(pyro_port);
Sim::Simulate(60 * Control::SECOND, operate, fc, ctrl, pyro);
```

## A node's cycle

`Control::Node<demo::fc1::Node, T_transport>` holds the node's `State`, its `Inputs`, its `Memory`, what each
calc instance keeps, and its `Views`, and counts its cycles. Its `State`, `Inputs` and `Views` are static and
`constinit`, so its `Views` are bound as the program compiles, with no guard or startup code, and every node of one
type shares them, so a program runs one node of a type at a time, and none is copied. Each cycle:

1. stamps the cycle with its time in `cycle.control_time`, and adds the periods between it and the last cycle's to
   `cycle.skipped_cycles`
2. takes in every waiting frame by the generated `receive_t`, which hands it to the handler of the service it
   came in on: a command it takes into the node's fields there and then, and a message's frame it holds in the
   node's `Inbox`, the newest standing, until the step taking it
3. runs the generated `run_t`, the node's dispatch, each step in the order it lists them: a machine; a calc instance,
   a gated one only while its phase's flag is set; a `share_rx`, which takes the newest frame held or the newest
   slot a task published into the node's copies, counts it in and clears the receipt's `connected` when one was due
   and did not come; and a `telemetry` or `share_tx`, which sends the message, or puts a task's share in its triple
   buffer and publishes it, on the cycles its divider meets

An instance runs as a step, which calls the calc's `Run` on the instance's views. Its
views are bound to the fields the instance is wired to once, as the program compiles, and are references, a list
input's a table of its fields' addresses, so nothing is bound or copied each cycle and the node's `State` stays the
one record its frames are packed from. A message goes the same way: its `Send` step packs it from its view in
`Views`, its gates among it, and its `Take` step copies what was held into its sender's, the receipt among it, so a
frame reads and writes only what its view binds. So do its machines, its commands and its count of frames nothing
in the model sends, so every step and handler takes the node's `Views` and never its `State` or `Inputs`, which
only the views' `wires_t` names.

A message is sent on cycles where `cycle % DIVIDER == 0`, and its fragment index is `(cycle / DIVIDER) %
fragments`. Neither needs state of its own.

### Cycle figures

Every physical node holds three fields the runtime writes, which a telemetry carries as it does any other field:

| Field | Type | |
|---|---|---|
| `cycle.control_time` | `i64` | the time the cycle runs at: its wakeup quantized to the period, 100 ms, not the 103 ms it woke at |
| `cycle.skipped_cycles` | `u32` | the periods with no cycle since the first: at a 100 ms period, a cycle at 400 ms after one at 100 ms adds 2 |
| `cycle.max_cycle_time` | `i64` | the longest a cycle has taken, from its wakeup until its sends and publishes were done |

`Pace` runs each cycle at its wakeup quantized to the period, so every runner on a host
shares one grid, and a cycle that overruns skips the periods it ran into rather than running them late. It spins
until each cycle is due for a node whose `ISOLATED` is true ([Model.md](Model.md#isolated-nodes)) and sleeps for any
other runner. It times
each cycle from its wakeup and hands the time to the node's `Took`, which keeps the longest. A simulation never
waits, so it leaves `cycle.max_cycle_time` 0, and cycles every period, so it skips none. A task keeps no figures,
since it sends no telemetry of its own.

## A task's cycle

`Control::Task<demo::fc1::fc_ctrl::Task, T_links>` holds the task's `State`, `Inputs`, `Memory` and `Views` and counts its
cycles, sharing with its node only through the links both are given: the node's generated `Links`, a triple buffer
per share between them. Each cycle it runs its dispatch, taking the newest of what its node published at each
`share_rx` step and publishing each share its node takes at its `share_tx` step on that share's cycles, each through
the share's view in its `Views`, as its node's frames go. No step waits, prints or allocates, so whatever the platform drives it
with can run it, a thread on Linux or a timer's interrupt on a board:

```cpp
demo::fc1::Links<Control::Stm32h7::TripleBuffer> links;
auto fc1 = Control::MakeNode<demo::fc1::Node>(transport, links);
auto ctrl = Control::MakeTask<demo::fc1::fc_ctrl::Task>(links);

extern "C" void TIM2_IRQHandler()       // at 1 kHz, demo::fc1::fc_ctrl::Task::PERIOD
{
	TIM2->SR = 0;
	ctrl.Cycle(now);
}
```

A node made without links that runs tasks, or with links that runs none, fails to compile. A node and its task
never meet but in a triple buffer, so neither waits on the other, and each reads the whole of one of the other's
cycles: the reader of a field may lag its writer by a cycle, as a share between nodes does.

## Commanding a node

```cpp
Control::SendCommand<demo::pad1::Command::cmd_arm>(transport, true, now);
```

The tag carries the node's name, its commands service, the command's CRC-32 and its type, so a value of the wrong type
does not compile.
