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

All integers are little-endian, and each field sits on a multiple of its own size. The header is therefore a C struct, `Control::devices_header_t` in `inc/runtime/Frame.h`, and a receiver reads a frame's first 64 bytes as one in place.

| Offset | Bytes | Content |
|---|---|---|
| 0 | 4 | the magic, `NMP1` |
| 4 | 2 | the frame's type, 1 for devices |
| 6 | 2 | the sending node's id |
| 8 | 8 | the sender's cycle time |
| 16 | 4 | the vehicle's serial |
| 20 | 2 | the sequence number |
| 22 | 1 | the frame's place in its atomic set |
| 23 | 1 | how many frames the set has, 1 for a telemetry that fits one frame |
| 24 | 4 | reserved, zero |
| 28 | 2 | which fragment of the schema this frame carries |
| 30 | 2 | how many fragments the schema has |
| 32 | 16 | the MD5 of the schema text |
| 48 | 16 | one fragment of the compressed schema |
| 64 | | the payload: every device in order, bools last, a byte each |

The first 20 bytes are the same in every frame, a command's and a file stream's too. The node's id is its place in the vehicle's `node_id` enum, see [Vehicle](Vehicle.md). The serial is one constant of the runtime for now, `Control::SERIAL`. The sequence number is the cycle time over the period, so it goes up by one each time the telemetry is sent.

The schema text lists the enums and types the devices use, then each device as `type:name`. It is compressed and cut into 16-byte fragments, and each frame carries the next one. After as many frames as there are fragments, a listener has the whole schema and can check it against the MD5.

A share's frame is the same; a command has the first 20 bytes and its own fields after them, see [Commanding](Commanding.md), and so has a file stream, see [Console](Console.md).

### Bools

A frame carries its bools after every other device, so a file lists them last. Each takes a byte, and the schema names it `bool:name`. A file that sets `pack_bools: true` has its bools packed eight to a byte instead, the first in the low bit, and the schema names each `b:name`. Packing makes a frame smaller and a little slower to pack and unpack, so it suits a link with little to spare. Each telemetry and share chooses for itself, and a listener reads either from the schema.

### Each cycle

The send block does three things:

1. Returns unless the frame is due: `CycleTime % period == phase`.
2. Returns unless every gate is true.
3. Writes the header and each device at its fixed offset, and sends the frame.

### Splitting

A telemetry too big for one frame is split by the generator. The limit is the service's `max`, or 1400 bytes when it has none. The payload is divided in order, a device whole in one frame and packed bools by the byte, and the one send block sends each part in a frame of its own on the same cycle. The frames are an atomic set: they share the schema, the hash, the cycle time and the sequence number, and each says its place in the set and how many frames the set has. A listener joins their payloads in that order and reads the result as it would one frame's. A set has at most 255 frames.

### Overridden fields

A telemetry that carries an overridable field `X` must also carry `X_ctrl`, `X_operator` and `X_override`. See [Commanding](Commanding.md).

### Link budget

A service with a `limit:` gets a budget: the sum, over every frame sent on it, of frame bytes × 8 ÷ period. `limit: show` only reports it. A number is the most bits per second the service may carry, and the build fails past it. The report is `build/gen/<ns>/budget.txt`. A console on the service counts as its fullest frame every cycle, see [Console](Console.md).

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
	static constexpr size_t SIZE = 177;
	static constexpr Control::nano_t PERIOD = 100000000;
	static constexpr Control::nano_t PHASE = 0;
};
```

And it holds the send block. The service is the one the file names; the sender's id, which only a node knows, is the block's param:

```cpp
struct merlin_telemetry
{
	// ...
	struct Params
	{
		Control::node_id_t Sender;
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
		alignas(Control::devices_header_t) uint8_t frame[::falcon::merlin::Message::merlin_telemetry::SIZE];
		Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / ::falcon::merlin::Message::merlin_telemetry::PERIOD);
		Control::Put(&frame[64], in.engine.current_state);
		Control::Put(&frame[68], in.chamber.pressure);
		Control::Put(&frame[72], in.chamber.pressure_ctrl);
		// ...
		udp<param>.Write(frame, sizeof(frame));
	}
	// ...
};
```

Each Merlin runs it under its own id, `build/gen/falcon/m1/m1.cpp`:

```cpp
::falcon::merlin::Telemetry::merlin_telemetry::Run<::falcon::merlin::Telemetry::merlin_telemetry::Params{ ::falcon::m1::NODE_ID }>(views.Tx_merlin_telemetry_in, views.Tx_merlin_telemetry_out);
```

`tools/decode.py` reads it back from the frames alone. Every Merlin sends the same telemetry on one service, so the listener names the node: by its id, or by its name where the generator's `node_ids.txt` is at hand, which `-n` finds by the namespace:

```
$ build/exe/falcon/m1 &
$ python3 tools/decode.py -n falcon --port 27201 --node m1
listening on 239.255.47.2:27201 via 127.0.0.1
from 127.0.0.1:40818, node 3 (m1), serial 1, schema in 18 fragments
md5        e313b1d762d538fd2babca8450a05b28 (matches)

=== schema ===
  e:[Off|Startup|Running|Shutdown|Fault]:merlin.engine_State
  merlin.engine_State:engine.current_state
  f32:chamber.pressure
  ...
```

Part of the demo's link budget, `build/gen/falcon/budget.txt`:

```
telem_general: 321440 bit/s
	pad1.pad_telemetry: 159 bytes every 100000000 ns, 12720 bit/s
	s1_fc.boost_fc_telemetry: 304 bytes every 100000000 ns, 24320 bit/s
	s1_gnc.boost_gnc_telemetry: 301 bytes every 100000000 ns, 24080 bit/s
	m1.merlin_telemetry: 177 bytes every 100000000 ns, 14160 bit/s
	...
telem_sim: 27680 bit/s
	sim1.sim_telemetry: 346 bytes every 100000000 ns, 27680 bit/s
```

`tools/fly.py` listens to both services, collects every node's schema the same way, and reports the flight from the fields it decodes.
