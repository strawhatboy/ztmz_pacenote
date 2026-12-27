"""21s WPF-only troubleshooting tutorial. Run from this folder with python render.py."""

from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageFont, ImageDraw
import bisect, os, sys, math, wave, json, array, subprocess as sp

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


from shutil import copyfile
from array import array as pcm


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


@lru_cache(8)
def read(path):
    return Image.open(path).convert("RGB")


@lru_cache(4)
def zoom(path, x, y, w):
    return read(path).resize(
        (1920, 1080), Image.Resampling.BICUBIC, box=(x, y, min(1180, x + w), y + w * 9 / 16)
    )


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
            f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={lang}-guide.ass,fade=in:d=0.06,fade=out:st=20.65:d=0.35",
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
        for n in range(1260):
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
        "21",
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
        "fps=1,scale=352:198,tile=3x7:padding=12",
        "-frames:v",
        "1",
        "-q:v",
        "2",
        lang + "-check.jpg",
    )


def volume(im, t):
    alpha = fade(t, 17.83, 20.82, 0.19)
    if alpha <= 0:
        return
    current = max(0, min(1, (t - 18) / levels("Serena")[1]))
    w = meter("Serena", round(80 * current))
    im.paste(w, (512, 710), w.getchannel("A").point(lambda p: round(p * alpha)))


def timing(lang):
    # Preview is disabled while muted. Show an installed voice first, then reset, then test.
    zh = lang == "zh"
    return dict(
        voice=0.72,
        reset=3.95,
        play=8.78 if zh else 8.68,
        click=10.10,
        retry=8.18 if zh else 6.33,
        open=13.53,
        select=15.68,
        final=17.61,
        call=18.0,
    )


def camera(lang):
    zh = lang == "zh"
    tp = timing(lang)

    def sequence(key):
        files = sorted(Path("../../ch05/" + lang + "-" + key).glob("*.png"))
        pts = [int(f.stem) * 0.001 for f in files]
        return lambda t: files[max(0, bisect.bisect_right(pts, t) - 1)]

    start = sequence("start")
    sound = sequence("14-begin")
    keys = [(0, 0), (1.82, 2.05), (3.39, 4.5), (3.82, 4.86)]
    audio = [
        (3.82, 0),
        (7.61, 0.30),
        (tp["click"], 2.42),
        (11.28, 3.53),
        (tp["open"], 5.38),
        (tp["select"], 7.14),
        (tp["final"], 9.18),
        (21, 13.10),
    ]

    def source(t):
        for (a, s), (b, e) in zip(keys if t < 3.82 else audio, (keys if t < 3.82 else audio)[1:]):
            if a <= t < b:
                return (start if t < 3.82 else sound)(s + (e - s) * (t - a) / (b - a))

    def frame(t, cover=False):
        # Retain enough context to orient the viewer. Vertical pans follow the recorded pointer.
        if t < 3.82:
            q = ease(t, 0.38, 1.75)
            x = (530 if zh else 552) * q
            y = 0
            w = 1180 - x
        else:
            focus = ease(t, 3.94, 5.00) - ease(t, 7.49, 8.84)
            output = ease(t, 11.15, 12.85) - ease(t, 15.89, 17.17)
            x = (530 if zh else 552) + (42 if zh else 20) * (focus + output)
            w = 1180 - x
            y = 151 * focus + 196 * output
        if cover:
            x, y, w = 582, 218, 586
        im = zoom(source(t), x, y, w).copy()
        z = 1920 / w

        def box(a, b, c, e, pad=11):
            return (
                max(4, round(z * (a - x)) - pad),
                max(4, round(z * (b - y)) - pad),
                min(1916, round(z * (c - x)) + pad),
                min(1076, round(z * (e - y)) + pad),
            )

        if t < 3.82:
            mark(im, box(676 if zh else 713, 106, 1121, 159), fade(t, 0.75, 1.99))
            mark(im, box(676 if zh else 713, 165, 1121, 221, 3), fade(t, 2.0, 3.41))
        elif t < 8:
            mark(im, box(615, 319, 1121, 347), fade(t, 4.04, 5.57 if zh else 5.82))
            mark(im, box(1075, 319, 1121, 347), fade(t, 5.53 if zh else 5.78, 7.87))
        else:
            mark(
                im,
                box(676 if zh else 713, 169, 750 if zh else 840, 200),
                fade(t, 8.5, 11.33) + fade(t, 16.76, 18.57),
            )
            mark(im, box(615, 274, 1121, 311, 7), fade(t, 12.02, 13.70))
            mark(im, box(769 if zh else 792, 317, 1120, 354, 3), fade(t, 13.81, 15.73))
            mark(im, box(769 if zh else 792, 274, 1120, 311, 5), fade(t, 15.77, 16.56), True)
            volume(im, t)
        return im

    return frame


