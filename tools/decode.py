#!/usr/bin/env python3
"""Read Control's frames off a UDP port and print them, knowing nothing in advance.

A frame carries one fragment of the schema, rotating, so a listener that catches a full rotation can
name and type every byte of the payload without being configured. That is the whole point of the
format: this program is told a port number and nothing else.

    decode.py [--group 239.255.47.2] [--port 47201] [--frames N] [--node fc]

Every Control frame, telemetry and node-to-node alike, is Nighthawk's telemetry frame, so this is Nighthawk's
decode.py, listening on a unicast address as well as a multicast group. Frame layout, all integers little-endian:

    0   u8        frame type, 0
    1   7 bytes   the sending node's name, zero-padded
    8   i64       the sender's timestamp
    16  u16       schema fragment index
    18  u16       fragment count
    20  16 bytes  md5 of the schema TEXT (not of the compressed form)
    36  16 bytes  one fragment of the DEFLATE'd schema text
    52            the payload: every device end to end, in schema order

A node's console text comes as Nighthawk's console frame, type 1, 1423 bytes whatever its text, which this prints as it arrives:

    0   u8        frame type, 1
    1   7 bytes   the sending node's name, zero-padded
    8   i64       the sender's timestamp
    16  u16       sequence number, then a reserved u16
    20  16 bytes  the file name, console, zero-padded
    36            the text, zero-padded to the frame's end

Schema text, entries separated by ';', declarations before the devices that use them:

    e:[Init|Warmup|Run|Fault]:AppState      an enum and its members
    s:[AppState:state,u16:held]:Status      a struct and its fields
    t:i64:time                              a typedef and what it travels as
    u32[4]:mode_recent                      a device: its type, then its name
"""
import argparse
import hashlib
import os
import socket
import struct
import sys
import zlib

HEADER_LEN = 52
FRAG_LEN = 16
HASH_OFF = 20
FRAG_OFF = 36
NODE_OFF, NODE_LEN, TIMESTAMP_OFF, IDX_OFF = 1, 7, 8, 16
CONSOLE_TYPE, CONSOLE_LEN, CONSOLE_TEXT_OFF = 1, 1423, 36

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
# something else's bytes. Nothing else in the header can be sanity-checked, so this is the gate.
MAX_FRAGMENTS = 4096


