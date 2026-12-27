"""Rebuild the DR2 two-co-driver pilot from the three original OBS recordings."""

import os, subprocess as sp, wave, array
from pathlib import Path

os.chdir(Path(__file__).parent)
ff = str(Path("../ffmpeg-verify/ffmpeg/bin/ffmpeg.exe").resolve())
out = Path("media")
out.mkdir(exist_ok=True)
recordings = Path(os.environ.get("ZTMZ_OBS_DIR", "../recordings"))
before, menu, after = [str(recordings / f"2026-12-27 {t}.mp4") for t in ["12-39-17", "12-42-55", "12-50-27"]]
rate = 48000
fps = 60


def run(*args):
    sp.run([ff, "-hide_banner", "-v", "error", "-nostdin", "-y", *map(str, args)], check=True)


def segments():
    # Keep both real-time game takes. Reframe the small window's side pillars, then
    # use two gentle punch-ins for the small menu labels and the speech control.
    full = "crop=2400:1350:80:44"
    selects = "crop=1920:1080:80:84"
    focus = "crop=1824:1026:80:212"
    shots = [
        (before, 68.9, 400, full),
        (before, 68.9 + 400 / 60, 140, full),
        (menu, 39.55, 126, selects),
        (menu, 53.35, 126, selects),
        (menu, 72.40, 120, full),
        (menu, 93.26, 186, focus),
        (menu, 152.10, 198, full),
        (after, 33.92, 480, full),
    ]
    names = []
    for n, (source, at, frames, zoom) in enumerate(shots, 1):
        target = out / f"{n:02}.mp4"
        names.append("file '" + target.as_posix() + "'")
        if target.exists() and target.stat().st_size > 10000 and n != 6:
            continue
        print("Clip", n, flush=True)
        args = ["-threads", "5", "-ss", at, "-i", source]
        resize = zoom + ",scale=1920:1080:flags=lanczos,setsar=1,format=yuv420p"
        if n == 6:
            # Only time-compress the slider. Omit the wait between adjustments.
            args += [
                "-threads",
                "4",
                "-ss",
                "119.46",
                "-i",
                source,
                "-filter_complex",
                "[0:v]trim=end_frame=492,setpts=PTS-STARTPTS[a];"
                "[1:v]trim=end_frame=438,setpts=PTS-STARTPTS[b];"
                "[a][b]concat=n=2:v=1:a=0,select=not(mod(n\\,5)),setpts=N/(60*TB)," + resize + "[clip]",
                "-map",
                "[clip]",
            ]
        else:
            args += ["-vf", resize]
        run(
            *args,
            "-an",
            "-frames:v",
            frames,
            "-c:v",
            "libx264",
            "-crf",
            "15",
            "-threads",
            "6",
            "-preset",
            "veryfast",
            "-r",
            "60",
            "-colorspace",
            "bt709",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-movflags",
            "+faststart",
            target,
        )
    Path("clips.txt").write_text("\n".join(names) + "\n", encoding="utf-8")
    return sum(x[2] for x in shots) / 60


def decode(file, start, duration, track=0):
    return array.array(
        "h",
        sp.check_output(
            [
                ff,
                "-v",
                "error",
                "-ss",
                str(start),
                "-i",
                file,
                "-t",
                str(duration),
                "-map",
                f"0:a:{track}",
                "-vn",
                "-ac",
                "2",
                "-ar",
                str(rate),
                "-f",
                "s16le",
                "-",
            ]
        ),
    )


def mix(dest, samples, pos, db, fade_in, fade_out, duck=False):
    start = round(pos * rate) * 2
    mult = 10 ** (db / 20)
    for i, x in enumerate(samples):
        t = i / (2 * rate)
        gain = mult * min(1, t / fade_in, (len(samples) - i) / (2 * rate * fade_out))
        if duck:
            gain *= 10 ** (-13 * min(1, max(0, (t - 6.16) / 0.44)) / 20)
        if start + i < len(dest):
            dest[start + i] = max(-32767, min(32767, round(gain * x)))


def save(target, samples):
    with wave.open(str(out / target), "wb") as w:
        w.setparams((2, 2, rate, 0, "NONE", "NONE"))
        w.writeframes(samples.tobytes())


def stamp(x):
    m = round(x * 1000)
    return f"00:00:{m // 1000:02},{m % 1000:03}"


def sounds(duration):
    blank = array.array("h", [0]) * (round(duration * rate) * 2)
    for title, track, db in [("game", 1, 5.5), ("ztmz", 2, -2)]:
        buf = blank[:]
        mix(buf, decode(before, 68.90, 9, track), 0, db, 0.075, 0.30, True)
        mix(buf, decode(after, 33.92, 8, track), 21.60, db, 0.085, 0.45)
        save(title + ".wav", buf)
    for lang in ("zh", "en"):
        zh = lang == "zh"
        file = "../voice/07-" + ("Chinese" if zh else "English") + "-soft.wav"
        cuts = [0, 1.828, 3.526, 5.702, 6.48] if zh else [0, 1.954, 3.838, 6.544, 8.08]
        starts = [6.79, 10.48, 15.60, 20.42] if zh else [6.79, 10.42, 15.48, 19.92]
        lines = (
            [
                "听到两个人一起报路书了？",
                "打开游戏里的音频设置，",
                "把领航员音量调到零，保存。",
                "咱们再听一遍。",
            ]
            if zh
            else [
                "Hearing two co-drivers at once?",
                "Open the audio settings in the game.",
                "Set the co-driver volume to zero and save.",
                "Let’s hear that corner again.",
            ]
        )
        cues = [
            (
                0.14,
                6.39,
                "调整前   ·   游戏和 ZTMZ 同时报路书" if zh else "Before   ·   Game and ZTMZ voices together",
            ),
            (
                21.75,
                29.15,
                "调整后   ·   只听到 ZTMZ 领航员" if zh else "After   ·   Only the ZTMZ co-driver",
            ),
        ]
        buf = blank[:]
        for i, t in enumerate(starts):
            mix(buf, decode(file, cuts[i], cuts[i + 1] - cuts[i]), t, 3.6, 0.005, 0.008)
            cues.append((t, [8.93, 13.11, 19.64, 21.56][i], lines[i]))
        save("voice-" + lang + ".wav", buf)
        Path(lang + ".srt").write_text(
            "".join(
                f"{i}\n{stamp(a)} --> {stamp(b)}\n{line}\n\n"
                for i, (a, b, line) in enumerate(sorted(cues), 1)
            ),
            encoding="utf-8",
        )


if __name__ == "__main__":
    duration = segments()
    sounds(duration)
    print("Timeline duration", duration)
