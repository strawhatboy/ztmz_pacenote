# Linux cross-build for the experimental Proton dashboard

The Proton renderer is a **Windows x64 DLL**, loaded inside the game's own
Proton session. The Linux Avalonia application supplies the dashboard packages
and telemetry over loopback HTTP/WebSocket. It is separate from the external
GTK/WebKit overlay.

The Linux Avalonia build packages a control helper and the DX11 renderer.
Selecting "in-game rendering" attaches inside DR2, WRC7, WRC9 or WRC Generations
using that game's running Proton version and prefix. Other games retain the
external window; EA WRC remains explicitly excluded. Frame acknowledgement and
a connected dashboard client are required before the UI reports active rendering.
Switching back waits for Stop acknowledgement; a failed Stop keeps the external
window hidden until the game exits. The helper also stops rendering on host
disconnect or timeout. In-game attachment does not enable a pacenote bridge.
The Windows desktop session and Proton helper share window tracking: wait for
the startup window and update the target when the game replaces it. Renderer
diagnostics (including a temporary DXGI window mismatch) do not end the control
session; command/transport failures still do. Active status requires frames from
the current target, a connected dashboard client, and an active stage.
Both Avalonia hosts use the same mode-selection confirmation dialog. Declining
keeps the external overlay; accepting saves the in-game preference.

The external X11 overlay sets an empty input shape on the window and its native
children and applies `override_redirect` before mapping. This avoids Plasma's
activation grab intercepting clicks even when pointer hover passes through.
The application tracks the game window's bounds and foreground visibility itself.

## Build

Requires CMake 3.24+, GNU Make, MinGW-w64 x64 GCC/G++ with POSIX threads,
`flock`, and Wine or an installed Proton. Run from the repository root:

```sh
ZTMZ_PROTON_DIR="$HOME/.local/share/Steam/steamapps/common/Proton - Experimental" \
  ./build/build-native-dashboard-proton.sh
```

Alternatively, leave `ZTMZ_PROTON_DIR` unset and use installed `wine` (or set
`ZTMZ_SHADER_WINE` to its executable). `CMAKE` overrides the CMake executable;
the script also recognizes the workspace copy under `artifacts/tooling/cmake`.
The optional first argument chooses an output directory.

Output: `artifacts/native-dashboard-proton/cmake/ztmz_dashboard_overlay.dll`
and its adjacent `fonts/` directory. This initial script builds **DX11 only**
and statically links the compiler runtime. It does not modify a Steam prefix,
launch a game, or inject the DLL.

`bash build/build-overlay-proton.sh` additionally publishes the Windows control
helper using the shared Windows loader/control code. The Linux build and AppImage
scripts include this bundle; `ZTMZ_OVERLAY_BRIDGE_SOURCE` accepts an existing
bundle. Default stage profiles for DR1, DR2 and EA WRC are exported and verified
against `build/release-resources.json` by both Linux packaging scripts.

Windows shader compilers run through CMake's cross-compilation emulator using
an isolated `shader-wine-prefix` inside the output directory. This prefix and
the CMake build tree persist across reboots; `/tmp` is not used for build tools.
The selected build-time Wine/Proton need not match every game's Proton version.
Runtime control helpers must join the actual game's own prefix and runtime.

## Transport regression test

After building, enable and run the targeted test from the repository root:

```sh
cmake -S src/ZTMZ.PacenoteTool.NativeDashboard \
  -B artifacts/native-dashboard-proton/cmake -DBUILD_TESTING=ON
cmake --build artifacts/native-dashboard-proton/cmake --target transport_tests
ZTMZ_SHADER_WINE="$HOME/.local/share/Steam/steamapps/common/Proton - Experimental/files/bin/wine" \
ZTMZ_SHADER_WINEPREFIX="$PWD/artifacts/native-dashboard-proton/shader-wine-prefix" \
  ctest --test-dir artifacts/native-dashboard-proton/cmake -R '^winhttp_transport$' --output-on-failure
```

The Python standard-library fixture verifies that real WinHTTP receives a
dashboard scene and that stopping interrupts an idle WebSocket receive.
Proton Experimental 11.0 rejects `WINHTTP_OPTION_WEB_SOCKET_CLOSE_TIMEOUT`
with `ERROR_WINHTTP_INVALID_OPTION` even though its WebSocket implementation
works. The transport tolerates that specific unsupported option and retains
the runtime default; other option errors still fail the connection.

## Validation boundary

On Ubuntu 24.04 with KDE Wayland/XWayland, MinGW-w64 cross-compilation and the
real transport regression test passed with Proton Experimental 11.0. WRC7
accepted the DLL and selected DX11 through its existing swap chain. After the
WinHTTP fix, a capture of WRC7's own window showed the dashboards while the
external HUD was hidden. The user confirmed smooth updates while driving.
The app's telemetry relay remained connected. DR2 was also tested with Proton 9.0
(Beta): automatic attachment reported submitted frames, and the user confirmed
stage pacenotes and smooth in-game updates. A startup-window replacement exposed
a missing handoff in the first helper implementation; shared window tracking now
covers that regression. Reconnecting to the same running DR2 process rendered
on its current window, verified by a game-window capture and user confirmation.
The user confirmed external dashboard
reloads and click-through after the XWayland mapping fix. SteamOS Gaming Mode
and other games/API paths still need separate live testing.

An injected module is pinned until the game exits. Stop disables rendering and
disconnects telemetry; replacing the DLL requires restarting the game. Do not
load a second copy into the same process to work around this lifetime rule.
