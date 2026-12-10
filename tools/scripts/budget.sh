#!/bin/bash
#
# Works out the link budget of each service whose entry names a limit, from a vehicle's manifest, a node's file or a telemetry or share alone, printing it and keeping it in build/budget/<file>.txt; fails when a service is past its limit.
#
# Usage: tools/scripts/budget.sh <manifest, node, telemetry or share file, relative to the root or absolute>
#
# The demo's Makefile runs it on the vehicle's manifest whenever the model changes.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
file="$1"

mkdir -p "$root/build/budget"
"$root/tools/scripts/ctrlgen.sh" --budget "$file" | tee "$root/build/budget/$(basename "$file" .yaml).txt"
