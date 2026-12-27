"""20-second WPF walkthrough for volume and speech rate. Run from this folder with python render.py."""

import array
import bisect
import itertools
import os
import subprocess as sp
import sys
import wave
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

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
    with wave.open("../switch/" + label + ".wav", "rb") as audio:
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
    source = read(path)
    if x < 0 or y < 0 or x + w > source.width or y + w * 9 / 16 > source.height:
        # Keep the whole 1180×760 window visible before moving in. The top and
        # bottom margins leave the application title and navigation unobscured.
        plate = Image.new("RGB", (2020, 1160), "#" + bg)
        plate.paste(source, (420, 200))
        source = plate
        x += 420
        y += 200
    return source.resize((1920, 1080), Image.Resampling.BICUBIC, box=(x, y, x + w, y + w * 9 / 16))


WINDOW = (-370, -150, 1920)


def glide(t, start, end, origin, target):
    k = ease(t, start, end)
    return tuple(a + k * (b - a) for a, b in zip(origin, target))


def direction(im, x0, x1, y, progress, color):
    """Point along the real slider without substituting a new WPF setting."""
    if progress < 0.03:
        return
    tip = round(x0 + (x1 - x0) * progress)
    span = min(19, abs(tip - x0) // 2)
    tail = tip - (span if x1 > x0 else -span)
    d = ImageDraw.Draw(im)
    for c, stroke in (("#122636", 13), ("#" + color, 7)):
        d.line((x0, y, tip, y), fill=c, width=stroke)
        d.line([(tail, y-span), (tip, y), (tail, y+span)], fill=c, width=stroke, joint="curve")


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
            f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={lang}-guide.ass",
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
            f"../media/guide-{lang}-mix.mp4",
        ],
        stdin=sp.PIPE,
    )
    try:
        for n in range(1200):
            p.stdin.write(frame(n / 60).tobytes())
    finally:
        p.stdin.close()
    assert p.wait() == 0


def make_guide(lang):
    zh = lang == "zh"

    def text(c, e):
        return c if zh else e

    lines = []

    def badge(a, b, n, s):
        L, r, txt, _ = layer(a, b)
        w = width(s, 43) + 60
        r(60, 49, w + 76, 73)
        r(60, 49, 76, 73, amber, "00", 1)
        txt(98, 84, n, 45, bg)
        txt(136 + w / 2, 84, s, 43)
        lines.extend(L)

    def upper_note(a, b, label):
        L, r, txt, _ = layer(a, b)
        w = width(label, 43) + 78
        x = 1860 - w
        r(x, 49, w, 73, bg, "0B")
        r(x, 49, 7, 73, sea, "00", 1)
        txt(x + w / 2 + 4, 84, label, 43, white)
        lines.extend(L)

    badge(0, 5.43, "01", text("首页   /   播放音量", "Home   /   Playback Volume"))
    upper_note(1.43, 5.40, text("←  调低      调高  →", "←  Quieter      Louder  →"))
    badge(5.51, 8.89, "02", text("恢复原音量   /   0 dB", "Reset volume   /   0 dB"))
    upper_note(7.13, 8.90, text("原始音量   /   0 dB", "Original volume   /   0 dB"))
    badge(8.98, 14.65, "03", text("播放语速", "Speech Rate"))
    upper_note(9.22, 12.44, text("←  调慢      调快  →", "←  Slower      Faster  →"))
    upper_note(12.50, 14.65, text("正常语速   /   ×1.00", "Normal rate   /   ×1.00"))
    badge(14.77, 17.94, "04", text("试听", "Play Example"))
    Path(lang + "-guide.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")


def sequence(lang, tag):
    paths = sorted(Path("../../ch05/" + lang + "-" + tag).glob("*.png"))
    times = [int(f.stem) / 1000 for f in paths]
    return lambda t: paths[max(0, bisect.bisect_right(times, t) - 1)]


def map_time(t, keys):
    for (a, s), (b, end) in itertools.pairwise(keys):
        if a <= t < b:
            return s + (end - s) * (t - a) / (b - a)
    return keys[-1][1]


