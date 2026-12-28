"""Assemble and check the WPF guide's four audio stems at 48 kHz."""

import subprocess
import sys
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MEDIA = ROOT / "media"
PILOT = ROOT.parent / "pilot-dr2" / "media"
FFMPEG = ROOT.parent / "ffmpeg-verify" / "ffmpeg" / "bin" / "ffmpeg.exe"
sys.path.insert(0, str(PILOT.parent / ".deps"))
import numpy as np

sys.path.insert(0, str(ROOT))
from footage import pull, put
from guide.render import CALL_EXAMPLES, CHAPTERS, END, extensions
from guide import bridges
from guide.pacing import BODY, OUTRO
from support import narration as voice_stem

SR = 48_000
DURATION = END
SAMPLES = round(DURATION * SR)
ACTIVE_DB = -16.6
SPEECH_PEAK = -1.8
MIX = "amix=inputs=3:normalize=0,alimiter=limit=0.84:level=false:latency=true"

# Destination start, source start, source end, source stems for speech, engine, and co-driver.
# A source filename without a directory always refers to first-corner/media.
CUTS = (
    (BODY[0], 8, 46, "{lang}-narration", None, "serena"),
    (BODY[1], 3, 24, "switch-{lang}-narration", None, "switch-codrivers"),
    (BODY[2], 0, 21, "preview-{lang}-narration", None, "preview-codrivers"),
    (BODY[3], 46, 56, "{lang}-narration", None, None),
    (BODY[3] + 10, 0, 9, "pilot/voice-{lang}", "pilot/game", "pilot/ztmz"),
    (BODY[3] + 19, 56, 93.6, "{lang}-narration", "engine", "calls"),
    (BODY[4], 3.35, 27.5, "stage-{lang}-narration", None, None),
    (BODY[5], 0, 20, "timing-{lang}-narration", None, None),
)
CARDS = [(row[0], at) for row, at in zip(CHAPTERS, BODY)] + [(OUTRO, END)]


def sample(seconds):
    return round(seconds * SR)


def part(path, first, last):
    length = sample(last) - sample(first)
    with wave.open(str(path), "rb") as f:
        assert (f.getframerate(), f.getnchannels(), f.getsampwidth()) == (SR, 2, 2), path
        f.setpos(sample(first))
        pcm = np.frombuffer(f.readframes(length), dtype="<i2").reshape(-1, 2)
    assert len(pcm) == length, path
    return pcm.astype(np.float32) / 32768


def db(amp):
    return 20 * np.log10(max(1e-9, float(amp)))


