"""Produce synchronized subtitles, title/guide layers, chapter marks, clean stems and final renders."""

import json
import shutil
import sys
from pathlib import Path

from footage import LENGTH, SR, base, here, np, probe, pull, put, run, save
from PIL import ImageFont

master = here / "export"
master.mkdir(exist_ok=True)
font = ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", 100)
hdr = """[Script Info]
ScriptType: v4.00+
PlayResX: 1920
PlayResY: 1080
ScaledBorderAndShadow: yes
YCbCr Matrix: TV.709
WrapStyle: 2

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Cue,Microsoft YaHei,55,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,0,0,5,0,0,0,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""


def ts(t, ass=False):
    if ass:
        cs = round(t * 100)
        return f"0:{cs // 6000:02}:{cs // 100 % 60:02}.{cs % 100:02}"
    ms = round(t * 1000)
    return f"00:{ms // 60000:02}:{ms // 1000 % 60:02},{ms % 1000:03}"


def rgb(s):
    return s[4:] + s[2:4] + s[:2]


amber = "FFCA41"
bg = "0D1821"
white = "FFFFFF"
sea = "60EAC2"


def layer(a, b):
    entries = []

    def elem(z, fmt, x):
        entries.append(f"Dialogue: {z},{ts(a, True)},{ts(b, True)},Cue,,0,0,0,,{{{fmt}}}{x}\n")

    def rect(x, y, w, h, c=bg, alpha="11", z=0):
        elem(
            z,
            rf"\an7\pos({int(x)},{int(y)})\1c&H{rgb(c)}&\alpha&H{alpha}&\fad(72,72)\p1",
            f"m 0 0 l {w} 0 {w} {h} 0 {h} 0 0",
        )

    def txt(x, y, s, size=56, c=white, z=2, align=5):
        elem(z, rf"\an{align}\pos({int(x)},{int(y)})\fs{size}\1c&H{rgb(c)}&\fad(72,72)", s)

    def frame(x, y, w, h):
        for xx, yy, ww, hh in [(x, y, w, 5), (x, y + h - 5, w, 5), (x, y, 5, h), (x + w - 5, y, 5, h)]:
            rect(xx, yy, ww, hh, amber, "00", 1)

    return entries, rect, txt, frame


def width(s, size):
    return round(font.getlength(s) * size * 0.00788)


def cues(lang):
    zh = lang == "zh"

    def t(x, y):
        return x if zh else y

    hair = t("转弯，视野盲区，右发夹弯。", "Unseen turn, hairpin right.")
    one = t("一百二。", "One twenty.")
    texts = [
        (0, 2.24, hair),
        (5.96, 7.56, one),
        (39.2, 41.45, t("左三，过坡，不要切弯。", "Left three over crest, don’t cut.")),
        (41.45, 43.21, t("接右四，变急。", "Into right four, tightens.")),
        (43.21, 45.12, t("过窄桥，八十。", "Over narrow bridge, eighty.")),
        (72.98, 73.88, t("一。", "One.")),
        (74, 75.1, t("出发！", "Go!")),
        (75.19, 77.49, t("左六，变缓，一百五。", "Left six opens, one fifty.")),
        (81.41, 83.16, t("注意，注意！减速，减速！不要切弯！", "Caution, caution! Slow, slow! Don’t cut!")),
        (83.16, 84.52, t("左六，长，三十。", "Left six long, thirty.")),
        (84.52, 86.91, hair),
        (90.46, 92.11, one),
    ]
    return texts


def timeline(lang, manifest):
    zh = lang == "zh"

    def t(x, y):
        return x if zh else y

    lines = []
    overlays = []

    def finish(a, b, name, L):
        path = base / f"{lang}-{name}.png"
        scratch = here / f"{lang}-work.ass"
        scratch.write_text(hdr + "".join(L), encoding="utf-8-sig")
        run(
            "-f",
            "lavfi",
            "-i",
            "color=black@0:s=1920x1080:r=60,format=rgba",
            "-vf",
            f"setpts=PTS+{(a + b) / 2:.3f}/TB,ass={scratch.name}:alpha=1,format=rgba",
            "-frames:v",
            1,
            "-threads",
            2,
            path,
        )
        lines.extend(L)
        overlays.append(dict(start=a, end=b, file=path.name))

    def badge(a, b, n, s, side="left", size=43, c=amber, x=60, y=49):
        L, r, txt, _ = layer(a, b)
        w = width(s, size) + 60
        if side == "right":
            x = 1860 - 76 - w
        r(x, y, w + 76, 73)
        r(x, y, 76, 73, c, "00", 1)
        txt(x + 38, y + 35, n, 45, bg)
        txt(x + 76 + w / 2, y + 35, s, size)
        finish(a, b, "guide-" + str(len(overlays)), L)

    def mark(a, b, box):
        L, _, _, frame = layer(a, b)
        frame(*box)
        finish(a, b, "box-" + str(len(overlays)), L)

    a, b = 2.23, 5.74
    L, r, txt, _ = layer(a, b)
    x, y = 64, 68
    title = t("从安装到第一个弯", "Your first corner")
    w = width(title, 82) + 94
    r(x, y, w, 166, bg, "0B")
    r(x, y, 9, 166, amber, "00", 1)
    txt(x + 38, y + 42, "ZTMZ   /   WPF     +     DiRT RALLY 2.0", 34, amber, 2, 4)
    txt(x + 35, y + 106, title, 82, white, 2, 4)
    finish(a, b, "opening", L)
    # Mark the bend after its call, at the same landmark in the opening and closing shots.
    for a, b, tag in [(4.81, 7.32, "hairpin-open"), (89.38, 91.89, "hairpin-finish")]:
        L, r, txt, _ = layer(a, b)
        r(697, 287, 526, 101, bg, "00")
        r(697, 287, 108, 101, amber, "00", 1)
        path = "m 0 64 l 0 28 b 0 -8 54 -8 54 28 l 54 39 66 39 48 63 30 39 42 39 42 28 b 42 7 12 7 12 28 l 12 64 0 64"
        L.append(
            f"Dialogue: 2,{ts(a, True)},{ts(b, True)},Cue,,0,0,0,,{{\\an7\\pos(719,304)\\1c&H{rgb(bg)}&\\fad(72,72)\\p1}}{path}\n"
        )
        txt(1014, 335, t("右发夹弯", "Hairpin right"), 63)
        finish(a, b, tag, L)
    badge(8.05, 10.85, "01", t("下载安装", "Installation"), x=60, y=118)
    badge(33.03, 38.98, "02", t("试听领航员", "Voice test"))
    badge(46.03, 52.12, "03", t("启动游戏", "Start DR2"))
    badge(56.04, 60.13, "04", t("选项   /   音频", "Options   /   Audio"), "right", 45)
    badge(60.27, 65.25, "04", t("领航员语音   →   0", "Speech   →   0"), "right", 45)
    badge(65.38, 67.23, "04", t("应用", "Apply"), "right", 45)
    if zh:
        mark(56.14, 57.72, (143, 435, 470, 85))
        mark(58.27, 59.55, (143, 435, 470, 85))
        mark(60.36, 62.19, (112, 462, 1060, 67))
        mark(62.21, 65.29, (146, 435, 1400, 94))
        mark(65.44, 67.16, (111, 831, 377, 94))
    else:
        mark(56.13, 58.01, (120, 177, 573, 110))
        mark(58.74, 60.11, (120, 359, 573, 107))
        mark(60.93, 65.28, (87, 438, 1159, 88))
        mark(66.30, 67.21, (119, 873, 492, 127))
        badge(67.31, 68.57, "04", "Speech   =   0", "right", 45, sea)
        mark(67.31, 68.57, (87, 438, 1159, 88))
    badge(68.68, 72.87, "05", "Fury Lake Depart")
    a, b = 74.09, 79.82
    L, r, txt, _ = layer(a, b)
    val = t("赛段领航员   /   wha1ing", "Stage voice   /   wha1ing")
    w = width(val, 43) + 64
    r(60, 50, w, 74)
    r(60, 50, 7, 74, sea, "00", 1)
    txt(60 + w / 2 + 2, 86, val, 43)
    finish(a, b, "codriver", L)
    (base / f"{lang}-layers.json").write_text(json.dumps(overlays, indent=2), encoding="utf-8")
    sub = [(v["start"], v["caption_end"], v["text"]) for v in manifest] + cues(lang)
    if not zh:
        sub = [(a, b, v.replace("’", "'")) for a, b, v in sub if a != 9.79]
        sub.extend(
            [
                (9.79, 11.69, "Open the official link below the video"),
                (11.69, 14.3, "and download the installer shown here."),
            ]
        )
    sub.sort()

    def srt(entries):
        return "\n".join(f"{i}\n{ts(a)} --> {ts(b)}\n{c}\n" for i, (a, b, c) in enumerate(entries, 1))

    (master / f"ZTMZ-First-Corner-{lang}.srt").write_text(srt(sub), encoding="utf-8")
    previous = 0
    for a, b, v in sub:
        if a < previous - 0.002 or a >= b:
            raise ValueError((a, b, v, previous))
        previous = b
        L, r, txt, _ = layer(a, b)
        size = 58 if zh else 56
        x = 960
        y = 988
        if 60 <= a < 68.6:
            x = 1218
            y = 847 if a < 65.3 else 949
        while width(v, size) > min(1698, (1920 - x) * 2 - 124):
            size -= 1
        w = width(v, size) + 84
        # A small mint line distinguishes a genuine call from the walkthrough.
        is_call = a < 8 or (39.1 < a < 46) or a > 72.9
        r(x - w // 2, y - 39, w, 80, bg, "10", 3)
        if is_call:
            r(x - w // 2, y - 39, 6, 80, sea, "00", 4)
        txt(x, y - 1, v, size, white, 5)
        lines.extend(L)
    (here / f"{lang}.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")
    chapters = [
        (0, t("第一个弯", "Your first corner")),
        (8, t("下载和安装", "Download and install")),
        (33, t("试听领航员", "Test the voice")),
        (46, t("启动游戏", "Start DR2")),
        (56, t("关闭游戏自带的领航员语音", "Mute the in-game co-driver")),
        (68.6, t("第一条赛段", "First stage")),
    ]
    (master / f"chapters-{lang}.txt").write_text(
        "\n".join(f"{int(at) // 60:02}:{int(at) % 60:02}  {s}" for at, s in chapters) + "\n", encoding="utf-8"
    )
    (here / f"{lang}.ffmeta").write_text(
        ";FFMETADATA1\ntitle=ZTMZ   /   "
        + title
        + "\n"
        + "".join(
            f"[CHAPTER]\nTIMEBASE=1/1000\nSTART={round(at * 1000)}\nEND={round(end * 1000)}\ntitle={s}\n"
            for (at, s), (end, _) in zip(chapters, chapters[1:] + [(LENGTH, "")])
        ),
        encoding="utf-8",
    )


def soundtracks(lang, manifest):
    # Prepare each source independently to keep it editable in Jianying.
    buf = np.zeros((round(LENGTH * SR), 2), dtype=np.float32)
    put(buf, pull("wpf/sample.wav"), 39.20, 1.25, 0.007, 0.024)
    save(base / "serena.wav", buf)
    buf[:] = 0
    for cue in manifest:
        x = pull("voice/" + cue["file"])
        # Level-match individual readings using gated 40 ms vowel and syllable energy.
        frames = x[: len(x) // 1920 * 1920, 0].reshape(-1, 1920)
        energy = np.mean(frames**2, axis=1)
        db = 10 * np.log10(energy[energy > np.max(energy) * 0.017].mean())
        gain = min(-16.6 - db, -1.8 - 20 * np.log10(abs(x).max()))
        print(lang, cue["id"], cue["start"], cue["end"], round(float(gain), 2), cue["text"], flush=True)
        put(buf, x, cue["start"], gain, 0.007, 0.016)
    save(base / f"{lang}-narration.wav", buf)


def cliplist(lang):
    files = [("hook", 480), (lang + "-install", 1500), (lang + "-preview", 780), (lang + "-auto", 600)]
    if lang == "zh":
        files += [(f"menu-{i + 1}", n) for i, n in enumerate([126, 126, 120, 186, 198])]
    else:
        files += [(f"en-menu-{i + 1}", n) for i, n in enumerate([126, 126, 120, 186, 117, 81])]
    files += [("stage", 1500)]
    return [(s + ".mp4", n) for s, n in files]


def prepare(lang):
    shutil.copyfile("install/" + lang + ".mp4", base / (lang + "-install.mp4"))
    for kind in ("preview", "auto"):
        f = lang + "-" + kind + ".mp4"
        shutil.copyfile("wpf/" + f, base / f)
    clips = cliplist(lang)
    assert sum(n for _, n in clips) == round(LENGTH * 60)
    for name, n in clips:
        s = probe(base / name)
        if (int(s["nb_frames"]), s["width"], s["height"], s["avg_frame_rate"]) != (n, 1920, 1080, "60/1"):
            raise ValueError((name, n, s))
    (base / f"{lang}-clips.json").write_text(json.dumps(clips), encoding="utf-8")
    manifest = json.loads(Path("voice/manifest.json").read_text(encoding="utf-8"))[lang]
    timeline(lang, manifest)
    soundtracks(lang, manifest)


def render(lang):
    stems = ["engine", "calls", "serena", lang + "-narration"]
    shots = cliplist(lang)
    m = len(shots)
    args = sum([["-threads", 2, "-i", base / f] for f, _ in shots], [])
    for s in stems:
        args += ["-i", base / (s + ".wav")]
    args += ["-i", f"{lang}.ffmeta"]
    filters = "".join(f"[{i}:v]setpts=PTS-STARTPTS,setsar=1,format=yuv420p[v{i}];" for i in range(m))
    filters += (
        "".join(f"[v{i}]" for i in range(m))
        + f"concat=n={m}:a=0:v=1,settb=1/60,setpts=N,ass={lang}.ass,fade=in:d=.08,fade=out:st=93.10:d=.50[v];"
    )
    filters += (
        "".join(f"[{i}:a]" for i in range(m, m + len(stems)))
        + "amix=inputs=4:normalize=0,alimiter=limit=0.84:level=false:latency=true[a]"
    )
    run(
        *args,
        "-filter_complex_threads",
        4,
        "-filter_complex",
        filters.replace("d=.", "d=0."),
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-map_metadata",
        m + len(stems),
        "-map_chapters",
        m + len(stems),
        "-c:v",
        "libx264",
        "-r",
        60,
        "-t",
        LENGTH,
        "-threads",
        7,
        "-preset",
        "veryfast",
        "-crf",
        "16",
        "-colorspace",
        "bt709",
        "-color_primaries",
        "bt709",
        "-color_trc",
        "bt709",
        "-c:a",
        "aac",
        "-ar",
        48000,
        "-b:a",
        "256k",
        "-movflags",
        "+faststart",
        master / f"ZTMZ-First-Corner-{lang}.mp4",
    )
    print("DONE", lang, flush=True)


if __name__ == "__main__":
    for lang in ["zh", "en"]:
        if "prep" in sys.argv:
            prepare(lang)
        if "render" in sys.argv:
            render(lang)
