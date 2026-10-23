# Assetto Corsa Rally Proton Relay

## Purpose

The native Linux Avalonia application cannot directly consume ACR's Windows
named shared-memory pages or the named pipe created inside its Proton prefix.
It also must not depend on Wine's internal Linux process layout to inject a
Windows DLL.

The ACR integration therefore keeps the Windows ABI boundary inside Proton:

```text
Linux Avalonia host
    <--- versioned authenticated loopback TCP --->
ACRProtonRelay.exe in ACR's Proton prefix
    <--- Windows shared memory / named pipe --->
acr.exe + ACRFmodLivePacenoteBridge.dll
```

The DLL remains Win64 because the target process is Win64. The provider,
telemetry model, token translation, and relay protocol are portable .NET.

## Components

- `tools/ACRPacenoteTrace/ACRProtonRelay.cpp` implements the Win64 relay.
- `ACRFmodLivePacenoteBridge.dll` remains the in-process FMOD hook and writes
  its existing JSON messages to `ZTMZPacenote.ACR.Live.v1`.
- `ACRProtonGameDataReader` owns a loopback listener on an ephemeral port and
  converts relayed memory pages through the same managed ACR structures used
  on Windows.
- `ACRProtonBridgeController` locates the running ACR process, its Proton tool,
  `STEAM_COMPAT_DATA_PATH`, installation path, and starts the relay.
- `ACRProtonProcessLocator` uses the shared `ProtonGameProcess` discovery and
  adds ACR's executable-path resolution for bridge compatibility checks.

ACR advertises Steam App ID `3917090`, allowing the shared Linux process
detector to identify Proton wrapper processes as well as `acr.exe` itself.
Relay startup waits for the actual game process. The shared launcher joins its
Steam runtime namespaces and Wine server, uses its selected Proton version,
and removes inherited per-process Wine handles. It does not rerun Proton prefix
setup. Bundles hidden from the Steam container are staged together in shared
temporary storage and removed when the relay exits.

ACR also uses the shared Proton in-game dashboard helper. Its supported-game
registry is shared by the host and helper, and rendering uses the same native
backends and lifecycle as the Windows desktop application.

## Protocol v1

The relay connects only to `127.0.0.1`. The host chooses an ephemeral port and
a random 192-bit token for each game-reader session. The first frame must be an
authenticated hello message.

Every frame has a 12-byte header:

```text
0..3   ASCII "ZAR1"
4      protocol version (1)
5      frame type
6..7   reserved
8..11  unsigned payload length, network byte order
```

Frame types are:

- `1`: hello JSON containing the session token and relay version;
- `2`: telemetry containing the raw graphics, physics, and static pages;
- `3`: one UTF-8 live-pacenote JSON message;
- `4`: relay status JSON.

Telemetry has fixed v1 sizes of 1588, 800, and 820 bytes. Tests assert that
these sizes still equal the managed `Pack = 4` structure layouts. Any future
layout change requires a protocol-version or capability update rather than an
unannounced size change.

The protocol rejects unknown versions, unknown frame types, and payloads over
1 MiB. The listener rejects a connection whose first frame or token is wrong.

## Launch and injection

The Linux controller performs these checks before starting Proton:

1. ACR is running and belongs to App ID `3917090` when that environment value
   is available.
2. The exact Proton executable and compatdata path can be recovered from the
   running process.
3. `acr.exe` and ACR's FMOD Studio library match the packaged bridge manifest.
4. The relay, hook DLL, and manifest are present in the provider bundle.

The relay uses Win32 process enumeration inside the same Proton prefix to find
`acr.exe`. It calculates the target `LoadLibraryW` address from the target
process's `kernel32.dll` base plus the local export RVA, instead of assuming
that the local function address is valid in another process.

Injection remains explicit and opt-in through the existing ACR integration
setting and action. The bridge is intended for offline/private testing and is
unloaded when ACR exits.

## Packaging

The portable ACR provider output includes:

```text
games/ZTMZ.PacenoteTool.AC.dll
games/ACRExperimentalBridge/ACRProtonRelay.exe
games/ACRExperimentalBridge/ACRPacenoteTraceInjector.exe
games/ACRExperimentalBridge/ACRFmodLivePacenoteBridge.dll
games/ACRExperimentalBridge/acr-live-bridge.manifest.json
```

Both Avalonia build and publish staging copy this bundle on Windows and Linux.
The Windows WPF implementation continues to use its existing direct shared
memory and named-pipe path.

## Validation status

Verified in the repository environment:

- the relay builds as Win64 with the static MSVC runtime;
- native relay and managed protocol agree on hello/status framing over TCP;
- both `net10.0` and `net10.0-windows` ACR provider targets build;
- Windows Avalonia output contains the provider, languages, image, and bridge;
- an Arch Linux VM builds the complete self-contained AppDir, including all
  required ACR provider and bridge payloads;
- portable tests cover fragmented frames, size limits, structure sizes,
  Steam identity, Wine path conversion, case-sensitive filesystem handling,
  parent-process Proton discovery, and rejection of a mismatched Steam App ID;
- all 97 portable tests pass on both Windows and the Arch Linux VM.

Live validation on Ubuntu 24.04/KDE Wayland with Proton Experimental on
2026-10-23:

- ACR's installed executable and FMOD hashes matched the packaged manifest.
- Shared process discovery found `acr.exe` despite its `GameThread` thread name
  and resolved the lowercase `acr` installation directory on the Linux disk.
- The relay joined the active Steam runtime, authenticated, injected the bridge
  and connected to its FMOD pipe. All three shared-memory pages were relayed.
- In Wales Cwmbiga with the Lancia Delta Integrale Evo, the host received
  countdown/go and logged translated live corner calls being played.
- The native dashboard selected DX12, reported recent submitted frames without
  renderer errors, and appeared in a capture of ACR's own game window.
- A 45-second dashboard WebSocket observation stayed connected and received
  2,741 telemetry messages. The game was paused during this sample, so it does
  not establish changing telemetry values while driving.
- The user then confirmed spoken ZTMZ pacenotes, smooth dashboard updates while
  driving, and that toggling the damage widget off/on preserved the rest of the HUD.
- The focused relay, launcher, overlay protocol and backend-policy tests passed
  (38 cases, then seven ACR cases after adding the live path/name regression).

The current v1 Linux telemetry transport carries the three public shared-memory
pages. It does not carry the optional `ACRVehicleMemoryReader` data used by the
Windows host: normalized damage, handbrake, shift-light thresholds and wheel-radius
fallbacks remain unavailable. Rendering a damage widget successfully is not
evidence that these fields are supported.

Game/ZTMZ restart ordering, suspend/resume, ACR updates, and SteamOS Gaming Mode
still require additional live tests.

Linux cross-compilation was additionally checked on Ubuntu 24.04 with MinGW-w64
GCC 13 POSIX threads. All three helpers build as Windows x64 PE binaries and
import only Windows system DLLs. In an isolated prefix using the installed
Proton Experimental Wine runtime, the bridge loads with `LoadLibraryW`, the
injector prints its usage, and the relay's `--probe-only` path sends the expected
authenticated hello and `probe-ready` frames to a native Linux TCP listener.
These smoke checks do not exercise injection into ACR or the FMOD hook.
