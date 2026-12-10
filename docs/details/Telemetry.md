# A telemetry sender

This page shows pyro1 sending `PyroTelemetry`, from its YAML to the C++ ctrlgen writes for it. The C++ comes from `build/gen/demo` after `./build.sh`, with its dox comments left out. [Frames.md](../Frames.md) has the frame's layout.

## The model

```yaml
# src_demo/nodes/pyro/telem/PyroTelemetry_telem.yaml
name: PyroTelemetry
imports:
  - services_svc
  - Rocket_const
  - fc_node
  - pyro_node
period: TelemetryPeriod
service: telem_general
devices:
  - { name: Seq.CurrentState, type: pyro.Seq_State }
  - { name: Seq.Igniter.Arm, type: bool }
  - { name: Seq.Igniter.Fire, type: bool }
  - { name: Igniter.Continuity, type: bool }
  - { name: Igniter.Fired, type: bool }
  - { name: Board.In.Bus, type: f32 }
  - { name: Board.In.Continuity, type: f32 }
  - { name: fc1.Flight.CurrentState, type: fc.Flight_State }
  - { name: Rx.Commands.Valid, type: u32 }
  - { name: Rx.Commands.Invalid, type: u32 }
  - { name: Rx.fc1.Fc_to_Pyro.Count, type: u32 }
  - { name: Rx.Rejected, type: u32 }
  - { name: Cycle.ControlTime, type: i64 }
  - { name: Cycle.SkippedCycles, type: u32 }
  - { name: Cycle.MaxCycleTime, type: i64 }
```

```yaml
# src_demo/imports/Rocket_const.yaml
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
period: 20_000_000
telemetry:
  - PyroTelemetry
```

## The message: `message/PyroTelemetry.h`

This header is the same whichever node sends the message:

```cpp
struct PyroTelemetry
{
	static constexpr const char* NAME = "PyroTelemetry";
	static constexpr const char* SCHEMA_TEXT = "e:[Safe|Armed|Firing|Spent]:pyro.Seq_State;e:[Init|Pad|Ready|Armed|Ignition|Boost|Coast|Descent|Landed|Abort]:fc.Flight_State;pyro.Seq_State:Seq.CurrentState;bool:Seq.Igniter.Arm;bool:Seq.Igniter.Fire;bool:Igniter.Continuity;bool:Igniter.Fired;f32:Board.In.Bus;f32:Board.In.Continuity;fc.Flight_State:fc1.Flight.CurrentState;u32:Rx.Commands.Valid;u32:Rx.Commands.Invalid;u32:Rx.fc1.Fc_to_Pyro.Count;u32:Rx.Rejected;i64:Cycle.ControlTime;u32:Cycle.SkippedCycles;i64:Cycle.MaxCycleTime";
	static constexpr uint8_t SCHEMA[] = {
		// … the schema text, DEFLATE'd
	};
	static constexpr Control::hash_t HASH = { 0x85, 0x87, 0x8c, 0xb0, 0x6f, 0x01, 0xa3, 0xd1, 0x6a, 0x73, 0xd3, 0x4d, 0x52, 0x6f, 0x5a, 0x48 };
	static constexpr uint16_t FRAGMENTS = 16;
	static constexpr size_t SIZE = 108;
	static constexpr Control::nano_t PERIOD = 100000000;
	static constexpr Control::nano_t PHASE = 0;

	// … Payload, for whatever reads the frame

	struct Inputs
	{
		struct Seq_t
		{
			const ::Demo::Pyro::Seq_State& CurrentState;
			struct Igniter_t
			{
				const bool& Arm;
				const bool& Fire;
			} Igniter;
		} Seq;
		struct Igniter_t
		{
			const bool& Continuity;
			const bool& Fired;
		} Igniter;
		struct Board_t
		{
			struct In_t
			{
				const float& Bus;
				const float& Continuity;
			} In;
		} Board;
		struct fc1_t
		{
			struct Flight_t
			{
				const ::Demo::Fc::Flight_State& CurrentState;
			} Flight;
		} fc1;
		struct Rx_t
		{
			struct Commands_t
			{
				const uint32_t& Valid;
				const uint32_t& Invalid;
			} Commands;
			struct fc1_t
			{
				struct Fc_to_Pyro_t
				{
					const uint32_t& Count;
				} Fc_to_Pyro;
			} fc1;
			const uint32_t& Rejected;
		} Rx;
		struct Cycle_t
		{
			const int64_t& ControlTime;
			const uint32_t& SkippedCycles;
			const int64_t& MaxCycleTime;
		} Cycle;
	};

	// … Outputs, for a node that receives it
};
```

## pyro1's spec: `pyro1/Specs.h`

The divider is the message's 100 ms over the node's 20 ms:

