#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/kt-proton}"
if [[ -z "${DOTNET:-}" ]] && ! command -v dotnet >/dev/null && [[ -x "$repo_root/artifacts/tooling/dotnet/dotnet" ]]; then
    export DOTNET="$repo_root/artifacts/tooling/dotnet/dotnet"
    export DOTNET_CLI_HOME="$repo_root/artifacts/tooling/dotnet-home"
    export NUGET_PACKAGES="$repo_root/artifacts/tooling/nuget"
fi
dotnet="${DOTNET:-dotnet}"
bash "$repo_root/tools/KtProtonRelay/build-bridges.sh" "$output"
"$dotnet" publish "$repo_root/tools/KtProtonRelay/KtProtonRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output/relay" \
    --disable-build-servers -m:1
echo "Shared WRC7/WRC9/WRC Generations Proton bundle ready: $output"
