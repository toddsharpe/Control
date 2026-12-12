# A node's init and dispatch

This page shows how pyro1 starts and runs its dispatch, from its YAML to the data ctrlgen writes for it and the runtime running it. The generated C++ comes from `build/gen/demo` after `./build.sh` and is data alone, which the templates of `src_demo/runtime` turn into code as the program compiles; both are shown with their dox comments left out. [Runtime.md](../Runtime.md) has the cycle.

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

`State` holds what the node's calcs write. `Inputs` holds what its machine, its commands, its messages and the runtime write:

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

`Views` holds each instance's views, and its `wires_t` wires each port to a field of pyro1, in order. A port with no `bind` takes the field of its own name, as `Latch_in`'s `seq.igniter.fire` does:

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
	// …

	using wires_t = Control::Wires<
		Control::At<&::demo::pyro1::State::board, &::demo::pyro1::State::board_t::in>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire>,
		Control::At<&::demo::pyro1::State::board, &::demo::pyro1::State::board_t::in, &::demo::board_inputs::continuity>,
		Control::At<&::demo::pyro1::State::igniter, &::demo::pyro1::State::igniter_t::continuity_ctrl>,
		Control::At<&::demo::pyro1::State::igniter, &::demo::pyro1::State::igniter_t::fired_ctrl>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire>,
		// …
	>;
};
```

## Init and dispatch: `pyro1/Node.h`

`init_t` lists each calc instance to start. `run_t` lists the dispatch in its order, taking `fc_to_pyro` first and sending last, each step a calc and what it runs on:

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

	using init_t = Control::Steps<
		Control::Step<::demo::Calc::BoardRead, &::demo::pyro1::Views::BoardRead_out>,
		Control::Step<::demo::Calc::Latch, &::demo::pyro1::Views::Latch_in, &::demo::pyro1::Views::Latch_out>,
		Control::Step<Control::Override, &::demo::pyro1::Views::Latch_override>,
		Control::Step<::demo::Calc::BoardWrite, &::demo::pyro1::Views::BoardWrite_in>
	>;

	using run_t = Control::Steps<
		Control::Step<Control::Take<::demo::Message::fc_to_pyro>, &::demo::pyro1::Views::fc1_fc_to_pyro_out, &::demo::pyro1::Inbox::fc1_fc_to_pyro>,
		Control::Step<Control::Machine<::demo::pyro1::seq>, &::demo::pyro1::Views::seq_in, &::demo::pyro1::Views::seq_out>,
		Control::Step<Control::Override, &::demo::pyro1::Views::seq_override>,
		Control::Step<::demo::Calc::BoardRead, &::demo::pyro1::Views::BoardRead_out>,
		Control::Step<::demo::Calc::Latch, &::demo::pyro1::Views::Latch_in, &::demo::pyro1::Views::Latch_out>,
		Control::Step<Control::Override, &::demo::pyro1::Views::Latch_override>,
		Control::Step<::demo::Calc::BoardWrite, &::demo::pyro1::Views::BoardWrite_in>,
		Control::Step<Control::Send<::demo::pyro1::pyro_to_fc>, &::demo::pyro1::Views::pyro_to_fc_in, Control::FRAME<::demo::Service::pyro1_to_fc1>>,
		Control::Step<Control::Send<::demo::pyro1::pyro_telemetry>, &::demo::pyro1::Views::pyro_telemetry_in, Control::FRAME<::demo::Service::telem_general>>
	>;

	// … receive_t, a handler per service pyro1 listens on
};
```

## Taking a share: `pyro1/Messages.h`, `src_demo/runtime/Message.h`

A frame that comes is held in the `Inbox` until the step taking it, `Control::Take<fc_to_pyro>`, copies it into pyro1's fields:

```cpp
struct Inbox
{
	Control::held_t<::demo::Message::fc_to_pyro::Payload> fc1_fc_to_pyro;
};
```

```cpp
struct Take
{
	// … Receipt, the receipt the receiver's view ends with

	static void Run(const typename T_message::Outputs& out, held_t<typename T_message::Payload>& held, const cycle_t& cycle)
	{
		const receipt_t receipt = Receipt(out);
		if (Claim(held))
		{
			T_message::take_t::Take(out, held.payload);
			Taken(held, receipt, cycle.now);
		}
		Expect(receipt, cycle.now, T_message::PERIOD);
	}

	// … Run on a triple buffer, for a share with a task
};
```

## A step: `src_demo/runtime/Dispatch.h`

This part is hand-written, not generated. A step calls its calc on the views its ends name, and a list of steps runs each in order, every call direct:

```cpp
template <class T_calc, auto... ENDS>
struct Step
{
	template <typename T_context>
	static void Init([[maybe_unused]] const T_context& context)
	{
		T_calc::Init(Resolve<ENDS>(context)...);
	}

	template <typename T_context>
	static void Run(const T_context& context)
	{
		T_calc::Run(Resolve<ENDS>(context)..., context.cycle);
	}
};

template <class... T_steps>
struct Steps
{
	template <typename T_context>
	static void Init([[maybe_unused]] const T_context& context)
	{
		(T_steps::Init(context), ...);
	}

	template <typename T_context>
	static void Run([[maybe_unused]] const T_context& context)
	{
		(T_steps::Run(context), ...);
	}
};
```

## Where they run: `src_demo/runtime/Node.h`

This part is hand-written too. `Control::Node<demo::pyro1::Node, …>` binds the views as the program compiles, starts `init_t` once, then runs `run_t` every cycle:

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
	Dispatch<T_node>::Init(views, memory);
}

void Cycle(const nano_t now)
{
	// … cycle figures, then each waiting frame through Dispatch<T_node>::Receive
	Dispatch<T_node>::Run(transport, links, inbox, views, memory, cycle, now);
	cycle++;
}

static inline constinit state_t state{};
static inline constinit inputs_t inputs{};
static inline constinit const Bound<views_t> views{ state, inputs };
```
