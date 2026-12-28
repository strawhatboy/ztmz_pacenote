# ZTMZ WPF · 路书工具入门 / Pacenote Tool Guide

本教程以《尘埃拉力赛 2.0》为例，带你从安装、试听一路学到调整报读时机和编辑路书。全片共十三章，时长 8 分 53.45 秒。点击[离线播放器](first-corner/export/watch.html)里的章节，可从该章开头听起。切换语言会保留播放位置。

Learn to set up a co-driver in DiRT Rally 2.0, tune the calls and edit your own pacenotes. The [offline player](first-corner/export/watch.html) takes you to the start of each spoken introduction. Switch languages at any point without losing your place.

[完整中文字幕](first-corner/export/ZTMZ-WPF-Guide-zh.srt) · [Full English transcript](first-corner/export/ZTMZ-WPF-Guide-en.srt)

| 开始 / Start | 章节 | Chapter | Player link |
| --- | --- | --- | --- |
| 00:00 | 安装与试听 | Install and test the voice | `watch.html#start` |
| 00:54.75 | 下载和切换领航员 | Download and switch co-drivers | `watch.html#voices` |
| 01:19.40 | 试听没声音？ | Can’t hear the preview? | `watch.html#preview` |
| 01:44.05 | 启动游戏，解决重复报读 | Start DR2 and fix double calls | `watch.html#double` |
| 02:44.95 | 试听正常，进游戏却没路书？ | Preview works, but no calls in game? | `watch.html#stage` |
| 03:13.20 | 路书报得太早或太晚？ | Calls too early or too late? | `watch.html#timing` |
| 03:37.70 | 播放音量与语速 | Volume and speech rate | `watch.html#mix` |
| 04:04.05 | 语音间隔与对讲机特效 | Pauses and radio effect | `watch.html#effects` |
| 04:28.80 | 游戏内仪表盘 | In-game dashboards | `watch.html#hud` |
| 04:54.85 | 查看与编辑路书 | Edit a pacenote | `watch.html#editor` |
| 06:05.80 | 创建与切换路书配置 | Create and switch profiles | `watch.html#profile` |
| 06:40.80 | 用 OBS 录制回放画面 | Replay with OBS video | `watch.html#obs` |
| 07:49.75 | 创作自己的语音包 | Create a voice pack | `watch.html#studio` |

## 快速操作

