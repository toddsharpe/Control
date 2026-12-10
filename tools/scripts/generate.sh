#!/bin/bash
#
# Generates one model's C++ into build/gen, through ctrlgen.sh, which builds ctrlgen first when its sources are newer than the last build.
#
# Usage: tools/scripts/generate.sh <manifest> <namespace>, the root namespace of the generated code, which writes build/gen/<namespace, lowercased>

set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
manifest="${1:?usage: generate.sh <manifest> <namespace>}"
namespace="${2:?usage: generate.sh <manifest> <namespace>}"

"$root/tools/scripts/ctrlgen.sh" "$manifest" -o build/gen -n "$namespace"
