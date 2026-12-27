"""Edit bilingual Voice B into mono 48 kHz PCM cues. Run with Python 3 in this directory."""

import array, json, math, subprocess, wave
from pathlib import Path

root = Path(__file__).resolve().parent
ffmpeg = root.parents[2] / "ffmpeg-verify" / "ffmpeg" / "bin" / "ffmpeg.exe"
src = root.parents[2] / "voice"
pick = root / "pickups"
words = json.loads((pick / "scripts.json").read_text(encoding="utf8"))
rate = 48000
preset = "highpass=f=95,equalizer=f=155:t=q:w=1:g=-2.5,equalizer=f=2600:t=q:w=1:g=-1.5,acompressor=threshold=0.15:ratio=2:attack=6:release=90,loudnorm=I=-19:TP=-2:LRA=7,aresample=24000"


def run(path, filterstr):
    data = subprocess.check_output(
        [
            str(ffmpeg),
            "-hide_banner",
            "-v",
            "error",
            "-nostdin",
            "-i",
            str(path),
            "-vn",
            "-af",
            filterstr + ",aresample=48000",
            "-ac",
            "1",
            "-ar",
            str(rate),
            "-f",
            "s16le",
            "-",
        ]
    )
    return array.array("h", data)


def edge(samples):
    # Locate speech within 5 ms, retaining a soft, natural attack and release.
    step = rate // 200
    points = [i for i in range(0, len(samples), step) if max(map(abs, samples[i : i + step])) >= 350]
    lo = max(0, points[0] - 7 * step)
    hi = min(len(samples), points[-1] + 12 * step)
    result = samples[lo:hi]
    fade = rate // 260
    for i in range(fade):
        v = 0.5 - 0.5 * math.cos(math.pi * i / fade)
        result[i] = round(result[i] * v)
        result[-i - 1] = round(result[-i - 1] * v)
    return result


manifest = {}
for lang, label in [("zh", "Chinese"), ("en", "English")]:
    z = lang == "zh"

    def L(a, b):
        return a if z else b

    cues = []

    def cue(key, start, until, old=None, offset=0, stop=None, line=None, pace=1):
        if old:
            path = src / f"{old}-{label}-soft.wav"
            filt = "anull"
        else:
            path = pick / f"{key}-{label}.wav"
            if lang == "en" and key == "track":
                path = pick / "restart-2.wav"
            filt = preset
        if offset or stop:
            filt += f",atrim=start={offset}" + (f":end={stop}" if stop else "") + ",asetpts=PTS-STARTPTS"
        if pace != 1:
            filt += f",atempo={pace:g}"
        samples = edge(run(path, filt))
        d = len(samples) / rate
        if start + d > until:
            raise ValueError(f"{lang} {key}: ends at {start + d:.3f}, past {until:.3f}")
        basename = lang + "-" + key + ".wav"
        with wave.open(str(root / basename), "wb") as w:
            w.setparams((1, 2, rate, 0, "NONE", "NONE"))
            w.writeframes(samples.tobytes())
        caption = line or words[key][0 if z else 1]
        c = dict(
            id=key,
            start=start,
            duration=round(d, 6),
            end=round(start + d, 6),
            caption_end=round(min(until, max(start + d + 0.20, start + 1.35)), 3),
            text=caption,
            file=basename,
        )
        print(lang, key, start, "-", round(start + d, 3), "limit", until, "!!" if start + d > until else "")
        cues.append(c)

    timings = {
        "question": (3.45, 6.45),
        "auto": (6.55, 10.95),
        "game": (11.10, 14.65),
        "track": (14.80, 19.10),
        "admin": (19.35, 22.65),
        "restart": (22.70, 27.50),
        "listen": (27.50, 30.00),
    }
    assert list(words) == list(timings)
    for key in words:
        cue(key, *timings[key])
    manifest[lang] = cues
(root / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf8")
