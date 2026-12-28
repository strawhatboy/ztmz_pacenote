"""Original instrumental score for the bilingual guide. Run after guide/sound.py.

The two editions share a tempo map, arrangement and mix. Everything from the
hammer attack to the room response is synthesized locally. Speech files supply
only a level envelope, never samples for the music track.
"""

import math
import sys
import wave
from functools import lru_cache
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT.parent / "pilot-dr2/.deps"))
import numpy as np
from guide.pacing import BODY, END, OUTRO, STARTS

SR = 48000
RATE = 120  # Two gain measurements per picture frame, even for single-frame trims.
LENGTH = END
FRAMES = round(LENGTH * SR)
TAU = 2 * np.pi
MEDIA = ROOT / "media"

# These cues belong to the actions in each window, independent of how long the
# narrator takes to introduce the topic. The game audio runs through the cut.
RESTS = [
    (BODY[0] + 31.2, BODY[0] + 37.12),
    (BODY[1] + 18.22, BODY[1] + 20.62),
    (BODY[2] + 9.90, BODY[2] + 12.20),  # The first playback test is intentionally silent.
    (BODY[2] + 17.96, BODY[2] + 20.57),
    (BODY[3] + 10, STARTS[4]),
    (BODY[6] + 18, BODY[6] + 19.87),
    (BODY[12] + 31.40, BODY[12] + 32.75),
]

# Bass, close electric piano voicing, five upper-register colours.
CHORD = {
    "c": (37, (52, 59, 63, 68), (71, 76, 75, 68, 73)),  # C#m9
    "a": (33, (52, 59, 61, 68), (73, 76, 71, 68, 80)),  # A major 9
    "g": (32, (52, 59, 64, 66), (71, 76, 78, 68, 73)),  # E/G#
    "b": (35, (54, 57, 64, 66), (71, 78, 76, 69, 73)),  # B7sus
    "f": (30, (52, 57, 61, 68), (73, 76, 69, 68, 78)),  # F#m9
    "e": (40, (56, 59, 61, 66), (76, 78, 71, 68, 73)),  # E6/9
    "d": (38, (54, 57, 61, 64), (69, 73, 76, 66, 78)),  # D major 9
    "h": (35, (54, 59, 63, 68), (75, 78, 71, 68, 80)),  # B6
    "s": (37, (54, 59, 64, 68), (76, 78, 71, 68, 73)),
}

# Harmony, extra bars available under the spoken introduction, arrangement intensity.
ARRANGEMENT = (
    ("cgaf cgae afgb cah", "aefbcaeh", 3),
    ("eagb acfb e", "gbcf", 2),
    ("fagd faeh a", "gceb", 1),
    ("csab c", "fagb", 3),
    ("aegb fagh acgb", "cfgh", 1),
    ("cfag bach ab", "ageb", 2),
    ("egaf daeh e", "acfb", 1),
    ("agcb egfa dh", "cefb", 2),
    ("ceba csab fgh", "afgb", 3),
    ("agfc afgh egab caeh fdac fbgh ccsa gbh", "cefb", 2),
    ("efag cbag fdab gh", "gabc", 1),
    ("ccag fbea dcab ghcs faeg bghc eagb", "afgh", 3),
    ("afeg bcae fdag ceh", "gbce", 2),
)


def sections():
    """Fit whole bars to the narration while keeping the pulse near 108 bpm."""
    # The failed preview in chapter 3 is a pause, the successful one ends the phrase.
    ends = {0: RESTS[0], 1: RESTS[1], 2: RESTS[3], 3: RESTS[4], 6: RESTS[5], 12: RESTS[6]}
    for i, (changes, extra, intensity) in enumerate(ARRANGEMENT):
        start = STARTS[i]
        end = ends[i][0] if i in ends else STARTS[i + 1]
        bars = changes.replace(" ", "")
        count = max(0, round((end - start) * 108 / 240) - len(bars))
        assert count <= len(extra), (i, count)
        lead = extra[:count]
        yield start, end, bars[:1] + lead + bars[1:], intensity

    # The preview of the author's own voice splits the last lesson. Finish the
    # lesson in tempo, then take the percussion out for the spoken farewell.
    yield RESTS[-1][1] + 0.02, OUTRO, "caefagbhe", 2
    bars = max(1, round((END - OUTRO) * 108 / 240))
    yield OUTRO, END, "cfgahe"[-bars:], 1


SECTIONS = tuple(sections())


def timebase(length):
    return np.arange(round(length * SR)) / SR


