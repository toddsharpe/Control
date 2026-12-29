#!/bin/bash
#
# Runs the nighthawk rocket's nodes on this computer, each its own program from build/exe/nighthawk/rocket given its node id from build/gen/nighthawk/rocket/node_ids.txt, until Ctrl-C; each line a node prints starts with its name.
#
# Usage: tools/scripts/rocket.sh [--launch] [node...]
#
# Nodes named run alone, as tools/scripts/rocket.sh motor2 to start one again; the others are left as they are.
#
# With --launch, fc1 is sent cmd.launch=true once the nodes are up; without it, launch as an operator would, with tools/command.py fc1 cmd.launch=true.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
exe="$root/build/exe/nighthawk/rocket"
nodes=(pyro1 pyro_co1 fc1 fc_gnc1 motor1 motor2)
launch=false
chosen=()

while [ $# -gt 0 ]; do
	case "$1" in
		--launch)
			launch=true
			;;
		-*)
			echo "usage: $0 [--launch] [node...]" >&2
			exit 2
			;;
		*)
			chosen+=("$1")
			;;
	esac
	shift
done

if [ ${#chosen[@]} -gt 0 ]; then
	nodes=("${chosen[@]}")
fi

declare -A ids
for node in "${nodes[@]}"; do
	if [ ! -x "$exe/$node" ]; then
		echo "no $exe/$node; run ./build_rocket.sh" >&2
		exit 1
	fi
	ids[$node]="$(awk -v node="$node" '$2 == node { print $1 }' "$root/build/gen/nighthawk/rocket/node_ids.txt" 2>/dev/null)"
	if [ -z "${ids[$node]}" ]; then
		echo "no id for $node in build/gen/nighthawk/rocket/node_ids.txt; run ./build_rocket.sh" >&2
		exit 1
	fi
done

pids=()
stop() {
	[ ${#pids[@]} -eq 0 ] || kill "${pids[@]}" 2>/dev/null || true
	wait 2>/dev/null || true
}
trap stop EXIT
trap 'exit 130' INT TERM

for node in "${nodes[@]}"; do
	"$exe/$node" "${ids[$node]}" > >(sed -u "s/^/$node | /") 2>&1 &
	pids+=($!)
done

if $launch; then
	sleep 2
	python3 "$root/tools/command.py" fc1 cmd.launch=true
fi
wait "${pids[@]}"
