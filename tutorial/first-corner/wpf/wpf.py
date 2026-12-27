"""Frame-accurate bilingual WPF chapter cuts using real WPF captures, the user's Steam capture and the Serena sample."""

from pathlib import Path
import os, wave, array, bisect, subprocess as sp, sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter
from functools import lru_cache

os.chdir(Path(__file__).parent)
ff = Path("../../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe").resolve()
fps = 60
base = (1920, 1080)
amber = (255, 204, 69)
slate = (12, 23, 32)


def ease(t, a, b):
    q = min(1, max(0, (t - a) / (b - a)))
    return q * q * q * (10 - 15 * q + 6 * q * q)


def mark(im, xy, alpha=1):
    if alpha < 0.005:
        return
    x, y, u, v = xy
    d = ImageDraw.Draw(im, "RGBA")
    for p, color, w in [(2, (107, 70, 1, round(140 * alpha)), 6), (0, (255, 191, 29, round(255 * alpha)), 5)]:
        d.rounded_rectangle((x - p, y - p, u + p, v + p), radius=11 + p, width=w, outline=color)


audio = wave.open("sample.wav", "rb")
sound = array.array("h", audio.readframes(audio.getnframes()))
duration = len(sound) / audio.getframerate()
nBars = 80


def strength(i):
    j = round(i * len(sound) / nBars)
    k = round((i + 1) * len(sound) / nBars)
    return (sum(v * v for v in sound[j:k]) / (k - j)) ** 0.5


E = list(map(strength, range(nBars)))
heights = [round(4 + 28 * (v / max(E)) ** 0.66) for v in E]
font = ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", 36)


@lru_cache(None)
def meter(idx):
    tile = Image.new("RGBA", (896, 106), (12, 23, 32, 232))
    d = ImageDraw.Draw(tile)
    d.rectangle((0, 0, 8, 105), fill=amber)
    d.text((43, 51), "Serena", font=font, anchor="lm", fill="white")
    d.rectangle((188, 24, 189, 82), fill=(73, 88, 94))
    for i, h in enumerate(heights):
        x = 220 + 8 * i
        col = amber if i < idx else (133, 149, 160)
        d.rounded_rectangle((x, 53 - h, x + 4, 53 + h), radius=2, fill=col)
    return tile


def volume(im, t):
    a = ease(t, 5.95, 6.20) - ease(t, 12.03, 12.35)
    if a < 0.001:
        return
    current = min(1, max(0, (t - 6.20) / duration))
    w = meter(round(nBars * current))
    im.paste(w, (512, 747), w.getchannel("A").point(lambda p: round(p * a)))


def steam(seq, frames, src_sec, crop, width, height):
    source = os.environ.get("ZTMZ_DR2_EN_VIDEO", "../../recordings/2021-08-03 16-20-29.mp4")
    p = sp.Popen(
        [
            ff,
            "-nostdin",
            "-loglevel",
            "error",
            "-ss",
            str(src_sec),
            "-threads",
            "2",
            "-i",
            source,
            "-vf",
            crop,
            "-an",
            "-frames:v",
            str(frames),
            "-pix_fmt",
            "rgb24",
            "-f",
            "rawvideo",
            "-",
        ],
        stdout=sp.PIPE,
    )
    for _ in range(frames):
        frame = Image.frombytes("RGB", (width, height), p.stdout.read(width * height * 3))
        yield frame
    assert p.wait() == 0


def game():
    # The Steam confirmation is tightly cropped to avoid any account or library information.
    matte = Image.new("RGB", base, slate)
    ImageDraw.Draw(matte).ellipse((48, -40, 1872, 1050), fill=(35, 52, 63))
    matte = matte.filter(ImageFilter.GaussianBlur(220))
    for i, dialog in enumerate(steam("steam", 126, 114.39, "crop=592:326:734:370", 592, 326)):
        t = i / 60
        k = 2.12
        w, h = round(592 * k), round(326 * k)
        x, y = (1920 - w) // 2, (1080 - h) // 2 - 10
        frame = matte.copy()
        f = dialog.resize((w, h), Image.Resampling.LANCZOS)
        frame.paste(f, (x, y))
        mark(
            frame,
            (round(x + 258 * k), round(y + 260 * k), round(x + 428 * k), round(y + 324 * k)),
            ease(t, 0.11, 0.28) - ease(t, 1.78, 2.08),
        )
        yield frame
    for i, screen in enumerate(
        steam("title", 102, 119.99, "crop=1728:972:164:48,scale=1920:1080:flags=lanczos", 1920, 1080)
    ):
        yield screen


