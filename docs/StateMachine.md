# State machine

## Overview

A state machine sequences a node. It holds one current state, moves between states on commands, and in each state sets outputs on a timeline. Commands come from triggers, which watch the node's fields, and from timeouts, which a state raises after a set time. A machine can also name phases, which switch other blocks on and off.

## Details

### The machine file

The file is `nodes/<node>/sm/<name>_sm.yaml`, or `sm/<name>_sm.yaml` when several kinds of node run it, and the node lists `- machine: <name>` in its dispatch.

| Key | Meaning |
|---|---|
| `name` | the machine's name |
| `outputs` | the fields it sets, each a name and type |
| `triggers` | what raises a command from the node's fields |
| `states` | its states; the first is where it starts |
| `phases` | names switched on in each phase |

A trigger has a `name`, the `command` it raises, and conditions such as `cmd.run == true`:

- `when_all` holds when every condition is true;
- `when_1` holds when any one is.

A trigger takes exactly one of the two.

A state has a `name`, an optional `phase`, `transitions` that map a command to the next state, and a `sequence`. Each sequence entry has a `time` and does one or both of:

- `set`: give outputs values;
- `timeout`: raise a command.

`time` is nanoseconds since the state was entered, a whole number of the node's cycles and fewer than 4294967295 of them. `time: "*"` means every cycle in the state; the star must be quoted, and a timeout cannot use it.

### Its fields

All sit under the machine's name, as `engine.current_state`.

| Field | Meaning |
|---|---|
| `current_state`, `previous_state` | where it is and where it was |
| `pending` | the command buffer; `NoCmd` when empty |
| `tick` | cycles since the state was entered; it stops at 4294967295 |
| `state_entry_time` | the cycle time it was entered at, for the first state the time of the first cycle |
| each output | as declared |
| `current_phase`, `enabled.<Name>` | only when the machine has phases |

### Each cycle

1. **Triggers.** If the command buffer is empty, try the triggers in the order listed. The first one that holds puts its command in the buffer. Only triggers whose command the current state has a transition for are tried.
2. **Transition.** If the current state has a transition for the buffered command, move to the next state, set `tick` to zero and note the entry time. Then empty the buffer.
3. **Phases.** Set `current_phase` and every `enabled` flag from the current state's phase.
4. **Sequence.** Run the current state's entries for this tick. After a transition that is the `time: 0` entries; otherwise it is whichever entries fall on this tick. A timeout puts its command in the buffer, where it waits for the next cycle.
5. **Tick.** Add one to `tick`, unless it has reached the most a `u32` holds.

Two consequences:

- A timeout's command is acted on one cycle after it is raised, and while it waits the triggers are not tried.
- A machine leaves its first state the same way as any other. A state nothing waits in raises its own command at time zero: `- { time: 0, timeout: GO }`.

### Phases

`phases:` maps each phase to a list of names. For each name the machine has a bool field, `<machine>.enabled.<Name>`, true while the current state's phase lists that name.

- A name that is a hand-written block of the same node is gated: the node runs it only while its flag is true. A block that two machines name runs only while both flags are true.
- Any other name is just a flag for something to read. The build fails if nothing does.

### Checks

The build fails when a transition's command has nothing to raise it, when a timeout raises a command its state has no transition for, when a transition names no state, or when a trigger has no conditions.

## Implementation

An engine controller's machine, which both kinds of engine run:

```yaml
# src_falcon/sm/engine_sm.yaml
name: engine
outputs:
  - { name: ready, type: bool }
  - { name: valve, type: bool }
  - { name: igniter, type: bool }
triggers:
  - name: start
    command: START
    when_all:
      - cmd.run == true
  - name: lit
    command: LIT
    when_all:
      - chamber.lit == true
  - name: stop
    command: STOP
    when_all:
      - cmd.run == false
  - name: flameout
    command: FLAMEOUT
    when_all:
      - chamber.lit == false
states:
  - name: Off
    transitions: { START: Startup }
    sequence:
      - { time: 0, set: { ready: true, valve: false, igniter: false } }
  - name: Startup
    transitions: { LIT: Running, STOP: Shutdown, NOLIGHT: Fault }
    sequence:
      - { time: 0, set: { ready: false, valve: true, igniter: true } }
      - { time: 1_500_000_000, timeout: NOLIGHT }
  - name: Running
    transitions: { STOP: Shutdown, FLAMEOUT: Fault }
    sequence:
      - { time: 0, set: { igniter: false } }
  - name: Shutdown
    transitions: { DONE: Off }
    sequence:
      - { time: 0, set: { valve: false, igniter: false } }
      - { time: 500_000_000, timeout: DONE }
  - name: Fault
    sequence:
      - { time: 0, set: { ready: false, valve: false, igniter: false } }
```

