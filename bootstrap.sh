#!/bin/bash
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="https://github.com/toddsharpe/Control"
rid="linux-$(case "$(uname -m)" in aarch64 | arm64) echo arm64 ;; *) echo x64 ;; esac)"
dest="$root/build/release/$rid"

latest="$(curl -fsSLI -o /dev/null -w '%{url_effective}' "$repo/releases/latest")"
tag="${latest##*/}"
case "$tag" in
	v*) ;;
	*)
		echo "no release of ctrlgen at $repo/releases" >&2
		exit 1
		;;
esac

asset="ctrlgen-$tag-$rid.tar.xz"
mkdir -p "$dest"
work="$(mktemp -d "$dest/.fetch.XXXXXX")"
trap 'rm -rf "$work"' EXIT

curl -fsSL -o "$work/SHA256SUMS" "$repo/releases/download/$tag/SHA256SUMS"
sum="$(grep "  $asset\$" "$work/SHA256SUMS" || true)"
if [ -z "$sum" ]; then
	echo "ctrlgen $tag has no $rid build; build it from source with the .NET 11 SDK instead" >&2
	exit 1
fi
if [ -x "$dest/ctrlgen" ] && [ -f "$dest/SHA256SUMS" ] && grep -qxF "$sum" "$dest/SHA256SUMS"; then
	echo "ctrlgen $tag already in build/release/$rid"
	exit 0
fi

echo "Fetching ctrlgen $tag"
curl -fsSL -o "$work/$asset" "$repo/releases/download/$tag/$asset"
(cd "$work" && echo "$sum" | sha256sum -c --quiet -)
tar -xJmf "$work/$asset" -C "$work" ctrlgen
mv -f "$work/ctrlgen" "$dest/ctrlgen"
mv -f "$work/SHA256SUMS" "$dest/SHA256SUMS"
echo "ctrlgen $("$dest/ctrlgen" --version) in build/release/$rid; the builds use it until tools/scripts/publish.sh builds one from source in its place"
