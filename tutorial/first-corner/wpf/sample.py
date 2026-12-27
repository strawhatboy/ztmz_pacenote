from pathlib import Path
import array, subprocess as sp, json

ff = Path("../../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe").resolve()
root = Path("../../ch05/clean-profile")
voice = root / "codrivers/Serena-Mandarin-review"
cfg = json.loads((root / "config.json").read_text(encoding="utf-8-sig"))
tokens = cfg["ExamplePacenoteString"].split(",")
th = cfg["FactorToRemoveSpaceFromAudioFiles"]
assert cfg["AudioProcessType"] == 2


def head(x, lim):
    return next((k for k, v in enumerate(x) if abs(v) > lim), 0)


def tail(x, lim):
    return len(x) - head(reversed(x), lim)


rate = 44100
# Follow MixTailAndHead and CutHeadAndTail as used by WPF. Each file is mono.
data = array.array("f")
cues = []
for t in tokens:
    ogg = voice / t / "1.ogg"
    x = array.array(
        "f",
        sp.check_output(
            [
                ff,
                "-nostdin",
                "-loglevel",
                "error",
                "-i",
                str(ogg),
                "-ac",
                "1",
                "-ar",
                str(rate),
                "-f",
                "f32le",
                "-",
            ]
        ),
    )
    threshold = max(map(abs, x)) * 1e-5
    x = x[head(x, threshold) : tail(x, threshold)]
    end = tail(data, th)
    offset = max(0, end - head(x, th))
    for i, z in enumerate(x):
        if i + offset >= len(data):
            data.append(z)
        else:
            data[i + offset] += z
    print(t, round(offset / rate, 3), round(len(data) / rate, 3))
    cues.append([t, offset / rate, len(data) / rate])
Path("sample-timing.json").write_text(json.dumps(cues, indent=2))
sp.run(
    [
        ff,
        "-y",
        "-loglevel",
        "error",
        "-ar",
        str(rate),
        "-ac",
        "1",
        "-f",
        "f32le",
        "-i",
        "-",
        "-af",
        "loudnorm=I=-19:TP=-2:LRA=7",
        "-ar",
        "48000",
        "-c:a",
        "pcm_s16le",
        "sample.wav",
    ],
    check=True,
    input=data.tobytes(),
)
sp.run(
    [ff, "-y", "-loglevel", "error", "-i", "sample.wav", "-ar", "16000", "-ac", "1", "sample16.wav"],
    check=True,
)
