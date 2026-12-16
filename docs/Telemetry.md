# Telemetry

## Overview

Telemetry is a frame a node sends on a period for whoever is listening: a ground station, a logger. Unlike a share, it has no receiver in the model. Every frame carries a piece of its own schema, so a listener can name and type every byte knowing only the port.

## Details

### The telemetry file

The file is `<name>_telem.yaml`, in `nodes/<node>/telem/`, or in `telem/` when several nodes send it.

| Key | Meaning |
|---|---|
| `name` | the telemetry's name |
| `imports` | the types and enums its devices use, and the services file |
| `period` | how often it goes, in nanoseconds |
| `phase` | the offset within the period at which it goes; zero when left out |
| `service` | the service it goes on |
| `gates` | bool fields of the node; it goes only while all are true |
| `pack_bools` | `true` packs its bools eight to a byte; each takes a byte when left out |
| `devices` | the node's fields it carries, each by name and type |

A device's type must be the field's. A `devices` entry `- include: <name>` pulls in a device list, `<name>_devices.yaml`, which several telemetries can share.

A node sends it by listing `- telemetry: <name>` in its dispatch, after the blocks that write its fields. A task sends no telemetry.

### The frame

All integers are little-endian.

| Offset | Bytes | Content |
|---|---|---|
| 0 | 1 | the frame's type |
| 1 | 7 | the sending node's name |
| 8 | 8 | the sender's cycle time |
| 16 | 2 | which fragment of the schema this frame carries |
| 18 | 2 | how many fragments the schema has |
| 20 | 16 | the MD5 of the schema text |
| 36 | 16 | one fragment of the compressed schema |
| 52 | | the payload: every device in order, bools last, a byte each |

The schema text lists the enums and types the devices use, then each device as `type:name`. It is compressed and cut into 16-byte fragments, and each frame carries the next one. After as many frames as there are fragments, a listener has the whole schema and can check it against the MD5.

A share's frame is the same; only a command's differs.

### Bools

A frame carries its bools after every other device, so a file lists them last. Each takes a byte, and the schema names it `bool:name`. A file that sets `pack_bools: true` has its bools packed eight to a byte instead, the first in the low bit, and the schema names each `b:name`. Packing makes a frame smaller and a little slower to pack and unpack, so it suits a link with little to spare. Each telemetry and share chooses for itself, and a listener reads either from the schema.

### Each cycle

The send block does three things:

1. Returns unless the frame is due: `CycleTime % period == phase`.
2. Returns unless every gate is true.
3. Writes the header and each device at its fixed offset, and sends the frame.

### Splitting

A telemetry too big for one frame is split by the generator. The limit is the service's `max`, or 1400 bytes when it has none. The devices are divided, in order, into sections named `<name>_1`, `<name>_2` and so on. Each section is a frame of its own with its own schema and hash, and the one send block sends them all on the same cycle.

### Overridden fields

A telemetry that carries an overridable field `X` must also carry `X_ctrl`, `X_operator` and `X_override`. See [Commanding](Commanding.md).

### Link budget

A service with a `limit:` gets a budget: the sum, over every frame sent on it, of frame bytes × 8 ÷ period. `limit: show` only reports it. A number is the most bits per second the service may carry, and the build fails past it. The report is `build/gen/<ns>/budget.txt`.

## Implementation

Part of a Merlin's telemetry:

```yaml
# src_falcon/nodes/merlin/telem/merlin_telemetry_telem.yaml
name: merlin_telemetry
imports:
  - services_svc
  - falcon_const
  - merlin_node
period: TelemetryPeriod
service: telem_general
devices:
  - { name: engine.current_state, type: merlin.engine_State }
  - { name: chamber.pressure, type: f32 }
  - { name: chamber.pressure_ctrl, type: f32 }
  - { name: chamber.pressure_operator, type: f32 }
  # ...
```

The file renders to one header, `build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h`, the same whichever Merlin sends it, and what `ctrlgen` prints when given the file alone. It holds the frame:

