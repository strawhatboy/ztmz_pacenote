#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
export ZTMZ_AVALONIA_NATIVEAOT=1
exec bash "$repo_root/build/publish-linux-avalonia.sh" \
    "$repo_root/artifacts/avalonia-nativeaot-linux"
