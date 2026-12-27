"""Render the 54-second WPF voice studio chapter in Chinese and English.

From this directory, run dotnet run --project StudioSample.csproj -- zh and
repeat with en. The opening shot uses ../obs/window/{lang}-list.png from the
previous chapter. Then run python render.py. The guide master adds narration,
the imported audio sample (31.4 s) and subtitles to these silent 60 fps clips.
"""

import json
import sys
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from pathlib import Path

from PIL import Image

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from timeline import amber, bg, hdr, layer, sea, width
from wpf import walkthrough
from wpf.walkthrough import WIDE, camera


def titles(lang):
    lines = []
    for n, (a, b, zh, en) in enumerate(
        [
            (0, 4.7, "新建语音包", "New voice pack"),
            (4.7, 13.5, "填写语音包信息", "Voice pack details"),
            (13.5, 20.7, "查找路书标记", "Find a call"),
            (20.7, 27, "添加音频", "Add audio"),
            (27, 33, "试听", "Preview"),
            (33, 43.8, "查找缺失的语音", "Find missing calls"),
            (43.8, 48.9, "完成编辑", "Finish editing"),
            (48.9, 54, "导出语音包", "Export the pack"),
        ],
        start=1,
    ):
        label = zh if lang == "zh" else en
        items, rect, txt, _ = layer(a, b)
        w = width(label, 45) + 62
        rect(60, 49, w + 76, 75, "1B3040", "00")
        rect(60, 49, 76, 75, amber, "00", 1)
        txt(98, 85, f"{n:02}", 45, bg)
        txt(136 + w / 2, 85, label, 45)
        lines.extend(items)
    for a, b, label in [
        (7.9, 11.15, "Rally   /   普通话   /   1.0.0"),
        (17.47, 20.55, "左三" if lang == "zh" else "3_left"),
        (23.8, 32.55, "3_left.ogg"),
        (46.6, 53.95, "我的创作   /   Rally" if lang == "zh" else "My projects   /   Rally"),
    ]:
        items, rect, txt, _ = layer(a, b)
        w = width(label, 48) + 78
        x = 1860 - w
        rect(x, 49, w, 75, "1B3040", "00")
        rect(x, 49, 8, 75, sea, "00", 1)
        txt(x + w / 2 + 5, 85, label, 48)
        lines.extend(items)
    (HERE / f"{lang}-steps.ass").write_text(hdr + "".join(lines), encoding="utf-8")


def move_camera():
    wide = WIDE
    menu = (2.6, 305, 219)
    new = (2.6, 305, 226)
    dialog = (1.23, 700, 450)
    fields = (2.54, 700, 307)
    version = (2.54, 700, 319)
    search = (2.04, 425, 249)
    overview = (1.27, 700, 309)
    add = (2.84, 1100, 321)
    play = (3.10, 1100, 345)
    missing = (2.53, 341, 226)
    listing = (1.76, 510, 383)
    done = (2.60, 1100, 216)
    projects = (1.27, 700, 356)
    export = (3.1, 1100, 401)
    path = [
        (0, wide),
        (0.38, wide),
        (1.27, menu),
        (1.53, menu),
        (2.16, new),
        (3.24, new),
        (3.94, dialog),
        (4.54, dialog),
        (5.43, fields),
        (8.85, fields),
        (9.74, version),
        (11.17, version),
        (12.16, dialog),
        (12.99, dialog),
        (13.49, wide),
        (14.44, wide),
        (15.57, search),
        (19.41, search),
        (20.40, overview),
        (20.62, overview),
        (21.69, add),
        (24.5, add),
        (25.37, play),
        (32.06, play),
        (33.02, overview),
        (33.17, overview),
        (34.08, missing),
        (37.06, missing),
        (38.61, listing),
        (42.16, listing),
        (43.09, overview),
        (43.35, overview),
        (44.41, done),
        (45.26, done),
        (45.96, wide),
        (46.34, wide),
        (47.16, projects),
        (48.6, projects),
        (49.61, export),
        (52.06, export),
        (53.32, wide),
        (54, wide),
    ]
    return [(time, camera(*view)) for time, view in path]


