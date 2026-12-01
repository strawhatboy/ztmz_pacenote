# WRC7, WRC9 and WRC Generations on Linux / Proton

The native Avalonia app runs one shared Windows relay inside the selected game's
existing Proton session. The relay reuses the Windows C# memory readers and
pacenote decoders; Linux receives authenticated loopback TCP messages and uses
the existing audio, race-state and dashboard logic. Only one Windows .NET runtime
is packaged for all three games.

| Game | Steam app | Data sources |
| --- | --- | --- |
| WRC7 | 621830 | Verified memory snapshots and native live-pacenote bridge |
| WRC9 | 1267540 | Verified memory snapshots and native live-pacenote bridge |
| WRC Generations | 1953520 | Read-only memory telemetry on the verified build, UDP fallback, native FMOD pacenote bridge |

Each launch is discovered independently. Different games can use different
Proton versions, and changing a game's Proton version is supported on its next
launch. Discovery checks the executable and Steam app ID, finds its runner and
prefix, and joins its Steam container using `nsenter` from util-linux. It uses
the already-running Wine server without rerunning Proton prefix setup. This
process-launch layer now lives in `ZTMZ.PacenoteTool.Base` and is shared with
[DR2](DR2Proton.md); KT and DR2 keep their own data protocols and decoding.

## Build and launch

Install .NET 10 and the x86-64 MinGW-w64 POSIX toolchain. On Ubuntu:

```sh
sudo apt install g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64
git submodule update --init -- tools/ACRPacenoteTrace/third_party/minhook
./build/build-linux-avalonia.sh
./artifacts/avalonia-linux/com.ztmz.PacenoteTool
```

The build resolves repository symlinks. It uses `DOTNET=/path/to/dotnet`, `dotnet`
on PATH, or the persistent local SDK at `artifacts/tooling/dotnet/dotnet`.
The published Linux app and Windows relay are self-contained.

`./build/build-kt-proton.sh` builds the three native bridge pairs and publishes
the shared Windows x64 relay to `artifacts/kt-proton`. The old
`build/build-wrc7-proton.sh` entry point delegates to this shared build.
The native helpers statically link their MinGW runtimes. The relay uses invariant
globalization so Wine does not need optional ICU support.

The developer publish includes dashboards and game providers but no co-driver
voice package. Install/select a voice in the app. User data defaults to
`~/.local/share/ztmz`; `ZTMZ_DATA_HOME` overrides it.

## Connect

Start the game through Steam as the same normal user, select that game in ZTMZ,
enable its experimental live bridge, and use **Connect live pacenotes**. The
relay initially reads telemetry without injecting. WRC7/WRC9 verify the game
executable hash before reading fixed offsets or injecting. WRC Generations
retains its independent FMOD version check for injection and executable hash
check for memory telemetry. Unsupported executable builds can still use its UDP
receiver. The injected DLL remains loaded until the game exits.

Generations uses the relay's memory frames when available. Legacy UDP can be
configured in the game's Proton Documents directory. Forwarded-telemetry mode
uses the configured UDP input and preserves the external sender's settings.
Original game speech remains enabled for calls that ZTMZ cannot resolve.

The home status distinguishes process detection, relay readiness, and a
connected live bridge. Disconnecting clears old snapshots; Generations also
expires stale metadata and checks vehicle-timer identity for damage/hybrid data.
If Steam cannot access the app directory, the complete bridge bundle is staged
in a private temporary directory and removed after the relay stops.

## Packaging

Avalonia and AppImage builds stage this layout:

```text
games/KTProton/
  WRC7Bridge/Wrc7BridgeAbsolute.dll
  WRC7Bridge/Wrc7BridgeAbsoluteInject.exe
  WRC9Bridge/Wrc9Bridge.dll
  WRC9Bridge/Wrc9BridgeInject.exe
  WRCGBridge/WrcGenerationsBridge.dll
  WRCGBridge/WrcGenerationsBridgeInject.exe
  relay/ZTMZ.Kt.ProtonRelay.exe
  relay/... shared Windows .NET runtime and managed dependencies
```

Each native folder includes the MinHook license. Direct .NET publishes can pass
`-p:KtProtonBundleDirectory=/absolute/path/to/bundle`. The AppImage script builds
the bundle automatically, or reuses `ZTMZ_KT_BRIDGE_SOURCE=/absolute/path/to/bundle`.
This replaces the WRC7-only bundle property and AppImage override. See
[AppImage packaging](../packaging/appimage/README.md) for release voice/profile
resources and AppDir-only builds.

## Validation and limits

The Linux Avalonia publish and all three Windows bridge pairs build on Ubuntu
24.04. The targeted portable regression suite covers WRC decoding/state,
serialization, fragmented/authenticated transport, game identity, independent
Proton versions and prefixes, payload staging, and metadata expiry. WRC7 and
WRC9 native fixed-entry hook tests also pass under Proton.

WRC7 telemetry and spoken pacenotes have been confirmed while driving. WRC9's
relay and native injection handshake have been checked in a running game under
Proton Experimental, including clean relay exit. This menu check does not
validate driving, finish results or spoken pacenotes; stage tests remain needed.
WRC Generations also completed relay authentication, native FMOD bridge
injection and a clean relay exit in its own Proton Experimental session. No
stage metadata or pacenotes were observed during that startup/menu check;
driving, UDP telemetry and spoken audio still require an end-to-end stage test.

The external dashboard uses the existing Linux overlay. The earlier smooth
WRC7 in-game dashboard was a manual DX11 injection test; this change does not
add automatic Linux in-game dashboard activation or validate WRCG's DX12
rendering. SteamOS Gaming Mode, suspend/resume, and other Proton distributions
still need testing.
