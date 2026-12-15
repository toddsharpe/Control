#!/bin/bash
#
# Flies the demo as its vehicle's nodes, each its own exe over UDP, commanding them with command.py as an operator would.
#
# Usage: tools/scripts/demo_udp.sh [seconds] [--decode]
#
# The nodes are the ones the rocket manifest lists, each built by make as build/exe/demo/<node>; they run for the seconds given, 70 when left out, which covers the countdown and the flight.
#
# With --decode, decode.py joins the telem_general group, which no node of the model hears, and prints fc1's telemetry from its schema alone.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
seconds="${1:-70}"
pids=()

cleanup() {
	for pid in "${pids[@]}"; do
		kill "$pid" 2>/dev/null || true
	done
}
trap cleanup EXIT

if [ "${2:-}" = "--decode" ]; then
	python3 "$root/tools/decode.py" --node fc1 --frames 5 &
	pids+=($!)
fi
nodes=("$root"/build/exe/demo/*)
if [ ! -x "${nodes[0]}" ]; then
	echo "no node programs in build/exe/demo; run ./build.sh" >&2
	exit 1
fi
for node in "${nodes[@]}"; do
	"$node" &
	pids+=($!)
done

sleep 1
python3 "$root/tools/command.py" pyro1 cmd.arm=1
python3 "$root/tools/command.py" pad1 cmd.arm=1
sleep 1
python3 "$root/tools/command.py" pad1 cmd.launch=1

sleep "$seconds"
