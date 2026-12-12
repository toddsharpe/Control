# A node's init and dispatch

This page shows how pyro1 starts and runs its dispatch, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [Runtime.md](../Runtime.md) has the cycle.

## The model

```yaml
# src_demo/nodes/pyro/pyro_node.yaml
name: pyro
period: 20_000_000 # 50Hz
commands: pyro_commands
dispatch:
  # fc1 -> pyro
  - share_rx: { node: fc1, share: fc_to_pyro }
  - machine: seq
  - calc: BoardRead
  - calc: Latch
    bind:
      Continuity: board.in.continuity
  - calc: BoardWrite
    bind:
      Arm: seq.igniter.arm
      Fire: seq.igniter.fire
  # pyro -> fc1
  - share_tx: { node: fc1, share: pyro_to_fc }
  # pyro -> telem_general
  - telemetry: pyro_telemetry
```

```yaml
# src_demo/nodes/pyro/calc/BoardRead_calc.yaml
name: BoardRead
imports:
  - board_inputs_struct
outputs:
  - { name: board.in, type: board_inputs }
```

```yaml
# src_demo/nodes/pyro/calc/Latch_calc.yaml
name: Latch
inputs:
  - { name: seq.igniter.fire, type: bool }
  - { name: Continuity, type: f32 }
outputs:
  - { name: igniter.continuity, type: bool }
  - { name: igniter.fired, type: bool }
```

```yaml
# src_demo/nodes/pyro/calc/BoardWrite_calc.yaml
name: BoardWrite
imports:
  - board_outputs_struct
inputs:
  - { name: Arm, type: bool }
  - { name: Fire, type: bool }
```

## Fields: `pyro1/State.h`

`State` holds what the node's calcs write. `Inputs` holds what generated code and the runtime write:

```cpp
struct State
{
	struct board_t
	{
		::demo::board_inputs in = { 7.4f, 0.0f };
	} board;
	struct igniter_t
	{
		bool continuity_ctrl = false;
		bool fired_ctrl = false;
	} igniter;
};

struct Inputs
{
	struct cmd_t
	{
		bool arm = false;
	} cmd;
	struct seq_t
	{
		::demo::pyro::seq_State current_state = ::demo::pyro::seq_State::Safe;
		::demo::pyro::seq_State previous_state = ::demo::pyro::seq_State::Safe;
		int64_t state_entry_time = 0LL;
		struct igniter_t
		{
			bool arm_ctrl = false;
			bool fire_ctrl = false;
			bool arm_override = false;
			bool arm_operator = false;
			bool arm = false;
			bool fire_override = false;
			bool fire_operator = false;
			bool fire = false;
		} igniter;
		uint32_t tick = 0u;
		::demo::pyro::seq_Command pending = ::demo::pyro::seq_Command::NoCmd;
	} seq;
	struct igniter_t
	{
		bool continuity_override = false;
		bool continuity_operator = false;
		bool continuity = false;
		bool fired_override = false;
		bool fired_operator = false;
		bool fired = false;
	} igniter;
	struct cycle_t
	{
		int64_t control_time = 0LL;
		uint32_t skipped_cycles = 0u;
		int64_t max_cycle_time = 0LL;
	} cycle;
	struct fc1_t
	{
		struct flight_t
		{
			::demo::fc::flight_State current_state = ::demo::fc::flight_State::Init;
		} flight;
	} fc1;
	struct rx_t
	{
		uint32_t rejected = 0u;
		struct commands_t
		{
			uint32_t valid = 0u;
			uint32_t invalid = 0u;
		} commands;
		struct fc1_t
		{
			struct fc_to_pyro_t
			{
				uint32_t count = 0u;
				int64_t time = 0LL;
				int64_t stamp = 0LL;
				bool connected = false;
			} fc_to_pyro;
		} fc1;
	} rx;
};
```

## The calcs: `calc/Latch.h`, `calc/BoardWrite.h`

A calc's ports keep the calc's own names, so one `Run` serves every instance:

```cpp
struct Latch
{
	struct Inputs
	{
		struct seq_t
		{
			struct igniter_t
			{
				const bool& fire;
			} igniter;
		} seq;
		const float& Continuity;
	};

	struct Outputs
	{
		struct igniter_t
		{
			bool& continuity;
			bool& fired;
		} igniter;
	};

	static void Init(const Inputs& in, const Outputs& out);

	static void Run(const Inputs& in, const Outputs& out, const Control::cycle_t& cycle);
};
```

