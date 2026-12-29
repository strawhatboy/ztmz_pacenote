# DiRT Rally 2.0 telemetry

## Stage and car identification

The Windows reader and Proton relay read the scene loader's current location
and route strings at image RVAs `0x168cb80` and `0x168cbc0`. The game's getters
are `0x47e0f0` and `0x47e100`. For example, `usa_rally_01` and `route_5`
select the existing Fury Lake Depart pacenote file. This also identifies a
route when joining mid-stage. The local player's car code identifies the car.
Route selection retries while the game loads and resets on restart.

On Fury Lake Depart, the production reader identified the Ford Fiesta R5 and
its R5 class while receiving zero UDP packets. Run `Dr2Probe --identity` during
a stage to repeat this check using the desktop telemetry reader. Pacenote playback
uses the native track-coordinate distance, stage clock and vehicle speed.
The same memory poll supplies vehicle and wheel motion, G-forces, brake
temperatures, controls, gear, engine and shift RPM, damage and turbo pressure.
The collision and car-reset detectors compare consecutive racing frames.
The app opens no DR2 UDP port and does not configure the game's motion exporter.
The Proton helper transports the same snapshot over its private local TCP connection.

## Vehicle data

Public RPM uses the conversion from radians/second, `60 / (2 * PI)`.
The supported executable SHA-256 is

`C119F509FC315D8168AA7AAA5D0A1EE8E3570C7220BD6CBB2D337D6725D73442`

Vehicle wrappers are found through RVA `0x201b7b0`, count `0x201b930`.
The reader requires a unique mode-0 player wrapper, validates its vtable and
checks the physics pointer again before accepting the vehicle sample.
Physics-relative fields are handbrake `0x390`, car code `0x4d0`, idle/max engine
limits `0x6d0`/`0x6d4`, and encoded shift warning speed `0x804`.
Pointers are re-read rather than retained across stage reloads.

