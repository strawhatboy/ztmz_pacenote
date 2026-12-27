"""Check full-length streams, decoded waveform integrity and layout."""

from pathlib import Path
from PIL import Image
import subprocess as sp, wave, json, array, math, os

os.chdir(Path(__file__).parent)
ff = Path("../../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe")


def check(stream):
    probe = json.loads(
        sp.check_output([ff.parent / "ffprobe.exe", "-v", "error", "-show_streams", "-of", "json", stream])
    )["streams"]
    assert len(probe) == (1 if "-picture" in stream else 2)
    v = probe[0]
    assert (v["codec_name"], v["width"], v["height"], v["nb_frames"], v["avg_frame_rate"]) == (
        "h264",
        1920,
        1080,
        "1260",
        "60/1",
    )
    assert all(float(s["duration"]) == 21 for s in probe)
    if len(probe) > 1:
        assert (probe[1]["codec_name"], probe[1]["sample_rate"], probe[1]["channels"]) == ("aac", "48000", 2)
    print(stream, "OK")


def waveform(path):
    with wave.open(path, "rb") as f:
        assert f.getparams()[:4] == (2, 2, 48000, 1008000)
        samples = array.array("h", f.readframes(1008000))
        assert samples[::2] == samples[1::2]
        return samples[::2]


m = Image.new("RGB", (1440, 405))
for i, lang in enumerate(["zh", "en"]):
    check(lang + ".mp4")
    check(lang + "-picture.mp4")
    a = waveform(lang + "-narration.wav")
    b = waveform("codrivers.wav")
    assert not any(a[864000:]) and not any(b[:864000])
    assert Path(lang + ".srt").read_text(encoding="utf-8-sig").count("-->") == 9
    mix = array.array(
        "h",
        sp.check_output(
            [ff, "-v", "error", "-i", lang + ".mp4", "-vn", "-af", "pan=mono|c0=c0", "-f", "s16le", "-"]
        ),
    )
    assert max(map(abs, mix)) < 32000
    expected = [x + y for x, y in zip(a, b)]
    s = sum(x * x for x in expected)
    e = sum((u - v) ** 2 for u, v in zip(expected, mix))
    snr = round(10 * math.log10(s / e), 2)
    assert snr > 20
    print("Decoded dB SNR against native stems", snr)
    cover = Image.open(lang + "-cover.jpg")
    assert cover.size == (1920, 1080)
    m.paste(cover.resize((720, 405)), (i * 720, 0))
m.save("covers.jpg", quality=95)
