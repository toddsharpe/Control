#!/bin/bash
#
# Builds the vehicle with the demo's Makefile, src_demo/Makefile: ctrlgen first, then the demo and an exe per node, in parallel.
#
# Usage: ./build.sh [whatever make takes], as ./build.sh tests for the C++ tests, ./build.sh clean or ./build.sh CXX=clang++

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

make --no-print-directory -C "$root/src_demo" -j"$(nproc)" "$@"
