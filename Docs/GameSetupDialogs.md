# Desktop game setup

Avalonia and WPF share `GameSetupCoordinator` and `GameSetupPrompt` in Core.
They reuse each game's existing prerequisite checker and repair implementation.
The desktop-specific code only displays the dialog and saves repaired settings.

The UDP settings pane exposes **Check game setup** in both hosts. Initialization
problems also request the same flow automatically. Cancelled automatic prompts
are suppressed for the rest of that game session; the manual button allows a
retry. Setup dialogs share the confirmation queue with native bridge injection.

- DR1, DR2, RBR, EA WRC and WRC Generations use their existing configuration
  writers. The shared prompt derives the game name and UDP destination from the
  game, so missing legacy message arguments cannot crash WRCG's dialog.
- A running game offers **Configure after game exits**. Confirmation queues a
  repair until a normal game-stop notification; ZTMZ must remain open. Exiting
  ZTMZ discards a pending repair. No game is closed or killed by the setup flow.
- A stopped game can be configured immediately. The checker runs again before
  writing and after repair. A failed or ineffective repair displays an error;
  it is never reported as successful.
- BeamNG uses its existing Rally bridge installer. A missing user folder directs
  the user to select it in Game Settings. OutGauge must still be enabled inside
  BeamNG using the configured UDP destination; the dialog includes this guidance
  after installation and on manual checks.
- WRCG's ambiguous telemetry assignments are not offered for automatic repair.
  Its existing forwarded-telemetry option leaves game settings unchanged.
- A blocked telemetry port offers a replacement in both desktop hosts. The
  shared coordinator selects an available port after confirmation, defers the
  change while the game runs, and verifies the repaired configuration. Failure
  restores the previous port and persists that rollback. If the user changes
  the port before a deferred repair runs, that newer choice is preserved.
  Failures on unrelated internal ports do not rewrite the game's UDP settings.

Configuration checks do not establish that telemetry is arriving. Start a stage
and inspect the home status after setup. RBR's provider remains Windows-only;
sharing the setup UI does not port that provider to Linux.
