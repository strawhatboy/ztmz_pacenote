"""19.2s WPF picture for the stage-help video. Run from this folder with python render.py."""

from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageFont, ImageDraw
import bisect, os, sys, wave, array, subprocess as sp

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


@lru_cache(2)
def levels(label):
    with wave.open("../../switch/" + label + ".wav", "rb") as audio:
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
            f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={lang}-guide.ass,fade=in:d=0.06",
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
        for n in range(1152):
            p.stdin.write(frame(n / 60).tobytes())
    finally:
        p.stdin.close()
    assert p.wait() == 0


def make_guide(lang):
    zh = lang == "zh"

    def text(c, e):
        return c if zh else e

    title = text("试听正常，进游戏却没路书？", "Preview works, but no calls in game?")
    lines = []

    def badge(a, b, n, s):
        L, r, txt, _ = layer(a, b)
        w = width(s, 43) + 60
        r(60, 49, w + 76, 73)
        r(60, 49, 76, 73, amber, "00", 1)
        txt(98, 84, n, 45, bg)
        txt(136 + w / 2, 84, s, 43)
        lines.extend(L)

    L, r, txt, _ = layer(0.03, 6.40)
    w = width(title, 57) + 87
    r(60, 49, w, 141, bg, "0B")
    r(60, 49, 9, 141, amber, "00", 1)
    txt(95, 86, "ZTMZ   /   WPF", 34, amber, 2, 4)
    txt(92, 144, title, 57, white, 2, 4)
    lines.extend(L)
    badge(6.52, 11.02, "01", text("自动选择游戏", "Auto Game Selection"))
    badge(11.08, 14.71, "02", text("已启动游戏？", "Game already running?"))
    L, r, txt, _ = layer(11.09, 14.71)
    r(109, 315, 8, 295, amber, "00", 1)
    txt(155, 353, text("选错游戏了？", "Wrong game?"), 88, white, 2, 4)
    txt(155, 465, text("点游戏封面，选择", "Click the game art and choose"), 54, white, 2, 4)
    txt(155, 564, "DiRT Rally 2.0", 73, amber, 2, 4)
    lines.extend(L)
    badge(14.82, 19.20, "03", text("当前地图", "Current Track"))
    L, r, txt, _ = layer(16.55, 19.20)
    s = text("示例赛段", "Example stage")
    w = width(s, 41) + width("Fury Lake Depart", 47) + 134
    x = 1860 - w
    r(x, 49, w, 81, bg, "09", 1)
    r(x, 49, 7, 81, sea, "00", 2)
    txt(x + 34, 88, s, 41, sea, 3, 4)
    txt(x + width(s, 41) + 74, 88, "Fury Lake Depart", 47, white, 3, 4)
    lines.extend(L)
    Path(lang + "-guide.ass").write_text(hdr + "".join(lines), encoding="utf-8-sig")


def camera(lang):
    zh = lang == "zh"

    def sequence(key):
        files = sorted(Path("../../../ch05/" + lang + "-" + key).glob("*.png"))
        pts = [int(f.stem) * 0.001 for f in files]
        return lambda t: files[max(0, bisect.bisect_right(pts, t) - 1)]

    play = sequence("05-begin")
    auto = sequence("06-begin")
    manual = sequence("06")

    def picker(t):
        points = [(11.04, 0.55), (11.92, 2.42), (12.84, 3.59), (13.61, 4.38), (14.74, 6.34)]
        for (a, s), (b, e) in zip(points, points[1:]):
            if a <= t < b:
                path = manual(s + (e - s) * (t - a) / (b - a))
                break
        im = Image.new("RGB", (1920, 1080), "#" + bg)
        x0 = 305 if zh else 330
        y0 = 92
        area = read(path).crop((x0, y0, x0 + 300, y0 + 407))
        card = area.resize((630, 855), Image.Resampling.BICUBIC)
        # Only show the popup while it is actually present in the recording.
        moving = ease(t, 11.47, 12.01) - ease(t, 13.65, 14.27)
        x, y = 1119, round(316 - 262 * moving)
        mask = Image.new("L", card.size)
        d = ImageDraw.Draw(mask)
        d.rounded_rectangle((0, 0, 629, 300), radius=17, fill=255)
        if 2519 <= int(path.stem) < 4390:
            h = round(514 * ease(t, 11.98, 12.17))
            if h > 2:
                d.rectangle((57, 300, 576, 300 + h), fill=255)
        im.paste(card, (x, y), mask)

        def area_box(l, u, r, v):
            return (
                round(x + l * 2.1),
                round(y + (u - y0) * 2.1),
                round(x + r * 2.1),
                round(y + (v - y0) * 2.1),
            )

        selected = area_box(21, 103, 281, 223)
        mark(im, selected, fade(t, 11.12, 12.05))
        mark(im, area_box(48, 366, 255, 472), fade(t, 12.16, 13.64))
        mark(im, selected, fade(t, 13.74, 14.73), True)
        return im

    def frame(t):
        if t < 6.45:
            src = play(t + 4.71)
            q = 1 - ease(t, 3.42, 5.56)
            x = (530 if zh else 552) * q
            w = 1180 - x
            y = 0
        elif t < 11.04:
            src = auto((t - 6.45) * 0.99)
            q = ease(t, 6.5, 7.94)
            x = (36 if zh else 61) * q
            y = 12 * q
            w = 1180 - 524 * q
        elif t < 14.74:
            return picker(t)
        else:
            src = auto(4.21)
            q = ease(t, 15.07, 16.54)
            x = (36 if zh else 61) + (530 - 36 if zh else 552 - 61) * q
            y = 12 + 41 * q
            w = 656 - (6 if zh else 28) * q
        im = zoom(src, x, y, w).copy()
        z = 1920 / w

        def box(a, b, c, e, pad=11):
            return (
                round(z * (a - x)) - pad,
                round(z * (b - y)) - pad,
                round(z * (c - x)) + pad,
                round(z * (e - y)) + pad,
            )

        if t < 6.45:
            mark(im, box(676 if zh else 713, 169, 750 if zh else 840, 200), fade(t, 0.15, 1.94))
            alpha = fade(t, 0.78, 3.41, 0.17)
            if alpha > 0.001:
                progress = max(0, min(1, (t - 0.95) / levels("Serena")[1]))
                tile = meter("Serena", round(80 * progress))
                im.paste(tile, (512, 742), tile.getchannel("A").point(lambda p: round(p * alpha)))
        elif t < 11.04:
            mark(im, box(280 if zh else 282, 254, 420 if zh else 470, 284), fade(t, 7.42, 10.98, 0.22))
        else:
            mark(im, box(331 if zh else 356, 109, 581 if zh else 606, 218), fade(t, 14.80, 15.43))
            mark(im, box(616 if zh else 640, 240, 678 if zh else 728, 268), fade(t, 15.83, 19.14, 0.22))
        return im

    return frame


def inspect(lang):
    frame = camera(lang)
    # Preview individual time-coded frame overlays on a padded contact sheet.
    m = Image.new("RGB", (3 * 500, 4 * 285))
    for i, t in enumerate([1.45, 4.13, 6.12, 7.78, 9.86, 11.64, 12.45, 13.3, 14.38, 15.24, 16.21, 18.34]):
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
                lang + "-picture.mp4",
                "-vf",
                "fps=1,scale=352:198,tile=4x5:padding=8",
                "-frames:v",
                "1",
                "-q:v",
                "1",
                lang + "-check.jpg",
            )
