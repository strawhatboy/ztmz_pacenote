"""The host's introductions, all timed to the same pictures in both languages."""

import json
import subprocess

from footage import ff, np, SR
from guide.pacing import BODY, END, OUTRO, STARTS
from voice.finish_chapters import edit, LANGUAGES, ROOT

FOLDER = ROOT / "bridges"
GREETING = 0.72
GREETING_LENGTH = 1.62
# Take pauses in the narration into account, including the breath before the first instruction.
SECTIONS = [
    ("goal", 2.66, 7.00),
    ("example", 7.35, 11.26),
    ("plan", 11.56, 15.84),
    ("start", 16.28, BODY[0] + 1.37),
]
for i, name in enumerate(
    ("switch", "preview", "launch", "stage", "timing", "mix", "effects", "hud", "editor", "profile"), 1
):
    SECTIONS.append((name, STARTS[i] + 0.38, BODY[i] - 0.18))
SECTIONS += [
    ("observe", STARTS[11] + 0.38, STARTS[11] + 3.55),
    ("obs", STARTS[11] + 3.98, BODY[11] - 0.27),
    ("studio", STARTS[12] + 0.38, BODY[12] - 0.2),
    ("bye", OUTRO + 0.42, END - 0.68),
]
ALT = {
    "en": {"example": "example2", "goal": "goal", "stage": "stage", "switch": "switch", "profile": "profile"},
    "zh": {"preview": "preview", "stage": "stage"},
}
# Split longer captions at phrase boundaries, leaving the recording intact.
SPLITS = {
    "zh": {
        "mix": ("声音太小", 0.45),
        "editor": ("咱们想", 0.35),
        "profile": ("这就", 0.57),
        "bye": ("咱们赛道", 0.72),
    },
    "en": {
        "goal": ("so you", 0.48),
        "example": ("to show", 0.61),
        "plan": ("and edit", 0.53),
        "launch": ("let's", 0.57),
        "mix": ("What if", 0.4),
        "effects": ("try leaving", 0.45),
        "editor": ("How do", 0.63),
        "profile": ("That's", 0.62),
        "obs": ("and watch", 0.45),
        "bye": ("See you", 0.67),
    },
}


def insert(timeline, lang, normalize):
    lines = json.loads((FOLDER / "script.json").read_text(encoding="utf-8"))
    events = []
    for key, start, limit in SECTIONS:
        label = LANGUAGES[lang]
        name = "alt-" + ALT[lang][key] if key in ALT[lang] else key
        if lang == "zh" and key in ("goal", "example"):
            name = "lead-" + key
            if key == "example":
                start = 6.82
        if lang == "zh" and key == "plan":
            start = 11.28
        mono = np.asarray(edit(FOLDER / "pickups" / f"{name}-{label}.wav"), dtype="<i2")
        length = len(mono) / SR
        # Allow the faster Mandarin readings room to breathe, without pitch changes.
        tempo = max(0.91 if lang == "zh" else 1.0, length / (limit - start - 0.04))
        assert tempo < 1.2, (key, lang, tempo)
        if abs(tempo - 1) > 0.01:
            raw = subprocess.check_output(
                [
                    ff,
                    "-v",
                    "error",
                    "-f",
                    "s16le",
                    "-ar",
                    str(SR),
                    "-ac",
                    "1",
                    "-i",
                    "-",
                    "-af",
                    f"atempo={tempo:.5f}",
                    "-f",
                    "s16le",
                    "-",
                ],
                input=mono.tobytes(),
            )
            mono = np.frombuffer(raw, dtype="<i2")
        clip = np.repeat(mono.astype("float32")[:, None], 2, axis=1) / 32768
        normalize(clip)
        a = round(start * SR)
        b = a + len(clip)
        assert b <= round((limit + 0.04) * SR) and not timeline[a:b].any(), (key, start, b / SR, limit)
        timeline[a:b] = clip
        text = lines[key][int(lang == "en")]
        start = round(start, 3)
        end = round(min(b / SR + 0.21, limit + 0.12), 3)
        if key in SPLITS[lang]:
            token, fraction = SPLITS[lang][key]
            cut = text.index(token)
            split = round(start + len(clip) / SR * fraction, 3)
            events.append((start, split, text[:cut].strip(), False))
            text = text[cut:].strip()
            start = split
        events.append((start, end, text, False))
    (FOLDER / f"{lang}-captions.json").write_text(
        json.dumps(events, ensure_ascii=False, indent=2), encoding="utf8"
    )
