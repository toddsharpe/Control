# A state machine

This page shows pyro1's `seq` machine, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [StateMachines.md](../StateMachines.md) has the rules.

## The model

```yaml
# src_demo/nodes/pyro/sm/seq_sm.yaml
name: seq
outputs:
  - { name: igniter.arm, type: bool }
  - { name: igniter.fire, type: bool }
triggers:
  - name: arm
    command: ARM
    when:
      - cmd.arm == true
  - name: disarm
    command: DISARM
    when:
      - cmd.arm == false
  - name: fire
    command: FIRE
    when:
      - fc1.flight.current_state == Ignition
states:
  - name: Safe
    transitions: { ARM: Armed }
    sequence:
      - { time: 0, set: { igniter.arm: false } }
  - name: Armed
    transitions: { FIRE: Firing, DISARM: Safe }
    sequence:
      - { time: 0, set: { igniter.arm: true } }
  - name: Firing
    transitions: { DONE: Spent }
    sequence:
      - { time: 0, set: { igniter.fire: true } }
      - { time: 500_000_000, set: { igniter.fire: false }, timeout: DONE }
  - name: Spent
    sequence:
      - { time: 0, set: { igniter.arm: false } }
```

```yaml
# src_demo/nodes/pyro/pyro_node.yaml
period: 20_000_000 # 50Hz
dispatch:
  - machine: seq
  # …
```

## Its enums: `pyro/Types.h`

```cpp
enum class seq_State : uint32_t
{
	Safe,
	Armed,
	Firing,
	Spent
};

enum class seq_Command : uint32_t
{
	NoCmd,
	ARM,
	DISARM,
	FIRE,
	DONE
};
```

## Its fields: `pyro1/State.h`

The machine keeps its state and outputs in the node's `Inputs`:

```cpp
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
```

## The machine: `pyro1/Machines.h`

At a 20 ms period, `time: 500_000_000` is tick 25. seq has no phases, so the code has no step 3.

```cpp
struct seq
{
	struct Inputs
	{
		struct cmd_t
		{
			const bool& arm;
		} cmd;
		struct fc1_t
		{
			struct flight_t
			{
				const ::demo::fc::flight_State& current_state;
			} flight;
		} fc1;
	};

	struct Outputs
	{
		::demo::pyro::seq_State& current_state;
		::demo::pyro::seq_State& previous_state;
		::demo::pyro::seq_Command& pending;
		uint32_t& tick;
		int64_t& state_entry_time;
		struct igniter_t
		{
			bool& arm;
			bool& fire;
		} igniter;
	};

	static void Run(const Inputs& in, const Outputs& out, const Control::nano_t now)
	{
		// Step 1: Raise the first command whose trigger holds, among those the state acts on.
		switch (out.current_state)
		{
			case ::demo::pyro::seq_State::Safe:
				if (out.pending == ::demo::pyro::seq_Command::NoCmd && in.cmd.arm == true)
					out.pending = ::demo::pyro::seq_Command::ARM;
				break;
			case ::demo::pyro::seq_State::Armed:
				if (out.pending == ::demo::pyro::seq_Command::NoCmd && in.cmd.arm == false)
					out.pending = ::demo::pyro::seq_Command::DISARM;
				if (out.pending == ::demo::pyro::seq_Command::NoCmd && in.fc1.flight.current_state == ::demo::fc::flight_State::Ignition)
					out.pending = ::demo::pyro::seq_Command::FIRE;
				break;
			default:
				break;
		}

		// Step 2: Take the pending command's transition, then clear it.
		switch (out.current_state)
		{
			case ::demo::pyro::seq_State::Safe:
				if (out.pending == ::demo::pyro::seq_Command::ARM)
				{
					out.previous_state = out.current_state;
					out.current_state = ::demo::pyro::seq_State::Armed;
					out.tick = 0u;
					out.state_entry_time = now;
				}
				break;
			case ::demo::pyro::seq_State::Armed:
				if (out.pending == ::demo::pyro::seq_Command::FIRE)
				{
					out.previous_state = out.current_state;
					out.current_state = ::demo::pyro::seq_State::Firing;
					out.tick = 0u;
					out.state_entry_time = now;
				}
				if (out.pending == ::demo::pyro::seq_Command::DISARM)
				{
					out.previous_state = out.current_state;
					out.current_state = ::demo::pyro::seq_State::Safe;
					out.tick = 0u;
					out.state_entry_time = now;
				}
				break;
			case ::demo::pyro::seq_State::Firing:
				if (out.pending == ::demo::pyro::seq_Command::DONE)
				{
					out.previous_state = out.current_state;
					out.current_state = ::demo::pyro::seq_State::Spent;
					out.tick = 0u;
					out.state_entry_time = now;
				}
				break;
			default:
				break;
		}
		out.pending = ::demo::pyro::seq_Command::NoCmd;

		// Step 4: Apply the events due on this tick of the state, a timeout raising its command for the next cycle.
		switch (out.current_state)
		{
			case ::demo::pyro::seq_State::Safe:
				if (out.tick == 0u)
					out.igniter.arm = false;
				break;
			case ::demo::pyro::seq_State::Armed:
				if (out.tick == 0u)
					out.igniter.arm = true;
				break;
			case ::demo::pyro::seq_State::Firing:
				if (out.tick == 0u)
					out.igniter.fire = true;
				if (out.tick == 25u)
				{
					out.igniter.fire = false;
					out.pending = ::demo::pyro::seq_Command::DONE;
				}
				break;
			case ::demo::pyro::seq_State::Spent:
				if (out.tick == 0u)
					out.igniter.arm = false;
				break;
			default:
				break;
		}

		out.tick++;
	}
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` binds the machine's views to its fields once, at compile time:

```cpp
seq_in{ { in.cmd.arm }, { { in.fc1.flight.current_state } } },
seq_out{ in.seq.current_state, in.seq.previous_state, in.seq.pending, in.seq.tick, in.seq.state_entry_time, { in.seq.igniter.arm_ctrl, in.seq.igniter.fire_ctrl } },
```

## Running: `pyro1/Node.h`

The machine runs where the node's dispatch lists it:

```cpp
static void Run(T_transport& transport, [[maybe_unused]] T_links& links, ::demo::pyro1::Inbox& inbox, const ::demo::pyro1::Views& views, ::demo::pyro1::Memory& memory, const uint64_t count, const Control::nano_t now)
{
	// …
	::demo::pyro1::seq::Run(views.seq_in, views.seq_out, now);
	// …
}
```

## The drawing: `pyro1/seq.dot`

```dot
digraph seq
{
	rankdir=LR;
	node [shape=box, style=rounded];
	__entry [shape=point];
	__entry -> Safe;
	Safe -> Armed [label="ARM\ncmd.arm == true"];
	Armed -> Firing [label="FIRE\nfc1.flight.current_state == Ignition"];
	Armed -> Safe [label="DISARM\ncmd.arm == false"];
	Firing -> Spent [label="DONE", style=dashed];
}
```
