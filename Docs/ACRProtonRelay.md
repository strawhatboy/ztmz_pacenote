# Assetto Corsa Rally Proton relay

Linux Avalonia uses the same complete ACR game reader as WPF and Windows
Avalonia. `ZTMZ.Acr.ProtonRelay.exe` is a self-contained Windows .NET helper
running inside the game's active Proton session:

```text
Linux Avalonia: ACRProtonGameDataReader (transport adapter)
    <--- authenticated, versioned loopback TCP --->
Windows .NET helper: ACRally -> ACRGameDataReader
    |-- public graphics/physics/static shared-memory pages
    |-- ACRVehicleMemoryReader: vehicle, damage and native stage state
    |-- ACRLivePacenoteBridge: translated notes and race/damage events
    `-- shared ACRExperimentalBridgeController + FMOD hook DLL
```

The former C++ relay copied only the three public memory pages. It has been
removed, along with Linux's duplicate conversion, damage-event detection and
FMOD-message processing. Both hosts now run `ACRGameDataConverter` with the
same supplemental input inside `ACRGameDataReader`. The relay forwards the full
`GameData` contract, track/car metadata, availability, stage state, live notes,
damage events and reset events. Future fields in `GameData` travel with it.

This includes normalized damage, handbrake validity/value, shift thresholds,
maximum gears, idle RPM, wheel-speed radius fallback and force feedback. Native
stage-entry welcomes use the same memory reader and stage-entry detector.
Supplemental memory reads retain the Windows executable-hash gate: an unknown
build can still provide public telemetry without fabricated optional values.

## Session and protocol

The shared `ProtonGameProcess` launcher locates the actual Steam App ID 3917090
process, including ACR's renamed `GameThread`, and joins its Wine server and
Steam mount/user namespaces. It follows the selected Proton version on each
launch, removes process-local Wine handles, and never reruns prefix setup.
Hidden bundles are staged together in shared temporary storage and cleaned up
when the helper exits. Executable lookup handles lowercase `acr` on Linux.

Protocol v2 is a four-byte big-endian length followed by a UTF-8 JSON message,
limited to 1 MiB. It transports typed reader outputs, replacing v1's raw layout;
old protocol versions are rejected. No arbitrary CLR type names are accepted.
Event parameter conversion preserves booleans, integer damage severity and the
race-finish enum expected by Core. Stage events carry their current metadata
before Core observes the event, including when ZTMZ attaches mid-stage.

The Linux listener chooses an ephemeral loopback port and a random 256-bit
token. The helper authenticates first, receives the reader refresh rate, then
initializes the shared reader and uses the shared Windows injection controller.
The existing manifest/interface checks and per-build confirmation remain in
place. The in-game dashboard is independent and uses the shared Proton renderer.

ACR, KT, DR2 and the dashboard control relay share `ProtonJsonFraming` and
`ProtonRelayTransport`. Each protocol retains its own schema, version and frame
limit. Authentication rejects malformed clients and continues waiting for the
real helper, with a deadline for each candidate connection.

Messages are ordered through a bounded queue; overflow ends the session instead
of accumulating stale calls. A receive monitor detects host exit even in menus.
Host cancellation closes the listener/client; the helper stops its shared reader,
pipe listener, timers and any injector it started. Disconnect clears optional
telemetry on Linux, preventing stale handbrake/damage values from surviving.

## Build and packaging

From the repository root:

```sh
bash build/build-acr-proton.sh
```

This cross-compiles the native FMOD hook/injector with MinGW and publishes the
Windows .NET reader to `artifacts/acr-reader-proton`. Set
`ZTMZ_ACR_BRIDGE_SOURCE=/absolute/path/to/native-bundle` to reuse native binaries.
The helper's `--probe-only` third argument tests authenticated startup without
opening a game reader or injecting.

Both `build/build-linux-avalonia.sh` and the AppImage script build and package
the complete helper under `games/ACRProton`, including its .NET runtime and
`ACRExperimentalBridge` subdirectory. `ZTMZ_ACR_RELAY_SOURCE` reuses an already
published complete helper. Direct Linux `dotnet publish` requires
`-p:AcrProtonBundleDirectory=/absolute/path/to/helper`; an incomplete bundle
fails validation. Windows hosts continue to use their reader directly and ship
only the native hook/injector bundle.

## Validation

Portable regression tests exercise fragmented/invalid/versioned frames, complete
reader-output transport, normalized damage and optional telemetry, force-feedback
preservation, event parameter types, stage metadata before events, authentication,
replacement connections, and cancellation with an idle client. Existing ACR
memory-layout, stage-entry, live-note and damage tests cover the shared reader.

ACR's FMOD bridge and native DX12 dashboard were tested on Ubuntu 24.04/KDE
Wayland with Proton Experimental on 2026-10-23, on Wales Cwmbiga in the Lancia
Delta Integrale Evo. The user confirmed spoken pacenotes, smooth dashboard
updates and widget toggles that preserve the HUD. After replacing the relay,
the complete reader mapped all three public pages and opened supplemental
vehicle memory. A 90-second observation received 4,623 dashboard samples,
handbrake values from 0 to 1 with validity set, shift thresholds of 6,450/7,050
RPM, five forward gears, available damage and live pacenote dispatches.
Subsequent samples showed changing bodywork/light damage while healthy
components retained severity zero. The user rechecked the damage display and
reported that it appeared correct.

Closing the GUI stopped both ZTMZ and its managed ACR helper normally in about
5.3 seconds while ACR stayed running. Reopening ZTMZ reconnected the complete
reader, restored optional telemetry and resumed native DX12 submissions without
restarting the game. The renderer reported no errors. The Linux publish script,
native cross-build, authenticated managed-helper probe and 124 focused portable
tests passed; missing/incomplete managed bundles failed publish validation.

SteamOS Gaming Mode, suspend/resume, and compatibility with other ACR executable
builds still need their own live validation. Fresh-stage welcome/countdown
behavior is covered by the shared reader's regression tests; this replacement's
live drive attached mid-stage rather than recording a fresh stage start.
