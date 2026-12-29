#!/bin/bash
set -euo pipefail
export OPENSSL_FORCE_FIPS_MODE=0
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
rid="linux-$(case "$(uname -m)" in aarch64 | arm64) echo arm64 ;; *) echo x64 ;; esac)"
ctrlgen="$root/build/release/$rid/ctrlgen"
if [ ! -x "$ctrlgen" ] || [ ! -f "$root/build/release/$rid/SHA256SUMS" ]; then
	"$root/tools/scripts/publish.sh" "$rid"
fi
singles="$root/src/nighthawk/singles"
out="$root/build/gen"
"$ctrlgen" "$singles/bench_svc.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_const.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/units_type.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fin_mode_enum.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/Servo_block.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_alarms.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/sweep_sm.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_commands.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_tm_telem.yaml" -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_to_gnc_share.yaml" --service fins2_to_gnc2 --side tx -n nighthawk -o "$out"
"$ctrlgen" "$singles/fins_to_gnc_share.yaml" --service fins1_to_gnc1 --side rx -n nighthawk -o "$out"
