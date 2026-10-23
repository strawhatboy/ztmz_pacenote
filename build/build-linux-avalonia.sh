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
kt="$repo_root/artifacts/kt-proton"
if [[ -z "${ZTMZ_ACR_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/tools/ACRPacenoteTrace/build-internal.sh" "$acr"
fi
acr_relay="${ZTMZ_ACR_RELAY_SOURCE:-$repo_root/artifacts/acr-reader-proton}"
if [[ -z "${ZTMZ_ACR_RELAY_SOURCE:-}" ]]; then
    ZTMZ_ACR_BRIDGE_SOURCE="$acr" bash "$repo_root/build/build-acr-proton.sh" "$acr_relay"
fi
bash "$repo_root/build/build-kt-proton.sh" "$kt"
dr2="${ZTMZ_DR2_BRIDGE_SOURCE:-$repo_root/artifacts/dr2-proton}"
if [[ -z "${ZTMZ_DR2_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/build/build-dr2-proton.sh" "$dr2"
fi
overlay="${ZTMZ_OVERLAY_BRIDGE_SOURCE:-$repo_root/artifacts/overlay-proton}"
if [[ -z "${ZTMZ_OVERLAY_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/build/build-overlay-proton.sh" "$overlay"
fi
"$dotnet" publish "$repo_root/src/ZTMZ.PacenoteTool.Avalonia/ZTMZ.PacenoteTool.Avalonia.csproj" \
    -c Release -r linux-x64 --self-contained true -o "$output" \
    "-p:AcrBridgePrebuiltDirectory=$acr" "-p:AcrProtonBundleDirectory=$acr_relay" "-p:KtProtonBundleDirectory=$kt" "-p:Dr2ProtonBundleDirectory=$dr2" \
    "-p:ProtonOverlayBundleDirectory=$overlay" --disable-build-servers -m:1
python3 "$repo_root/build/stage-default-profiles.py" "$output/resources/profiles/default"
for required in games/ACRProton/ZTMZ.Acr.ProtonRelay.exe games/ACRProton/ZTMZ.PacenoteTool.AC.dll \
    games/ACRProton/ACRExperimentalBridge/ACRFmodLivePacenoteBridge.dll com.ztmz.PacenoteTool games/ZTMZ.PacenoteTool.KT.dll resources/data.zdb \
    native-dashboard/proton/ZTMZ.Overlay.ProtonRelay.exe native-dashboard/proton/ztmz_dashboard_overlay.dll \
    games/KTProton/WRC7Bridge/Wrc7BridgeAbsolute.dll games/KTProton/WRC7Bridge/Wrc7BridgeAbsoluteInject.exe \
    games/KTProton/WRC9Bridge/Wrc9Bridge.dll games/KTProton/WRC9Bridge/Wrc9BridgeInject.exe \
    games/KTProton/WRCGBridge/WrcGenerationsBridge.dll games/KTProton/WRCGBridge/WrcGenerationsBridgeInject.exe \
    games/KTProton/relay/ZTMZ.Kt.ProtonRelay.exe games/DR2Proton/ZTMZ.Dr2.ProtonRelay.exe; do
    [[ -f "$output/$required" ]] || { echo "Missing publish payload: $required" >&2; exit 1; }
done
echo "Run: $output/com.ztmz.PacenoteTool"
