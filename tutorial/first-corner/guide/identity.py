"""The guide's cold open, poster and in-context chapter transitions.

Render the body clips first. Use only picture from the original drives.
The opening and closing shots are outside the two in-game audio examples.
"""

from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
import os
from pathlib import Path
import subprocess as sp
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from footage import base, ff, np, probe, raw
from guide.pacing import LEADS, CLOSING
from support import exports, video_options

WORK = ROOT / "guide/work"
TAKE = Path(os.environ.get("ZTMZ_OBS_DIR", ROOT.parent / "recordings")) / "2026-12-27 12-39-17.mp4"
W, H = SIZE = (1920, 1080)
YELLOW, WHITE, INK = "#ffca36", "#fffefa", "#081421"
FONTS = Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts"
CN, EN = "NotoSansSC-Black.ttf", "arialbd.ttf"


def ease(a, b, t):
    u = min(1, max(0, (t - a) / (b - a)))
    return u * u * (3 - 2 * u)


def letters(label, face, height, color, *, slant=0, width_limit=W, spacing=0):
    """Typeset at 3x size with proportional spacing. Fit actual cap height."""
    f = ImageFont.truetype(str(FONTS / face), height * 4)
    gap = spacing * 4
    im = Image.new("L", (round(f.getlength(label) + max(0, len(label) * gap) + height * 2), height * 7))
    draw = ImageDraw.Draw(im)
    x = height // 2
    for ch in label:
        draw.text((x, height // 4), ch, font=f, fill=255)
        x += f.getlength(ch) + gap
    im = im.crop(im.getbbox())
    target = min(round(height * im.width / im.height), round(width_limit - slant * height))
    im = im.resize((target * 3, height * 3), Image.Resampling.LANCZOS)
    if slant:
        im = im.transform(
            (im.width + round(im.height * slant), im.height),
            Image.Transform.AFFINE,
            (1, slant, -im.height * slant, 0, 1, 0),
            Image.Resampling.BICUBIC,
        )
    im = im.resize((im.width // 3, height), Image.Resampling.LANCZOS)
    result = Image.new("RGBA", im.size, color)
    result.putalpha(im)
    return result


@lru_cache
def wordmark():
    # Custom slanted lettering. Extend the top edges into short speed strokes.
    mark = Image.new("RGBA", (850 * 3, 166 * 3))
    d = ImageDraw.Draw(mark)

    def poly(x, pts):
        d.polygon([(round((x + a + (160 - b) * 0.26) * 3), round((b + 3) * 3)) for a, b in pts], fill=YELLOW)

    z = [
        (0, 0),
        (179, 0),
        (179, 39),
        (76, 120),
        (179, 120),
        (179, 160),
        (0, 160),
        (0, 120),
        (104, 39),
        (0, 39),
    ]
    poly(0, z)
    poly(189, [(0, 0), (181, 0), (181, 42), (118, 42), (118, 160), (63, 160), (63, 42), (0, 42)])
    poly(
        380,
        [
            (0, 0),
            (67, 0),
            (108, 79),
            (149, 0),
            (216, 0),
            (216, 160),
            (166, 160),
            (166, 69),
            (124, 146),
            (91, 146),
            (50, 69),
            (50, 160),
            (0, 160),
        ],
    )
    poly(607, z)
    return mark.resize((797, 156), Image.Resampling.LANCZOS)


@lru_cache
def hero_type(lang):
    zh = lang == "zh"
    label = letters(
        "路书工具入门" if zh else "Pacenote Tool Guide",
        CN if zh else EN,
        116 if zh else 74,
        WHITE,
        slant=0.15,
        width_limit=789,
        spacing=2 if zh else -2,
    )
    tag = letters("WPF    /    DiRT RALLY 2.0", EN, 29, WHITE, slant=0.16, spacing=1)
    return label, tag


@lru_cache
def grade():
    x, y = np.arange(W)[None, :] / W, np.arange(H)[:, None] / H
    dark = 1 - np.clip((x - 0.17 + 0.105 * (y - 0.5)) / 0.5, 0, 1)
    dark = dark * dark * (3 - 2 * dark)
    alpha = np.minimum(
        0.93, 0.73 * dark + 0.25 * np.maximum(0, ((x - 0.55) ** 2 + (y - 0.48) ** 2) * 2.5 - 0.26)
    )
    return Image.fromarray(np.rint(alpha * 255).astype("uint8"))


def stamp(im, tile, x, y, alpha=1):
    x, y = round(x), round(y)
    if alpha <= 0:
        return
    mask = tile.getchannel("A")
    if alpha < 1:
        mask = mask.point(lambda a: round(a * alpha))
    im.paste(tile, (x, y), mask)


def hero(scene, lang, t):
    im = Image.composite(Image.new("RGB", SIZE, INK), scene, grade())
    label, tag = hero_type(lang)
    a = ease(0, 0.26, t)
    b = ease(0.04, 0.37, t)
    out = ease(1.62, 1.89, t)
    x = 94 + 7 * t
    stamp(im, wordmark(), x + 12 - 60 * (1 - a) + 134 * out, 338, 1 - out)
    stamp(im, label, x - 44 * (1 - b) + 72 * out, 536, 0.70 + 0.30 * b - out)
    # Three rally stripes cut at the wordmark angle.
    y = 254
    stripe = Image.new("RGBA", (90, 32))
    d = ImageDraw.Draw(stripe)
    for i in range(3):
        u = 24 * i
        d.polygon([(u + 9, 0), (u + 25, 0), (u + 16, 32), (u, 32)], fill=YELLOW)
    stamp(im, stripe, x + 76 - 90 * (1 - a), y, 1 - out)
    stamp(im, tag, x + 169 - 72 * (1 - a), y + 2, 1 - out)
    return im


def drive_frame(n):
    # Car stays on the right third as it rotates into the bend.
    return first_frame(TAKE, 81.34 + n / 60, drive_filters(n))


def drive_filters(n="n"):
    return (
        f"crop=1440:810:'80+max(0,120-3.5*{n})+max(0,1.9*({n}-68))':483,"
        "scale=1920:1080:flags=lanczos,eq=contrast=1.12:saturation=1.18:brightness=-0.015,"
        "colorbalance=rs=-0.030:gs=0.006:bs=0.054:rh=0.044:bh=-0.037,unsharp=5:5:.46"
    )


def first_frame(p, at=0, filters="null"):
    buf = sp.check_output(
        [
            ff,
            "-v",
            "error",
            "-nostdin",
            "-threads",
            "4",
            "-ss",
            str(at),
            "-i",
            p,
            "-an",
            "-frames:v",
            "1",
            "-vf",
            filters,
            "-pix_fmt",
            "rgb24",
            "-f",
            "rawvideo",
            "-",
        ]
    )
    assert len(buf) == W * H * 3, p
    return Image.frombytes("RGB", SIZE, buf)


# Short on-screen titles. The longer help questions remain available in the chapter list.
TITLES = {
    4: ("解决重复报读", "Fix double calls"),
    5: ("进游戏没路书？", "No calls in game?"),
    6: ("调整报读时机", "Time your calls"),
    8: ("语音间隔与对讲机特效", "Pauses and radio effect"),
    11: ("创建与切换路书配置", "Pacenote profiles"),
    12: ("用 OBS 录制回放画面", "Record replays with OBS"),
}


def shot(lang, key, at=0):
    name = f"stage-{lang}-access" if key == "access" else f"guide-{lang}-{key}"
    return first_frame(base / (name + ".mp4"), at)


def camera(im, zoom, x=0.5, y=0.5):
    if zoom <= 1:
        return im.copy()
    dx, dy = W * (1 - 1 / zoom), H * (1 - 1 / zoom)
    return im.resize(
        SIZE, Image.Resampling.BILINEAR, box=(dx * x, dy * y, W - dx * (1 - x), H - dy * (1 - y))
    )


def dissolve(left, right, progress):
    if progress <= 0:
        return left.copy()
    if progress >= 1:
        return right
    return Image.blend(left, right, progress)


def driving(file, start, frames):
    # Raw picture only, separate from both of the listening examples.
    filters = (
        "crop=2400:1350:80:44,scale=1920:1080:flags=lanczos,"
        "eq=contrast=1.10:saturation=1.15:brightness=-0.01,"
        "colorbalance=rs=-0.030:gs=0.006:bs=0.054:rh=0.044:bh=-0.037"
    )
    with sp.Popen(
        [
            ff,
            "-v",
            "error",
            "-nostdin",
            "-threads",
            "3",
            "-ss",
            str(start),
            "-i",
            file,
            "-an",
            "-frames:v",
            str(frames),
            "-vf",
            filters,
            "-pix_fmt",
            "rgb24",
            "-f",
            "rawvideo",
            "-",
        ],
        stdout=sp.PIPE,
    ) as reader:
        for _ in range(frames):
            yield Image.frombytes("RGB", SIZE, reader.stdout.read(W * H * 3))
    assert reader.returncode == 0


def open_sequence(lang, incoming, length, title):
    # Host greeting, result, the selected game, timing, the editor and finally the installer.
    hero(drive_frame(51), lang, 0.85).save(exports / f"ZTMZ-WPF-Guide-{lang}.jpg", quality=96, subsampling=0)
    home = shot(lang, "launch")
    timing = shot(lang, "timing", 5.2)
    editor = shot(lang, "profile")
    frames = 384
    for n, scene in enumerate(driving(TAKE, 78.04, frames)):
        t = n / 60
        wide = ease(1.85, 4.30, t)
        im = camera(scene, 1 + 0.49 * (1 - wide), 0.02, 0.84)
        if t <= 3.4:
            im = dissolve(hero(im, lang, t * 0.60), im, ease(2.62, 3.32, t))
        if t > 5.85:
            im = dissolve(im, home, ease(5.85, 6.4, t))
        yield im
    for n in range(frames, round(60 * length)):
        t = n / 60
        if t < 11.86:
            im = camera(home, 1 + 0.50 * ease(6.4, 11.8, t), 0.20, 0.16)
        if 11.28 <= t < 14.05:
            p = ease(11.28, 14.05, t)
            slider = camera(timing, 1.20 + 0.06 * p, 0.025, 0.92)
            im = dissolve(im, slider, ease(11.28, 11.85, t)) if t < 11.86 else slider
        if t >= 13.48:
            result = camera(editor, 1.36 - 0.12 * ease(13.45, 16.18, t), 0.50, 0.50)
            im = dissolve(im, result, ease(13.48, 14.04, t)) if t < 14.05 else result
        if t > 15.10:
            # Draw the moving title on a fresh frame even after the dissolve completes.
            im = dissolve(im, incoming, ease(15.1, 15.95, t)).copy()
            heading(im, lang, 1, title, t - 15.1, length - 15.1)
        yield im


def signoff(lang, outgoing, length):
    # Match the invitation to choose a stage with the actual wait at the start line.
    for n, scene in enumerate(driving(raw, 16.45, round(length * 60))):
        t = n / 60
        view = camera(scene, 1.16 - 0.09 * ease(0, length, t), 0.5, 0.47)
        im = dissolve(outgoing, view, ease(0, 0.70, t))
        opacity = ease(2.70, 3.47, t)
        if opacity:
            im = dissolve(im, Image.composite(Image.new("RGB", SIZE, INK), im, grade()), opacity * 0.83)
            stamp(
                im,
                wordmark().resize((478, 94), Image.Resampling.LANCZOS),
                101 - 46 * (1 - opacity),
                415,
                opacity,
            )
        yield im


# Show the actual subject of the next question, before returning to Home to find it.
# For zoomed clips keep the original step badges outside the camera frame.
DETAILS = {
    5: ("launch", 0, 1.79, 0.18, 0.12),
    6: ("timing", 5.2, 1.22, 0.015, 0.95),
    7: ("mix", 10, 1.23, 0.015, 0.98),
    8: ("effects", 4.8, 1.23, 0.015, 0.98),
    9: ("hud", 8, 1.31, 0.50, 0.56),
    10: ("editor", 52.05, 1.55, 0.59, 0.75),
    12: ("obs", 57, 1.20, 0.89, 0.93),
    13: ("studio", 17.5, 1.20, 0.10, 0.89),
}


def transition(lang, number, title, outgoing, incoming, length):
    detail = DETAILS.get(number)
    if detail:
        key, at, zoom, x, y = detail
        view = shot(lang, key, at)
    for n in range(round(length * 60)):
        t = n / 60
        # Match the last frame of the preceding shot and the exact first frame of the next.
        phase = ease(0, length, t)
        zoom_home = (0.24 if number >= 7 else 0.09) * (1 - phase)
        im = camera(incoming, 1 + zoom_home, 0.70 if number in (2, 3, 5, 6) else 0.5, 0.41)
        if detail:
            begin = 3.52 if number == 12 else length - 1.34
            if t < begin + 0.68:
                close = camera(view, zoom + 0.075 * phase, x, y)
                im = dissolve(close, im, ease(begin, begin + 0.68, t))
        im = dissolve(outgoing, im, ease(0, 0.44 if number == 5 else 0.66, t))
        heading(im, lang, number, title, t, length)
        yield im


@lru_cache
def shade():
    # A feathered gradient under the type keeps the working window visible.
    x, y = np.arange(W)[None, :] / W, np.arange(H)[:, None] / H
    m = np.clip((y - 0.32) / 0.53, 0, 1)
    alpha = m * m * (3 - 2 * m) * (0.95 - 0.19 * x)
    return Image.fromarray(np.rint(255 * alpha).astype("uint8"))


@lru_cache
def chapter_type(lang, number, title):
    zh = lang == "zh"
    digits = letters(f"{number:02}", "impact.ttf", 145, YELLOW, slant=0.24, spacing=1)
    label = letters(
        title,
        CN if zh else EN,
        91 if zh else 78,
        WHITE,
        slant=0.13,
        width_limit=1350,
        spacing=1 if zh else -1,
    )
    slash = Image.new("RGBA", (66 * 3, 130 * 3))
    pen = ImageDraw.Draw(slash)
    for j in (0, 51):
        pen.polygon([(j + 100, 0), (j + 126, 0), (j + 26, 390), (j, 390)], fill=YELLOW)
    slash = slash.resize((66, 130), Image.Resampling.LANCZOS)
    return digits, slash, label


def heading(im, lang, number, title, t, length):
    digits, slash, label = chapter_type(lang, number, title)
    stop = length - 0.04 if number == 1 else min(5.25, length - 0.23)
    if t <= 0 or t >= stop:
        return
    enter = ease(0, 0.36, t) if number == 1 else ease(0.10, 0.74, t)
    out = ease(stop - 0.58, stop, t)
    opacity = enter * (1 - out)
    if not opacity:
        return
    mask = shade() if opacity == 1 else shade().point(lambda p: round(p * opacity))
    im.paste(INK, (0, 0, W, H), mask)
    left = 105 + 5 * t - 68 * (1 - enter) + 78 * out
    stamp(im, digits, left, 712, opacity)
    left += digits.width + 19
    stamp(im, slash, left, 720, opacity)
    stamp(im, label, left + 89 - 48 * (1 - enter) + 40 * out, 786 - label.height / 2, opacity)


def make_shot(job):
    lang, number, chapters = job
    if number > 1:
        key, count = chapters[number - 2][-1][-1]
        outgoing = shot(lang, key, (count - 1.25) / 60)
    if number > len(chapters):
        length = CLOSING
        title = "Sign-off"
        target = base / f"guide-{lang}-outro.mp4"
        shots = signoff(lang, outgoing, length)
    else:
        length = LEADS[number - 1]
        _, zh, en, parts = chapters[number - 1]
        title = TITLES.get(number, (zh, en))[int(lang == "en")]
        incoming = shot(lang, parts[0][0])
        target = base / f"guide-{lang}-ch{number}.mp4"
        shots = (
            open_sequence(lang, incoming, length, title)
            if number == 1
            else transition(lang, number, title, outgoing, incoming, length)
        )
    tmp = WORK / target.name
    with sp.Popen(
        [
            ff,
            "-v",
            "error",
            "-y",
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
            "-filter_threads",
            "2",
            "-vf",
            "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
            *map(str, video_options),
            tmp,
        ],
        stdin=sp.PIPE,
    ) as writer:
        for frame in shots:
            writer.stdin.write(frame.tobytes())
    assert writer.returncode == 0 and int(probe(tmp)["nb_frames"]) == round(length * 60)
    tmp.replace(target)
    print(lang, number, title, flush=True)


def titles(lang, chapters):
    WORK.mkdir(exist_ok=True)
    with ProcessPoolExecutor(max_workers=4) as pool:
        list(pool.map(make_shot, [(lang, n, chapters) for n in range(1, len(chapters) + 2)]))


if __name__ == "__main__":
    from guide.render import CHAPTERS, LANGS

    for language in LANGS:
        titles(language, CHAPTERS)