def active_db(x):
    # Same 40 ms gated speech measurement as support.py.
    block = sample(0.040)
    channel = x[: len(x) // block * block, 0].reshape(-1, block)
    power = np.mean(channel**2, axis=1)
    return 10 * np.log10(power[power > power.max() * 0.017].mean())


def level_voice(x):
    # A 100 ms gap of digital silence separates independently recorded cues.
    # Apply constant gain per take, preserving natural breaths and phrase dynamics.
    active = np.flatnonzero(np.any(x != 0, axis=1))
    gaps = np.flatnonzero(np.diff(active) > sample(0.10))
    starts = np.r_[active[0], active[gaps + 1]]
    ends = np.r_[active[gaps], active[-1]] + 1
    for start, end in zip(starts, ends):
        cue = x[start:end]
        gain = min(ACTIVE_DB - active_db(cue), SPEECH_PEAK - db(np.abs(cue).max()))
        cue *= 10 ** (gain / 20)
    return len(starts)


def check_cards(x):
    for left, right in CARDS:
        assert not x[sample(left) : sample(right)].any(), (left, right)


def check_examples(stem, audio):
    """After the DR2 drive, only the two previews may use the calls stem."""
    last = sample(CHAPTERS[4][0])
    for at, key, seconds in extensions():
        if key not in CALL_EXAMPLES:
            continue
        left, right, *_ = CALL_EXAMPLES[key]
        a = sample(at + left)
        b = sample(at + (seconds if key == "mix" else right))
        if stem != "narration":
            assert not audio[last:a].any(), (stem, key)
        assert audio[a:b].any() == (stem == "calls"), (stem, key)
        last = b
    if stem != "narration":
        assert not audio[last:].any(), stem


def assemble(track, dest, lang=""):
    timeline = np.zeros((SAMPLES, 2), dtype=np.float32)
    count, prev = 0, 0
    for at, first, last, *stems in CUTS:
        name = stems[track]
        start = sample(at)
        end = start + sample(last) - sample(first)
        assert start >= prev and end <= SAMPLES
        prev = end
        if not name:
            continue
        base = PILOT if name.startswith("pilot/") else MEDIA
        path = base / (name.split("/")[-1].format(lang=lang) + ".wav")
        x = part(path, first, last)
        if track == 0:
            count += level_voice(x)
            print(f"{lang}  {at:6.2f}s  {path.name:<26} active {active_db(x):6.2f} dB")
        # The source stems already have editorial fades and engine ducking.
        # Taper only 8 ms at splice points to leave the timing of the calls intact.
        ramp = np.sin(np.linspace(0, np.pi / 2, sample(0.008), dtype=np.float32)) ** 2
        x[: len(ramp)] *= ramp[:, None]
        x[-len(ramp) :] *= ramp[::-1, None]
        timeline[start:end] = x
    assert prev == sample(CHAPTERS[6][0])
    for at, key, seconds in extensions():
        start = sample(at)
        assert start > prev
        prev = start + sample(seconds)
        if track == 0:
            voice_stem(key, lang, seconds)
            timeline[start:prev] = part(MEDIA / f"{key}-{lang}-narration.wav", 0, seconds)
        elif track == 2 and key in CALL_EXAMPLES:
            left, right, *_ = CALL_EXAMPLES[key]
            if key == "mix":
                # Play the same sample as the WPF waveform.
                clip = part(MEDIA / "switch-codrivers.wav", 21.25, 23.25)
                assert not clip[-sample(0.05) :].any()
                timeline[sample(at + left) : prev] = clip
            elif key == "studio":
                clip = pull(ROOT.parent / "ch05/downloaded-zh/3_left.ogg")
                assert 0 < len(clip) <= sample(right - left)
                gain = min(ACTIVE_DB - active_db(clip), SPEECH_PEAK - db(np.abs(clip).max()))
                put(timeline, clip, at + left, gain, 0.007, 0.016)
    assert prev == sample(OUTRO)
    check_cards(timeline)
    check_examples(("narration", "engine", "calls")[track], timeline)
    if track == 0:
        # Move the host greeting from the installer footage to the start of the film.
        offset = sample(BODY[0])
        target = sample(bridges.GREETING)
        length = sample(bridges.GREETING_LENGTH)
        timeline[target : target + length] = timeline[offset : offset + length]
        timeline[offset : offset + length] = 0

        def normalize(clip):
            gain = min(ACTIVE_DB - active_db(clip), SPEECH_PEAK - db(np.abs(clip).max()))
            clip *= 10 ** (gain / 20)

        bridges.insert(timeline, lang, normalize)
        expected = 17 + 4 + (5 if lang == "zh" else 4) + 1 + 6 + 5
        assert count == expected, (lang, count)
        assert db(np.abs(timeline).max()) <= SPEECH_PEAK + 0.002
        # The 9s pilot segment contains just the 'hearing two voices' question.
        assert not timeline[sample(BODY[3] + 10) : sample(BODY[3] + 16.79)].any()
        assert not timeline[sample(BODY[3] + 18.93) : sample(BODY[3] + 19)].any()
    out = MEDIA / f"guide-{dest}.wav"
    with wave.open(str(out), "wb") as f:
        f.setparams((2, 2, SR, 0, "NONE", "NONE"))
        f.writeframes(np.rint(timeline * 32768).astype("<i2").tobytes())
    with wave.open(str(out), "rb") as f:
        assert (f.getnframes(), f.getnchannels(), f.getframerate(), f.getsampwidth()) == (SAMPLES, 2, SR, 2)
    print(f"{out.name}  {SAMPLES} frames  peak {db(np.abs(timeline).max()):.2f} dBFS")
    return out


def check_mix(paths):
    cmd = [str(FFMPEG), "-v", "error", "-nostdin"]
    for path in paths:
        cmd.extend(["-i", str(path)])
    cmd.extend(["-filter_complex", "[0:a][1:a][2:a]" + MIX, "-f", "f32le", "-"])
    audio = np.frombuffer(subprocess.check_output(cmd), dtype="<f4").reshape(-1, 2)
    assert len(audio) == SAMPLES, len(audio)
    assert np.isfinite(audio).all() and np.abs(audio).max() < 0.841
    for left, right in CARDS:
        assert audio[sample(left) : sample(right)].any(), left
    print(
        f"Verified {paths[0].name} mix  {len(audio) / SR:.3f} seconds  peak {db(np.abs(audio).max()):.2f} dBFS"
    )


if __name__ == "__main__":
    engine = assemble(1, "engine")
    calls = assemble(2, "calls")
    for language in ("zh", "en"):
        narration = assemble(0, language + "-narration", language)
        check_mix((narration, engine, calls))
