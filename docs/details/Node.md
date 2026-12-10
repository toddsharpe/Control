# A node's init and dispatch

This page shows how pyro1 starts and runs its dispatch, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [Runtime.md](../Runtime.md) has the cycle.

## The model

```yaml
# src_demo/nodes/pyro/Pyro_node.yaml
name: Pyro
imports:
  - services_svc
period: 20_000_000
console: telem_general
commands: PyroCommands
telemetry:
  - PyroTelemetry
share_tx:
  - { node: fc1, share: Pyro_to_Fc }
share_rx:
  - { node: fc1, share: Fc_to_Pyro }
dispatch:
  - machine: Seq
  # The board's hardware: read first each cycle, latched, then driven with what the Seq machine decided.
  - calc: BoardRead
  - calc: Latch
    bind:
      Continuity: Board.In.Continuity
  - calc: BoardWrite
    bind:
      Arm: Seq.Igniter.Arm
      Fire: Seq.Igniter.Fire
```

```yaml
# src_demo/Rocket_manifest.yaml
nodes:
  # …
  - node: Pyro
    services:
      Pyro_to_Fc: share_pyro1_to_fc
      PyroCommands: cmd_pyro1
```

```yaml
# src_demo/nodes/pyro/calc/BoardRead_calc.yaml
name: BoardRead
imports:
  - BoardInputs_struct
outputs:
  - { name: Board.In, type: BoardInputs }
```

```yaml
# src_demo/nodes/pyro/calc/Latch_calc.yaml
name: Latch
inputs:
  - { name: Seq.Igniter.Fire, type: bool }
  - { name: Continuity, type: f32 }
outputs:
  - { name: Igniter.Continuity, type: bool }
  - { name: Igniter.Fired, type: bool }
```

```yaml
# src_demo/nodes/pyro/calc/BoardWrite_calc.yaml
name: BoardWrite
imports:
  - BoardOutputs_struct
init: true
inputs:
  - { name: Arm, type: bool }
  - { name: Fire, type: bool }
```

## Fields: `pyro1/State.h`

`State` holds what the node's calcs write. `Inputs` holds what generated code and the runtime write:

```cpp
struct State
{
	struct Board_t
	{
		::Demo::BoardInputs In = { 7.4f, 0.0f };
	} Board;
	struct Igniter_t
	{
		bool Continuity = false;
		bool Fired = false;
	} Igniter;
};

struct Inputs
{
	struct Cmd_t
	{
		bool Arm = false;
	} Cmd;
	struct Seq_t
	{
		::Demo::Pyro::Seq_State CurrentState = ::Demo::Pyro::Seq_State::Safe;
		::Demo::Pyro::Seq_State PreviousState = ::Demo::Pyro::Seq_State::Safe;
		int64_t StateEntryTime = 0LL;
		struct Igniter_t
		{
			bool Arm = false;
			bool Fire = false;
		} Igniter;
		uint32_t Tick = 0u;
		::Demo::Pyro::Seq_Command Pending = ::Demo::Pyro::Seq_Command::NoCmd;
	} Seq;
	struct Cycle_t
	{
		int64_t ControlTime = 0LL;
		uint32_t SkippedCycles = 0u;
		int64_t MaxCycleTime = 0LL;
	} Cycle;
	struct fc1_t
	{
		struct Flight_t
		{
			::Demo::Fc::Flight_State CurrentState = ::Demo::Fc::Flight_State::Init;
		} Flight;
	} fc1;
	struct Rx_t
	{
		uint32_t Rejected = 0u;
		struct Commands_t
		{
			uint32_t Valid = 0u;
			uint32_t Invalid = 0u;
		} Commands;
		struct fc1_t
		{
			struct Fc_to_Pyro_t
			{
				uint32_t Count = 0u;
				int64_t Time = 0LL;
				int64_t Stamp = 0LL;
			} Fc_to_Pyro;
		} fc1;
	} Rx;
};
```

## The calcs: `calc/Latch.h`, `calc/BoardWrite.h`

A calc's views use the calc's own names, so one `Run` serves every instance:

```cpp
struct Latch
{
	struct Inputs
	{
		struct Seq_t
		{
			struct Igniter_t
			{
				const bool& Fire;
			} Igniter;
		} Seq;
		const float& Continuity;
	};

	struct Outputs
	{
		struct Igniter_t
		{
			bool& Continuity;
			bool& Fired;
		} Igniter;
	};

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

`Views` wires each port to a field of pyro1. A port with no `bind` takes the field of its own name, as `Latch_in`'s `Seq.Igniter.Fire` does:

```cpp
struct Memory
{
};

