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
| `sample_period` | the time between the samples a frame carries, in nanoseconds; a frame carries one when left out, see [Samples](#samples) |
| `phase` | the offset within the period at which it goes; zero when left out |
| `service` | the service it goes on |
| `gates` | bool fields of the node; it goes only while all are true |
| `pack_bools` | `true` packs its bools eight to a byte; each takes a byte when left out |
| `devices` | the node's fields it carries, each by name and type |

A device's type must be the field's. A `devices` entry `- include: <name>` pulls in a device list, `<name>_devices.yaml`, which several telemetries can share.

A node sends it by listing its name under `telemetry`. Telemetry goes last in the cycle, after the dispatch and the shares, so a frame carries what this cycle wrote. A task sends no telemetry.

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

A share's frame is the same. A telemetry with a `sample_period` has the first 20 bytes and the schema's fields where they are here, see [Samples](#samples); a command has the first 20 bytes and its own fields after them, see [Commanding](Commanding.md), and so has a file stream, see [Console](Console.md).

### Bools

A frame carries its bools after every other device, so a file lists them last. Each takes a byte, and the schema names it `bool:name`. A file that sets `pack_bools: true` has its bools packed eight to a byte instead, the first in the low bit, and the schema names each `b:name`. Packing makes a frame smaller and a little slower to pack and unpack, so it suits a link with little to spare. Each telemetry and share chooses for itself, and a listener reads either from the schema.

### Each cycle

The send block does three things:

1. Returns unless the frame is due: `CycleTime % period == phase`.
2. Returns unless every gate is true.
3. Writes the header and each device at its fixed offset, and sends the frame.

### Splitting

A telemetry too big for one frame is split by the generator. The limit is the service's `max`, or 1400 bytes when it has none. The payload is divided in order, a device whole in one frame and packed bools by the byte, and the one send block sends each part in a frame of its own on the same cycle. The frames are an atomic set: they share the schema, the hash, the cycle time and the sequence number, and each says its place in the set and how many frames the set has. A listener joins their payloads in that order and reads the result as it would one frame's. A set has at most 255 frames.

### Samples

A telemetry with a `sample_period` carries several samples of its devices in a frame: a node that runs at 100 Hz samples every cycle and sends ten samples at 10 Hz. `period` stays how often a frame goes, and `sample_period` is the time from one sample to the next. It divides the period, is a whole number of the node's cycles, and is at most 4294967295. Only a telemetry takes one, not a share.

The frame is a type of its own, with a header the size of the other, `Control::multi_header_t` in `inc/runtime/Multi.h`:

| Offset | Bytes | Content |
|---|---|---|
| 0 | 4 | the magic, `NMP1` |
| 4 | 2 | the frame's type, 3 for samples of devices |
| 6 | 2 | the sending node's id |
| 8 | 8 | the cycle time of the first sample |
| 16 | 4 | the vehicle's serial |
| 20 | 2 | the sequence number |
| 22 | 2 | how many samples the frame carries |
| 24 | 4 | the time from one sample to the next, in nanoseconds |
| 28 | 2 | which fragment of the schema this frame carries |
| 30 | 2 | how many fragments the schema has |
| 32 | 16 | the MD5 of the schema text |
| 48 | 16 | one fragment of the compressed schema |
| 64 | | the payload: an array for each device, in the schema's order |

The schema describes one sample, exactly as it would for a frame of devices, so the same devices have the same hash either way. Sample *k* was taken at the timestamp plus *k* sample periods. A device's values sit together, oldest first: in a frame of *n* samples, a device at offset *o* of one sample has its values from 64 + *n* × *o*. Packed bools are a device for each byte. The sequence number counts the telemetry's frames.

Each cycle the send block:

1. Returns unless a sample is due: `CycleTime % sample_period == phase % sample_period`.
2. Sends what it holds and returns, unless every gate is true.
3. Packs one sample and keeps it.
4. Sends what it holds when the frame is full, and when the period ends: `CycleTime % period == phase`.

A frame's samples are always one sample period apart, so its header is true of each. When the node skips a cycle, or a gate turns true partway through a period, the frame is a short one: fewer samples, stamped with its own first sample's time. Nothing is sent late to make up for it.

Each frame stands alone, and there is no atomic set. When a period's samples are more than one frame holds, by the service's `max` or 1400 bytes, a frame carries as many as fit and the period takes several frames, so losing one loses only its samples. One sample must fit in a frame.

### Overridden fields

A telemetry that carries an overridable field `X` must also carry `X_ctrl`, `X_operator` and `X_override`. See [Commanding](Commanding.md).

### Link budget

A service with a `limit:` gets a budget: the sum, over every frame sent on it, of frame bytes × 8 ÷ period. `limit: show` only reports it. A number is the most bits per second the service may carry, and the build fails past it. The report is `build/gen/<ns>/budget.txt`. A telemetry with a `sample_period` counts as a period's samples and the header of each frame they take. A console on the service counts as its fullest frame every cycle, see [Console](Console.md).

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

The file renders to one header, `build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h`, the same whichever Merlin sends it, and what `ctrlgen` prints when given the file alone. It holds the frame: its constants, the service the file names among them, the fields the sender reads, and how they are packed, each at its offset from the end of the frame's header:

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
	static constexpr Net::endpoint_t SERVICE = ::falcon::Service::telem_general;

	struct Sent
	{
		const int64_t& CycleTime;
		// ... a reference to each field the sender reads
	};

	[[gnu::always_inline]] static void Pack(uint8_t* const payload, const Sent& in)
	{
		Control::Put(&payload[0], in.engine.current_state);
		Control::Put(&payload[4], in.chamber.pressure);
		Control::Put(&payload[8], in.chamber.pressure_ctrl);
		// ...
	}
};
```

A telemetry with `gates` also holds a `Gate`, which says whether all of them are true. One that is split holds each part's length in `PARTS`, and a `Pack` for each part in place of the one.

The send block is the runtime's, `Control::Telemetry` in `inc/runtime/Telemetry.h`: written once for every telemetry, and compiled for this one's frame by the last lines of the header. The sender's id, which only a node knows, is the block's param:

```cpp
// build/gen/falcon/nodes/merlin/telem/merlin_telemetry_telem.h
namespace falcon::merlin::Telemetry
{
	using merlin_telemetry = Control::Telemetry<::falcon::merlin::Message::merlin_telemetry>;
}

// inc/runtime/Telemetry.h
template <typename M>
struct Telemetry
{
	// ...
	struct Params
	{
		node_id_t Sender;
		Net::endpoint_t Service = M::SERVICE;
	};

	template <Params param>
	static bool Init(const Inputs&, const Outputs&)
	{
		static constexpr Net::endpoint_t ENDPOINT = param.Service;
		RET_IF_NOT(udp<param>.Init(ENDPOINT), false);
		return true;
	}

	template <Params param>
	static void Run(const Inputs& in, const Outputs&)
	{
		if (in.CycleTime % M::PERIOD != M::PHASE)
			return;
		if (!Open<M>(in))
			return;

		if constexpr (requires { M::PARTS; })
		{
			Parts<param>(in, std::make_index_sequence<std::size(M::PARTS)>());
		}
		else
		{
			frame_t<M::SIZE> frame;
			WriteHeader(frame.bytes, SPEC<param>, in.CycleTime, in.CycleTime / M::PERIOD);
			M::Pack(&frame.bytes[HEADER_SIZE], in);
			udp<param>.Write(frame.bytes, sizeof(frame.bytes));
		}
	}
	// ...
};
```

`M` is the frame, so everything the block asks of it is known when it is compiled: `M::Pack` is the lines above, placed in this `Run` as if they were written in it, and a telemetry with no gates and one part has no trace of either. A share's sender is this block too, told its service by its node, see [Share](Share.md).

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
telem_sim: 59040 bit/s
	sim1.sim_telemetry: 738 bytes every 100000000 ns, 59040 bit/s
```

`tools/fly.py` listens to both services, collects every node's schema the same way, and reports the flight from the fields it decodes.

The small rocket's flight computer runs at 100 Hz and logs every cycle from ignition on, ten samples to a frame:

```yaml
# src_demo/nodes/fc/telem/fc_log_telem.yaml
name: fc_log
imports:
  - services_svc
  - units_type
  - fc_node
period: 100_000_000 # 10Hz
sample_period: 10_000_000 # 100Hz
phase: 10_000_000
service: telem_log
gates:
  - flight.log.record
devices:
  - { name: flight.current_state, type: fc.flight_State }
  - { name: fc_gnc1.nav.altitude, type: meters }
  # ...
```

Its frame has three more constants. `SIZE` is still one sample's frame, `SAMPLES` is how many a full frame carries, and `WIDTHS` is each device's bytes in one sample. Its `Gate` is its one gate, and its `Pack` packs a sample as the other packs a payload:

```cpp
static constexpr size_t SIZE = 141;
static constexpr Control::nano_t PERIOD = 100000000;
static constexpr Control::nano_t PHASE = 10000000;
static constexpr uint32_t SAMPLE_PERIOD = 10000000;
static constexpr size_t SAMPLES = 10;
static constexpr uint16_t WIDTHS[] = { 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 12, 8, 4, 4, 4, 1 };
static constexpr Net::endpoint_t SERVICE = ::demo::Service::telem_log;

[[gnu::always_inline]] static bool Gate(const Sent& in)
{
	return in.flight.log.record;
}

[[gnu::always_inline]] static void Pack(uint8_t* const payload, const Sent& in)
{
	Control::Put(&payload[0], in.flight.current_state);
	Control::Put(&payload[4], in.fc_gnc1.nav.altitude);
	// ...
}
```

Its send block is the runtime's `Control::Sampled` in `inc/runtime/Multi.h`, where `Control::Samples` keeps the samples and writes each frame, a device's values together:

```cpp
// build/gen/demo/nodes/fc/telem/fc_log_telem.h
using fc_log = Control::Sampled<::demo::fc::Message::fc_log>;

// inc/runtime/Multi.h
template <Params param>
static void Run(const Inputs& in, const Outputs&)
{
	if (in.CycleTime % M::SAMPLE_PERIOD != M::PHASE % M::SAMPLE_PERIOD)
		return;

	static constexpr multi_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SAMPLE_PERIOD, M::WIDTHS };
	if (!Open<M>(in))
	{
		samples<param>.Send(SPEC, udp<param>);
		return;
	}

	uint8_t sample[M::SIZE - HEADER_SIZE];
	M::Pack(sample, in);
	samples<param>.Take(sample, in.CycleTime, SPEC, udp<param>);
	if (in.CycleTime % M::PERIOD == M::PHASE)
		samples<param>.Send(SPEC, udp<param>);
}
```

`tools/decode.py` prints each device's values across the frame's samples, and `tools/fly.py` takes the newest:

```
$ python3 tools/decode.py --group 239.255.47.5 --port 47204 --node fc1
...
=== frame from 127.0.0.1:47369, 10 samples ===
  834 bytes = 64 header + 10 samples of 77 bytes (17 devices)
  node 0 (fc1), sequence 19, first sample stamped 3865816420000000 ns, one every 10000000 ns

  OFFSET DEVICE           TYPE         VALUES
  0      flight.current_state fc.flight_State Boost (5), Boost (5), Boost (5), Boost (5), Boost (5), Boost (5), Boost (5), Boost (5), Boost (5), Boost (5)
  40     fc_gnc1.nav.altitude meters       48.329952239990234, 48.86995315551758, 49.4129524230957, 49.95895004272461, ...
  80     fc_gnc1.nav.velocity f32          53.69987487792969, 54.000091552734375, 54.2999267578125, 54.599761962890625, ...
  ...
```

The budget counts the ten samples and the one header, `build/gen/demo/budget.txt`:

```
telem_log: 66720 bit/s
	fc1.fc_log: 10 samples, 834 bytes every 100000000 ns, 66720 bit/s
```
