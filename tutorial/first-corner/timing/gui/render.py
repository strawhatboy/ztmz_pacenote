"""Localized timing shots for the WPF tutorial. Run from this folder with python render.py."""

from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageFont, ImageDraw
import bisect, os, sys, subprocess as sp

os.chdir(Path(__file__).parent)
ff = Path("../../../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe").resolve()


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


@lru_cache(8)
def read(path):
    return Image.open(path).convert("RGB")


@lru_cache(4)
def zoom(path, x, y, w):
    return read(path).resize(
        (1920, 1080), Image.Resampling.BICUBIC, box=(x, y, min(1180, x + w), y + w * 9 / 16)
    )


def guides(lang, part):
    zh = lang == "zh"

    def t(zh_text, en_text):
        return zh_text if zh else en_text

    lines = []

    def badge(a, b, n, label):
        L, r, txt, _ = layer(a, b)
        w = width(label, 45) + 62
        r(60, 49, w + 76, 75)
        r(60, 49, 76, 75, amber, "00", 1)
        txt(98, 85, n, 45, bg)
        txt(136 + w / 2, 85, label, 45)
        lines.extend(L)

    def result(a, b, label):
        L, r, txt, _ = layer(a, b)
        w = width(label, 48) + 78
        x = 1860 - w
        r(x, 49, w, 75, bg, "0A")
        r(x, 49, 8, 75, sea, "00", 1)
        txt(x + w / 2 + 5, 85, label, 48, white)
        lines.extend(L)

    if part == "intro":
        L, r, txt, _ = layer(0.01, 2.7)
        title = t("路书报得太早或太晚？", "Calls too early or too late?")
        r(981, 140, 872, 209, bg, "00")
        r(981, 140, 10, 209, amber, "00", 1)
        txt(1026, 196, "ZTMZ   /   WPF", 40, amber, 2, 4)
        txt(1023, 275, title, t(87, 71), white, 2, 4)
        lines.extend(L)
        badge(2.8, 6.46, "01", t("首页   /   预播放时间调整", "Home   /   Preplay Time"))
        badge(6.51, 11.49, "02", t("报得太晚？向左拖", "Too late? Drag left"))
        result(8.49, 11.49, t("−0.5 s   /   提前半秒", "−0.5 s   /   Half a second earlier"))
    else:
        badge(0.01, 4.01, "03", t("报得太早？向右拖", "Too early? Drag right"))
        result(2.22, 4.01, t("0.5 s   /   推迟半秒", "0.5 s   /   Half a second later"))
        L, r, txt, _ = layer(4.10, 8.65)
        txt(960, 115, t("预播放时间调整", "Preplay Time"), 53, white)
        txt(444, 252, t("更早", "Earlier"), 86, amber)
        txt(1476, 252, t("更晚", "Later"), 86, amber)
        txt(960, 790, t("播放语速保持不变", "Keep Speech Rate unchanged"), 63, sea)
        lines.extend(L)
    Path(f"{lang}-{part}.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")


def sequence(lang):
    files = sorted(Path("../../../ch05/" + lang + "-10").glob("*.png"))
    pts = [int(f.stem) * 0.001 for f in files]

    def get(sec):
        # Some WPF builds momentarily format a near-zero value as “-0.0 s”.
        # Cut past that single sampled value on each drag.
        if lang == "zh" and 4.594 <= sec < 4.661:
            sec = 4.593
        if 8.498 <= sec < 8.565:
            sec = 8.497
        return files[max(0, bisect.bisect_right(pts, sec) - 1)]

    return get