```cpp
struct BoardWrite
{
	struct Inputs
	{
		const bool& Arm;
		const bool& Fire;
	};

	static void Init(const Inputs& in);

	static void Run(const Inputs& in, const Control::cycle_t& cycle);
};
```

## Binding: `pyro1/Calcs.h`

`Views` wires each port to a field of pyro1. A port with no `bind` takes the field of its own name, as `Latch_in`'s `seq.igniter.fire` does:

```cpp
struct Memory
{
};

struct Views
{
	::demo::Calc::BoardRead::Outputs BoardRead_out;
	::demo::Calc::Latch::Inputs Latch_in;
	::demo::Calc::Latch::Outputs Latch_out;
	::demo::Calc::BoardWrite::Inputs BoardWrite_in;
	::demo::Message::pyro_telemetry::Inputs pyro_telemetry_in;
	::demo::Message::pyro_to_fc::Inputs pyro_to_fc_in;
	::demo::Message::fc_to_pyro::Outputs fc1_fc_to_pyro_out;
	::demo::pyro1::seq::Inputs seq_in;
	::demo::pyro1::seq::Outputs seq_out;
	::demo::pyro1::Overrides::seq seq_override;
	::demo::pyro1::Overrides::Latch Latch_override;
	::demo::Command::pyro_commands::Outputs pyro_commands_out;
	::demo::pyro1::Receiver::Outputs Receiver_out;
	Control::cycle_view_t Cycle_out;

	constexpr Views(::demo::pyro1::State& state, ::demo::pyro1::Inputs& in) :
		BoardRead_out{ { state.board.in } },
		Latch_in{ { { in.seq.igniter.fire } }, state.board.in.continuity },
		Latch_out{ { state.igniter.continuity_ctrl, state.igniter.fired_ctrl } },
		BoardWrite_in{ in.seq.igniter.arm, in.seq.igniter.fire },
		// … the messages' views
		seq_in{ { in.cmd.arm }, { { in.fc1.flight.current_state } } },
		seq_out{ in.seq.current_state, in.seq.previous_state, in.seq.pending, in.seq.tick, in.seq.state_entry_time, { in.seq.igniter.arm_ctrl, in.seq.igniter.fire_ctrl } },
		seq_override{ { { in.seq.igniter.arm, in.seq.igniter.arm_ctrl, in.seq.igniter.arm_override, in.seq.igniter.arm_operator, in.seq.igniter.fire, in.seq.igniter.fire_ctrl, in.seq.igniter.fire_override, in.seq.igniter.fire_operator } } },
		Latch_override{ { in.igniter.continuity, state.igniter.continuity_ctrl, in.igniter.continuity_override, in.igniter.continuity_operator, in.igniter.fired, state.igniter.fired_ctrl, in.igniter.fired_override, in.igniter.fired_operator } },
		pyro_commands_out{ { in.cmd.arm }, { in.rx.commands.valid, in.rx.commands.invalid } },
		Receiver_out{ { in.rx.rejected } },
		Cycle_out{ { in.cycle.control_time, in.cycle.skipped_cycles, in.cycle.max_cycle_time } }
	{
	}
};

inline void RunBoardRead(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::demo::Calc::BoardRead::Run(views.BoardRead_out, cycle);
}

inline void RunLatch(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::demo::Calc::Latch::Run(views.Latch_in, views.Latch_out, cycle);
}

inline void InitBoardWrite(const Views& views, [[maybe_unused]] Memory& memory)
{
	::demo::Calc::BoardWrite::Init(views.BoardWrite_in);
}

inline void RunBoardWrite(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::demo::Calc::BoardWrite::Run(views.BoardWrite_in, cycle);
}
```

## Init and dispatch: `pyro1/Node.h`

`Init` starts each calc instance. `Run` runs the dispatch in its order, taking `fc_to_pyro` first and sending last:

