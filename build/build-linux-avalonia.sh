#!/usr/bin/env bash
# Developer publish; unlike the release AppImage, this does not require an installed co-driver.
set -euo pipefail
# NuGet project references must use the same physical path as MSBuild, even
# when the checkout is reached through a symlink.
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
if [[ -z "${DOTNET:-}" ]] && ! command -v dotnet >/dev/null && [[ -x "$repo_root/artifacts/tooling/dotnet/dotnet" ]]; then
    export DOTNET="$repo_root/artifacts/tooling/dotnet/dotnet"
    export DOTNET_CLI_HOME="$repo_root/artifacts/tooling/dotnet-home"
    export NUGET_PACKAGES="$repo_root/artifacts/tooling/nuget"
fi
dotnet="${DOTNET:-dotnet}"
output="${ZTMZ_AVALONIA_OUTPUT:-$repo_root/artifacts/avalonia-linux}"
acr="${ZTMZ_ACR_BRIDGE_SOURCE:-$repo_root/artifacts/acr-proton}"
wrc7="$repo_root/artifacts/wrc7-proton"
if [[ -z "${ZTMZ_ACR_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/tools/ACRPacenoteTrace/build-internal.sh" "$acr"
fi
bash "$repo_root/build/build-wrc7-proton.sh" "$wrc7"
"$dotnet" publish "$repo_root/src/ZTMZ.PacenoteTool.Avalonia/ZTMZ.PacenoteTool.Avalonia.csproj" \
    -c Release -r linux-x64 --self-contained true -o "$output" \
    "-p:AcrBridgePrebuiltDirectory=$acr" "-p:Wrc7BridgePrebuiltDirectory=$wrc7" \
    --disable-build-servers -m:1
for required in com.ztmz.PacenoteTool games/ZTMZ.PacenoteTool.KT.dll games/WRC7Bridge/Wrc7BridgeAbsolute.dll \
    games/WRC7Bridge/Wrc7BridgeAbsoluteInject.exe games/WRC7Bridge/relay/ZTMZ.Wrc7.ProtonRelay.exe resources/data.zdb; do
    [[ -f "$output/$required" ]] || { echo "Missing publish payload: $required" >&2; exit 1; }
done
echo "Run: $output/com.ztmz.PacenoteTool"
