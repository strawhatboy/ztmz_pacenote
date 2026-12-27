"""One continuous bilingual tutorial, rendered from clean picture and separate audio tracks."""

import json
import re
import sys
from pathlib import Path

folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent))
from footage import base, here, np, pilot, probe, run
from support import exports, overlay_file, textfile, video_options
from timeline import amber, bg, layer, rgb, sea, ts, white, width

PREFIX = "ZTMZ-WPF-Guide-"
LANGS = ("zh", "en")
TITLE = ("ZTMZ 路书工具入门", "ZTMZ Pacenote Tool Guide")
# Each chapter starts with a two-second section heading.
CHAPTERS = [
    (0, "安装与试听", "Install and test the voice", [("start", 2280)]),
    (40, "下载和切换领航员", "Download and switch co-drivers", [("switch", 1260)]),
    (63, "试听没声音？", "Can’t hear the preview?", [("preview", 1260)]),
    (
        86,
        "启动游戏，解决重复报读",
        "Start DR2 and fix double calls",
        [("launch", 600), ("before", 540), ("menu", 756), ("drive", 1500)],
    ),
    (
        144.6,
        "试听正常，进游戏却没路书？",
        "Preview works, but no calls in game?",
        [("stage", 951), ("access", 498)],
    ),
    (170.75, "路书报得太早或太晚？", "Calls too early or too late?", [("timing", 1200)]),
    (192.75, "播放音量与语速", "Volume and speech rate", [("mix", 1200)]),
    (214.75, "语音间隔与对讲机特效", "Pauses and radio effect", [("effects", 1200)]),
    (236.75, "游戏内仪表盘", "In-game dashboards", [("hud", 1320)]),
    (260.75, "查看与编辑路书", "Edit a pacenote", [("editor", 3960)]),
    (328.75, "创建与切换路书配置", "Create and switch profiles", [("profile", 1800)]),
    (360.75, "用 OBS 录制回放画面", "Replay with OBS video", [("obs", 3600)]),
    (422.75, "创作自己的语音包", "Create a voice pack", [("studio", 3240)]),
]
END = 478.75


def extensions():
    """Chapters with one source and a timed narration manifest per language."""
    for at, _, _, [(key, frames)] in CHAPTERS[6:]:
        assert frames % 60 == 0
        yield at + 2, key, frames // 60


# Co-driver examples use body time, excluding the two-second heading.
CALL_EXAMPLES = {
    "mix": (18, 19.87, "左三，过坡，不要切弯。", "Left three over crest, don't cut."),
    "studio": (31.4, 32.75, "左三。", "Left three."),
}
MENU = 107
# An edit list in seconds. Left and right boundaries are shared by picture, sound and subtitles.
CUTS = [
    ("ZTMZ-First-Corner-", 8, 46, 2),
    ("ZTMZ-Switch-Voices-", 3, 24, 42),
    ("ZTMZ-Preview-Audio-", 0, 21, 65),
    ("ZTMZ-First-Corner-", 46, 56, 88),
    ("pilot/ZTMZ-DR2-", 0, 9, 98),
    ("ZTMZ-First-Corner-", 56, 93.6, MENU),
    ("ZTMZ-Stage-Calls-", 3.35, 27.5, 146.6),
    ("ZTMZ-Call-Timing-", 0, 20, 172.75),
]
work = folder / "work"


def clips(lang):
    result = []
    count = 0
    for index, (at, _, _, parts) in enumerate(CHAPTERS, 1):
        assert count == round(at * 60)
        for part, frames in [(f"ch{index}", 120), *parts]:
            name = f"stage-{lang}-access" if part == "access" else f"guide-{lang}-{part}"
            result.append((name + ".mp4", frames))
            count += frames
    assert count == round(END * 60)
    return result


def secs(stamp):
    h, m, s = stamp.replace(",", ".").split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


def event(a, b, fmt, path, level=1):
    return f"Dialogue: {level},{ts(a, True)},{ts(b, True)},Cue,,0,0,0,,{{{fmt}}}{path}\n"


