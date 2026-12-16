#!/usr/bin/env python3
"""Write out the files Control's nodes stream: each frame's bytes at its offset, a folder per node.

  python3 tools/files.py                                   the demo's console service, into build/files/demo/<node>/<file>
  python3 tools/files.py --node pyro1 --seconds 30         one node's files, for thirty seconds
  python3 tools/files.py --group 239.255.50.1 --port 47500 --out logs

A node's console is the file named console: what its program prints, which this also prints as it comes, each line after its node's name.

Frame layout, all integers little-endian:

    0   4 bytes   magic, "NMP1"
    4   u16       frame type, 4 for a file stream
    6   u16       the sending node's id, its place in the model's node_id enum
    8   i64       the sender's timestamp
    16  u32       the vehicle's serial
    20  28 bytes  the file's name, padded with zeros
    48  u64       where in the file the frame's bytes start
    56  u64       the file's length as of this frame
    64            the file's bytes from that offset, to the frame's end

Nothing is sent twice, so a frame that is lost leaves a hole, which reads as zeros; on leaving, this says how much of each file it holds
and which bytes are missing. A file whose length shrinks in a later frame started over, as a console does when its node starts again, and
is written afresh. A file is also written afresh the first time a run of this hears it.

A node's id is all a frame says of its sender. Where ctrlgen's node_ids.txt is at hand, --gen's or build/gen/<namespace>'s, a node's
folder has its name and --node takes a name; without it both are the id.

A multicast group is joined on CONTROL_MULTICAST_IF (127.0.0.1 when unset), as the nodes send on it.
"""
import argparse
import os
import signal
import socket
import struct
import sys
import time

import command
import decode

FILE_STREAM = 4
CONSOLE = "console"

# The header, field for field: the twenty bytes every frame starts with, then the name, the offset and the length.
HEADER = struct.Struct("<4sHHqI28sQQ")


def listen(group, port):
    """A socket on a service, a multicast group joined as decode.py joins one or a unicast address bound."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    if not 224 <= int(group.split(".")[0]) <= 239:
        sock.bind((group, port))
        return sock
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(("", port))
    try:
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton(group) + command.interface())
    except OSError as error:
        sys.exit("cannot join %s: %s" % (group, error.strerror or error))
    return sock


def file_name(raw):
    """A frame's file name when it is one a folder may hold: printable ASCII with no path in it; None otherwise."""
    name = raw.split(b"\0", 1)[0].decode("ascii", "replace")
    if not name or name in (".", "..") or any(i in "/\\" or not " " <= i <= "~" for i in name):
        return None
    return name


class File:
    """One file of one node as its frames come: the bytes on disk and which of them have come."""

    def __init__(self, path, label):
        self.path = path
        self.label = label
        self.out = None
        self.length = 0
        self.stamp = None
        self.held = []
        self.end = 0
        self.line = ""

    def take(self, stamp, offset, length, data):
        """Writes a frame's bytes at their offset, and prints a console's as lines."""
        if self.out is None or (stamp > self.stamp and length < self.length):
            if self.out is not None:
                self.out.close()
                self.cut()
                print("%s: started over" % self.path, flush=True)
            os.makedirs(os.path.dirname(self.path), exist_ok=True)
            self.out = open(self.path, "w+b")
            self.held = []
            self.end = 0
        if self.stamp is None or stamp > self.stamp:
            self.stamp = stamp
            self.length = length
        self.out.seek(offset)
        self.out.write(data)
        self.out.flush()

        # The bytes held, as spans in order with none touching.
        spans = sorted(self.held + [(offset, offset + len(data))])
        self.held = [spans[0]]
        for start, end in spans[1:]:
            if start <= self.held[-1][1]:
                self.held[-1] = (self.held[-1][0], max(self.held[-1][1], end))
            else:
                self.held.append((start, end))

        # A console prints in the order its text was written; a frame that comes late is in the file and is not printed.
        if os.path.basename(self.path) != CONSOLE or offset < self.end:
            return
        if offset > self.end:
            self.cut()
            print("%s: ... %d bytes missing ..." % (self.label, offset - self.end), flush=True)
        self.end = offset + len(data)
        lines = (self.line + data.decode("utf-8", "replace")).split("\n")
        self.line = lines.pop()
        for line in lines:
            print("%s: %s" % (self.label, line), flush=True)

    def cut(self):
        """Prints the start of a console's line whose end is not coming next."""
        if self.line:
            print("%s: %s" % (self.label, self.line), flush=True)
        self.line = ""

    def missing(self):
        """The spans of the file no frame brought, up to the last length a frame gave."""
        gaps = []
        at = 0
        for start, end in self.held:
            if start > at:
                gaps.append((at, start))
            at = end
        if at < self.length:
            gaps.append((at, self.length))
        return gaps

    def close(self):
        """Ends the file, saying how much of it is here."""
        if self.out is None:
            return
        self.out.close()
        self.cut()
        held = sum(end - start for start, end in self.held)
        gaps = self.missing()
        print("%s: %d bytes of %d%s" % (self.path, held, self.length, ", missing " + ", ".join("%d-%d" % (start, end - 1) for start, end in gaps) if gaps else ""))


