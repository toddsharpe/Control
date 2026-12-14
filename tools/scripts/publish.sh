#!/bin/bash
#
# Publishes ctrlgen natively, ahead of time and as small as it goes, to build/publish/<runtime>/ctrlgen, one executable that needs no .NET.
#
# Usage: tools/scripts/publish.sh [runtime] [version], linux-x64 and 0.0.0 by default; a release passes its tag's version.
#
# NativeAOT compiles for the platform it runs on, with that platform's linker: clang and zlib's headers on Linux, Xcode on macOS, MSVC on Windows.
# The project runs as dotnet ctrlgen.dll, so a distribution's source-built SDK builds it; a publish needs an SDK that fetches the native compiler, as Microsoft's does.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
runtime="${1:-linux-x64}"
version="${2:-0.0.0}"

DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 \
	dotnet publish "$root/tools/ctrlgen/ctrlgen.csproj" -c Release -r "$runtime" -p:PublishAot=true -p:Version="$version" \
	-o "$root/build/publish/$runtime" --nologo -v q
echo "ctrlgen $version: build/publish/$runtime"
