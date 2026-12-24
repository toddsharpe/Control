#!/bin/bash
#
# Publishes ctrlgen natively, ahead of time and as small as it goes, to build/publish/<runtime>/ctrlgen, one executable that needs no .NET.
#
# Usage: tools/scripts/publish.sh [runtime] [version], linux-x64 and 0.0.0 by default; a release passes its tag's version.
#
# NativeAOT compiles for the platform it runs on, with that platform's linker: clang and zlib's headers on Linux, Xcode on macOS, MSVC on Windows.
# A publish needs an SDK that fetches the native compiler, as Microsoft's does; a distribution's source-built SDK builds the project and its tests, but not a vehicle.
#
# The platforms' Makefiles run it whenever ctrlgen's sources change, before they generate a vehicle with what it publishes, unless ./bootstrap.sh fetched a release into build/release/<runtime>, which they use instead. They run it with only PATH and HOME, since make exports MAKEFLAGS and whatever its caller set, which MSBuild would take as properties of its own.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
runtime="${1:-linux-x64}"
version="${2:-0.0.0}"

sdk="$(sed -n 's:.*<TargetFramework>net\([0-9]*\)\..*:\1:p' "$root/tools/ctrlgen/ctrlgen.csproj")"
if ! { command -v dotnet > /dev/null && dotnet --list-sdks | awk -F. -v sdk="$sdk" '$1 >= sdk { found = 1 } END { exit !found }'; }; then
	echo "no .NET $sdk SDK to build ctrlgen with: install it, or run ./bootstrap.sh to fetch the latest release" >&2
	exit 1
fi

DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
	dotnet publish "$root/tools/ctrlgen/ctrlgen.csproj" -c Release -r "$runtime" -p:PublishAot=true -p:Version="$version" \
	-o "$root/build/publish/$runtime" --nologo -v q
echo "ctrlgen $version: build/publish/$runtime"