def collect(group, port, wanted, only_node=None):
    """Frames off the wire until the schema is whole, then `wanted` more to decode."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    named = ""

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
        named = os.environ.get("CONTROL_MULTICAST_IF") or "127.0.0.1"
        interface = struct.pack("=l", socket.INADDR_ANY)
        if named:
            try:
                interface = socket.inet_aton(named)
            except OSError:
                # Reported and fallen back on, exactly as Linux.cpp does, so the two ends stay in step.
                named = ""
                print("CONTROL_MULTICAST_IF is not an IPv4 address; letting the OS choose", file=sys.stderr)

        sock.setsockopt(
            socket.IPPROTO_IP,
            socket.IP_ADD_MEMBERSHIP,
            socket.inet_aton(group) + interface,
        )
    sock.settimeout(15.0)

    # Flushed, because this line is a readiness handshake: it is printed AFTER the join, so a script
    # that waits for it knows the socket is listening. Redirected to a file, Python would buffer it.
    print("listening on %s:%d%s" % (group, port, " via " + named if named else ""), flush=True)

    fragments = {}
    count = None
    digest = None
    frames = []
    foreign = 0

    while True:
        try:
            data, peer = sock.recvfrom(65535)
        except socket.timeout:
            sys.exit("no frames for 15s; is the demo running and pointed here?")

        # A console frame is text for whoever is watching, from any node, printed as it comes.
        if len(data) == CONSOLE_LEN and data[0] == CONSOLE_TYPE:
            node = data[NODE_OFF:NODE_OFF + NODE_LEN].rstrip(b"\0").decode("ascii", "replace")
            text = data[CONSOLE_TEXT_OFF:].split(b"\0", 1)[0].decode("ascii", "replace")
            for line in text.splitlines():
                print("console %s: %s" % (node, line), flush=True)
            continue

        if len(data) < HEADER_LEN or data[0] != 0:
            foreign += 1
            continue

        if only_node is not None and data[NODE_OFF:NODE_OFF + NODE_LEN].rstrip(b"\0").decode("ascii", "replace") != only_node:
            foreign += 1
            continue

        index, total = struct.unpack_from("<HH", data, IDX_OFF)
        hashed = data[HASH_OFF:HASH_OFF + 16]

        # A port is a port: anything at all can arrive on it. The first plausible frame fixes what this
        # run is decoding, and every later frame has to agree with it -- same schema, same size --
        # because two programs reporting to one collector is the normal case, not the exception.
        if not 0 < total <= MAX_FRAGMENTS or index >= total:
            foreign += 1
            continue
        if digest is not None and (hashed != digest or len(data) != len(frames[0][1])):
            foreign += 1
            continue

        if digest is None:
            digest, count = hashed, total
            node = data[NODE_OFF:NODE_OFF + NODE_LEN].rstrip(b"\0").decode("ascii", "replace")
            print("from %s:%d, node %s, %d bytes, schema in %d fragments" % (peer[0], peer[1], node, len(data), count))

        fragments[index] = data[FRAG_OFF:FRAG_OFF + FRAG_LEN]
        frames.append((peer, data))

        if len(fragments) == count and len(frames) >= wanted:
            break

    stream = b"".join(fragments[i] for i in range(count))
    # Raw DEFLATE: the node ships RFC 1951 with no zlib or gzip wrapper around it.
    text = zlib.decompressobj(-15).decompress(stream).decode("ascii")

    actual = hashlib.md5(text.encode("ascii")).digest()
    print("schema     %d fragments, %d bytes compressed, %d bytes of text"
          % (count, len(stream), len(text)))
    print("md5        %s (%s)" % (digest.hex(), "matches" if actual == digest else
                                  "MISMATCH, decoded " + actual.hex()))
    print("frames     %d collected%s" % (len(frames), ", %d ignored as another sender's" % foreign if foreign else ""))

    return Schema(text), frames


def main():
    parser = argparse.ArgumentParser(description="Decode Control's UDP frames.")
    # The demo's Telemetry service, from demo/configs/svc/services_svc.yaml.
    parser.add_argument("--port", type=int, default=47201)
    parser.add_argument("--group", default="239.255.47.2", help="a multicast group to join, or a unicast address to bind")
    parser.add_argument("--frames", type=int, default=1, help="frames to wait for before decoding")
    parser.add_argument("--node", help="decode only this node's frames; one service now carries several")
    args = parser.parse_args()

    schema, frames = collect(args.group, args.port, args.frames, args.node)

    print()
    print("=== schema ===")
    for entry in schema.text.split(";"):
        print("  " + entry)

    payload_len = sum(schema.size(dtype) for dtype, _ in schema.devices)
    peer, frame = frames[-1]
    payload = frame[HEADER_LEN:]

    print()
    print("=== frame from %s:%d ===" % (peer[0], peer[1]))
    print("  %d bytes = %d header + %d payload (%d devices)"
          % (len(frame), HEADER_LEN, payload_len, len(schema.devices)))
    if len(payload) != payload_len:
        print("  WARNING: frame carries %d payload bytes, schema describes %d"
              % (len(payload), payload_len))

    print()
    print("  %-6s %-16s %-12s %s" % ("OFFSET", "DEVICE", "TYPE", "VALUE"))
    offset = 0
    for dtype, name in schema.devices:
        # A scalar is one slot and prints on the device's own line; a struct or array is one line per
        # slot underneath it, which is exactly what the packer walked.
        slots = schema.slots("", dtype)
        if len(slots) == 1 and not slots[0][0]:
            print("  %-6d %-16s %-12s %s" % (offset, name, dtype, schema.read(payload, offset, dtype)))
            offset += schema.size(dtype)
            continue

        print("  %-6d %-16s %-12s" % (offset, name, dtype))
        for path, stype in slots:
            print("  %-6d   %-14s %-12s %s" % (offset, path, stype, schema.read(payload, offset, stype)))
            offset += schema.size(stype)


if __name__ == "__main__":
    main()
