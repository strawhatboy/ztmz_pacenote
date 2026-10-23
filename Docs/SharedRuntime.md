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

The rebuilt Avalonia app initialized with seven providers and closed normally
through its GUI in 5.2 seconds with no game running. The final build was then
deployed and reopened successfully. Gameplay checks were deferred for this pass.