def badges(lang):
    zh = lang == "zh"

    def t(a, b):
        return a if zh else b

    title = t("试听没声音？", "Can't hear the preview?")

    def titlebar(cover=False):
        L, r, txt, _ = layer(0.04, 2.12)
        size = 90 if cover else 61
        w = width(title, size) + 85
        h = 158 if cover else 143
        r(60, 49, w, h, bg, "0B")
        r(60, 49, 9, h, amber, "00", 1)
        txt(95, 90, "ZTMZ   /   WPF", 40 if cover else 34, amber, 2, 4)
        txt(92, 150 if cover else 144, title, size, white, 2, 4)
        return L

    lines = titlebar()

    def badge(a, b, n, s, c=amber):
        L, r, txt, _ = layer(a, b)
        x, y = 60, 49
        w = width(s, 43) + 60
        r(x, y, w + 76, 73)
        r(x, y, 76, 73, c, "00", 1)
        txt(x + 38, y + 35, n, 45, bg)
        txt(x + 76 + w / 2, y + 35, s, 43)
        lines.extend(L)

    badge(2.18, 3.80, "01", t("已安装的领航员", "Installed voice"))
    badge(3.89, t(5.51, 5.80), "02", t("播放音量", "Playback Volume"))
    badge(t(5.55, 5.84), 8.16, "02", t("恢复原音量   /   0 dB", "Reset volume   /   0 dB"))
    badge(8.30, 11.14, "03", t("试听", "Play Example"))
    badge(11.30, 16.20, "04", t("播放设备", "Playback Device"))
    badge(16.29, 17.91, "05", t("再次试听", "Try again"))
    L, r, txt, _ = layer(12.12, 16.15)
    note = t("设备名为示例", "Example device names")
    w = width(note, 35) + 52
    r(1860 - w, 49, w, 73, bg, "16")
    txt(1860 - w / 2, 84, note, 35, white)
    lines.extend(L)
    Path(lang + "-guide.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")
    Path(lang + "-cover.ass").write_text(hdr + "".join(titlebar(True)), encoding="utf-8-sig")

    im = camera(lang)(6.21, True)
    im.save(lang + "-volume.png")
    # Show the real device and volume rows, framed for small thumbnails.
    im = im.crop((73, 161, 1799, 467))
    cover = Image.new("RGB", (1920, 1080), "#" + bg)
    draw = ImageDraw.Draw(cover)
    hfont = ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", 163 if zh else 132)
    kicker = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", 57)
    draw.rectangle((101, 164, 114, 483), fill="#" + amber)
    draw.text((168, 211), "ZTMZ    /    WPF", font=kicker, fill="#" + amber, anchor="lm")
    draw.text((154, 366), title, font=hfont, fill="white", anchor="lm")
    for i, h in enumerate(levels("Serena")[0]):
        x = 1173 + 8 * i
        draw.rounded_rectangle(
            (x, 211 - h, x + 4, 211 + h), radius=2, fill="#" + (amber if i < 41 else "70848F")
        )
    mask = Image.new("L", im.size)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, im.width - 1, im.height - 1), radius=23, fill=255)
    cover.paste(im, (97, 599), mask)
    cover.save(lang + "-cover.jpg", quality=96, subsampling=0)


