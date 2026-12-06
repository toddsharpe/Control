# State machines

A machine is declared in YAML and generated as one function, `Run<Machine>`, with the same parts and the same
cycle as Orion's `StateMachine` block ([Orion/Demo/Lib/StateMachine.src](https://github.com/toddsharpe/Orion)).

```yaml
# Seq_sm.yaml, which Pyro_node.yaml lists in its machines
name: Seq
trace: true
outputs:
  - { name: Drogue.Fire, type: bool }
triggers:
  - { name: arm, command: ARM, when: [Cmd.Arm == true] }
  - { name: drogue, command: DROGUE, when: [fc1.Flight.CurrentState == Descent] }
states:
  - { name: Safe, transitions: { ARM: Armed } }
  - { name: Armed, phase: Live, transitions: { DROGUE: Drogue } }
  - name: Drogue
    phase: Live
    sequence:
      - { time: 0, set: { Drogue.Fire: true } }
      - { time: 25, set: { Drogue.Fire: false } }
phases:
  Live: [watch]
```

## Its parts

A machine's file is one YAML mapping, its `name` and these properties:

| Property | |
|---|---|
| `outputs: [{ name, type, default? }]` | the fields the machine writes, `in.Seq.Drogue.Fire` |
| `triggers: [{ name, command, when? }]` | each raises its command when every condition its `when` lists holds; none listed fires at once. A condition, `<field> <op> <value>`, reads any scalar field of the node, or a scalar member of a struct field, `Nav.Angle.Pitch`, against a value of its type, a constant or an expression among them, by `==`, `!=`, `<`, `<=`, `>` or `>=`; an enum or a bool by `==` or `!=` only. An enum command, such as `Cmd.Mode == Hover`, is how the ground picks a mode |
| `states: [{ name, phase?, transitions?, sequence? }]` | the first state listed is the initial one |
| `transitions: { <COMMAND>: <State> }` | the transitions a state acts on, in order |
| `sequence: [{ time, set?, timeout? }]` | what a state does as it goes: each entry's `set`, `{ <output>: <value> }`, writes outputs that many cycles after the state's entry. The time is a count of cycles or a time that is a whole number of them, `time: 500ms`, and a struct output takes a list of its members |
| `timeout: <COMMAND>` | in the last entry: raises a command at its time, which the state must act on |
| `phases: { <Phase>: [<name>, ...] }` | what a state in the phase enables: a calc instance of the node, which then runs only in such a state, or a flag a calc reads. A phase may enable nothing, `Pad: []` |
| `after: true` | runs the machine after the node's calcs ([Where it runs in the cycle](#where-it-runs-in-the-cycle)) |
| `trace: true` | prints `Seq state=<State> <output>=<value> ...` every cycle |

It generates `<Machine>_State`, `<Machine>_Command` (`NoCmd` first) and, with phases, `<Machine>_Phase` (`None`
first). It also writes these fields into the node's `Inputs`:
- `CurrentState`, `StateEntryTime`, `CurrentPhase`
- `Enabled.<name>` for each name any phase enables
- `Tick`, `Pending`

## Its cycle

Orion's, step for step:

1. **Raise a command.** Of the triggers whose command this state acts on, the first in the order the triggers
   are listed whose conditions all hold raises its command, unless one is already pending.
2. **Take the transition.** The state acts on the pending command: the new state, `Tick` 0,
   `StateEntryTime` now. The pending command clears either way.
3. **Set the phase.** The flags of what it enables are true and every other flag false. This is written every
   cycle, so the first cycle needs no special case.
4. **Apply the sequence.** This tick's entries write their outputs. A timeout raises its command, which step 2
   takes next cycle, so a dwell costs one cycle.
5. **Trace,** when asked.
6. **Count a tick.**

A calc instance the phase names runs only while its flag is set, so it skips a cycle as an Orion block whose
`{name}_enabled` is false does no work, and its outputs keep what it last wrote. A calc that must act in every
phase, as the demo's PID loops centre the gimbals outside the boost, reads a flag as an input instead: each
`Pid` instance wires its `Active` to `Flight.Enabled.Guide`.

## Where it runs in the cycle

A node's cycle takes its frames in, runs its machines, runs its calcs, then sends. A machine runs before the calcs
by default, so it decides on what they wrote last cycle and what peers sent this one; Orion's rocket machine,
listed first, decides the same way. `after: true` runs it after the calcs, on this cycle's values,
as Orion's lander machine, listed after the altitude it reads. A calc reading an `after` machine's field reads it
with `prev`, since that machine writes it later in the cycle.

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