```cpp
struct Node
{
	using state_t = ::demo::pyro1::State;
	using inputs_t = ::demo::pyro1::Inputs;
	using memory_t = ::demo::pyro1::Memory;
	using views_t = ::demo::pyro1::Views;
	using inbox_t = ::demo::pyro1::Inbox;
	static constexpr const char* NAME = "pyro1";
	static constexpr size_t INDEX = ::demo::pyro1::INDEX;
	static constexpr Control::nano_t PERIOD = 20000000;
	static constexpr double RATE = static_cast<double>(Control::SECOND) / PERIOD;
	static constexpr bool ISOLATED = false;
	static constexpr bool HAS_TASKS = false;
	static constexpr std::span<const Control::service_t> SERVICES = ::demo::SERVICES;
	static constexpr std::span<const size_t> LISTENS = ::demo::pyro1::LISTENS;
	static constexpr std::span<const size_t> SENDS = ::demo::pyro1::SENDS;

	static void Init(const ::demo::pyro1::Views& views, ::demo::pyro1::Memory& memory)
	{
		::demo::pyro1::InitBoardRead(views, memory);
		::demo::pyro1::InitLatch(views, memory);
		::demo::pyro1::OverrideLatch(views.Latch_override);
		::demo::pyro1::InitBoardWrite(views, memory);
	}

	// … Receive
	template <Control::Transport T_transport, typename T_links>
	static void Run(T_transport& transport, [[maybe_unused]] T_links& links, ::demo::pyro1::Inbox& inbox, const ::demo::pyro1::Views& views, ::demo::pyro1::Memory& memory, const uint64_t count, const Control::nano_t now)
	{
		Control::cycle_t cycle = { now, PERIOD };
		::demo::pyro1::Takefc1_fc_to_pyro(inbox, views, now);
		::demo::pyro1::seq::Run(views.seq_in, views.seq_out, now);
		::demo::pyro1::Overrideseq(views.seq_override);
		::demo::pyro1::RunBoardRead(views, memory, cycle);
		::demo::pyro1::RunLatch(views, memory, cycle);
		::demo::pyro1::OverrideLatch(views.Latch_override);
		::demo::pyro1::RunBoardWrite(views, memory, cycle);
		::demo::pyro1::Sendpyro_to_fc(transport, ::demo::Service::pyro1_to_fc1, count, now, views);
		::demo::pyro1::Sendpyro_telemetry(transport, ::demo::Service::telem_general, count, now, views);
	}
};
```

## Taking a share: `pyro1/Messages.h`

A frame that comes is held in the `Inbox` until the step taking it copies it into pyro1's fields:

```cpp
struct Inbox
{
	Control::held_t<::demo::Message::fc_to_pyro::Payload> fc1_fc_to_pyro;
};

inline void Unpackfc_to_pyro(const uint8_t* const frame, Control::held_t<::demo::Message::fc_to_pyro::Payload>& held)
{
	Control::Get(&frame[52], held.payload.flight.current_state);
	Control::Hold(frame, held);
}

inline void Takefc1_fc_to_pyro(Inbox& inbox, const Views& views, const Control::nano_t now)
{
	if (Control::Take(inbox.fc1_fc_to_pyro))
	{
		Control::Copy(views.fc1_fc_to_pyro_out.flight.current_state, inbox.fc1_fc_to_pyro.payload.flight.current_state);
		Control::Taken(inbox.fc1_fc_to_pyro, views.fc1_fc_to_pyro_out.Receipt, now);
	}
	Control::Expect(views.fc1_fc_to_pyro_out.Receipt, now, ::demo::Message::fc_to_pyro::PERIOD);
}
```

## Where they run: `src_demo/runtime/Node.h`

This part is hand-written, not generated. `Control::Node<demo::pyro1::Node, …>` binds the views as the program compiles, calls `Init` once, then calls `Run` every cycle:

```cpp
explicit Node(T_transport& transport, T_links& links = NO_LINKS) :
	memory(),
	inbox(),
	transport(transport),
	links(links),
	cycle()
{
	state = {};
	inputs = {};
	T_node::Init(views, memory);
}

void Cycle(const nano_t now)
{
	// … cycle figures, then each waiting frame through T_node::Receive
	T_node::Run(transport, links, inbox, views, memory, cycle, now);
	cycle++;
}

static inline constinit state_t state{};
static inline constinit inputs_t inputs{};
static inline constinit const views_t views{ state, inputs };
```
