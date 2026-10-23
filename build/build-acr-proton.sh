#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/acr-reader-proton}"
if [[ -z "${DOTNET:-}" ]] && ! command -v dotnet >/dev/null && [[ -x "$repo_root/artifacts/tooling/dotnet/dotnet" ]]; then
    export DOTNET="$repo_root/artifacts/tooling/dotnet/dotnet"
    export DOTNET_CLI_HOME="$repo_root/artifacts/tooling/dotnet-home"
    export NUGET_PACKAGES="$repo_root/artifacts/tooling/nuget"
fi
native="${ZTMZ_ACR_BRIDGE_SOURCE:-$repo_root/artifacts/acr-proton}"
if [[ -z "${ZTMZ_ACR_BRIDGE_SOURCE:-}" ]]; then
    bash "$repo_root/tools/ACRPacenoteTrace/build-internal.sh" "$native"
fi
native="$(cd -- "$native" && pwd -P)"
"${DOTNET:-dotnet}" publish "$repo_root/tools/AcrProtonRelay/AcrProtonRelay.csproj" \
    -c Release -r win-x64 --self-contained true -o "$output" \
    "-p:AcrBridgePrebuiltDirectory=$native" -p:NuGetAudit=false --disable-build-servers -m:1
for required in ZTMZ.Acr.ProtonRelay.exe ZTMZ.PacenoteTool.AC.dll coreclr.dll \
    ACRExperimentalBridge/ACRFmodLivePacenoteBridge.dll \
    ACRExperimentalBridge/ACRPacenoteTraceInjector.exe ACRExperimentalBridge/acr-live-bridge.manifest.json; do
    [[ -f "$output/$required" ]] || { echo "Missing ACR relay payload: $required" >&2; exit 1; }
done
echo "Shared Windows ACR reader for Proton ready: $output"
