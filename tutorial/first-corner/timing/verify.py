"""Check the 20-second WPF-only edit against its two silent GUI clips and narration."""

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from footage import SR, base, ff, np
from timing.render import CLIPS, END, LANGS, TITLE, exports
from verify_support import verify_export


def frames(path):
    # Compare every frame above the caption strip, allowing for H.264 compression.
    raw = subprocess.check_output(
        [
            str(ff),
            "-nostdin",
            "-v",
            "error",
            "-xerror",
            "-threads",
            "4",
            "-i",
            str(path),
            "-an",
            "-vf",
            "crop=1920:928:0:0,scale=120:58:flags=area,format=gray",
            "-pix_fmt",
            "gray",
            "-f",
            "rawvideo",
            "-",
        ]
    )
    return np.frombuffer(raw, dtype=np.uint8).reshape(-1, 58, 120).astype(np.float32)


def check(lang):
    (narrator,) = verify_export("timing", lang, TITLE, END, CLIPS, 5, (lang + "-narration",))
    for start, end in [(0, 2.7), (2.8, 6.5), (6.5, 11.5), (11.5, 15.6), (15.6, 20)]:
        assert abs(narrator[round(start * SR) : round(end * SR)]).max() > 0.1
    edit = frames(exports / f"{TITLE}{lang}.mp4")
    source = np.concatenate([frames(base / f"timing-{lang}-{clip}.mp4") for clip, _ in CLIPS])
    error = abs(edit - source).mean(axis=(1, 2))
    assert error.max() < 1.5, (lang, error.max())
    print(lang, f"{len(edit)} WPF frames verified, max frame MAE {error.max():.3f}")


if __name__ == "__main__":
    for language in LANGS:
        check(language)
