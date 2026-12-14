#!/usr/bin/env python3
"""Send a node commands: a command frame per datagram, typed and addressed by what ctrlgen listed for the node.

  python3 tools/command.py pyro1 cmd.arm=1                                            the demo's pyro board armed
  python3 tools/command.py -n falcon pad1 cmd.start=1                                 the Falcon 9's countdown started
  python3 tools/command.py -n falcon m5 cmd.run_operator=false cmd.run_override=true  two datagrams, in the order given
  python3 tools/command.py -n falcon s1_fc alarm.engine_out_inhibit=true              an alarm inhibited

Frame, little-endian: type u8 (2) | node[7] | timestamp i64 | crc32(name) u32 | TypeCode u8 | pad[3] | value[8].

An enum command takes a member's name, or its ordinal, and travels as its u32 ordinal, as a field does.

Each goes to the node's commands service, read with each command's type from the node's node_commands.txt. A multicast service is sent on CONTROL_MULTICAST_IF
(127.0.0.1 when unset) with a TTL of CONTROL_MULTICAST_TTL (0 when unset), as the nodes join it, so by default
nothing leaves the host.
"""
import argparse
import os
import socket
import struct
import sys
import time
import zlib

FRAME_COMMAND = 2
NODE_LEN = 7

# How each TypeCode packs; a value narrower than eight bytes leaves the rest zero.
FORMATS = ["<?", "<B", "<H", "<I", "<Q", "<b", "<h", "<i", "<q", "<f", "<d"]


def value_of(text, code, members=None):
    """A command line value read as the type the model gives the command: an enum's by a member's name or ordinal."""
    if members is not None:
        if text in members:
            return members.index(text)
        if text.isdigit() and int(text) < len(members):
            return int(text)
        raise ValueError(f"'{text}' is not one of {', '.join(members)}")
    if code == 0:
        if text.lower() in ("1", "true", "yes", "on"):
            return True
        if text.lower() in ("0", "false", "no", "off"):
            return False
        raise ValueError(f"'{text}' is not a bool")
    if code >= 9:
        return float(text)
    return int(text, 0)


def frame(node, name, code, value):
    """One command frame, stamped with the monotonic clock the demo's nodes run on."""
    header = struct.pack("<B", FRAME_COMMAND) + node.encode("ascii").ljust(NODE_LEN, b"\0")[:NODE_LEN]
    header += struct.pack("<qIB3x", time.monotonic_ns(), zlib.crc32(name.encode("ascii")), code)
    return header + struct.pack(FORMATS[code], value).ljust(8, b"\0")


CODES = {"bool": 0, "u8": 1, "u16": 2, "u32": 3, "u64": 4, "i8": 5, "i16": 6, "i32": 7, "i64": 8, "f32": 9, "f64": 10}


def listed(path):
    """What ctrlgen listed for a node: its commands service's address and port, and each command's type and, for an enum, its members."""
    with open(path) as f:
        lines = f.read().splitlines()[1:]
    address, _, port = lines[0].split()[1].partition(":")
    commands = {}
    for line in lines[1:]:
        name, type_name, *members = line.split()
        commands[name] = (type_name, members or None)
    return (address, int(port)), commands


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    parser = argparse.ArgumentParser(description="send commands to a node of a Control model")
    parser.add_argument("node", help="the node the commands are for")
    parser.add_argument("commands", nargs="+", metavar="Name=value", help="a command and its value")
    parser.add_argument("-n", "--namespace", default="demo", help="the namespace ctrlgen generated the vehicle into: demo, or falcon")
    parser.add_argument("--gen", help="the folder ctrlgen generated that namespace into; build/gen/<namespace> when left out")
    args = parser.parse_args()
    if args.gen is None:
        args.gen = os.path.join(here, "..", "build", "gen", args.namespace)

    try:
        endpoint, commands = listed(os.path.join(args.gen, args.node, "node_commands.txt"))
    except FileNotFoundError:
        sys.exit(f"{args.node} takes no commands: ctrlgen listed none for it in {args.gen}")

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    if 224 <= int(endpoint[0].split(".")[0]) <= 239:
        interface = os.environ.get("CONTROL_MULTICAST_IF") or "127.0.0.1"
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(interface))
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, int(os.environ.get("CONTROL_MULTICAST_TTL") or 0))
    for item in args.commands:
        name, _, text = item.partition("=")
        if name not in commands:
            sys.exit(f"{args.node} takes no command '{name}'")
        type_name, members = commands[name]
        value = value_of(text, CODES[type_name], members)
        sock.sendto(frame(args.node, name, CODES[type_name], value), endpoint)
        print(f"{args.node}: {name} = {members[value] if members else value} ({type_name}) -> {endpoint[0]}:{endpoint[1]}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