def noise(rng, seconds, lo, hi):
    """A soft, band-limited noise source with broad filter slopes."""
    n = round(seconds * SR)
    freq = np.fft.rfftfreq(n, 1 / SR)
    curve = (1 - np.exp(-((freq / lo) ** 2))) * np.exp(-((freq / hi) ** 2))
    y = np.fft.irfft(np.fft.rfft(rng.normal(size=n)) * curve, n=n)
    return y / y.std()


def envelope(t, attack, decay):
    return (1 - np.exp(-t / attack)) * np.exp(-t / decay)


@lru_cache(maxsize=420)
def instrument(voice, key, ms):
    rng = np.random.default_rng(7041 + key + ms)
    length = ms / 1000
    t = timebase(length)
    pitch = 440 * 2 ** ((key - 69) / 12)
    w = TAU * pitch * t
    if voice == "felt":
        bell = 1.08 * np.sin(w * 2.004) * np.exp(-t / 0.15)
        y = np.sin(w + bell) + 0.24 * np.sin(2.001 * w) * np.exp(-t / 0.6)
        y += 0.30 * np.sin(w * 0.998) + 0.08 * np.sin(3.009 * w) * np.exp(-t / 0.19)
        y *= envelope(t, 0.007, 0.66)
        y += 0.014 * noise(rng, length, 340, 2400) * envelope(t, 0.002, 0.029)
    elif voice == "pluck":
        # A short, muted tine with a very gentle upward pitch recovery.
        edge = w - 0.19 * (1 - np.exp(-t / 0.022))
        y = np.sin(edge + 0.58 * np.exp(-t / 0.067) * np.sin(edge * 1.997))
        y += 0.36 * np.sin(w * 1.003) + 0.23 * np.sin(2.008 * edge) * np.exp(-t / 0.088)
        y *= envelope(t, 0.003, 0.175)
    elif voice == "pad":
        wobble = 0.49 * np.sin(TAU * 0.51 * t + key)
        y = 0.6 * np.sin(w + wobble) + 0.46 * np.sin(0.996 * w + 0.72)
        y += 0.41 * np.sin(1.004 * w - 0.57) + 0.128 * np.sin(2.002 * w + wobble)
        y *= envelope(t, 0.31, 5)
    elif voice == "bass":
        y = np.sin(w) + 0.33 * np.sin(2 * w) + 0.12 * np.sin(3 * w) + 0.04 * np.sin(5 * w)
        y = np.tanh(1.38 * y) * envelope(t, 0.014, 0.6)
    elif voice == "kick":
        y = np.sin(TAU * (51 * t + 2.76 * (1 - np.exp(-t / 0.024))))
        y = np.tanh(y * 1.32) * envelope(t, 0.002, 0.095)
        y += 0.04 * noise(rng, length, 460, 1600) * envelope(t, 0.001, 0.011)
    elif voice == "brush":
        y = noise(rng, length, 2600, 6500) * envelope(t, 0.011, 0.037)
    elif voice == "rim":
        body = 0.55 * np.sin(224 * TAU * t) + 0.32 * np.sin(405 * TAU * t)
        y = body * envelope(t, 0.003, 0.057)
        y += noise(rng, length, 750, 3400) * envelope(t, 0.003, 0.045)
        y += 0.36 * noise(rng, length, 420, 1400) * envelope(t, 0.018, 0.115)
    else:
        raise ValueError(voice)
    release = 0.94 if voice == "pad" else min(0.083, length * 0.32)
    y *= np.sin(np.clip((length - t) / release, 0, 1) * np.pi / 2) ** 2
    return y.astype("f")


