Ctrlgen Phases (the pipeline)
ParseConfig - read values from yaml into models, no transforms. If yaml is every changed this is all that needs to change.
FindDeps - Find and parse all the other files referenced, recursive.
GatherTypes - Collect all constants and enums.
CreateNodes - Create concrete nodes.
EvalExpressions - Evaluate expressions, sub in any constants, int parsing
CreateBlocks - Create models for built in blocks.
TransformInputs - Support operator overloading. Add operator mux blocks
BuildModel - Create Vehicle/Node models. All of state is known, inputs verified, outputs verified
CheckModel - Do vehicle wide checks - telem budgets, share periods. Do budget checks here.
OutputArtifacts - output state machine diagrams, state flow through graph diagframs, etc here.
Lower - Generate text ready IR
Emit - Generate c++

Built in blocks
- Share - cyclic node to node messages specifying multiple devices
- Commanding - one time message specifying a single device by hash (pick a phase to verify no hash collisions)
- Telemetry - cyclic node message specifying devices not for another =node
- State Machine - use orions semantics (should be same as previous ctrlgen attemps)

Operator overloading like 483f14841b9749b0e265d81c4498b7d6da72270a did
- each blocks output creates a hidden _ctrl, _operator, and _override flags that are mux'd after that block runs.

Generate
- node state, node init/dispatch methods. Init calls every block init, returning false if any fail. Use a RET_IF_NOT(cond, value) macro that prints cond if it fails. definde in src.
- per block input/output views (block state is in output view)
- Generate built in blocks (one cs file for each) - share, command, state machine

Terms
- block: Dispatch is a set of blocks

Immutable
Drive by a pipeline mechanism that will show all errors in a phase at a time, and can early exit the compilation.

