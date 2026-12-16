# Node

## Overview

A node is one program with one cycle. Its file names the command set it takes and lists the shares it takes, the blocks it runs, in order, and the shares and telemetry it sends. From those `ctrlgen` generates one struct that holds the node's state, the views that wire each block to that state, an `Init` and a `Dispatch`. A node may also own tasks, which are extra dispatches that run beside it.

## Details

### The node file

| Key | Meaning |
|---|---|
| `name` | the node's kind, which is also its file's name |
| `imports` | the constants, types and enums it uses |
| `cycle` | its `period`, the cycle's length in nanoseconds, and `spin`, true to spin until each cycle starts; the node sleeps when `spin` is left out |
| `commands` | the one command set it takes, by name, see [Commanding](Commanding.md); every node takes exactly one |
| `tasks` | the tasks it owns |
| `enums` | enums of its own, named `<node>.<Enum>` elsewhere |
| `share_rx` | the shares it takes, each `{ node: <peer>, share: <name> }` |
| `dispatch` | its blocks, in the order they run |
| `share_tx` | the shares it sends, each `{ node: <peer>, share: <name> }` |
| `telemetry` | the telemetry it sends, each by name |

### The cycle

Every cycle runs in one order, whatever order the file writes its keys in:

1. `Cycle`, which waits for the cycle to start and writes its time.
2. Its `commands`, see [Commanding](Commanding.md).
3. Each share under `share_rx`, see [Share](Share.md).
4. Each block of the `dispatch`.
5. Each share under `share_tx`.
6. Each telemetry under `telemetry`, see [Telemetry](Telemetry.md).

So a block reads the commands and the shares its node took this cycle, and a frame carries what its node wrote this cycle.

### The dispatch

Each entry is one block, and each runs where it stands.

| Entry | Block |
|---|---|
| `block: <Name>` | a hand-written block, see [Blocks](Blocks.md) |
| `alarms: <name>` | evaluates the node's alarms, see [Alarms](Alarms.md) |
| `machine: <name>` | runs a state machine, see [State machine](StateMachine.md) |
| `console: <service>` | sends what the program prints, see [Console](Console.md) |

Both vehicles keep one order in every node: alarms, the machine, its other blocks, the console. The generator does not enforce the order. A share, a telemetry, `commands` or `Cycle` listed in a dispatch is an error.

### Fields

A node's state is the set of fields its blocks write. Each field has exactly one writer. A block reads a field by name, and reads whatever is there: a field written earlier in the dispatch holds this cycle's value, and one written later holds last cycle's. A hand-written block that reads a later field must say so with `prev: true`, so the delay is never an accident.

All fields start at zero.

### The cycle's time

`Cycle` is a hand-written block of the vehicle's, `blocks/Cycle_block.yaml`, and every node runs it first without its dispatch listing it. Its `Run` waits for the next period boundary and writes `CycleTime`. The node's `cycle` key gives the block its two params, so the block must have both: `period` is its `Period`, and `spin` is its `Spin`, which is false when the key leaves it out. A node that spins holds its core in a busy wait until the cycle starts, and one that sleeps gives the core up until then:

```yaml
cycle:
  period: 10_000_000 # 100Hz
  spin: true
```

A manifest's `overrides` can make one physical node of a kind spin, as `overrides: { Cycle: { Spin: true } }`. The built-in blocks read `CycleTime` to decide when a frame is due and when one is stale. A vehicle whose `Cycle` writes no `CycleTime` fails the build when a block needs it.

### Init and Dispatch

- `Init` calls every block's `Init` in the cycle's order and returns false at the first one that fails.
- `Dispatch` calls every block's `Run` in the cycle's order. One call is one cycle.

A block reaches the node's state only through its two views, `Inputs` and `Outputs`, which hold references to exactly the fields it was bound to.

A node's state is one static object, and its views are one constant bound to it as the node compiles. So the views take no memory a program writes, and no code runs to bind them: on a microcontroller they sit in flash.

### Tasks

A task is a second dispatch that belongs to a node, with its own period and its own state.

- It is listed in the node's `tasks:` and its file sits in `nodes/<node>/task/`.
- Its file lists `share_rx`, `dispatch` and `share_tx` as a node's does, and it runs them in that order.
- It exchanges fields with its node only through shares, over shared memory.
- It takes no commands and sends no telemetry.
- It has no console of its own. What it prints goes through its node's.
- It is given no `Cycle` block. On Linux the platform's `main` runs each task once after its node's cycle, whatever the task's own `period`, and the task takes `CycleTime` from its node through a share.

The rocket in `src_demo` has one task, `fc_ctrl`, its flight computer's 1 kHz control loop. The Falcon 9 has none: each stage's guidance is a node of its own, a second program on the flight computer.

## Implementation

A Merlin engine controller's node file:

```yaml
# src_falcon/nodes/merlin/merlin_node.yaml
name: merlin
imports:
  - falcon_const
cycle:
  period: 10_000_000
commands: merlin_commands
share_rx:
  - { node: s1_fc, share: boost_to_merlin }
dispatch:
  - machine: engine
  - block: EngineRead
  - block: Pick
    name: RunCommand
    types:
      T: bool
    bind:
      In: s1_fc.flight.engines.outer
      Out: cmd.run
  - block: Above
    name: Lit
    bind:
      Threshold: LitPressure
      Value: chamber.pressure
      Result: chamber.lit
  - block: EngineWrite
    bind:
      Valve: engine.valve
      Igniter: engine.igniter
      Throttle: s1_fc.s1_gnc.guide.throttle
      Gimbal: s1_fc.s1_gnc.ctrl.gimbal
share_tx:
  - { node: s1_fc, share: merlin_to_boost }
telemetry:
  - merlin_telemetry
```

