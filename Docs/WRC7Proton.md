# WRC7 on Linux with Proton

The Linux Avalonia host has an experimental WRC7 provider. Its Windows relay
runs in the game's Proton prefix and reuses the existing C# memory reader and
live-pacenote decoder. This avoids duplicating game offsets and mappings in C++.
The native Linux host receives snapshots and pacenotes over authenticated
loopback TCP and applies the same race-state, damage, audio, and dashboard logic
as the Windows host.

The relay starts read-only when WRC7 is selected/detected. Injection still
requires the existing enable/connect action. The relay checks the executable's
SHA-256 before reading fixed offsets or launching the injector. Other game
builds are rejected. The DLL remains loaded until the game exits.

## Build and run

Install .NET 10 and the MinGW-w64 POSIX toolchain. On Ubuntu:

```sh
sudo apt install g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64
git submodule update --init -- tools/ACRPacenoteTrace/third_party/minhook
bash build/build-linux-avalonia.sh
./artifacts/avalonia-linux/com.ztmz.PacenoteTool
```

The build script uses `dotnet` on PATH, `DOTNET=/path/to/dotnet`, or the local SDK
at `artifacts/tooling/dotnet/dotnet` when neither is available. The local SDK is
persistent but is not added to the user's shell PATH. The published app is
self-contained and needs no system .NET installation.

The script cross-compiles ACR and WRC7 helpers, publishes the WRC7 relay for
Windows x64, and publishes the Avalonia app for Linux x64. Set
`ZTMZ_ACR_BRIDGE_SOURCE` to reuse an existing ACR bundle. Output defaults to
`artifacts/avalonia-linux`; override with `ZTMZ_AVALONIA_OUTPUT`.

The relay's .NET runtime is bundled separately (approximately 100 MB). Its
invariant globalization setting avoids depending on Wine's optional ICU
implementation. The native DLL and injector statically link their MinGW
runtimes. `build/build-wrc7-proton.sh` can build only the WRC7 bundle.

This developer publish includes the database, dashboards and game providers,
but not a co-driver audio package. Install/select a voice through the app's
package manager or copy an existing package into the configured data directory.
Normal user data is under `~/.local/share/ztmz`; `ZTMZ_DATA_HOME` overrides it.

Launch WRC7 through Steam with Proton as the same user, select WRC7 in ZTMZ,
enable the experimental bridge and use **Connect live pacenotes**. The process
locator discovers the running game's Proton runner and compatdata directory;
it rejects a mismatched Steam app ID. The bridge targets the already verified
single-player WRC7 executable. Leave the default X11/XWayland backend selected
when testing the Linux overlay.

Each game launch is discovered afresh, including after switching Proton versions
for WRC7. The relay uses that installation's Wine loader and joins the running
game's Steam container with `nsenter` (from util-linux), retaining the same user.
It does not rerun Proton's prefix setup. If Steam cannot see the app's directory,
the bridge bundle is copied into a private temporary directory visible to the
container and cleaned up when the relay stops. Wine process-specific handles
and preload settings are not inherited by the new relay.

The Avalonia home status bar distinguishes a detected process from a connected
live bridge. It shows game state, bridge errors or UDP traffic, queued audio and
last playback time, and dashboard activity. Hover over a column for full details.

## Packaging

The bundle is staged under `games/WRC7Bridge`:

```text
Wrc7BridgeAbsolute.dll
Wrc7BridgeAbsoluteInject.exe
MinHook-LICENSE.txt
relay/ZTMZ.Wrc7.ProtonRelay.exe
relay/... self-contained Windows .NET runtime and managed dependencies
```

Direct Avalonia publishes can pass
`-p:Wrc7BridgePrebuiltDirectory=/absolute/path/to/bundle`. The AppImage script
builds this bundle automatically, or accepts `ZTMZ_WRC7_BRIDGE_SOURCE` to reuse
one. Release AppImages still require the default co-driver/profile resources.

## Validation and remaining checks

On Ubuntu 24.04, the native helpers cross-compile with MinGW-w64 and the Linux
Avalonia publish initializes its runtime with the WRC7 provider. Automated
tests cover WRC7 decoding/state logic, fragmented relay frames, telemetry
serialization, authentication, malformed frames, and Proton process discovery.
The .NET relay handshake and native fixed-entry hook test run in an isolated
prefix with Proton Experimental 11.0 (20261014).

The repaired container launcher also read live stage/car/vehicle telemetry and
completed the native bridge injection handshake in a running WRC7 session on
Ubuntu 24.04 with Proton Experimental 11.0 (20261014). Tests cover changing the
Proton version between game launches, payload visibility, and inherited Wine
handles. Avalonia's status tests run headlessly on Linux as well as Windows.
The replacement Avalonia app reconnected to that game session and played live
braking, hairpin, corner and distance calls during driving; playback was also
confirmed by the user.

These checks cover one Ubuntu/Proton setup. Still verify broader game and app
restart ordering, suspend/resume, and overlay composition in SteamOS Gaming
Mode. Existing game audio remains enabled for unresolved calls.
