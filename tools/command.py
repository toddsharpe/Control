#!/usr/bin/env python3
"""Send a node commands: Nighthawk's command frame, one per datagram, typed and addressed by the model ctrlgen resolved.

  python3 tools/command.py fc1 Cmd.Arm=1                     the demo's flight computer armed
  python3 tools/command.py fc1 Cmd.Delay=1.5 Cmd.Arm=true    two datagrams, in the order given
  python3 tools/command.py pyro1 Cmd.Arm=0                   the pyro board disarmed

Frame, little-endian: type u8 (2) | node[7] | timestamp i64 | crc32(name) u32 | TypeCode u8 | pad[3] | value[8].

An enum command takes a member's name, or its ordinal, and travels as its u32 ordinal, as a field does.

Each goes to the node's commands service from model.json. A multicast service is sent on CONTROL_MULTICAST_IF
(127.0.0.1 when unset) with a TTL of CONTROL_MULTICAST_TTL (0 when unset), as the nodes join it, so by default
nothing leaves the host.
"""
import argparse
import json
import os
import socket
import struct
import sys
import time
import zlib

FRAME_COMMAND = 2
NODE_LEN = 7

# How each TypeCode packs, in Nighthawk's order; a value narrower than eight bytes leaves the rest zero.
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


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    parser = argparse.ArgumentParser(description="send commands to a node of a Control model")
    parser.add_argument("node", help="the node the commands are for")
    parser.add_argument("commands", nargs="+", metavar="Name=value", help="a command and its value")
    parser.add_argument("--model", default=os.path.join(here, "..", "build", "gen", "demo", "model.json"), help="the model.json ctrlgen wrote")
    args = parser.parse_args()

    with open(args.model) as f:
        model = json.load(f)
    node = next((n for n in model["nodes"] if n["name"] == args.node), None)
    if node is None:
        sys.exit(f"no node '{args.node}' in {args.model}; it has {', '.join(n['name'] for n in model['nodes'])}")

    commands = {c["name"]: c for c in node["commands"]}
    service = next((s for s in model["services"] if s["name"] == node["command_service"]), None)
    if service is None:
        sys.exit(f"{args.node} takes no commands, so it listens on no commands service")

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    if service["multicast"]:
        interface = os.environ.get("CONTROL_MULTICAST_IF") or "127.0.0.1"
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, socket.inet_aton(interface))
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, int(os.environ.get("CONTROL_MULTICAST_TTL") or 0))
    endpoint = (service["address"], service["port"])
    for item in args.commands:
        name, _, text = item.partition("=")
        command = commands.get(name)
        if command is None:
            sys.exit(f"{args.node} takes no command '{name}'; it takes {', '.join(commands) or 'none'}")
        value = value_of(text, command["code"], command.get("members"))
        sock.sendto(frame(args.node, name, command["code"], value), endpoint)
        print(f"{args.node}: {name} = {value} ({command['type']}) -> {service['name']} {endpoint[0]}:{endpoint[1]}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
