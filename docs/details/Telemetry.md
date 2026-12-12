# A telemetry sender

This page shows pyro1 sending `pyro_telemetry`, from its YAML to the data ctrlgen writes for it and the runtime sending it. The generated C++ comes from `build/gen/demo` after `./build.sh` and is data alone, which the templates of `src_demo/runtime` turn into code as the program compiles; both are shown with their dox comments left out. [Frames.md](../Frames.md) has the frame's layout.

## The model

```yaml
# src_demo/nodes/pyro/telem/pyro_telemetry_telem.yaml
name: pyro_telemetry
imports:
  - services_svc
  - rocket_const
  - fc_node
  - pyro_node
period: TelemetryPeriod # 10Hz
service: telem_general
devices:
  - { name: seq.current_state, type: pyro.seq_State }
  - { name: board.in.bus, type: f32 }
  - { name: board.in.continuity, type: f32 }
  - { name: fc1.flight.current_state, type: fc.flight_State }
  - { name: rx.commands.valid, type: u32 }
  - { name: rx.commands.invalid, type: u32 }
  - { name: rx.fc1.fc_to_pyro.count, type: u32 }
  - { name: rx.rejected, type: u32 }
  - { name: cycle.control_time, type: i64 }
  - { name: cycle.skipped_cycles, type: u32 }
  - { name: cycle.max_cycle_time, type: i64 }
  - { name: seq.igniter.arm, type: bool }
  - { name: seq.igniter.arm_ctrl, type: bool }
  - { name: seq.igniter.arm_operator, type: bool }
  - { name: seq.igniter.fire, type: bool }
  - { name: seq.igniter.fire_ctrl, type: bool }
  - { name: seq.igniter.fire_operator, type: bool }
  - { name: igniter.continuity, type: bool }
  - { name: igniter.continuity_ctrl, type: bool }
  - { name: igniter.continuity_operator, type: bool }
  - { name: igniter.fired, type: bool }
  - { name: igniter.fired_ctrl, type: bool }
  - { name: igniter.fired_operator, type: bool }
  - { name: seq.igniter.arm_override, type: bool }
  - { name: seq.igniter.fire_override, type: bool }
  - { name: igniter.continuity_override, type: bool }
  - { name: igniter.fired_override, type: bool }
```

```yaml
# src_demo/imports/rocket_const.yaml
constants:
  # …
  TelemetryPeriod: 100_000_000
```

```yaml
# src_demo/svc/services_svc.yaml
services:
  - { name: telem_general, address: 239.255.47.2, port: 47201, limit: show }
```

```yaml
# src_demo/nodes/pyro/pyro_node.yaml
period: 20_000_000 # 50Hz
dispatch:
  # …
  - telemetry: pyro_telemetry
```

## The message: `message/pyro_telemetry.h`

This header is the same whichever node sends the message. Its `Inputs` is a reference per part, and its `send_t` says where each starts in the frame, after the 52-byte header, and where it is in the payload, its bools last, eight to a byte:

