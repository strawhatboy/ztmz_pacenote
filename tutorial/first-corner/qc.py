import json
import subprocess as sp
import sys

from footage import ff, fp, here

for lang in sys.argv[1:] or ["zh", "en"]:
    f = here / "export" / f"ZTMZ-First-Corner-{lang}.mp4"
    data = json.loads(
        sp.check_output([str(fp), "-v", "error", "-show_streams", "-show_chapters", "-of", "json", str(f)])
    )
    v, a = data["streams"][:2]
    print(
        lang,
        v["nb_frames"],
        v["duration"],
        v["avg_frame_rate"],
        a["duration"],
        [(ch["start_time"], ch["tags"]["title"]) for ch in data["chapters"]],
        flush=True,
    )
    assert (
        int(v["nb_frames"]) == 5616
        and abs(float(a["duration"]) - 93.60) < 0.05
        and len(data["chapters"]) == 6
    )
    times = [
        0.91,
        3.64,
        8.86,
        12.56,
        16.01,
        19.31,
        24.46,
        26.92,
        30.77,
        34.8,
        37.39,
        40.11,
        44.28,
        48.06,
        52.95,
        57.34,
        59.10,
        61.46,
        64.87,
        66.87,
        67.81,
        70.15,
        76.00,
        82.29,
        85.57,
        90.77,
        92.69,
    ]
    sel = "+".join("eq(n\\," + str(round(t * 60)) + ")" for t in times)
    t = sp.run(
        [
            str(ff),
            "-y",
            "-hide_banner",
            "-nostdin",
            "-xerror",
            "-threads",
            "6",
            "-i",
            str(f),
            "-map",
            "0:v:0",
            "-vf",
            f"select={sel},scale=480:270,tile=3x9",
            "-frames:v",
            "1",
            "-q:v",
            "2",
            f"{lang}-qc.jpg",
            "-map",
            "0:a:0",
            "-af",
            "ebur128=peak=true",
            "-f",
            "null",
            "-",
        ],
        stderr=sp.PIPE,
    )
    print(t.stderr.decode("utf-8", "replace")[-540:], flush=True)
    if t.returncode:
        raise RuntimeError("decode error")
