# Blocks

## Overview

A block is a piece of hand-written C++ with declared inputs, outputs, state and params. Its definition, a YAML file, says what it reads and writes. A node's dispatch makes an instance of it and binds its ports to the node's fields. `ctrlgen` generates the block's header and all the wiring; you write two functions, `Init` and `Run`.

## Details

### The definition

The file is `<Name>_block.yaml`, in `blocks/` when nodes share it or in `nodes/<node>/blocks/` when it is one node's own. It may sit in any subfolder. A block is found by name alone, so no two blocks in a model may share a name.

| Key | Meaning |
|---|---|
| `name` | the block's name, and its file's |
| `imports` | the constants, types and enums it uses |
| `params` | values fixed where the block is instanced; each may have a `default` |
| `inputs` | what it reads; `prev: true` marks one that reads last cycle's value |
| `outputs` | what it writes |
| `state` | what it keeps between cycles |
| `types` | type names, such as `T`, that its ports may use |

A port's type is `bool`, `u8` to `u64`, `i8` to `i64`, `f32`, `f64`, a type or enum of the model, or an array of one, such as `f32[3]`. An input may also be a list, `bool[]`, which takes however many fields an instance binds. A param may be a `service`, which takes a service's name and gives the block its address and port.

### An instance

A dispatch entry instances a block.

| Key | Meaning |
|---|---|
| `block` | the definition's name |
| `name` | the instance's name; the definition's when left out |
| `bind` | what each port and param is bound to |
| `types` | a type for each of the definition's type names |

Binding rules:

- **A port left unbound** uses the field with the port's own name. A port named `nav.pitch` reads or writes the node's `nav.pitch`.
- **An output** is bound to a field's name. That makes the instance the field's writer.
- **An input** is bound to a field, one element of an array field (`imu.accel[2]`), or a value. A value is a number, `true` or `false`, an enum member, a constant, or arithmetic on them. The name `period` is the node's own period.
- **A list input** is bound to a list of fields and values.
- **A param** is bound to a value. A param with no default must be bound.

An input whose field is written later in the dispatch needs `prev: true` in the definition; one written earlier must not have it.

The manifest can change an instance's binds for one physical node, under `overrides:`.

### What you write

For each block, a `.cpp` beside its YAML with two functions:

```cpp
static bool Init(const Inputs& in, const Outputs& out);
static void Run(const Inputs& in, const Outputs& out);
```

- `Inputs` holds a const reference per input. `Outputs` holds a reference per output and per state field.
- All fields start at zero. `Init` sets any that should start otherwise, and returns false to stop the node from starting.
- `Run` is called once per cycle.
- Params arrive as a template argument, so they are compile-time constants and `if constexpr` can drop code an instance does not need.
- A block with `types` is a class template, and takes no params.

The generated header sits where the block's file sits in the model, as `<ns>/blocks/Pid_block.h` for `blocks/Pid_block.yaml`. The `.cpp` ends by including `instances/<Name>_block.h` beside it. That generated header instantiates the block for each set of params or types the model uses, so the template's body stays in the `.cpp`.

### What a block gets for free

- On a node that takes commands, each scalar output can be overridden by the operator, see [Commanding](Commanding.md).
- A state machine's phase can switch an instance's `Run` on and off, see [State machine](StateMachine.md).

## Implementation

The PID block's definition:

```yaml
# src_falcon/blocks/Pid_block.yaml
name: Pid
params:
  - { name: Kp, type: f32 }
  - { name: Ki, type: f32, default: 0 }
  - { name: Kd, type: f32 }
  - { name: Limit, type: f32 }
  - { name: Period, type: i64 }
inputs:
  - { name: Active, type: bool }
  - { name: Setpoint, type: f32 }
  - { name: Measurement, type: f32 }
  - { name: Rate, type: f32 }
outputs:
  - { name: Command, type: f32 }
state:
  - { name: Integral, type: f32 }
```

The header generated from it, `build/gen/falcon/blocks/Pid_block.h`:

