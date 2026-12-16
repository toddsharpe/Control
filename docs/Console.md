# Console

## Overview

A node's console is what its program prints, sent to whatever listens as a file. A node lists one `console` block in its dispatch and names the service the frames go on. Each cycle the block sends the text printed since its last frame. `tools/files.py` writes each node's console to a file and prints it as it comes.

The frame is a file stream: a file's name, an offset and the file's bytes from that offset. It is the frame for any file a node sends; the console is the one file there is today.

## Details

### The console block

```yaml
dispatch:
  - console: <service>
```

- A node lists at most one, in its own file. A task lists none, and so does a manifest's node entry: a task runs in its node's program, so what it prints goes through its node's console.
- The service is one of a services file the node's file imports, and has an address. Shared memory carries one share and never a console.
- No node takes a share or its commands on that service, since each console frame would count there as rejected. A telemetry's service will do, or a service of its own.
- The node has a `Cycle` block, since a frame is stamped with `CycleTime`.

A frame is at most the service's `max` bytes, or 1400 when it has none.

The block writes two fields, which a telemetry may carry:

| Field | Type | Meaning |
|---|---|---|
| `console.written` | `u64` | the bytes the console has taken, which is the file's length |
| `console.dropped` | `u32` | the bytes printed that the console never took, which are in no file |

### Printing

`Control::Print` in `inc/runtime/Print.h` takes what `printf` takes. It writes the whole text to standard output, as `printf` would, and puts it in the console too. `RET_IF_NOT` prints through it, so a block whose `Init` fails says so in the console. What a block prints with `printf` itself reaches standard output alone.

The console holds 4096 bytes between one cycle's frame and the next, and takes at most 511 bytes of one print. Bytes past either are counted in `console.dropped`:

- a print longer than 511 bytes is cut in the console and whole on standard output;
- text printed faster than the frames carry it fills the console, and what it has no room for is left out. A cycle carries at most the frame's size less its 64-byte header.

`Print` is called from the program's one loop: a block's `Init` and `Run`, the node's and its tasks'. It takes no lock.

### A file stream frame

The header is 64 bytes, all integers little-endian and each on a multiple of its own size. Its first 20 bytes are the ones every frame starts with, see [Telemetry](Telemetry.md), and the header is a C struct, `Control::file_header_t` in `inc/runtime/File.h`.

| Offset | Bytes | Content |
|---|---|---|
| 0 | 4 | the magic, `NMP1` |
| 4 | 2 | the frame's type, 4 for a file stream |
| 6 | 2 | the sending node's id |
| 8 | 8 | the sender's timestamp |
| 16 | 4 | the vehicle's serial |
| 20 | 28 | the file's name, padded with zeros; a name of 28 bytes has no zero after it |
| 48 | 8 | where in the file the frame's bytes start |
| 56 | 8 | the file's length as of this frame |
| 64 | | the file's bytes from that offset, to the frame's end |

A frame has no sequence number. Its offset says where its bytes go, so frames may come in any order, and a lost one leaves a hole whose place and size the next frame shows. The length says how much of the file there is so far, so a listener knows what it lacks at the end too.

### What the block does each cycle

1. It takes the oldest text the console holds, up to a frame's worth.
2. It writes `console.written` and `console.dropped`.
3. It returns when there was no text: a cycle with nothing printed sends no frame.
4. It sends one frame: the file `console`, the offset the count of bytes sent before, the length the count of bytes taken so far, the stamp `CycleTime`.

Nothing is sent twice.

### Link budget

A console counts in its service's budget as its fullest frame every cycle: the frame's most bytes × 8 ÷ the node's period. That is the most it can send, not what it does send, so a number given as the service's `limit` holds whatever the node prints. See [Telemetry](Telemetry.md).

## Implementation

The demo's pyro board has a console, on a service of its own:

```yaml
# src_demo/svc/services_svc.yaml
  - { name: console, address: 239.255.50.1, port: 47500, limit: show }
```

