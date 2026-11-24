#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
manifest="$repo_root/build/release-resources.json"
readarray -t voice < <(python3 -c 'import json,sys; a=json.load(open(sys.argv[1]))["audio"]; print(a["directory"], a["archiveSha256"], a["url"], sep="\n")' "$manifest")
cache="${ZTMZ_RELEASE_RESOURCE_CACHE:-$repo_root/build/resource-cache}"
mkdir -p -- "$cache"
staging="$(mktemp -d)"
trap 'rm -rf -- "$staging"' EXIT
archive="$cache/${voice[1]}.zpak"
if [[ ! -f "$archive" ]]; then
    curl --fail --location --retry 3 --output "$staging/voice.zpak" "${voice[2]}"
    echo "${voice[1]}  $staging/voice.zpak" | sha256sum --check --status
    cp -- "$staging/voice.zpak" "$archive"
fi
echo "${voice[1]}  $archive" | sha256sum --check --status
7z x -bso0 "-o$staging" "$archive"
export ZTMZ_DEFAULT_CODRIVER_SOURCE="$staging/${voice[0]}"
export ZTMZ_AVALONIA_NATIVEAOT=1
export ZTMZ_APPIMAGE_OUTPUT_DIR="${ZTMZ_APPIMAGE_OUTPUT_DIR:-$repo_root/artifacts}"
bash "$repo_root/packaging/appimage/build-appimage.sh"
