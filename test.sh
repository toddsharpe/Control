#!/bin/bash
#
# Runs what CI runs: the generator's tests, then the rocket's nodes built for Linux.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

dotnet test tools/ctrlgen.tests/ctrlgen.tests.csproj -c Release --nologo
make -C src/platform/linux -j"$(nproc)"
