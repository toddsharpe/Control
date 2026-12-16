# Share

## Overview

A share carries a set of fields from one node to another, every period. The sender lists it under `share_tx` and the receiver under `share_rx`. `ctrlgen` works out the frame's layout from the share's file and renders it once for both ends, so the two can never disagree about it.

## Details

### The share file

The file is `<name>_share.yaml`, in `share/` when it crosses nodes or in `nodes/<node>/share/` for a node and its task.

| Key | Meaning |
|---|---|
| `name` | the share's name |
| `imports` | the types and enums its devices use |
| `period` | how often it goes, in nanoseconds |
| `phase` | the offset within the period at which it goes; zero when left out |
| `link` | a second route between the same two nodes, such as a radio |
| `gates` | bool fields of the sender; the share goes only while all are true |
| `pack_bools` | `true` packs its bools eight to a byte; each takes a byte when left out |
| `devices` | the sender's fields it carries, each by name and type |

### The two ends

```yaml
# in the sender's file
share_tx:
  - { node: s1_fc, share: merlin_to_boost }

# in the receiver's file
share_rx:
  - { node: m1, share: merlin_to_boost }
```

`node` is the physical node at the other end. Both ends must list the share, or the build fails and says which entry is missing. A share to two nodes is two `share_tx` entries. A node takes its shares before its dispatch runs and sends its own after it, see [Node](Node.md).

### The service

A share goes on the service named for its two ends: `<sender>_to_<receiver>`, with `_<link>` added when the share names one. That service must be declared. Between a node and its task it must be `shared: true`; between two nodes on one computer it may be.

### What the receiver gets

- **The fields**, named with the sender in front: s1_fc reads m1's `engine.current_state` as `m1.engine.current_state`. Between a node and its task the names are unchanged. A node can pass a field on: s1_fc sends `s1_gnc.guide.throttle` to each engine, which reads it as `s1_fc.s1_gnc.guide.throttle`.
- **A receipt**, four fields under `<sender>.<share>`, such as s1_fc's `pad1.pad_to_boost.rx_count`. Between a node and its task they keep the sender in front.

| Field | Meaning |
|---|---|
| `rx_count` | how many cycles a frame was taken in |
| `rx_time` | the receiver's cycle time when it last took one |
| `rx_stamp` | the sender's cycle time in that frame |
| `rx_connected` | true from taking a frame until a period passes with none |

- **`<sender>.<share>.rx_rejected`**, which counts frames that arrived on the service but were not this share. A share on a `shared: true` service has none.

Two nodes with the same period run on their own clocks, so a receiver sometimes runs twice between two frames and `rx_connected` drops for a cycle. Both vehicles judge a link with the `Fresh` block, which asks for a frame within a set time.

### What each end does each cycle

The sender:

1. Returns unless the frame is due: `CycleTime % period == phase`.
2. Returns unless every gate is true.
3. Writes the 64-byte header, then each device at its fixed offset. Bools go last, a byte each, or eight to a byte in a share that sets `pack_bools`.
4. Sends the frame.

The receiver:

1. Reads up to twice the frames that reach its service in a cycle, two when the share rides alone. Its socket holds as many, so a share that rides a service with others still gets its own frame every cycle.
2. Rejects a frame whose length, sender or schema hash is not this share's.
3. Copies each device into its field and notes the sender's timestamp.
4. Updates the receipt.

A share must fit in one frame, the service's `max` or 1400 bytes.

### Shared memory

A share's file does not name its service, so it does not say which kind it rides. The services it rides say: a share goes by socket or through shared memory, and one that does both in one vehicle is an error, since its header names the sender and receiver of one kind. Rendered alone, a share is told a service with `--service`:

```
tools/scripts/ctrlgen.sh src_falcon/share/boost_fc_to_gnc_share.yaml --service s1_fc_to_s1_gnc -n falcon
```

On a `shared: true` service there is no socket. The runtime holds one triple buffer for the service, and each end opens it by the service's name in `Init`. On Linux that maps a named shared memory object, so the two ends may be two programs. The sender packs the same frame into the buffer's back slot and publishes it; the receiver takes the newest slot and unpacks it. A receiver's `Init` also takes once, to drop a frame left from an earlier run.

