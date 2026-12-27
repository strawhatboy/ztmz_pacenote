"""Follow the real OBS menus and the WPF Replay pages, keeping the window in context.

The portable OBS captures are local to work/native. Only the redacted connection
dialog is used. The actual WPF controls under window/ use a sample replay.
"""

import json
import subprocess as sp
import sys
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from footage import base, ff, probe
from wpf.walkthrough import DISPLAY, ORIGIN, SIZE, make_pointer, track
from support import overlay_file, video_options
from timeline import amber, bg, layer, sea, width

FPS = 60
DURATION = 60


def titles(lang):
    overlays = []
    for n, (a, b, cn, en) in enumerate(
        [
            (0, 5.78, "源   /   游戏采集", "Sources   /   Game Capture"),
            (5.78, 11.56, "采集特定窗口", "Capture specific window"),
            (11.56, 16.9, "工具   /   WebSocket 服务器设置", "Tools   /   WebSocket Server Settings"),
            (16.9, 21.9, "开启服务器并保留身份认证", "Enable the server and keep authentication on"),
            (21.9, 27.52, "复制服务器密码", "Copy the server password"),
            (27.52, 31.85, "回放   /   回放设置", "Replay   /   Settings"),
            (31.85, 36.7, "保存回放和游戏画面", "Save replays and video"),
            (36.7, 42.55, "核对端口，粘贴密码", "Check the port and paste the password"),
            (42.55, 47, "测试连接", "Test connection"),
            (47, 51.8, "让 ZTMZ 自动录制", "Let ZTMZ start recording"),
            (51.8, 60, "回放   /   播放赛段", "Replay   /   Play the stage"),
        ],
        1,
    ):
        s = cn if lang == "zh" else en
        items, rect, txt, _ = layer(a, b)
        w = width(s, 45) + 62
        rect(60, 49, w + 76, 75, "1B3040", "00")
        rect(60, 49, 76, 75, amber, "00", 1)
        txt(98, 85, f"{n:02}", 45, bg)
        txt(136 + w / 2, 85, s, 45)
        overlays.extend(items)
    for a, b, cn, en in [
        (0, 3.9, "先启动游戏和 OBS", "Open the game and OBS first"),
        (6.2, 11.53, "示例未启动游戏，预览为空", "Game closed in this example"),
        (18.35, 21.9, "默认端口   /   4455", "Default port   /   4455"),
        (21.98, 24.3, "先停止录屏和直播", "Stop recording and streaming first"),
        (24.4, 27.45, "连接信息已遮挡", "Connection details hidden"),
        (37.2, 41.98, "同一台电脑   /   ws://localhost:4455", "Same PC   /   ws://localhost:4455"),
        (44.73, 46.95, "已连接   /   示例", "Connected   /   Example"),
        (47.4, 51.75, "保持空闲，等待新赛段起跑", "Leave OBS idle until the next stage"),
        (52, 56.35, "有效完赛后", "After a valid finish"),
        (56.38, 59.94, "保留原文件名和保存位置", "Keep the original filename and location"),
    ]:
        s = cn if lang == "zh" else en
        items, rect, txt, _ = layer(a, b)
        w = width(s, 43) + 78
        x = 1860 - w
        rect(x, 49, w, 75, "1B3040", "00")
        rect(x, 49, 7, 75, sea, "00", 1)
        txt(x + w / 2 + 5, 85, s, 43)
        overlays.extend(items)
    return overlay_file(HERE / "work" / (lang + "-native.ass"), overlays)


