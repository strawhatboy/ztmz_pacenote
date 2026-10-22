#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
output="${1:-$repo_root/artifacts/wrc7-proton}"
dotnet="${DOTNET:-dotnet}"
bash "$repo_root/tools/Wrc7Probe/build-live.sh" "$output"
"$dotnet" publish "$repo_root/tools/Wrc7ProtonRelay/Wrc7ProtonRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output/relay" \
    --disable-build-servers -m:1
echo "WRC7 Proton bundle ready: $output"
