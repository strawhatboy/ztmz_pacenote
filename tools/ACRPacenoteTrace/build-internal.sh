#!/usr/bin/env bash
# Cross-compile the Windows x64 bridge on Linux using MinGW-w64's POSIX toolchain.
set -euo pipefail

source_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd -- "$source_dir/../.." && pwd)"
output_dir="${1:-$source_dir/bin/internal-bridge}"
cc="${ZTMZ_MINGW_CC:-x86_64-w64-mingw32-gcc-posix}"
cxx="${ZTMZ_MINGW_CXX:-x86_64-w64-mingw32-g++-posix}"
objdump="${ZTMZ_MINGW_OBJDUMP:-x86_64-w64-mingw32-objdump}"
minhook="$source_dir/third_party/minhook"
manifest="$repo_root/src/ZTMZ.PacenoteTool.AC/ExperimentalBridge/acr-live-bridge.manifest.json"

if (( $# > 1 )); then
    echo "Usage: $0 [output-directory]" >&2
    exit 64
fi
for tool in "$cc" "$cxx" "$objdump"; do
    if ! command -v "$tool" >/dev/null 2>&1; then
        echo "Missing tool: $tool. On Ubuntu: sudo apt install g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64" >&2
        exit 69
    fi
done
for compiler in "$cc" "$cxx"; do
    if [[ "$("$compiler" -dumpmachine)" != x86_64-w64-mingw32 ]]; then
        echo "Expected a Windows x64 MinGW compiler: $compiler" >&2
        exit 64
    fi
done
if [[ ! -f "$minhook/src/hook.c" || ! -f "$minhook/include/MinHook.h" ]]; then
    echo "Initialize MinHook: git -C \"$repo_root\" submodule update --init -- tools/ACRPacenoteTrace/third_party/minhook" >&2
    exit 66
fi
if [[ ! -f "$manifest" ]]; then
    echo "Missing bridge manifest: $manifest" >&2
    exit 66
fi

mkdir -p -- "$output_dir"
output_dir="$(cd -- "$output_dir" && pwd)"
build_dir="$(mktemp -d "$output_dir/.cross-build.XXXXXX")"
trap 'rm -rf -- "$build_dir"' EXIT

objects=()
for source in buffer hook trampoline hde/hde64; do
    object="$build_dir/${source##*/}.o"
    "$cc" -O2 -I "$minhook/include" -c "$minhook/src/$source.c" -o "$object"
    objects+=("$object")
done

# Statically link libgcc, libstdc++ and winpthreads; Windows API DLLs remain imports.
flags=(-std=c++20 -O2 -static -static-libgcc -static-libstdc++)
"$cxx" "${flags[@]}" -shared -I "$minhook/include" \
    "$source_dir/ACRFmodLivePacenoteBridge.cpp" "${objects[@]}" \
    -o "$build_dir/ACRFmodLivePacenoteBridge.dll" -ladvapi32
"$cxx" "${flags[@]}" -municode "$source_dir/InjectTrace.cpp" \
    -o "$build_dir/ACRPacenoteTraceInjector.exe"
"$cxx" "${flags[@]}" -municode "$source_dir/ACRProtonRelay.cpp" \
    -o "$build_dir/ACRProtonRelay.exe" -lws2_32

binaries=(ACRFmodLivePacenoteBridge.dll ACRPacenoteTraceInjector.exe ACRProtonRelay.exe)
for binary in "${binaries[@]}"; do
    headers="$("$objdump" -p "$build_dir/$binary")"
    if [[ "$headers" != *"file format pei-x86-64"* ]]; then
        echo "Expected a Windows x64 PE binary: $binary" >&2
        exit 1
    fi
    imports="$(awk '/DLL Name:/ {print $3}' <<< "$headers")"
    while IFS= read -r dependency; do
        case "${dependency,,}" in
            kernel32.dll|msvcrt.dll|advapi32.dll|ws2_32.dll) ;;
            *) echo "Unexpected runtime DLL dependency in $binary: $dependency" >&2; exit 1 ;;
        esac
    done <<< "$imports"
    echo "$binary imports: $(tr '\n' ' ' <<< "$imports")"
done

# Publish only after all three binaries pass validation.
for binary in "${binaries[@]}"; do
    install -m0755 -- "$build_dir/$binary" "$output_dir/$binary"
done
install -m0644 -- "$manifest" "$output_dir/acr-live-bridge.manifest.json"
echo "Windows x64 ACR bridge bundle ready: $output_dir"
