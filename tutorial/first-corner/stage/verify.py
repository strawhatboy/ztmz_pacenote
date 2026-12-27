"""Check episode 5 exports against their original four-track edits."""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from footage import SR, np
from stage.render import CLIPS, DRIVE, END, LANGS, TITLE
from verify_support import verify_export


def check(lang):
    tracks = ("sample", "engine", "calls", lang + "-narration")
    sample, engine, calls, narrator = verify_export("stage", lang, TITLE, END, CLIPS, 11, tracks)
    assert not np.any(engine[: round(SR * DRIVE)])
    assert not np.any(sample[round(SR * 3.35) :]) and not np.any(calls[: 30 * SR])
    assert not np.any(narrator[: round(SR * 3.35)]) and not np.any(narrator[31 * SR :])
    assert abs(sample).max() > 0.1 and abs(calls[33 * SR : 36 * SR]).max() > 0.1


if __name__ == "__main__":
    for language in LANGS:
        check(language)