def header(lang, index, poster=False):
    zh = lang == "zh"
    lines, rect, txt, _ = layer(0, 2)

    # One continuing rally route, with a new checkpoint lit as each chapter begins.
    def path(data, color, z=0):
        fmt = rf"\an7\pos(0,0)\1c&H{rgb(color)}&\p1"
        lines.append(event(0, 2, fmt, data, z))

    def dot(x, y, r, c, z):
        d = round(r * 0.55)
        path(
            f"m {x} {y - r} b {x + d} {y - r} {x + r} {y - d} {x + r} {y} "
            f"{x + r} {y + d} {x + d} {y + r} {x} {y + r} "
            f"{x - d} {y + r} {x - r} {y + d} {x - r} {y} "
            f"{x - r} {y - d} {x - d} {y - r} {x} {y - r}",
            c,
            z,
        )

    # A map grid on the right. Draw the curves as closed ribbons so the line width stays even.
    for x in range(1390, 1921, 60):
        rect(x, 0, 2, 1080, "142631", "00")
    for y in range(30, 1080, 60):
        rect(1390, y, 530, 2, "142631", "00")
    path(
        "m 1513 1080 l 1513 882 b 1513 694 1773 802 1773 634 "
        "b 1773 471 1503 607 1503 436 b 1503 276 1723 386 1723 175 "
        "l 1723 0 1737 0 1737 175 b 1737 400 1517 290 1517 436 "
        "b 1517 593 1787 457 1787 634 b 1787 816 1527 708 1527 882 "
        "l 1527 1080",
        "345465",
        1,
    )
    # Distribute the checkpoints by distance along the center of the route.
    t = np.linspace(0, 1, 101)[:, None]
    points = [[1520, 982]]
    for p, a, b, q in np.array(
        [
            [(1520, 882), (1520, 701), (1780, 809), (1780, 634)],
            [(1780, 634), (1780, 464), (1510, 600), (1510, 436)],
            [(1510, 436), (1510, 283), (1730, 393), (1730, 175)],
        ]
    ):
        points.extend((1 - t) ** 3 * p + 3 * t * (1 - t) ** 2 * a + 3 * t**2 * (1 - t) * b + t**3 * q)
    points.append([1730, 98])
    distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
    markers = np.linspace(0, distance[-1], len(CHAPTERS))
    stops = np.rint([np.interp(markers, distance, v) for v in np.transpose(points)]).astype(int).T
    for n, (x, y) in enumerate(stops, 1):
        color = amber if n == index else sea if n < index else "6A8999"
        if index == n:
            dot(x, y, 51, "584B28", 2)
            dot(x, y, 43, bg, 3)
        dot(x, y, 27 if index == n else 17, color, 4)
        dot(x, y, 10 if index == n else 7, bg, 5)

    name = TITLE[not zh] if poster else CHAPTERS[index - 1][1 if zh else 2]
    label = "WPF   /   DiRT Rally 2.0" if poster else TITLE[not zh] + "    /    WPF"
    txt(132, 207, label, 49, "C4D7DE", 2, 4)
    rect(132, 271, 1140, 3, "314956", "00")
    tag = "ZTMZ" if poster else f"{index:02d}"
    txt(124, 408, tag, 142, amber, 2, 4)
    if poster:
        name = "路书工具入门" if zh else "Pacenote Tool Guide"
    size = 115 if zh else 92
    rows = [name.replace("’", "'")]
    if not zh and not poster and index == 5:
        rows = ["Preview works,", "but no calls in game?"]
    for i, line in enumerate(rows):
        assert width(line, size) < 1200
        txt(122, 625 + (i - 0.5 * (len(rows) - 1)) * 110, line, size, white, 2, 4)
    stride = 1152 // len(CHAPTERS)
    bar = stride - 12
    for n in range(len(CHAPTERS)):
        x = 132 + stride * n
        rect(x, 860, bar, 10, sea if n < index - 1 else "314956", "00")
        if n == index - 1:
            fmt = rf"\an7\pos({x},860)\1c&H{rgb(amber)}&\fscx1\t(0,1850,\fscx100)\p1"
            lines.append(event(0, 2, fmt, f"m 0 0 l {bar} 0 {bar} 10 0 10 0 0", 2))
    key = "poster" if poster else f"ch{index}"
    ass = overlay_file(work / f"{lang}-{key}.ass", lines)
    args = (
        ["-ss", 1.7, "-frames:v", 1, "-q:v", 2, exports / f"{PREFIX}{lang}.jpg"]
        if poster
        else ["-frames:v", 120, *video_options, base / f"guide-{lang}-{key}.mp4"]
    )
    run("-f", "lavfi", "-i", f"color=c=0x{bg}:s=1920x1080:r=60:d=2", "-vf", f"ass={ass}", *args)


