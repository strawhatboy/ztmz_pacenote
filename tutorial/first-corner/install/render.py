"""Render the First Corner installer cuts from public Gitee and local wizard preview captures."""

import math, sys, os, subprocess as sp
from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = Path(__file__).resolve().parent
os.chdir(HERE)
ff = str(HERE.parent.parent / "ffmpeg-verify/ffmpeg/bin/ffmpeg.exe")

base = (1920, 1080)
gold = "#ffca41"
dark = "#0d1821"
font = lambda n: ImageFont.truetype("C:/Windows/Fonts/segoeuib.ttf", n)


def ease(t, a, b):
    q = min(max((t - a) / (b - a), 0.0), 1.0)
    return q * q * q * (10 - 15 * q + 6 * q * q)


def track(t, keys):
    for (a, x, y), (b, u, v) in zip(keys, keys[1:]):
        if t <= b:
            q = ease(t, a, b)
            return (x + (u - x) * q, y + (v - y) * q)
    return keys[-1][1:]


def rounded(im, pad, coords):
    x, y, u, v = coords
    d = ImageDraw.Draw(im, "RGBA")
    for i, col, w in [(2, (107, 70, 1, 125), 5), (0, (255, 191, 29, 255), 5)]:
        d.rounded_rectangle(
            (x - pad - i, y - pad - i, u + pad + i, v + pad + i), radius=11 + i, outline=col, width=w
        )


def pointer(im, x, y, t, hits):
    x, y = round(x), round(y)
    z = 3
    a = 176 * z // 2
    mini = Image.new("RGBA", (2 * a, 2 * a))
    d = ImageDraw.Draw(mini)

    def dot(r, fill, edge, w):
        p = round(z * r)
        d.ellipse([a - p, a - p, a + p, a + p], fill, outline=edge, width=w * z)

    for at in hits:
        age = t - at
        if 0 <= age < 0.38:
            e = age / 0.38
            dot(30 + 51 * (1 - (1 - e) ** 1.6), None, (248, 163, 0, round(225 * (1 - e))), 4)
    age = min(abs(t - at) for at in hits)
    zoom = 1 - 0.17 * max(0, 1 - age / 0.10)
    dot(27 * zoom, (255, 206, 59, 68), (247, 173, 4, 239), 3)
    arrow = [(0, 0), (0, 35), (9, 27), (17, 43), (24, 40), (17, 25), (30, 25)]
    d.polygon(
        [(a + round(xx * zoom * z), a + round(yy * zoom * z)) for xx, yy in arrow],
        fill="#121921",
        outline="#ffffff",
        width=2 * z,
    )
    im.paste((p := mini.resize((176, 176), Image.Resampling.LANCZOS)), (x - 88, y - 88), p)


def face(size):
    return ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", size)


def label(text, *, url=False):
    f = font(38) if url else face(39)
    w = math.ceil(f.getlength(text)) + 78
    tag = Image.new("RGBA", (w, 80), (12, 23, 32, 239))
    d = ImageDraw.Draw(tag)
    d.rectangle((0, 0, 8, 80), fill=gold if url else "#60EAC2")
    d.text((41, 38), text, font=f, fill="white", anchor="lm")
    return tag


