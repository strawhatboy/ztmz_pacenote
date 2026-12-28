"""Assemble bilingual edits using the previous pilot's local Jianying library. Never overwrite an existing edit."""

import json
import os
import shutil
import sys
import time
import uuid
from pathlib import Path

from footage import LENGTH, base, here, pilot, probe, run
from guide import render as guide
import pyJianYingDraft as jy

titles = {
    "guide": {"zh": "ZTMZ WPF 路书工具入门 - 完整版", "en": "ZTMZ WPF Pacenote Tool Guide - EN"},
    "corner": {"zh": "ZTMZ WPF 从安装到第一个弯 - 中文", "en": "ZTMZ WPF Your First Corner - EN"},
    "switch": {"zh": "ZTMZ WPF 下载和切换领航员 - 中文", "en": "ZTMZ WPF Switch Co-drivers - EN"},
    "preview": {"zh": "ZTMZ WPF 试听没声音 - 中文", "en": "ZTMZ WPF Silent Preview - EN"},
    "stage": {"zh": "ZTMZ WPF 进游戏没路书 - 中文", "en": "ZTMZ WPF No Stage Calls - EN"},
    "timing": {"zh": "ZTMZ WPF 路书报得太早或太晚 - 中文", "en": "ZTMZ WPF Call Timing - EN"},
}
prefixes = {
    "guide": guide.PREFIX,
    "corner": "ZTMZ-First-Corner-",
    "switch": "ZTMZ-Switch-Voices-",
    "preview": "ZTMZ-Preview-Audio-",
    "stage": "ZTMZ-Stage-Calls-",
    "timing": "ZTMZ-Call-Timing-",
}
seconds = {"guide": guide.END, "corner": LENGTH, "switch": 24, "preview": 21, "stage": 39, "timing": 20}
src = here / "export"
target = Path(os.environ.get("ZTMZ_WPF_BUNDLE", src)).resolve()
edit = here / "Jianying"
media = base if target == src else target / "media"


def us(t):
    return round(t * 1_000_000)


def name(which, lang):
    return prefixes[which] + lang


def copy_subtitles(source, destination):
    text = source.read_text(encoding="utf-8-sig")
    destination.write_text(text.rstrip() + "\n", encoding="utf-8")


def copies():
    src.mkdir(exist_ok=True)
    pilot_dir = src / "pilot"
    pilot_dir.mkdir(exist_ok=True)
    for lang in ("en", "zh"):
        for which in ("switch", "preview"):
            shutil.copyfile(here / which / f"{lang}.mp4", src / (name(which, lang) + ".mp4"))
            copy_subtitles(here / which / f"{lang}.srt", src / (name(which, lang) + ".srt"))
            for fn in [f"{lang}-narration.wav", f"{lang}-picture.mp4", "codrivers.wav"]:
                shutil.copyfile(here / which / fn, base / (which + "-" + fn))
        shutil.copyfile(here / "preview" / f"{lang}-cover.jpg", src / (name("preview", lang) + ".jpg"))
        for which in ("corner", "switch"):
            run(
                "-ss",
                3.37 if which == "corner" else 1.15,
                "-i",
                src / (name(which, lang) + ".mp4"),
                "-frames:v",
                1,
                "-vf",
                "scale=1280:720",
                "-q:v",
                2,
                src / (name(which, lang) + ".jpg"),
            )
        copy_subtitles(pilot.parent / f"{lang}.srt", pilot_dir / f"ZTMZ-DR2-{lang}.srt")
        shutil.copyfile(pilot.parent / f"ZTMZ-DR2-{lang}.mp4", pilot_dir / f"ZTMZ-DR2-{lang}.mp4")
        cover = pilot.parent / f"cover-{lang}.jpg"
        if cover.exists():
            shutil.copyfile(cover, pilot_dir / f"ZTMZ-DR2-{lang}.jpg")
        else:
            run(
                "-ss",
                1,
                "-i",
                pilot_dir / f"ZTMZ-DR2-{lang}.mp4",
                "-frames:v",
                1,
                "-vf",
                "scale=1280:720",
                "-q:v",
                2,
                pilot_dir / f"ZTMZ-DR2-{lang}.jpg",
            )


def make_captions(doc, filename, which):
    doc.append_track(jy.TrackSpec(jy.TrackType.text, "Subtitles"))
    sample = jy.TextSegment(
        "Subtitle",
        jy.Timerange(0, jy.SEC),
        style=jy.TextStyle(
            size=5.2, bold=True, align=1, color=(1, 1, 1), auto_wrapping=True, max_line_width=0.88
        ),
        background=jy.TextBackground(color="#0D1821", alpha=0.94, round_radius=0.05, width=0.16, height=0.11),
        clip_settings=jy.ClipSettings(transform_y=-0.82),
    )
    doc.import_srt(str(filename), "Subtitles", style_reference=sample, clip_settings=None)
    menu = {"corner": 56, "guide": guide.MENU}.get(which)
    for clip in doc.tracks["Subtitles"].segments:
        if menu is None:
            continue
        offset = clip.target_timerange.start / jy.SEC - menu
        if 4 <= offset < 12.6:
            clip.clip_settings.transform_y = -0.58 if offset < 9.3 else -0.76
            clip.clip_settings.transform_x = 0.20
    font = Path("C:/Windows/Fonts/msyhbd.ttc").as_posix()
    for mat in doc.materials.texts:
        content = json.loads(mat["content"])
        content["styles"][0]["font"] = {"id": "", "path": font}
        mat.update(
            content=json.dumps(content, ensure_ascii=False), font_name="Microsoft YaHei", font_path=font
        )
    return len(doc.tracks["Subtitles"].segments)


