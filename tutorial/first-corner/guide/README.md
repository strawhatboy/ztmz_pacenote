# ZTMZ WPF guide

The Chinese and English editions share one timeline. Each runs 533.45 seconds at 60 fps with 13 chapter markers. The Chinese edition has 136 captions and the English edition has 142. Chapter offsets and the selected controls match across languages.

## Editing

After the greeting, explain what the co-driver will do on a stage and what the viewer will learn before directing them to Gitee. At each chapter boundary, give the viewer a reason to take the next step. Show the chapter number and title over the relevant window, then ease into the first action. Allow the narration to finish before the next instruction. Keep the amber highlights, mint confirmations and Microsoft YaHei captions consistent.

Each chapter link should start early enough to hear the introduction. When editing the guide, check both sides of a transition. For example, follow the first co-driver preview with a reminder that the voice comes with ZTMZ, then offer the viewer a choice of voices. Before opening the editor, describe the change the viewer will make to the right two.

Keep narration, game audio, co-driver calls, music and subtitles on separate tracks. The original instrumental recedes under speech and fades to silence for the playback tests and the in-game comparison. Adjust the Music track in 剪映 to change the balance.

| Chapter | Source edit |
| --- | --- |
| 01 | Introduce the guide, highlight the green Latest badge on the Gitee releases page, then show the .exe for that release. Keep version numbers illustrative. Preview the included co-driver once. |
| 02 | Build on the first preview by switching voices. Skip the second opening Serena preview. |
| 03 | Check the installed voice, playback level and device in WPF. |
| 04 | Launch DR2. Use the original overlapping calls, the localized menu fix, then the recorded stage with ZTMZ alone. |
| 05 | Check game detection and Current Track. Show the elevated-game warning on Home, then Show options and Restart ZTMZ as administrator. Keep the game and Steam running. |
| 06 | Show both timing adjustments and the unchanged speech rate in WPF. |
| 07 | Adjust volume, reset to 0 dB, show the speed control and play Xiaoyi at 18 seconds into the demonstration. |
| 08 | Start from the full WPF window. Follow the compactness slider, then move to Intercom Effect and turn it off. |
| 09 | Use the two original WPF dashboard selections. Compare the blue monitor and crossed-out eye. |
| 10 | Add 240 m and change it to 250 m. Search Tokens for 2_right, drag it onto the card, move an existing token and release at the blue line. Hover to reveal the delete button. Check the script and save in personal. |
| 11 | Create Rally, check the unmodified calls, then switch back to personal. |
| 12 | Locate the source controls in OBS, zoom into Game Capture and WebSocket settings, then show Replay and Settings in the full WPF window. |
| 13 | Create a voice pack, find 3_left, add a recording and hear the preview. Filter for missing calls, finish editing and locate Export in My projects. End with the host's sign-off. |

## Building

Follow the [source preparation steps](../../README.md). The underlying captures and WAV files stay in the local production library. Build the Debug WPF app first. The window, editor and voice pack samples use .NET 10, WebView2 and temporary data. They render the app’s own WPF controls with example scripts, profiles and replay states. The edit cuts from the file selection action to the imported result. Restore the sample call at `tutorial/ch05/downloaded-zh/3_left.ogg` for the studio demonstration.

Keep the localized native OBS captures under `obs/work/native/{zh-CN,en-US}`. The shots use a separate OBS profile with an existing DR2 window source. The game is closed during setup. Mask the IP, password and QR code before saving any capture. The connected state in WPF is sample data. The section shows where to check the timer and replay list. It does not demonstrate an active recording.

Restore both drive recordings in `ZTMZ_OBS_DIR` or `tutorial/recordings/`. The opening uses 6.4 seconds of picture from `2026-12-27 12-39-17.mp4` at 78.04 s. Blend into the WPF windows as the host previews the lesson, then show the full Gitee release page. The closing shot shows the car at the start line in `2026-12-27 12-50-27.mp4` just before 21.90 s. Keep Noto Sans SC Black, Arial Bold and Impact installed in the Windows fonts directory.

Restore the spoken introductions and closing takes in `voice/bridges/pickups/`. The [bilingual script](../voice/bridges/script.json) includes the opening, the links between topics and the host's sign-off. To record missing lines with the existing local voice model and pilot reference, run `python voice/speak_chapters.py bridges` in the WSL speech environment. Audition the new takes before rebuilding the guide.

Run these commands from `tutorial/first-corner/`. For chapters 07–13, `voice/finish_chapters.py` assembles the local pickups defined by each chapter’s scripts and timing windows. Pass `--check` to validate existing WAVs and manifests without changing them. The selected pronunciation takes are listed in `TAKES`.

```powershell
python voice/finish_chapters.py --check
python stage/access/render.py
python stage/render.py access final
python guide/controls.py
python mix/render.py
python effects/render.py
python hud/render.py
dotnet run --project obs/window/WindowSample.csproj
dotnet run --project editor/EditorSample.csproj -- --motion
dotnet run --project editor/EditorSample.csproj -- --profile-ui
python editor/render.py
python obs/render.py
dotnet run --project studio/StudioSample.csproj -- zh
dotnet run --project studio/StudioSample.csproj -- en
python studio/render.py
python guide/sound.py
python guide/music.py
python guide/render.py
python guide/verify.py
python drafts.py build guide
```

- `controls.py` renders both languages and protects existing clips. Use `--section` to select one missing section.
- `pacing.py` sets the time for each spoken introduction, the action that follows it and the closing shot. Chapter links point to `STARTS`, while `BODY` marks the first demonstration frame in each chapter.
- `bridges.py` selects the voice takes and splits long captions at phrase boundaries. The two languages can have different numbers of subtitles. Run `sound.py` before rendering captions so the text follows the latest audio.
- `sound.py` builds language-specific narration and shared co-driver and game tracks. Each has 25,605,600 samples per channel at 48 kHz.
- `music.py` synthesizes a shared stereo score. Rebuild it after changing either narration track. Update the silence windows in `RESTS` when moving a listening example.
- `render.py` runs `sources` before `headers` so `identity.py` can use the actual first frame of each chapter. It also supports `captions` and `final`. It writes two covers, embedded chapter marks, continuous subtitles and two H.264 exports of 32,007 frames each.
- `verify.py` checks the offline player, frame counts, transition boundaries and decoded images against the edit. It verifies the seven music breaks and compares the final mix to all four audio tracks using the render playlists.
- `drafts.py` uses the same picture order as the master. Set `ZTMZ_WPF_BUNDLE` before building to reference the permanent media library.

For a new chapter, add its introduction and demonstration lengths in `pacing.py`, extend the chapter list and score, and update the chapter links and player tests. For chapters 07 onward the picture key selects the timed voice manifest and the length of the narration stem. Record dedicated gameplay only when the lesson needs to show what happens in the game.