def build(lang, preview=False):
    cn = lang == "zh"
    prefix = "main-zh" if cn else "local-en"
    website = [Image.open(prefix + str(k) + ".png").convert("RGB") for k in (0, 1)]
    assert all(page.size == (4560, 2565) for page in website)
    file_y = 731.45 if cn else 683.45
    release_y = 365 if cn else 317
    tags = [
        (0.02, 2.61, label("gitee.com/ztmz/ztmz_pacenote/releases", url=True)),
        (2.62, 4.30, label("认准绿色「最新版」" if cn else "Look for the green Latest badge")),
        (
            4.54,
            6.96,
            label("下载 .exe，版本号仅作示例" if cn else "Download the .exe · Version may differ"),
        ),
    ]
    prefix = "chinesesimplified" if cn else "english"
    wizard = [
        Image.open("../../ch04/" + prefix + str(i) + ".png").convert("RGB").crop((8, 31, 604, 463))
        for i in range(8)
    ]

    # All motion stays in the coordinates of the same release page. Widen the view
    # between the two targets to establish which download belongs to which release.
    views = [
        (0, 0, 0, 1520),
        (1.26, 0, 0, 1520),
        (2.68, 0, release_y - 152, 564),
        (3.95, 0, release_y - 152, 564),
        (4.84, 0, release_y - 84, 1017),
        (5.88, 130, file_y - 193, 548),
        (7, 130, file_y - 193, 548),
    ]
    mouse = [
        (0.15, 683, release_y + 112),
        (1.16, 478, release_y + 24),
        (2.75, 113, release_y + 5),
        (4.08, 113, release_y + 5),
        (4.87, 295, file_y - 102),
        (5.85, 455, file_y + 3),
        (7, 455, file_y + 3),
    ]

    @lru_cache(maxsize=2)
    def web_view(n, x, y, width):
        view = (x * 3, y * 3, (x + width) * 3, (y + width * 9 / 16) * 3)
        return website[n].resize(base, Image.Resampling.BICUBIC, box=view)

    def web(t):
        for (a, *start), (b, *end) in zip(views, views[1:]):
            if t <= b:
                q = ease(t, a, b)
                x, y, width = (u + q * (v - u) for u, v in zip(start, end))
                break
        im = web_view(int(t >= 5.68), x, y, width).copy()

        def pt(xx, yy):
            return round((xx - x) * 1920 / width), round((yy - y) * 1920 / width)

        if 1.71 <= t < 4.51:
            rounded(im, 6, (*pt(127, release_y - 14), *pt(189, release_y + 14)))
        if t >= 4.81:
            rounded(im, 2, (*pt(230, file_y - 14), *pt(598, file_y + 14)))
        for a, b, tag in tags:
            if a <= t < b:
                op = ease(t, a, a + 0.16) - ease(t, b - 0.15, b)
                im.paste(tag, (1860 - tag.width, 53), tag.getchannel("A").point(lambda p: round(p * op)))
        if t >= 0.15:
            pointer(im, *pt(*track(t, mouse)), t, [3.71, 6.32])
        return im

    page = web(6.96)
    background = Image.blend(page.filter(ImageFilter.GaussianBlur(24)), Image.new("RGB", base, dark), 0.81)
    # Carry the release page behind the actual installer icon. Keep the double-click
    # instruction in the narration and subtitle without inventing a browser control.
    icon = Image.open("installer.png").convert("RGBA")
    filename = "刚下载的安装包 (.exe)" if cn else "Downloaded installer (.exe)"
    f = face(52)

    def file(t):
        reveal = ease(t, 6.96, 7.37)
        im = Image.blend(page, background, reveal)
        size = round(95 + reveal * 28)
        badge = icon.resize((size, size), Image.Resampling.LANCZOS)
        x0, y0 = (1920 - size) // 2, 441 - size // 2 + round((1 - reveal) * 30)
        im.paste(badge, (x0, y0), badge.getchannel("A").point(lambda p: round(p * reveal)))
        draw = ImageDraw.Draw(im, "RGBA")
        draw.text((960, 573), filename, font=f, fill=(255, 255, 255, round(255 * reveal)), anchor="mm")
        if t >= 7.35:
            a, b = track(t, [(7.35, 1138, 657), (8.05, 992, 475), (9, 992, 475)])
            pointer(im, a, b, t, [8.37, 8.59])
        return im

    hits = [10.93, 12.63, 15.03, 16.31, 17.27, 18.28, 20.11, 24.58]
    cy = 198 if cn else 216
    cursor = [
        (9, 399, 260),
        (9.34, 391, 260),
        (10.68, 54, 380),
        (11.24, 54, 380),
        (12.41, 470, 443),
        (12.88, 470, 443),
        (13.58, 406, 355),
        (13.83, 406, 355),
        (14.81, 470, 443),
        (15.24, 470, 443),
        (15.59, 412, 285),
        (15.70, 412, 285),
        (16.18, 470, 443),
        (16.52, 470, 443),
        (16.83, 451, 390),
        (17.17, 470, 443),
        (17.51, 470, 443),
        (17.79, 453, 396),
        (18.13, 470, 443),
        (18.50, 470, 443),
        (19.03, 413, 367),
        (19.28, 413, 367),
        (19.90, 470, 443),
        (20.41, 470, 443),
        (21.57, 243, cy + 25),
        (22.67, 243, cy + 25),
        (24.15, 470, 443),
        (25, 470, 443),
    ]

    @lru_cache(maxsize=10)
    def fixed(n):
        return scene(n, 1.98)

    def scene(n, z):
        w, h = round(596 * z), round(432 * z)
        frame = background.copy()
        x, y = 960 - w // 2, 933 - h
        if z == 1.98:
            shadow = Image.new("L", base)
            ImageDraw.Draw(shadow).rectangle((x - 4, y + 12, x + w + 4, y + h + 12), 164)
            frame.paste((1, 5, 10), (0, 0, *base), shadow.filter(ImageFilter.GaussianBlur(18)))
        frame.paste(wizard[n].resize((w, h), Image.Resampling.BICUBIC), (x, y))
        return frame

    def setup(t):
        n = sum(t >= b for b in (11.0, 12.80, 15.20, 16.43, 17.4, 18.4, 20.3))
        zoom = ease(t, 9.59, 10.47) - ease(t, 11.25, 12.20)
        z = 1.98 + 0.92 * zoom + 0.61 * (ease(t, 20.67, 21.62) - ease(t, 22.71, 23.63))
        im = fixed(n).copy() if z == 1.98 else scene(n, z)
        x = 960 - round(596 * z) // 2
        y = 933 - round(432 * z)

        def pt(u, v):
            return round(x + (u - 8) * z), round(y + (v - 31) * z)

        nxt = (*pt(432, 428), *pt(511, 455))
        if 10.20 < t < 11.77:
            rounded(im, 5, (*pt(42, 370), *pt(160 if cn else 188, 390)))
        if 21.12 < t < 23.10:
            rounded(im, 7, (*pt(216, cy - 11), *pt(458 if cn else 464, cy + 10)))
        if any(
            a < t < b
            for a, b in [
                (12, 12.80),
                (14.24, 15.2),
                (15.81, 16.43),
                (16.9, 17.4),
                (17.82, 18.4),
                (18.70, 20.30),
                (23.56, 25.0),
            ]
        ):
            rounded(im, 4, nxt)
        pointer(im, *pt(*track(t, cursor)), t, hits)
        return im

    def frame(i):
        t = i / 60
        return web(t) if t < 7 else file(t) if t < 9 else setup(t)

    if preview:
        sheet = Image.new("RGB", (1440, 6 * 270))
        for k, t in enumerate(
            [
                0.6,
                3.75,
                5.32,
                6.60,
                8.58,
                9.38,
                10.88,
                11.53,
                12.57,
                13.56,
                15.71,
                17,
                17.7,
                19,
                20.49,
                21.81,
                23.74,
                24.85,
            ]
        ):
            im = frame(round(t * 60))
            sheet.paste(im.resize((480, 270), Image.Resampling.LANCZOS), ((k % 3) * 480, k // 3 * 270))
        sheet.save(lang + "-storyboard.jpg", quality=92)
        return
    p = sp.Popen(
        [
            ff,
            "-hide_banner",
            "-nostdin",
            "-y",
            "-loglevel",
            "error",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-s",
            "1920x1080",
            "-r",
            "60",
            "-i",
            "pipe:0",
            "-an",
            "-vf",
            "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
            "-c:v",
            "libx264",
            "-preset",
            "veryfast",
            "-crf",
            "14",
            "-threads",
            "5",
            "-filter_threads",
            "2",
            "-g",
            "120",
            "-colorspace",
            "bt709",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-movflags",
            "+faststart",
            lang + ".mp4",
        ],
        stdin=sp.PIPE,
    )
    for i in range(1500):
        if i % 300 == 0:
            print(lang, "frame", i, flush=True)
        p.stdin.write(frame(i).tobytes())
    p.stdin.close()
    assert p.wait() == 0


if __name__ == "__main__":
    for lang in ("zh", "en"):
        build(lang, "--preview" in sys.argv)
