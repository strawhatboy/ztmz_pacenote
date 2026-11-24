#!/usr/bin/env bash
# Shared Linux application publish, used by developer builds and AppImage packaging.
set -euo pipefail
# NuGet project references must use the same physical path as MSBuild, even
# when the checkout is reached through a symlink.
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
source "$repo_root/build/dotnet-env.sh"
dotnet="${DOTNET:-dotnet}"
output="${1:?Usage: publish-linux-avalonia.sh OUTPUT}"
publish_args=()
verify_args=()
if [[ "${ZTMZ_AVALONIA_NATIVEAOT:-0}" == 1 ]]; then
    publish_args+=("-p:PublishProfile=NativeAot")
    verify_args+=(--native-aot)
fi
bundle_root="${ZTMZ_LINUX_BUNDLE_ROOT:-$repo_root/artifacts}"
configuration="${ZTMZ_BUILD_CONFIGURATION:-Release}"
acr="${ZTMZ_ACR_BRIDGE_SOURCE:-$bundle_root/acr-proton}"
kt="${ZTMZ_KT_BRIDGE_SOURCE:-$bundle_root/kt-proton}"
if [[ -z "${ZTMZ_ACR_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/tools/ACRPacenoteTrace/build-internal.sh" "$acr"
fi
acr_relay="${ZTMZ_ACR_RELAY_SOURCE:-$bundle_root/acr-reader-proton}"
if [[ -z "${ZTMZ_ACR_RELAY_SOURCE:-}" ]]; then
    ZTMZ_ACR_BRIDGE_SOURCE="$acr" bash "$repo_root/build/build-acr-proton.sh" "$acr_relay"
fi
if [[ -z "${ZTMZ_KT_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/build/build-kt-proton.sh" "$kt"
fi
dr2="${ZTMZ_DR2_BRIDGE_SOURCE:-$bundle_root/dr2-proton}"
if [[ -z "${ZTMZ_DR2_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/build/build-dr2-proton.sh" "$dr2"
fi
overlay="${ZTMZ_OVERLAY_BRIDGE_SOURCE:-$bundle_root/overlay-proton}"
if [[ -z "${ZTMZ_OVERLAY_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/build/build-overlay-proton.sh" "$overlay"
fi
"$dotnet" publish "$repo_root/src/ZTMZ.PacenoteTool.Avalonia/ZTMZ.PacenoteTool.Avalonia.csproj" \
    -c "$configuration" -r linux-x64 --self-contained true -o "$output" \
    "-p:AcrBridgePrebuiltDirectory=$acr" "-p:AcrProtonBundleDirectory=$acr_relay" "-p:KtProtonBundleDirectory=$kt" "-p:Dr2ProtonBundleDirectory=$dr2" \
    "-p:ProtonOverlayBundleDirectory=$overlay" --disable-build-servers -m:1 "${publish_args[@]}"
python3 "$repo_root/build/stage-default-profiles.py" "$output/resources/profiles/default"
python3 "$repo_root/build/verify-linux-payload.py" "$output" "${verify_args[@]}"
echo "Run: $output/com.ztmz.PacenoteTool"
