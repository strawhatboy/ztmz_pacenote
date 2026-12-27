"""Chapter 08. Reframe original WPF video and label the two Home effects."""

import os
import subprocess as sp
import sys
import tempfile
from pathlib import Path


folder = Path(__file__).resolve().parent
sys.path.insert(0, str(folder.parent))
sys.dont_write_bytecode = True
from mix.render import (
    amber,
    bg,
    direction,
    ease,
    glide,
    fade,
    ff,
    hdr,
    layer,
    mark,
    WINDOW,
    sea,
    sequence,
    white,
    width,
    zoom,
)

os.chdir(folder)


def badge(lines, a, b, n, label):
    entries, rect, txt, _ = layer(a, b)
    w = width(label, 43) + 60
    rect(60, 49, w + 76, 73)
    rect(60, 49, 76, 73, amber, "00", 1)
    txt(98, 84, n, 45, bg)
    txt(136 + w / 2, 84, label, 43)
    lines.extend(entries)


def upper_note(lines, a, b, label):
    entries, rect, txt, _ = layer(a, b)
    w = width(label, 43) + 78
    x = 1860 - w
    rect(x, 49, w, 73, bg, "0B")
    rect(x, 49, 7, 73, sea, "00", 1)
    txt(x + w / 2 + 4, 84, label, 43, white)
    lines.extend(entries)


def movie(output, seconds, frame, lines):
    """Render an RGB camera track with the same timed guide layer as the other chapters."""
    with tempfile.NamedTemporaryFile(
        "w", encoding="utf-8-sig", suffix=".ass", dir=".", delete=False
    ) as ass:
        ass.write(hdr + "".join(lines))
    path = Path(ass.name)
    try:
        args = [
            ff,
            "-y",
            "-loglevel",
            "error",
            "-nostdin",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-s",
            "1920x1080",
            "-framerate",
            "60",
            "-i",
            "-",
            "-vf",
            f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={path.name}",
            "-c:v",
            "libx264",
            "-threads",
            "4",
            "-preset",
            "veryfast",
            "-crf",
            "15",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-colorspace",
            "bt709",
            "-movflags",
            "+faststart",
            "-an",
            output,
        ]
        with sp.Popen(args, stdin=sp.PIPE) as pipeline:
            for n in range(60 * seconds):
                pipeline.stdin.write(frame(n / 60).tobytes())
        if pipeline.returncode:
            raise sp.CalledProcessError(pipeline.returncode, args)
    finally:
        path.unlink(missing_ok=True)


def labels(zh):
    def t(c, e):
        return c if zh else e

    lines = []
    badge(lines, 0, 10.14, "01", t("首页   /   语音间紧凑程度", "Home   /   Voice Compactness"))
    upper_note(lines, 1.85, 4.67, t("范围   0 – 9", "Range   0 – 9"))
    upper_note(lines, 4.71, 7.41, t("停顿更短  →", "Shorter pauses  →"))
    upper_note(lines, 7.45, 10.11, t("←  停顿更长", "←  Longer pauses"))
    badge(lines, 10.23, 20.10, "02", t("对讲机特效", "Intercom Effect"))
    upper_note(lines, 11.05, 12.44, t("范围   0 – 100", "Range   0 – 100"))
    upper_note(lines, 12.48, 15.53, t("向右增强   /   100 最强  →", "Stronger effect   /   100 max  →"))
    upper_note(lines, 15.58, 20.10, t("←  调到 0 关闭特效", "←  Set to 0 for original sound"))
    return lines


def camera(lang):
    zh = lang == "zh"
    source = sequence(lang, "return")(9.63)
    left = 608 if zh else 632
    readout = 808 if zh else 833
    x0 = 574 if zh else 596
    compactness = (x0, 285, 1168-x0)
    intercom = (x0, 325, 1168-x0)
    wider = (x0-112, 267, 1280-x0)

    def frame(t):
        if t < 10.18:
            view = glide(t, .65, 2.18, WINDOW, compactness)
        elif t < 18.55:
            view = glide(t, 10.18, 11.32, compactness, intercom)
        else:
            view = glide(t, 18.55, 19.93, intercom, wider)
        x, y, w = view
        im = zoom(source, x, y, w).copy()
        z = 1920 / w
        center = 453 + 40 * ease(t, 10.18, 11.32)

        def box(a, b, height):
            return (round((a-x)*z), round((center-y-height)*z), round((b-x)*z), round((center-y+height)*z))

        mark(im, box(left+1, 1130, 19), fade(t, 1.16, 19.98))
        # Keep directions beside their actual tracks. Never put the arrows over
        # the thumb or change an on-screen readout to suggest an unrecorded drag.
        for start, stop, right in ((4.71,7.41,True), (7.45,10.11,False),
                                   (12.48,15.53,True), (15.58,18.43,False)):
            if start <= t < stop:
                a, _, b, y0 = box(859 if zh else 884, 1114, 12)
                direction(im, a if right else b, b if right else a, y0,
                          ease(t,start+.05,start+1.32), amber if right else sea)
        mark(im, box(readout-15, readout+15, 13), fade(t,16.9,19.95,.24), True)
        return im

    return frame


if __name__ == "__main__":
    for lang in sys.argv[1:] or ("zh", "en"):
        movie(f"../media/guide-{lang}-effects.mp4", 20, camera(lang), labels(lang == "zh"))