def camera(lang, part):
    zh = lang == "zh"
    intro = part == "intro"
    source = sequence(lang)
    if intro:
        keys = [
            (0, 0),
            (2.68, 1.1),
            (3.94, 2.18),
            (6.18, 3.72),
            (7.45, 4.32),
            (8.48, 5.32),
            (9.22, 5.85),
            (11.5, 6.36),
        ]
    else:
        keys = [(0, 7.58), (0.86, 7.91), (2.22, 8.97), (2.75, 9.27), (4.05, 9.48)]

    def shot(t):
        for (a, s), (b, e) in zip(keys, keys[1:]):
            if a <= t < b:
                return source(s + (e - s) * (t - a) / (b - a))
        return source(9.48)

    @lru_cache(1)
    def summary():
        # The exact co-driver timing and speech rate rows from Home, left unmodified.
        im = Image.new("RGB", (1920, 1080), "#" + bg)
        # The other localized Home capture at the identical 0.5 s and x1.00
        # settings gives a clean cutaway without a held mouse cursor.
        clean = sorted(Path("../../../ch05/" + lang + "-14-begin").glob("*.png"))[0]
        raw = read(clean).crop((608 if zh else 632, 352, 1133, 435))
        card = raw.resize((1632, round(raw.height * 1632 / raw.width)), Image.Resampling.LANCZOS)
        mask = Image.new("L", card.size)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, card.width - 1, card.height - 1), radius=20, fill=255)
        im.paste(card, (144, 385), mask)
        return im

    def summary_frame(t):
        im = summary().copy()
        d = ImageDraw.Draw(im)
        # Arrows on the dark guide point in the direction of each drag.
        q = ease(t, 4.05, 4.59)
        for left in [True, False]:
            sign = -1 if left else 1
            tail = 298 if left else 1622
            tip = tail + round(126 * q) * sign
            if abs(tip - tail) >= 12:
                d.line((tail, 253, tip, 253), fill="#" + amber, width=10)
                span = min(35, abs(tip - tail))
                d.line(
                    [(tip - sign * span, 253 - span), (tip, 253), (tip - sign * span, 253 + span)],
                    fill="#" + amber,
                    width=10,
                    joint="curve",
                )
        return im

    def frame(t):
        if not intro and t >= 4.05:
            return summary_frame(t)
        if intro and t < 2.7:
            return zoom(shot(t), 0, 0, 1180).copy()
        q = ease(t, 2.73, 4.12) if intro else 1
        x = 372 + ((574 if zh else 596) - 372) * q
        y = 201
        w = 1180 - x - 12 * q
        im = zoom(shot(t), x, y, w).copy()
        z = 1920 / w

        def bounds(a, b, c, e, pad):
            return (
                round(z * (a - x)) - pad,
                round(z * (b - y)) - pad,
                round(z * (c - x)) + pad,
                round(z * (e - y)) + pad,
            )

        row = bounds(614 if zh else 639, 359, 1126, 388, 8)
        value = bounds(782 if zh else 807, 362, 831 if zh else 856, 385, 8)
        if intro:
            mark(im, row, fade(t, 3.04, 11.5, 0.23))
            mark(im, value, fade(t, 5.55, 6.82, 0.19))
            mark(im, value, fade(t, 8.52, 11.5, 0.19), True)
        else:
            mark(im, row, fade(t, 0, 4.04, 0.14))
            mark(im, value, fade(t, 2.23, 4.04, 0.16), True)
        return im

    return frame


def inspect(lang, part):
    frame = camera(lang, part)
    m = Image.new("RGB", (1350, 2 * 257))
    times = [0.64, 2.42, 3.45, 5.23, 7.98, 10.3] if part == "intro" else [0.46, 1.6, 2.88, 3.90, 4.54, 6.25]
    for i, t in enumerate(times):
        data = run(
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
            f"setpts=PTS+{t}/TB,ass={lang}-{part}.ass,scale=444:250",
            "-frames:v",
            "1",
            "-pix_fmt",
            "rgb24",
            "-f",
            "rawvideo",
            "-",
            input=frame(t).tobytes(),
            stdout=sp.PIPE,
        ).stdout
        m.paste(Image.frombytes("RGB", (444, 250), data), (i % 3 * 450, i // 3 * 257))
    m.save(f"{lang}-{part}-preview.jpg", quality=95)


def encode(lang, part):
    frame = camera(lang, part)
    count = 690 if part == "intro" else 510
    basename = lang + "-" + part
    transform = f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={basename}.ass"
    if part == "intro":
        transform += ",fade=in:d=0.08"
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
            transform,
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
            basename + ".mp4",
        ],
        stdin=sp.PIPE,
    )
    try:
        for n in range(count):
            p.stdin.write(frame(n / 60).tobytes())
    finally:
        p.stdin.close()
    assert p.wait() == 0
    run(
        "-i",
        basename + ".mp4",
        "-vf",
        "fps=1,scale=352:198,tile=3x4:padding=8",
        "-frames:v",
        "1",
        "-q:v",
        "1",
        basename + "-check.jpg",
    )


if __name__ == "__main__":
    if len(sys.argv) == 1:
        jobs = [sp.Popen([sys.executable, "render.py", lang]) for lang in ("zh", "en")]
        assert [job.wait() for job in jobs] == [0, 0]
    else:
        for lang in ["zh", "en"]:
            if lang not in sys.argv:
                continue
            for part in ["intro", "outro"]:
                guides(lang, part)
                if "preview" in sys.argv:
                    inspect(lang, part)
                else:
                    encode(lang, part)
