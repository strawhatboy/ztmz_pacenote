#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/dr2-proton}"
source "$repo_root/build/dotnet-env.sh"
"${DOTNET:-dotnet}" publish "$repo_root/tools/Dr2ProtonRelay/Dr2ProtonRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output" --disable-build-servers -m:1
echo "Read-only DR2 Proton relay ready: $output"
