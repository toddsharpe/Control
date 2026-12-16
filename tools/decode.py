#!/usr/bin/env python3
"""Read Control's frames off a UDP port and print them, knowing nothing in advance.

A frame carries one fragment of the schema, rotating, so a listener that catches a full rotation can
name and type every byte of the payload without being configured. That is the whole point of the
format: this program is told a port number and nothing else.

    decode.py [--group 239.255.47.2] [--port 47201] [--frames N] [--node fc1] [-n demo]

Every frame of devices, telemetry and node-to-node alike, has one header, which this decodes from its
schema alone, listening on a unicast address or a multicast group. Frame layout, all integers little-endian:

    0   4 bytes   magic, "NMP1"
    4   u16       frame type, 1 for devices
    6   u16       the sending node's id, its place in the model's node_id enum
    8   i64       the sender's timestamp
    16  u32       the vehicle's serial
    20  u16       sequence number, the message's place in its run
    22  u8        atomic index, the frame's place in its set
    23  u8        atomic count, the frames in the set: 1 for a message that goes whole
    24  u32       reserved, zero
    28  u16       schema fragment index
    30  u16       fragment count
    32  16 bytes  md5 of the schema TEXT (not of the compressed form)
    48  16 bytes  one fragment of the DEFLATE'd schema text
    64            the payload: every device end to end, in schema order, its bools last, a byte each or eight to a byte

A message past what its service carries in a frame goes as an atomic set: frames of one sequence number, hash
and schema, whose payloads joined in the order of their atomic index are the whole message's.

A telemetry with a sample_period goes as frames of several samples, type 3, whose header differs in bytes 22 to 27:

    22  u16       sample count, the samples the frame carries
    24  u32       sample period, the nanoseconds from one sample to the next

Its timestamp is the first sample's, and its schema describes one sample, as a frame of devices' would. The payload
is each device's values together, oldest first, one device after another: a device at offset N of one sample has
its values from count * N on. A sequence number is a frame's place among its telemetry's frames.

A node's id is all a frame says of its sender. Where ctrlgen's node_ids.txt is at hand, --gen's or build/gen/<namespace>'s,
this names each node by it, and --node takes a name; without it --node takes an id.

Schema text, entries separated by ';', declarations before the devices that use them:

    e:[Init|Warmup|Run|Fault]:AppState      an enum and its members
    s:[AppState:state,u16:held]:Status      a struct and its fields
    t:i64:time                              a typedef and what it travels as
    u32[4]:mode_recent                      a device: its type, then its name
    bool:armed                              a bool device in a byte of its own, as any other device
    b:armed                                 a bool device its file packs with pack_bools, in a bit after every other, the first the low bit
"""
import argparse
import collections
import hashlib
import os
import socket
import struct
import sys
import zlib

MAGIC = b"NMP1"
DEVICES = 1
MULTI = 3
FRAG_LEN = 16

# The header of a frame of devices and of a frame of several samples of them, field for field, and the length of either.
HEADER = struct.Struct("<4sHHqIHBBIHH16s%ds" % FRAG_LEN)
MULTI_HEADER = struct.Struct("<4sHHqIHHIHH16s%ds" % FRAG_LEN)
HEADER_LEN = HEADER.size

# Either header as one: a frame of devices is one sample with no sample period, and a frame of samples is a set of one frame.
Header = collections.namedtuple("Header", "magic type node timestamp serial sequence atomic_idx atomic_count samples sample_period fragment_idx fragment_count hash fragment")

# What each primitive occupies on the wire, and how to read it back.
SIZE = {"bool": 1, "i8": 1, "u8": 1, "i16": 2, "u16": 2, "i32": 4, "u32": 4,
        "i64": 8, "u64": 8, "f32": 4, "f64": 8}
FORMAT = {"i8": "<b", "u8": "<B", "i16": "<h", "u16": "<H", "i32": "<i", "u32": "<I",
          "i64": "<q", "u64": "<Q", "f32": "<f", "f64": "<d"}