def compose():
    rng = np.random.default_rng(703271)
    song = np.zeros((FRAMES + 5 * SR, 2), "f")
    send = np.zeros_like(song)

    def add(voice, key, start, seconds, gain, pan=0):
        i = round(max(0, start) * SR)
        wav = instrument(voice, key, round(seconds * 1000))
        for ch, side in enumerate((-1, 1)):
            event = wav * (gain * math.sqrt(1 + side * pan))
            song[i : i + len(wav), ch] += event
            if voice in ("pluck", "felt", "rim"):
                send[i : i + len(wav), ch] += event * (0.34 if voice == "rim" else 1)

    for index, (start, end, bars, intensity) in enumerate(SECTIONS):
        beat = (end - start) / (4 * len(bars))
        coda = start == OUTRO
        if index and not coda and SECTIONS[index - 1][1] == start:
            # A reverse air brush into the next downbeat.
            i = round((start - 0.83) * SR)
            for ch in [0, 1]:
                swish = noise(rng, 0.97, 610, 3100)
                swish *= np.interp(timebase(0.97), [0, 0.56, 0.81, 0.97], [0, 0.006, 0.021, 0])
                song[i : i + len(swish), ch] += swish
        for bar, harmony in enumerate(bars):
            bass, voicing, colour = CHORD[harmony]
            time = start + 4 * beat * bar
            entry = bar == 0
            endbar = bar == len(bars) - 1
            last = endbar and coda
            # Carry the previous topic into the new one on the keys. The beat
            # fills back in once the narrator reaches the first instruction.
            lead = index < len(BODY) and time + 0.5 * beat < BODY[index]
            theme = entry and index in (0, 3, 6, 9, 11)
            energy = intensity
            if bar >= 4 and (bar // 4 + index) % 4 == 2:
                energy = 1
            if not endbar and (bar + index) % 8 in (6, 7):
                energy = min(3, energy + 1)
            if lead and index:
                energy = min(energy, 1)
            if coda or (endbar and (end == OUTRO or any(end == a for a, _ in RESTS))):
                energy = 0
            for j, pitch in enumerate(voicing):
                phase = time + j * rng.uniform(0.007, 0.016)
                pan = (-0.42, 0.29, -0.22, 0.49)[j] * (-1) ** (index + bar // 4)
                add("pad", pitch, phase, 4 * beat + 1.01, (0.049 if energy >= 2 else 0.066), pan)
                if entry or last or harmony != bars[bar - 1]:
                    add(
                        "felt",
                        pitch,
                        phase + (0.05 if bar % 2 else 0),
                        2.15,
                        (0.12 if theme else 0.081) * rng.uniform(0.86, 1.15),
                        pan * 0.68,
                    )
                if energy > 1 and bar % 4 in (1, 2) and j > 0:
                    add("felt", pitch, phase + 2.52 * beat, 0.84, 0.052, -pan)

            # Reprise the opening gesture only at the larger changes of topic.
            if theme:
                notes = [(0, 1), (0.748, 2), (1.51, 4), (2.76, 0)]
            elif last:
                notes = [(0, 0)]
            elif coda or not energy:
                notes = []
            elif entry:
                notes = [(0.5, 2), (2.76, 0)]
            elif bar % 4 == 3:
                notes = [(1.52, 3), (2.23, 2), (2.75, 1)]
            elif bar % 4 == 0:
                notes = [(0.52, 0), (1.52, 3), (3.01, 2)]
            elif bar % 4 == 2:
                notes = [(1.02, 2), (2.53, 0)]
            else:
                notes = []
            for j, (step, degree) in enumerate(notes):
                key = colour[degree]
                if not entry and (index + bar // 4) % 3 == 1:
                    key -= 12
                amp = (0.142 if theme or last else 0.079) * (1 - 0.09 * j)
                add("pluck", key, time + step * beat, 1.09, amp, (-1) ** j * 0.25)
                add("felt", key - 12, time + step * beat + 0.014, 1.22, amp * 0.61, 0.19)
            if energy >= 2:
                for j, step in enumerate([0.51, 1.26, 1.52, 2.51, 3.53]):
                    if (j == 1 and energy != 3) or (j == 3 and bar % 2):
                        continue
                    key = voicing[(j + bar // 2 + index) % 4]
                    add("pluck", key, time + beat * step, 0.33, rng.uniform(0.036, 0.056), (-1) ** j * 0.47)

            # Leave space between the kick and the round bass attack.
            add("bass", bass, time + 0.061, beat * (2.7 if energy < 2 else 1.26), 0.21)
            if not energy:
                continue
            add("bass", bass, time + 2.12 * beat, beat * 1.36, 0.16)
            if energy >= 2:
                add("bass", bass + 12, time + 1.52 * beat, beat * 0.43, 0.115)
                if bar % 2:
                    add("bass", bass + 7, time + 3.57 * beat, beat * 0.37, 0.11)
            kicks = [0, 2] if energy == 2 else [0, 1.5, 2.74] if energy == 3 else [0]
            if energy == 3 and bar % 2:
                kicks = [0, 2, 3.5]
            for j, step in enumerate(kicks):
                add("kick", 0, time + step * beat, 0.51, 0.37 if not j else 0.30)
            for step in [1, 3] if energy > 1 else [2]:
                add(
                    "rim",
                    int(rng.integers(0, 14)),
                    time + step * beat + 0.012,
                    0.48,
                    rng.uniform(0.054, 0.072),
                    -0.08,
                )
            if energy >= 2 or bar % 2:
                for j in range(8):
                    step = j * 0.5 + rng.uniform(0.002, 0.028)
                    gain = 0.042 if j % 2 else 0.017
                    if energy == 1:
                        gain *= 0.54
                    add(
                        "brush",
                        int(rng.integers(0, 14)),
                        time + step * beat,
                        0.23,
                        gain * rng.uniform(0.73, 1.15),
                        (0.25, -0.41, 0.36, -0.16)[j % 4],
                    )
    # Wide tape-style taps and a short diffuse stereo room on the keys.
    for ch in [0, 1]:
        for step, gain in [(0.412, 0.20), (0.828, 0.092), (1.25, 0.043)]:
            lag = round((step + 0.008 * ch) * SR)
            song[lag:, ch] += send[:-lag, 1 - ch] * gain
        size = 131072
        room = noise(rng, 1.43, 260, 3200) * envelope(timebase(1.43), 0.017, 0.285)
        ir = np.fft.rfft(room / np.linalg.norm(room), size)
        block = size - len(room)
        for i in range(0, FRAMES, block):
            wet = np.fft.irfft(np.fft.rfft(send[i : i + block, ch], size) * ir)
            song[i : i + size, ch] += wet * 0.235
    return song[:FRAMES]


def music_gain(score):
    hop = SR // RATE
    clock = np.arange(FRAMES // hop) / RATE
    speech = np.zeros(len(clock), bool)
    for lang in ("zh", "en"):
        with wave.open(str(MEDIA / f"guide-{lang}-narration.wav"), "rb") as f:
            assert f.getnframes() == FRAMES and f.getframerate() == SR and f.getnchannels() == 2
            pcm = np.frombuffer(f.readframes(FRAMES), "<i2").reshape(-1, hop * 2)
            speech |= np.max(np.abs(pcm), axis=1) > 65

    def smooth(values, seconds):
        window = np.hanning(round(seconds * RATE) + 1)
        return np.convolve(values, window / window.sum(), mode="same")

    # Slow level ride, then a shared pre-duck. Bridge short gaps between words.
    power = np.mean(score.reshape(-1, hop * 2) ** 2, axis=1)
    reference = np.maximum(smooth(power, 6.4), 0.011)
    held = np.convolve(speech.astype(float), np.ones(round(0.83 * RATE)), mode="same") > 0
    voice = np.clip(smooth(held, 0.87), 0, 1)
    level = -22.3 - 6.1 * voice
    # Keep the music under the spoken handoff even across a short breath.
    bridges = np.zeros(len(clock))
    for start, body in zip(STARTS, BODY):
        bridges[(clock >= start) & (clock < body)] = 1
    bridges[clock >= OUTRO] = 1
    level -= 1.3 * voice * smooth(bridges, 0.75)
    lift = np.interp(clock, [0, 1.0, 1.86, LENGTH - 2.5, LENGTH - 1.2], [1.6, 1.6, 0, 0, 2.2])
    level += lift * (1 - voice)
    gain = 10 ** (level / 20) / np.sqrt(reference)
    for a, b in RESTS:
        gain *= np.interp(clock, [a - 0.87, a - 0.05, b + 0.035, b + 0.38], [1, 0, 0, 1])
    gain *= np.interp(clock, [0, 0.008, LENGTH - 1.13, LENGTH - 0.07], [0, 1, 1, 0])
    for i in range(0, len(score), SR):
        t = np.arange(i, min(i + SR, FRAMES)) / SR
        score[i : i + SR] *= np.interp(t, clock, gain)[:, None]
    for a, b in RESTS:
        assert not score[round(a * SR) : round(b * SR)].any()


def main():
    score = compose()
    music_gain(score)
    score[:] = 0.48 * np.tanh(score / 0.48)
    peak = float(abs(score).max())
    assert 0.05 < peak < 0.65, peak
    dest = MEDIA / "guide-music.wav"
    with wave.open(str(dest), "wb") as out:
        out.setparams((2, 2, SR, 0, "NONE", "NONE"))
        for i in range(0, len(score), SR):
            out.writeframesraw(np.rint(score[i : i + SR] * 32768).astype("<i2").tobytes())
    print(dest, FRAMES, "frames", round(20 * math.log10(peak), 2), "dBFS peak")


if __name__ == "__main__":
    main()
