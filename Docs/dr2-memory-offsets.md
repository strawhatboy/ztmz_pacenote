# DiRT Rally 2.0 memory offsets

Status: **partial UDP replacement.** The pacenote-critical fields are solved and
verified; suspension and brake temperatures are **not** solved. See
[Unsolved](#unsolved) before assuming completeness.

All offsets are relative to the `physics` pointer, reached from the local player
vehicle wrapper:

```
vehicle = mode-0 entry in array at imageBase + 0x201b7b0 (count at +0x201b930)
          validated by vtable == imageBase + 0x1400c30
physics = *(uint64*)(vehicle + 8)
```

The executable must match SHA-256
`C119F509FC315D8168AA7AAA5D0A1EE8E3570C7220BD6CBB2D337D6725D73442`
(version 1,18,130,9032). The installed build was confirmed to match.

## Verified fields

Verified by value-matching against the UDP packet across **three independent
captures**, then confirmed live by reading memory only and diffing against UDP
over 452 samples. `max |diff|` was `0.0000` for every field except the wheel
speeds, which differ by `0.0077` km/h from float rounding in the ×3.6 conversion.

| Field | Offset | Type | Conversion |
|---|---|---|---|
| Speed | `+0x2508` | float | m/s → ×3.6 for km/h |
| RPM | `+0x13d8` | float | ×10 |
| Gear | `+0x1448` | **int32** | — |
| Throttle | `+0x0388` | float | 0–1 |
| Brake | `+0x134c` | float | 0–1 |
| Clutch | `+0x0398` | float | 0–1 |
| Steering | `+0x0380` | float | — |
| Position X/Y/Z | `+0x02d0` / `+0x02d4` / `+0x02d8` | float×3 | contiguous vec3 |
| Wheel speed FL | `+0x1888` | float | m/s → ×3.6 |
| Wheel speed FR | `+0x1ca8` | float | m/s → ×3.6 |
| Wheel speed RL | `+0x20c8` | float | m/s → ×3.6 |
| Wheel speed RR | `+0x24e8` | float | m/s → ×3.6 |

Implemented in `src/ZTMZ.PacenoteTool.Codemasters/Dr2DerivedTelemetry.cs`.

### Which wheel is which is unproven

The four wheel-speed offsets are individually correct, but the mapping of
offset → corner has **not** been established. The matcher cross-matched them
(FL's best candidate was sometimes the offset also reported for RL). Treat the
corner labels as provisional until confirmed with a single-wheel test, e.g.
locking one wheel and observing which offset drops.

## Derived fields

`lapDistance`, `completionRate`, `gLong` and `gLat` are **not stored** as plain
floats — every scan failed to find them, which is consistent with the game
deriving them. `Dr2DerivedTelemetry.Tracker` computes them instead:

- `lapDistance` — integrate position deltas (ignore steps > 50 m as teleports)
- `completionRate` — `lapDistance / trackLength` (trackLength is UDP byte 244)
- `gLong` — differentiate speed
- `gLat` — speed × yaw rate

These have **not** been validated against UDP yet.

## Unsolved

Suspension (×4), suspension speed (×4) and brake temperature (×4) were **not
found**. Four approaches failed:

1. Float scan over the first 12 KB of `physics`
2. Float scan over 64 KB
3. Int16/int32/float scan with scale detection over 16 KB
4. Nine physics-relative sub-struct pointers (`+0x0100`, `+0x0190`, `+0x03c0`,
   `+0x04d0`, `+0x05a0`, `+0x11a0`, `+0x1330`, `+0x1360`, `+0x2bd0`), reading 32
   floats each

The UDP fields do vary strongly (suspension −178…+95, brake temps 20…57 °C,
~2700 distinct values), so this is a location problem, not a data problem.

### Dead ends — do not repeat

**The wheel array at `physics + 0x1530`, stride `0x420`** is real — accessor
`sub_140731220` reads `*(uint64*)(1056*index + physics + 5424)`. But it is **not**
where suspension or temperatures live. The three getters that looked promising
(`sub_140733CB0`, `sub_140733D00`, `sub_140733D50`) all read a **global
singleton** (`off_1415BB178`), not the wheel pointer — the aggregation loop in
`sub_140DA3720` passes `v10` from that singleton, not `v12` from the wheel
accessor. Correlating the wheel array against suspension gave ≤0.47 and identical
results for all four wheels, which is what exposed the error.

### Suggested next step

Find the **UDP packet builder** — the function that fills the 66-float packet —
and read where each float comes from. `sub_1403CECA0` is only the config parser
(it reads the `extradata` string and `127.0.0.1`), not the sender. Tracing the
sender gives ground truth for every field at once instead of guessing offsets.

## Confirmed against decompilation

These were checked against Hex-Rays output and match the documented values:

| Accessor | Reads | Matches |
|---|---|---|
| `sub_1407316E0` | `*(float*)(*(a1+8) + 912)` | handbrake `+0x390` |
| `sub_1407313F0` | `*(float*)(*(a1+8) + 9528)` | turbo pressure `+0x2538` |
| `sub_1404C6060` | race-state name strings | enum order in `Dr2RaceState` |

The race-state strings confirm the order:
`stateFinished, stateTimedOut, stateEliminated, stateRacing,
stateTerminalDamage, stateRetired, stateDisqualified, stateGriefing,
stateDisconnected, stateSpectated, stateNone`.

## Tooling

In `tools/Dr2OffsetScan/`:

| Script | Purpose |
|---|---|
| `capture.ps1` | Dump a window of `physics` alongside UDP ground truth to NDJSON |
| `capture-wheels.ps1` | Probe the wheel array specifically |
| `probe-substructs.ps1` | Probe the nine sub-struct pointers |
| `validate-live.ps1` | Read memory only, diff against UDP in real time |
| `Dr2OffsetScan.exe --match` | Float value-matching with scale detection |
| `--matchint` | int32 scan (this is how gear was found) |
| `--matchtyped` | int16/int32/float scan with scales |

IDA batch scripts in `C:\Users\Andy\lab\_ida-probe\` run via:

```powershell
idat64.exe -A -S"script.py" -L"log.txt" "dirtrally2.exe.i64"
```

## Two bugs worth remembering

Both produced **confident wrong answers** and would have shipped broken code:

1. **Correlation alone is not enough.** Pearson correlation reported `r=1.0000`
   for `gear` at `+0x1448` (actually correct, but read as float it returned 0.0)
   and for `lapDistance` at offsets reading 9.17 against a true 4538. Always
   verify by value, with scale detection.

2. **Degenerate matching.** Brake and clutch are zero for ~96 % of a capture, so
   any near-zero offset "matched" them on the inactive samples. This reported
   both at `+0x038c`. Score only on samples where the signal is away from its
   median; the true offsets are brake `+0x134c`, clutch `+0x0398`.

## Environment notes

- IDA Pro 8.3 portable at `F:\IDA_Pro_v8.3_Portable`; the analysed database is
  `N:\SteamLibrary\steamapps\common\DiRT Rally 2.0\dirtrally2.exe.i64`
  (317 MB). Close the GUI before running `idat64`, or it cannot lock the `.id0`.
- `idat64` decompiles via Hex-Rays; scripts write to files and only the relevant
  excerpts need reading.
- The game must be running and on track for captures; UDP is already enabled on
  port 59996 in `hardware_settings_config.xml`.