class Schema:
    """Declared types by name, then the devices in the order they are packed."""

    def __init__(self, text):
        self.text = text
        self.decls = {}
        self.devices = []

        for entry in text.split(";"):
            if not entry:
                continue
            if entry.startswith("e:["):
                body, name = entry[3:].split("]:", 1)
                self.decls[name] = ("enum", body.split("|") if body else [])
            elif entry.startswith("s:["):
                body, name = entry[3:].split("]:", 1)
                fields = []
                for field in body.split(",") if body else []:
                    ftype, fname = field.rsplit(":", 1)
                    fields.append((ftype, fname))
                self.decls[name] = ("struct", fields)
            elif entry.startswith("t:"):
                _, base, name = entry.split(":", 2)
                self.decls[name] = ("alias", base)
            else:
                # A device is the only entry that is not a declaration: `type:name`.
                dtype, name = entry.rsplit(":", 1)
                self.devices.append((dtype, name))

    def array(self, text):
        """`u32[4]` / `i32[2,3]` -> (element, [extents]), else None. Rectangular is one buffer."""
        if not text.endswith("]") or "[" not in text:
            return None
        element, extents = text[:-1].split("[", 1)
        return element, [int(i) for i in extents.split(",")]

    def size(self, text):
        parsed = self.array(text)
        if parsed:
            element, extents = parsed
            count = 1
            for extent in extents:
                count *= extent
            return count * self.size(element)

        decl = self.decls.get(text)
        if decl is None:
            return SIZE[text]
        if decl[0] == "enum":
            return 4                                    # an enum travels as its u32 ordinal
        if decl[0] == "alias":
            return self.size(decl[1])
        return sum(self.size(ftype) for ftype, _ in decl[1])

    def slots(self, path, text):
        """A device flattened to what it actually occupies, in packed order."""
        decl = self.decls.get(text)
        if decl and decl[0] == "alias" and self.decls.get(decl[1], ("",))[0] == "struct":
            return self.slots(path, decl[1])
        if decl and decl[0] == "struct":
            out = []
            for ftype, fname in decl[1]:
                out += self.slots(path + "." + fname, ftype)
            return out

        parsed = self.array(text)
        if parsed:
            element, extents = parsed
            # Every level peeled at once, outermost varying slowest: the buffer's own order.
            indices = [""]
            for extent in extents:
                indices = [(prefix + "," if prefix else "") + str(i)
                           for prefix in indices for i in range(extent)]
            out = []
            for index in indices:
                out += self.slots("%s[%s]" % (path, index), element)
            return out

        return [(path, text)]

    def widths(self):
        """The bytes each device takes in one sample, in packed order: every device that is not a packed bool, then a byte for each eight of those."""
        bools = sum(1 for dtype, _ in self.devices if dtype == "b")
        return [self.size(dtype) for dtype, _ in self.devices if dtype != "b"] + [1] * ((bools + 7) // 8)

    def sample(self, payload, count, index):
        """One sample of a frame of `count`, laid out as a frame of devices' payload: each device's values sit together, so a sample is one from each."""
        out = []
        offset = 0
        for width in self.widths():
            at = count * offset + index * width
            out.append(payload[at:at + width])
            offset += width
        return b"".join(out)

    def read(self, buffer, offset, text):
        """One slot, at the type the schema gave it."""
        decl = self.decls.get(text)
        if decl and decl[0] == "enum":
            ordinal = struct.unpack_from("<I", buffer, offset)[0]
            name = decl[1][ordinal] if ordinal < len(decl[1]) else "?"
            return "%s (%d)" % (name, ordinal)
        if decl and decl[0] == "alias":
            return self.read(buffer, offset, decl[1])
        if text == "bool":
            return "true" if buffer[offset] else "false"

        value = struct.unpack_from(FORMAT[text], buffer, offset)[0]
        return repr(value) if isinstance(value, float) else str(value)


# A schema that needs more fragments than this is not one of ours; the field is being read as
# something else's bytes.
MAX_FRAGMENTS = 4096


def header(data):
    """A frame's header, or None for anything that is not a frame of devices or of samples of them: a port is a port, and anything at all can arrive on it."""
    if len(data) < HEADER_LEN or data[:4] != MAGIC:
        return None
    kind = struct.unpack_from("<H", data, 4)[0]
    if kind == DEVICES:
        fields = HEADER.unpack_from(data)
        head = Header._make(fields[:8] + (1, 0) + fields[9:])
    elif kind == MULTI:
        fields = MULTI_HEADER.unpack_from(data)
        head = Header._make(fields[:6] + (0, 1) + fields[6:])
        # A frame of samples carries at least one, and its payload is that many of the same length.
        if head.samples == 0 or (len(data) - HEADER_LEN) % head.samples != 0:
            return None
    else:
        return None
    if head.atomic_idx >= head.atomic_count:
        return None
    if not 0 < head.fragment_count <= MAX_FRAGMENTS or head.fragment_idx >= head.fragment_count:
        return None
    return head


class Message:
    """One sender's frames of one schema, put back into whole payloads: the frames of an atomic set share a sequence number and each names its place in the set."""

    def __init__(self):
        self.sequence = None
        self.parts = {}

    def take(self, head, data):
        """The whole payload a frame completes, or None while its set is short of frames."""
        if head.sequence != self.sequence:
            self.sequence, self.parts = head.sequence, {}
        self.parts[head.atomic_idx] = data[HEADER_LEN:]
        if not all(i in self.parts for i in range(head.atomic_count)):
            return None
        payload = b"".join(self.parts[i] for i in range(head.atomic_count))
        self.sequence, self.parts = None, {}
        return payload


def node_ids(gen):
    """Each node's name by its id, as ctrlgen listed the model's node_id enum in the folder it generated a namespace into; none where it listed nothing."""
    try:
        with open(os.path.join(gen, "node_ids.txt")) as f:
            return {int(number): name for number, name in (line.split() for line in f.read().splitlines()[1:])}
    except FileNotFoundError:
        return {}


def named(node, names):
    """A node's id as it is printed: with its name, where ctrlgen's listing gives one."""
    return "%d (%s)" % (node, names[node]) if node in names else str(node)


def collect(group, port, wanted, only_node=None, names=None):
    """Frames off the wire until the schema is whole, then until `wanted` whole messages have come to decode."""
    names = names or {}
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    via = ""

    # A unicast address is a node's own port: bind it and listen, with no group to join.
    if not 224 <= int(group.split(".")[0]) <= 239:
        sock.bind((group, port))
    else:
        # Several listeners share one group and port -- that is the point of multicast, and without this
        # the second one to start fails to bind.
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)

        # Bound on the wildcard rather than the group: Windows rejects a bind to a multicast address, and
        # the membership below is what actually filters.
        sock.bind(("", port))

        # The interface to join on. A sender's egress and a receiver's join are two independent choices the
        # OS makes, so on a host with more than one adapter they can differ and every frame is missed.
        # Control's nodes join on the loopback unless told otherwise, so by default this does too.
        via = os.environ.get("CONTROL_MULTICAST_IF") or "127.0.0.1"
        try:
            interface = socket.inet_pton(socket.AF_INET, via)
        except OSError:
            # Refused, exactly as the nodes refuse it, so the two ends stay in step.
            sys.exit("CONTROL_MULTICAST_IF: '%s' is not an interface's IPv4 address" % via)

        try:
            sock.setsockopt(
                socket.IPPROTO_IP,
                socket.IP_ADD_MEMBERSHIP,
                socket.inet_aton(group) + interface,
            )
        except OSError as error:
            sys.exit("cannot join %s on %s: %s" % (group, via, error.strerror or error))
    sock.settimeout(15.0)

    # Flushed, because this line is a readiness handshake: it is printed AFTER the join, so a script
    # that waits for it knows the socket is listening. Redirected to a file, Python would buffer it.
    print("listening on %s:%d%s" % (group, port, " via " + via if via else ""), flush=True)

    fragments = {}
    first = None
    message = Message()
    messages = []
    taken = 0
    foreign = 0

    while True:
        try:
            data, peer = sock.recvfrom(65535)
        except socket.timeout:
            sys.exit("no frames for 15s; is the demo running and pointed here?")

        head = header(data)
        if head is None or (only_node is not None and head.node != only_node):
            foreign += 1
            continue

        # The first plausible frame fixes what this run is decoding, and every later frame has to agree
        # with it -- same sender, same schema -- because two programs reporting to one collector is the
        # normal case, not the exception.
        if first is not None and (head.type, head.node, head.hash, head.fragment_count) != (first.type, first.node, first.hash, first.fragment_count):
            foreign += 1
            continue

        if first is None:
            first = head
            print("from %s:%d, node %s, serial %d, schema in %d fragments" % (peer[0], peer[1], named(head.node, names), head.serial, head.fragment_count))

        fragments[head.fragment_idx] = head.fragment
        taken += 1
        payload = message.take(head, data)
        if payload is not None:
            messages.append((peer, head, payload))

        if len(fragments) == first.fragment_count and len(messages) >= wanted:
            break

    digest, count = first.hash, first.fragment_count
    stream = b"".join(fragments[i] for i in range(count))
    # Raw DEFLATE: the node ships RFC 1951 with no zlib or gzip wrapper around it.
    text = zlib.decompressobj(-15).decompress(stream).decode("ascii")

    actual = hashlib.md5(text.encode("ascii")).digest()
    print("schema     %d fragments, %d bytes compressed, %d bytes of text"
          % (count, len(stream), len(text)))
    print("md5        %s (%s)" % (digest.hex(), "matches" if actual == digest else
                                  "MISMATCH, decoded " + actual.hex()))
    print("frames     %d collected%s" % (taken, ", %d ignored as another sender's" % foreign if foreign else ""))

    return Schema(text), messages