def native(lang, key):
    path = HERE / "work" / "native" / ("zh-CN" if lang == "zh" else "en-US")

    def read(name):
        with Image.open(path / name) as f:
            return f.convert("RGB")

    # Layer each actual dialog at the position reported by the desktop compositor.
    # Use the same underlying main window to avoid ghost windows during fades.
    main = read("main0.png")
    if lang == "en":
        # The cursor appeared over the audio mixer in the English establishing shot.
        idle = read("tools0.png")
        main.paste(idle.crop((808, 760, 940, 849)), (808, 760))
    if key == "main":
        return main
    name = "server" if key == "copy" else key
    layers = json.loads((path / f"{name}.json").read_text())
    for i, win in enumerate(layers[1:], 1):
        if i == len(layers) - 2 and len(layers) >= 3:
            continue  # the popup's shadow has a separate window
        part = read(f"{name}{i}.png")
        x = win["originX"] - layers[0]["originX"]
        y = win["originY"] - layers[0]["originY"]
        main.paste(part, (x, y))
    if key == "copy":
        dialog = read("copy.jpg")
        assert dialog.size == (453, 464)
        assert max(dialog.getpixel((228, y))[0] for y in (60, 144, 315)) < 30
        main.paste(dialog, (414, 264))
    return main


def path_for(lang):
    zh = lang == "zh"
    metrics = json.loads((HERE / "window" / f"{lang}-layout.json").read_text())
    # Every shot starts with its actual window. Smooth moves focus the control.
    obs = (1282, 992)
    wpf = (1400, 900)
    actions = []

    def shot(t, name, wh, steps):
        actions.append((t, name, wh, steps))

    ow = (774 / 992, 641, 496)
    rw = (0.86, 700, 450)
    tools = 446 if zh else 356
    gc = 546 if zh else 450
    anchor = 406 if zh else 434
    # time, zoom, centre x, centre y
    shot(
        0, "main", obs, [(0, *ow), (0.58, *ow), (1.62, 1.75, 385, 786), (2.26, 1.75, 385, 786), (2.78, *ow)]
    )
    shot(2.78, "sources", obs, [(2.78, *ow), (3.6, 1.62, 620, gc), (4.12, 1.62, 620, gc)])
    shot(
        4.12,
        "add",
        obs,
        [(4.12, 1.62, 620, gc), (4.96, 1.65, 640, 351), (5.44, 1.65, 640, 351), (5.86, 1.08, 641, 496)],
    )
    shot(5.86, "property", obs, [(5.86, 1.08, 641, 496), (6.82, 2.13, 630, 528)])
    shot(6.82, "mode", obs, [(6.82, 2.13, 630, 528), (7.98, 2.13, 630, 528)])
    shot(
        7.98,
        "property",
        obs,
        [
            (7.98, 2.13, 630, 528),
            (8.66, 2.52, 615, 530),
            (9.74, 2.52, 615, 530),
            (10.42, 1.24, 641, 493),
            (11.25, 1.24, 641, 493),
            (11.63, *ow),
        ],
    )
    shot(11.63, "main", obs, [(11.63, *ow), (12, *ow), (13.1, 2.15, 450, 165)])
    shot(
        13.10,
        "tools",
        obs,
        [
            (13.10, 2.15, 450, 165),
            (14.13, 3.08, tools + 60, 153),
            (15.7, 3.08, tools + 60, 153),
            (16.24, 1.10, 641, 496),
        ],
    )
    shot(
        16.24,
        "server",
        obs,
        [
            (16.24, 1.1, 641, 496),
            (16.81, 1.1, 641, 496),
            (17.51, 2.05, 618, 365),
            (18.25, 2.05, 618, 365),
            (19.11, 2.14, 654, 475),
            (19.66, 2.14, 654, 475),
            (20.41, 1.63, 684, 639),
            (21.50, 1.63, 684, 639),
            (22.39, 2.1, 670, 479),
            (23.97, 2.1, 670, 479),
            (24.4, 1.23, 641, 496),
        ],
    )
    shot(
        24.4,
        "copy",
        obs,
        [(24.4, 1.23, 641, 496), (25.18, 2.63, 663, 393), (26.79, 2.63, 663, 393), (27.52, *ow)],
    )
    shot(
        27.52,
        "list",
        wpf,
        [
            (27.52, *rw),
            (28, *rw),
            (28.65, 2.02, 360, 506),
            (29.16, 2.02, 360, 506),
            (29.82, *rw),
            (30.57, 2.37, 1080, 206),
            (31.31, 2.37, 1080, 206),
            (31.9, *rw),
        ],
    )
    shot(31.9, "off", wpf, [(31.9, *rw), (32.15, *rw), (32.98, 1.4, 740, 310), (33.4, 1.4, 740, 310)])
    shot(
        33.4,
        "replay",
        wpf,
        [(33.4, 1.4, 740, 310), (33.97, 1.4, 740, 310), (34.64, 1.4, 740, 446), (35.38, 1.4, 740, 446)],
    )
    shot(
        35.38,
        "obs",
        wpf,
        [
            (35.38, 1.4, 740, 446),
            (36.28, *rw),
            (36.72, *rw),
            (37.79, 2.25, 1022, 618),
            (39.36, 2.25, 1022, 618),
            (40.1, 2.32, 1040, 685),
            (40.56, 2.32, 1040, 685),
        ],
    )
    shot(
        40.56,
        "password",
        wpf,
        [
            (40.56, 2.32, 1040, 685),
            (41.49, 2.32, 1040, 685),
            (42.19, 1.25, 710, 578),
            (43.1, 2.38, 1040, 486),
            (43.87, 2.38, 1040, 486),
            (44.5, 1.31, 722, 489),
        ],
    )
    shot(
        44.5,
        "on",
        wpf,
        [(44.5, 1.31, 722, 489), (45.34, 2.51, 393, 484), (46.17, 2.51, 393, 484), (47, *rw)],
    )
    shot(
        47,
        "main",
        obs,
        [(47, *ow), (47.78, *ow), (48.94, 1.82, 887, 807), (50.45, 1.82, 887, 807), (51.73, *ow)],
    )
    shot(
        51.8,
        "list",
        wpf,
        [
            (51.8, *rw),
            (52.74, *rw),
            (54.19, 2.61, 1087, 222),
            (56.42, 2.61, 1087, 222),
            (58.15, 1.35, 718, 254),
            (59.42, *rw),
            (60, *rw),
        ],
    )
    focus = []

    def point(a, b, bounds, confirm=False):
        focus.append((a, b, bounds, confirm))

    point(0.86, 2.77, (6, 929, 24, 24))
    point(3.14, 4.09, (135, gc - 14, 192 if zh else 234, 29))
    point(4.95, 5.54, (663, 264, 227, 41))
    point(6.12, 6.8, (anchor, 495, 959 - anchor, 32))
    point(6.96, 7.97, (anchor + 5, 561, 951 - anchor, 30))
    point(8.15, 10.03, (anchor, 537, 959 - anchor, 32))
    point(10.61, 11.23, (852, 748, 64, 31))
    point(12.17, 13.06, (tools - 20, 35, 44, 18))
    point(13.48, 15.91, (tools - 16, 235, 146 if zh else 179, 24))
    point(16.96, 18.36, (478, 270, 180, 23))
    point(18.49, 19.85, (478, 447, 174, 23), True)
    point(20.38, 21.66, (904, 785, 64, 30))
    point(22.51, 24.33, (484, 519, 469, 30))
    point(24.95, 27.15, (790, 392, 66, 32))
    point(28.03, 29.32, metrics["list"]["menu"])
    point(30.05, 31.49, metrics["list"]["settings"])
    point(32.43, 33.91, metrics["off"]["save"])
    point(34.15, 35.36, metrics["replay"]["video"])
    point(35.48, 36.38, metrics["obs"]["video"], True)
    point(37.32, 39.58, metrics["obs"]["url"])
    point(39.76, 40.54, metrics["obs"]["password"])
    point(40.57, 41.72, metrics["password"]["password"], True)
    point(42.7, 44.13, metrics["password"]["test"])
    a, b, _, _ = metrics["on"]["status"]
    point(44.68, 46.6, (a - 4, b - 4, 54 if zh else 88, 27), True)
    point(48.49, 50.78, (1003, 963, 93, 22), True)
    point(53.32, 56.71, metrics["list"]["play"])
    return actions, focus


