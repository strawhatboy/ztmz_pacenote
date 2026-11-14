# WRC7 on Linux with Proton

WRC7 now shares its Proton relay and build bundle with WRC9 and WRC Generations.
See [KT Proton support](KTProton.md) for current build, launch, connection and
packaging instructions. The old `build/build-wrc7-proton.sh` command remains a
compatibility entry point and builds the shared bundle.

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
