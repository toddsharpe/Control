#!/bin/bash
#
# Generates one model's C++ into build/gen, building ctlgen first when its sources are newer than the last build.
#
# Usage: tools/scripts/generate.sh <configs-dir> <namespace>
#
# Exes build at once, so the build and the run hold a lock: one exe builds ctlgen while the others wait for it.
#
# UBuild exports OutDir and the toolchain's properties to its steps, which MSBuild would take as its own, so dotnet builds in a clean environment.
#
# A compiler server dotnet leaves running would inherit the lock and hold it forever, so dotnet runs with no build servers and the lock's descriptor closed.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
model="$1"
namespace="$2"
tool="$root/build/tools/ctlgen"

mkdir -p "$root/build/tools"
exec 9>"$root/build/tools/.lock"
flock 9

if [ ! -f "$tool/ctlgen.dll" ] || [ -n "$(find "$root/tools/ctlgen" "$root/tools/Directory.Build.props" -newer "$tool/ctlgen.dll" \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' \) | head -1)" ]; then
	env -i PATH="$PATH" HOME="$HOME" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
		dotnet build "$root/tools/ctlgen/ctlgen.csproj" -c Release -o "$tool" --nologo -v q --disable-build-servers 9>&-
fi

cd "$root"
dotnet "$tool/ctlgen.dll" "$model" -o build/gen -n "$namespace" 9>&-
