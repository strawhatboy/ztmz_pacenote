"""Build episode 5 using the Home walkthrough, in-app permission recovery and the second New England drive."""

import json
from pathlib import Path
import shutil
import sys

folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent))
from footage import SR, START, base, here, np, pull, put, run, save
from PIL import Image
from wpf import walkthrough
from timeline import amber, bg, cues, layer, sea, white, width
from support import assemble, exports, narration, overlay_file, video_options

LANGS = ("zh", "en")
TITLE = "ZTMZ-Stage-Calls-"
GUI_END, DRIVE, END = 19.2, 27.5, 39
SKIP = 0.85
CLIPS = [("home", 1152), ("access", 498), ("road", 690)]
assert sum(count for _, count in CLIPS) == END * 60


def write_ass(lang, part, lines):
    return overlay_file(folder / f"{lang}-{part}.ass", lines)


def access(lang):
    """Show the actual access warning and built-in restart dialog for an elevated game."""
    folder_ui = folder / "access"
    layout = json.loads((folder_ui / f"{lang}-layout.json").read_text())
    help_button, restart = layout["help"], layout["restart"]
    assert len(help_button) == len(restart) == 4
    zh = lang == "zh"
    lines = []
    for start, end, label, note in [
        (
            0,
            3.42,
            "权限提示" if zh else "Permissions",
            "游戏和 Steam 保持运行" if zh else "Leave the game and Steam open",
        ),
        (
            3.42,
            8.30,
            "只重启 ZTMZ" if zh else "Restart ZTMZ only",
            "仅本次启动生效" if zh else "This session only",
        ),
    ]:
        title, rect, txt, _ = layer(start, end)
        w, right = width(label, 43) + 60, width(note, 43) + 78
        rect(60, 49, 76, 73, amber, "00")
        rect(136, 49, w, 73, "1B3040", "00")
        txt(98, 84, "04", 45, bg)
        txt(136 + w // 2, 84, label, 43)
        rect(1860 - right, 49, right, 73, "1B3040", "00")
        rect(1860 - right, 49, 7, 73, sea, "00", 1)
        txt(1865 - right // 2, 84, note, 43)
        lines += title

    def point(box):
        x, y, w, h = box
        return x + 0.87 * w, y + 0.80 * h

    wide = walkthrough.WIDE
    banner = (1.37, 742, 220)
    help_zoom = (2.55, 1150, 184)
    dialog = (2.57, 700, 450)
    views = [
        (0, wide),
        (0.35, wide),
        (1.02, banner),
        (1.47, banner),
        (2.18, help_zoom),
        (2.86, help_zoom),
        (3.42, wide),
        (3.63, wide),
        (4.38, dialog),
        (8.30, dialog),
    ]
    cameras = [(t, walkthrough.camera(*p)) for t, p in views]
    events = [(0, "home"), (3.42, "dialog")]
    highlights = [(0.43, 1.47, layout["warning"]), (1.67, 3.15, help_button), (4.25, 8.16, restart)]
    mouse = [
        (0, (628, 258)),
        (1.02, (615, 186)),
        (1.37, (615, 186)),
        (2.31, point(help_button)),
        (3.03, point(help_button)),
        (3.58, (839, 473)),
        (4.87, point(restart)),
        (8.30, point(restart)),
    ]
    with (
        Image.open(folder_ui / f"{lang}-home.png") as home,
        Image.open(folder_ui / f"{lang}-dialog.png") as modal,
    ):
        shots = {"home": home.convert("RGB"), "dialog": modal.convert("RGB")}
    frame = walkthrough.renderer(shots.__getitem__, cameras, events, highlights, mouse, [2.71, 5.85])
    walkthrough.encode(
        base / f"stage-{lang}-access.mp4", frame, CLIPS[1][1], write_ass(lang, "access", lines)
    )


def road(lang):
    zh = lang == "zh"
    lines = []
    for start, stop, heading, note, color in [
        (0.15, 3.48, "新英格兰" if zh else "New England", "Fury Lake Depart", amber),
        (5.63, 9.10, "赛段路书" if zh else "Stage call", "wha1ing", sea),
    ]:
        a, r, txt, _ = layer(start, stop)
        left = width(heading, 41) + 62
        right = width(note, 41) + 62
        r(60, 54, left, 73, color, "00")
        r(60 + left, 54, right, 73, bg, "0C")
        txt(60 + left // 2, 90, heading, 41, bg)
        txt(60 + left + right // 2, 90, note, 41)
        lines += a
    label = write_ass(lang, "road", lines)
    run(
        "-ss",
        SKIP,
        "-threads",
        4,
        "-i",
        base / "stage.mp4",
        "-frames:v",
        690,
        "-vf",
        f"setsar=1,ass={label},fade=out:st=11.08:d=0.42",
        *video_options,
        base / f"stage-{lang}-road.mp4",
    )


def cover(lang):
    """Make the poster from a frame of the actual Fiesta approach."""
    zh = lang == "zh"
    lines, r, txt, _ = layer(0, 2)
    r(93, 213, 11, 543, amber, "00")
    txt(160, 257, "ZTMZ    /    WPF", 64, amber, 2, 4)
    txt(153, 442, "试听正常，" if zh else "Preview works,", 119 if zh else 106, white, 2, 4)
    txt(153, 581, "进游戏却没路书？" if zh else "but no calls in game?", 116 if zh else 94, white, 2, 4)
    txt(160, 727, "DiRT Rally 2.0    /    Fury Lake Depart", 48, sea, 2, 4)
    label = write_ass(lang, "cover", lines)
    filters = (
        "[0:v]setpts=PTS-STARTPTS,crop=1420:1080:250:0,format=rgba,"
        "geq=r='r(X,Y)':g='g(X,Y)':b='b(X,Y)':a='255*clip((X-230)/615,0,1)'[view];"
        f"[1:v][view]overlay=500:0:shortest=1,setpts=PTS+0.5/TB,ass={label},format=yuvj420p[out]"
    )
    run(
        "-ss",
        10.62,
        "-threads",
        2,
        "-i",
        base / "stage.mp4",
        "-f",
        "lavfi",
        "-i",
        "color=c=0x0D1821:s=1920x1080:r=60:d=0.2",
        "-filter_complex_threads",
        3,
        "-filter_complex",
        filters,
        "-map",
        "[out]",
        "-frames:v",
        1,
        "-q:v",
        2,
        exports / f"{TITLE}{lang}.jpg",
    )


def empty_track():
    return np.zeros((END * SR, 2), dtype=np.float32)


def sound():
    sample = pull(here / "switch/Serena.wav")
    assert 2.1 < len(sample) / SR < 2.4
    buf = empty_track()
    put(buf, sample, 0.95, 0, 0.005, 0.010)
    save(base / "stage-sample.wav", buf)
    for stem in ("calls", "engine"):
        buf = empty_track()
        x = pull(base / (stem + ".wav"), START + SKIP, END - DRIVE)
        assert len(x) == (END - DRIVE) * SR
        put(buf, x, DRIVE, 0, 0.18, 0.50)
        save(base / f"stage-{stem}.wav", buf)


def final(lang):
    shutil.copyfile(folder / "gui" / f"{lang}-picture.mp4", base / f"stage-{lang}-home.mp4")

    def localize(text):
        return text.replace("尘埃拉力赛二点零", "《尘埃拉力赛 2.0》").replace(
            "Dirt Rally two point zero", "DiRT Rally 2.0"
        )

    captions = narration("stage", lang, END, localize)
    for a, b, s in cues(lang):
        if a == 39.2:
            captions.append((0.90, 3.34, s.replace("’", "'"), True))
        elif 72.9 < a < 80:
            shift = DRIVE - START - SKIP
            captions.append((a + shift, b + shift, s, True))
    assert len(captions) == 11
    stems = ("sample", "engine", "calls", f"{lang}-narration")
    assemble("stage", lang, TITLE, END, CLIPS, stems, captions)


if __name__ == "__main__":
    jobs = sys.argv[1:] or ["access", "road", "sound", "cover", "final"]
    exports.mkdir(exist_ok=True)
    if "sound" in jobs:
        sound()
    for locale in LANGS:
        for part in (access, road, cover, final):
            if part.__name__ in jobs:
                part(locale)
