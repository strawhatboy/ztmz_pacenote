"""Extract the two camera shots from the user's second drive and the separate DR2 / co-driver tracks."""

from pathlib import Path
import sys, os, shutil, subprocess as sp, json, wave

here = Path(__file__).resolve().parent
os.chdir(here)
sys.path.insert(0, str(here.parent / "pilot-dr2/.deps"))
import numpy as np

ff = here.parent / "ffmpeg-verify/ffmpeg/bin/ffmpeg.exe"
fp = ff.with_name("ffprobe.exe")


def run(*args):
    sp.run([str(ff), "-nostdin", "-v", "error", "-y", *map(str, args)], check=True)


def probe(f):
    return json.loads(sp.check_output([str(fp), "-v", "error", "-show_streams", "-of", "json", str(f)]))[
        "streams"
    ][0]


def pull(f, t=0, dur=None, track=0):
    args = ["-ss", str(t), "-i", str(f)]
    if dur is not None:
        args += ["-t", str(dur)]
    y = sp.check_output(
        [
            str(ff),
            "-nostdin",
            "-v",
            "error",
            *args,
            "-map",
            f"0:a:{track}",
            "-vn",
            "-ar",
            "48000",
            "-ac",
            "2",
            "-f",
            "f32le",
            "-",
        ]
    )
    return np.frombuffer(y, dtype="<f4").reshape(-1, 2).copy()


def save(f, a):
    with wave.open(str(f), "wb") as w:
        w.setparams((2, 2, 48000, 0, "NONE", "NONE"))
        w.writeframes((np.clip(a, -1, 1) * 32767).round().astype("<i2").tobytes())


def put(track, part, at, gain=0, fade_in=0.01, fade_out=0.01):
    start = round(at * 48000)
    j = min(len(part), len(track) - start)
    times = np.arange(j, dtype=np.float32) / 48000
    envelope = np.clip(np.minimum(times / fade_in, (j / 48000 - times) / fade_out), 0, 1)
    track[start : start + j] += part[:j] * (envelope * 10 ** (gain / 20))[:, None]


base = here / "media"
base.mkdir(exist_ok=True)
raw = Path(os.environ.get("ZTMZ_OBS_DIR", here.parent / "recordings")) / "2026-12-27 12-50-27.mp4"
pilot = here.parent / "pilot-dr2/media"
# The game and ZTMZ microphone-free application tracks are separate in the OBS master.
START = 68.60
LENGTH = 93.60
SR = 48000
scene = [("hook", 37.87, 8.0, 0), ("stage", 21.90, 25.0, START)]


def shoots():
    for nm, s, d, t in scene:
        out = base / (nm + ".mp4")
        if out.exists() and out.stat().st_size > 100000:
            if int(probe(out)["nb_frames"]) == round(d * 60):
                continue
        run(
            "-threads",
            4,
            "-ss",
            s,
            "-i",
            raw,
            "-map",
            "0:v",
            "-an",
            "-vf",
            "crop=2400:1350:80:44,scale=1920:1080:flags=lanczos,setsar=1,format=yuv420p",
            "-frames:v",
            round(d * 60),
            "-c:v",
            "libx264",
            "-preset",
            "veryfast",
            "-crf",
            15,
            "-r",
            60,
            "-threads",
            5,
            "-colorspace",
            "bt709",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-movflags",
            "+faststart",
            out,
        )
        print(nm, probe(out)["nb_frames"], flush=True)
    for n in range(3, 8):
        shutil.copyfile(pilot / f"{n:02}.mp4", base / f"menu-{n - 2}.mp4")


def sounds():
    for filename, track, db in [("engine", 1, 5.1), ("calls", 2, -2.2)]:
        buf = np.zeros((round(LENGTH * SR), 2), dtype=np.float32)
        for nm, s, d, t in scene:
            x = pull(raw, s, d, track)
            seconds = np.arange(len(x), dtype=np.float32) / SR
            if nm == "stage":
                if track == 2:
                    # Leave the spoken instructions clear until the final countdown beat.
                    x[seconds < 4.17] = 0
                else:
                    x *= np.power(10, (-11 * np.clip((4.6 - seconds) / 0.75, 0, 1)) / 20)[:, None]
            # The first word of the opening call starts within a few frames of the cut.
            put(buf, x, t, db, 0.009 if track == 2 else 0.08, 0.36 if nm == "hook" else 0.65)
        print(filename, "peak", np.abs(buf).max(), flush=True)
        save(base / (filename + ".wav"), buf)


if __name__ == "__main__":
    shoots()
    sounds()
