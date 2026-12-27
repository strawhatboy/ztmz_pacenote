"""24s WPF-only tutorial. Run from this folder with python render.py."""

from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageFont, ImageDraw
import bisect, os, sys, wave, json, array, subprocess as sp

os.chdir(Path(__file__).parent)
ff = Path("../../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe").resolve()


def run(*args, **kwargs):
    return sp.run([ff, "-y", "-nostdin", "-loglevel", "error", *args], check=True, **kwargs)


font = ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", 100)
# ASS typography, caption boxes and palette match the main tutorial.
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


def voices():
    cfg = json.loads(Path("../../ch05/clean-profile/config.json").read_text(encoding="utf-8-sig"))
    tokens = cfg["ExamplePacenoteString"].split(",")[:3]
    assert tokens == ["3_left", "over_crest", "dont_cut"] and cfg["AudioProcessType"] == 2
    th = cfg["FactorToRemoveSpaceFromAudioFiles"]

    def head(x, lim):
        return next((k for k, v in enumerate(x) if abs(v) > lim), 0)

    def tail(x, lim):
        return len(x) - head(reversed(x), lim)

    rate = 44100
    stamps = {}
    for serena in [True, False]:
        label = "Serena" if serena else "Xiaoyi"
        data = array.array("f")
        stamps[label] = []
        for t in tokens:
            ogg = (
                Path("../../ch05/clean-profile/codrivers/Serena-Mandarin-review") / t / "1.ogg"
                if serena
                else Path("../../ch05/downloaded-en") / (t + ".ogg")
            )
            x = array.array(
                "f",
                sp.check_output(
                    [
                        ff,
                        "-nostdin",
                        "-loglevel",
                        "error",
                        "-i",
                        str(ogg),
                        "-ac",
                        "1",
                        "-ar",
                        str(rate),
                        "-f",
                        "f32le",
                        "-",
                    ]
                ),
            )
            threshold = max(map(abs, x)) * 1e-5
            x = x[head(x, threshold) : tail(x, threshold)]
            offset = max(0, tail(data, th) - head(x, th))
            for i, z in enumerate(x):
                if i + offset >= len(data):
                    data.append(z)
                else:
                    data[i + offset] += z
            stamps[label].append([t, offset / rate, len(data) / rate])
        run(
            "-ar",
            str(rate),
            "-ac",
            "1",
            "-f",
            "f32le",
            "-i",
            "-",
            "-af",
            "loudnorm=I=-19:TP=-2:LRA=7",
            "-ar",
            "48000",
            "-c:a",
            "pcm_s16le",
            label + ".wav",
            input=data.tobytes(),
        )
    Path("tokens.json").write_text(json.dumps(stamps, indent=2))
    run(
        "-i",
        "Serena.wav",
        "-i",
        "Xiaoyi.wav",
        "-filter_complex",
        "[0:a]adelay=250:all=1[a];[1:a]adelay=21250:all=1[b];[a][b]amix=inputs=2:normalize=0,apad=whole_dur=24,atrim=duration=24,pan=stereo|c0=c0|c1=c0[out]",
        "-map",
        "[out]",
        "-ar",
        "48000",
        "-c:a",
        "pcm_s16le",
        "codrivers.wav",
    )
    for lang, code in [("zh", "zh-CN"), ("en", "en-US")]:
        run(
            "-i",
            f"../../ch11/11-{code}.wav",
            "-af",
            "atrim=duration=17.6,asetpts=PTS-STARTPTS,aresample=48000,adelay=3000:all=1,apad=whole_dur=24,atrim=duration=24,pan=stereo|c0=c0|c1=c0",
            "-ar",
            "48000",
            "-c:a",
            "pcm_s16le",
            lang + "-narration.wav",
        )
        run(
            "-i",
            lang + "-narration.wav",
            "-i",
            "codrivers.wav",
            "-filter_complex",
            "amix=inputs=2:normalize=0",
            "-ac",
            "1",
            "-ar",
            "12000",
            lang + "-review.wav",
        )


