#!/usr/bin/env python3
"""Send a node commands: a command frame per datagram, typed and addressed by what ctrlgen listed for the node.

  python3 tools/command.py pyro1 cmd.arm=1                                            the demo's pyro board armed
  python3 tools/command.py -n falcon pad1 cmd.start=1                                 the Falcon 9's countdown started
  python3 tools/command.py -n falcon m5 cmd.run_operator=false cmd.run_override=true  two datagrams, in the order given
  python3 tools/command.py -n falcon s1_fc alarm.engine_out_inhibit=true              an alarm inhibited

Frame, 40 bytes, little-endian: magic "NMP1" | type u16 (2) | node id u16 | timestamp i64 | serial u32 | sequence u16 | TypeCode u8 | pad[1] |
hash u64 | value[8]. The hash is the first eight bytes of the MD5 of the command's name, and the node's id is its place in the model's node_id
enum, read from the node_ids.txt ctrlgen wrote.

An enum command takes a member's name, or its ordinal, and travels as its u32 ordinal, as a field does.

Each goes to the node's commands service, read with each command's type from the node's node_commands.txt. A multicast service is sent on CONTROL_MULTICAST_IF
(127.0.0.1 when unset) with a TTL of CONTROL_MULTICAST_TTL (0 when unset), as the nodes join it, so by default
nothing leaves the host.

Every command is read before the first is sent, so one that the node does not take, or a value that is not of its type, sends none of them.
"""
import argparse
import hashlib
import os
import socket
import struct
import sys
import time

MAGIC = b"NMP1"
FRAME_COMMAND = 2

# The vehicle's serial, which every frame carries.
SERIAL = 1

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
    try:
        return float(text) if code >= 9 else int(text, 0)
    except ValueError:
        raise ValueError(f"'{text}' is not a {'number' if code >= 9 else 'whole number'}") from None


def frame(node, name, code, value, sequence=0):
    """One command frame for the node of an id, stamped with the monotonic clock the demo's nodes run on."""
    hashed = int.from_bytes(hashlib.md5(name.encode("ascii")).digest()[:8], "little")
    header = struct.pack("<4sHHqIHBxQ", MAGIC, FRAME_COMMAND, node, time.monotonic_ns(), SERIAL, sequence & 0xffff, code, hashed)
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


def node_ids(gen):
    """Each node's id by its name, as ctrlgen listed the model's node_id enum in the folder it generated a namespace into."""
    with open(os.path.join(gen, "node_ids.txt")) as f:
        return {name: int(number) for number, name in (line.split() for line in f.read().splitlines()[1:])}


def interface():
    """The interface multicast leaves and arrives on, as the nodes take it: CONTROL_MULTICAST_IF's IPv4 address, the loopback's when unset."""
    named = os.environ.get("CONTROL_MULTICAST_IF") or "127.0.0.1"
    try:
        return socket.inet_pton(socket.AF_INET, named)
    except OSError:
        sys.exit(f"CONTROL_MULTICAST_IF: '{named}' is not an interface's IPv4 address")


def hops():
    """The TTL multicast is sent with: CONTROL_MULTICAST_TTL, 0 when unset."""
    named = os.environ.get("CONTROL_MULTICAST_TTL") or "0"
    if not named.isdigit() or int(named) > 255:
        sys.exit(f"CONTROL_MULTICAST_TTL: '{named}' is not a TTL, a whole number up to 255")
    return int(named)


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
    try:
        node = node_ids(args.gen)[args.node]
    except (FileNotFoundError, KeyError):
        sys.exit(f"{args.node} has no id: ctrlgen listed none for it in {os.path.join(args.gen, 'node_ids.txt')}")

    frames = []
    for item in args.commands:
        name, equals, text = item.partition("=")
        if not equals:
            sys.exit(f"'{item}' is not a command and its value, as cmd.arm=1")
        if name not in commands:
            sys.exit(f"{args.node} takes no command '{name}'")
        type_name, members = commands[name]
        try:
            value = value_of(text, CODES[type_name], members)
            frames.append((name, type_name, members[value] if members else value, frame(node, name, CODES[type_name], value, len(frames))))
        except ValueError as error:
            sys.exit(f"{name}: {error}")
        except (OverflowError, struct.error):
            sys.exit(f"{name}: '{text}' does not fit a {type_name}")

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        if 224 <= int(endpoint[0].split(".")[0]) <= 239:
            sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, interface())
            sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, hops())
        for name, type_name, value, data in frames:
            sock.sendto(data, endpoint)
            print(f"{args.node}: {name} = {value} ({type_name}) -> {endpoint[0]}:{endpoint[1]}")
    except OSError as error:
        sys.exit(f"cannot send to {endpoint[0]}:{endpoint[1]}: {error.strerror}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
