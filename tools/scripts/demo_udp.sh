#!/bin/bash
#
# Flies the demo as three processes over UDP on 127.0.0.1, commanding it with command.py as an operator would.
#
# Usage: tools/scripts/demo_udp.sh [seconds] [--decode]
#
# With --decode, decode.py takes the ground's port in place of the ground and prints fc's telemetry from its schema alone.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
seconds="${1:-55}"
demo="$root/build/exe/Demo/Demo"
pids=()

cleanup() {
	for pid in "${pids[@]}"; do
		kill "$pid" 2>/dev/null || true
	done
}
trap cleanup EXIT

if [ "${2:-}" = "--decode" ]; then
	python3 "$root/tools/decode.py" --node fc --frames 5 &
	pids+=($!)
else
	"$demo" udp ground "$seconds" &
	pids+=($!)
fi
"$demo" udp pyro "$seconds" &
pids+=($!)
"$demo" udp fc "$seconds" &
pids+=($!)

sleep 1
python3 "$root/tools/command.py" fc Cmd.Delay=1.5
python3 "$root/tools/command.py" pyro Cmd.Arm=1
python3 "$root/tools/command.py" fc Cmd.Arm=1

wait "${pids[@]}"
