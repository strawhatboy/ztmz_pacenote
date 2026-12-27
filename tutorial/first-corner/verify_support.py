"""Validate exports, cut lengths and mixes against their editable audio tracks."""

import json
import subprocess

from footage import SR, base, ff, fp, np, probe, pull
from support import exports


def verify_export(episode, lang, title, duration, clips, caption_count, tracks):
    expected = duration * SR
    path = exports / (title + lang)
    media = path.with_suffix(".mp4")
    info = json.loads(
        subprocess.check_output([str(fp), "-v", "error", "-show_streams", "-of", "json", str(media)])
    )["streams"]
    video, sound = info
    assert (video["width"], video["height"], video["avg_frame_rate"]) == (1920, 1080, "60/1")
    assert (video["codec_name"], int(video["nb_frames"])) == ("h264", duration * 60)
    assert (sound["codec_name"], sound["channels"], int(sound["sample_rate"])) == ("aac", 2, SR)
    assert all(abs(float(stream["duration"]) - duration) < 0.001 for stream in info)
    for clip, count in clips:
        shot = probe(base / f"{episode}-{lang}-{clip}.mp4")
        assert int(shot["nb_frames"]) == count
    assert path.with_suffix(".srt").read_text(encoding="utf8").count("-->") == caption_count
    cover = probe(path.with_suffix(".jpg"))
    assert (cover["width"], cover["height"]) == (1920, 1080)

    stems = [pull(base / f"{episode}-{stem}.wav") for stem in tracks]
    assert all(track.shape == (expected, 2) for track in stems)
    reference = sum(stems)
    audio = pull(media)[:expected]
    snr = 10 * np.log10(np.mean(reference**2) / np.mean((reference - audio) ** 2))
    assert snr > 20 and abs(audio).max() < 0.99, (lang, snr, abs(audio).max())
    # Decode both streams in full and report broadcast loudness.
    result = subprocess.run(
        [
            str(ff),
            "-nostdin",
            "-hide_banner",
            "-nostats",
            "-xerror",
            "-threads",
            "5",
            "-i",
            str(media),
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
        lang, f"{snr:.1f} dB signal to noise", result.stderr.decode("utf8", "replace").split("Summary:")[-1]
    )
    return stems