def captions(lang):
    zh = lang == "zh"

    def t(a, b):
        return a if zh else b

    voice = t("左三，过坡，不要切弯。", "Left three over crest, don’t cut.")
    spoken = (
        Path("../../ch11/11-" + t("zh-CN", "en-US") + ".srt")
        .read_text(encoding="utf-8-sig")
        .strip()
        .split("\n\n")
    )
    pts = [
        3.18,
        t(4.60, 4.35),
        7.85,
        10.65,
        t(14.10, 14.45),
        t(17.10, 16.17),
        t(18.70, 18.93),
        t(20.56, 20.35),
    ]
    cues = (
        [(0.20, 2.74, voice)]
        + [(a, b, spoken[i].splitlines()[-1]) for i, (a, b) in enumerate(zip(pts, pts[1:]))]
        + [(21.22, 23.62, voice)]
    )
    if not zh:
        cues[6] = (*cues[6][:2], "Open the voice list, select the name you just downloaded,")
        cues[7] = (*cues[7][:2], "and press play.")
        cues = [(a, b, s.replace("’", chr(39))) for a, b, s in cues]
    Path(lang + ".srt").write_text(
        "".join(f"{i + 1}\n{ts(a)} --> {ts(b)}\n{s}\n\n" for i, (a, b, s) in enumerate(cues)),
        encoding="utf-8-sig",
    )
    lines = []
    for a, b, s in cues:
        L, r, txt, _ = layer(a, b)
        size = 58 if zh else 56
        w = width(s, size) + 84
        assert w < 1820, (s, w)
        r(960 - w // 2, 949, w, 80, bg, "10", 3)
        if s == voice:
            r(960 - w // 2, 949, 6, 80, sea, "00", 4)
        txt(960, 987, s.replace("’", chr(39)), size, white, 5)
        lines.extend(L)
    Path(lang + ".ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")
    lines = []

    def badge(a, b, n, s, side="left", c=amber):
        L, r, txt, _ = layer(a, b)
        w = width(s, 43) + 60
        x = 60 if side == "left" else 1860 - 76 - w
        y = 49
        r(x, y, w + 76, 73)
        r(x, y, 76, 73, c, "00", 1)
        txt(x + 38, y + 35, n, 45, bg)
        txt(x + 76 + w / 2, y + 35, s, 43)
        lines.extend(L)

    L, r, txt, _ = layer(0.03, 3.08)
    title = t("下载和切换领航员", "Download and switch co-drivers")
    w = width(title, 57) + 83
    r(60, 49, w, 141, bg, "0B")
    r(60, 49, 9, 141, amber, "00", 1)
    txt(95, 86, "ZTMZ   /   WPF", 34, amber, 2, 4)
    txt(92, 144, title, 57, white, 2, 4)
    lines.extend(L)
    badge(3.22, 7.40, "01", t("更多", "More"))
    badge(7.53, 12.17, "02", t("下载", "Download") + "   /   Default (微软xiaoyi)")
    badge(12.2, 14.36, "02", t("已安装，无需点击导出", "Installed  ·  Skip Export"), c=sea)
    badge(14.41, 15.68, "03", t("首页", "Home"), "right")
    badge(15.80, 19.07, "04", t("切换领航员", "Select a voice"))
    badge(19.13, 21.20, "05", t("试听", "Play Example"))
    Path(lang + "-guide.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")


def ease(t, a, b):
    q = min(1, max(0, (t - a) / (b - a)))
    return q * q * q * (10 - 15 * q + 6 * q * q)


def fade(t, a, b, d=0.14):
    return ease(t, a, a + d) - ease(t, b - d, b)


def mark(im, box, alpha, mint=False):
    if alpha < 0.01:
        return
    x, y, u, v = box
    d = ImageDraw.Draw(im, "RGBA")
    for p, col, w in [
        (2, (18, 104, 84) if mint else (107, 70, 1), 6),
        (0, (83, 236, 188) if mint else (255, 191, 29), 5),
    ]:
        d.rounded_rectangle(
            (x - p, y - p, u + p, v + p), radius=11 + p, width=w, outline=col + (round(alpha * 255),)
        )


@lru_cache(2)
def levels(label):
    with wave.open(label + ".wav", "rb") as audio:
        sound = array.array("h", audio.readframes(audio.getnframes()))
        duration = len(sound) / audio.getframerate()

    def strength(i):
        j = round(i * len(sound) / 80)
        k = round((i + 1) * len(sound) / 80)
        return (sum(v * v for v in sound[j:k]) / (k - j)) ** 0.5

    E = list(map(strength, range(80)))
    return [round(4 + 28 * (v / max(E)) ** 0.66) for v in E], duration


meterfont = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", 36)


@lru_cache(170)
def meter(label, idx):
    tile = Image.new("RGBA", (896, 106), (12, 23, 32, 232))
    d = ImageDraw.Draw(tile)
    d.rectangle((0, 0, 8, 105), fill="#" + amber)
    d.text((43, 51), label, font=meterfont, anchor="lm", fill="white")
    d.rectangle((188, 24, 189, 82), fill=(73, 88, 94))
    for i, h in enumerate(levels(label)[0]):
        x = 220 + 8 * i
        col = "#" + amber if i < idx else (133, 149, 160)
        d.rounded_rectangle((x, 53 - h, x + 4, 53 + h), radius=2, fill=col)
    return tile


def volume(im, t):
    a = fade(t, 0.01, 2.85, 0.16) + fade(t, 21.08, 23.94, 0.16)
    if a < 0.001:
        return
    label, start = ("Serena", 0.25) if t < 3 else ("Xiaoyi", 21.25)
    current = min(1, max(0, (t - start) / levels(label)[1]))
    w = meter(label, round(80 * current))
    im.paste(w, (512, 747), w.getchannel("A").point(lambda p: round(p * a)))


@lru_cache(8)
def read(path):
    return Image.open(path).convert("RGB")


@lru_cache(4)
def zoom(path, x, y, w):
    return read(path).resize(
        (1920, 1080), Image.Resampling.BICUBIC, box=(x, y, min(1180, x + w), y + w * 9 / 16)
    )


def camera(lang):
    zh = lang == "zh"

    def sequence(key):
        files = sorted(Path("../../ch05/" + lang + "-" + key).glob("*.png"))
        pts = [int(f.stem) * 0.001 for f in files]
        return lambda t: files[max(0, bisect.bisect_right(pts, t) - 1)]

    before = sequence("05-begin")
    start = sequence("start")
    end = sequence("return")
    keys = [
        (2.9, 4.95),
        (4.5, 5.10),
        (7.25, 6.75),
        (7.47, 7.21),
        (8, 8.4),
        (9.5, 10.2),
        (10.15, 11.17),
        (12.10, 14.50),
        (13.98, 16),
        (15.5, 17.55),
        (16.9, 19.65),
        (18.69, 21.40),
        (20.65, 23.05),
        (24, 25.88),
    ]

    def source(t):
        if t < 2.9:
            return before(t + 5.31)
        for (a, s), (b, e) in zip(keys, keys[1:]):
            if a <= t < b:
                v = s + (e - s) * (t - a) / (b - a)
                return start(v) if v < 16 else end(v - 16)

    def frame(t):
        if 7.4 <= t < 15.68:
            q = ease(t, 7.68, 8.85) - ease(t, 13.53, 14.65)
            x = 92 * q
            y = 155 * q
            w = 1180 - 106 * q
        else:
            q = 1 - ease(t, 2.42, 3.45) + ease(t, 4.12, 5.54) - float(t >= 15.68) + ease(t, 15.68, 16.94)
            x = (530 if zh else 552) * q
            y = 0
            w = 1180 - x
        im = zoom(source(t), x, y, w).copy()
        z = 1920 / w

        def box(a, b, c, e, pad=11):
            return (
                max(4, round(z * (a - x)) - pad),
                max(4, round(z * (b - y)) - pad),
                min(1916, round(z * (c - x)) + pad),
                min(1076, round(z * (e - y)) + pad),
            )

        play = box(676 if zh else 713, 169, 750 if zh else 840, 200)
        mark(im, play, fade(t, 0, 1.29) + fade(t, 19.23, 22.13))
        mark(im, box(920 if zh else 1026, 169, 994 if zh else 1105, 200), fade(t, 5.17, 7.4))
        row = box(121 if zh else 146, 505, 1137, 561, 1)
        mark(im, row, fade(t, 8.63, 12.16))
        mark(im, box(1017 if zh else 982, 517, 1091, 549, 6), fade(t, 9.36, 10.41))
        mark(im, row, fade(t, 12.16, 14.31), True)
        mark(im, box(5, 49, 73 if zh else 98, 107, 4), fade(t, 14.43, 15.61))
        mark(im, box(676 if zh else 713, 106, 1121, 159), fade(t, 15.97, 16.94) + fade(t, 18.75, 19.17))
        mark(im, box(676 if zh else 713, 165, 1121, 221, 2), fade(t, 17.04, 18.68))
        volume(im, t)
        return im

    return frame


def encode(lang):
    frame = camera(lang)
    p = sp.Popen(
        [
            ff,
            "-y",
            "-loglevel",
            "error",
            "-nostdin",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-s",
            "1920x1080",
            "-framerate",
            "60",
            "-i",
            "-",
            "-vf",
            f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={lang}-guide.ass,fade=in:d=0.06,fade=out:st=23.65:d=0.35",
            "-c:v",
            "libx264",
            "-threads",
            "4",
            "-preset",
            "veryfast",
            "-crf",
            "15",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-colorspace",
            "bt709",
            "-movflags",
            "+faststart",
            "-an",
            f"{lang}-picture.mp4",
        ],
        stdin=sp.PIPE,
    )
    try:
        for n in range(1440):
            p.stdin.write(frame(n / 60).tobytes())
    finally:
        p.stdin.close()
    assert p.wait() == 0


def finish(lang):
    run(
        "-threads",
        "3",
        "-i",
        lang + "-picture.mp4",
        "-i",
        lang + "-narration.wav",
        "-i",
        "codrivers.wav",
        "-filter_complex",
        f"[0:v]ass={lang}.ass[v];[1:a][2:a]amix=inputs=2:normalize=0,alimiter=limit=0.84:level=false:latency=true[a]",
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-c:v",
        "libx264",
        "-crf",
        "16",
        "-threads",
        "4",
        "-preset",
        "veryfast",
        "-r",
        "60",
        "-pix_fmt",
        "yuv420p",
        "-colorspace",
        "bt709",
        "-color_primaries",
        "bt709",
        "-color_trc",
        "bt709",
        "-c:a",
        "aac",
        "-b:a",
        "256k",
        "-ar",
        "48000",
        "-t",
        "24",
        "-movflags",
        "+faststart",
        lang + ".mp4",
    )
    run(
        "-threads",
        "3",
        "-i",
        lang + ".mp4",
        "-vf",
        "fps=1,scale=352:198,tile=4x6",
        "-frames:v",
        "1",
        "-q:v",
        "2",
        lang + "-check.jpg",
    )


if __name__ == "__main__":
    if not sys.argv[1:] or "prep" in sys.argv:
        voices()
        for lang in ["zh", "en"]:
            captions(lang)
    if not sys.argv[1:] or "all" in sys.argv:
        jobs = [sp.Popen([sys.executable, "render.py", lang]) for lang in ["zh", "en"]]
        assert [p.wait() for p in jobs] == [0, 0]
    for lang in ["zh", "en"]:
        if lang in sys.argv:
            encode(lang)
            finish(lang)
