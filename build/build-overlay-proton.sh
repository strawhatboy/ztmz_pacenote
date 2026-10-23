#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/overlay-proton}"
if [[ -z "${DOTNET:-}" ]] && ! command -v dotnet >/dev/null && [[ -x "$repo_root/artifacts/tooling/dotnet/dotnet" ]]; then
    export DOTNET="$repo_root/artifacts/tooling/dotnet/dotnet"
    export DOTNET_CLI_HOME="$repo_root/artifacts/tooling/dotnet-home"
    export NUGET_PACKAGES="$repo_root/artifacts/tooling/nuget"
fi
bash "$repo_root/build/build-native-dashboard-proton.sh"
"${DOTNET:-dotnet}" publish "$repo_root/tools/ProtonOverlayRelay/ProtonOverlayRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output" --disable-build-servers -m:1
cp -- "$repo_root/artifacts/native-dashboard-proton/cmake/ztmz_dashboard_overlay.dll" "$output/"
cp -a -- "$repo_root/artifacts/native-dashboard-proton/cmake/fonts" "$output/"
cp -a -- "$repo_root/artifacts/native-dashboard-proton/cmake/licenses" "$output/"
echo "Proton in-game dashboard bundle ready: $output"
