#!/bin/bash
#
# Runs ctrlgen from the repository's root with the arguments given, building it first when its sources are newer than the last build.
#
# Usage: tools/scripts/ctrlgen.sh <ctrlgen's arguments>, a file among them relative to the root or absolute
#
# Building the tests under make -j generates the demo and the test model at once, so the build and the run hold a lock: one builds ctrlgen while the other waits for it.
#
# make exports MAKEFLAGS and whatever its caller set to its steps, which MSBuild would take as properties of its own, so dotnet builds in a clean environment.
#
# A compiler server dotnet leaves running would inherit the lock and hold it forever, so dotnet runs with no build servers and the lock's descriptor closed.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
tool="$root/build/tools/ctrlgen"

mkdir -p "$root/build/tools"
exec 9>"$root/build/tools/.lock"
flock 9

if [ ! -f "$tool/ctrlgen.dll" ] || [ -n "$(find "$root/tools/ctrlgen" "$root/tools/Directory.Build.props" -newer "$tool/ctrlgen.dll" \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' \) | head -1)" ]; then
	env -i PATH="$PATH" HOME="$HOME" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
		dotnet build "$root/tools/ctrlgen/ctrlgen.csproj" -c Release -o "$tool" --nologo -v q --disable-build-servers 9>&-
fi

cd "$root"
dotnet "$tool/ctrlgen.dll" "$@" 9>&-
