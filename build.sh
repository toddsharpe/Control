#!/bin/bash
#
# Builds each vehicle with its own Makefile, src_demo/Makefile then src_falcon/Makefile: ctrlgen first, then an exe per node, in parallel.
#
# Usage: ./build.sh [whatever make takes], as ./build.sh clean or ./build.sh CXX=clang++

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

for vehicle in src_demo src_falcon; do
	make --no-print-directory -C "$root/$vehicle" -j"$(nproc)" "$@"
done
