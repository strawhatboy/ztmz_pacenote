#!/usr/bin/env bash
set -euo pipefail
: "${ZTMZ_SHADER_WINE:?Run through build-native-dashboard-proton.sh}"
: "${ZTMZ_SHADER_WINEPREFIX:?A separate build-only Wine prefix is required}"
# These process-local settings must never attach a shader compiler to a game's
# Wine server or inject Steam's overlay into the build tools.
exec env -u WINESERVERSOCKET -u WINELOADERNOEXEC -u WINEPRELOADRESERVE \
    -u WINE_LD_PRELOAD -u LD_PRELOAD -u LD_AUDIT \
    WINEPREFIX="$ZTMZ_SHADER_WINEPREFIX" WINEDEBUG=-all \
    WINEDLLOVERRIDES='mscoree,mshtml=' "$ZTMZ_SHADER_WINE" "$@"
