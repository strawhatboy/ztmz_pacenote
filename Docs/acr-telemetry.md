# ACR telemetry field sources

## Shared-memory conversion

The Windows reader and Proton relay share `ACRGameDataConverter`. The converter
uses the formatted lap clock when the integer millisecond clock is absent,
reports stage length and bounded completion, and reads the player position from
slot zero in ACR's single-player layout (where `activeCars` can remain zero).

Physics `MaximumRPM` is an integer at byte 588, not a float. Brake temperatures
are Kelvin in the native writer and are converted to Celsius. Wheel angular
velocity requires a radius before conversion to km/h. Steering retains its sign:
left negative, right positive. Clutch uses `1 - raw`, matching the game's own
telemetry presentation.

### Beta compatibility check, Steam build 26756580

The input SHA-256 in `acr.exe.i64` matches the installed `acr.exe`
(`184CAD45FB68C01B80C776BF8C17065705367DFE447F562F57151FAEEBF3112D`).
The game creates 1,552 bytes for graphics, 800 for physics and 820 for static
metadata. ZTMZ reads the 1,532-byte graphics prefix through the last flag used by
the diagnostic probe. A live dashboard frame requires successful reads from
both graphics and physics. Track and car metadata can arrive separately.

On 2026-12-03 the production reader opened all three live pages on Windows.
The game reported `威尔士 哈夫伦森林`, a stage length of 12,077.946 m, and
`Hyundai i20N Rally2`. At idle the dashboard received 1,856 RPM, a 7,500 RPM
limit and live force feedback. During the drive, speed reached 67.39 km/h.
The brake input reached 100% at 65.45 km/h and the car came to a stop.
The graphics status stayed `AC_OFF` throughout acceleration and braking.
The formatted clock subsequently advanced while the integer clock stayed
at zero. Replaying 2,632 captured samples through the dashboard converter
reproduced the reported speed, distance, pedal inputs and formatted clock.

The supplemental reader selects a layout by executable SHA-256. On this stage
it identified the Hyundai pawn, its damage component with 27 named parts, and
the local player's RallyManager and RaceStateData in phase 6 (Running).
The Hyundai supplied four shift thresholds (6700, 7000, 7250 and 7300 RPM),
five forward gears, a 525 RPM minimum idle and four 0.324 m wheel radii.
The game's named handbrake serializer and its physics-page writer identify
the control fields used by the reader. The separately checked FMOD bridge
continues to supply spoken pacenotes and countdown events.

## Windows supplemental reader

`ACRVehicleMemoryReader` supplies fields missing from shared memory using read-only
process access. Both WPF and Windows Avalonia use this same implementation.
Executable verification runs asynchronously; unverified builds retain normal
shared-memory telemetry without enabling version-specific reads.

The two verified executable hashes and their offsets are in
`src/ZTMZ.PacenoteTool.AC/ACRMemoryLayout.cs`. New hashes require an
independent layout check and an on-track read before enabling the supplement.

The local player/controller/pawn chain identifies the current vehicle. Ownership,
vtable, pointer stability and value bounds are checked before accepting a sample.
Menus, loading and vehicle replacement can temporarily make the supplement
unavailable; the reader retries without blocking the telemetry timer on discovery.

| Field | Native source |
| --- | --- |
| Handbrake | Simulation control value, including forced-handbrake flag |
| Shift-light thresholds | Vehicle parameters' four RPM thresholds, first and last |
| Maximum forward gears | Engine gear-ratio array, excluding reverse and neutral |
| Idle RPM | Engine parameters' serialized `minIdle` value |
| Wheel radii | Each owned wheel's cylindrical rigid-body radius |

On 2026-10-11, live Citroen Xsara WRC telemetry showed five forward gears,
7500 maximum RPM, 525 minimum idle RPM, 6700–7300 shift thresholds and 0.324 m
wheel radii. Handbrake transitions 0 → 1 → 0 and negative/positive steering
were captured through the production reader. These are observed values, not
defaults for other vehicles.

## Limits and validation

Suspension travel is available; suspension velocity has no verified source and
is not fabricated. The displayed lap clock is not
claimed to include penalties. Under Proton, the Windows relay runs this same
reader and forwards its results to Avalonia. Starting the relay currently
requires the live bridge compatibility check to succeed or receive confirmation
for an unverified pair. If bridge startup fails, the relay exits.

`ACRTelemetryTest` covers raw layout, units, unavailable fields, malformed data,
vehicle ownership and pointer replacement. Together with the existing ACR tests,
180 ACR/KT tests passed including the damage and shift-warning additions. Live control verification does not replace
end-to-end dashboard/replay testing across vehicle changes.

## Component damage

The Windows C# reader samples the current pawn's `UCarDamageComponent` at 5 Hz.
It does not add work to the injected bridge or the game's render thread.
Both actor component arrays (0x280 / 0x290), the build-specific component vtable,
owner, part outer, array bounds and pointer stability are checked. Parts are
at component+0x118; each part exposes InstanceId at 0x58, maximum life at 0xb8,
state definitions at 0xc0, state index at 0x130 and remaining life at 0x134.
The reader resolves part names with the FName pool for the selected executable.

State index is not severity: New and Normal both have native Type=1 and map to
healthy. Light/Severe/Critical map to severity 2/3/4. Native state definitions
provide vehicle-specific thresholds; no generic damage percentage is guessed.
All parts retain life, maximum life and native state in `CarDamageSnapshot`.
Existing dashboard fields receive engine, radiator, corner brakes/suspension/
wheel geometry, bodywork and differential damage. Other parts retain distinct
`acr.*` component IDs; gearbox failure is not mislabeled as engine failure.
Tyre damage, fuel and tyre pressure are not inferred from these parts.

Live production-reader validation on 2026-10-11 read 27 healthy parts in ACR.
Twenty supplemental reads including damage averaged 1.11 ms, maximum 1.64 ms,
in the ZTMZ process. Actual damaged-state visual testing remains outstanding.