Unknown executable builds leave telemetry unavailable. The car-code
catalog distinguishes vehicles that share RPM fingerprints. Catalog reference:
[RallyGamer DR2 car list](https://www.rallygamer.com/downloads/dirtrally2/tools/dirt_rally_2.0_car_list.pdf),
cross-checked against installed car archive names.

## Turbo pressure (2026-10-17)

The verified Windows memory reader supplies `GameData.Turbo` with the native vehicle sample.
The in-game HUD getter at RVA `0x7313f0` reads physics `+0x2538`. Its update at
`0x74e750` smooths physics `+0x1388` minus `1.0` into that field. Publish this
displayed gauge pressure in bar directly; do not subtract atmosphere again or
use the normalized `turbo_pressure` audio parameter.

Turbo availability follows the game's HUD check (`0x1a6720` calling `0x7336c0`):
read the parameter pointer at physics `+0x1378`, decode its `+0x344` float by
multiplying its stored uint32 by `0x16889185` modulo 2^32, and require a finite
positive value. A non-turbo car is unavailable even if a pressure field contains
an old value. The native `-1` initialization sentinel, nonfinite readings and
readings above the decoded pressure limit (allowing 0.01 bar rounding tolerance)
are omitted. Valid negative gauge pressure and zero remain visible.

Read failures or partial reads omit only turbo telemetry, preserving handbrake
and shift RPM. Parameter and player-physics pointers are rechecked after sampling.
The existing executable hash and unique player checks still apply.
Unsupported builds and non-Windows readers leave turbo unavailable.

A read-only Fiesta R5 capture observed a decoded pressure limit of 3.5 and HUD
pressure from about -0.13 at low load to +2.50 at full boost. A subsequent recording
through the production C# reader, with a user-confirmed stage restart and drive,
reported -0.742 to +2.500 and returned to approximately -0.113 when paused at idle.
The user confirmed the native gauge spans -1 to 4. A non-turbo car has unit-test
coverage but has not been live driven for this change. Tests cover negative/zero/positive pressure,
non-turbo cars, invalid values, reset sentinels, failed/partial reads and pointer
replacement. `tools/Dr2Probe --turbo [seconds] [log-path]`
records the production memory reader without changing game UDP configuration.

## Native start sequence (2026-10-17)

DR2's UDP simulation clock is not a countdown signal. In the affected online
start, UDP advanced on entering the match while lap time stayed zero. The old
inference announced 5 at 21:19:08.340; the native start lights did not begin until
21:19:30.820. The previous time-trial-only inference has been removed entirely.

The read-only, executable-hash-gated reader follows the game's start-light
service: pointer RVA `0x1695150`, table at `+8`, index at RVA `0x16940e4`.
Native reset code `0x5a0b59` uses this lookup. The component must have vtables
`image + 0x127ae38` and `image + 0x127ae50` at offsets 0 and `0x10`.

The native HUD routine `0x5f008c` computes its displayed number as sequence
length (`+0xa5`, byte) minus current phase (`+0x20`, byte) minus one. The verified
rally configuration has seven phases: waiting (phase 0), 5–1 (phases 1–5), then
GO (phase 6). Each phase's kind at `+0x128 + phase * 0x88` must match waiting=0,
numbered=1, GO=2. Unknown layouts, including different rallycross sequences,
are rejected. The native updater `0x4b3be0` advances this phase; `+0xa4` is a
phase-change flag, **not** an active-countdown flag. We do not calculate the
number from either the native elapsed timer or UDP time.

The race-state poll runs at the configured memory refresh rate. The local racing
record and waiting lights allow silent stage preparation. Phases 1–5 announce the countdown
and phase 6 signals Go. A positive native stage clock also supports attaching
mid-stage when lights are unavailable. The pause screen sets its service flag
through `0x4d3f50` and clears it on resume. The same memory poll supplies driving telemetry.
Native transitions are deduplicated;
failed reads do not reset the last announced number, and missed numbers are
not replayed. A native waiting phase or a new stage resets the sequence.
Attaching during a countdown can announce the current native number only.
Windows and the Proton relay use the same executable hash and memory layout.
Unsupported builds report unknown race status. Service ownership and phase are checked again
after sampling to reject replacement/reset during the read.

### Pre-start calls

DR2 can report phase 0 without a car, and one capture showed a stationary car
at −20.215 m before it rolled up to −2.25 m. ZTMZ waits for an unpaused local
car with a zero stage clock, a speed below 1 km/h and a position within 5 m
behind the line. The five-metre window is a heuristic based on observed starts
at −2.5 to −1.4 m. On lap zero, it also covers the final 5 m of a wrapped route.

The stage welcome and leading negative-distance calls share a separate audio
queue. They can start once per attempt, subject to the existing welcome setting
and retry rules. The first numbered light interrupts this queue, even if a clip
is still decoding. A resume without a numbered light leaves the window open.
GO closes it if no number was seen. Driving and seeking past the start skip
negative calls while retaining the call at zero.

### Recorded starts

The live capture held native phase 0 from 21:19:03.918 until 21:19:30.820,
then recorded phases 1–6 at 21:19:30.820, 31.829, 32.838, 33.847, 34.858 and
35.815. Positive UDP lap time arrived at 21:19:35.841, still at distance
-2.1937714 m. GO remains based on positive lap time, not crossing distance zero.
The precise online event subtype was not recorded. This capture does not claim
coverage of every DR2 mode.

A further live run through the production C# `DirtGameDataReader` entered
RaceBegin at 21:27:50.619 and emitted no numbered cues during the wait. It emitted
5, 4, 3, 2, 1 at 21:28:06.158, 07.163, 08.159, 09.169 and 10.167 respectively,
then Racing at 21:28:11.159 and Paused at 21:28:59.835. An independent production
memory observer recorded the same phase sequence. These were observer events;
the user's already-running WPF app still contained the old DLL during the check.
All 101 focused DR2 tests passed; both portable and Windows targets built.

Countdown and GO cues use immediate system playback. Session state is published
before the first telemetry event, with the current GameData snapshot available.
Tests cover early advancing UDP, missing memory, native phases, pause/deduplication,
missed samples, clock resets, restart, menu/uninitialization, invalid layouts,
service replacement and partial-read failure. To record the production memory
reader independently of UDP, use `tools/Dr2Probe --countdown [seconds] [log-path]`.

## Component damage

Read-only Windows sampling uses the same hash-gated player-vehicle identification,
at most five times per second. The damage interface at physics + `0x2bd0` points
to itself; values start eight bytes later. Native component getter `0x751260`
uses component 3 for engine (offset 0), 7 for radiator (offset `0x80`), and 6
for gearbox (maximum of offsets `0x0c` and `0x84`). These identities are confirmed
by the game's own engine/radiator/gearbox sound parameter consumers.

The configuration pointer is at damage state + `0x440`. Engine effect onset is
the minimum of configuration offsets `0x1f4`, `0x1fc`, `0x204`; radiator uses
`0x1ec`; gearbox uses the minimum of `0x2a0`, `0x334`. Native `0x743570` maps
raw damage to effect with clamp((damage - onset) / (1 - onset), 0, 1).
ZTMZ retains raw damage and onset, and projects effect into four severity buckets.
Those buckets are ZTMZ's convention, not a native severity enum or measured
remaining component lifespan.

Live Fiesta R5 values were engine 0, radiator 0, gearbox 0.000166667; their
effect onset values were respectively 0.3, 0.7, 0.3, so all remain healthy in
the dashboard projection. Damaged-state UI comparison has not been performed.
Gearbox is retained as its own component, rather than falsely mapping it to
differential damage.

### Four corners and bodywork (2026-10-11)

Offsets below are relative to `owner + 8`, except the discrete tyre states.
The wheel order is rear-left, rear-right, front-left, front-right. The native
puncture voice routing at `0xb2108e` distinguishes these positions; the live
front-right state of 2 was independently confirmed by the user as a front-right
blowout. Physics wheel records (`physics + 0x1480 + index * 0x420`) also carry
the index at `+0x28` and separate front/rear and left/right coordinates.

| Component | Value offset | Configuration onset | Provenance |
| --- | --- | --- | --- |
| Bodywork | max(`0xa4`, `0xa8`) | 0 | Native component 0, `0x751288`; Bodywork/Brakes/etc. component ordering in `0x11bda0` |
| Damper | `0x10 + index*4` | `0x84` | Effect 0; native suspension combiner `0x751a60` |
| Spring | `0x20 + index*4` | `0xb8` | Effect 1; same suspension combiner |
| Brake | `0x30 + index*4` | `0x18c` | Effect 6; `0xb18375` feeds the `damage_brake` parameter |
| Wheel geometry/impact | `0x8c + index*4` | min(`0xc0`, `0xec`, `0xf4`, `0xfc`) | Effects 2–5; effect 8 uses `0x104` as failure threshold |
| Tyre state | **owner** `+0x120 + index` byte | discrete | `0x732190 -> 0x57d550`; voice consumers distinguish 1 (puncture) / 2 (blowout) |

Damper and spring raw entries remain separate; shared suspension severity uses
their maximum. Tyre states are not a remaining-tread percentage: ZTMZ maps 0 to
healthy, 1 to severity 3 and 2 to severity 4, preserving the native integer.
Invalid new component values are omitted rather than reported as healthy.
The four corner groups remain marked incomplete; these fields do not expose
every possible physical part in the game.

The production reader was run against the paused live game: it reported 20
normalized components, front-right tyre state 2, nonzero front-wheel geometry
damage, and bodywork/radiator damage of 1. Healthy and damaged severity branches,
corner isolation, invalid values and raw-value retention are covered offline.
No memory writes, injected probes or render-thread callbacks are used.

## Validation

### Native retirement/result state (2026-10-13)

The 264-byte UDP packet has no verified retirement field. Do not turn silence,
zero speed, a damaged engine, or incomplete stage distance into retirement.
The supplemental **Windows** reader now uses the game's local-player result
record, under the same executable SHA-256 gate above. WPF and Windows Avalonia
share it with the Linux Proton helper.

Native evidence (all addresses are RVAs in that verified executable):

- `0x559f10` returns the player manager at `0x16951e8`.
- `0x42abc0` locates the local player in manager `+0x30` (pointer array),
  `+0x40` (count). The entry must have type 3 at `+0x2c` and the local ID at
  `+0xbc`. The local ID comes from `*( *( *(image+0x1695150)+8 ) +
  8 * *(int32*)(image+0x16940c4) ) + 0x2a` (uint16).
- `0x509bd0` searches the race manager at `0x1695240`, array `+0xaca0`,
  uint64 count `+0xacb0`, for a result record whose `+0x40` equals that player.
- `0x4c5110` decodes result-record `+0x18` by XOR with the low 32 bits of
  the process key at `0x15d8510`; key accessor is `0xa0c00`.
- `0x4c6060` maps the decoded enum to names: 0 Finished, 1 TimedOut,
  2 Eliminated, 3 Racing, 4 TerminalDamage, 5 Retired, 6 Disqualified,
  7 Griefing, 8 Disconnected, 9 Spectated, 10 None. The UI consumer at
  `0x280bc0` also compares the decoded value with 5 before selecting `retired`.

The reader bounds pointers/counts, requires an unambiguous matching player/result,
rejects unknown state values, and rechecks ownership during a snapshot. It polls at the configured memory refresh rate.

On 2026-12-24, Career Rally at Ascenso por valle el Gualet in Spain had 150
player entries and 150 race records. The local player and matching record were
both at zero-based index 30. RC30 rejected the entire session because each
count exceeded 64. Reading each pointer table in a single bounded request
restored stage detection on the same grid at -19.43 m. The patched WPF build
then counted down from 5, entered Racing and read 31.75 m. The driver heard
pacenotes. The DLL extracted from RC30 still returned no race state during
that same stage, even with the lights at phase 6. The 64 KiB bound is the
transport's per-read limit. No game-specific field size is assumed.

Regression tests simulate three consecutive Spanish stages with reused and
replaced race records, late route identification and a break between stages.
They verify route selection, distance reset and countdown events. A separate
two-car simulation checks that local progress continues when the opponent
finishes, the result table changes order and the opponent disconnects.
Live verification of a stage transition and a multiplayer rally lobby remains open.

Only a terminal state **after observed Racing and a started stage in the same
record** emits a result. Native Retired/TerminalDamage/Disqualified/TimedOut map
to shared Retired/Crashed/Disqualified/TimeOut and the existing `system_retired`
voice. No finish time is fabricated and no completed replay is saved. Repeated
results are latched; delayed UDP racing packets cannot revive the ended attempt.
Restart/grid/menu transitions clear the old racing observation. Attaching to an
old result screen, changing player records, or losing memory reads does not
fabricate a new result. Native Finished emits a normal finish. The optional
official finish time comes from the local VehicleRaceInformation last-lap
accessor. An unavailable time still allows a finish event and end-of-stage cue.

Live validation: during the user's 2026-10-13 test, the same player result record
reported **Racing at 18:35:00.054** and **Retired at 18:36:12.235 (+08:00)**,
matching the user's manual retirement. Earlier time-trial entry/menu transitions
produced None/Racing/unavailable, not Retired. Raw local evidence is in the ignored
`tmp/dr2-race-state-20261013.log`. This validates the native signal; audible
end-to-end playback still requires running the rebuilt application. Terminal
damage, timeout and disqualification mappings are source-backed and tested
offline, but have not been live reproduced.

`tools/Dr2Probe` supports `--race <seconds> <new-log-path>` to capture only
changes through the same hash-gated production memory reader, independent of
UDP. It never writes to the game. Example:

```powershell
dotnet run --project tools/Dr2Probe -- --race 300 tmp/dr2-race-validation.log
```

`Dr2RaceStateMemoryTest` and `Dr2RetirementTest` cover decoding, player isolation,
ambiguous/changed ownership, unknown values, UDP-stop polling, result deduplication,
stale finish-time precedence, pause, restart, a second attempt, pre-start exit,
normal completion and DR1 isolation. Together with the existing DR2 and shared
ending-voice tests, 73 focused cases pass.

### Previous telemetry validation

Twenty-one focused tests cover memory validation, UDP conversion, startup ordering,
handbrake wait, countdown pause/restart, damage validation, and Go before crossing
the starting line. A live sample
identified Ford Fiesta R5 (`fr5`), R5 class, Fury Lake Depart, 7400 RPM maximum,
7033 RPM shift warning, and valid handbrake input. The user confirmed Fiesta R5,
not Fiesta R5 MKII. Final audible countdown synchronization still needs UI/game
verification; packet timing alone is not an audio end-to-end test.
