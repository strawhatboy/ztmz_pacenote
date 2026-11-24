#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)"
output="${1:?Provide the KT Proton bundle output directory}"
cc="${ZTMZ_MINGW_CC:-x86_64-w64-mingw32-gcc-posix}"
cxx="${ZTMZ_MINGW_CXX:-x86_64-w64-mingw32-g++-posix}"
minhook="$repo_root/tools/ACRPacenoteTrace/third_party/minhook"
for tool in "$cc" "$cxx"; do
    command -v "$tool" >/dev/null || { echo 'Install g++-mingw-w64-x86-64-posix' >&2; exit 69; }
    [[ "$("$tool" -dumpmachine)" == x86_64-w64-mingw32 ]] || exit 64
done
mkdir -p -- "$output"
temporary="$(mktemp -d "$output/.native-build.XXXXXX")"
trap 'rm -rf -- "$temporary"' EXIT
objects=()
for source in buffer hook trampoline hde/hde64; do
    object="$temporary/${source##*/}.o"
    "$cc" -O2 -I "$minhook/include" -c "$minhook/src/$source.c" -o "$object"
    objects+=("$object")
done
flags=(-std=c++20 -D_WIN32_WINNT=0x0A00 -O2 -static -static-libgcc -static-libstdc++)
for game in Wrc7 Wrc9 WrcGenerations; do
    case "$game" in
        Wrc7) executable=WRC7; folder=WRC7Bridge; dll=Wrc7BridgeAbsolute ;;
        Wrc9) executable=WRC9; folder=WRC9Bridge; dll=Wrc9Bridge ;;
        WrcGenerations) executable=WRCG; folder=WRCGBridge; dll=WrcGenerationsBridge ;;
    esac
    source="$repo_root/tools/${game}Probe"
    mkdir -p "$temporary/$folder"
    "$cxx" "${flags[@]}" -I "$minhook/include" -shared "$source/Bridge.cpp" "${objects[@]}" -o "$temporary/$folder/$dll.dll"
    "$cxx" "${flags[@]}" -municode "-DKT_TARGET_EXE=L\"$executable.exe\"" "-DWRCG_DLL_NAME=L\"$dll.dll\"" \
        "$repo_root/tools/WrcGenerationsProbe/Inject.cpp" -o "$temporary/$folder/${dll}Inject.exe"
    if [[ -f "$source/FixedEntryHookTest.cpp" ]]; then
        "$cxx" "${flags[@]}" "$source/FixedEntryHookTest.cpp" -o "$temporary/$folder/${game}FixedEntryHookTest.exe"
    fi
done
# Publish only after all native bridges compile successfully.
for folder in WRC7Bridge WRC9Bridge WRCGBridge; do
    mkdir -p "$output/$folder"
    install -m0755 "$temporary/$folder/"*.dll "$temporary/$folder/"*.exe "$output/$folder/"
    install -m0644 "$minhook/LICENSE.txt" "$output/$folder/MinHook-LICENSE.txt"
done
echo "Windows x64 KT bridges ready: $output"