```cpp
struct pyro_telemetry
{
	static constexpr const char* NAME = "pyro_telemetry";
	static constexpr const char* SCHEMA_TEXT = "e:[Safe|Armed|Firing|Spent]:pyro.seq_State;e:[Init|Pad|Ready|Armed|Ignition|Boost|Coast|Descent|Landed|Abort]:fc.flight_State;pyro.seq_State:seq.current_state;f32:board.in.bus;f32:board.in.continuity;fc.flight_State:fc1.flight.current_state;u32:rx.commands.valid;u32:rx.commands.invalid;u32:rx.fc1.fc_to_pyro.count;u32:rx.rejected;i64:cycle.control_time;u32:cycle.skipped_cycles;i64:cycle.max_cycle_time;b:seq.igniter.arm;b:seq.igniter.arm_ctrl;b:seq.igniter.arm_operator;b:seq.igniter.fire;b:seq.igniter.fire_ctrl;b:seq.igniter.fire_operator;b:igniter.continuity;b:igniter.continuity_ctrl;b:igniter.continuity_operator;b:igniter.fired;b:igniter.fired_ctrl;b:igniter.fired_operator;b:seq.igniter.arm_override;b:seq.igniter.fire_override;b:igniter.continuity_override;b:igniter.fired_override";
	static constexpr uint8_t SCHEMA[] = {
		// … the schema text, DEFLATE'd
	};
	static constexpr Control::hash_t HASH = { 0x44, 0x1c, 0x0f, 0xcb, 0x66, 0xb5, 0x0c, 0xa2, 0xed, 0x28, 0x6f, 0x05, 0xd0, 0xf4, 0x9e, 0x2d };
	static constexpr uint16_t FRAGMENTS = 19;
	static constexpr size_t SIZE = 106;
	static constexpr Control::nano_t PERIOD = 100000000;
	static constexpr Control::nano_t PHASE = 0;

	// … Payload, for whatever reads the frame

	using Inputs = Control::Reads<Control::Types<::demo::pyro::seq_State, float, float, ::demo::fc::flight_State, uint32_t, uint32_t, uint32_t, uint32_t, int64_t, uint32_t, int64_t, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool, bool>>;

	// … Outputs, for a node that receives it

	using send_t = Control::Parts<
		Control::Part<52, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::current_state>,
		Control::Part<56, &::demo::Message::pyro_telemetry::Payload::board, &::demo::Message::pyro_telemetry::Payload::board_t::in, &::demo::Message::pyro_telemetry::Payload::board_t::in_t::bus>,
		Control::Part<60, &::demo::Message::pyro_telemetry::Payload::board, &::demo::Message::pyro_telemetry::Payload::board_t::in, &::demo::Message::pyro_telemetry::Payload::board_t::in_t::continuity>,
		Control::Part<64, &::demo::Message::pyro_telemetry::Payload::fc1, &::demo::Message::pyro_telemetry::Payload::fc1_t::flight, &::demo::Message::pyro_telemetry::Payload::fc1_t::flight_t::current_state>,
		Control::Part<68, &::demo::Message::pyro_telemetry::Payload::rx, &::demo::Message::pyro_telemetry::Payload::rx_t::commands, &::demo::Message::pyro_telemetry::Payload::rx_t::commands_t::valid>,
		Control::Part<72, &::demo::Message::pyro_telemetry::Payload::rx, &::demo::Message::pyro_telemetry::Payload::rx_t::commands, &::demo::Message::pyro_telemetry::Payload::rx_t::commands_t::invalid>,
		Control::Part<76, &::demo::Message::pyro_telemetry::Payload::rx, &::demo::Message::pyro_telemetry::Payload::rx_t::fc1, &::demo::Message::pyro_telemetry::Payload::rx_t::fc1_t::fc_to_pyro, &::demo::Message::pyro_telemetry::Payload::rx_t::fc1_t::fc_to_pyro_t::count>,
		Control::Part<80, &::demo::Message::pyro_telemetry::Payload::rx, &::demo::Message::pyro_telemetry::Payload::rx_t::rejected>,
		Control::Part<84, &::demo::Message::pyro_telemetry::Payload::cycle, &::demo::Message::pyro_telemetry::Payload::cycle_t::control_time>,
		Control::Part<92, &::demo::Message::pyro_telemetry::Payload::cycle, &::demo::Message::pyro_telemetry::Payload::cycle_t::skipped_cycles>,
		Control::Part<96, &::demo::Message::pyro_telemetry::Payload::cycle, &::demo::Message::pyro_telemetry::Payload::cycle_t::max_cycle_time>,
		Control::Bit<104, 0, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::arm>,
		Control::Bit<104, 1, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::arm_ctrl>,
		Control::Bit<104, 2, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::arm_operator>,
		Control::Bit<104, 3, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::fire>,
		Control::Bit<104, 4, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::fire_ctrl>,
		Control::Bit<104, 5, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::fire_operator>,
		Control::Bit<104, 6, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::continuity>,
		Control::Bit<104, 7, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::continuity_ctrl>,
		Control::Bit<104, 8, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::continuity_operator>,
		Control::Bit<104, 9, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::fired>,
		Control::Bit<104, 10, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::fired_ctrl>,
		Control::Bit<104, 11, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::fired_operator>,
		Control::Bit<104, 12, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::arm_override>,
		Control::Bit<104, 13, &::demo::Message::pyro_telemetry::Payload::seq, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter, &::demo::Message::pyro_telemetry::Payload::seq_t::igniter_t::fire_override>,
		Control::Bit<104, 14, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::continuity_override>,
		Control::Bit<104, 15, &::demo::Message::pyro_telemetry::Payload::igniter, &::demo::Message::pyro_telemetry::Payload::igniter_t::fired_override>
	>;

	using take_t = send_t;

	using gates_t = Control::Gates<>;
};
```

