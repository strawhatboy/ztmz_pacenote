# DiRT Rally 2.0 on Linux / Proton

The native Avalonia provider receives DR2's legacy UDP telemetry and plays its
existing stored pacenotes. A read-only Windows helper inside the running game's
Proton session supplies the extra data used on Windows: native start lights,
retirement/terminal-damage state, handbrake, shift RPM, car identity, damage and
turbo data. DR2 does not require DLL injection or a connect-bridge action.

## Build and use

```sh
./build/build-linux-avalonia.sh
./artifacts/avalonia-linux/com.ztmz.PacenoteTool
```

Select DiRT Rally 2.0, install/select a co-driver voice, and use the existing
telemetry setup/fix action with DR2 closed. The setup checker locates
`Documents/My Games/DiRT Rally 2.0/hardwaresettings` inside Steam app 690790's
Proton prefix. It configures enabled UDP with `extradata="3"`; the default ZTMZ
port is 30000. Restart the game after changing its configuration. Existing
co-driver and stage-package requirements are the same as on Windows.

Launch the game through Steam as the same normal user as ZTMZ. The supplemental
reader starts automatically when the DR2 reader needs it. It discovers that
launch's actual Proton runner and prefix, even if other games use different
Proton versions. WRC and DR2 share the process discovery/container launcher in
`ZTMZ.PacenoteTool.Base`; their telemetry protocols and readers stay independent.

## Data integrity and lifecycle

The helper reuses `Dr2VehicleMemoryReader` and its verified executable SHA-256
check. Unsupported builds retain UDP and stored-pacenote support, with optional
memory channels unavailable. No writes are made to game memory.

A random token authenticates the local TCP connection. Frames have bounded
length and a checked game identity/version. The host requests snapshots at
roughly 20 Hz, using the current UDP engine limits to identify the vehicle.
Vehicle responses are only consumed with the same UDP engine fingerprint.
Supplemental frames expire after 250 ms and are cleared on disconnect. Native
start lights and result state can still be read when DR2 temporarily stops UDP.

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