```cpp
inline constexpr Control::node_name_t NODE_NAME = { 'p', 'y', 'r', 'o', '1', 0, 0 };

inline constexpr std::array<size_t, 2> SENDS = { { ::Demo::Service::telem_general, ::Demo::Service::share_pyro1_to_fc } };

struct PyroTelemetry : ::Demo::Message::PyroTelemetry
{
	static constexpr const char* NAME = "pyro1.PyroTelemetry";
	static constexpr uint64_t DIVIDER = 5;
	static constexpr uint64_t SLOT = 0;
	static constexpr size_t SERVICE = ::Demo::Service::telem_general;
	static constexpr Control::frame_spec_t SPEC = { ::Demo::Pyro1::NODE_NAME, HASH, SCHEMA, FRAGMENTS, SIZE };
};
```

## Binding: `pyro1/Calcs.h`

The node's `Views` binds each device to pyro1's field of the same name:

```cpp
PyroTelemetry_in{ { in.Seq.CurrentState, { in.Seq.Igniter.Arm, in.Seq.Igniter.Fire } }, { state.Igniter.Continuity, state.Igniter.Fired }, { { state.Board.In.Bus, state.Board.In.Continuity } }, { { in.fc1.Flight.CurrentState } }, { { in.Rx.Commands.Valid, in.Rx.Commands.Invalid }, { { in.Rx.fc1.Fc_to_Pyro.Count } }, in.Rx.Rejected }, { in.Cycle.ControlTime, in.Cycle.SkippedCycles, in.Cycle.MaxCycleTime } },
```

## Packing and sending: `pyro1/Messages.h`

The payload starts after the 52-byte header:

```cpp
static_assert(Control::WIRE_SIZE<bool> == 1, "ctrlgen and Control::Put disagree on bool");
static_assert(Control::WIRE_SIZE<float> == 4, "ctrlgen and Control::Put disagree on float");
static_assert(Control::WIRE_SIZE<::Demo::Fc::Flight_State> == 4, "ctrlgen and Control::Put disagree on ::Demo::Fc::Flight_State");
static_assert(Control::WIRE_SIZE<int64_t> == 8, "ctrlgen and Control::Put disagree on int64_t");
static_assert(Control::WIRE_SIZE<::Demo::Pyro::Seq_State> == 4, "ctrlgen and Control::Put disagree on ::Demo::Pyro::Seq_State");
static_assert(Control::WIRE_SIZE<uint32_t> == 4, "ctrlgen and Control::Put disagree on uint32_t");

inline void PackPyroTelemetry(uint8_t (&frame)[PyroTelemetry::SIZE], const ::Demo::Message::PyroTelemetry::Inputs& in, const Control::nano_t now, const uint64_t sequence)
{
	Control::WriteHeader(frame, PyroTelemetry::SPEC, now, sequence);
	Control::Put(&frame[52], in.Seq.CurrentState);
	Control::Put(&frame[56], in.Seq.Igniter.Arm);
	Control::Put(&frame[57], in.Seq.Igniter.Fire);
	Control::Put(&frame[58], in.Igniter.Continuity);
	Control::Put(&frame[59], in.Igniter.Fired);
	Control::Put(&frame[60], in.Board.In.Bus);
	Control::Put(&frame[64], in.Board.In.Continuity);
	Control::Put(&frame[68], in.fc1.Flight.CurrentState);
	Control::Put(&frame[72], in.Rx.Commands.Valid);
	Control::Put(&frame[76], in.Rx.Commands.Invalid);
	Control::Put(&frame[80], in.Rx.fc1.Fc_to_Pyro.Count);
	Control::Put(&frame[84], in.Rx.Rejected);
	Control::Put(&frame[88], in.Cycle.ControlTime);
	Control::Put(&frame[96], in.Cycle.SkippedCycles);
	Control::Put(&frame[100], in.Cycle.MaxCycleTime);
}

template <Control::Transport T_transport>
void Send(T_transport& transport, const uint64_t cycle, const Control::nano_t now, const Views& views)
{
	if (cycle % PyroTelemetry::DIVIDER == PyroTelemetry::SLOT)
	{
		uint8_t frame[PyroTelemetry::SIZE];
		PackPyroTelemetry(frame, views.PyroTelemetry_in, now, cycle / PyroTelemetry::DIVIDER);
		transport.Send(PyroTelemetry::SERVICE, frame, sizeof(frame));
	}

	// … Pyro_to_Fc, the same way, every cycle

	Control::SendConsole<Console>(transport, now);
}
```

## Sending: `pyro1/Node.h`

```cpp
template <Control::Transport T_transport>
static void Send(T_transport& transport, const uint64_t cycle, const Control::nano_t now, const ::Demo::Pyro1::Views& views)
{
	::Demo::Pyro1::Send(transport, cycle, now, views);
}
```
