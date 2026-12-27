# ZTMZ WPF · 入门教程 / Getting started

在首页点「试听」就能检查领航员的声音。切换语音包、检查音量和选择播放设备都可以在启动游戏前完成。

Start on Home and click **Play Example**. You can try another co-driver or check your speakers before opening a game.

| 教程 / Topic | 时长 / Time | 中文字幕 | English transcript | Player link |
| --- | --- | --- | --- | --- |
| 从安装到第一个弯 · Your first corner | 1:34 | [中文](first-corner/export/ZTMZ-First-Corner-zh.srt) | [English](first-corner/export/ZTMZ-First-Corner-en.srt) | `watch.html#start` |
| 下载和切换领航员 · Download and switch co-drivers | 0:24 | [中文](first-corner/export/ZTMZ-Switch-Voices-zh.srt) | [English](first-corner/export/ZTMZ-Switch-Voices-en.srt) | `watch.html#voices` |
| 为什么有两个人在报路书？ · Why do I hear two co-drivers? | 0:30 | [中文](first-corner/export/pilot/ZTMZ-DR2-zh.srt) | [English](first-corner/export/pilot/ZTMZ-DR2-en.srt) | `watch.html#double` |
| 试听没声音？ · Can’t hear the preview? | 0:21 | [中文](first-corner/export/ZTMZ-Preview-Audio-zh.srt) | [English](first-corner/export/ZTMZ-Preview-Audio-en.srt) | `watch.html#preview` |

## 快速操作

- **切换领航员**　在首页点「更多」，找到想用的语音包并下载。按钮变成「导出」就表示安装好了。回到首页，在领航员下拉框里选中它，再点「试听」。
- **试听没声音**　先选一位已安装的领航员。播放音量如果在最左端，点右侧的「0 dB」恢复原音量，或把滑块向右拖。点「试听」。仍然没声音就展开「播放设备」，选择正在使用的耳机或音箱，再试一次。
- **两个声音同时报路书**　在《尘埃拉力赛 2.0》里打开「选项」→「音频」，只把游戏自带的领航员语音调到零，再点「应用」。

## Quick steps

- **Change voices.** On Home, open **More** and download a voice pack. When **Download** changes to **Export**, go back to Home, choose the new co-driver and click **Play Example**.
- **Silent preview.** Select an installed voice. If Playback Volume is all the way left, click **0 dB** or move the slider to the right. Try **Play Example**. If you still hear nothing, choose your headphones or speakers under **Playback Device** and try again.
- **Two voices in DiRT Rally 2.0.** Open **Options → Audio**, set the game’s co-driver speech volume to zero and click **Apply**. Leave the other audio levels alone.

## Offline playback

Git contains the scripts, caption files, chapter markers and [offline player](first-corner/export/watch.html). The videos, covers, original recordings, voice samples, local profiles, binaries and editor projects stay in the local production library. A source checkout lets you read the instructions and transcripts. To play the videos, place each MP4 and JPG beside the matching SRT with the same basename, including the two files under `export/pilot/` for each language. Open `watch.html` locally. Changing language keeps the current playback time.

[Production notes](first-corner/export/README.txt) describe the footage, including the earlier installer wizard, the Mandarin co-driver calls and the example device names. See the [voice comparison](first-corner/switch/README.md) and [audio troubleshooting](first-corner/preview/README.md) for precise edit points.

## Rebuilding from the original takes

These edits depend on the original time-coded material. New recordings need new cuts. Use Windows, Python 3.11, Microsoft YaHei and Segoe UI, and a build of FFmpeg with libx264 and libass. Put `ffmpeg.exe` and `ffprobe.exe` under `tutorial/ffmpeg-verify/ffmpeg/bin/`. The tested Python packages are Pillow 13.0.0, NumPy 2.4.6 and pyJianYingDraft 0.3.1. Use a virtual environment or the production library’s `pilot-dr2/.deps` directory.

Run the following from `tutorial/` with the media restored.

1. Put the three OBS takes in `recordings/` or set `ZTMZ_OBS_DIR` to their directory. Set `ZTMZ_DR2_EN_VIDEO` to the original English menu capture if it lives elsewhere. The filenames and exact offsets are in `pilot-dr2/cut.py`, `first-corner/footage.py` and `first-corner/menus.py`. The drive needs separate game and co-driver audio tracks.
2. Restore the localized wizard frames in `ch04/`, the timestamped WPF frames and clean voice assets in `ch05/`, and the original narration in `voice/`, `ch11/` and `ch14/`. Restore the release-page captures and installer icon in `first-corner/install/`. The two narration manifests list the prepared WAV files. If starting from recorded pickups, run `voice/assemble.py` and `voice/preview/finish.py` inside `first-corner/`.
3. Build the pilot first. The beginner guide reuses its Chinese game-menu sequence. The troubleshooting clip uses the Serena sample cut for the voice comparison.

```powershell
$env:PYTHONUTF8 = "1"
python pilot-dr2/cut.py
python pilot-dr2/export.py
Set-Location first-corner
python footage.py
python menus.py
python install/render.py
Push-Location wpf
python sample.py
python wpf.py
Pop-Location
python timeline.py prep render
python switch/render.py
python preview/render.py
python drafts.py prep
python qc.py
python preview/verify.py
node test-player.cjs --media
```

`drafts.py prep` assembles `export/` and the separate `media/` stems. Run `python drafts.py build` to generate missing 剪映 drafts under `Jianying/`. To reference a permanent library, first copy the contents of `export/` and the separate `media/` directory there, then set `ZTMZ_WPF_BUNDLE` to that directory before building. Keep the referenced media in place. Existing projects are skipped. The pilot has a separate `pilot-dr2/make_draft.py` builder.

Run `node first-corner/test-player.cjs` from `tutorial/` to check the player and subtitles in a source checkout. Use `--media` to check a completed export. The tool accepts the exported directory as an optional path.
