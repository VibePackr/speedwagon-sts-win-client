#!/bin/bash
# Optional helper used only by internet links. This does not start a tunnel.
set -euo pipefail
version=2026.12.2
digest=9a01239dc2fbdb1af4b7ea7230db612069ae2e6a2ca4466ee70e18b04b7156e3
root="$HOME/Library/Application Support/SpeedwagonSts/engines/cloudflared-$version"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"
curl --fail --location --silent --show-error --retry 2 --proto '=https' \
    "https://github.com/cloudflare/cloudflared/releases/download/$version/cloudflared-darwin-arm64.tgz" -o release.tar.gz
printf '%s  release.tar.gz\n' "$digest" | shasum -a 256 --check
tar -xzf release.tar.gz
mkdir -p "$root"
install -m 755 cloudflared "$root/cloudflared"
"$root/cloudflared" --version