Its enums for a Merlin, `build/gen/falcon/nodes/merlin/merlin_node.h`:

```cpp
enum class engine_State : uint32_t
{
	Off,
	Startup,
	Running,
	Shutdown,
	Fault
};

enum class engine_Command : uint32_t
{
	NoCmd,
	START,
	LIT,
	STOP,
	FLAMEOUT,
	NOLIGHT,
	DONE
};
```

Its `Run`, `build/gen/falcon/m1/engine.cpp`, shortened to one state per step. At a 10 ms period, `time: 1_500_000_000` is tick 150. What every machine does the same way is the runtime's, `Control::Machine` in `inc/runtime/Machine.h`, and compiles into the `Run` as if it were written there:

```cpp
void falcon::m1::engine::Run(const Inputs& in, const Outputs& out)
{
	Control::Machine::Enter(in, out);

	switch (out.current_state)
	{
		case ::falcon::merlin::engine_State::Startup:
			if (out.pending == ::falcon::merlin::engine_Command::NoCmd && in.chamber.lit == true)
				out.pending = ::falcon::merlin::engine_Command::LIT;
			if (out.pending == ::falcon::merlin::engine_Command::NoCmd && in.cmd.run == false)
				out.pending = ::falcon::merlin::engine_Command::STOP;
			break;
		// ...
	}

	switch (out.current_state)
	{
		case ::falcon::merlin::engine_State::Startup:
			if (out.pending == ::falcon::merlin::engine_Command::LIT)
				Control::Machine::Move(in, out, ::falcon::merlin::engine_State::Running);
			// ...
			break;
		// ...
	}
	out.pending = ::falcon::merlin::engine_Command::NoCmd;

	switch (out.current_state)
	{
		case ::falcon::merlin::engine_State::Startup:
			if (out.tick == 0u)
			{
				out.ready = false;
				out.valve = true;
				out.igniter = true;
			}
			if (out.tick == 150u)
				out.pending = ::falcon::merlin::engine_Command::NOLIGHT;
			break;
		// ...
	}

	Control::Machine::Tick(out);
}
```

`Enter` notes the entry time on a state's first tick, `Move` is the transition, and `Tick` is the last step:

```cpp
// inc/runtime/Machine.h
template <typename Inputs, typename Outputs, typename State>
[[gnu::always_inline]] static void Move(const Inputs& in, const Outputs& out, const State target)
{
	out.previous_state = out.current_state;
	out.current_state = target;
	out.tick = 0u;
	out.state_entry_time = in.CycleTime;
}
```

Stage 1's flight machine has phases. Each names a flag, and the flags go to the guidance node in a share, which steers by them:

```yaml
# src_falcon/nodes/boost_fc/sm/flight_sm.yaml
  - name: Ascent
    phase: Ascent
    transitions: { MECO: Meco }
phases:
  Ascent:
    - ascent
```

```cpp
// build/gen/falcon/s1_fc/flight.cpp
		case ::falcon::boost_fc::flight_State::Ascent:
			out.enabled.ascent = true;
			out.enabled.flip = false;
			out.enabled.entry = false;
			out.enabled.aero = false;
			out.enabled.landing = false;
			out.current_phase = ::falcon::boost_fc::flight_Phase::Ascent;
			break;
```

```yaml
# src_falcon/share/boost_fc_to_gnc_share.yaml
devices:
  - { name: flight.enabled.ascent, type: bool }
```

A phase that names a hand-written block of the same node gates it: the node's dispatch runs that block only while its flag is true. The rocket in `src_demo` does this:

```cpp
// build/gen/demo/fc1/fc1.cpp
	if (state.flight.enabled.BurnoutDetect)
		::demo::Block::BurnoutDetect::Run(views.BurnoutDetect_in, views.BurnoutDetect_out);
```

The generator also writes a diagram of each machine, `build/gen/falcon/m1/engine.dot`.
