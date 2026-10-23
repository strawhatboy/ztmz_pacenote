#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/kt-proton}"
source "$repo_root/build/dotnet-env.sh"
dotnet="${DOTNET:-dotnet}"
bash "$repo_root/tools/KtProtonRelay/build-bridges.sh" "$output"
"$dotnet" publish "$repo_root/tools/KtProtonRelay/KtProtonRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output/relay" \
    --disable-build-servers -m:1
echo "Shared WRC7/WRC9/WRC Generations Proton bundle ready: $output"
