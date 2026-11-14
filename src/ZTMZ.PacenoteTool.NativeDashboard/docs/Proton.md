# Linux cross-build for the experimental Proton dashboard

The Proton renderer is a **Windows x64 DLL**, loaded inside the game's own
Proton session. The Linux Avalonia application supplies the dashboard packages
and telemetry over loopback HTTP/WebSocket. It is separate from the external
GTK/WebKit overlay.

The Linux Avalonia build packages a control helper and the same graphics backends
as the Windows desktop hosts: DX9, DX10, DX11, DX12, and Vulkan. Both build scripts
load `cmake/DesktopBackends.cmake`, including when reusing an older build directory.
The helper uses automatic API selection; it does not force a game to DX11.
Selecting "in-game rendering" attaches inside DR2, WRC7, WRC9, WRC Generations or ACR
using that game's running Proton version and prefix. Other games retain the
external window; EA WRC remains explicitly excluded. Frame acknowledgement and
a connected dashboard client are required before the UI reports active rendering.
Switching back waits for Stop acknowledgement; a failed Stop keeps the external
window hidden until the game exits. The helper also stops rendering on host
disconnect or timeout. In-game attachment does not enable a pacenote bridge.
The Windows desktop session and Proton helper both use `InGameOverlayConnection`
for capability checks, reclaiming a loaded module, automatic API selection,
window tracking, renderer diagnostics, ownership validation and Stop acknowledgement.
They wait for the startup window and update the target when the game replaces it. Renderer
diagnostics (including a temporary DXGI window mismatch) do not end the control
session; command/transport failures still do. Active status requires frames from
the current target, a connected dashboard client, and an active stage.
Both Avalonia hosts use the same mode-selection confirmation dialog. Declining
keeps the external overlay; accepting saves the in-game preference.

Widget output/settings changes refresh catalog snapshots in place. The shared
Web Dashboard scene-revision protocol updates the browser and native clients
without restarting their server, resetting package IDs or rebuilding the active
game context. Restarting the server on a damage-widget toggle previously stalled
the Proton control heartbeat until its helper timed out and stopped the HUD.
Regression tests keep one WebSocket connected across repeated off/on toggles and
settings changes for both overlay and web output.

Proton process discovery accepts the actual executable in `argv[0]` when a game
renames its main thread (`Kt-Main` in WRCG during a stage). Launcher arguments
after `argv[0]` are not executable identity; Steam app ID and prefix checks still
apply. This allows an app restart to reconnect without restarting the game.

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
and its adjacent `fonts/` and `licenses/` directories. The script builds the complete
desktop backend set and statically links the compiler runtime. It does not modify a Steam prefix,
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

## DX12 attachment under Proton

WRC Generations can use DX12. The original DX11-only bundle could connect its
dashboard WebSocket without drawing any frames. Shipping the DX12 backend and
using the shared automatic selection policy are both required.

The shared late-attachment resolver recognizes DXVK's `DxgiSwapChainDispatcher`
compatibility field. It identifies the DXVK factory, validates the field using
two distinct calibration queues and matching swap-chain vtables, and accepts
only an observed direct queue belonging to the same device. Native Windows
DXGI retains its existing calibration checks. No queue is selected merely
because it exists in the process.

DXGI selection prefers DX12, then DX11, then DX10 when a device exposes more
than one supported interface. This prevents DXVK's DX11 compatibility interface
from being claimed by the DX10 presenter.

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

The complete backend bundle passed the DX11 and DX12 late-loading GPU fixtures
under Proton Experimental with DXVK 3.1.1 and vkd3d-proton 3.1.0. These verify
pixel readback, stop/restart, resize and swap-chain replacement. The DX12 queue
probe also rejected unrelated queues and verified distinct chains, another
device, and replacement. The shared managed connection, window tracking,
protocol and backend-policy suite passed 35 tests; the Windows platform project
and Proton helper both compiled. These checks used an isolated Proton prefix
with native DXVK/vkd3d overrides, not Wine's default builtin graphics libraries.
Bundling DX9/DX10/Vulkan does not establish their live game compatibility.
After replacing the original bundle and restarting WRC Generations, automatic
selection chose DX12 and reported current submitted frames without errors.
A capture of the game window during the Moselland stage showed the native
dashboard gauges and map information. The external HUD remained hidden.

WRC9 was tested on the same machine with Proton Experimental on 2026-10-23.
Automatic selection chose DX11 and submitted frames without renderer errors.
During XION Rally Argentina - El Condor reverse in the Ford Fiesta WRC, the
game-window capture showed gauges, the damage widget, graphical pacenotes and
correct map/car information. Telemetry included speed, gear, RPM and available
damage data; the application logged a live corner call played after the countdown.
The local dashboard WebSocket remained connected throughout a 45-second sample.
The user confirmed spoken pacenotes and dashboard updates while driving, and
that toggling the damage widget off/on kept the rest of the HUD visible.

ACR was first exercised live under Proton Experimental on 2026-10-23. The
shared helper selected DX12 and reported recent submitted frames without errors.
A capture of its Wales Cwmbiga stage showed native gauges, graphical pacenotes
and matching stage/car information. The user confirmed spoken pacenotes, smooth
updates while driving and that damage-widget toggles preserved the rest of the HUD.
ACR now runs the complete shared Windows reader inside Proton, including
optional damage/handbrake telemetry. See `Docs/ACRProtonRelay.md` at the
repository root for its separate transport and validation.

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
