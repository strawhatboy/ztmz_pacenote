#!/usr/bin/env bash
set -euo pipefail
# Match MSBuild's physical project paths so NuGet keeps transitive references.
repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
# Compatibility entry point. All three games now share a single relay runtime.
exec bash "$repo_root/build/build-kt-proton.sh" "${1:-$repo_root/artifacts/kt-proton}"
