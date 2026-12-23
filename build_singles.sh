#!/bin/bash
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
rid="linux-$(case "$(uname -m)" in aarch64 | arm64) echo arm64 ;; *) echo x64 ;; esac)"
"$root/tools/scripts/publish.sh" "$rid"
ctrlgen="$root/build/publish/$rid/ctrlgen"
singles="$root/src/nighthawk/singles"
out="$root/build/singles"
"$ctrlgen" "$singles/bench_svc.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_const.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/units_type.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fin_mode_enum.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/Servo_block.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_alarms.yaml" -n nighthawk -o "$out"
