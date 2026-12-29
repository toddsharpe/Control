#!/bin/bash
#
# Builds the nighthawk rocket: ctrlgen first, then every node as a Linux program with src/platform/linux/Makefile, into build/exe/nighthawk/rocket.
#
# Usage: ./build_rocket.sh, or ./build_rocket.sh clean
set -euo pipefail
export OPENSSL_FORCE_FIPS_MODE=0
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
make --no-print-directory -C "$root/src/platform/linux" -j"$(nproc)" "$@"
