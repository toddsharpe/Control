# State machines

A machine is declared in YAML and generated as a struct named for it, `seq`: `Inputs`, a view of the fields its
triggers compare, `Outputs`, a view of its state, the state it left, its pending command, its tick, when its state
began, its phase, each block's flag and each output, and its triggers and states as data, `triggers_t` and
`states_t`. `Control::Machine<seq>` ([Machine.h](../src_demo/runtime/Machine.h)) is the calc stepping it one cycle
on them, with the same parts and the same cycle as Orion's `StateMachine` block
([Orion/Demo/Lib/StateMachine.src](https://github.com/toddsharpe/Orion)). The node's `Views` binds them once as
`seq_in` and `seq_out`.

```yaml
# seq_sm.yaml, which pyro_node.yaml lists in its machines
name: seq
trace: true
outputs:
  - { name: drogue.fire, type: bool }
triggers:
  - name: arm
    command: ARM
    when:
      - cmd.arm == true
  - name: drogue
    command: DROGUE
    when:
      - fc1.flight.current_state == Descent
states:
  - { name: Safe, transitions: { ARM: Armed } }
  - { name: Armed, phase: Live, transitions: { DROGUE: Drogue } }
  - name: Drogue
    phase: Live
    sequence:
      - { time: 0, set: { drogue.fire: true } }
      - { time: 500_000_000, set: { drogue.fire: false } }
phases:
  Live:
    - watch
```

## Its parts

A machine's file is one YAML mapping, its `name` and these properties:

| Property | |
|---|---|
| `outputs: [{ name, type, default? }]` | the machine's own fields, `in.seq.drogue.fire`, which a calc reads by binding an input to one, `Fire0: seq.drogue.fire`; the machine's step binds nothing |
| `triggers: [{ name, command, when? }]` | each raises its command when every condition its `when` lists holds; none listed fires at once. A trigger's name only labels it, in errors, so it may be a C++ keyword, as `auto`; its command may not. A condition, `<field> <op> <value>`, reads any scalar field of the node, or a scalar member of a struct field, `nav.angle.pitch`, against a value of its type, a constant or an expression among them, by `==`, `!=`, `<`, `<=`, `>` or `>=`; an enum or a bool by `==` or `!=` only. An enum command, such as `Cmd.Mode == Hover`, is how the operator picks a mode |
| `states: [{ name, phase?, transitions?, sequence? }]` | the first state listed is the initial one |
| `transitions: { <COMMAND>: <State> }` | the transitions a state acts on, in order |
| `sequence: [{ time, set?, timeout? }]` | what a state does as it goes: each entry's `set`, `{ <output>: <value> }`, writes outputs that long after the state's entry. The time is in nanoseconds and a whole number of the node's cycles, `time: 500_000_000`, and a struct output takes a list of its members |
| `timeout: <COMMAND>` | in the last entry: raises a command at its time, which the state must act on |
| `phases: { <Phase>: [<name>, ...] }` | what a state in the phase enables: a calc instance of the node, which then runs only in such a state, or a flag a calc reads. A phase may enable nothing, `Pad: []` |
| `trace: true` | prints `seq state=<State> <output>=<value> ...` every cycle |

It generates `<Machine>_State`, `<Machine>_Command` (`NoCmd` first) and, with phases, `<Machine>_Phase` (`None`
first). It also writes these fields into the node's `Inputs`:
- `current_state`, `previous_state`, `state_entry_time`, `current_phase`: `previous_state` is the state the last
  transition left, and the initial state until one is taken
- `enabled.<name>` for each name any phase enables
- `tick`, `pending`

## Its cycle

Orion's, step for step:

1. **Raise a command.** Of the triggers whose command this state acts on, the first in the order the triggers
   are listed whose conditions all hold raises its command, unless one is already pending.
2. **Take the transition.** The state acts on the pending command: the state it leaves as `previous_state`, the
   new state, `tick` 0, `state_entry_time` now. The pending command clears either way.
3. **Set the phase.** The flags of what it enables are true and every other flag false. This is written every
   cycle, so the first cycle needs no special case.
4. **Apply the sequence.** This tick's entries write their outputs. A timeout raises its command, which step 2
   takes next cycle, so a dwell costs one cycle.
5. **Trace,** when asked.
6. **Count a tick.**

A calc instance the phase names runs only while its flag is set, so it skips a cycle as an Orion block whose
`{name}_enabled` is false does no work, and its outputs keep what it last wrote. A calc that must act in every
phase, as the demo's PID loops centre the gimbals outside the boost, reads a flag as an input instead: each
`Pid` instance wires its `Active` to `flight.enabled.Guide`.

## Where it runs in the cycle

A node's cycle takes its frames in, runs its dispatch, then sends. The dispatch lists the node's machines and calc
instances in the order they run, as Orion's blocks run in the order listed. A machine listed before the calcs
decides on what they wrote last cycle and what peers sent this one, as Orion's rocket machine, listed first, does.
One listed after a calc decides on what that calc wrote this cycle, as Orion's lander machine, listed after the
altitude it reads. A calc listed before a machine reads that machine's fields with `prev`, since the machine
writes them later in the cycle.

## What ctrlgen checks

Orion's `sm_validate`, each reported at its file's line:
- the machine has at least one state, and no state or trigger is declared twice
- every trigger reads a field the node has, or a member of one, as a scalar, against a value its type accepts
- every transition goes to a state that exists, and a state acts on a command once
- a timeout is in a sequence's last entry, and the state acts on it
- every entry of a sequence is on a whole tick and writes the machine's outputs, each with a value of its type
- every command raised is acted on somewhere, and every command acted on is raised by a trigger or a timeout
- every phase a state names is declared, and every declared phase has a state in it
- each calc instance a phase names is gated by one machine, and every other name a phase enables is read by something
- every state is reachable from the first

It also draws the machine as Orion does: `<Machine>.dot`, a node per state with the first marked as the entry,
a box per shared phase, and each edge labelled with its command and the conditions that raise it, dashed for a
timeout.
