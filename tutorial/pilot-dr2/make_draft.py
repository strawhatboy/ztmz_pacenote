"""Build two local, editable DR2 tutorial drafts. Run with Python 3.11.

Dependency setup from this folder:
  uv pip install --target .deps --only-binary :all: pyJianYingDraft==0.3.1
Keep media/ in place. The local drafts reference those files directly.
"""

import json
import os
import subprocess
import sys
import tempfile
import time
import uuid
from fractions import Fraction
from pathlib import Path

ROOT = Path(__file__).resolve().parent
PROBE = ROOT.parent / "ffmpeg-verify" / "ffmpeg" / "bin" / "ffprobe.exe"
FPS = 60
NAMES = {"zh": "ZTMZ DR2 领航员重叠 - 中文", "en": "ZTMZ DR2 Two co-drivers - EN"}
sys.path.insert(0, str(ROOT / ".deps"))
import pyJianYingDraft as jy


def probe(path, *, video=False):
    command = [str(PROBE), "-v", "error", "-of", "json", "-show_streams"]
    if video:
        command.append("-count_frames")
    streams = json.loads(subprocess.check_output([*command, str(path)]))["streams"]
    kind = "video" if video else "audio"
    if len(streams) != 1 or streams[0]["codec_type"] != kind:
        raise ValueError(f"{path.name} must contain just one {kind} stream")
    return streams[0]


def video_timeline(media):
    # Round cumulative boundaries, not each clip, to prevent drift at 60 fps.
    frames = start = 0
    clips = []
    for index in range(1, 9):
        path = media / f"{index:02}.mp4"
        stream = probe(path, video=True)
        if (stream["width"], stream["height"], Fraction(stream["avg_frame_rate"])) != (1920, 1080, FPS):
            raise ValueError(f"Expected 1920x1080 at {FPS} fps in {path.name}")
        frames += int(stream["nb_read_frames"])
        end = round(Fraction(frames * jy.SEC, FPS))
        material = jy.VideoMaterial(str(path))
        # MediaInfo rounds to milliseconds. Preserve the exact decoded length.
        material.duration = end - start
        clips.append((material, jy.Timerange(start, end - start)))
        start = end
    return clips, start


def audio_material(path, duration):
    stream = probe(path)
    measured = int(stream["duration_ts"]) * Fraction(stream["time_base"]) * jy.SEC
    if stream["channels"] != 2 or abs(measured - duration) > jy.SEC / int(stream["sample_rate"]):
        raise ValueError(f"{path.name} must be stereo and span {duration} us, got {measured} us")
    material = jy.AudioMaterial(str(path))
    material.duration = duration
    return material


def add_captions(script, subtitles, duration):
    script.append_track(jy.TrackSpec(jy.TrackType.text, "Captions"))
    sample = jy.TextSegment(
        "Subtitle",
        jy.Timerange(0, jy.SEC),
        style=jy.TextStyle(
            size=5.8, bold=True, align=1, color=(1, 1, 1), auto_wrapping=True, max_line_width=0.86
        ),
        background=jy.TextBackground(color="#0C121C", alpha=0.84, round_radius=0.2, width=0.18, height=0.13),
        clip_settings=jy.ClipSettings(transform_y=-0.78),
    )
    script.import_srt(str(subtitles), "Captions", style_reference=sample, clip_settings=None)
    segments = script.tracks["Captions"].segments
    if not segments:
        raise ValueError(f"Empty subtitle file: {subtitles}")
    # SRT timestamps can round the last cue up by half a millisecond.
    last = segments[-1].target_timerange
    if last.end > duration:
        if last.end - duration > 500 or last.start >= duration:
            raise ValueError(f"Caption exceeds video duration in {subtitles}")
        last.duration = duration - last.start
        script.duration = duration

    font = Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts" / "msyhbd.ttc"
    if font.is_file():
        for item in script.materials.texts:
            content = json.loads(item["content"])
            content["styles"][0]["font"] = {"id": "", "path": font.as_posix()}
            item["content"] = json.dumps(content, ensure_ascii=False)
            item["font_name"] = "Microsoft YaHei"
            item["font_path"] = font.as_posix()
    return len(segments)