def original_guides(lang, start, stop):
    # Keep the original focus boxes at their exact source times. Redraw DR2 step numbers
    # because installation and voice test now live in the opening chapter.
    rows = (here / f"{lang}.ass").read_text(encoding="utf-8-sig").splitlines()
    for row in rows:
        if not row.startswith("Dialogue: "):
            continue
        fields = row.split(",", 9)
        a, b = map(secs, fields[1:3])
        if not start <= a < stop or int(fields[0].split()[-1]) >= 3:
            continue
        fields[1:3] = [ts(t - start, True) for t in (a, min(b, stop))]
        if start >= 46:
            fields[-1] = re.sub(r"\}0([345])$", lambda m: "}0" + str(int(m[1]) - 2), fields[-1])
        yield ",".join(fields) + "\n"


def example(lang, after):
    zh = lang == "zh"
    a, b = (5.5, 11.22) if after else (0.05, 6.45)
    lines, r, txt, _ = layer(a, b)
    phrase = (
        ("只听到 ZTMZ 领航员" if zh else "ZTMZ co-driver only") if after else ("调整前" if zh else "Before")
    )
    color = sea if after else amber
    w = width(phrase, 43) + 75
    x = 1860 - w if after else 60
    r(x, 49, w, 74)
    r(x, 49, 7, 74, color, "00", 1)
    txt(x + w / 2 + 2, 85, phrase, 43)
    return lines


def sources(lang, only=None):
    view = json.loads((base / f"{lang}-clips.json").read_text())
    shots = [
        ("start", view[1:3], 8, 46),
        ("launch", view[3:4], 46, 56),
        ("before", [(pilot / "01.mp4", 400), (pilot / "02.mp4", 140)], 0, 9),
        ("menu", view[4:-1], 56, 68.6),
        ("drive", view[-1:], 68.6, 93.6),
    ]
    for tag, parts, a, b in shots:
        if only and tag != only:
            continue
        lines = list(original_guides(lang, a, b)) if tag != "before" else []
        if tag in ("drive", "before"):
            lines.extend(example(lang, tag == "drive"))
        assert lines
        ass = overlay_file(work / f"{lang}-{tag}.ass", lines)
        args, filters = [], []
        for i, (filename, frames) in enumerate(parts):
            source = base / filename
            assert int(probe(source)["nb_frames"]) == frames
            args += ["-threads", 3, "-i", source]
            filters.append(f"[{i}:v]setpts=PTS-STARTPTS,setsar=1,format=yuv420p[v{i}]")
        size = len(parts)
        combined = "".join(f"[v{i}]" for i in range(size))
        filters.append(combined + f"concat=n={size}:v=1:a=0,settb=1/60,setpts=N,ass={ass}[v]")
        run(
            *args,
            "-filter_complex_threads",
            3,
            "-filter_complex",
            ";".join(filters),
            "-map",
            "[v]",
            "-frames:v",
            round((b - a) * 60),
            *video_options,
            base / f"guide-{lang}-{tag}.mp4",
        )
        print(lang, tag, "ready", flush=True)


def caption_events(lang):
    for prefix, start, stop, at in CUTS:
        text = (exports / f"{prefix}{lang}.srt").read_text(encoding="utf-8-sig")
        for cue in text.strip().split("\n\n"):
            _, span, phrase = cue.split("\n", 2)
            a, b = map(secs, span.split(" --> "))
            if a >= stop or b <= start:
                continue
            assert start <= a < b <= stop, (prefix, cue)
            is_call = (
                (prefix == "ZTMZ-First-Corner-" and (39.1 < a < 46 or a >= 72.9))
                or (prefix == "ZTMZ-Switch-Voices-" and a > 21)
                or (prefix == "ZTMZ-Preview-Audio-" and a > 17.9)
            )
            if prefix.startswith("pilot/") and a < 1:
                phrase = (
                    "游戏和 ZTMZ 同时报路书"
                    if lang == "zh"
                    else "The game and ZTMZ speak at the same time."
                )
            a, b = (round(t + at - start, 3) for t in (a, b))
            yield a, b, phrase, is_call
    for at, key, seconds in extensions():
        cues = json.loads((here / "voice" / key / "manifest.json").read_text(encoding="utf8"))[lang]
        events = []
        for i, cue in enumerate(cues):
            limit = cues[i + 1]["start"] if i + 1 < len(cues) else seconds
            end = min(limit - 0.045, cue["caption_end"])
            events.append((cue["start"], end, cue["text"], False))
        if key in CALL_EXAMPLES:
            a, b, zh, en = CALL_EXAMPLES[key]
            events.append((a, b, zh if lang == "zh" else en, True))
        for a, b, line, is_call in sorted(events):
            yield round(at + a, 3), round(at + b, 3), line, is_call


