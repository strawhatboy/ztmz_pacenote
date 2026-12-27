"""Edit bilingual Voice B into mono 48 kHz PCM cues. Run with Python 3 in this directory."""

import array, json, math, subprocess, wave
from pathlib import Path

root = Path(__file__).resolve().parent
ffmpeg = root.parents[1] / "ffmpeg-verify" / "ffmpeg" / "bin" / "ffmpeg.exe"
src = root.parents[1] / "voice"
pick = root / "pickups"
words = json.loads((pick / "scripts.json").read_text(encoding="utf8"))
rate = 48000
preset = "highpass=f=95,equalizer=f=155:t=q:w=1:g=-2.5,equalizer=f=2600:t=q:w=1:g=-1.5,acompressor=threshold=0.15:ratio=2:attack=6:release=90,loudnorm=I=-19:TP=-2:LRA=7,aresample=24000"


def run(path, filterstr):
    data = subprocess.check_output(
        [
            str(ffmpeg),
            "-hide_banner",
            "-v",
            "error",
            "-nostdin",
            "-i",
            str(path),
            "-vn",
            "-af",
            filterstr + ",aresample=48000",
            "-ac",
            "1",
            "-ar",
            str(rate),
            "-f",
            "s16le",
            "-",
        ]
    )
    return array.array("h", data)


def edge(samples):
    # Locate speech within 5 ms, retaining a soft, natural attack and release.
    step = rate // 200
    points = [i for i in range(0, len(samples), step) if max(map(abs, samples[i : i + step])) >= 350]
    lo = max(0, points[0] - 7 * step)
    hi = min(len(samples), points[-1] + 12 * step)
    result = samples[lo:hi]
    fade = rate // 260
    for i in range(fade):
        v = 0.5 - 0.5 * math.cos(math.pi * i / fade)
        result[i] = round(result[i] * v)
        result[-i - 1] = round(result[-i - 1] * v)
    return result


manifest = {}
for lang, label in [("zh", "Chinese"), ("en", "English")]:
    z = lang == "zh"

    def L(a, b):
        return a if z else b

    cues = []

    def cue(key, start, until, old=None, offset=0, stop=None, line=None, pace=1):
        if old:
            path = src / f"{old}-{label}-soft.wav"
            filt = "anull"
        else:
            path = pick / f"{key}-{label}.wav"
            filt = preset
        if offset or stop:
            filt += f",atrim=start={offset}" + (f":end={stop}" if stop else "") + ",asetpts=PTS-STARTPTS"
        if pace != 1:
            filt += f",atempo={pace:g}"
        samples = edge(run(path, filt))
        if key == "finish" and z:
            n = round(rate * 0.092)
            for i in range(n):
                samples[-1 - i] = round(samples[-1 - i] * (0.5 - 0.5 * math.cos(math.pi * i / n)))
        d = len(samples) / rate
        basename = lang + "-" + key + ".wav"
        with wave.open(str(root / basename), "wb") as w:
            w.setparams((1, 2, rate, 0, "NONE", "NONE"))
            w.writeframes(samples.tobytes())
        caption = line or words[key][0 if z else 1]
        # Keep the instruction visible until the pointer clicks the .exe on Gitee.
        hold = 4.52 if key == "download" else 1.35
        c = dict(
            id=key,
            start=start,
            duration=round(d, 6),
            end=round(start + d, 6),
            caption_end=round(min(until, max(start + d + 0.20, start + hold)), 3),
            text=caption,
            file=basename,
        )
        print(lang, key, start, "-", round(start + d, 3), "limit", until, "!!" if start + d > until else "")
        cues.append(c)

    cue("intro", 8.12, 9.67)
    cue("download", 9.79, 14.82)
    cue("open", 15.08, 16.90, "03", 0, L(1.27, 1.86), L("双击安装包。", "Double-click the installer."))
    cue(
        "license",
        17.25,
        20.55,
        line=L("读完协议，如果同意，就勾选这一项。", "Read the agreement. If you agree, select this option."),
    )
    cue(
        "info", 20.83, 23.13, "info", line=L("看完说明，点“下一步”。", "Read the information and click Next.")
    )
    cue("defaults", 23.28, 26.34)
    cue("install", 26.61, 28.17, "ready", line=L("最后，点“安装”。", "Then click Install."))
    cue(
        "finish",
        28.54,
        32.77,
        "04",
        L(3.065, 4.625),
        L(5.725, 7.069),
        L("装好以后，勾上“启动路书工具”，点“完成”。", "Leave the launch box checked and click Finish."),
    )
    cue(
        "home",
        33.10,
        36.03,
        "05",
        0,
        L(2.84, 3.18),
        L("刚装好路书工具，里面已经有一位领航员了。", "Your first co-driver is already installed."),
    )
    cue("preview", 36.26, 39.02)
    cue(
        "auto",
        46.19,
        49.74,
        "06",
        0,
        L(2.895, 2.349),
        L("主页上的“自动选择游戏”，默认就是开着的。", "Auto Game Selection is on by default."),
    )
    cue(
        "launch",
        50.16,
        55.53,
        line=L(
            "让路书工具保持打开，启动《尘埃拉力赛 2.0》。", "Leave the tool open and start DiRT Rally 2.0."
        ),
    )
    cue(
        "options",
        56.74,
        60.09,
        line=L("在游戏里，先点“选项”，再点“音频”。", "In the game, open Options, then Audio."),
    )
    cue(
        "volume",
        61.11,
        65.08,
        line=L("找到“领航员语音”，把音量调到零。", "Set the game’s co-driver volume to zero."),
    )
    cue("apply", 65.49, 68.48, line=L("点“应用”，保存设置。", "Click Apply to save your settings."))
    cue("stage", 68.68, 70.98)
    cue("listen", 71.04, 72.56)
    manifest[lang] = cues
(root / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf8")
