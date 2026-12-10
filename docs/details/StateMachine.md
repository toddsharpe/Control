# A state machine

This page shows pyro1's `Seq` machine, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [StateMachines.md](../StateMachines.md) has the rules.

## The model

```yaml
# src_demo/nodes/pyro/sm/Seq_sm.yaml
name: Seq
outputs:
  - { name: Igniter.Arm, type: bool }
  - { name: Igniter.Fire, type: bool }
triggers:
  - name: arm
    command: ARM
    when:
      - Cmd.Arm == true
  - name: disarm
    command: DISARM
    when:
      - Cmd.Arm == false
  - name: fire
    command: FIRE
    when:
      - fc1.Flight.CurrentState == Ignition
states:
  - name: Safe
    transitions: { ARM: Armed }
    sequence:
      - { time: 0, set: { Igniter.Arm: false } }
  - name: Armed
    transitions: { FIRE: Firing, DISARM: Safe }
    sequence:
      - { time: 0, set: { Igniter.Arm: true } }
  - name: Firing
    transitions: { DONE: Spent }
    sequence:
      - { time: 0, set: { Igniter.Fire: true } }
      - { time: 500_000_000, set: { Igniter.Fire: false }, timeout: DONE }
  - name: Spent
    sequence:
      - { time: 0, set: { Igniter.Arm: false } }
```

```yaml
# src_demo/nodes/pyro/Pyro_node.yaml
period: 20_000_000
dispatch:
  - machine: Seq
  # …
```

## Its enums: `Pyro/Types.h`

```cpp
enum class Seq_State : uint32_t
{
	Safe,
	Armed,
	Firing,
	Spent
};

enum class Seq_Command : uint32_t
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
```

## The machine: `pyro1/Machines.h`

At a 20 ms period, `time: 500_000_000` is tick 25. Seq has no phases, so the code has no step 3.

```cpp
struct Seq
{
	struct Inputs
	{
		struct Cmd_t
		{
			const bool& Arm;
		} Cmd;
		struct fc1_t
		{
			struct Flight_t
			{
				const ::Demo::Fc::Flight_State& CurrentState;
			} Flight;
		} fc1;
	};

	struct Outputs
	{
		::Demo::Pyro::Seq_State& CurrentState;
		::Demo::Pyro::Seq_State& PreviousState;
		::Demo::Pyro::Seq_Command& Pending;
		uint32_t& Tick;
		int64_t& StateEntryTime;
		struct Igniter_t
		{
			bool& Arm;
			bool& Fire;
		} Igniter;
	};

	static void Run(const Inputs& in, const Outputs& out, const Control::nano_t now)
	{
		// Step 1: Raise the first command whose trigger holds, among those the state acts on.
		switch (out.CurrentState)
		{
			case ::Demo::Pyro::Seq_State::Safe:
				if (out.Pending == ::Demo::Pyro::Seq_Command::NoCmd && in.Cmd.Arm == true)
					out.Pending = ::Demo::Pyro::Seq_Command::ARM;
				break;
			case ::Demo::Pyro::Seq_State::Armed:
				if (out.Pending == ::Demo::Pyro::Seq_Command::NoCmd && in.Cmd.Arm == false)
					out.Pending = ::Demo::Pyro::Seq_Command::DISARM;
				if (out.Pending == ::Demo::Pyro::Seq_Command::NoCmd && in.fc1.Flight.CurrentState == ::Demo::Fc::Flight_State::Ignition)
					out.Pending = ::Demo::Pyro::Seq_Command::FIRE;
				break;
			default:
				break;
		}

		// Step 2: Take the pending command's transition, then clear it.
		switch (out.CurrentState)
		{
			case ::Demo::Pyro::Seq_State::Safe:
				if (out.Pending == ::Demo::Pyro::Seq_Command::ARM)
				{
					out.PreviousState = out.CurrentState;
					out.CurrentState = ::Demo::Pyro::Seq_State::Armed;
					out.Tick = 0u;
					out.StateEntryTime = now;
				}
				break;
			case ::Demo::Pyro::Seq_State::Armed:
				if (out.Pending == ::Demo::Pyro::Seq_Command::FIRE)
				{
					out.PreviousState = out.CurrentState;
					out.CurrentState = ::Demo::Pyro::Seq_State::Firing;
					out.Tick = 0u;
					out.StateEntryTime = now;
				}
				if (out.Pending == ::Demo::Pyro::Seq_Command::DISARM)
				{
					out.PreviousState = out.CurrentState;
					out.CurrentState = ::Demo::Pyro::Seq_State::Safe;
					out.Tick = 0u;
					out.StateEntryTime = now;
				}
				break;
			case ::Demo::Pyro::Seq_State::Firing:
				if (out.Pending == ::Demo::Pyro::Seq_Command::DONE)
				{
					out.PreviousState = out.CurrentState;
					out.CurrentState = ::Demo::Pyro::Seq_State::Spent;
					out.Tick = 0u;
					out.StateEntryTime = now;
				}
				break;
			default:
				break;
		}
		out.Pending = ::Demo::Pyro::Seq_Command::NoCmd;

		// Step 4: Apply the events due on this tick of the state, a timeout raising its command for the next cycle.
		switch (out.CurrentState)
		{
			case ::Demo::Pyro::Seq_State::Safe:
				if (out.Tick == 0u)
					out.Igniter.Arm = false;
				break;
			case ::Demo::Pyro::Seq_State::Armed:
				if (out.Tick == 0u)
					out.Igniter.Arm = true;
				break;
			case ::Demo::Pyro::Seq_State::Firing:
				if (out.Tick == 0u)
					out.Igniter.Fire = true;
				if (out.Tick == 25u)
				{
					out.Igniter.Fire = false;
					out.Pending = ::Demo::Pyro::Seq_Command::DONE;
				}
				break;
			case ::Demo::Pyro::Seq_State::Spent:
				if (out.Tick == 0u)
					out.Igniter.Arm = false;
				break;
			default:
				break;
		}

		out.Tick++;
	}
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` binds the machine's views to its fields once, at compile time:

```cpp
Seq_in{ { in.Cmd.Arm }, { { in.fc1.Flight.CurrentState } } },
Seq_out{ in.Seq.CurrentState, in.Seq.PreviousState, in.Seq.Pending, in.Seq.Tick, in.Seq.StateEntryTime, { in.Seq.Igniter.Arm, in.Seq.Igniter.Fire } },
```

## Running: `pyro1/Node.h`

The machine runs where the node's dispatch lists it:

```cpp
static void Run(const ::Demo::Pyro1::Views& views, ::Demo::Pyro1::Memory& memory, const Control::nano_t now)
{
	Control::cycle_t cycle = { now, PERIOD };
	::Demo::Pyro1::Seq::Run(views.Seq_in, views.Seq_out, now);
	// …
}
```

## The drawing: `pyro1/Seq.dot`

```dot
digraph Seq
{
	rankdir=LR;
	node [shape=box, style=rounded];
	__entry [shape=point];
	__entry -> Safe;
	Safe -> Armed [label="ARM\nCmd.Arm == true"];
	Armed -> Firing [label="FIRE\nfc1.Flight.CurrentState == Ignition"];
	Armed -> Safe [label="DISARM\nCmd.Arm == false"];
	Firing -> Spent [label="DONE", style=dashed];
}
```