```cpp
struct merlin_telemetry
{
	static constexpr const char* NAME = "merlin_telemetry";
	static constexpr const char* SCHEMA_TEXT = "e:[Off|Startup|Running|Shutdown|Fault]:merlin.engine_State;merlin.engine_State:engine.current_state;f32:chamber.pressure;...";
	static constexpr uint8_t SCHEMA[] = { /* the schema text, compressed */ };
	static constexpr Control::hash_t HASH = { /* the MD5 of the schema text */ };
	static constexpr uint16_t FRAGMENTS = 18;
	static constexpr size_t SIZE = 165;
	static constexpr Control::nano_t PERIOD = 100000000;
	static constexpr Control::nano_t PHASE = 0;
};
```

And it holds the send block. The service is the one the file names; the sender's name, which only a node knows, is the block's param:

```cpp
struct merlin_telemetry
{
	// ...
	struct Params
	{
		Control::node_name_t Sender;
	};

	template <Params param>
	static bool Init(const Inputs&, const Outputs&)
	{
		RET_IF_NOT(udp<param>.Init(::falcon::Service::telem_general), false);
		return true;
	}

	template <Params param>
	static void Run(const Inputs& in, const Outputs&)
	{
		if (in.CycleTime % ::falcon::merlin::Message::merlin_telemetry::PERIOD != ::falcon::merlin::Message::merlin_telemetry::PHASE)
			return;

		static constexpr Control::frame_spec_t SPEC = { param.Sender, ::falcon::merlin::Message::merlin_telemetry::HASH, ::falcon::merlin::Message::merlin_telemetry::SCHEMA, ::falcon::merlin::Message::merlin_telemetry::FRAGMENTS, ::falcon::merlin::Message::merlin_telemetry::SIZE };
		uint8_t frame[::falcon::merlin::Message::merlin_telemetry::SIZE];
		Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / ::falcon::merlin::Message::merlin_telemetry::PERIOD);
		Control::Put(&frame[52], in.engine.current_state);
		Control::Put(&frame[56], in.chamber.pressure);
		Control::Put(&frame[60], in.chamber.pressure_ctrl);
		// ...
		udp<param>.Write(frame, sizeof(frame));
	}
	// ...
};
```

Each Merlin runs it under its own name, `build/gen/falcon/m1/m1.cpp`:

```cpp
::falcon::merlin::Telemetry::merlin_telemetry::Run<::falcon::merlin::Telemetry::merlin_telemetry::Params{ ::falcon::m1::NODE_NAME }>(views.Tx_merlin_telemetry_in, views.Tx_merlin_telemetry_out);
```

`tools/decode.py` reads it back from the frames alone. Every Merlin sends the same telemetry on one service, so the listener names the node:

```
$ build/exe/falcon/m1 &
$ python3 tools/decode.py --port 27201 --node m1
listening on 239.255.47.2:27201 via 127.0.0.1
from 127.0.0.1:60606, node m1, 165 bytes, schema in 18 fragments
md5        e313b1d762d538fd2babca8450a05b28 (matches)

=== schema ===
  e:[Off|Startup|Running|Shutdown|Fault]:merlin.engine_State
  merlin.engine_State:engine.current_state
  f32:chamber.pressure
  ...
```

Part of the demo's link budget, `build/gen/falcon/budget.txt`:

```
telem_general: 301280 bit/s
	pad1.pad_telemetry: 147 bytes every 100000000 ns, 11760 bit/s
	s1_fc.boost_fc_telemetry: 292 bytes every 100000000 ns, 23360 bit/s
	s1_gnc.boost_gnc_telemetry: 289 bytes every 100000000 ns, 23120 bit/s
	m1.merlin_telemetry: 165 bytes every 100000000 ns, 13200 bit/s
	...
telem_sim: 26720 bit/s
	sim1.sim_telemetry: 334 bytes every 100000000 ns, 26720 bit/s
```

`tools/fly.py` listens to both services, collects every node's schema the same way, and reports the flight from the fields it decodes.
