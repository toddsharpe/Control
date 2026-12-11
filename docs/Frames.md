# Frames

Three frames travel, all integers little-endian.

## The telemetry frame, for every message

Shares between nodes and telemetry are the same frame, so one decoder reads them all:

| Offset | Size | |
|---|---|---|
| 0 | 1 | type, 0 |
| 1 | 7 | the sender's name, zero-padded |
| 8 | 8 | the sender's time, an i64 of nanoseconds |
| 16 | 2 | this frame's schema fragment index |
| 18 | 2 | the schema's fragment count |
| 20 | 16 | the MD5 of the schema text |
| 36 | 16 | one fragment of the schema's DEFLATE'd stream |
| 52 | | the payload: each field end to end in schema order, no padding, its bools last, eight to a byte |

- **The schema** declares each type the fields name, each after any it names, then each field as `type:name`:

  ```
  e:[Init|Pad|Armed]:fc.flight_State;t:f32:meters;s:[f32:Pitch,f32:Yaw]:axes;fc.flight_State:flight.current_state;meters:nav.altitude;axes:nav.angle;f32[3]:imu.accel;b:flight.armed;b:flight.ready_for_launch
  ```

  An enum (`e:`) is named alone when the model declares it, and by its node otherwise, and travels as its
  u32 ordinal. A typedef (`t:`) travels as its target, and a struct (`s:`) as its members end to end, with no
  padding. An array runs its elements end to end, row by row, and a bool in one, or in a struct, is one byte.
- **A bool field** is a bit, its type `b`: every one comes after the frame's other fields, which ctrlgen checks,
  and they pack eight to a byte in schema order, the first in the low bit of the first byte, the last byte's
  unused bits zero. So `fc_to_pad`'s two bools take one byte, and `pad_to_fc`'s four another.
- **The stream** is the text as raw DEFLATE, zero-padded to whole 16-byte fragments. Frame *n* of a message
  carries fragment *n* mod the count, so a listener has the whole schema after one rotation.
- **ctrlgen computes all of it** (the text, the MD5, the stream) from the telemetry's or share's file alone, since
  the file types each field, and the file's own header, `message/<Name>.h`, holds it as constants, the same for
  every node that sends it. A node computes nothing at run time.
- **The hash is the message's identity.** A receiver takes a frame when its length, type, sender and hash are
  a message it expects; a frame from a node built from a different model carries a different hash, and is
  refused and counted in `rx.rejected`.

[tools/decode.py](../tools/decode.py) decodes them. It joins a service's multicast group, or binds a
unicast one, and by default listens on the demo's `telem_general` service.

## Where frames go

Each frame goes to a service of the model's `_svc.yaml` file ([Model.md](Model.md)): a telemetry's or commands
block's to the one its file names, a share's to the one named for its sender and receiver, `<sender>_to_<receiver>`,
and its link when its file names one, `<sender>_to_<receiver>_<link>`.
- **Sending:** a message goes on its sender's cycles in its slot, `cycle % DIVIDER == SLOT`, its phase in cycles,
  and only while each of its gates is true.
- **Delivery:** a share goes to the one node its service is named for, and a telemetry to none of the model's,
  only to what listens outside it, such as a ground station or a flash recorder.
- **Size:** every frame fits the MTU and its service's `max`, which ctrlgen checks.

Each receiver hears a service on a socket of its own, and sorts what comes in on it with that service's handler:
- **taken:** a message it receives there, or a command addressed to it on its commands
  service
- **ignored:** a frame the model sends to someone else there, as a command addressed to another node
- **rejected and counted:** anything else, a command on another service and a frame no node of this model sends
  among them

## The command frame

| Offset | Size | |
|---|---|---|
| 0 | 1 | type, 2 |
| 1 | 7 | the commanded node's name |
| 8 | 8 | the sender's time |
| 16 | 4 | the CRC-32 (zlib's) of the command's name |
| 20 | 1 | the value's TypeCode: `bool` 0, `u8` 1, `u16` 2, `u32` 3, `u64` 4, `i8` 5, `i16` 6, `i32` 7, `i64` 8, `f32` 9, `f64` 10; an enum is `u32`'s, its ordinal the value, and one no member has is refused |
| 21 | 3 | zero |
| 24 | 8 | the value at its own width, zero-extended |

A node takes a command addressed to it whose name it knows, whose type agrees and which, as a float, is a
number. Anything else counts in `rx.commands.invalid` and changes nothing.
[tools/command.py](../tools/command.py) sends one, typed by the model's `model.json`.
