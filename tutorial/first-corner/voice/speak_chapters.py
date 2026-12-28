"""Generate local Voice B pickups in the WSL qwen3tts-rocm721 environment.

Run python speak_chapters.py [mix effects ...] with the existing offline model and
pilot reference. Existing takes are preserved. Audition any new takes before
running finish_chapters.py on Windows.
"""

import argparse
import hashlib
import os
import wave
from array import array
from pathlib import Path

from finish_chapters import CHAPTERS, LANGUAGES, ROOT, inputs, read

PILOT = ROOT.parents[1] / "pilot"
MODEL = Path.home() / "models" / "Qwen3-TTS-12Hz-1.7B-Base"


def jobs(chapter):
    """Keep the original four-take batch order for repeatable pronunciation."""
    if chapter == "bridges":
        lines = read(ROOT / chapter / "script.json")
        lines["example"][0] = lines["example"][0].replace("2.0", "二点零")
        lines["example"][1] = lines["example"][1].replace("DiRT", "Dirt")
        lines["obs"][0] = lines["obs"][0].replace("OBS", "O B S")
    else:
        lines, _ = inputs(chapter)
    if chapter in ("editor", "studio"):
        # Captions show the exact values and search strings typed on screen.
        spoken = read(ROOT / chapter / "pickups" / "scripts.json")
        if list(spoken) != list(lines) or any(len(pair) != 2 for pair in spoken.values()):
            raise ValueError(f"{chapter}: spoken forms must match the bilingual caption keys")
        lines = spoken

    def takes(keys):
        return [
            (f"{key}-{label}.wav", label, lines[key][i])
            for key in keys
            for i, label in enumerate(LANGUAGES.values())
        ]

    if chapter == "editor":
        # The opening and save were retained from the earlier, shorter edit.
        retained = ("open", "folder", "save")
        yield 42, takes(retained)
        yield 42, takes([k for k in lines if k not in retained])
    else:
        yield 42, takes(lines)

    # Phonetic hints only. The original script supplies the published captions.
    if chapter == "bridges":
        revised = [
            ("example", "English", lines["example"][1].replace("2.0", "two point oh")),
            ("goal", "English", lines["goal"][1].replace("pacenote", "pace note")),
            ("preview", "Chinese", lines["preview"][0]),
            ("stage", "Chinese", lines["stage"][0]),
            ("stage", "English", lines["stage"][1]),
            ("switch", "English", lines["switch"][1]),
            ("profile", "English", lines["profile"][1]),
            ("example2", "English", lines["example"][1].replace("2.0", "two point zero")),
        ]
        yield 57, [(f"alt-{key}-{label}.wav", label, words) for key, label, words in revised]
        yield (
            63,
            [
                ("lead-goal-Chinese.wav", "Chinese", lines["goal"][0]),
                (
                    "lead-example-Chinese.wav",
                    "Chinese",
                    lines["example"][0].replace("《", "").replace("》", "").replace(" ", ""),
                ),
                ("lead2-goal-Chinese.wav", "Chinese", "今天，教大家怎么让领航员用中文给你报弯。"),
                ("lead2-example-Chinese.wav", "Chinese", "咱们以尘埃拉力赛二点零为例，先把路书工具装好。"),
            ],
        )
        return
    elif chapter == "editor":
        hints = [
            ("en", "drag", lines["drag"][1].replace("metre", "meter")),
            ("en", "drop", lines["drop"][1]),
            ("zh", "add", lines["add"][0].replace("十，", "十。")),
            ("zh", "palette", lines["palette"][0].replace("」，", "」。")),
            ("en", "drag", lines["drag"][1].replace(" and ", " ").replace("metre", "meter")),
            ("en", "drop", lines["drop"][1]),
            ("zh", "edit", lines["edit"][0].replace("数，", "数。")),
            ("zh", "add", lines["add"][0]),
        ]
    elif chapter == "studio":
        hints = [
            ("en", "listen", lines["listen"][1]),
            ("en", "done", lines["done"][1]),
            ("en", "listen", lines["listen"][1]),
            ("en", "done", lines["done"][1].replace("Done", "done")),
        ]
    elif chapter == "effects":
        hints = [("zh", "off", "想听原声，把对讲机特效条回零。"), ("en", "intercom", lines["intercom"][1])]
    elif chapter == "obs":
        hints = [
            ("en", "tools", "Under Tools, open Web Socket Server Settings."),
            ("en", "replay", "In the pace note tool, open Replay, then Settings."),
        ]
    else:
        return
    if chapter in ("editor", "studio"):
        yield (
            57,
            [
                (f"alt{i}-{key}-{lang}.wav", LANGUAGES[lang], text)
                for i, (lang, key, text) in enumerate(hints)
            ],
        )
        return
    yield (
        57,
        [
            (f"alt-{lang}-{key}{suffix}.wav", LANGUAGES[lang], line)
            for suffix in ("", "2")
            for lang, key, line in hints
        ],
    )


