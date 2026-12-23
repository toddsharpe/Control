#!/bin/bash
#
# Builds the nighthawk rocket: ctrlgen first, then every node as a Linux program with src/platform/linux/Makefile, into build/exe/nighthawk.
#
# Usage: ./build_rocket.sh, or ./build_rocket.sh clean
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
make --no-print-directory -C "$root/src/platform/linux" -j"$(nproc)" "$@"