```yaml
# src_demo/nodes/pyro/pyro_node.yaml
name: pyro
imports:
  - services_svc
period: 20_000_000 # 50Hz
dispatch:
  - block: Cycle
    bind:
      Period: period
  # ...
  # pyro -> telem_general
  - telemetry: pyro_telemetry
  # pyro -> console
  - console: console
```

Its `Latch` block prints when the igniter fires:

```cpp
// src_demo/nodes/pyro/blocks/Latch.cpp
if (in.seq.igniter.fire && out.igniter.continuity && !out.igniter.fired)
{
	out.igniter.fired = true;
	Control::Print("igniter fired\n");
}
```

Every node's console is one block of the runtime, `Control::Console` in `inc/runtime/Console.h`. The generator gives the node the block's two fields and runs it with the node's id, the service and the most bytes a frame may have:

```cpp
// build/gen/demo/pyro1/pyro1.h
struct console_t
{
	uint64_t written;
	uint32_t dropped;
} console;
```

```cpp
// build/gen/demo/pyro1/pyro1.cpp
.Console_in{ state.CycleTime },
.Console_out{ state.console.written, state.console.dropped }

::Control::Console::Run<::Control::Console::Params{ ::demo::pyro1::NODE_ID, ::demo::Service::console, 1400 }>(views.Console_in, views.Console_out);
```

The block:

```cpp
// inc/runtime/Console.h
template <Params param>
static void Run(const Inputs& in, const Outputs& out)
{
	static_assert(param.Max > FILE_HEADER_SIZE && param.Max <= MAX_FRAME, "a console's frame holds its header and at least a byte of text");

	frame_t<param.Max> frame;
	const uint64_t offset = Prints::Sent();
	const size_t size = Prints::Pop(&frame.bytes[FILE_HEADER_SIZE], param.Max - FILE_HEADER_SIZE);
	out.Written = Prints::Written();
	out.Dropped = Prints::Dropped();
	if (size == 0)
		return;

	PackFile(frame.bytes, param.Node, CONSOLE_NAME, offset, Prints::Written(), in.CycleTime);
	udp<param>.Write(frame.bytes, FILE_HEADER_SIZE + size);
}
```

A receiver checks a frame and reads its header in place:

```cpp
alignas(Control::file_header_t) uint8_t frame[Control::MAX_FRAME];
const size_t length = udp.Read(frame, sizeof(frame));
if (Control::IsFile(frame, length))
{
	const Control::file_header_t& header = Control::FileHeader(frame);
	// Control::FileName(header) is the file, and the length - Control::FILE_HEADER_SIZE bytes after the header go at header.offset.
}
```

The node's listing and graph show the block as any other, and the service's budget lists the console at its most:

```
// build/gen/demo/pyro1/node_blocks.txt
Console: console
	inputs
		CycleTime                     i64
	state
		console.written               u64               Written
		console.dropped               u32               Dropped
	outputs
```

```
// build/gen/demo/budget.txt
console: 560000 bit/s
	pyro1's console: at most 1400 bytes every 20000000 ns, 560000 bit/s
```

`tools/files.py` joins a service and writes each file it hears under a folder for its node, each frame's bytes at its offset. It names a node's folder from `node_ids.txt`, as `tools/decode.py` names a sender. A console it also prints, line by line, after the node's name:

```
$ python3 tools/files.py --out logs --seconds 40 &
listening on 239.255.50.1:47500, writing under logs
$ tools/scripts/demo_udp.sh 30
pyro1: igniter fired
logs/pyro1/console: 14 bytes of 14
$ cat logs/pyro1/console
igniter fired
```

- A frame that is lost leaves a hole, which reads as zeros. The console's print says how many bytes are missing where they would have been, and on leaving the tool says how much of each file it holds and which bytes it lacks.
- A frame that comes late is written at its offset and not printed.
- A file whose length is shorter in a later frame started over, as a console does when its node starts again, and is written afresh.
- A frame is refused when its name is one no folder may hold, such as one with a `/` in it, or when its bytes run past the length it gives.
- `--node` keeps to one node's files, and `--group` and `--port` name another service than the demo's.
