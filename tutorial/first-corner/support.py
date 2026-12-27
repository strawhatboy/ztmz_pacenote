"""Shared 60 fps edit, 48 kHz narration and caption helpers for WPF support episodes."""

import json

from footage import SR, base, here, np, probe, pull, put, run, save
from timeline import bg, hdr, layer, sea, ts, white, width

exports = here / "export"
video_options = [
    "-an",
    "-c:v",
    "libx264",
    "-threads",
    5,
    "-preset",
    "veryfast",
    "-crf",
    15,
    "-r",
    60,
    "-pix_fmt",
    "yuv420p",
    "-colorspace",
    "bt709",
    "-color_primaries",
    "bt709",
    "-color_trc",
    "bt709",
    "-movflags",
    "+faststart",
]


def textfile(path, text):
    path.write_text(text.rstrip() + "\n", encoding="utf8")


def overlay_file(f, lines):
    f.write_text(hdr + "".join(lines), encoding="utf-8-sig")
    return f.relative_to(here).as_posix()


def narration(episode, lang, duration, adjust_text=None):
    voice = here / "voice" / episode
    manifest = json.loads((voice / "manifest.json").read_text(encoding="utf8"))[lang]
    spoken = np.zeros((duration * SR, 2), dtype=np.float32)
    captions = []
    for i, cue in enumerate(manifest):
        x = pull(voice / cue["file"])
        start = cue["start"]
        limit = manifest[i + 1]["start"] if i + 1 < len(manifest) else duration
        end = start + len(x) / SR
        assert end < limit, (cue["id"], end, limit)
        # Same speech level and peak cap as the introductory guide.
        power = np.mean(x[: len(x) // 1920 * 1920, 0].reshape(-1, 1920) ** 2, axis=1)
        db = 10 * np.log10(power[power > power.max() * 0.017].mean())
        gain = min(-16.6 - db, -1.8 - 20 * np.log10(abs(x).max()))
        put(spoken, x, start, gain, 0.007, 0.016)
        text = adjust_text(cue["text"]) if adjust_text else cue["text"]
        captions.append((start, min(limit - 0.045, cue["caption_end"]), text, False))
    save(base / f"{episode}-{lang}-narration.wav", spoken)
    return captions


def subtitles(episode, lang, title, duration, captions):
    captions.sort()
    ass, srt = [], []
    prev = 0
    for i, (a, b, text, call) in enumerate(captions, 1):
        assert prev <= a < b <= duration
        prev = b
        srt.append(f"{i}\n{ts(a)} --> {ts(b)}\n{text}")
        size = 58 if lang == "zh" else 56
        while width(text, size) > 1690:
            size -= 1
        assert size >= 48
        w = width(text, size) + 84
        lines, r, txt, _ = layer(a, b)
        r(960 - w // 2, 949, w, 80, bg, "10", 3)
        if call:
            r(960 - w // 2, 949, 6, 80, sea, "00", 4)
        txt(960, 987, text, size, white, 5)
        ass.extend(lines)
    textfile(exports / f"{title}{lang}.srt", "\n\n".join(srt))
    return overlay_file(here / episode / f"{lang}-sub.ass", ass)


def assemble(episode, lang, title, duration, clips, stems, captions):
    assert sum(n for _, n in clips) == duration * 60
    sub = subtitles(episode, lang, title, duration, captions)
    args = []
    for clip, n in clips:
        f = base / f"{episode}-{lang}-{clip}.mp4"
        v = probe(f)
        assert (int(v["nb_frames"]), v["width"], v["height"], v["avg_frame_rate"]) == (n, 1920, 1080, "60/1")
        args.extend(["-threads", 3, "-i", f])
    for stem in stems:
        args.extend(["-i", base / f"{episode}-{stem}.wav"])
    video = "".join(f"[{i}:v]setpts=PTS-STARTPTS,setsar=1,format=yuv420p[v{i}];" for i in range(len(clips)))
    video += "".join(f"[v{i}]" for i in range(len(clips)))
    video += f"concat=n={len(clips)}:v=1:a=0,settb=1/60,setpts=N,ass={sub}[v];"
    audio = "".join(f"[{len(clips) + i}:a]" for i in range(len(stems)))
    audio += f"amix=inputs={len(stems)}:normalize=0,alimiter=limit=0.84:level=false:latency=true[a]"
    run(
        *args,
        "-filter_complex_threads",
        4,
        "-filter_complex",
        video + audio,
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-t",
        duration,
        *video_options[1:],
        "-c:a",
        "aac",
        "-ar",
        SR,
        "-b:a",
        "256k",
        exports / f"{title}{lang}.mp4",
    )
