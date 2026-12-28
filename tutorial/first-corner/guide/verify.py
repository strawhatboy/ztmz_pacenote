"""Decode the guide, verify chapter boundaries, and check the final mix against the editable audio."""

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from footage import SR, base, ff, here, np, pull
from guide.render import CHAPTERS, END, LANGS, PREFIX, clips, exports
from guide.pacing import BODY, STARTS, OUTRO
from guide.sound import check_examples
from guide.music import RESTS


def verify(lang):
    film = exports / f"{PREFIX}{lang}.mp4"
    frame_total = round(END * 60)
    assert sum(n for _, n in clips(lang)) == frame_total

    # A small grayscale reference is enough to catch accidental slip frames, clipped
    # chapter transitions and dropped sections. Exclude the visible captions and final fade.
    def scan(args):
        raw = subprocess.check_output(
            [
                ff,
                "-nostdin",
                "-v",
                "error",
                "-xerror",
                "-threads",
                "5",
                *args,
                "-an",
                "-vf",
                "crop=1920:720:0:0,scale=48:18:flags=area,format=gray",
                "-fps_mode",
                "passthrough",
                "-f",
                "rawvideo",
                "-",
            ]
        )
        return np.frombuffer(raw, dtype=np.uint8).reshape(frame_total, 18, 48).astype(np.float32)

    picture = scan(["-i", film])
    source = scan(["-f", "concat", "-safe", "0", "-i", here / f"guide/work/{lang}.ffconcat"])
    error = abs(picture[:-18] - source[:-18]).mean(axis=(1, 2))
    assert error.max() < 2, (error.max(), error.argmax())
    print(lang, frame_total, "frames. Peak mean difference", round(float(error.max()), 3), flush=True)
    expected = round(END * SR)
    reference = np.zeros((expected, 2), dtype=np.float32)
    for stem in ("engine", "calls", lang + "-narration"):
        audio = pull(base / f"guide-{stem}.wav")
        assert audio.shape == reference.shape
        if stem == "engine":
            assert not np.any(audio[: round((BODY[3] + 10) * SR)])
        for start, stop in zip([*STARTS, OUTRO], [*BODY, END], strict=True):
            region = audio[round(start * SR) : round(stop * SR)]
            assert region.any() == stem.endswith("-narration"), (stem, start, stop)
        check_examples("narration" if stem.endswith("-narration") else stem, audio)
        reference += audio
    for start in [*BODY, *STARTS[1:], OUTRO]:
        cut = round(start * 60)
        # RGB compositing and a second YUV encode introduce a small luma bias.
        # Check the worst tile too, so a misplaced cursor or label can't hide in the mean.
        delta = abs(picture[cut] - picture[cut - 1])
        assert delta.mean() < 0.01 * 255 and delta.max() < 10, (start, delta.mean(), delta.max())
    music = pull(base / "guide-music.wav")
    assert music.shape == reference.shape
    for a, b in RESTS:
        assert not music[round(a * SR) : round(b * SR)].any(), (a, b)
    for start, *_ in CHAPTERS:
        assert abs(music[round(start * SR) : round((start + 2) * SR)]).max() > 0.01, start
    reference += music
    audio = pull(film)[:expected]
    snr = 10 * np.log10(np.mean(reference**2) / np.mean((reference - audio) ** 2))
    assert snr > 20 and abs(audio).max() < 0.99, (snr, abs(audio).max())
    result = subprocess.run(
        [
            ff,
            "-nostdin",
            "-hide_banner",
            "-nostats",
            "-xerror",
            "-i",
            film,
            "-vn",
            "-af",
            "ebur128=peak=true",
            "-f",
            "null",
            "-",
        ],
        check=True,
        stderr=subprocess.PIPE,
    )
    print(
        lang, f"{snr:.1f} dB SNR", result.stderr.decode("utf8", "replace").split("Summary:")[-1], flush=True
    )


if __name__ == "__main__":
    subprocess.run(["node", here / "test-player.cjs", "--media"], check=True)
    for lang in LANGS:
        verify(lang)
