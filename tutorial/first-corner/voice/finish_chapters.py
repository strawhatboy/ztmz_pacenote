"""Finish Voice B cues from local recordings, in seconds relative to each chapter body.

Run python finish_chapters.py [mix effects ...] to write the cues and manifests.
Use --check to validate the existing files without changing them.
"""

import argparse
import hashlib
import json
import math
import subprocess
import wave
from array import array
from pathlib import Path

ROOT = Path(__file__).resolve().parent
CHAPTERS = ("mix", "effects", "hud", "editor", "profile", "obs", "studio")
LANGUAGES = {"zh": "Chinese", "en": "English"}
RATE = 48000
FFMPEG = ROOT.parents[1] / "ffmpeg-verify" / "ffmpeg" / "bin" / "ffmpeg.exe"
PRESET = (
    "highpass=f=95,equalizer=f=155:t=q:w=1:g=-2.5,equalizer=f=2600:t=q:w=1:g=-1.5,"
    "acompressor=threshold=0.15:ratio=2:attack=6:release=90,"
    "loudnorm=I=-19:TP=-2:LRA=7,aresample=24000,aresample=48000"
)
TAKES = {
    ("effects", "zh", "off"): "alt-zh-off2.wav",
    ("effects", "en", "intercom"): "alt-en-intercom.wav",
    ("editor", "en", "drag"): "alt0-drag-en.wav",
    ("editor", "en", "drop"): "alt5-drop-en.wav",
    ("obs", "en", "tools"): "alt-en-tools.wav",
    ("obs", "en", "replay"): "alt-en-replay2.wav",
    ("studio", "en", "listen"): "alt0-listen-en.wav",
    ("studio", "en", "done"): "alt1-done-en.wav",
}


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def inputs(chapter):
    folder = ROOT / chapter
    lines = read(folder / "script.json")
    windows = read(folder / "timings.json")
    if list(lines) != list(windows) or any(len(line) != len(LANGUAGES) for line in lines.values()):
        raise ValueError(f"{chapter}: each time window needs both languages in script order")
    return lines, windows


def edit(path):
    data = subprocess.check_output(
        [
            FFMPEG if FFMPEG.exists() else "ffmpeg",
            "-v",
            "error",
            "-nostdin",
            "-i",
            path,
            "-vn",
            "-af",
            PRESET,
            "-ac",
            "1",
            "-ar",
            str(RATE),
            "-f",
            "s16le",
            "-",
        ]
    )
    pcm = array("h", data)
    step = RATE // 200  # Detect voice in 5 ms windows, retain 35 ms before and 55 ms after.
    active = [i for i in range(0, len(pcm), step) if max(map(abs, pcm[i : i + step])) >= 350]
    if not active:
        raise ValueError(f"No speech in {path}")
    pcm = pcm[max(0, active[0] - 7 * step) : active[-1] + 12 * step]
    fade = RATE // 260
    for i in range(fade):
        gain = 0.5 - 0.5 * math.cos(math.pi * i / fade)
        pcm[i] = round(pcm[i] * gain)
        pcm[-1 - i] = round(pcm[-1 - i] * gain)

    # The approved Mandarin take paused inside Playback Volume. Move the pause
    # after Home. Other recordings have different word boundaries.
    if path.name == "volume-Chinese.wav" and hashlib.sha256(path.read_bytes()).hexdigest() == (
        "6f02e7a6af424812e71963790c2b7e6ba3a7335566ab4babce6a939b9f0b5272"
    ):
        first, middle, last = pcm[:30000], pcm[30000:46800], pcm[50640:]
        for left, right in [(first, middle), (middle, last)]:
            for i in range(240):
                gain = i / 240
                left[-1 - i] = round(left[-1 - i] * gain)
                right[i] = round(right[i] * gain)
        pcm = first + array("h", [0]) * 8400 + middle + last
    return pcm


def finish(chapter, check=False):
    folder = ROOT / chapter
    lines, windows = inputs(chapter)
    manifest = {}
    output = {}
    for index, (lang, label) in enumerate(LANGUAGES.items()):
        cues = []
        last = 0
        for key, (start, limit) in windows.items():
            filename = f"{lang}-{key}.wav"
            target = folder / filename
            if check:
                with wave.open(str(target)) as wav:
                    if (wav.getnchannels(), wav.getsampwidth(), wav.getframerate()) != (1, 2, RATE):
                        raise ValueError(f"{target}: expected mono 16-bit PCM at {RATE} Hz")
                    pcm = array("h", wav.readframes(wav.getnframes()))
            else:
                take = TAKES.get((chapter, lang, key), f"{key}-{label}.wav")
                pcm = edit(folder / "pickups" / take)
            if not pcm or not 350 <= max(map(abs, pcm)) < 32767 or pcm[0] or pcm[-1]:
                raise ValueError(f"{target}: check silence, clipping, or fade endpoints")
            duration = len(pcm) / RATE
            end = start + duration
            if not last <= start < end <= limit:
                raise ValueError(f"{target}: {start}–{end} outside the available window")
            last = round(min(limit, max(end + 0.20, start + 1.35)), 3)
            cues.append(
                {
                    "id": key,
                    "start": start,
                    "duration": round(duration, 6),
                    "end": round(end, 6),
                    "caption_end": last,
                    "text": lines[key][index],
                    "file": filename,
                }
            )
            output[target] = pcm
        manifest[lang] = cues

    path = folder / "manifest.json"
    if check:
        if read(path) != manifest:
            raise ValueError(f"{path}: manifest differs from local WAVs or scripts")
    else:
        for target, pcm in output.items():
            with wave.open(str(target), "wb") as wav:
                wav.setparams((1, 2, RATE, 0, "NONE", "NONE"))
                wav.writeframes(pcm.tobytes())
        path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf8")
    peak = max(max(map(abs, pcm)) for pcm in output.values())
    print(f"{chapter}: {len(output)} cues, peak {20 * math.log10(peak / 32768):.1f} dBFS")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("chapters", nargs="*", metavar="CHAPTER")
    args = parser.parse_args()
    if set(args.chapters) - set(CHAPTERS):
        parser.error(f"Choose from {', '.join(CHAPTERS)}")
    for chapter in args.chapters or CHAPTERS:
        finish(chapter, args.check)