def renderer(lang):
    shots, focus = path_for(lang)
    pointer = make_pointer()

    @lru_cache(maxsize=5)
    def source(name, w):
        if w == 1282:
            return native(lang, name)
        with Image.open(HERE / "window" / f"{lang}-{name}.png") as img:
            return img.convert("RGB")

    @lru_cache(maxsize=1)
    def camera(name, w, h, z, x, y):
        img = source(name, w)
        scale = img.width / w
        left, top = max(0, round(x)), max(0, round(y))
        right, bottom = min(DISPLAY[0], round(x + w * z)), min(DISPLAY[1], round(y + h * z))
        window = img.resize(
            (right - left, bottom - top),
            Image.Resampling.BICUBIC,
            box=(
                max(0, (left - x) * scale / z),
                max(0, (top - y) * scale / z),
                min(img.width, (right - x) * scale / z),
                min(img.height, (bottom - y) * scale / z),
            ),
        )
        frame = Image.new("RGB", SIZE, "#" + bg)
        frame.paste(window, (left + ORIGIN[0], top + ORIGIN[1]))
        return frame

    def fit(v, extent, size, z):
        diff = extent - size * z
        return diff / 2 if diff >= 0 else max(diff, min(0, extent / 2 - z * v))

    def paint(t, check=False):
        _, name, (w, h), path = next(v for v in reversed(shots) if t >= v[0])
        z, x, y = track(
            [(at, (v, fit(a, DISPLAY[0], w, v), fit(b, DISPLAY[1], h, v))) for at, v, a, b in path], t
        )
        if not check:
            frame = camera(name, w, h, z, x, y).copy()
            draw = ImageDraw.Draw(frame, "RGBA")
        for start, end, (u, v, bw, bh), confirm in focus:
            if not start <= t < end:
                continue
            left = round(ORIGIN[0] + x + u * z)
            top = round(ORIGIN[1] + y + v * z)
            right, bottom = round(left + bw * z), round(top + bh * z)
            assert 58 <= left < right <= 1865 and 141 <= top < bottom <= 921, (
                t,
                name,
                left,
                top,
                right,
                bottom,
            )
            if check:
                continue
            fade = min((t - start) / 0.1, (end - t) / 0.1, 1)
            for padding, col, alpha, lw in [(10, bg, 168, 9), (9, sea if confirm else amber, 255, 6)]:
                draw.rounded_rectangle(
                    (left - padding, top - padding, right + padding, bottom + padding),
                    radius=13,
                    outline=f"#{col}{round(alpha * fade):02x}",
                    width=lw,
                )
            # OBS records the system pointer with its popup windows. Add a pointer
            # only to the offscreen WPF frames, for a single unambiguous target.
            if w == 1400 and (not confirm or name == "password"):
                f = min(1, (t - start) / 0.38)
                ease = (1 - f) ** 2
                px = round(left + (right - left) * 0.66 - 80 * ease)
                py = round(top + (bottom - top) * 0.73 + 49 * ease)
                if end - 0.3 < t < end:
                    r = round(21 + (t - end + 0.3) * 59)
                    draw.ellipse((px - r, py - r, px + r, py + r), outline="#FFCA41B0", width=4)
                frame.paste(pointer, (px - 4, py - 4), pointer)
        if not check:
            return frame

    return paint


def render(lang):
    steps = titles(lang)
    make = renderer(lang)
    for i in range(FPS * DURATION):
        make(i / FPS, True)
    temp = HERE / "work" / f"{lang}-obs.pending.mp4"
    cmd = [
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
        "-r",
        FPS,
        "-i",
        "-",
        "-filter_threads",
        2,
        "-vf",
        f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={steps}",
        "-frames:v",
        FPS * DURATION,
        *video_options,
        temp,
    ]
    with sp.Popen(list(map(str, cmd)), stdin=sp.PIPE) as encoder:
        for i in range(FPS * DURATION):
            encoder.stdin.write(make(i / FPS).tobytes())
        encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError(f"Failed to encode {lang}")
    result = probe(temp)
    assert int(result["nb_frames"]) == 3600 and result["avg_frame_rate"] == "60/1"
    temp.replace(base / f"guide-{lang}-obs.mp4")
    print(lang, "60s OK", flush=True)


if __name__ == "__main__":
    with ProcessPoolExecutor(max_workers=2) as pool:
        list(pool.map(render, sys.argv[1:] or ["zh", "en"]))