def verify(folder, name, duration, caption_count):
    loaded = folder.load_template(name)
    tracks = loaded.content["tracks"]
    layout = [(t["type"], len(t["segments"])) for t in tracks]
    if (
        loaded.duration != duration
        or loaded.fps != FPS
        or layout
        != [("video", 8), ("audio", 1), ("audio", 1), ("audio", 1), ("video", 7), ("text", caption_count)]
    ):
        raise ValueError(f"Unexpected timeline in {name}: {layout}")
    for track in tracks[:4]:
        cursor = 0
        for clip in track["segments"]:
            span = clip["target_timerange"]
            if span["start"] != cursor or clip["volume"] != 1.0 or track["attribute"] != 0:
                raise ValueError(f"Gap or gain mismatch in {name} / {track['name']}")
            cursor += span["duration"]
        if cursor != duration:
            raise ValueError(f"Incorrect track length in {name} / {track['name']}")


def build(root=ROOT):
    media = root / "media"
    out = root / "Jianying"
    out.mkdir(exist_ok=True)
    if out.resolve().parent != root.resolve():
        raise ValueError("Expected a local drafts folder")
    for name in NAMES.values():
        if (out / name).exists():
            raise FileExistsError(f"Will not replace an existing draft: {out / name}")
    clips, duration = video_timeline(media)
    stems = {
        stem: audio_material(media / f"{stem}.wav", duration)
        for stem in ("game", "ztmz", "voice-zh", "voice-en")
    }
    # Validate both languages before moving either new folder into place.
    with tempfile.TemporaryDirectory(dir=out, prefix=".build-") as tmp:
        folder = jy.DraftFolder(tmp)
        for lang, name in NAMES.items():
            script = folder.create_draft(name, 1920, 1080, fps=FPS, allow_replace=False)
            project_id = str(uuid.uuid4()).upper()
            script.content.update(id=project_id, name=name)
            lanes = {"DR2": "game", "ZTMZ": "ztmz", "Voice B": f"voice-{lang}"}
            script.append_track(jy.TrackSpec(jy.TrackType.video, "Picture"))
            for material, span in clips:
                script.add_segment(jy.VideoSegment(material, span, volume=1.0), "Picture")
            for lane, stem in lanes.items():
                script.append_track(jy.TrackSpec(jy.TrackType.audio, lane))
                script.add_segment(jy.AudioSegment(stems[stem], jy.Timerange(0, duration), volume=1.0), lane)
            script.append_track(jy.TrackSpec(jy.TrackType.video, "Callouts"))
            times = [
                (0.1, 6.48),
                (9.1, 10.87),
                (11.12, 12.54),
                (13.28, 15.20),
                (15.20, 18.30),
                (18.34, 20.17),
                (21.70, 29.25),
            ]
            for i, (a, b) in enumerate(times, 1):
                pic = jy.VideoMaterial(str(media / f"{lang}-guide-{i}.png"))
                span = jy.Timerange(round(a * jy.SEC), round((b - a) * jy.SEC))
                script.add_segment(jy.VideoSegment(pic, span), "Callouts")
            subtitles = root / f"{lang}-narration.srt"
            if not subtitles.is_file():
                subtitles = media / subtitles.name
            count = add_captions(script, subtitles, duration)
            script.save()

            # The library ships a static ID in both templates. Each language
            # needs an independent identity when opened in the same editor.
            meta_path = Path(tmp) / name / "draft_meta_info.json"
            meta = json.loads(meta_path.read_text(encoding="utf-8"))
            timestamp = time.time_ns() // 1000
            meta.update(
                draft_id=project_id,
                draft_name=name,
                tm_duration=duration,
                tm_draft_create=timestamp,
                tm_draft_modified=timestamp,
            )
            meta_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
            verify(folder, name, duration, count)
            print(f"{lang}: verified 8 clips, 3 stems, 7 callouts, {count} cues, {duration / jy.SEC:.6f} s")
        for name in NAMES.values():
            (Path(tmp) / name).rename(out / name)


if __name__ == "__main__":
    build()
