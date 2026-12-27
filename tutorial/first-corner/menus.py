import os
from pathlib import Path

from footage import base, here, run

src = Path(os.environ.get("ZTMZ_DR2_EN_VIDEO", here.parent / "recordings/2021-08-03 16-20-29.mp4"))


def clip(n, ss, td, trim, frames, spd=1):
    # Hold the live selection for readability before the next page.
    run(
        "-ss",
        ss,
        "-threads",
        3,
        "-t",
        td,
        "-i",
        src,
        "-an",
        "-vf",
        f"crop={trim},scale=1920:1080:flags=lanczos,setsar=1,format=yuv420p,setpts=(PTS-STARTPTS)/{spd},fps=60,tpad=stop_mode=clone:stop_duration=4",
        "-frames:v",
        frames,
        "-c:v",
        "libx264",
        "-preset",
        "veryfast",
        "-threads",
        4,
        "-crf",
        14,
        "-colorspace",
        "bt709",
        "-color_primaries",
        "bt709",
        "-color_trc",
        "bt709",
        base / f"en-menu-{n}.mp4",
    )


if __name__ == "__main__":
    clip(1, 665.88, 0.35, "1440:810:172:78", 126)
    clip(2, 666.44, 0.82, "1440:810:172:78", 126)
    clip(3, 667.71, 1.57, "1600:900:182:80", 120)
    clip(4, 669.28, 3.17, "1600:900:182:80", 186, 1.11)
    clip(5, 672.65, 1.43, "1664:936:158:104", 117)
    clip(6, 674.65, 0.25, "1600:900:182:80", 81)
    run(
        *sum(
            [
                ["-ss", t, "-i", base / f"en-menu-{i}.mp4"]
                for i, t in enumerate((1.35, 1.55, 1.69, 2.99, 1.75, 0.5), 1)
            ],
            [],
        ),
        "-filter_complex",
        "".join(f"[{i}]scale=576:324[x{i}];" for i in range(6))
        + "".join(f"[x{i}]" for i in range(6))
        + "xstack=inputs=6:layout=0_0|576_0|0_324|576_324|0_648|576_648",
        "-frames:v",
        "1",
        "-q:v",
        2,
        "menu-en.jpg",
    )
