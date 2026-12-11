# A telemetry sender

This page shows pyro1 sending `pyro_telemetry`, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [Frames.md](../Frames.md) has the frame's layout.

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
  - { name: seq.igniter.arm, type: bool }
  - { name: seq.igniter.fire, type: bool }
  - { name: igniter.continuity, type: bool }
  - { name: igniter.fired, type: bool }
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

This header is the same whichever node sends the message:

```cpp
struct pyro_telemetry
{
	static constexpr const char* NAME = "pyro_telemetry";
	static constexpr const char* SCHEMA_TEXT = "e:[Safe|Armed|Firing|Spent]:pyro.seq_State;e:[Init|Pad|Ready|Armed|Ignition|Boost|Coast|Descent|Landed|Abort]:fc.flight_State;pyro.seq_State:seq.current_state;bool:seq.igniter.arm;bool:seq.igniter.fire;bool:igniter.continuity;bool:igniter.fired;f32:board.in.bus;f32:board.in.continuity;fc.flight_State:fc1.flight.current_state;u32:rx.commands.valid;u32:rx.commands.invalid;u32:rx.fc1.fc_to_pyro.count;u32:rx.rejected;i64:cycle.control_time;u32:cycle.skipped_cycles;i64:cycle.max_cycle_time";
	static constexpr uint8_t SCHEMA[] = {
		// … the schema text, DEFLATE'd
	};
	static constexpr Control::hash_t HASH = { 0x75, 0x0f, 0x48, 0x44, 0x66, 0xdb, 0x63, 0xeb, 0x03, 0xa0, 0xc0, 0xd8, 0x2c, 0xf5, 0x4c, 0x46 };
	static constexpr uint16_t FRAGMENTS = 16;
	static constexpr size_t SIZE = 108;
	static constexpr Control::nano_t PERIOD = 100000000;
	static constexpr Control::nano_t PHASE = 0;

	// … Payload, for whatever reads the frame

	struct Inputs
	{
		struct seq_t
		{
			const ::demo::pyro::seq_State& current_state;
			struct igniter_t
			{
				const bool& arm;
				const bool& fire;
			} igniter;
		} seq;
		struct igniter_t
		{
			const bool& continuity;
			const bool& fired;
		} igniter;
		struct board_t
		{
			struct in_t
			{
				const float& bus;
				const float& continuity;
			} in;
		} board;
		struct fc1_t
		{
			struct flight_t
			{
				const ::demo::fc::flight_State& current_state;
			} flight;
		} fc1;
		struct rx_t
		{
			struct commands_t
			{
				const uint32_t& valid;
				const uint32_t& invalid;
			} commands;
			struct fc1_t
			{
				struct fc_to_pyro_t
				{
					const uint32_t& count;
				} fc_to_pyro;
			} fc1;
			const uint32_t& rejected;
		} rx;
		struct cycle_t
		{
			const int64_t& control_time;
			const uint32_t& skipped_cycles;
			const int64_t& max_cycle_time;
		} cycle;
	};

	// … Outputs, for a node that receives it
};
```

## pyro1's spec: `pyro1/Specs.h`

The divider is the message's 100 ms over the node's 20 ms:

```cpp
inline constexpr Control::node_name_t NODE_NAME = { 'p', 'y', 'r', 'o', '1', 0, 0 };

inline constexpr std::array<size_t, 2> SENDS = { { ::demo::Service::telem_general, ::demo::Service::share_pyro_to_fc } };

struct pyro_telemetry : ::demo::Message::pyro_telemetry
{
	static constexpr const char* NAME = "pyro1.pyro_telemetry";
	static constexpr uint64_t DIVIDER = 5;
	static constexpr uint64_t SLOT = 0;
	static constexpr size_t SERVICE = ::demo::Service::telem_general;
	static constexpr Control::frame_spec_t SPEC = { ::demo::pyro1::NODE_NAME, HASH, SCHEMA, FRAGMENTS, SIZE };
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` binds each device to pyro1's field of the same name:

```cpp
pyro_telemetry_in{ { in.seq.current_state, { in.seq.igniter.arm, in.seq.igniter.fire } }, { state.igniter.continuity, state.igniter.fired }, { { state.board.in.bus, state.board.in.continuity } }, { { in.fc1.flight.current_state } }, { { in.rx.commands.valid, in.rx.commands.invalid }, { { in.rx.fc1.fc_to_pyro.count } }, in.rx.rejected }, { in.cycle.control_time, in.cycle.skipped_cycles, in.cycle.max_cycle_time } },
```

## Packing and sending: `pyro1/Messages.h`

The payload starts after the 52-byte header:

```cpp
static_assert(Control::WIRE_SIZE<bool> == 1, "ctrlgen and Control::Put disagree on bool");
static_assert(Control::WIRE_SIZE<float> == 4, "ctrlgen and Control::Put disagree on float");
static_assert(Control::WIRE_SIZE<::demo::fc::flight_State> == 4, "ctrlgen and Control::Put disagree on ::demo::fc::flight_State");
static_assert(Control::WIRE_SIZE<int64_t> == 8, "ctrlgen and Control::Put disagree on int64_t");
static_assert(Control::WIRE_SIZE<::demo::pyro::seq_State> == 4, "ctrlgen and Control::Put disagree on ::demo::pyro::seq_State");
static_assert(Control::WIRE_SIZE<uint32_t> == 4, "ctrlgen and Control::Put disagree on uint32_t");

inline void Packpyro_telemetry(uint8_t (&frame)[pyro_telemetry::SIZE], const ::demo::Message::pyro_telemetry::Inputs& in, const Control::nano_t now, const uint64_t sequence)
{
	Control::WriteHeader(frame, pyro_telemetry::SPEC, now, sequence);
	Control::Put(&frame[52], in.seq.current_state);
	Control::Put(&frame[56], in.seq.igniter.arm);
	Control::Put(&frame[57], in.seq.igniter.fire);
	Control::Put(&frame[58], in.igniter.continuity);
	Control::Put(&frame[59], in.igniter.fired);
	Control::Put(&frame[60], in.board.in.bus);
	Control::Put(&frame[64], in.board.in.continuity);
	Control::Put(&frame[68], in.fc1.flight.current_state);
	Control::Put(&frame[72], in.rx.commands.valid);
	Control::Put(&frame[76], in.rx.commands.invalid);
	Control::Put(&frame[80], in.rx.fc1.fc_to_pyro.count);
	Control::Put(&frame[84], in.rx.rejected);
	Control::Put(&frame[88], in.cycle.control_time);
	Control::Put(&frame[96], in.cycle.skipped_cycles);
	Control::Put(&frame[100], in.cycle.max_cycle_time);
}

template <Control::Transport T_transport>
void Sendpyro_telemetry(T_transport& transport, const uint64_t cycle, const Control::nano_t now, const Views& views)
{
	if (cycle % pyro_telemetry::DIVIDER == pyro_telemetry::SLOT)
	{
		uint8_t frame[pyro_telemetry::SIZE];
		Packpyro_telemetry(frame, views.pyro_telemetry_in, now, cycle / pyro_telemetry::DIVIDER);
		transport.Send(pyro_telemetry::SERVICE, frame, sizeof(frame));
	}
}
```

## Sending: `pyro1/Node.h`

The send is a step of pyro1's dispatch, where its file lists it:

```cpp
template <Control::Transport T_transport, typename T_links>
static void Run(T_transport& transport, [[maybe_unused]] T_links& links, ::demo::pyro1::Inbox& inbox, const ::demo::pyro1::Views& views, ::demo::pyro1::Memory& memory, const uint64_t count, const Control::nano_t now)
{
	Control::cycle_t cycle = { now, PERIOD };
	::demo::pyro1::Takefc1_fc_to_pyro(inbox, views, now);
	::demo::pyro1::seq::Run(views.seq_in, views.seq_out, now);
	::demo::pyro1::RunBoardRead(views, memory, cycle);
	::demo::pyro1::RunLatch(views, memory, cycle);
	::demo::pyro1::RunBoardWrite(views, memory, cycle);
	::demo::pyro1::Sendpyro_to_fc(transport, count, now, views);
	::demo::pyro1::Sendpyro_telemetry(transport, count, now, views);
	Control::SendConsole<::demo::pyro1::Console>(transport, now);
}
```
