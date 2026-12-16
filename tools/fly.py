#!/usr/bin/env python3
import argparse
import os
import signal
import socket
import struct
import subprocess
import sys
import time
import zlib

import command
import decode

HERE = os.path.dirname(os.path.abspath(__file__))
TELEMETRY = [("239.255.47.2", 27201), ("239.255.47.3", 27202)]
PAD_COMMANDS = ("239.255.49.1", 27401)
STATES = [("pad1", "countdown.current_state", "pad"), ("s1_fc", "flight.current_state", "stage 1"), ("s2_fc", "flight.current_state", "stage 2"),
          ("s1_afts", "afts.current_state", "stage 1 afts"), ("s2_afts", "afts.current_state", "stage 2 afts")]
FLAGS = ["flag.liftoff", "flag.separated", "flag.fairing", "flag.orbit", "flag.landed", "flag.crashed", "s1.destroyed", "s2.destroyed"]


def listen(group, port):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 1 << 22)
    sock.bind(("", port))
    sock.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, socket.inet_aton(group) + command.interface())
    sock.setblocking(False)
    return sock


class Stream:
    def __init__(self, count):
        self.count = count
        self.fragments = {}
        self.schema = None
        self.layout = None
        self.message = decode.Message()

    def take(self, head, frame):
        payload = self.message.take(head, frame)
        if self.schema is None:
            self.fragments[head.fragment_idx] = head.fragment
            if len(self.fragments) < self.count:
                return None
            text = zlib.decompressobj(-15).decompress(b"".join(self.fragments[i] for i in range(self.count))).decode("ascii")
            self.schema = decode.Schema(text)
            self.layout = self.plan()
        if payload is None:
            return None
        if head.samples > 1:
            payload = self.schema.sample(payload, head.samples, head.samples - 1)
        return self.values(payload)

    def plan(self):
        fields = []
        offset = 0
        for dtype, name in self.schema.devices:
            if dtype == "b":
                continue
            for path, stype in self.schema.slots("", dtype):
                fields.append((name + path, stype, offset))
                offset += self.schema.size(stype)
        bit = 0
        for dtype, name in self.schema.devices:
            if dtype == "b":
                fields.append((name, "b", offset * 8 + bit))
                bit += 1
        return fields

    def values(self, payload):
        out = {}
        for name, stype, at in self.layout:
            if stype == "b":
                out[name] = bool(payload[at // 8] >> at % 8 & 1)
                continue
            while self.schema.decls.get(stype, ("",))[0] == "alias":
                stype = self.schema.decls[stype][1]
            decl = self.schema.decls.get(stype)
            if decl and decl[0] == "enum":
                ordinal = struct.unpack_from("<I", payload, at)[0]
                out[name] = decl[1][ordinal] if ordinal < len(decl[1]) else "?"
            elif stype == "bool":
                out[name] = payload[at] != 0
            else:
                out[name] = struct.unpack_from(decode.FORMAT[stype], payload, at)[0]
        return out


def stop(number, frame):
    sys.exit(128 + number)


def main():
    parser = argparse.ArgumentParser(description="Fly the Falcon 9 demo: start every node in build/exe/falcon, start the pad's countdown, and report the flight from telemetry until stage 1 is down and stage 2 has cut off.")
    parser.add_argument("--exe", default=os.path.join(HERE, "..", "build", "exe", "falcon"), help="the folder of node programs")
    parser.add_argument("--gen", default=os.path.join(HERE, "..", "build", "gen", "falcon"), help="the folder ctrlgen generated the vehicle into, whose node_ids.txt names each node's id")
    parser.add_argument("--timeout", type=float, default=180.0, help="seconds to fly before giving up")
    parser.add_argument("--every", type=float, default=5.0, help="seconds between position reports")
    parser.add_argument("--log", help="a folder for each node's output")
    args = parser.parse_args()

    names = sorted(os.listdir(args.exe)) if os.path.isdir(args.exe) else []
    if not names:
        sys.exit(f"no node programs in {args.exe}; run ./build.sh")
    ids = decode.node_ids(args.gen)
    pad = next((node for node, name in ids.items() if name == "pad1"), None)
    if pad is None:
        sys.exit(f"no id for pad1 in {os.path.join(args.gen, 'node_ids.txt')}; run ./build.sh")
    if args.log:
        os.makedirs(args.log, exist_ok=True)

    interface = command.interface()
    try:
        sockets = [listen(group, port) for group, port in TELEMETRY]
        sender = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sender.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF, interface)
        sender.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 0)
    except OSError as error:
        sys.exit(f"cannot join the telemetry groups on {socket.inet_ntoa(interface)}: {error.strerror}")

    signalled = []
    signal.signal(signal.SIGTERM, lambda number, frame: signalled.append(number))
    signal.signal(signal.SIGHUP, lambda number, frame: signalled.append(number))
    processes = []
    streams = {}
    nodes = {}
    shown = {}
    flags = {}
    start = time.monotonic()
    commanded = 0.0
    report = 0.0
    result = 1
    worst = {}
    ended = None
    try:
        for name in names:
            output = open(os.path.join(args.log, name + ".log"), "w") if args.log else subprocess.DEVNULL
            try:
                processes.append(subprocess.Popen([os.path.join(args.exe, name)], stdout=output, stderr=subprocess.STDOUT))
            except OSError as error:
                sys.exit(f"cannot start {name}: {error.strerror}")
            if signalled:
                sys.exit(128 + signalled[0])
        signal.signal(signal.SIGTERM, stop)
        signal.signal(signal.SIGHUP, stop)
        if signalled:
            sys.exit(128 + signalled[0])
        print(f"started {len(processes)} nodes: {' '.join(names)}")

        while time.monotonic() - start < args.timeout:
            dead = [name for name, process in zip(names, processes) if process.poll() is not None]
            if dead:
                print(f"node exited: {' '.join(dead)}")
                break

            got = False
            for sock in sockets:
                while True:
                    try:
                        frame = sock.recv(65535)
                    except BlockingIOError:
                        break
                    got = True
                    head = decode.header(frame)
                    if head is None:
                        continue
                    key = (head.node, head.hash)
                    if key not in streams:
                        streams[key] = Stream(head.fragment_count)
                    values = streams[key].take(head, frame)
                    if values is not None:
                        nodes.setdefault(ids.get(head.node, str(head.node)), {}).update(values)
            if not got:
                time.sleep(0.005)

            now = time.monotonic() - start
            sim = nodes.get("sim1", {})
            met = sim.get("met", 0.0)
            stamp = f"T+{met:6.2f}" if sim.get("flag.liftoff") else f"  {now:6.2f}"

            for node, field, label in STATES:
                state = nodes.get(node, {}).get(field)
                if state is not None and shown.get((node, field)) != state:
                    shown[(node, field)] = state
                    print(f"{stamp}  {label}: {state}")
            for flag in FLAGS:
                if sim.get(flag) and not flags.get(flag):
                    flags[flag] = True
                    print(f"{stamp}  sim: {flag.split('.')[-1]}  s1 x={sim['s1.x']:.0f} z={sim['s1.z']:.0f} vx={sim['s1.vx']:.1f} vz={sim['s1.vz']:.1f}  s2 x={sim['s2.x']:.0f} z={sim['s2.z']:.0f} vx={sim['s2.vx']:.1f} vz={sim['s2.vz']:.1f}")
            for node, values in nodes.items():
                skipped = values.get("SkippedCycles")
                if skipped:
                    worst[node] = max(worst.get(node, 0), skipped)

            if shown.get(("pad1", "countdown.current_state")) == "Idle" and now - commanded > 1.0 and all(key in shown for key in [("s1_fc", "flight.current_state"), ("s2_fc", "flight.current_state")]):
                sender.sendto(command.frame(pad, "cmd.start", 0, True), PAD_COMMANDS)
                commanded = now

            if sim.get("flag.liftoff") and now - report >= args.every:
                report = now
                print(f"{stamp}  s1 x={sim['s1.x']:7.0f} z={sim['s1.z']:6.0f} vx={sim['s1.vx']:6.1f} vz={sim['s1.vz']:6.1f} pitch={sim['s1.pitch']:6.1f} prop={sim['s1.prop']:6.0f} | s2 x={sim['s2.x']:7.0f} z={sim['s2.z']:6.0f} vx={sim['s2.vx']:6.1f} vz={sim['s2.vz']:5.1f} pitch={sim['s2.pitch']:5.1f} prop={sim['s2.prop']:5.0f}")

            down = sim.get("flag.landed") or sim.get("flag.crashed")
            cutoff = shown.get(("s2_fc", "flight.current_state")) == "Orbit" or sim.get("s2.destroyed")
            if down and cutoff and ended is None:
                ended = now
            if ended is not None and (shown.get(("s1_fc", "flight.current_state")) == "Landed" or now - ended > 2.0):
                print(f"touchdown: {sim['touchdown.speed']:.2f} m/s down, {sim['touchdown.drift']:.2f} m/s across, {sim['touchdown.tilt']:.2f} deg tilt, {sim['s1.x']:.0f} m downrange, {sim['s1.prop']:.0f} kg left, max q {sim['s1.maxq'] / 1000:.1f} kPa")
                print(f"stage 2: vx={sim['s2.vx']:.1f} vz={sim['s2.vz']:.1f} z={sim['s2.z']:.0f}, {sim['s2.prop']:.0f} kg left, {'in orbit' if sim.get('flag.orbit') else 'not in orbit'}")
                result = 0 if sim.get("flag.landed") and sim.get("flag.orbit") else 1
                break
        else:
            print("timed out")
    finally:
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
        signal.signal(signal.SIGHUP, signal.SIG_IGN)
        for process in processes:
            if process.poll() is None:
                process.send_signal(signal.SIGTERM)
        for process in processes:
            try:
                process.wait(timeout=2)
            except subprocess.TimeoutExpired:
                process.kill()
    print("skipped cycles: " + (", ".join(f"{node} {count}" for node, count in sorted(worst.items())) or "none"))
    print("landed and in orbit" if result == 0 else "flight failed")
    return result


if __name__ == "__main__":
    sys.exit(main())
