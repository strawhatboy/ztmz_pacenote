# DiRT Rally 2.0 memory offsets

Production DR2 telemetry uses the memory reader on Windows and through the Proton helper. Native wheel telemetry now has static
and recorded-capture evidence. On a live 6.68 km stage, the game's own
stage-distance calculation matched UDP in every on-stage sample. The production
reader uses that calculation and the local race clock to drive pacenote playback.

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

The four standalone wheel-speed offsets in this initial table are provisional.
Use the corner mapping and formulas from the native callbacks below.

## Native motion telemetry

`sub_140529980` passes the `motion_platform` UDP configuration to
`sub_140DA23A0`. Its UDP object uses `sub_140DB0A00` to register the 66
descriptors for `extradata=3` in packet order. `sub_140DBBFF0` calls their
getters through `sub_140DA7310`, writes four bytes per descriptor and calls
`sendto`. These addresses use the analysis image base `0x140000000`.

### Wheels

`sub_1407317E0` returns the inline wheel state at
`physics + 0x1480 + 0x420 * wheelIndex`. The UDP descriptors establish the
order as rear left, rear right, front left, front right.

| Field | UDP float slots | Read from each wheel |
|---|---|---|
| Suspension travel | 17–20 | `float(+0x84) × 1000` in mm |
| Suspension velocity | 21–24 | `float(+0x80) × 1000` in mm/s |
| Wheel speed | 25–28 | `float(+0x104) × float(+0x68)` in m/s |
| Brake temperature | 51–54 | `float(+0x13c) − 273.15f` in °C |

Replaying 3,236 paired samples from `dr2-scan7.ndjson` matched 3,226 samples
per corner for suspension travel (0.2 mm), suspension velocity (1 mm/s) and
wheel speed (0.025 km/h). Brake temperature matched 3,233 samples per corner
within 0.01 °C. The larger deviations cluster in the same frames across
corners, consistent with the packet and memory read sampling different ticks.
The wheel-speed formula also matched over 99% of samples in captures 3 and 4.

### Stage distance and timing

The stage-export update `sub_140534770` builds the snapshot that the UDP
getters receive. It reads the track manager also stored at
`imageBase + 0x1588800`. The manager's range at `+0x290/+0x298` contains
entry pointers. The exporter matches each entry's owner vehicle
(`*(*(entry + 0x120) + 0x30)`) to its local vehicle. For a matching entry,
`sub_140920B50` compares the track coordinate at `entry + 0x7c` with the
origin at `*(entry + 0x18) + 0x80`. Each descriptor contains the length,
orientation flags and a coordinate at offset 8. The game subtracts the
coordinate values and applies sign and clamp or wrap from the flags. The
result is copied to snapshot `+0x90` and becomes UDP byte 8.

The same snapshot carries stage time at `+0x9c`, completion at `+0xa0`,
last lap time at `+0xc0` and track length at `+0xc4`. The exporter resolves
the active stage by looking up the unsigned ID at `trackManager + 0x280`
in the map at `trackManager + 0x80` through `sub_14092D800` and
`sub_14092B160`. It takes the stage's first segment with `sub_14092C780`
and copies the float at segment `+0xc8` into the track-length slot. Lap
time and last lap time come from virtual methods on the local
`neRacing::VehicleRaceInformation` component at vtable offsets `+0x58`
and `+0x168`, respectively, and pass
through `sub_140929880` to convert the native time to seconds. Completion
uses the component's `+0xa8` virtual method. Resolving those methods to
stable in-memory inputs remains open. The older `Dr2DerivedTelemetry.Tracker`
has no callers. Its `DistanceTravelled` accumulates movement in either direction and cannot
serve as stage progress.

`tools/Dr2OffsetScan/capture.ps1 -CompareStageDistance` logs the native
coordinate calculation beside UDP. The probe checks the executable hash.
Its ownership, sign, forward, reverse and wrapping cases passed on synthetic
memory. On 2026-12-01 the probe recorded 16,370 samples during a WPF run on a
6,681.61 m stage. All 16,369 packets with a positive track length matched the
memory distance exactly, from −2.389 m at the start line through 6,683.429 m
just past the finish. This included all 16,003 samples with a running stage
clock. In the final packet UDP cleared the track length and distance to zero
while memory still returned 6,684.062 m. A consumer needs a separate indication
that the stage has ended before using that coordinate for pacenotes. A live
restart remains untested.

The motion reader projects the acceleration vector at vehicle `+0xc930`
onto the physics right and forward axes at `+0x2f0` and `+0x310` and scales
by 0.10193679, matching the two native G-force getters. The gear-ratio count
at physics `+0x4d8` includes reverse. The clutch getter reads `+0x39c`.
The current race information also supplies sector splits, lap count and position.

## Earlier suspension and brake-temperature searches

The following scans did not identify the field layout before the UDP
descriptors were traced:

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

#### A different UDP sender was ruled out

`sub_140CA1E60` is a UDP sender reached through the socket wrapper
`sub_140CA20D0` (which calls `sendto`):

```c
v5 = *(_WORD *)(a2 + 1278);
v7 = v5 + *(_WORD *)(a2 + 2540);
if (v7) {
    memmove(a1 + 58, (void *)(a2 + 18),   *(WORD *)(a2 + 1278));
    memmove(a1 + 58 + v5, (void *)(a2 + 1280), *(WORD *)(a2 + 2540));
    sub_140CA20D0(..., v7 + 2);
}
```

This function copies a prepared payload and adds a two-byte header. The
configured motion exporter sends the 264-byte payload directly through the
separate `sub_140DBBFF0` callback described above.

#### The vehicle object was also scanned

The vehicle wrapper (`*(vehicle + 8)` → physics) was scanned directly over its
first 8 KB, plus 24 pointer targets found inside it. Suspension gave apparent
correlations of 0.996 / 0.978, but **brake temperatures gave −0.999 for all four
wheels against a single float**, which is impossible: the four UDP temperatures
are genuinely independent (FL 20.3–56.7 °C with 2698 distinct values, FR
20.3–58.2 °C with 2699). The cause was only 32 samples; during that window every
temperature was cooling monotonically, so any decreasing float matched them all.

### A trap worth avoiding

**A genuine per-wheel field must discriminate.** If a candidate float correlates
equally with front-left, front-right, rear-left and rear-right, it is a shared
monotonic quantity (session clock, ambient temperature, air density), not a
per-wheel value. `tools/Dr2OffsetScan/verify-discriminating.ps1` encodes this
test: it reports `spread = best correlation − worst correlation`, and only
candidates with spread > 0.3 are credible.

Sample count matters more than it appears. Two captures were invalidated by
having 32 and 72 samples; correlation over a few dozen monotonic samples will
manufacture convincing nonsense. Require at least a few hundred.

### Rate limit to fix first

Reading 8 KB per UDP packet caps the capture at ~1 Hz, which is far too slow.
Brake temperatures change over minutes, so sampling them at 1 Hz is fine —
capture the vehicle buffer once per second and correlate across seconds, instead
of tying the read to packet arrival. Suspension needs a high rate; temperatures
do not, and mixing the two requirements is what starved both captures.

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
