"""Build episode 6 from the localized WPF controls and narration alone."""

from pathlib import Path
import shutil
import sys

folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent))
from footage import base, run
from support import assemble, exports, narration

TITLE = "ZTMZ-Call-Timing-"
CLIPS = [("intro", 690), ("outro", 510)]
END = 20
LANGS = ("zh", "en")


def render(lang):
    for part, _ in CLIPS:
        shutil.copyfile(folder / "gui" / f"{lang}-{part}.mp4", base / f"timing-{lang}-{part}.mp4")
    run(
        "-ss",
        1,
        "-i",
        base / f"timing-{lang}-intro.mp4",
        "-frames:v",
        1,
        "-q:v",
        2,
        exports / f"{TITLE}{lang}.jpg",
    )
    captions = narration("timing", lang, END)
    assert len(captions) == 5
    assemble("timing", lang, TITLE, END, CLIPS, (f"{lang}-narration",), captions)


if __name__ == "__main__":
    exports.mkdir(exist_ok=True)
    for locale in LANGS:
        render(locale)
