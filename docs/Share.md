# Share

## Overview

A share carries a set of fields from one node to another, every period. The sender lists a `share_tx` block and the receiver a `share_rx` block. `ctrlgen` works out the frame's layout from the share's file and generates both ends, so the two can never disagree about it.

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
- share_tx: { node: s1_fc, share: merlin_to_boost }   # in the sender's dispatch
- share_rx: { node: m1, share: merlin_to_boost }      # in the receiver's dispatch
```

`node` is the physical node at the other end. Both ends must list the share, or the build fails and says which entry is missing. A share to two nodes is two `share_tx` blocks.

### The service

A share goes on the service named for its two ends: `<sender>_to_<receiver>`, with `_<link>` added when the share names one. That service must be declared. Between a node and its task it must be `shared: true`; between two nodes on one computer it may be.

### What the receiver gets

- **The fields**, named with the sender in front: s1_fc reads m1's `engine.current_state` as `m1.engine.current_state`. Between a node and its task the names are unchanged. A node can pass a field on: s1_fc sends `s1_gnc.guide.throttle` to each engine, which reads it as `s1_fc.s1_gnc.guide.throttle`.
- **A receipt**, four fields under `rx.<sender>.<share>`:

| Field | Meaning |
|---|---|
| `count` | how many cycles a frame was taken in |
| `time` | the receiver's cycle time when it last took one |
| `stamp` | the sender's cycle time in that frame |
| `connected` | true from taking a frame until a period passes with none |

- **`rx.rejected`**, which counts frames that arrived on the service but were not this share.

Two nodes with the same period run on their own clocks, so a receiver sometimes runs twice between two frames and `connected` drops for a cycle. Both vehicles judge a link with the `Fresh` block, which asks for a frame within a set time.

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

A `share_tx` must stand after the blocks that write its fields; placed before one, it is an error. A share must fit in one frame, the service's `max` or 1400 bytes.

### Shared memory

A share's file does not name its service, so it does not say which kind it rides. The services it rides say: a share goes by socket or through shared memory, and one that does both in one vehicle is an error, since its file renders one sender and one receiver. Rendered alone, a share is told a service with `--service`:

```
tools/scripts/ctrlgen.sh src_falcon/share/boost_fc_to_gnc_share.yaml --service s1_fc_to_s1_gnc -n falcon
```

On a `shared: true` service there is no socket. The generator declares one triple buffer for the service, and each end opens it by the service's name in `Init`. On Linux that maps a named shared memory object, so the two ends may be two programs. The sender packs the same frame into the buffer's back slot and publishes it; the receiver takes the newest slot and unpacks it. A receiver's `Init` also takes once, to drop a frame left from an earlier run.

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

The file renders to one header, `build/gen/falcon/share/merlin_to_boost_share.h`, which holds the frame and both ends, and is what `ctrlgen` prints when given the file alone with one of its services. The frame holds what both ends need:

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
};
```

The sender, `Tx`, is one block for every node that sends the share. What differs from node to node comes as its params: the sender's id, which the header carries, and the service, which is named for the two physical nodes. Each pair of params has a socket of its own:

```cpp
struct Tx
{
	// ...
	struct Params
	{
		Control::node_id_t Sender;
		Net::endpoint_t Service;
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
		if (in.CycleTime % ::falcon::Message::merlin_to_boost::PERIOD != ::falcon::Message::merlin_to_boost::PHASE)
			return;

		static constexpr Control::frame_spec_t SPEC = { param.Sender, ::falcon::Message::merlin_to_boost::HASH, ::falcon::Message::merlin_to_boost::SCHEMA, ::falcon::Message::merlin_to_boost::FRAGMENTS, ::falcon::Message::merlin_to_boost::SIZE };
		alignas(Control::devices_header_t) uint8_t frame[::falcon::Message::merlin_to_boost::SIZE];
		Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / ::falcon::Message::merlin_to_boost::PERIOD);
		Control::Put(&frame[64], in.engine.current_state);
		Control::Put(&frame[68], in.chamber.pressure);
		Control::Put(&frame[72], in.engine.ready);
		Control::Put(&frame[73], in.chamber.ok);
		udp<param>.Write(frame, sizeof(frame));
	}

private:
	template <Params param>
	static inline Control::Platform::UdpTx udp;
};
```

The receiver, `Rx`, takes the same two params, the sender it expects and the service it listens on:

```cpp
template <Params param>
static void Run(const Inputs& in, const Outputs& out)
{
	static constexpr Control::frame_spec_t SPEC = { param.Sender, ::falcon::Message::merlin_to_boost::HASH, ::falcon::Message::merlin_to_boost::SCHEMA, ::falcon::Message::merlin_to_boost::FRAGMENTS, ::falcon::Message::merlin_to_boost::SIZE };
	alignas(Control::devices_header_t) uint8_t frame[Control::MAX_FRAME];
	bool taken = false;
	for (size_t i = 0; i < FRAMES; i++)
	{
		const size_t length = udp<param>.Read(frame, sizeof(frame));
		if (length == 0)
			break;
		if (!Control::Matches(frame, length, SPEC))
		{
			out.Rejected++;
			continue;
		}
		Control::Get(&frame[64], out.engine.current_state);
		Control::Get(&frame[68], out.chamber.pressure);
		Control::Get(&frame[72], out.engine.ready);
		Control::Get(&frame[73], out.chamber.ok);
		out.Receipt.stamp = Control::GetStamp(frame);
		taken = true;
	}

	if (taken)
	{
		out.Receipt.count++;
		out.Receipt.time = in.CycleTime;
		out.Receipt.connected = true;
	}
	if (in.CycleTime - out.Receipt.time >= ::falcon::Message::merlin_to_boost::PERIOD)
		out.Receipt.connected = false;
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

A share that rides a shared-memory service has the same two blocks, `Tx` and `Rx`, built on a triple buffer in place of the socket. Between stage 1's flight computer and its guidance, which are two programs on one computer, each end opens the buffer by the name the services file renders:

```cpp
// build/gen/falcon/svc/services_svc.h
inline constexpr char s1_fc_to_s1_gnc[] = "falcon.s1_fc_to_s1_gnc";

// build/gen/falcon/share/boost_fc_to_gnc_share.h, the buffer both ends reach, one for each service
template <const char* service>
static inline Control::Platform::TripleBuffer<Control::frame_t<::falcon::Message::boost_fc_to_gnc::SIZE>> link;

// Tx
RET_IF_NOT(link<param.Service>.Init(param.Service), false);
// ...
uint8_t* const frame = link<param.Service>.Back().bytes;
Control::WriteHeader(frame, SPEC, in.CycleTime, in.CycleTime / ::falcon::Message::boost_fc_to_gnc::PERIOD);
Control::Put(&frame[64], in.flight.enabled.ascent);
// ...
link<param.Service>.Publish();

// Rx
RET_IF_NOT(link<param.Service>.Init(param.Service), false);
link<param.Service>.Take();
// ...
if (link<param.Service>.Take())
{
	const uint8_t* const frame = link<param.Service>.Front().bytes;
	Control::Get(&frame[64], out.flight.enabled.ascent);
	// ...
}

// build/gen/falcon/s1_gnc/s1_gnc.cpp
::falcon::Share::boost_fc_to_gnc::Rx::Run<::falcon::Share::boost_fc_to_gnc::Rx::Params{ ::falcon::Service::s1_fc_to_s1_gnc }>(views.Rx_s1_fc_boost_fc_to_gnc_in, views.Rx_s1_fc_boost_fc_to_gnc_out);
```