def main():
    parser = argparse.ArgumentParser(description="Write out the files Control's nodes stream.")
    # The demo's console service, from src_demo/svc/services_svc.yaml.
    parser.add_argument("--port", type=int, default=47500)
    parser.add_argument("--group", default="239.255.50.1", help="a multicast group to join, or a unicast address to bind")
    parser.add_argument("--out", help="the folder the files go under, a folder per node; build/files/<namespace> when left out")
    parser.add_argument("--node", help="write only this node's files, by its name or its id; one service carries several nodes'")
    parser.add_argument("--seconds", type=float, help="leave after this long; until Ctrl-C when left out")
    parser.add_argument("-n", "--namespace", default="demo", help="the namespace ctrlgen generated the vehicle into, whose node_ids.txt names the nodes: demo, or falcon")
    parser.add_argument("--gen", help="the folder ctrlgen generated that namespace into; build/gen/<namespace> when left out")
    args = parser.parse_args()
    root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
    if args.gen is None:
        args.gen = os.path.join(root, "build", "gen", args.namespace)
    if args.out is None:
        args.out = os.path.join(root, "build", "files", args.namespace)
    args.out = os.path.normpath(args.out)

    names = decode.node_ids(args.gen)
    only = None
    if args.node is not None:
        ids = {name: node for node, name in names.items()}
        if args.node not in ids and not args.node.isdigit():
            sys.exit("--node %s: ctrlgen listed no such node in %s; give the node's id, or -n the namespace that has it" % (args.node, os.path.join(args.gen, "node_ids.txt")))
        only = ids[args.node] if args.node in ids else int(args.node)

    sock = listen(args.group, args.port)
    sock.settimeout(0.2)
    signal.signal(signal.SIGTERM, lambda number, frame: sys.exit(0))

    # Flushed, because this line is a readiness handshake: it is printed after the join, so a script that waits for it knows the socket is listening.
    print("listening on %s:%d, writing under %s" % (args.group, args.port, args.out), flush=True)

    files = {}
    refused = 0
    until = None if args.seconds is None else time.monotonic() + args.seconds
    try:
        while until is None or time.monotonic() < until:
            try:
                data = sock.recv(65535)
            except socket.timeout:
                continue
            if len(data) < HEADER.size:
                continue
            magic, kind, node, stamp, serial, raw, offset, length = HEADER.unpack_from(data)
            if magic != decode.MAGIC or kind != FILE_STREAM or (only is not None and node != only):
                continue
            name = file_name(raw)
            data = data[HEADER.size:]
            if name is None or offset + len(data) > length:
                refused += 1
                continue
            label = names.get(node, str(node))
            if (node, name) not in files:
                files[(node, name)] = File(os.path.join(args.out, label, name), label)
            files[(node, name)].take(stamp, offset, length, data)
    except KeyboardInterrupt:
        pass
    finally:
        for key in sorted(files):
            files[key].close()
        if refused:
            print("%d frames refused: a name no folder may hold, or bytes past the file's length" % refused)
        if not files:
            print("no file came")


if __name__ == "__main__":
    main()
