# State machines

A machine is declared in text and generated as one function, `Run<Machine>`, with the same parts and the same
cycle as Orion's `StateMachine` block ([Orion/Demo/Lib/StateMachine.src](https://github.com/toddsharpe/Orion)).

```
# Seq.sm, which Pyro.node lists as machine Seq
machine Seq

output bool Drogue.Fire

trigger arm     -> ARM     when Cmd.Arm == true
trigger drogue  -> DROGUE  when fc.Flight.CurrentState == Descent

state Safe
	ARM -> Armed

state Armed phase Live
	DROGUE -> Drogue

state Drogue phase Live
	at 0 Drogue.Fire = true
	at 25 Drogue.Fire = false

phase Live: watch

trace
```

## Its parts

| Part | |
|---|---|
| `output <type> <name> [= <default>]` | a field the machine writes, `in.Seq.Drogue.Fire` |
| `trigger <name> -> <COMMAND> [when <field> <op> <value> [and ...]]` | raises a command when every condition holds; none listed fires at once. A condition reads any scalar field of the node, or a scalar member of a struct field, `Nav.Angle.Pitch`, against a value of its type, a constant or an expression among them, by `==`, `!=`, `<`, `<=`, `>` or `>=`; an enum or a bool by `==` or `!=` only. An enum command, such as `Cmd.Mode == Hover`, is how the ground picks a mode |
| `state <Name> [phase <Phase>]` | the first state listed is the initial one |
| `<COMMAND> -> <State>` | a transition the state acts on |
| `at <tick> <output> = <value>` | an event: writes an output that many cycles after the state's entry. The tick is a count of cycles or a time that is a whole number of them, `at 500ms`, and a struct output takes a list of its members |
| `at <tick> timeout <COMMAND>` | the last event: raises a command, which the state must act on |
| `phase <Phase>: <name> ...` | what a state in the phase enables: a calc instance of the node, which then runs only in such a state, or a flag a calc reads. A phase may enable nothing |
| `trace` | prints `Seq state=<State> <output>=<value> ...` every cycle |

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
4. **Apply events.** This tick's events write their outputs. A timeout raises its command, which step 2 takes
   next cycle, so a dwell costs one cycle.
5. **Trace,** when asked.
6. **Count a tick.**

A calc instance the phase names runs only while its flag is set, so it skips a cycle as an Orion block whose
`{name}_enabled` is false does no work, and its outputs keep what it last wrote. A calc that must act in every
phase, as the demo's PID loops centre the gimbals outside the boost, reads a flag as an input instead: each
`Pid` instance wires its `Active` to `Flight.Enabled.Guide`.

## Where it runs in the cycle

A node's cycle takes its frames in, runs its machines, runs its calcs, then sends. A machine runs before the calcs
by default, so it decides on what they wrote last cycle and what peers sent this one; Orion's rocket machine,
listed first, decides the same way. `machine <Name> after` runs it after the calcs, on this cycle's values,
as Orion's lander machine, listed after the altitude it reads. A calc reading an `after` machine's field reads it
with `prev`, since that machine writes it later in the cycle.

## What ctrlgen checks

Orion's `sm_validate`, each reported at its line:
- the machine has at least one state, and no state or trigger is declared twice
- every trigger reads a field the node has, or a member of one, as a scalar, against a value its type accepts
- every transition goes to a state that exists, and a state acts on a command once
- a timeout is a state's last event, and the state acts on it
- every event is on a whole tick and writes one of the machine's outputs, with a value of its type
- every command raised is acted on somewhere, and every command acted on is raised by a trigger or a timeout
- every phase a state names is declared, and every declared phase has a state in it
- each calc instance a phase names is gated by one machine, and every other name a phase enables is read by something
- every state is reachable from the first

It also draws the machine as Orion does: `<Machine>.dot`, a node per state with the first marked as the entry,
a box per shared phase, and each edge labelled with its command and the conditions that raise it, dashed for a
timeout.