## pyro1's spec: `pyro1/Specs.h`

The divider is the message's 100 ms over the node's 20 ms:

```cpp
inline constexpr Control::node_name_t NODE_NAME = { 'p', 'y', 'r', 'o', '1', 0, 0 };

inline constexpr std::array<size_t, 2> SENDS = { { ::demo::Service::telem_general, ::demo::Service::pyro1_to_fc1 } };

struct pyro_telemetry : ::demo::Message::pyro_telemetry
{
	static constexpr const char* NAME = "pyro1.pyro_telemetry";
	static constexpr uint64_t DIVIDER = 5;
	static constexpr uint64_t SLOT = 0;
	static constexpr Control::frame_spec_t SPEC = { ::demo::pyro1::NODE_NAME, HASH, SCHEMA, FRAGMENTS, SIZE };
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` holds the message's view, and its `wires_t` binds each part to pyro1's field of the same name:

```cpp
struct Views
{
	// …
	::demo::Message::pyro_telemetry::Inputs pyro_telemetry_in;
	// …

	using wires_t = Control::Wires<
		// …
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::current_state>,
		Control::At<&::demo::pyro1::State::board, &::demo::pyro1::State::board_t::in, &::demo::board_inputs::bus>,
		Control::At<&::demo::pyro1::State::board, &::demo::pyro1::State::board_t::in, &::demo::board_inputs::continuity>,
		Control::At<&::demo::pyro1::Inputs::fc1, &::demo::pyro1::Inputs::fc1_t::flight, &::demo::pyro1::Inputs::fc1_t::flight_t::current_state>,
		Control::At<&::demo::pyro1::Inputs::rx, &::demo::pyro1::Inputs::rx_t::commands, &::demo::pyro1::Inputs::rx_t::commands_t::valid>,
		Control::At<&::demo::pyro1::Inputs::rx, &::demo::pyro1::Inputs::rx_t::commands, &::demo::pyro1::Inputs::rx_t::commands_t::invalid>,
		Control::At<&::demo::pyro1::Inputs::rx, &::demo::pyro1::Inputs::rx_t::fc1, &::demo::pyro1::Inputs::rx_t::fc1_t::fc_to_pyro, &::demo::pyro1::Inputs::rx_t::fc1_t::fc_to_pyro_t::count>,
		Control::At<&::demo::pyro1::Inputs::rx, &::demo::pyro1::Inputs::rx_t::rejected>,
		Control::At<&::demo::pyro1::Inputs::cycle, &::demo::pyro1::Inputs::cycle_t::control_time>,
		Control::At<&::demo::pyro1::Inputs::cycle, &::demo::pyro1::Inputs::cycle_t::skipped_cycles>,
		Control::At<&::demo::pyro1::Inputs::cycle, &::demo::pyro1::Inputs::cycle_t::max_cycle_time>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm_ctrl>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm_operator>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire_ctrl>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire_operator>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::continuity>,
		Control::At<&::demo::pyro1::State::igniter, &::demo::pyro1::State::igniter_t::continuity_ctrl>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::continuity_operator>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::fired>,
		Control::At<&::demo::pyro1::State::igniter, &::demo::pyro1::State::igniter_t::fired_ctrl>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::fired_operator>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::arm_override>,
		Control::At<&::demo::pyro1::Inputs::seq, &::demo::pyro1::Inputs::seq_t::igniter, &::demo::pyro1::Inputs::seq_t::igniter_t::fire_override>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::continuity_override>,
		Control::At<&::demo::pyro1::Inputs::igniter, &::demo::pyro1::Inputs::igniter_t::fired_override>,
		// …
	>;
};
```

