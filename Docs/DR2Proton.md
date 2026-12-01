# DiRT Rally 2.0 on Linux / Proton

The native Avalonia app reads DR2 telemetry through a Windows helper running inside
the game's Proton session. The helper supplies stage and car identity, timing,
pace-note distance, controls, wheel motion, damage and turbo pressure.

## Build and use

```sh
./build/build-linux-avalonia.sh
./artifacts/avalonia-linux/com.ztmz.PacenoteTool
```

Select DiRT Rally 2.0 and a co-driver voice. Launch the game through Steam as
the same user as ZTMZ. Polling starts automatically at the configured memory
refresh rate. The helper discovers that
launch's actual Proton runner and prefix, even if other games use different
Proton versions. WRC and DR2 share the process discovery/container launcher in
`ZTMZ.PacenoteTool.Base`; their telemetry protocols and readers stay independent.

## Data integrity and lifecycle

The helper reuses `Dr2VehicleMemoryReader` and its verified executable SHA-256
check. Unknown builds leave telemetry unavailable. The helper reads game memory through a read-only handle.

A random token authenticates the local TCP connection. Frames have bounded
length and a checked game identity/version. The host requests snapshots at
the configured memory refresh rate (20 Hz by default on Linux), using the
current race record to request stage and car identity independently of UDP.
Each vehicle snapshot is matched to the local physics object in its race frame.
Frames expire after the greater of 250 ms and two polling
intervals and are cleared on disconnect. The local race record, lights, pause
flag and stage clocks determine race status independently of UDP delivery.

The helper exits when the native host disconnects or the game exits. If it does
not stop within three seconds, the host terminates only its own helper process.
No game process or Wine server is terminated. A hidden app installation is
staged in a private temporary directory visible to Steam and removed afterward.

## Packaging

`build/build-dr2-proton.sh` publishes the self-contained Windows x64 helper to
`artifacts/dr2-proton`. It accepts `DOTNET=/path/to/dotnet` and the same persistent
local SDK fallback as the Avalonia build. DR2's helper is managed C# and does not
need MinGW itself; the full app still builds its other native game bridges.

Avalonia and AppImage builds include `games/DR2Proton/ZTMZ.Dr2.ProtonRelay.exe`
and its Windows .NET dependencies. `ZTMZ_DR2_BRIDGE_SOURCE` reuses an existing
bundle; direct publishes can pass `-p:Dr2ProtonBundleDirectory=/absolute/path`.
The DR2 runtime is currently packaged separately from the KT runtime.

## Validation

The Linux Avalonia publish succeeds. The 144 targeted tests cover DR2 decoding,
countdown/results/damage, relay serialization/authentication/limits/expiry,
shutdown, independent game prefixes and Proton versions, and Linux discovery.
The running installed DR2 build passed an authenticated connection, executable
verification, sustained connection and clean helper shutdown under Proton
Experimental on Ubuntu 24.04. That check ran outside a stage: countdown,
retirement, supplemental vehicle values and spoken audio still need a driven
stage test. SteamOS Gaming Mode remains unverified.