def space_editor_instruction(path):
    """Separate the value or control name from the next click in the approved Mandarin takes."""
    # Cut positions are milliseconds into the original 24 kHz recording. Never
    # apply them to a different performance, even if the filename is unchanged.
    pauses = {
        "1b14c879e0837235a484c233c4b929ac00468f3d25beaec0e77df88f3ccc55cf": (1235, 220),
        "7c58b39a097c7d016a7c8a7dc3612c64076d142e141b13241f8bc388d73510da": (725, 155),
        "c8bc8957bb323a75c46870addc54a65ede6c4c2c07a47a84579a9d92fa623c11": (1130, 160),
    }
    marker = pauses.get(hashlib.sha256(path.read_bytes()).hexdigest())
    if marker is None:
        return
    cut, pause = marker
    with wave.open(str(path)) as wav:
        pcm = array("h", wav.readframes(wav.getnframes()))
    at = cut * 24
    for i in range(120):
        pcm[at - 1 - i] = round(pcm[at - 1 - i] * i / 120)
        pcm[at + i] = round(pcm[at + i] * i / 120)
    pcm[at:at] = array("h", [0]) * (pause * 24)
    with wave.open(str(path), "wb") as wav:
        wav.setparams((1, 2, 24000, 0, "NONE", "NONE"))
        wav.writeframes(pcm.tobytes())


def render(chapters):
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1")
    os.environ.setdefault("MIOPEN_FIND_MODE", "FAST")
    import numpy as np
    import soundfile as sf
    import torch
    from qwen_tts import Qwen3TTSModel

    torch.manual_seed(42)
    model = Qwen3TTSModel.from_pretrained(
        str(MODEL), device_map="cuda:0", dtype=torch.bfloat16, attn_implementation="sdpa"
    )
    reference = (PILOT / "timeline.txt").read_text(encoding="utf-8-sig").splitlines()[1] + "。"
    prompt = model.create_voice_clone_prompt(ref_audio=str(PILOT / "reference.wav"), ref_text=reference)
    for chapter in chapters:
        folder = ROOT / chapter / "pickups"
        folder.mkdir(exist_ok=True)
        for seed, takes in jobs(chapter):
            if all((folder / name).exists() for name, _, _ in takes):
                continue
            torch.manual_seed(seed)
            for i in range(0, len(takes), 4):
                batch = takes[i : i + 4]
                waves, rate = model.generate_voice_clone(
                    text=[text for _, _, text in batch],
                    language=[lang for _, lang, _ in batch],
                    voice_clone_prompt=prompt * len(batch),
                    max_new_tokens=184,
                )
                for (name, _, _), samples in zip(batch, waves, strict=True):
                    path = folder / name
                    if path.exists():
                        continue
                    peak = np.max(np.abs(samples))
                    if not np.isfinite(peak) or peak <= 0.01:
                        raise ValueError(f"Invalid take for {name}")
                    sf.write(path, samples * 0.88 / peak, rate)
                    if chapter == "editor" and name.endswith("-Chinese.wav"):
                        space_editor_instruction(path)
                    print(chapter, name, round(len(samples) / rate, 2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("chapters", nargs="*", metavar="CHAPTER")
    args = parser.parse_args()
    choices = (*CHAPTERS, "bridges")
    if set(args.chapters) - set(choices):
        parser.error(f"Choose from {', '.join(choices)}")
    chapters = args.chapters or CHAPTERS
    pending = [
        chapter
        for chapter in chapters
        if any(
            not (ROOT / chapter / "pickups" / name).exists()
            for _, takes in jobs(chapter)
            for name, _, _ in takes
        )
    ]
    if pending:
        render(pending)
