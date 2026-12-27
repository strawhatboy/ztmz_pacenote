# 试听正常，进游戏却没路书？ · Preview works, but no calls in game?

This 39-second support clip covers DiRT Rally 2.0 and ZTMZ for Windows. The Chinese and English edits each use 2,340 frames at 1080p60 with stereo sound at 48 kHz. Open `watch.html#stage` in the offline bundle.

| Seconds | What appears |
| --- | --- |
| 0–6.50 | Listen for Serena’s three-token preview on Home. |
| 6.50–11.04 | Auto Game Selection is already on. Enable it before launching the game. |
| 11.04–14.75 | Open the artwork picker and correct a selection from DiRT Rally to DiRT Rally 2.0. |
| 14.75–19.20 | Match Current Track against the stage. The capture masks the value, so a separate example identifies Fury Lake Depart. |
| 19.20–22.70 | Start on Home. When ZTMZ reports that the game is running as administrator, click Show options beside the warning. Leave the game and Steam running. |
| 22.70–27.50 | Select Restart ZTMZ as administrator. Confirm that the Windows prompt names ZTMZ and choose Yes. The permission applies only to this session. |
| 27.50–39.00 | A real Fiesta R5 run on Fury Lake Depart, with a countdown, the complete left-six call from wha1ing and the turn. |

The warning and dialog use the WPF controls with a sample elevated-game status. The capture stops at the restart button. No Windows consent prompt is recorded or simulated. The closing drive demonstrates working calls from an existing take.

## Editing the episode

Restore the source media described in the [series instructions](../../README.md). The WPF opening uses the localized `05-begin`, `06-begin` and `06` captures in `tutorial/ch05`. Restore the prepared voice cues listed in [the narration manifest](../voice/stage/manifest.json). To rebuild the cues from the source takes, use `python voice/stage/finish.py` from `first-corner/`.

Run these commands from `tutorial/first-corner/` after preparing the first-corner and voice-switching media.

```powershell
python stage/gui/render.py
python stage/access/render.py
python stage/render.py
python stage/verify.py
```

Each project has three consecutive picture clips, four full-length audio tracks and eleven editable captions. The picture cuts are at frames 1,152 and 1,650. Engine, live calls, the Serena preview and narration stay on separate tracks. The drive starts 0.85 seconds into the original stage cut. Its two audio sources use the identical offset. The verification script decodes the full exports, checks timing and compares decoded audio with the four source tracks.
