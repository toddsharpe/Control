#!/bin/bash
#
# Runs every test: the generator's own, then a full build, the C++ tests, and the demo's flight against its transcript.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

dotnet test tools/ctrlgen.tests/ctrlgen.tests.csproj -c Release --nologo
./build.sh all tests
build/exe/Linux/Tests/Tests

build/exe/Linux/Demo/Demo > build/sim.txt
if diff -u src_demo/sim/sim.txt build/sim.txt; then
	echo "demo: the flight matches src_demo/sim/sim.txt"
else
	echo "demo: the flight differs from src_demo/sim/sim.txt" >&2
	exit 1
fi
