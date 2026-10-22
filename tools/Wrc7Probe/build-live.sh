#!/usr/bin/env bash
set -euo pipefail
source_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
output="${1:-$source_dir/bin}"
cc="${ZTMZ_MINGW_CC:-x86_64-w64-mingw32-gcc-posix}"
cxx="${ZTMZ_MINGW_CXX:-x86_64-w64-mingw32-g++-posix}"
minhook="$source_dir/../ACRPacenoteTrace/third_party/minhook"
for tool in "$cc" "$cxx"; do
    command -v "$tool" >/dev/null || { echo "Install g++-mingw-w64-x86-64-posix" >&2; exit 69; }
    [[ "$("$tool" -dumpmachine)" == x86_64-w64-mingw32 ]] || exit 64
done
mkdir -p -- "$output"
temporary="$(mktemp -d "$output/.build.XXXXXX")"
trap 'rm -rf -- "$temporary"' EXIT
objects=()
for source in buffer hook trampoline hde/hde64; do
    object="$temporary/${source##*/}.o"
    "$cc" -O2 -I "$minhook/include" -c "$minhook/src/$source.c" -o "$object"
    objects+=("$object")
done
flags=(-std=c++20 -O2 -static -static-libgcc -static-libstdc++)
"$cxx" "${flags[@]}" -I "$minhook/include" -shared "$source_dir/Bridge.cpp" "${objects[@]}" -o "$temporary/Wrc7BridgeAbsolute.dll"
"$cxx" "${flags[@]}" -municode '-DKT_TARGET_EXE=L"WRC7.exe"' '-DWRCG_DLL_NAME=L"Wrc7BridgeAbsolute.dll"' \
    "$source_dir/../WrcGenerationsProbe/Inject.cpp" -o "$temporary/Wrc7BridgeAbsoluteInject.exe"
"$cxx" "${flags[@]}" "$source_dir/FixedEntryHookTest.cpp" -o "$temporary/Wrc7FixedEntryHookTest.exe"
install -m0755 "$temporary/"*.dll "$temporary/"*.exe "$output/"
install -m0644 "$minhook/LICENSE.txt" "$output/MinHook-LICENSE.txt"
echo "WRC7 Windows x64 helpers ready: $output"