def captions(lang):
    srt, lines = [], []
    previous = 0
    for a, b, phrase, is_call in caption_events(lang):
        assert previous <= a < b <= END
        previous = b
        srt.append(f"{len(srt) + 1}\n{ts(a)} --> {ts(b)}\n{phrase}")
        x, y = 960, 988
        # Keep the selected menu item and the Apply button visible.
        if MENU + 4 <= a < MENU + 12.6:
            x, y = 1218, 847 if a < MENU + 9.3 else 949
        size = 58 if lang == "zh" else 56
        while width(phrase, size) > min(1690, (1920 - x) * 2 - 124):
            size -= 1
        assert size >= 44, (phrase, size)
        w = width(phrase, size) + 84
        group, r, txt, _ = layer(a, b)
        r(x - w // 2, y - 39, w, 80, bg, "10", 3)
        if is_call:
            r(x - w // 2, y - 39, 6, 80, sea, "00", 4)
        txt(x, y - 1, phrase, size, white, 5)
        lines.extend(group)
    textfile(exports / f"{PREFIX}{lang}.srt", "\n\n".join(srt))
    return overlay_file(work / f"{lang}-sub.ass", lines)


def markers(lang):
    column = 1 if lang == "zh" else 2
    sections = []
    text = []
    for row, next_row in zip(CHAPTERS, CHAPTERS[1:] + [(END,)]):
        title = row[column]
        sections.append(
            f"[CHAPTER]\nTIMEBASE=1/1000\nSTART={round(row[0] * 1000)}\n"
            f"END={round(next_row[0] * 1000)}\ntitle={title}"
        )
        text.append(f"{ts(row[0])[3:].replace(',', '.').rstrip('0').rstrip('.')}  {title}")
    textfile(exports / f"chapters-guide-{lang}.txt", "\n".join(text))
    path = work / f"{lang}.ffmeta"
    textfile(path, ";FFMETADATA1\ntitle=" + TITLE[column - 1] + "\n" + "\n".join(sections))
    return path


def render(lang):
    sub = captions(lang)
    meta = markers(lang)
    playlist = work / f"{lang}.ffconcat"
    records = ["ffconcat version 1.0"]
    for filename, count in clips(lang):
        f = base / filename
        stream = probe(f)
        assert (int(stream["nb_frames"]), stream["avg_frame_rate"], stream["width"], stream["height"]) == (
            count,
            "60/1",
            1920,
            1080,
        ), filename
        records.append(f"file '../../media/{filename}'\nduration {count / 60:.6f}")
    textfile(playlist, "\n".join(records))
    keys = ",".join(str(c[0]) for c in CHAPTERS)
    # Decode every source frame exactly once, then lock picture and sound to one 60 fps clock.
    run(
        "-threads",
        4,
        "-f",
        "concat",
        "-safe",
        0,
        "-i",
        playlist,
        "-i",
        base / f"guide-{lang}-narration.wav",
        "-i",
        base / "guide-engine.wav",
        "-i",
        base / "guide-calls.wav",
        "-f",
        "ffmetadata",
        "-i",
        meta,
        "-filter_complex_threads",
        3,
        "-filter_complex",
        f"[0:v]settb=1/60,setpts=N,setsar=1,ass={sub},fade=out:st={END - 0.3:.3f}:d=0.30[v];"
        "[1:a][2:a][3:a]amix=inputs=3:normalize=0,alimiter=limit=0.84:level=false:latency=true[a]",
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-map_metadata",
        4,
        "-map_chapters",
        4,
        "-force_key_frames",
        keys,
        "-t",
        END,
        *video_options[1:],
        "-c:a",
        "aac",
        "-b:a",
        "256k",
        "-ar",
        48000,
        exports / f"{PREFIX}{lang}.mp4",
    )


if __name__ == "__main__":
    work.mkdir(parents=True, exist_ok=True)
    jobs = sys.argv[1:] or ["headers", "sources", "final"]
    for lang in LANGS:
        if "headers" in jobs:
            header(lang, 1, True)
            for i in range(1, len(CHAPTERS) + 1):
                header(lang, i)
        if "sources" in jobs:
            sources(lang)
        if "captions" in jobs and "final" not in jobs:
            captions(lang)
            markers(lang)
        if "final" in jobs:
            render(lang)
            print(lang, "master ready", flush=True)