def captions(lang):
    zh = lang == "zh"

    def t(a, b):
        return a if zh else b

    tp = timing(lang)
    voice = t("左三，过坡，不要切弯。", "Left three over crest, don't cut.")
    cues = [
        (0.62, 3.84, t("在首页，先选一个已安装的领航员。", "On Home, choose an installed co-driver.")),
        (3.87, t(5.51, 5.78), t("如果播放音量已静音，", "If playback is muted,")),
        (t(5.51, 5.78), 8.32, t("点右边的 0 dB 恢复。", "click 0 dB to reset the volume.")),
        (tp["play"] - 0.08, 10.74, t("点一下试听。", "Click Play Example.")),
        (11.01, t(12.69, 12.17), t("没听到？", "Still quiet?")),
        (t(12.69, 12.17), t(13.64, 13.68), t("点开输出设备，", "Open the output list,")),
        (
            t(13.64, 13.68),
            t(15.61, 16.17),
            t("选你正在用的耳机或者音箱，", "select the headphones or speakers you're using,"),
        ),
        (t(15.61, 16.17), 17.83, t("再点一次播放。", "and press play again.")),
        (17.96, 20.57, voice),
    ]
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
        txt(960, 987, s, size, white, 5)
        lines.extend(L)
    Path(lang + ".ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")


def voice_stems(lang):
    zh = lang == "zh"
    tp = timing(lang)
    rate = 48000
    mix = pcm("h", [0]) * (21 * rate)
    items = []

    def insert(source, pos, cut=0, end=None, af="anull"):
        raw = sp.check_output(
            [
                ff,
                "-nostdin",
                "-loglevel",
                "error",
                "-i",
                source,
                "-af",
                af,
                "-ac",
                "1",
                "-ar",
                "48000",
                "-f",
                "s16le",
                "-",
            ]
        )
        a = pcm("h", raw)[round(cut * rate) : None if end is None else round(end * rate)]
        for i in range(240):
            scale = 0.5 - 0.5 * math.cos(math.pi * i / 240)
            a[i] = round(a[i] * scale)
            a[-1 - i] = round(a[-1 - i] * scale)
        start = round(pos * rate)
        stop = start + len(a)
        assert stop <= 18 * rate and not any(mix[start:stop]), (source, pos, stop / rate)
        mix[start:stop] = a
        print(lang, source, start / rate, stop / rate, flush=True)
        items.append(dict(file=str(source), at=pos, end=stop / rate, source_trim=cut))

    for key in ("voice", "reset"):
        insert("../voice/preview/" + lang + "-" + key + ".wav", tp[key])
    insert("../voice/" + lang + "-preview.wav", tp["play"], 0.53 if zh else 0.758)
    if zh:
        insert("../../ch14/14-zh-CN-guide.wav", 11.00, 3.8, 4.557)
    cut = 4.557 if zh else 4.65
    insert(
        "../../ch14/14-" + ("zh-CN" if zh else "en-US") + "-guide.wav",
        cut + tp["retry"],
        cut,
        8.70 if zh else 11.27,
    )
    Path(lang + "-voice-timing.json").write_text(json.dumps(items, indent=2))
    run(
        "-f",
        "s16le",
        "-ac",
        "1",
        "-ar",
        "48000",
        "-i",
        "-",
        "-af",
        "pan=stereo|c0=c0|c1=c0",
        "-c:a",
        "pcm_s16le",
        lang + "-narration.wav",
        input=mix.tobytes(),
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


def sample():
    # The identical 3-token WPF excerpt was generated from the installed package for Switch.
    copyfile("../switch/Serena.wav", "Serena.wav")
    run(
        "-i",
        "Serena.wav",
        "-af",
        "adelay=18000:all=1,apad=whole_dur=21,atrim=duration=21,pan=stereo|c0=c0|c1=c0",
        "-ar",
        "48000",
        "-c:a",
        "pcm_s16le",
        "codrivers.wav",
    )


if __name__ == "__main__":
    args = sys.argv[1:] or ["prep", "voice", "picture", "publish"]
    if "prep" in args:
        sample()
        for lang in ("zh", "en"):
            badges(lang)
            captions(lang)
    if "voice" in args:
        for lang in ("zh", "en"):
            captions(lang)
            voice_stems(lang)
    if "zh" in args or "en" in args:
        lang = "zh" if "zh" in args else "en"
        if "picture" in args:
            encode(lang)
        if "publish" in args:
            finish(lang)
    elif "picture" in args or "publish" in args:
        jobs = [
            sp.Popen(
                [sys.executable, "render.py", lang] + [arg for arg in args if arg in ("picture", "publish")]
            )
            for lang in ["zh", "en"]
        ]
        assert [p.wait() for p in jobs] == [0, 0]
