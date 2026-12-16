# Alarms

## Overview

An alarm is a named bool that is true while a set of conditions holds. A node lists its alarms in one file and one `alarms` block in its dispatch. Each alarm can be inhibited by the operator, latches a flag when it trips until the operator resets it, and lets the operator change the limits it compares against.

## Details

### The alarm file

The file is `nodes/<node>/alarms/<node>_alarms.yaml`. Its name ends in `_alarms` and is the file's name. The node lists `- alarms: <name>` in its dispatch, before its state machine, so the machine can act on an alarm in the same cycle.

Each entry of `alarms:` has a `name` and its conditions:

- `when_all` holds when every condition is active;
- `when_1` holds when any one is.

An alarm takes exactly one of the two.

### A condition

```yaml
- { value1: nav.rate, op: gt, value2: TumbleRate, persistence: 10 }
```

| Key | Meaning |
|---|---|
| `value1`, `value2` | the two things compared |
| `op` | `gt`, `gte`, `lt`, `lte`, `eq` or `ne` |
| `persistence` | how many cycles in a row the comparison must be true before the condition is active; 1 or more |

One of the two values must be a channel, a field of the node. The other is a second channel of the same type, or a value: a number, `true` or `false`, an enum member, a constant, or arithmetic on them. A value takes the channel's type. A bool or an enum compares only by `eq` or `ne`.

### What each alarm gives the node

For an alarm named `falling`:

| Field | Operator can command it | Meaning |
|---|---|---|
| `alarm.falling` | no | the alarm |
| `alarm.falling_inhibit` | yes | while true, the alarm is held false |
| `alarm.falling_reset` | yes | clears the latch on the cycle it goes from false to true |
| `alarm.falling_alarmed` | no | the latch: true once the alarm is true, until a reset |
| `alarm.falling_reset_previous` | no | the reset as the cycle before found it, which is how the block sees it go true |
| `alarm.falling_<n>_count` | no | condition `n`'s run of true cycles, when its persistence is over 1 |
| `alarm.falling_<n>_value<1 or 2>` | by override | the value condition `n` compares against, when it is not a channel |

Conditions are numbered from 1. A value's field is named for the condition and for the side it was written on, so a constant written as `value2` in the first condition is `alarm.falling_1_value2`.

That field is overridable like any block output, with `alarm.falling_1_value2_override` and `alarm.falling_1_value2_operator`, so the operator can change a limit while the node runs. See [Commanding](Commanding.md).

Each field has one writer. The operator's commands write the inhibit and the reset, which the block only reads; the block writes the alarm, its latch and its counts, which no command reaches.

A node with no `commands` block has no operator: its alarms get no inhibit and no reset, so a latch stays set, and their values stay compile-time constants.

### Each cycle

For each alarm, in the order listed:

1. Each condition with a persistence over 1 updates its count: one more while its comparison is true, up to the persistence, and zero as soon as it is false.
2. The alarm is set: not inhibited, and all (or any) of its conditions active. A condition is active when its comparison is true, or when its count has reached its persistence.
3. The latch is cleared if the reset is true and was false the cycle before, and set if the alarm is true.

Five consequences:

- An inhibited alarm does not latch.
- Counts keep running while an alarm is inhibited, so it returns at once when the inhibit is lifted.
- A reset works on its rising edge only. One left true clears the latch once, and the latch sets again the next time the alarm is true.
- To reset again, the operator commands the reset false and then true.
- A reset that goes true while the alarm is still true does nothing, and is spent: the latch stays set until a later reset.

A channel written later in the dispatch is read as last cycle's value. An overridden limit takes effect one cycle after the command arrives.

### Changing a limit per node

The manifest can rebind a value for one physical node, under the alarm file's name. The key is `<alarm>.<condition>.value1` or `value2`:

```yaml
- node: afts
  name: s2_afts
  overrides:
    afts_alarms:
      tumbling.1.value2: 15.0
```

## Implementation

A flight termination system's alarms, the rules a stage must keep while it climbs:

