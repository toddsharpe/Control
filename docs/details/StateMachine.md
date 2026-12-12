# A state machine

This page shows pyro1's `seq` machine, from its YAML to the data ctrlgen writes for it and the runtime stepping it. The generated C++ comes from `build/gen/demo` after `./build.sh` and is data alone, which the templates of `src_demo/runtime` turn into code as the program compiles; both are shown with their dox comments left out. [StateMachines.md](../StateMachines.md) has the rules.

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

At a 20 ms period, `time: 500_000_000` is tick 25. A trigger names the field it compares, and an event the output it sets, by its place in the machine's views. seq has no phases, so every state's is `Control::NoPhase`.

```cpp
struct seq
{
	static constexpr const char* NAME = "seq";
	static constexpr bool TRACE = false;
	static constexpr auto NONE = ::demo::pyro::seq_Command::NoCmd;

	using Inputs = Control::Reads<Control::Types<bool, ::demo::fc::flight_State>>;

	using Outputs = Control::Writes<Control::Types<::demo::pyro::seq_State, ::demo::pyro::seq_State, ::demo::pyro::seq_Command, uint32_t, int64_t, bool, bool>>;

	static constexpr std::array<const char*, 2> OUTPUTS = { { "igniter.arm", "igniter.fire" } };

	using triggers_t = Control::Triggers<
		Control::Trigger<::demo::pyro::seq_Command::ARM, Control::Eq<0, true>>,
		Control::Trigger<::demo::pyro::seq_Command::DISARM, Control::Eq<0, false>>,
		Control::Trigger<::demo::pyro::seq_Command::FIRE, Control::Eq<1, ::demo::fc::flight_State::Ignition>>
	>;

	using states_t = Control::States<
		Control::State<
			::demo::pyro::seq_State::Safe,
			Control::NoPhase,
			Control::Moves<Control::Move<::demo::pyro::seq_Command::ARM, ::demo::pyro::seq_State::Armed>>,
			Control::Events<
				Control::On<0u, Control::Set<5, false>>
			>
		>,
		Control::State<
			::demo::pyro::seq_State::Armed,
			Control::NoPhase,
			Control::Moves<Control::Move<::demo::pyro::seq_Command::FIRE, ::demo::pyro::seq_State::Firing>, Control::Move<::demo::pyro::seq_Command::DISARM, ::demo::pyro::seq_State::Safe>>,
			Control::Events<
				Control::On<0u, Control::Set<5, true>>
			>
		>,
		Control::State<
			::demo::pyro::seq_State::Firing,
			Control::NoPhase,
			Control::Moves<Control::Move<::demo::pyro::seq_Command::DONE, ::demo::pyro::seq_State::Spent>>,
			Control::Events<
				Control::On<0u, Control::Set<6, true>>,
				Control::On<25u, Control::Set<6, false>, Control::Raise<::demo::pyro::seq_Command::DONE>>
			>
		>,
		Control::State<
			::demo::pyro::seq_State::Spent,
			Control::NoPhase,
			Control::Moves<>,
			Control::Events<
				Control::On<0u, Control::Set<5, false>>
			>
		>
	>;
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` holds the machine's views, and its `wires_t` lists the field each of their references is bound to, in order, once, at compile time:

```cpp
struct Views
{
	// …
	::demo::pyro1::seq::Inputs seq_in;
	::demo::pyro1::seq::Outputs seq_out;
	// …

	using wires_t = Control::Wires<
		// …
		Control::At<&::demo::pyro1::Inputs::cmd, &::demo::pyro1::Inputs::cmd_t::arm>,
		Control::At<&::demo::pyro1::Inputs::fc1, &::demo::pyro1::Inputs::fc1_t::flight, &::demo::pyro1::Inputs::fc1_t::flight_t::current_state>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::current_state>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::previous_state>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::pending>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::tick>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::state_entry_time>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm_ctrl>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire_ctrl>,
		// …
	>;
};
```

## Running: `pyro1/Node.h`

The machine is a step where the node's dispatch lists it:

```cpp
using run_t = Control::Steps<
	// …
	Control::Step<Control::Machine<::demo::pyro1::seq>, &::demo::pyro1::Views::seq_in, &::demo::pyro1::Views::seq_out>,
	// …
>;
```

## Stepping: `src_demo/runtime/Machine.h`

This part is hand-written, not generated. `Control::Machine<seq>` steps the machine a cycle from its `triggers_t` and `states_t`, each a fold over the list, so it compiles to the comparisons and assignments the lists name:

```cpp
static void Run(const inputs_t& in, const outputs_t& out, const cycle_t& cycle)
{
	using states_t = typename T_machine::states_t;

	// Step 1: Raise the first trigger that holds, while no command is pending.
	states_t::template Raise<T_machine>(in, out);

	// Step 2: Move on the pending command, then clear it.
	states_t::Move(out, cycle.now);
	Get<MachineSlot::PENDING>(out) = T_machine::NONE;

	// Step 3: Set the phase of the state it is now in.
	states_t::Gate(out);

	// Step 4: Run the state's events on this tick.
	states_t::Fire(out);

	// Step 5: Print the state and outputs, when the machine is traced.
	if constexpr (T_machine::TRACE)
		Trace(out, std::make_index_sequence<T_machine::OUTPUTS.size()>());

	// Step 6: Count the tick.
	Get<MachineSlot::TICK>(out)++;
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
