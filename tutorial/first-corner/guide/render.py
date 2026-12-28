"""One continuous bilingual tutorial, rendered from clean picture and separate audio tracks."""

import json
import re
import sys
from pathlib import Path

folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent))
from footage import base, here, pilot, probe, run
from guide.identity import titles
from guide.pacing import STARTS, BODY, END, LEADS, CLOSING, OUTRO
from guide.bridges import GREETING, GREETING_LENGTH, FOLDER
from support import exports, overlay_file, textfile, video_options
from timeline import amber, bg, layer, sea, ts, white, width

PREFIX = "ZTMZ-WPF-Guide-"
LANGS = ("zh", "en")
TITLE = ("ZTMZ 路书工具入门", "ZTMZ Pacenote Tool Guide")
CHAPTERS = [
    (STARTS[0], "安装与试听", "Install and test the voice", [("start", 2280)]),
    (STARTS[1], "下载和切换领航员", "Download and switch co-drivers", [("switch", 1260)]),
    (STARTS[2], "试听没声音？", "Can’t hear the preview?", [("preview", 1260)]),
    (
        STARTS[3],
        "启动游戏，解决重复报读",
        "Start DR2 and fix double calls",
        [("launch", 600), ("before", 540), ("menu", 756), ("drive", 1500)],
    ),
    (
        STARTS[4],
        "试听正常，进游戏却没路书？",
        "Preview works, but no calls in game?",
        [("stage", 951), ("access", 498)],
    ),
    (STARTS[5], "路书报得太早或太晚？", "Calls too early or too late?", [("timing", 1200)]),
    (STARTS[6], "播放音量与语速", "Volume and speech rate", [("mix", 1200)]),
    (STARTS[7], "语音间隔与对讲机特效", "Pauses and radio effect", [("effects", 1200)]),
    (STARTS[8], "游戏内仪表盘", "In-game dashboards", [("hud", 1320)]),
    (STARTS[9], "查看与编辑路书", "Edit a pacenote", [("editor", 3960)]),
    (STARTS[10], "创建与切换路书配置", "Create and switch profiles", [("profile", 1800)]),
    (STARTS[11], "用 OBS 录制回放画面", "Replay with OBS video", [("obs", 3600)]),
    (STARTS[12], "创作自己的语音包", "Create a voice pack", [("studio", 3240)]),
]


def extensions():
    """Chapters with one source and a timed narration manifest per language."""
    for at, (_, _, _, [(key, frames)]) in zip(BODY[6:], CHAPTERS[6:], strict=True):
        assert frames % 60 == 0
        yield at, key, frames // 60


# Co-driver examples use body time, excluding the introductions.
CALL_EXAMPLES = {
    "mix": (18, 19.87, "左三，过坡，不要切弯。", "Left three over crest, don't cut."),
    "studio": (31.4, 32.75, "左三。", "Left three."),
}
MENU = BODY[3] + 19
# An edit list in seconds. Left and right boundaries are shared by picture, sound and subtitles.
CUTS = [
    ("ZTMZ-First-Corner-", 8, 46, BODY[0]),
    ("ZTMZ-Switch-Voices-", 3, 24, BODY[1]),
    ("ZTMZ-Preview-Audio-", 0, 21, BODY[2]),
    ("ZTMZ-First-Corner-", 46, 56, BODY[3]),
    ("pilot/ZTMZ-DR2-", 0, 9, BODY[3] + 10),
    ("ZTMZ-First-Corner-", 56, 93.6, MENU),
    ("ZTMZ-Stage-Calls-", 3.35, 27.5, BODY[4]),
    ("ZTMZ-Call-Timing-", 0, 20, BODY[5]),
]
work = folder / "work"


def clips(lang):
    result = []
    count = 0
    for index, (at, _, _, parts) in enumerate(CHAPTERS, 1):
        assert count == round(at * 60)
        for part, frames in [(f"ch{index}", round(LEADS[index - 1] * 60)), *parts]:
            name = f"stage-{lang}-access" if part == "access" else f"guide-{lang}-{part}"
            result.append((name + ".mp4", frames))
            count += frames
    assert count == round(OUTRO * 60)
    result.append((f"guide-{lang}-outro.mp4", round(CLOSING * 60)))
    count += result[-1][1]
    assert count == round(END * 60)
    return result


def secs(stamp):
    h, m, s = stamp.replace(",", ".").split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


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


def original_captions(lang):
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
                    "游戏和 ZTMZ 同时报路书" if lang == "zh" else "The game and ZTMZ speak at the same time."
                )
            offset = GREETING if at == BODY[0] and a - start < GREETING_LENGTH else at
            a, b = (round(t + offset - start, 3) for t in (a, b))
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


def caption_events(lang):
    host = json.loads((FOLDER / f"{lang}-captions.json").read_text(encoding="utf8"))
    yield from sorted([*original_captions(lang), *map(tuple, host)])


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
        "-i",
        base / "guide-music.wav",
        "-f",
        "ffmetadata",
        "-i",
        meta,
        "-filter_complex_threads",
        3,
        "-filter_complex",
        f"[0:v]settb=1/60,setpts=N,setsar=1,ass={sub},fade=out:st={END - 0.3:.3f}:d=0.30[v];"
        "[1:a][2:a][3:a][4:a]amix=inputs=4:normalize=0,alimiter=limit=0.84:level=false:latency=true[a]",
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-map_metadata",
        5,
        "-map_chapters",
        5,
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
        if "sources" in jobs:
            sources(lang)
        if "headers" in jobs:
            titles(lang, CHAPTERS)
        if "captions" in jobs and "final" not in jobs:
            captions(lang)
            markers(lang)
        if "final" in jobs:
            render(lang)
            print(lang, "master ready", flush=True)
