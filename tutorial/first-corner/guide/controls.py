"""Render the WPF sections of the continuous guide from the original GUI captures.

Run after generating the standalone switch, preview, stage and timing guide ASS files.
Only the four drawing/text events of each standalone title are discarded.
"""

import argparse
import json
import runpy
import subprocess as sp
from concurrent.futures import ProcessPoolExecutor
from contextlib import chdir
from pathlib import Path
from tempfile import TemporaryDirectory

GUIDE = Path(__file__).resolve().parent
ROOT = GUIDE.parent
WORK = GUIDE / "work"
FPS = 60
# Original ASS file, first source frame, exclusive end frame.
SHOTS = {
    "switch": [("guide", 180, 1440)],
    "preview": [("guide", 0, 1260)],
    "stage": [("guide", 201, 1152)],
    "timing": [("intro", 0, 690), ("outro", 0, 510)],
}


def shifted(stamp, delta):
    h, m, s = stamp.split(":")
    ticks = (int(h) * 3600 + int(m) * 60) * 100 + round(float(s) * 100) + delta
    if ticks < 0:
        raise ValueError(f"Overlay falls outside the chapter: {stamp}")
    return f"{ticks // 360000}:{ticks // 6000 % 60:02}:{ticks // 100 % 60:02}.{ticks % 100:02}"


def overlays(source, lang, shots):
    result = []
    elapsed = 0
    for part, first, stop in shots:
        ass = (source / f"{lang}-{part}.ass").read_text(encoding="utf-8-sig")
        events = [line.split(",", 9) for line in ass.splitlines() if line.startswith("Dialogue:")]
        if not elapsed:
            result.append(ass[: ass.index("Dialogue:")].rstrip())
            title = [fields[1:3] for fields in events if "ZTMZ   /   WPF" in fields[9]]
            if len(title) != 1 or sum(e[1:3] == title[0] for e in events) != 4:
                raise ValueError(f"Unexpected opening title in {source}/{lang}-{part}.ass")
            events = [e for e in events if e[1:3] != title[0]]
        delta = (elapsed - first) * 100
        if delta % FPS:
            raise ValueError("ASS offsets must fall on centisecond boundaries")
        for fields in events:
            fields[1:3] = [shifted(t, delta // FPS) for t in fields[1:3]]
            result.append(",".join(fields))
        elapsed += stop - first
    return "\n".join(result) + "\n"


def render(episode, lang):
    shots = SHOTS[episode]
    source = ROOT / episode
    if episode in ("stage", "timing"):
        source /= "gui"
    target = ROOT / "media" / f"guide-{lang}-{episode}.mp4"
    if target.exists():
        raise FileExistsError(target)
    total = sum(stop - first for _, first, stop in shots)
    print(f"Rendering {target.name} ({total} frames)", flush=True)
    # The standalone renderers use relative capture paths. Give each its own
    # process and keep the transient filter and MP4 in a separate directory.
    with TemporaryDirectory(dir=WORK) as scratch, chdir(source):
        renderer = runpy.run_path(str(source / "render.py"))
        ff = renderer["ff"]
        dest = Path(scratch) / target.name
        (dest.parent / "steps.ass").write_text(overlays(source, lang, shots), encoding="utf-8-sig")
        cmd = [
            ff,
            "-nostdin",
            "-v",
            "error",
            "-n",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-s",
            "1920x1080",
            "-framerate",
            str(FPS),
            "-i",
            "-",
            "-filter_threads",
            "2",
            "-vf",
            "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass=steps.ass",
            "-c:v",
            "libx264",
            "-threads",
            "4",
            "-preset",
            "veryfast",
            "-crf",
            "15",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-colorspace",
            "bt709",
            "-movflags",
            "+faststart",
            "-an",
            dest,
        ]
        with sp.Popen(cmd, cwd=scratch, stdin=sp.PIPE) as proc:
            for part, first, stop in shots:
                camera = renderer["camera"]
                frame = camera(lang) if part == "guide" else camera(lang, part)
                # The old Serena meter fades until 3.41 s, after the 3.35 s
                # cut. Hold the first clean frame until the pan starts at 3.42 s.
                clean = 205 if episode == "stage" else first
                for n in range(first, stop):
                    proc.stdin.write(frame(max(n, clean) / FPS).tobytes())
        if proc.returncode:
            raise sp.CalledProcessError(proc.returncode, cmd)
        info = json.loads(
            sp.check_output(
                [
                    ff.with_name("ffprobe.exe"),
                    "-v",
                    "error",
                    "-show_streams",
                    "-of",
                    "json",
                    dest,
                ]
            )
        )
        (video,) = info["streams"]
        if (video["width"], video["height"], video["avg_frame_rate"], int(video["nb_frames"])) != (
            1920,
            1080,
            "60/1",
            total,
        ):
            raise ValueError(f"Unexpected video format or duration for {target.name}")
        dest.rename(target)
        print(f"Verified {target.name}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--section", choices=SHOTS, help="Render only this section in both languages")
    section = parser.parse_args().section
    selected = [section] if section else SHOTS
    WORK.mkdir(parents=True, exist_ok=True)
    with ProcessPoolExecutor(max_workers=3) as pool:
        jobs = [pool.submit(render, section, lang) for lang in ("zh", "en") for section in selected]
        for job in jobs:
            job.result()