struct Views
{
	::Demo::Calc::BoardRead::Outputs BoardRead_out;
	::Demo::Calc::Latch::Inputs Latch_in;
	::Demo::Calc::Latch::Outputs Latch_out;
	::Demo::Calc::BoardWrite::Inputs BoardWrite_in;
	::Demo::Message::PyroTelemetry::Inputs PyroTelemetry_in;
	::Demo::Message::Pyro_to_Fc::Inputs Pyro_to_Fc_in;
	::Demo::Message::Fc_to_Pyro::Outputs fc1_Fc_to_Pyro_out;
	::Demo::Pyro1::Seq::Inputs Seq_in;
	::Demo::Pyro1::Seq::Outputs Seq_out;
	::Demo::Command::PyroCommands::Outputs PyroCommands_out;
	::Demo::Pyro1::Receiver::Outputs Receiver_out;
	Control::cycle_view_t Cycle_out;

	constexpr Views(::Demo::Pyro1::State& state, ::Demo::Pyro1::Inputs& in) :
		BoardRead_out{ { state.Board.In } },
		Latch_in{ { { in.Seq.Igniter.Fire } }, state.Board.In.Continuity },
		Latch_out{ { state.Igniter.Continuity, state.Igniter.Fired } },
		BoardWrite_in{ in.Seq.Igniter.Arm, in.Seq.Igniter.Fire },
		// … the messages' views
		Seq_in{ { in.Cmd.Arm }, { { in.fc1.Flight.CurrentState } } },
		Seq_out{ in.Seq.CurrentState, in.Seq.PreviousState, in.Seq.Pending, in.Seq.Tick, in.Seq.StateEntryTime, { in.Seq.Igniter.Arm, in.Seq.Igniter.Fire } },
		PyroCommands_out{ { in.Cmd.Arm }, { in.Rx.Commands.Valid, in.Rx.Commands.Invalid } },
		Receiver_out{ { in.Rx.Rejected } },
		Cycle_out{ { in.Cycle.ControlTime, in.Cycle.SkippedCycles, in.Cycle.MaxCycleTime } }
	{
	}
};

inline void RunBoardRead(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::Demo::Calc::BoardRead::Run(views.BoardRead_out, cycle);
}

inline void RunLatch(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::Demo::Calc::Latch::Run(views.Latch_in, views.Latch_out, cycle);
}

inline void InitBoardWrite(const Views& views, [[maybe_unused]] Memory& memory)
{
	::Demo::Calc::BoardWrite::Init(views.BoardWrite_in);
}

inline void RunBoardWrite(const Views& views, [[maybe_unused]] Memory& memory, const Control::cycle_t& cycle)
{
	::Demo::Calc::BoardWrite::Run(views.BoardWrite_in, cycle);
}
```

## Init and dispatch: `pyro1/Node.h`

`Init` calls each calc with `init: true`. `Run` follows the dispatch's order:

```cpp
struct Node
{
	using state_t = ::Demo::Pyro1::State;
	using inputs_t = ::Demo::Pyro1::Inputs;
	using memory_t = ::Demo::Pyro1::Memory;
	using views_t = ::Demo::Pyro1::Views;
	static constexpr const char* NAME = "pyro1";
	static constexpr size_t INDEX = ::Demo::Pyro1::INDEX;
	static constexpr Control::nano_t PERIOD = 20000000;
	static constexpr double RATE = static_cast<double>(Control::SECOND) / PERIOD;
	static constexpr bool CONSOLE = true;
	static constexpr std::span<const Control::service_t> SERVICES = ::Demo::SERVICES;
	static constexpr std::span<const size_t> LISTENS = ::Demo::Pyro1::LISTENS;
	static constexpr std::span<const size_t> SENDS = ::Demo::Pyro1::SENDS;

	static void Init(const ::Demo::Pyro1::Views& views, ::Demo::Pyro1::Memory& memory)
	{
		::Demo::Pyro1::InitBoardWrite(views, memory);
	}

	// … Receive

	static void Run(const ::Demo::Pyro1::Views& views, ::Demo::Pyro1::Memory& memory, const Control::nano_t now)
	{
		Control::cycle_t cycle = { now, PERIOD };
		::Demo::Pyro1::Seq::Run(views.Seq_in, views.Seq_out, now);
		::Demo::Pyro1::RunBoardRead(views, memory, cycle);
		::Demo::Pyro1::RunLatch(views, memory, cycle);
		::Demo::Pyro1::RunBoardWrite(views, memory, cycle);
	}

	// … Send
};
```

## Where they run: `src_demo/runtime/Node.h`

This part is hand-written, not generated. `Control::Node<Demo::Pyro1::Node, …>` binds the views as the program compiles, calls `Init` once, then calls `Run` every cycle:

```cpp
explicit Node(T_transport& transport, T_links& links = NO_LINKS) :
	memory(),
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
	T_node::Run(views, memory, now);
	T_node::Send(transport, cycle, now, views);
	// …
	cycle++;
}

static inline constinit state_t state{};
static inline constinit inputs_t inputs{};
static inline constinit const views_t views{ state, inputs };
```
