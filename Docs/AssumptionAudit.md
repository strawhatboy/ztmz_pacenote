# ZTMZ assumption audit

## Scope and evidence

The review screened 766 tracked source and UI files under `src` for fixed limits, first-item selection, implicit defaults, timing policies and fallback behavior. It also searched build scripts, packaging and tools for repeated limits. The count excludes test projects and common generated or vendor paths. The review followed high-impact matches into the readers, shared playback, scripts, replay and dashboards. A search can miss encoded assumptions or relationships between fields.

The DiRT registry evidence below comes from the installed executables matching the hashes in `Dr1MemoryReader` and `Dr2VehicleMemory`. The WRC Generations check includes a live Sanremo frame, described in [WRC Generations lifecycle evidence](WrcGenerationsLifecycle.md). The other regression cases use fixtures. An oversized synthetic list tests reader behavior without claiming that a shipped stage has that many entries.

## Unsupported assumptions corrected

| Area | Prior behavior | Change and evidence |
| --- | --- | --- |
| DiRT Rally and DiRT Rally 2.0 | The reader accepted service and component slots below 4,096. A slot below that number could still point outside the allocated table. | Compare to the registration count used for each allocation. Tests put a readable object just outside the count, then move the boundary. |
| DiRT Rally | A list with more than 64 local entries lost its first vehicle. | Require a nonempty aligned range and recheck the end and owner after reading the first entry. |
| DiRT Rally 2.0 | The vehicle scan allowed 32 entries. The track length reader rejected more than 4,096 segments. | Match the native 24-vehicle registration capacity. The track reader only needs a stable first segment and a positive segment count. |
| ACR | Extra reserved capacity could invalidate the active rally manager. | Limit the number of components actually scanned. Keep the capacity, class, ownership and scene stability checks. |
| WRC 7 | A 17th participant invalidated the whole session. | Require a valid pointer range and recheck both ends. Keep the single-profile restriction. |
| WRC 9 | The reader discarded route progress above 128 routes, even when the selected index was in range. | Validate the selected index against the live count and recheck the route chain. Keep the single-lap restriction. |
| EA SPORTS WRC | The reader ignored the packet's neutral and reverse IDs. A truncated previous packet could also block a good packet. | Read the current packet independently and use the two IDs when distinct. Only use the legacy reverse convention when the IDs agree and the declared gearbox has fewer than ten forward gears. |
| Dashboards | Several dashboards displayed tenth gear as reverse. Missing maximum gear data could also cause out-of-range drawing. | Consult the reported maximum, keep the legacy convention when needed, and draw the selection only if its rectangle exists. |
| Scripts and RBR | A decimal point could be read as a thousands separator. Writing a script discarded fractional metres. One malformed INI entry could abort import. | Parse script distances with invariant culture. Preserve fractional metres. Accept a decimal comma in a single INI field. Log and skip malformed sections. |
| Replay | The count of samples was used as the previous checkpoint ID. A jump or reversal could cause duplicate or decreasing IDs. Empty replay comparison accessed element zero. | Compare to the last saved ID, interpolate gaps and return zero delta when no comparison exists. |

### DiRT allocation evidence

All addresses are relative to the executable image base. Registration returns the old count and increments the stored count. Allocation uses that count multiplied by the native pointer size.

| Build | Registry | Registration | Count | Allocation |
| --- | --- | --- | --- | --- |
| DiRT Rally | Services | `0x2724E0` | `0xEFB13C` | `0x273A82` |
| DiRT Rally | Components | `0x178D30` | `0xEB01A0` | `0x594E0C` |
| DiRT Rally 2.0 | Services | `0x3DFB00` | `0x1F96110` | `0x51C24B` |
| DiRT Rally 2.0 | Components | `0x3DFBC0` | `0x1F58478` | `0x940C0B` |

The DR2 vehicle list is separate. At `0xDA7410` registration compares the count to `0x18` before appending. The removal paths at `0xDA25F1` and `0xDB7041` decrement the count.

## Useful estimates and safeguards retained

| Area | Decision | Consequence if the estimate is wrong |
| --- | --- | --- |
| BeamNG | Prefer explicit calls. Older bridge payloads can fall back to preview text or gap-based connectors and distances. | The legacy connector or distance can differ from the game's preferred call. Current payloads can specify it directly. |
| Shared pacenotes | Choose the nearest distance token in the ZTMZ vocabulary. Resolve missing recordings separately in `ProfileManager`. | The spoken distance is approximate. Switching the voice package cannot redefine the translation vocabulary. |
| KT games | Discard stale live calls after 500 ms. | A slow frame can lose a call. This is a latency trade-off, independent of the game table sizes. |
| RBR and WRC 7 | Leave ambiguous selections unresolved when the available metadata cannot distinguish them. | The affected name or selection can be unavailable, avoiding a confident selection of the wrong stage. |
| Voice editor | Automatically associate an imported audio file only when its name matches a single cue. | Ambiguous files require manual selection. |
| Updates and package catalogs | Limit retries for transient failures, respect cancellation and validate repository responses. | A sustained outage still surfaces an error. A failed refresh preserves previous update information. |
| Native dashboards and transport | Keep limits on image dimensions, frame size, and work per scan. | An unusually large input can be rejected. Each limit bounds a specific allocation or amount of work. |

## Remaining review targets

- WRC 9 and Generations have a 1,000,000-slot timing lookup cutoff. KT timing checks also use a 24-hour sanity window. These values can suppress timing and lack verified native capacity evidence.
- DR2 Career Rally exposed 150 players and 150 race records. Both pointer tables are now read in full within the transport's 64 KiB per-read limit. DR2 still traverses at most 256 stage nodes. The DR1 and DR2 track-entry readers cap each block at 4,096 bytes. These limits bound work but can miss a late matching entry. No verified native maximum was established for these collections.
- ACR scans up to 1,024 live components per list. KT damage readers cap part scans at 64. RBR file readers also cap record counts. Treat these as reader budgets when diagnosing missing data.
- Clock thresholds for pause and restart, approximate damage classification and legacy speech timing need traces of real stalls and unusual stages to judge false positives. They remain estimates.