## Checking: `pyro1/Messages.h`

Each type pyro1 packs is checked to take the bytes ctrlgen counted:

```cpp
static_assert(Control::WIRE_SIZE<bool> == 1, "ctrlgen and Control::Put disagree on bool");
static_assert(Control::WIRE_SIZE<float> == 4, "ctrlgen and Control::Put disagree on float");
static_assert(Control::WIRE_SIZE<::demo::fc::flight_State> == 4, "ctrlgen and Control::Put disagree on ::demo::fc::flight_State");
static_assert(Control::WIRE_SIZE<int64_t> == 8, "ctrlgen and Control::Put disagree on int64_t");
static_assert(Control::WIRE_SIZE<::demo::pyro::seq_State> == 4, "ctrlgen and Control::Put disagree on ::demo::pyro::seq_State");
static_assert(Control::WIRE_SIZE<uint32_t> == 4, "ctrlgen and Control::Put disagree on uint32_t");
```

## Sending: `pyro1/Node.h`

The send is a step of pyro1's dispatch, where its file lists it, a calc of the runtime's on the message's view and the service it goes on:

```cpp
using run_t = Control::Steps<
	Control::Step<Control::Take<::demo::Message::fc_to_pyro>, &::demo::pyro1::Views::fc1_fc_to_pyro_out, &::demo::pyro1::Inbox::fc1_fc_to_pyro>,
	Control::Step<Control::Machine<::demo::pyro1::seq>, &::demo::pyro1::Views::seq_in, &::demo::pyro1::Views::seq_out>,
	Control::Step<Control::Override, &::demo::pyro1::Views::seq_override>,
	Control::Step<::demo::Calc::BoardRead, &::demo::pyro1::Views::BoardRead_out>,
	Control::Step<::demo::Calc::Latch, &::demo::pyro1::Views::Latch_in, &::demo::pyro1::Views::Latch_out>,
	Control::Step<Control::Override, &::demo::pyro1::Views::Latch_override>,
	Control::Step<::demo::Calc::BoardWrite, &::demo::pyro1::Views::BoardWrite_in>,
	Control::Step<Control::Send<::demo::pyro1::pyro_to_fc>, &::demo::pyro1::Views::pyro_to_fc_in, Control::FRAME<::demo::Service::pyro1_to_fc1>>,
	Control::Step<Control::Send<::demo::pyro1::pyro_telemetry>, &::demo::pyro1::Views::pyro_telemetry_in, Control::FRAME<::demo::Service::telem_general>>
>;
```

## Packing and sending: `src_demo/runtime/Message.h`

This part is hand-written, not generated. `Control::Send<pyro_telemetry>` packs the frame by the message's `send_t`, a `Control::Put` per part at its offset, and sends it on the cycles its divider meets:

```cpp
inline void Pack(uint8_t (&frame)[T_spec::SIZE], const typename T_spec::Inputs& in, const nano_t now, const uint64_t sequence)
{
	WriteHeader(frame, T_spec::SPEC, now, sequence);
	T_spec::send_t::template Pack<typename T_spec::Payload>(frame, in);
}

struct Send
{
	// … Due, whether it is the message's cycle and each of its gates is true

	template <Transport T_transport>
	static void Run(const typename T_spec::Inputs& in, const port_t<T_transport>& port, const cycle_t& cycle)
	{
		if (Due(in, cycle))
		{
			uint8_t frame[T_spec::SIZE];
			Pack<T_spec>(frame, in, cycle.now, cycle.count / T_spec::DIVIDER);
			port.transport.Send(port.service, frame, sizeof(frame));
		}
	}

	// … Run on a triple buffer, for a share with a task
};
```
