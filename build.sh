#!/bin/bash
#
# Builds the demo with its Makefile, src_demo/Makefile: ctrlgen first, then the demo, the tests and an exe per node, in parallel.
#
# Usage: ./build.sh [whatever make takes], as ./build.sh clean or ./build.sh CXX=clang++

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

make --no-print-directory -C "$root/src_demo" -j"$(nproc)" "$@"