```yaml
# src_falcon/nodes/afts/alarms/afts_alarms.yaml
name: afts_alarms
imports:
  - falcon_const
alarms:
  - name: tumbling
    when_1:
      - { value1: nav.rate, op: gt, value2: TumbleRate, persistence: 10 }
      - { value1: nav.rate, op: lt, value2: -TumbleRate, persistence: 10 }
  - name: off_course
    when_1:
      - { value1: nav.pitch, op: lt, value2: PitchFloor, persistence: 10 }
      - { value1: nav.pitch, op: gt, value2: PitchCeiling, persistence: 10 }
  - name: falling
    when_all:
      - { value1: nav.climb, op: lt, value2: FallRate, persistence: 20 }
```

```yaml
# src_falcon/nodes/afts/afts_node.yaml
dispatch:
  # ...
  - alarms: afts_alarms
  - machine: afts
```

The fields in the node's state, `build/gen/falcon/s1_afts/s1_afts.h`:

```cpp
struct alarm_t
{
	bool tumbling_inhibit;
	bool tumbling_reset;
	// ...
	bool tumbling;
	// ...
	bool tumbling_alarmed;
	// ...
	uint32_t tumbling_1_count;
	uint32_t tumbling_2_count;
	// ...
	bool tumbling_reset_previous;
	// ...
	float tumbling_1_value2_ctrl;
	bool tumbling_1_value2_override;
	float tumbling_1_value2_operator;
	float tumbling_1_value2;
	// ...
} alarm;
```

The block, `build/gen/falcon/s1_afts/afts_alarms.cpp`. `Init` gives each value its constant; `Run` compares against the field, which the operator may have overridden. Counting and latching are the runtime's, `Control::Alarm` in `inc/runtime/Alarm.h`, and compile into the `Run` as if they were written there:

```cpp
bool falcon::s1_afts::afts_alarms::Init(const Inputs&, const Outputs& out)
{
	out.values.tumbling.c1 = 25.0f;
	out.values.tumbling.c2 = -25.0f;
	// ...
	return true;
}

void falcon::s1_afts::afts_alarms::Run(const Inputs& in, const Outputs& out)
{
	out.counts.tumbling.c1 = Control::Alarm::Count(in.tumbling.c1.value1 > in.tumbling.c1.value2, out.counts.tumbling.c1, 10u);
	out.counts.tumbling.c2 = Control::Alarm::Count(in.tumbling.c2.value1 < in.tumbling.c2.value2, out.counts.tumbling.c2, 10u);
	out.alarm.tumbling = !in.tumbling.inhibit && (out.counts.tumbling.c1 >= 10u || out.counts.tumbling.c2 >= 10u);
	Control::Alarm::Latch(out.alarm.tumbling, in.tumbling.reset, out.reset_previous.tumbling, out.alarmed.tumbling);
	// ...
	out.counts.falling.c1 = Control::Alarm::Count(in.falling.c1.value1 < in.falling.c1.value2, out.counts.falling.c1, 20u);
	out.alarm.falling = !in.falling.inhibit && out.counts.falling.c1 >= 20u;
	Control::Alarm::Latch(out.alarm.falling, in.falling.reset, out.reset_previous.falling, out.alarmed.falling);
}

// inc/runtime/Alarm.h
[[gnu::always_inline]] static uint32_t Count(const bool held, const uint32_t count, const uint32_t persistence)
{
	return held ? std::min(count + 1u, persistence) : 0u;
}

[[gnu::always_inline]] static void Latch(const bool alarm, const bool reset, bool& previous, bool& alarmed)
{
	alarmed = alarm || (alarmed && (!reset || previous));
	previous = reset;
}
```

The commands these add to the node, each listed in `build/gen/falcon/s1_afts/node_commands.txt`:

- `alarm.tumbling_inhibit`, `alarm.tumbling_reset`
- `alarm.tumbling_1_value2_override`, `alarm.tumbling_1_value2_operator`
- `alarm.tumbling_2_value2_override`, `alarm.tumbling_2_value2_operator`
- and the same for `off_course` and `falling`

Anything else in the node can use an alarm by its field. The system's machine terminates the flight on any of the three, and its telemetry carries each:

```yaml
# src_falcon/nodes/afts/sm/afts_sm.yaml
  - name: violation
    command: TERMINATE
    when_1:
      - alarm.tumbling == true
      - alarm.off_course == true
      - alarm.falling == true
```