- **下载最新版**　打开 [Gitee 发行版列表](https://gitee.com/ztmz/ztmz_pacenote/releases)，选择带绿色「最新版」标记的版本，点击「下载」下的 `.exe` 安装包。视频中的版本号仅作示例。
- **切换领航员**　在首页点「更多」，找到想用的语音包并下载。按钮变成「导出」就表示安装好了。回到首页，在领航员下拉框里选中它，再点「试听」。
- **试听没声音**　先选一位已安装的领航员。播放音量如果在最左端，点右侧的「0 dB」恢复原音量，或把滑块向右拖。点「试听」。仍然没声音就展开「播放设备」，选择正在使用的耳机或音箱，再试一次。
- **两个声音同时报路书**　在《尘埃拉力赛 2.0》里打开「选项」→「音频」，只把游戏自带的领航员语音调到零，再点「应用」。
- **试听正常，进游戏却没路书**　启动游戏前先打开「自动选择游戏」。如果游戏已经启动，点首页的游戏封面，选《尘埃拉力赛 2.0》。进入拉力赛段，核对「当前地图」。如果首页提示游戏正在以管理员身份运行，点「查看解决方法」→「以管理员身份重启 ZTMZ」，在 Windows 提示中确认是 ZTMZ 后选「是」。只需重启路书工具，游戏和 Steam 可以保持运行。管理员权限仅本次生效。DR2 无需设置 UDP。
- **路书报得太早或太晚**　在首页找到「预播放时间调整」。从 0.0 秒开始，报得太晚就向左拖到 −0.5 秒，报得太早就向右拖到 0.5 秒。设置会自动保存。先保持「播放语速」不变，再跑一次相同的赛段。

- **音量与语速**　点「0 dB」恢复原音量。把语速调回 1 倍，再点「试听」。
- **语音间隔与对讲机特效**　向右调高紧凑程度可以缩短语音间隔。出现重叠就往左调。对讲机特效设为零即可关闭。
- **游戏内仪表盘**　打开「游戏悬浮仪表盘」，点左侧「游戏仪表盘」。小显示器表示显示，划线眼睛表示隐藏。当前选项是蓝色。
- **编辑路书**　在「路书编辑器」打开内置路书。点「距离」，输入 240 并点「添加」。点卡片上的米数，改为 250 并按回车。点「词条」按名称或别名搜索「右二」，把它拖到 250 米的卡片上，看到蓝色竖线再松手。已有的标记也可以拖动。如果想删除某个标记，把鼠标移到它上面，点右上角的叉号。核对脚本和当前配置后保存。
- **切换配置**　点当前配置旁的加号，新建并启用另一份配置即可查看原版。切回之前的配置，修改仍然保留。
- **回放带游戏画面**　在 OBS 里添加「游戏采集」，选择游戏窗口并检查预览。在「工具」里开启 WebSocket 服务器并保留身份认证。停止录屏和直播后再复制密码。进入路书工具的「回放」→「回放设置」，打开「保存最佳成绩」和「使用 OBS 录制游戏画面」。同一台电脑上可使用 `ws://localhost:4455`，端口要与 OBS 一致。粘贴密码并点「测试连接」。保持 OBS 开启且空闲，开始新赛段，取得有效完赛成绩后在「回放」点绿色播放键。请保留录像原文件和路径。
- **创作语音包**　在「领航员」点「新建语音包」，填写名称和语言，点「创建」。搜索并选中「左三」，点「添加音频」导入录音，点「试听」。清空搜索，勾选「仅显示缺失」，按列表补录。完成编辑后，可在「我的创作」继续编辑或导出。

## Quick steps

- **Get the latest version.** On the [Gitee releases page](https://gitee.com/ztmz/ztmz_pacenote/releases), select the release with the green **Latest** badge. Under **Download**, choose the `.exe` installer. The version number in the video is an example.
- **Change voices.** On Home, open **More** and download a voice pack. When **Download** changes to **Export**, go back to Home, choose the new co-driver and click **Play Example**.
- **Silent preview.** Select an installed voice. If Playback Volume is all the way left, click **0 dB** or move the slider to the right. Try **Play Example**. If you still hear nothing, choose your headphones or speakers under **Playback Device** and try again.
- **Two voices in DiRT Rally 2.0.** Open **Options → Audio**, set the game’s co-driver speech volume to zero and click **Apply**. Leave the other audio levels alone.
- **Preview works but there are no calls in game.** Enable **Auto Game Selection** before launching DR2. If it’s already running, click the game artwork on Home and select **DiRT Rally 2.0**. Enter a rally stage and check **Current Track**. If Home reports that the game is running as administrator, keep the game and Steam open. Select **Show options → Restart ZTMZ as administrator**. Check that the Windows prompt is for ZTMZ and choose **Yes**. This applies only to this session. DR2 on Windows needs no UDP setup.
- **Calls too early or too late?** On Home, find **Preplay Time**. Starting at 0.0 s, drag left to −0.5 s for earlier calls or right to 0.5 s for later calls. The change saves automatically. Leave **Speech Rate** alone and try the same stage again.

- **Volume and speech rate.** Reset the volume with **0 dB**, try the default speed of 1× and play the example.
- **Pauses and radio effect.** Increase Voice Compactness for shorter gaps. Move it back if calls overlap. Set Intercom Effect to zero to turn it off.
- **In-game dashboards.** Enable **Overlay HUD** and open **In-game display**. Click the monitor to show a dashboard or the crossed-out eye to hide it. Blue indicates the active option.
- **Editing pacenotes.** Open a bundled file in Script Editor. Click **Distance**, enter 240 and click **Add**. Click the number, change it to 250 and press Enter. Under **Tokens**, search for **2_right**. Drag the result to the 250 m card and release at the blue line. You can also drag an existing token. To delete a token, hover over it and click the cross at the top right. Check the script and active profile before saving.
- **Switching profiles.** Click **+** to create and activate a fresh profile to see the original script. Switch back to see your edits.
- **Video replay.** Add [Game Capture](https://obsproject.com/kb/game-capture-source) in OBS, choose the game window and check the preview. Enable the [WebSocket server](https://obsproject.com/kb/remote-control-guide) under **Tools** with authentication on. Stop streaming and recording before copying the password. Under **Replay → Settings** in ZTMZ, enable both replay saving and video recording. For a local connection use `ws://localhost:4455`, matching the port to OBS. Paste the password and test the connection. Leave OBS open and idle, start a fresh stage and finish with a valid time. Use the green play button in Replay. Keep the original recording at its saved path.
- **Creating a voice pack.** Under **Voices**, click **New voice pack**, enter a name and select a language. Click **Create**. Search for **3_left**, select it and use **Add audio** to import a recording. Click **Preview** to check it. Clear the search and check **Missing only**. Once you click **Done**, open **My projects** to resume editing or export the pack.

## Offline playback

Git contains the scripts, captions, chapter markers, [production notes](first-corner/export/README.txt) and player. The two master videos, covers, original recordings, local profiles and editor projects stay in the local production library. For playback put `ZTMZ-WPF-Guide-{zh,en}.mp4` and the corresponding JPEG covers beside the matching SRT files in `first-corner/export/`. Open `watch.html` locally. The MP4 files also have embedded chapter markers.

## Rebuilding from the original takes

Each new topic extends the [same timeline](first-corner/guide/README.md). Keep short settings walkthroughs in WPF. When a chapter depends on what happens in a game, record a dedicated clip that demonstrates that behavior.

These edits depend on the original time-coded material. New recordings need new cuts. Use Windows, Python 3.11, Microsoft YaHei and Segoe UI, and a build of FFmpeg with libx264 and libass. Put `ffmpeg.exe` and `ffprobe.exe` under `tutorial/ffmpeg-verify/ffmpeg/bin/`. The tested Python packages are Pillow 13.0.0, NumPy 2.4.6 and pyJianYingDraft 0.3.1. Use a virtual environment or the production library’s `pilot-dr2/.deps` directory.

Run the following from `tutorial/` with the media restored.

1. Put the three OBS takes in `recordings/` or set `ZTMZ_OBS_DIR` to their directory. Set `ZTMZ_DR2_EN_VIDEO` to the original English menu capture if it lives elsewhere. The filenames and offsets are in `pilot-dr2/cut.py`, `first-corner/footage.py`, `first-corner/menus.py` and the [guide build notes](first-corner/guide/README.md). The drive needs separate game and co-driver audio tracks.
2. Restore the localized wizard frames in `ch04/`, the timestamped WPF frames and clean voice assets in `ch05/`, and the original narration in `voice/`, `ch11/` and `ch14/`. Restore the release-page captures and installer icon in `first-corner/install/`. The narration manifests list the prepared WAV files. If starting from recorded pickups, run `voice/assemble.py` and each chapter’s `voice/<name>/finish.py` inside `first-corner/`.
3. Restore the spoken chapter introductions, native OBS captures and voice pack sample described in the [guide build notes](first-corner/guide/README.md). Build the Debug WPF app for the sample windows.
4. Build the pilot first. The beginner guide reuses its Chinese game-menu sequence. The troubleshooting clip uses the Serena sample cut for the voice comparison.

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
python stage/gui/render.py
python stage/access/render.py
python stage/render.py
python timing/gui/render.py
python timing/render.py
python drafts.py prep
python qc.py
python preview/verify.py
python stage/verify.py
python timing/verify.py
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
```

The earlier topic cuts are intermediate assets. The [voice comparison](first-corner/switch/README.md), [preview](first-corner/preview/README.md), [game detection](first-corner/stage/README.md) and [timing](first-corner/timing/README.md) notes cover source footage and cue timings. The final edit uses clean pictures and separate sound tracks so it can omit repeated footage.

Run `python drafts.py build guide` from `first-corner/` to create the two full-length 剪映 drafts. When using a permanent library, copy the guide exports and referenced media first, then set `ZTMZ_WPF_BUNDLE` to the library root. Existing drafts are skipped.

Run `node first-corner/test-player.cjs` from `tutorial/` to check navigation, chapter lists and subtitle timing in both languages. Use `--media` to check the MP4 streams and embedded chapter markers as well. An optional path selects the exported directory.
