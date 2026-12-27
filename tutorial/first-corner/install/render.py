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


def label():
    text = "gitee.com/ztmz/ztmz_pacenote/releases"
    f = font(38)
    w = math.ceil(f.getlength(text)) + 78
    tag = Image.new("RGBA", (w, 84), (12, 23, 32, 238))
    d = ImageDraw.Draw(tag)
    d.rectangle((0, 0, 10, 84), fill=gold)
    d.text((41, 40), text, font=f, fill="white", anchor="lm")
    return tag


def build(lang, preview=False):
    cn = lang == "zh"
    prefix = "main-zh" if cn else "local-en"
    website = [Image.open(prefix + str(k) + ".png").convert("RGB") for k in [0, 1]]
    file_y = 731.45 if cn else 683.45
    tag = label()
    prefix = "chinesesimplified" if cn else "english"
    wizard = [
        Image.open("../../ch04/" + prefix + str(i) + ".png").convert("RGB").crop((8, 31, 604, 463))
        for i in range(8)
    ]
    web_cache = {}

    # Follow Gitee's green badge. Version numbers in the capture are examples.
    release_y = 365 if cn else 317
    green = "#60EAC2"

    def face(size):
        return ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", size)

    panel = Image.new("RGB", (1010, 1080), dark)
    guide = ImageDraw.Draw(panel)
    guide.rectangle((0, 0, 8, 1080), fill=gold)
    guide.text((88, 351), "发行版列表" if cn else "Release list", font=face(48), fill="white", anchor="lm")
    guide.text((84, 476), "选「最新版」" if cn else "Choose Latest", font=face(87), fill=green, anchor="lm")
    guide.line((88, 590, 894, 590), fill="#345465", width=3)
    guide.text(
        (88, 672),
        "版本号仅作示例" if cn else "Your version number may differ.",
        font=face(46),
        fill="#C4D7DE",
        anchor="lm",
    )

    def web(t):
        # Establish the page, zoom to the release list, then cut to that release's assets.
        q = ease(t, 1.13, 2.28)
        selecting = t < 4.65
        n = int(t >= 5.83)
        if selecting:
            width = 1320 * (1 - q) + 468 * q
            x = 0
            y = (106 if cn else 65) * (1 - q) + (release_y - 110) * q
        else:
            width, x, y = 514, 163, file_y - 167
        key = selecting, n, q
        if key in web_cache:
            im = web_cache[key].copy()
        else:
            im = website[n].resize(
                base, Image.Resampling.BICUBIC, box=(x * 3, y * 3, (x + width) * 3, (y + width * 9 / 16) * 3)
            )
            if q in (0, 1):
                web_cache[key] = im.copy()

        def pt(xx, yy):
            return round((xx - x) * 1920 / width), round((yy - y) * 1920 / width)

        if selecting:
            slide = ease(t, 1.78, 2.3)
            if slide:
                im.paste(panel, (1920 - round(panel.width * slide), 0))
            if t >= 2.25:
                rounded(im, 6, (*pt(128, release_y - 14), *pt(188, release_y + 14)))
                a, b = track(
                    t, [(2.25, 144, release_y + 58), (3.5, 86, release_y + 2), (4.65, 86, release_y + 2)]
                )
                pointer(im, *pt(a, b), t, [4.17])
            op = ease(t, 0.05, 0.28) - ease(t, 4.39, 4.64)
            im.paste(tag, (1852 - tag.width, 63), tag.getchannel("A").point(lambda p: round(p * op)))
        else:
            cap = "下载 .exe 安装包" if cn else "Download the .exe"
            rounded(im, 0, (*pt(230, file_y - 14), *pt(598, file_y + 14)))
            cx, cy = track(t, [(4.65, 584, file_y + 48), (5.83, 399, file_y + 4), (7, 399, file_y + 4)])
            pointer(im, *pt(cx, cy), t, [6.32])
            assets = im.crop((*pt(222, file_y - 61), *pt(632, file_y + 78)))
            im = Image.new("RGB", base, dark)
            left = (1920 - assets.width) // 2
            im.paste(assets, (left, 319))
            draw = ImageDraw.Draw(im)
            draw.rectangle((left, 130, left + 10, 253), fill=gold)
            draw.text((left + 45, 187), cap, font=face(70), fill="white", anchor="lm")
            note = "版本号仅作示例" if cn else "Version shown is an example"
            draw.text((1920 - left, 190), note, font=face(46), fill=green, anchor="rm")
        return im

    page = web(6.8)
    background = Image.blend(page.filter(ImageFilter.GaussianBlur(24)), Image.new("RGB", base, dark), 0.81)
    filecard = background.copy()
    filename = "刚下载的安装包 (.exe)" if cn else "Downloaded installer (.exe)"
    f = face(52)
    wid = round(f.getlength(filename)) + 206
    x0 = (1920 - wid) // 2
    draw = ImageDraw.Draw(filecard)
    draw.rounded_rectangle((x0, 448, 1920 - x0, 617), 16, fill="#fff", outline=gold, width=5)
    icon = Image.open("installer.png").convert("RGBA").resize((87, 87), Image.Resampling.LANCZOS)
    filecard.paste(icon, (x0 + 45, 487), icon)
    draw.text((x0 + 156, 529), filename, font=f, fill=dark, anchor="lm")

    def file(t):
        im = filecard.copy()
        if t < 7.23:
            im = Image.blend(page, im, ease(t, 6.96, 7.23))
        a, b = track(t, [(7.12, 1110, 670), (8.05, x0 + 100, 548), (9, x0 + 100, 548)])
        if t >= 7.1:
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
