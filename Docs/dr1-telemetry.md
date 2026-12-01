# DiRT Rally telemetry

WPF and Avalonia read the 32-bit Steam `drt.exe` directly on Windows. On Linux,
select the Windows build of DiRT Rally in Steam using Proton. The bundled DiRT
helper reads the same executable inside the game's prefix and returns snapshots
over a private local TCP connection. The supported executable's SHA-256 is
`0B0650F67045E360053FBE61F2F9619C48D7D81F19BB7358AE46438BB7624ED8`.

DR1 has a memory refresh setting (60 Hz on Windows, 20 Hz under Proton).
Loading an old game profile removes the obsolete ZTMZ UDP setting. DR1's own
motion-export configuration can still serve other applications.

## Sources in the game

Addresses below are IDA virtual addresses for this build with base `0x400000`.

- The stage exporter at `0x6770f0` selects the local vehicle's track entry.
  Coordinate subtraction at `0x9e38f0` supplies stage distance, including
  reverse and closed routes. The race component supplies the clock and splits.
- The scene loader at `0x760440` stores the track model and route tokens.
  The catalog maps DR1's route IDs to the existing pacenote filenames. Its
  rally routes include DR1-specific assignments for layouts 3 and 5.
- The vehicle constructor at `0x9852f0` retains the active car model. The
  reader checks ownership in both directions and resolves the three-character
  code against the installed car models.
- Start-light HUD code at `0x7056d0` supplies the countdown. The stage result
  check at `0x59dae0` and retirement test at `0x59dca0` distinguish finish,
  retirement, terminal damage and disqualification.
- The motion getters at `0x84a5e0`, `0x82dfb0` and `0x82e0c0` supply car
  and wheel dynamics. G-forces use changes in native velocity. Handbrake input
  also drives the game's audio at `0xaa9c10`. Shift lights retain the DR1
  thresholds used by the dashboard.

Run `dotnet run --project tools/Dr2Probe -- --dr1 30` during a Windows stage
to print the production reader's stage, car, distance, clock and dashboard values.