```cpp
struct Pid
{
	struct Inputs
	{
		const bool& Active;
		const float& Setpoint;
		const float& Measurement;
		const float& Rate;
	};

	struct Outputs
	{
		float& Command;
		float& Integral;
	};

	struct Params
	{
		float Kp;
		float Ki;
		float Kd;
		float Limit;
		int64_t Period;
	};

	template <Params param>
	static bool Init(const Inputs& in, const Outputs& out);

	template <Params param>
	static void Run(const Inputs& in, const Outputs& out);
};
```

The hand-written body, with its comments left out:

```cpp
// src_falcon/blocks/Pid.cpp
template <falcon::Block::Pid::Params param>
void falcon::Block::Pid::Run(const Inputs& in, const Outputs& out)
{
	if (!in.Active)
	{
		out.Integral = 0.0f;
		out.Command = 0.0f;
		return;
	}

	const float error = in.Setpoint - in.Measurement;
	float command = param.Kp * error - param.Kd * in.Rate;
	if constexpr (param.Ki != 0.0f)
	{
		out.Integral += error * (static_cast<float>(param.Period) / Control::SECOND);
		command += param.Ki * out.Integral;
	}
	out.Command = std::clamp(command, -param.Limit, param.Limit);
}

#include "falcon/blocks/instances/Pid_block.h"
```

An instance, in stage 1's guidance node:

```yaml
# src_falcon/nodes/boost_gnc/boost_gnc_node.yaml
  - block: Pid
    name: GimbalPid
    bind:
      Kp: GimbalKp
      Kd: GimbalKd
      Limit: GimbalLimit
      Period: period
      Active: guide.burn
      Setpoint: guide.pitch
      Measurement: nav.pitch
      Rate: nav.rate
      Command: ctrl.gimbal
```

Its wiring and its call, in `build/gen/falcon/s1_gnc/s1_gnc.cpp`. The state field `Integral` got a field of the instance's own, and the output goes to `ctrl.gimbal_ctrl` because an operator may override it:

```cpp
.GimbalPid_in{ state.guide.burn, state.guide.pitch, state.nav.pitch, state.nav.rate },
.GimbalPid_out{ state.ctrl.gimbal_ctrl, state.GimbalPid.Integral },

::falcon::Block::Pid::Run<::falcon::Block::Pid::Params{ 0.7f, 0.0f, 0.45f, 5.0f, 10000000LL }>(views.GimbalPid_in, views.GimbalPid_out);
```

A list input is an array of pointers behind a `Control::List`, which reads like a range of values:

```yaml
# src_falcon/nodes/boost_fc/boost_fc_node.yaml
  - block: All
    name: EnginesReady
    bind:
      Flags: [m1.engine.ready, m2.engine.ready, m3.engine.ready, m4.engine.ready, m5.engine.ready, m6.engine.ready, m7.engine.ready, m8.engine.ready, m9.engine.ready]
      Result: health.engines_ready
```

```cpp
// build/gen/falcon/s1_fc/s1_fc.cpp
.EnginesReady_Flags_list{ &state.m1.engine.ready, &state.m2.engine.ready, &state.m3.engine.ready, &state.m4.engine.ready, &state.m5.engine.ready, &state.m6.engine.ready, &state.m7.engine.ready, &state.m8.engine.ready, &state.m9.engine.ready },
.EnginesReady_in{ views.EnginesReady_Flags_list },
```

A block with `types` is instanced with a type for each. Every engine uses `Pick` to copy the run command the manifest gave it into a field its machine reads:

```yaml
# src_falcon/blocks/Pick_block.yaml
name: Pick
types:
  - T
inputs:
  - { name: In, type: T }
outputs:
  - { name: Out, type: T }
```

```yaml
# src_falcon/nodes/merlin/merlin_node.yaml
  - block: Pick
    name: RunCommand
    types:
      T: bool
    bind:
      In: s1_fc.flight.engines.outer
      Out: cmd.run
```
