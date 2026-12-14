#!/bin/bash
#
# Runs every test: the generator's own, then a full build.

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

dotnet test tools/ctrlgen.tests/ctrlgen.tests.csproj -c Release --nologo
./build.sh
