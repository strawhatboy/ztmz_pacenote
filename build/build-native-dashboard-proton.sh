#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
output="${1:-$repo_root/artifacts/native-dashboard-proton}"
mkdir -p -- "$output"
output="$(cd -- "$output" && pwd -P)"
cmake="${CMAKE:-cmake}"
if ! command -v "$cmake" >/dev/null 2>&1 && [[ -x "$repo_root/artifacts/tooling/cmake/cmake/data/bin/cmake" ]]; then
    cmake="$repo_root/artifacts/tooling/cmake/cmake/data/bin/cmake"
fi
for tool in "$cmake" x86_64-w64-mingw32-gcc-posix x86_64-w64-mingw32-g++-posix x86_64-w64-mingw32-windres flock; do
    command -v "$tool" >/dev/null || { echo "Required build tool not found: $tool" >&2; exit 1; }
done
exec 9>"$output/build.lock"
flock 9

# Wine runs only the Windows shader compilers. The output DLL still runs in
# whichever Proton version owns the game; this prefix is never a game prefix.
if [[ -z "${ZTMZ_PROTON_DIR:-}" && -z "${ZTMZ_SHADER_WINE:-}" ]] && ! command -v wine >/dev/null; then
    for candidate in "$HOME/.local/share/Steam/steamapps/common/Proton - Experimental" "$HOME/.steam/steam/steamapps/common/Proton - Experimental"; do
        if [[ -x "$candidate/files/bin/wine" ]]; then export ZTMZ_PROTON_DIR="$candidate"; break; fi
    done
fi
if [[ -n "${ZTMZ_PROTON_DIR:-}" ]]; then
    ZTMZ_SHADER_WINE="$ZTMZ_PROTON_DIR/files/bin/wine"
else
    ZTMZ_SHADER_WINE="${ZTMZ_SHADER_WINE:-wine}"
fi
ZTMZ_SHADER_WINE="$(command -v "$ZTMZ_SHADER_WINE")" || {
    echo 'Install Wine or set ZTMZ_PROTON_DIR to an installed Proton directory.' >&2; exit 1;
}
ZTMZ_SHADER_WINEPREFIX="$output/shader-wine-prefix"
mkdir -p "$ZTMZ_SHADER_WINEPREFIX"
export ZTMZ_SHADER_WINE ZTMZ_SHADER_WINEPREFIX
if [[ -n "${ZTMZ_PROTON_DIR:-}" ]]; then
    # Proton normally supplies these through its launcher. Its standalone Wine
    # loader needs them in the isolated prefix when initializing d3dcompiler.
    vkd3d="$ZTMZ_PROTON_DIR/files/lib/vkd3d/x86_64-windows"
    if [[ -d "$vkd3d" ]]; then
        mkdir -p "$ZTMZ_SHADER_WINEPREFIX/drive_c/windows/system32"
        for dll in "$vkd3d"/*.dll; do
            [[ ! -f "$dll" ]] || cp -f -- "$dll" "$ZTMZ_SHADER_WINEPREFIX/drive_c/windows/system32/"
        done
    fi
fi
"$cmake" -S "$repo_root/src/ZTMZ.PacenoteTool.NativeDashboard" -B "$output/cmake" \
    -C "$repo_root/src/ZTMZ.PacenoteTool.NativeDashboard/cmake/DesktopBackends.cmake" \
    -DCMAKE_SYSTEM_NAME=Windows \
    -DCMAKE_C_COMPILER=x86_64-w64-mingw32-gcc-posix \
    -DCMAKE_CXX_COMPILER=x86_64-w64-mingw32-g++-posix \
    -DCMAKE_RC_COMPILER=x86_64-w64-mingw32-windres \
    "-DCMAKE_CROSSCOMPILING_EMULATOR=/usr/bin/env;bash;$repo_root/build/run-native-shader-tool.sh" \
    -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF \
    -DCMAKE_EXE_LINKER_FLAGS=-static -DCMAKE_SHARED_LINKER_FLAGS=-static
"$cmake" --build "$output/cmake" --target ztmz_dashboard_overlay --parallel "${ZTMZ_BUILD_JOBS:-4}"
echo "Windows x64 multi-API dashboard ready: $output/cmake/ztmz_dashboard_overlay.dll"
echo 'Package with build/build-overlay-proton.sh for Linux Avalonia attachment.'
