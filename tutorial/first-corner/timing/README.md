# 路书报得太早或太晚？ · Calls too early or too late?

On Home, **预播放时间调整 / Preplay Time** changes when scripted calls trigger. Start at 0.0 s. If you hear the calls too late, drag left to −0.5 s. If they come too early, drag right to 0.5 s. The setting saves immediately. Keep **播放语速 / Speech Rate** at the same value and repeat the stage.

## WPF edit

| Time | Picture |
| --- | --- |
| 0–2.8 s | Open on Home. |
| 2.8–6.5 s | Highlight Preplay Time at 0.0 s. |
| 6.5–11.5 s | Drag left to −0.5 s for earlier calls. |
| 11.5–15.6 s | Drag right from −0.5 to 0.5 s. The final setting is half a second later than the original 0.0 s. |
| 15.6–20 s | Recap both directions. Speech Rate stays at ×1.00. |

## Rebuild

From `tutorial/first-corner/`, restore the local WPF captures in `../ch05/{zh,en}-10/` and `../ch05/{zh,en}-14-begin/`. The gestures are retimed to pass over a brief −0.0 s readout. The control displays one decimal place. Restore the WAV files listed in `voice/timing/manifest.json`, or run `python voice/timing/finish.py` with the original takes in `voice/timing/pickups/`.

```powershell
python timing/gui/render.py
python timing/render.py
python timing/verify.py
python drafts.py build timing
```

Each language has two WPF clips, one narration track and five editable captions. The verification compares every frame above the caption strip with its source and checks the exported audio against the narration.