def main():
    parser = argparse.ArgumentParser(description="Decode Control's UDP frames.")
    # The demo's telem_general service, from src_demo/svc/services_svc.yaml.
    parser.add_argument("--port", type=int, default=47201)
    parser.add_argument("--group", default="239.255.47.2", help="a multicast group to join, or a unicast address to bind")
    parser.add_argument("--frames", type=int, default=1, help="whole messages to wait for before decoding")
    parser.add_argument("--node", help="decode only this node's frames, by its name or its id; one service carries several")
    parser.add_argument("-n", "--namespace", default="demo", help="the namespace ctrlgen generated the vehicle into, whose node_ids.txt names the nodes: demo, or falcon")
    parser.add_argument("--gen", help="the folder ctrlgen generated that namespace into; build/gen/<namespace> when left out")
    args = parser.parse_args()
    if args.gen is None:
        args.gen = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "build", "gen", args.namespace)

    names = node_ids(args.gen)
    only = None
    if args.node is not None:
        ids = {name: node for node, name in names.items()}
        if args.node not in ids and not args.node.isdigit():
            sys.exit("--node %s: ctrlgen listed no such node in %s; give the node's id, or -n the namespace that has it" % (args.node, os.path.join(args.gen, "node_ids.txt")))
        only = ids[args.node] if args.node in ids else int(args.node)

    schema, messages = collect(args.group, args.port, args.frames, only, names)

    print()
    print("=== schema ===")
    for entry in schema.text.split(";"):
        print("  " + entry)

    bools = sum(1 for dtype, _ in schema.devices if dtype == "b")
    payload_len = sum(schema.size(dtype) for dtype, _ in schema.devices if dtype != "b") + (bools + 7) // 8
    peer, head, payload = messages[-1]
    multi = head.type == MULTI
    count = head.samples

    print()
    if multi:
        print("=== frame from %s:%d, %d sample%s ===" % (peer[0], peer[1], count, "" if count == 1 else "s"))
        print("  %d bytes = %d header + %d sample%s of %d bytes (%d devices)"
              % (HEADER_LEN + len(payload), HEADER_LEN, count, "" if count == 1 else "s", payload_len, len(schema.devices)))
        print("  node %s, sequence %d, first sample stamped %d ns, one every %d ns" % (named(head.node, names), head.sequence, head.timestamp, head.sample_period))
    elif head.atomic_count == 1:
        print("=== frame from %s:%d ===" % (peer[0], peer[1]))
        print("  %d bytes = %d header + %d payload (%d devices)"
              % (HEADER_LEN + len(payload), HEADER_LEN, payload_len, len(schema.devices)))
    else:
        print("=== %d frames from %s:%d, one atomic set ===" % (head.atomic_count, peer[0], peer[1]))
        print("  %d bytes of payload, each frame's after its %d-byte header (%d devices)"
              % (payload_len, HEADER_LEN, len(schema.devices)))
    if not multi:
        print("  node %s, sequence %d, stamped %d ns" % (named(head.node, names), head.sequence, head.timestamp))
    if len(payload) != count * payload_len:
        print("  WARNING: %s %d payload bytes, schema describes %d"
              % ("frame carries" if head.atomic_count == 1 else "frames carry", len(payload), count * payload_len))

    # Each sample as a frame of devices would carry it, so one walk of the schema reads every sample's value of a device.
    samples = [schema.sample(payload, count, i) for i in range(count)] if multi else [payload]

    def values(read):
        return ", ".join(read(sample) for sample in samples)

    print()
    print("  %-6s %-16s %-12s %s" % ("OFFSET", "DEVICE", "TYPE", "VALUES" if multi else "VALUE"))
    offset = 0
    bit = 0
    for dtype, name in schema.devices:
        # A bool is a bit, eight to a byte after every other device, the first in the low bit; its offset
        # names its byte and bit.
        if dtype == "b":
            at = offset + bit // 8
            shift = bit % 8
            print("  %-6s %-16s %-12s %s" % ("%d.%d" % (count * at, shift), name, dtype, values(lambda sample: "true" if sample[at] >> shift & 1 else "false")))
            bit += 1
            continue

        # A device's values start at the sample count times its offset in one sample; a slot of it is as
        # far into the first of them as it is into the device.
        base = offset

        # A scalar is one slot and prints on the device's own line; a struct or array is one line per
        # slot underneath it, which is exactly what the packer walked.
        slots = schema.slots("", dtype)
        if len(slots) == 1 and not slots[0][0]:
            print("  %-6s %-16s %-12s %s" % (count * base, name, dtype, values(lambda sample: schema.read(sample, offset, dtype))))
            offset += schema.size(dtype)
            continue

        print("  %-6s %-16s %-12s" % (count * base, name, dtype))
        for path, stype in slots:
            print("  %-6s   %-14s %-12s %s" % (count * base + offset - base, path, stype, values(lambda sample: schema.read(sample, offset, stype))))
            offset += schema.size(stype)


if __name__ == "__main__":
    main()