def build(lang, part):
    preview = part == "preview"
    zh = lang == "zh"
    name = f"{lang}-{part}"
    paths = sorted(Path("../../ch05/" + lang + ("-05-begin" if preview else "-06-begin")).glob("*.png"))
    times = [int(f.stem) / 1000 for f in paths]

    @lru_cache(10)
    def get(i):
        return Image.open(paths[i]).convert("RGB")

    @lru_cache(4)
    def zoom(i, x, y, w):
        return get(i).resize(base, Image.Resampling.BICUBIC, box=(x, y, x + w, y + w * 9 / 16))

    def camera(t):
        if preview:
            source = t * (5.45 / 6.02) if t < 6.02 else 5.45 + (t - 6.02)
            q = ease(t, 0.5, 2.1) - ease(t, 11.80, 12.97)
            target = 530 if zh else 552
            w = 1180 - target * q
            x = 1180 - w
            y = 0
        else:
            source = t
            q = ease(t, 0.10, 1.48) - 0.42 * ease(t, 4.14, 5.74)
            w = 1180 - 524 * q
            x = (36 if zh else 61) * q
            y = 12 * q
        i = max(0, bisect.bisect_right(times, source) - 1)
        if preview and 7.62 < t < 11.8:
            # The capture is still for this portion. Reuse that exact frame underneath the true voice waveform.
            i = bisect.bisect_right(times, 7.8) - 1
        if not preview and t > 3.66:
            i = bisect.bisect_right(times, 3.67) - 1
        im = zoom(i, x, y, w).copy()
        z = 1920 / w

        def bounds(a, b, c, e, pad=12):
            return (
                round(z * (a - x)) - pad,
                round(z * (b - y)) - pad,
                round(z * (c - x)) + pad,
                round(z * (e - y)) + pad,
            )

        if preview:
            a = ease(t, 1.65, 1.92) - ease(t, 3.25, 3.61)
            mark(im, bounds(676 if zh else 713, 106, 1121, 159), a)
            a = ease(t, 3.87, 4.20) - ease(t, 7.12, 7.54)
            mark(im, bounds(676 if zh else 713, 169, 750 if zh else 840, 200), a)
            volume(im, t)
        else:
            a = ease(t, 1.02, 1.34) - ease(t, 4, 4.4)
            mark(im, bounds(280 if zh else 282, 254, 420 if zh else 470, 284), a)
            mark(
                im,
                bounds(331 if zh else 356, 109, 581 if zh else 606, 218),
                ease(t, 4.45, 4.88) - ease(t, 5.91, 6.14),
            )
        return im

    frames = 780 if preview else 600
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
            "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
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
            f"{name}.mp4",
        ],
        stdin=sp.PIPE,
    )
    try:
        for n in range(780 if preview else 372):
            p.stdin.write(camera(n / 60).tobytes())
        if not preview:
            for frame in game():
                p.stdin.write(frame.tobytes())
    finally:
        p.stdin.close()
    assert p.wait() == 0
    sp.run(
        [
            ff,
            "-y",
            "-loglevel",
            "error",
            "-threads",
            "3",
            "-i",
            f"{name}.mp4",
            "-vf",
            "fps=2,scale=400:225,tile=4x7",
            "-frames:v",
            "1",
            "-q:v",
            "2",
            f"{name}-check.jpg",
        ],
        check=True,
    )
    print(name, frames, flush=True)


if __name__ == "__main__":
    for part in ["preview", "auto"]:
        for lang in ["zh", "en"]:
            if not sys.argv[1:] or lang + "-" + part in sys.argv[1:]:
                build(lang, part)