def camera(lang):
    zh = lang == "zh"
    volume = sequence(lang, "09")
    example = sequence(lang, "return")
    volume_keys = [(0, 0.83), (1.22, 2.10), (2.52, 3.93), (3.59, 5.02), (3.93, 5.23), (5.46, 5.76)]
    example_keys = [(14.65, 5.87), (16.28, 6.44), (17.72, 7.05), (20, 9.63)]
    value_left = 782 if zh else 807
    value_right = 832 if zh else 857
    home_x = 574 if zh else 596
    playback = (home_x, 209, 1168 - home_x)
    speech = (home_x, 246, 1168 - home_x)
    play = (home_x - 44, 0, 1224 - home_x)

    def frame(t):
        if t < 8.75:
            x, y, w = glide(t, 0.62, 2.16, WINDOW, playback)
            # The original take stops at +3 dB. Cut to its real 0 dB state
            # with an unchanged camera after the reset button is highlighted.
            source = volume(map_time(t, volume_keys)) if t < 7.1 else example(8.55)
        elif t < 14.65:
            x, y, w = glide(t, 8.75, 9.89, playback, speech)
            source = example(8.55)
        else:
            x, y, w = glide(t, 14.65, 16.00, speech, play)
            source = example(map_time(t, example_keys))
        im = zoom(source, x, y, w).copy()

        def box(l, u, r, b, pad=9):
            z = 1920 / w
            return (
                round(z * (l - x)) - pad,
                round(z * (u - y)) - pad,
                round(z * (r - x)) + pad,
                round(z * (b - y)) + pad,
            )

        if t < 5.46:
            mark(im, box(614 if zh else 639, 319, 1126, 348), fade(t, 0.68, 5.44, 0.16))
            mark(im, box(value_left, 322, value_right, 345, 7), fade(t, 3.60, 5.45, 0.18), True)
        elif t < 8.94:
            mark(im, box(1074, 319, 1123, 347), fade(t, 5.50, 7.25, .17))
            mark(im, box(value_left, 322, value_right, 345), fade(t, 7.1, 8.88, .16), True)
        elif t < 14.65:
            mark(im, box(614 if zh else 639, 396, 1126, 430), fade(t, 8.98, 14.63, 0.17))
            a, y0, b, _ = box(854 if zh else 879, 426, 1117, 426, 0)
            for start, stop, left in ((9.9,11.1,True),(11.1,12.45,False)):
                if start <= t < stop:
                    centre = (a+b)//2
                    direction(im, centre + (-50 if left else 50), a if left else b, y0,
                              ease(t,start,start+.68),amber)
            mark(im, box(value_left, 401, value_right, 425, 6), fade(t,12.48,14.65,.17), True)
        else:
            mark(im, box(676 if zh else 713, 169, 750 if zh else 840, 200, 11), fade(t, 15.40, 18.55, 0.2))
            alpha = fade(t, 17.82, 20.15, 0.15)
            if alpha > 0.001:
                progress = max(0, min(1, (t - 18) / levels("Xiaoyi")[1]))
                tile = meter("Xiaoyi", round(80 * progress))
                im.paste(tile, (512, 744), tile.getchannel("A").point(lambda p: round(p * alpha)))
        return im

    return frame


def inspect(lang):
    frame = camera(lang)
    # Preview individual time-coded frame overlays on a padded contact sheet.
    m = Image.new("RGB", (3 * 500, 4 * 285))
    for i, t in enumerate([0.32, 1.93, 3.26, 4.80, 5.90, 7.64, 9.53, 11.3, 13.61, 15.32, 17.9, 18.77]):
        raw = frame(t)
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
            f"setpts=PTS+{t}/TB,ass={lang}-guide.ass,scale=496:279",
            "-frames:v",
            "1",
            "-pix_fmt",
            "rgb24",
            "-f",
            "rawvideo",
            "-",
            input=raw.tobytes(),
            stdout=sp.PIPE,
        ).stdout
        m.paste(Image.frombytes("RGB", (496, 279), data), (i % 3 * 500, i // 3 * 285))
    m.save(lang + "-preview.jpg", quality=96)


if __name__ == "__main__":
    for lang in ["zh", "en"]:
        if len(sys.argv) > 2 and lang not in sys.argv:
            continue
        make_guide(lang)
        if "preview" in sys.argv:
            inspect(lang)
        else:
            encode(lang)
            run(
                "-i",
                f"../media/guide-{lang}-mix.mp4",
                "-vf",
                "fps=1,scale=352:198,tile=4x5:padding=8",
                "-frames:v",
                "1",
                "-q:v",
                "1",
                lang + "-check.jpg",
            )
