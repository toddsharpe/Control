#!/bin/bash
#
# Flies the demo as a process per node over UDP, commanding it with command.py as an operator would.
#
# Usage: tools/scripts/demo_udp.sh [seconds] [--decode]
#
# With --decode, decode.py joins the Telemetry group beside the ground and prints fc's telemetry from its schema alone.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
seconds="${1:-50}"
demo="$root/build/exe/Linux/Demo/Demo"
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
fi
"$demo" ground "$seconds" &
pids+=($!)
"$demo" pyro "$seconds" &
pids+=($!)
"$demo" motor1 "$seconds" &
pids+=($!)
"$demo" motor2 "$seconds" &
pids+=($!)
"$demo" fc "$seconds" &
pids+=($!)

sleep 1
python3 "$root/tools/command.py" pyro Cmd.Arm=1
python3 "$root/tools/command.py" fc Cmd.Arm=1
sleep 1
python3 "$root/tools/command.py" fc Cmd.Launch=1

wait "${pids[@]}"
