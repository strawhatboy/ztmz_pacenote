#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
exec bash "$repo_root/build/publish-linux-avalonia.sh" "${ZTMZ_AVALONIA_OUTPUT:-$repo_root/artifacts/avalonia-linux}"
