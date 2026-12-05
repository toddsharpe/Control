#!/usr/bin/env python3
"""Send a node commands: Nighthawk's command frame, one per datagram, each typed by the model ctlgen resolved.

  python3 tools/command.py fc Cmd.Arm=1                      the demo's flight computer armed
  python3 tools/command.py fc Cmd.Delay=1.5 Cmd.Arm=true     two datagrams, in the order given
  python3 tools/command.py pyro Cmd.Arm=0                    the pyro board disarmed

Frame, little-endian: type u8 (2) | node[7] | timestamp i64 | crc32(name) u32 | TypeCode u8 | pad[3] | value[8].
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


def value_of(text, code):
    """A command line value read as the type the model gives the command."""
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
    parser.add_argument("--model", default=os.path.join(here, "..", "build", "gen", "demo", "model.json"), help="the model.json ctlgen wrote")
    parser.add_argument("--base-port", type=int, default=47200, help="the port node 0 listens on; node i listens on this plus i")
    args = parser.parse_args()

    with open(args.model) as f:
        model = json.load(f)
    node = next((n for n in model["nodes"] if n["name"] == args.node), None)
    if node is None:
        sys.exit(f"no node '{args.node}' in {args.model}; it has {', '.join(n['name'] for n in model['nodes'])}")

    commands = {c["name"]: c for c in node["commands"]}
    port = args.base_port + node["index"]
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    for item in args.commands:
        name, _, text = item.partition("=")
        command = commands.get(name)
        if command is None:
            sys.exit(f"{args.node} takes no command '{name}'; it takes {', '.join(commands) or 'none'}")
        value = value_of(text, command["code"])
        sock.sendto(frame(args.node, name, command["code"], value), ("127.0.0.1", port))
        print(f"{args.node}: {name} = {value} ({command['type']}) -> 127.0.0.1:{port}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
