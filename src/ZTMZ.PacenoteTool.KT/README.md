# KT integrations

The KT provider offers experimental single-player support for WRC 7, WRC 9
and WRC Generations on Windows and [Linux with Steam Proton](../../Docs/KTProton.md).

ZTMZ checks live pacenotes and telemetry independently. A different executable
hash alone does not rule out a compatible edition. The Steam builds listed in
the capture notes are the ones tested. Other editions, including Epic, still
need in-game verification.

For WRC 7 and WRC 9, live calls require a compatible audio interface and the
installed pacenote definitions. Missing car, stage or localization data can
disable telemetry while the co-driver continues to work. ZTMZ leaves the
in-game co-driver enabled and skips calls it cannot identify.

## WRC Generations

`WrcGenerationsPacenoteCatalog` resolves programmer-sound names using locally
extracted game configuration. It preserves atom order and repeated calls, rejects
missing atom references, and leaves immersion/unknown resources unresolved.
The game data is not embedded or redistributed in this assembly.

WPF and Avalonia discover the same provider and show memory refresh and live bridge settings.
Select the game, start WRCG, then use
"Connect live pacenotes" in its settings and accept the injection confirmation.
The status changes to connected only after the injected worker sends READY.
It does not silently inject. Restarting ZTMZ reconnects to a still-injected game.

The DLL hooks FMOD 2.02.06's pacenote event start and sound-info lookup. Only a
successful Atom_/Block_/IMMERSION_ lookup within two seconds of a pacenote start is sent;
one start is consumed once. This matches the earlier captured order but is not
proof against all preloading/caching behaviors. A short live end-to-end check is
still required. No original audio is suppressed. The callback queue is bounded;
only the worker touches the pipe. Calls older than 500 ms are dropped, queues
are discarded on reconnect, and a heartbeat detects a departed host.

MALE/FEMALE prefixes are removed for lookup. IMMERSION resources are logged,
not interpreted as countdown/Go/finish. Debug logs include the source tick,
arrival age, mapping, dispatch state and telemetry Go timestamp; native counters
report uncorrelated lookups and stale/queued calls every five seconds.
WRCG live calls are accepted during RaceBegin/CountingDown after core preparation
completes, without forcing Racing early. Pending calls are invalidated on a new
session. The telemetry-triggered Go cue is not yet synchronized to the game's
actual countdown; compare the diagnostic timeline before assigning sound events.

The catalog audit with the packaged data.zdb resolved every block in the
tested WRC Generations and WRC 9 tables (6,404 and 4,064 blocks respectively).
Both tables use PN_LRChicane / PN_RLChicane for the first turn, PN_Twisty_L/R
for graded alternating turns and PN_DonutCounter for counterclockwise donuts.
Standalone sand, dirt, before_junction, around_statue, between_rails and
tightens_8 lack an equivalent in the packaged vocabulary. None occurs in
the audited blocks. An unresolved atom still suppresses the entire block.

WRC 7 uses its own detailed-to-accessible grade conversion for turns and
tightening calls. With the corresponding mode selected, the catalog audit
resolved 130 detailed and 93 accessible sounds, plus 151 detailed and 80
accessible merged calls. Unknown mode still rejects conflicting candidates.
Probe and extraction instructions: `tools/WrcGenerationsProbe/README.md`.

## Telemetry foundation

Chicane mapping distinguishes the first turn from the entry side. Following the
in-game direction clarification, `CHICANE_RIGHT` (PN_RLChicane) maps to ZTMZ's
`left_entry_chicane`, and `CHICANE_LEFT` (PN_LRChicane) to `right_entry_chicane`.
The explicit `CHICANE_LEFTENTRY` / `CHICANE_RIGHTENTRY` atoms retain their named
entry side. Do not collapse these four atoms into two same-prefix aliases.

The token audit also distinguishes `keep_into` (linking hold/into) from `keep_in`
(inside line), retains emphasis in `def_dont_cut` with important/dont_cut, and
supports tightening to 7. `DONUT` is counterclockwise: the installed GUI maps
PN_DonutCounter to frame 93, Turns_L_TurnAround / XL_Turns_L_TurnAround; the
decoded atlas visibly confirms its arrows. It maps to `reverse_donut`.

The official data.zdb now defines under_bridge, under_arch, go_back, forest and
canyon in all ten token languages. These are data additions, not runtime-injected
tokens. `around_panels` uses the existing around_sign token. Existing voice packs
may lack recordings for the new tokens; a complete token mapping does not imply
complete audio coverage. Original game speech remains enabled. Do not substitute
bridge/over_bridge for under_bridge or invent directional audio fallbacks.

`_for` still uses the existing into approximation. The text "pour" alone does not
establish a distinct timing interval, so this audit does not invent one. Unused
atoms absent from the official vocabulary remain rejected rather than guessed.

On the verified WRCG build, the reader samples the active stage, selected vehicle,
race timer, vehicle dynamics and result from memory. The Proton relay supplies
the same samples to the Linux app. The game settings expose the memory refresh
rate and the live pacenote bridge. Loading an older ZTMZ profile removes its
UDP endpoint and preserves its bridge preference. See
`Docs/WrcGenerationsLifecycle.md` for the tested build and capture evidence.

Native source is in tools/WrcGenerationsProbe/Bridge.cpp. The KT project compiles
and stages the DLL/injector incrementally on Windows; shared KT.GameProvider.targets
includes assembly, translations, native files and MinHook license in both hosts.
The WPF batch staging paths restore these after clearing the games directory.
The archive loader reads installed PKGs without modifying or redistributing them.

Offline validation:
```
dotnet test src/ZTMZ.PacenoteTool.Portable.Tests --filter FullyQualifiedName~WrcGenerations
dotnet run --project tools/WrcGenerationsProbe/Replay -- <telemetry.bin> <game-directory> <data.zdb>
```
The tests cover units, malformed packets, setting preservation, late attachment,
clock correction, mapping and named-pipe readiness/stale-message rejection.