## Implementation

The share from each Merlin to stage 1's flight computer:

```yaml
# src_falcon/share/merlin_to_boost_share.yaml
name: merlin_to_boost
imports:
  - merlin_node
period: 10_000_000
devices:
  - { name: engine.current_state, type: merlin.engine_State }
  - { name: chamber.pressure, type: f32 }
  - { name: engine.ready, type: bool }
  - { name: chamber.ok, type: bool }
```

The file renders to one header, `build/gen/falcon/share/merlin_to_boost_share.h`, which holds the frame and names both ends, and is what `ctrlgen` prints when given the file alone with one of its services. The frame holds what both ends need: its constants, the fields each end reaches, and how they are packed and unpacked, each at its offset from the end of the frame's header:

```cpp
struct merlin_to_boost
{
	static constexpr const char* NAME = "merlin_to_boost";
	static constexpr const char* SCHEMA_TEXT = "e:[Off|Startup|Running|Shutdown|Fault]:merlin.engine_State;merlin.engine_State:engine.current_state;f32:chamber.pressure;bool:engine.ready;bool:chamber.ok";
	static constexpr uint8_t SCHEMA[] = { /* the schema text, compressed */ };
	static constexpr Control::hash_t HASH = { /* the MD5 of the schema text */ };
	static constexpr uint16_t FRAGMENTS = 7;
	static constexpr size_t SIZE = 74;
	static constexpr Control::nano_t PERIOD = 10000000;
	static constexpr Control::nano_t PHASE = 0;
	static constexpr size_t RX_FRAMES = 2;
	static constexpr size_t RX_SIZE = 74;

	struct Sent
	{
		const int64_t& CycleTime;
		// ... a reference to each field the sender reads
	};

	struct Taken
	{
		// ... a reference to each field the receiver writes
		uint32_t& rx_count;
		int64_t& rx_time;
		int64_t& rx_stamp;
		bool& rx_connected;
		uint32_t& rx_rejected;
	};

	[[gnu::always_inline]] static void Pack(uint8_t* const payload, const Sent& in)
	{
		Control::Put(&payload[0], in.engine.current_state);
		Control::Put(&payload[4], in.chamber.pressure);
		Control::Put(&payload[8], in.engine.ready);
		Control::Put(&payload[9], in.chamber.ok);
	}

	[[gnu::always_inline]] static void Unpack(const uint8_t* const payload, const Taken& out)
	{
		Control::Get(&payload[0], out.engine.current_state);
		Control::Get(&payload[4], out.chamber.pressure);
		Control::Get(&payload[8], out.engine.ready);
		Control::Get(&payload[9], out.chamber.ok);
	}
};
```

A share with `gates` also holds a `Gate`, which says whether all of them are true. `RX_FRAMES` and `RX_SIZE` are how many frames a receiver reads in a cycle and the longest of them, which ctrlgen counts over every share on the service.

Both ends are the runtime's, in `inc/runtime/Share.h`: written once for every share, and compiled for this one's frame by the last lines of the header:

```cpp
namespace falcon::Share
{
	using merlin_to_boost = Control::Share<::falcon::Message::merlin_to_boost>;
}
```

The sender, `Tx`, is one block for every node that sends the share, and the block that sends a telemetry, `Control::Telemetry` in `inc/runtime/Telemetry.h`. What differs from node to node comes as its params: the sender's id, which the header carries, and the service, which is named for the two physical nodes. Each pair of params has a socket of its own:

```cpp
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

		// ...
		frame_t<M::SIZE> frame;
		WriteHeader(frame.bytes, SPEC<param>, in.CycleTime, in.CycleTime / M::PERIOD);
		M::Pack(&frame.bytes[HEADER_SIZE], in);
		udp<param>.Write(frame.bytes, sizeof(frame.bytes));
	}

private:
	template <Params param>
	static inline Platform::UdpTx udp;
};
```

`M` is the frame, so `M::Pack` is the four lines above, placed in this `Run` as if they were written in it. A share's sender is always given its service; the default is a telemetry's, which names its own. The receiver, `Rx`, takes the same two params, the sender it expects and the service it listens on:

```cpp
template <Params param>
static void Run(const Inputs& in, const Outputs& out)
{
	static constexpr frame_spec_t SPEC = { param.Sender, M::HASH, M::SCHEMA, M::FRAGMENTS, M::SIZE };
	frame_t<MAX_FRAME> frame;
	bool taken = false;
	for (size_t i = 0; i < M::RX_FRAMES; i++)
	{
		const size_t length = udp<param>.Read(frame.bytes, sizeof(frame.bytes));
		if (length == 0)
			break;
		if (!Matches(frame.bytes, length, SPEC))
		{
			out.rx_rejected++;
			continue;
		}

		M::Unpack(&frame.bytes[HEADER_SIZE], out);
		out.rx_stamp = GetStamp(frame.bytes);
		taken = true;
	}

	if (taken)
	{
		out.rx_count++;
		out.rx_time = in.CycleTime;
		out.rx_connected = true;
	}
	if (in.CycleTime - out.rx_time >= M::PERIOD)
		out.rx_connected = false;
}
```

Each node's code names the block and gives it its params. `m1` sends under its own id, and `s1_fc` runs the one receiver nine times, once for each Merlin's:

```cpp
// build/gen/falcon/m1/m1.cpp
::falcon::Share::merlin_to_boost::Tx::Run<::falcon::Share::merlin_to_boost::Tx::Params{ ::falcon::m1::NODE_ID, ::falcon::Service::m1_to_s1_fc }>(views.Tx_s1_fc_merlin_to_boost_in, views.Tx_s1_fc_merlin_to_boost_out);

// build/gen/falcon/s1_fc/s1_fc.cpp
::falcon::Share::merlin_to_boost::Rx::Run<::falcon::Share::merlin_to_boost::Rx::Params{ static_cast<Control::node_id_t>(::falcon::node_id::m1), ::falcon::Service::m1_to_s1_fc }>(views.Rx_m1_merlin_to_boost_in, views.Rx_m1_merlin_to_boost_out);
::falcon::Share::merlin_to_boost::Rx::Run<::falcon::Share::merlin_to_boost::Rx::Params{ static_cast<Control::node_id_t>(::falcon::node_id::m2), ::falcon::Service::m2_to_s1_fc }>(views.Rx_m2_merlin_to_boost_in, views.Rx_m2_merlin_to_boost_out);
// ...
```

A share that rides a shared-memory service has the same two blocks, `Tx` and `Rx`, built on a triple buffer in place of the socket: its header names `Control::Shared`, and has no `RX_FRAMES`, `RX_SIZE` or `rx_rejected`. Between stage 1's flight computer and its guidance, which are two programs on one computer, each end opens the buffer by the name the services file renders:

```cpp
// build/gen/falcon/svc/services_svc.h
inline constexpr char s1_fc_to_s1_gnc[] = "falcon.s1_fc_to_s1_gnc";

// build/gen/falcon/share/boost_fc_to_gnc_share.h
using boost_fc_to_gnc = Control::Shared<::falcon::Message::boost_fc_to_gnc>;

// inc/runtime/Share.h, the buffer both ends reach, one for each service
template <const char* service>
static inline Platform::TripleBuffer<frame_t<M::SIZE>> link;

// Tx
RET_IF_NOT(link<param.Service>.Init(param.Service), false);
// ...
uint8_t* const frame = link<param.Service>.Back().bytes;
WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / M::PERIOD);
M::Pack(&frame[HEADER_SIZE], in);
link<param.Service>.Publish();

// Rx
RET_IF_NOT(link<param.Service>.Init(param.Service), false);
link<param.Service>.Take();
// ...
if (link<param.Service>.Take())
{
	const uint8_t* const frame = link<param.Service>.Front().bytes;
	M::Unpack(&frame[HEADER_SIZE], out);
	// ...
}

// build/gen/falcon/s1_gnc/s1_gnc.cpp
::falcon::Share::boost_fc_to_gnc::Rx::Run<::falcon::Share::boost_fc_to_gnc::Rx::Params{ ::falcon::Service::s1_fc_to_s1_gnc }>(views.Rx_s1_fc_boost_fc_to_gnc_in, views.Rx_s1_fc_boost_fc_to_gnc_out);
```