The node it generates for the centre engine, `build/gen/falcon/m1/m1.h`. Dotted field names become nested structs:

```cpp
namespace falcon::m1
{
	inline constexpr const char* NAME = "m1";
	inline constexpr Control::nano_t PERIOD = 10000000;

	struct State
	{
		// ...
		int64_t CycleTime;
		// ...
		struct engine_t
		{
			::falcon::merlin::engine_State current_state;
			// ...
		} engine;
		struct chamber_t
		{
			// ...
			float pressure;
			// ...
		} chamber;
		// ...
	};

	struct Views
	{
		::falcon::Block::Cycle::Inputs Cycle_in;
		::falcon::Block::Cycle::Outputs Cycle_out;
		// ...
		::Control::command_t Commands_table[24];
		::Control::Commands::Inputs Commands_in;
		::Control::Commands::Outputs Commands_out;
		// ...
	};

	struct Node
	{
		static State state;

		static const Views views;

		static bool Init();

		static void Dispatch();
	};
}
```

The state and the views are defined in `m1.cpp`. Each line of the views is one block's binds; `RunCommand` reads the field the manifest gave `m1`:

```cpp
constinit falcon::m1::State falcon::m1::Node::state{};

constinit const falcon::m1::Views falcon::m1::Node::views =
{
	// ...
	.engine_in{ state.CycleTime, { state.cmd.run }, { state.chamber.lit } },
	.RunCommand_in{ state.s1_fc.flight.engines.center },
	.Lit_in{ state.chamber.pressure },
	.EngineWrite_in{ state.engine.valve, state.engine.igniter, state.s1_fc.s1_gnc.guide.throttle, state.s1_fc.s1_gnc.ctrl.gimbal },
	// ...
};
```

`Init` and `Dispatch` follow the cycle's order. A `Mux` call follows each block whose outputs an operator may override, described in [Commanding](Commanding.md); all but two are left out here:

```cpp
bool falcon::m1::Node::Init()
{
	RET_IF_NOT((::falcon::Block::Cycle::Init<::falcon::Block::Cycle::Params{ false, 10000000LL }>(views.Cycle_in, views.Cycle_out)), false);
	// ...
	RET_IF_NOT((::Control::Commands::Init<::Control::Commands::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::cmd_merlin, 216 }>(views.Commands_in, views.Commands_out)), false);
	// ...
	return true;
}

void falcon::m1::Node::Dispatch()
{
	::falcon::Block::Cycle::Run<::falcon::Block::Cycle::Params{ false, 10000000LL }>(views.Cycle_in, views.Cycle_out);
	// ...
	::Control::Commands::Run<::Control::Commands::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::cmd_merlin, 216 }>(views.Commands_in, views.Commands_out);
	::falcon::Share::boost_to_merlin::Rx::Run<::falcon::Share::boost_to_merlin::Rx::Params{ static_cast<Control::node_id_t>(::falcon::node_id::s1_fc), ::falcon::Service::s1_fc_to_m1 }>(views.Rx_s1_fc_boost_to_merlin_in, views.Rx_s1_fc_boost_to_merlin_out);
	::falcon::m1::engine::Run(views.engine_in, views.engine_out);
	// ...
	::falcon::Block::EngineRead::Run(views.EngineRead_in, views.EngineRead_out);
	// ...
	::falcon::Block::Pick<bool>::Run(views.RunCommand_in, views.RunCommand_out);
	::falcon::Block::Mux<bool>::Run(views.cmd_run_mux_in, views.cmd_run_mux_out);
	::falcon::Block::Above::Run<::falcon::Block::Above::Params{ 10.0f }>(views.Lit_in, views.Lit_out);
	::falcon::Block::Mux<bool>::Run(views.chamber_lit_mux_in, views.chamber_lit_mux_out);
	// ...
	::falcon::Block::EngineWrite::Run(views.EngineWrite_in, views.EngineWrite_out);
	::falcon::Share::merlin_to_boost::Tx::Run<::falcon::Share::merlin_to_boost::Tx::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::m1_to_s1_fc }>(views.Tx_s1_fc_merlin_to_boost_in, views.Tx_s1_fc_merlin_to_boost_out);
	::falcon::merlin::Telemetry::merlin_telemetry::Run<::falcon::merlin::Telemetry::merlin_telemetry::Params{ ::falcon::m1::NODE_ID }>(views.Tx_merlin_telemetry_in, views.Tx_merlin_telemetry_out);
}
```

A share and a telemetry are not generated for each node. Each file renders once, to a header every node that runs it includes, which holds the frame and names the runtime's block for it, and the node's code gives the block what only a node knows: its own id to what it sends, and to a share the sender's id and the service. See [Share](Share.md) and [Telemetry](Telemetry.md). The commands block is not generated at all: it is the runtime's, and the node gives it its id, its commands service and a table of the fields a command may set. See [Commanding](Commanding.md).

The generator also writes what the node is made of, beside its code: `build/gen/falcon/m1/node_graph.dot`, its blocks joined by the fields one writes and another reads, `node_state.txt`, every field with its type, `node_blocks.txt`, each block's inputs, state and outputs, and `node_commands.txt`, each command it takes with its type.
