#!/bin/bash
#
# Builds Control with UBuild: every exe by default, or whatever arguments UBuild build takes.
#
# UBUILD wins when set, then a UBuild checkout's Release build beside this one, then a release fetched into build/.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
version="v1.0.4"

if [ -z "${UBUILD:-}" ]; then
	sibling="$root/../UBuild/Src/UBuild/bin/Release/net9.0/UBuild"
	if [ -x "$sibling" ]; then
		UBUILD="$sibling"
	else
		UBUILD="$root/build/toolchain/ubuild/UBuild"
		if [ ! -x "$UBUILD" ]; then
			mkdir -p "$root/build/toolchain/ubuild"
			curl -sSL "https://github.com/toddsharpe/UBuild/releases/download/$version/ubuild-$version-linux-x64.tar.gz" | tar -xz -C "$root/build/toolchain/ubuild"
		fi
	fi
fi

cd "$root"

# The vehicle's exes come from its manifest, so the model is generated first and tools/manifest.py writes a recipe per node.
tools/scripts/generate.sh demo/configs/Rocket_manifest.yaml Demo
python3 tools/manifest.py

"$UBUILD" build "$@"
