#!/bin/bash
#
# Flies the demo as its vehicle's nodes, each its own exe over UDP, commanding them with command.py as an operator would.
#
# Usage: tools/scripts/demo_udp.sh [seconds] [--decode]
#
# The nodes are the ones the Rocket manifest lists, each built by ./build.sh as build/exe/Linux/Rocket/<node>/<node>.
#
# With --decode, decode.py joins the telem_general group, which no node of the model hears, and prints fc1's telemetry from its schema alone, and any console frame it hears, as pyro1's igniter fired.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
seconds="${1:-50}"
nodes=$(python3 -c "import json, sys; print(' '.join(json.load(open(sys.argv[1]))['vehicle']['nodes']))" "$root/build/gen/demo/model.json")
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
for node in $nodes; do
	"$root/build/exe/Linux/Rocket/$node/$node" "$seconds" &
	pids+=($!)
done

sleep 1
python3 "$root/tools/command.py" pyro1 Cmd.Arm=1
python3 "$root/tools/command.py" pad1 Cmd.Arm=1
sleep 1
python3 "$root/tools/command.py" pad1 Cmd.Launch=1

wait "${pids[@]}"
