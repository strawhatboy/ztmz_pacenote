# Shared desktop and Proton runtime

The desktop hosts share game behavior and session decisions. Native windows,
rendering APIs and game-specific decoders remain in their platform/provider
projects.

| Responsibility | Shared implementation | Consumers |
| --- | --- | --- |
| Dashboard metadata, pacenotes, replay snapshots and delta delegates | `WebDashboard/DashboardGameSessionContext` | Web dashboard, Linux external/in-game dashboard, Windows native dashboard |
| Steam identities and verified Proton overlay capability | `Base/Game/ProtonGameCatalog` | Game providers, Proton discovery and overlay control |
| Length-delimited JSON, authentication, startup races and helper exit waits | `Base/Game/ProtonJsonFraming`, `ProtonRelayTransport` | ACR, KT, DR2 and overlay relays |
| Attachment generations, stage activity and game-stop/fallback handling | `Core/OverlaySessionCoordinator` | Windows and Linux overlay hosts |
| Overlay visibility decisions | `Base/Game/OverlayVisibilityPolicy` | Windows and Linux external overlays |
| Named-pipe handshake, bounded records, countdowns and reconnect loop | `KT/KtLivePipeSession` | WRC7, WRC9 and WRC Generations |
| Setup consent, deferred repair and safe UDP-port recovery | `Core/GameSetupCoordinator`, `GameSetupPrompt` | WPF and Avalonia |
| Linux publish and payload validation | `build/publish-linux-avalonia.sh`, `linux-payload.json` | Developer build and AppImage |

Dashboard context is seeded when attaching mid-stage, including an already
loaded best replay. Uninitialization clears it. Both rendering paths use Core's
same replay comparison calculation. Attachment generations invalidate pending
initialization when the game or backend changes; late events from another game
cannot detach the current overlay.

Protocol extraction preserves each relay's version, JSON contract and payload
limit. ACR keeps its ordered reader-event stream; KT and DR2 keep their distinct
polling and injection behavior. Helpers run in the detected game's own Proton
session, so different games can use different Proton versions. Cleanup only
targets an owned helper, never the game's process tree.

The KT pipe session delegates sound decoding to each game's existing decoder.
WRC7 mode changes and WRC Generations catalog completion rules remain local to
their providers. Common transport does not imply identical game data formats.

Portable regressions cover replay context, stale attachment events, backend
generation changes, relay framing/authentication/early exit, KT pipe handling
and UDP repair cancellation/defer/rollback. Avalonia headless tests exercise
the host and dialogs. A Windows cross-build checks compilation; live Windows
behavior and SteamOS Gaming Mode still require their own validation.

Validation on 2026-10-23: all 982 portable tests passed; Avalonia reported 43
passed and one Windows-only skip. The Windows platform and full WPF host
cross-builds succeeded. The developer publish rebuilt the managed helpers and
verified 494 official stage-script files. AppDir packaging passed with the
installed `wha1ing` voice package supplied through
`ZTMZ_DEFAULT_CODRIVER_SOURCE`; a missing KT runtime was correctly rejected by
the common payload check. These checks do not replace live gameplay testing of
each game after the refactor.

The initial GUI smoke check observed the normal-stop log message and process
exit, but did not check the exit code. The follow-up below caught a shutdown
crash that this missed. Gameplay checks were deferred for this pass.

## Follow-up review

The follow-up review found lifecycle cases that the initial tests missed:

- Core keeps the stopped game selected. Overlay detachment now matches the
  stopped game and process ID, including protection against a delayed stop from
  an older launch of the same game.
- Windows renderer initialization can hide the overlay after a stage-start event
  has already arrived. Explicit synchronization now reapplies unchanged stage
  state, restoring visibility after that reset.
- A replay lookup can complete after game exit. Dashboard context now ignores
  that completion once its game session has been cleared.
- A Linux attachment can become obsolete during startup. All backend-switch,
  obsolete-startup and failed-attachment cleanup paths now preserve a failed
  renderer Stop acknowledgement through `ProtonOverlayStopGuard`, using the
  actual game PID when available. A replacement stays blocked until that game
  exits or its renderer confirms Stop.
- The Avalonia process could log normal shutdown and then abort with an
  unhandled WebView dispatcher cancellation. Main-window closure now waits for
  runtime and page cleanup, GTK disposal and queued UI callbacks. Synchronous
  server/helper disposal runs off the UI thread, and the overlay browser closes
  before its server stops. Repeated disposal calls share the same completion.

Regression tests reproduced the first three failures before their fixes. The
stop guard also has failure/exit and successful-stop coverage. Normal WRCG
statistics retain debug logging; they are not queue-drop warnings. AppImage
version discovery now evaluates Avalonia's MSBuild `Version` property instead
of treating the WPF project's property reference as a literal version string.

Follow-up validation on 2026-10-24: 987 portable tests and 45 Avalonia tests
passed, with one Windows-only skip. WPF cross-compilation succeeded. The Linux
publish and AppDir include all 494 official stage-script files; AppDir version
discovery resolves `2.99.99.57`. Real GUI checks verified exit code 0 with no
fatal exception after immediate, settled and early-startup close requests.
Normal closure took about 0.2 seconds; early closure took about 1.2 seconds.
Headless regressions also verify that repeated close/disposal requests wait
for pending runtime cleanup while the dispatcher remains responsive. Gameplay
was not retested during this review.