def plan(lang):
    """Use the real control positions recorded by StudioSample, in WPF units."""
    zh = lang == "zh"
    events = [(0, "list"), (1.54, "voices"), (3.87, "blank")]
    events.extend((5.81 + i * 0.20, f"name-{i + 1}" if i < 4 else "name") for i in range(5))
    events.extend([(7.81, "form"), (13.26, "editor")])
    letters = 2 if zh else 6
    events.extend(
        (16.43 + i / (letters - 1), f"search-{i + 1}" if i < letters - 1 else "search")
        for i in range(letters)
    )
    events.extend([(23.75, "added"), (34.77, "cleared"), (36.26, "missing"), (45.82, "done")])

    bounds = json.loads((HERE / f"{lang}-layout.json").read_text())
    controls = {
        key: value for page in ("voices", "form", "added", "done") for key, value in bounds[page].items()
    }
    # Highlight the label end of long, full-width rows.
    controls["new"][2] = 148 if zh else 183
    controls["take"][2] = 111
    controls["list"][3] = 275
    controls["card"][1] -= 41
    controls["card"][3] += 41
    highlights = []
    clicks = []
    mouse = [(0, (249, 347))]

    def point(key, start, arrival, leave, click=None, x=0.78, y=0.76, focus=None):
        left, top, w, h = controls[key]
        mouse.extend([(start, mouse[-1][1]), (arrival, (left + w * x, top + h * y))])
        highlights.append((focus if focus is not None else start, leave, controls[key]))
        if click is not None:
            clicks.append(click)

    point("menu", 0.45, 1.24, 1.54, 1.42, 0.75, 0.68)
    point("new", 1.88, 2.72, 3.45, 3.17, 0.29, 0.70)
    point("name", 4.77, 5.46, 6.83, 5.61, 0.30)
    point("language", 6.85, 7.40, 9.13, 7.68, 0.93, 0.65)
    point("version", 9.39, 10.06, 11.25)
    # Wait for the pan to reveal the entire button before highlighting it.
    point("create", 11.48, 12.34, 13.12, 12.82, 0.68, focus=12.04)
    point("query", 14.35, 15.58, 17.75, 16.15, 0.57)
    point("row", 17.88, 18.59, 19.63, 18.92, 0.18, 0.63)
    point("add", 20.45, 21.75, 23.49, 22.41, 0.85, 0.83)
    point("take", 24.02, 24.99, 26.79)
    point("preview", 27.01, 27.84, 32.22, 31.2, 0.86, 0.87)
    point("query", 33.21, 34.11, 34.99, 34.31, 0.44)
    point("missing", 35.03, 35.78, 37.99, 36.16, 0.10, 0.61)
    point("list", 39.09, 40.18, 42.31, None, 0.21, 0.51)
    point("done", 43.2, 44.54, 45.48, 45.18, 0.82, 0.84)
    point("card", 46.42, 47.22, 48.65, None, 0.28, 0.78)
    point("edit", 48.54, 49.73, 50.38)
    point("export", 50.50, 51.13, 54, None, 0.89, 0.85)
    return events, highlights, mouse, clicks


def renderer(lang):
    @lru_cache(maxsize=1)
    def still(key):
        directory = HERE.parent / "obs/window" if key == "list" else HERE
        with Image.open(directory / f"{lang}-{key}.png") as source:
            return source.convert("RGB")

    return walkthrough.renderer(still, move_camera(), *plan(lang))


def render(lang):
    titles(lang)
    dest = HERE.parent / "media" / f"guide-{lang}-studio.mp4"
    walkthrough.encode(dest, renderer(lang), 54 * walkthrough.FPS, f"studio/{lang}-steps.ass")


if __name__ == "__main__":
    with ProcessPoolExecutor(max_workers=2) as workers:
        list(workers.map(render, sys.argv[1:] or ("zh", "en")))