def create(lib, which, lang):
    nm = titles[which][lang]
    main = which == "corner"
    title = name(which, lang)
    duration = us(seconds[which])
    doc = lib.create_draft(nm, 1920, 1080, fps=60, allow_replace=False)
    ident = str(uuid.uuid4()).upper()
    doc.content.update(id=ident, name=nm)

    def track(kind, n):
        doc.append_track(jy.TrackSpec(kind, n))

    track(jy.TrackType.video, "Picture")
    if main:
        clips = json.loads((media / f"{lang}-clips.json").read_text())
        lanes = {
            "DR2 · Engine": "engine",
            "ZTMZ · Stage": "calls",
            "ZTMZ · Serena": "serena",
            "Voice B": lang + "-narration",
        }
    elif which == "guide":
        clips = guide.clips(lang)
        lanes = {
            "Voice B": f"guide-{lang}-narration",
            "DR2 · Game": "guide-engine",
            "ZTMZ · Co-drivers": "guide-calls",
            "Music": "guide-music",
        }
    elif which in ("stage", "timing"):
        from importlib import import_module

        episode = import_module(f"{which}.render")
        clips = [(f"{which}-{lang}-{part}.mp4", frames) for part, frames in episode.CLIPS]
        lanes = {}
        if which == "stage":
            lanes["DR2 · Engine"] = "stage-engine"
            lanes["ZTMZ · Stage"] = "stage-calls"
            lanes["ZTMZ · Serena"] = "stage-sample"
        lanes["Voice B"] = f"{which}-{lang}-narration"
    else:
        clips = [(f"{which}-{lang}-picture.mp4", seconds[which] * 60)]
        lanes = {"ZTMZ · Examples": which + "-codrivers", "Voice B": which + "-" + lang + "-narration"}
    frames = 0
    for item, k in clips:
        info = probe(media / item)
        assert (
            info["width"] == 1920
            and info["height"] == 1080
            and info["avg_frame_rate"] == "60/1"
            and int(info["nb_frames"]) == k
        )
        start = us(frames / 60)
        frames += k
        span = jy.Timerange(start, us(frames / 60) - start)
        vid = jy.VideoMaterial(str(media / item))
        vid.duration = span.duration
        doc.add_segment(jy.VideoSegment(vid, span, volume=1.0), "Picture")
    assert us(frames / 60) == duration
    for lane, stem in lanes.items():
        track(jy.TrackType.audio, lane)
        fn = media / (stem + ".wav")
        info = probe(fn)
        assert (
            int(info["channels"]) == 2
            and int(info["sample_rate"]) == 48000
            and abs(us(float(info["duration"])) - duration) < 25
        ), (fn, info)
        snd = jy.AudioMaterial(str(fn))
        snd.duration = duration
        doc.add_segment(jy.AudioSegment(snd, jy.Timerange(0, duration), volume=1.0), lane)
    if main:
        track(jy.TrackType.video, "Titles")
        track(jy.TrackType.video, "Highlights")
        layers = json.loads((media / f"{lang}-layers.json").read_text())
        for fx in sorted(layers, key=lambda x: x["start"]):
            lane = "Highlights" if "box-" in fx["file"] or "hairpin-" in fx["file"] else "Titles"
            pic = jy.VideoMaterial(str(media / fx["file"]))
            a, b = us(fx["start"]), us(fx["end"])
            doc.add_segment(jy.VideoSegment(pic, jy.Timerange(a, b - a)), lane)
    count = make_captions(doc, target / (title + ".srt"), which)
    doc.save()
    folder = edit / nm
    p = folder / "draft_meta_info.json"
    m = json.loads(p.read_text(encoding="utf-8"))
    stamp = time.time_ns() // 1000
    m.update(
        draft_name=nm,
        draft_id=ident,
        tm_duration=duration,
        tm_draft_create=stamp,
        tm_draft_modified=stamp,
        draft_cover="draft_cover.jpg",
    )
    p.write_text(json.dumps(m, ensure_ascii=False, indent=2), encoding="utf-8")
    shutil.copyfile(target / (title + ".jpg"), folder / "draft_cover.jpg")
    loaded = lib.load_template(nm)
    assert loaded.duration == duration and loaded.fps == 60
    content = loaded.content
    for tp in ("videos", "audios"):
        for item in content["materials"][tp]:
            assert Path(item["path"]).is_file(), item["path"]
    for tr in content["tracks"]:
        last = 0
        for part in tr["segments"]:
            st = part["target_timerange"]["start"]
            dur = part["target_timerange"]["duration"]
            assert st >= last and dur > 0 and st + dur <= duration
            if tr["name"] == "Picture" or tr["type"] == "audio":
                assert st == last
            last = st + dur
        if tr["name"] == "Picture" or tr["type"] == "audio":
            assert last == duration
    print(
        nm,
        "verified",
        duration,
        "us",
        len(clips),
        "video clips,",
        len(lanes),
        "audio tracks,",
        count,
        "captions.",
    )


if __name__ == "__main__":
    if "prep" in sys.argv:
        copies()
    if "build" in sys.argv:
        edit.mkdir(exist_ok=True)
        lib = jy.DraftFolder(str(edit))
        selected = [arg for arg in sys.argv[1:] if arg not in ("prep", "build")]
        for kind in selected or ["guide"]:
            for lang in ("en", "zh"):
                folder = edit / titles[kind][lang]
                if not folder.exists():
                    create(lib, kind, lang)
