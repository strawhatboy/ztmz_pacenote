"""Camera, pointer and caption-safe framing for the guide's full-window WPF captures."""

import subprocess as sp
from functools import lru_cache
from PIL import Image, ImageDraw

from footage import ff, probe
from support import video_options
from timeline import amber, bg

FPS = 60
SIZE = (1920, 1080)
DISPLAY = (1800, 774)
ORIGIN = (60, 143)
WIDE = (0.86, 700, 450)


def track(keys, t):
    """Smooth camera or cursor motion with stationary holds at each stop."""
    a, start = keys[0]
    for b, end in keys[1:]:
        if t < b:
            if start == end or t <= a:
                return start
            u = (t - a) / (b - a)
            u = u * u * (3 - 2 * u)
            return tuple(p + (q - p) * u for p, q in zip(start, end))
        a, start = b, end
    return start


def camera(z, cx, cy):
    # The camera may reach an edge of the window, never move beyond it.
    def fit(center, size, viewport):
        gap = (viewport - size * z) / 2
        return gap if gap >= 0 else max(2 * gap, min(0, viewport / 2 - z * center))

    return (z, fit(cx, 1400, DISPLAY[0]), fit(cy, 900, DISPLAY[1]))


def make_pointer():
    # Supersample the guide's pointer so the diagonal is clean at full HD.
    cursor = Image.new("RGBA", (176, 236))
    points = [(0, 0), (1, 42), (12, 32), (21, 51), (30, 47), (21, 28), (36, 28), (0, 0)]
    outline = [(4 * x + 16, 4 * y + 16) for x, y in points]
    draw = ImageDraw.Draw(cursor)
    draw.polygon(outline, fill="white")
    draw.line(outline, fill="#" + bg, width=12, joint="curve")
    return cursor.resize((44, 59), Image.Resampling.LANCZOS)


def renderer(still, cameras, events, highlights, mouse, clicks):
    """All camera and pointer positions are logical coordinates in a 1400 x 900 window."""
    pointer = make_pointer()

    @lru_cache(maxsize=1)
    def window(key, z, x, y):
        source = still(key)
        # The WPF host rendered each logical pixel at twice the resolution.
        left, top = max(0, round(x)), max(0, round(y))
        right = min(DISPLAY[0], round(x + 1400 * z))
        bottom = min(DISPLAY[1], round(y + 900 * z))
        size = right - left, bottom - top
        box = (
            max(0, 2 * (left - x) / z),
            max(0, 2 * (top - y) / z),
            min(2800, 2 * (right - x) / z),
            min(1800, 2 * (bottom - y) / z),
        )
        shot = source.resize(size, Image.Resampling.BICUBIC, box=box)
        mask = Image.new("L", size)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, size[0] - 1, size[1] - 1), radius=14, fill=255)
        screen = Image.new("RGB", SIZE, "#" + bg)
        screen.paste(shot, (left + ORIGIN[0], top + ORIGIN[1]), mask)
        return screen

    def frame(t):
        state = next(key for time, key in reversed(events) if t >= time)
        z, x, y = track(cameras, t)
        screen = window(state, z, x, y).copy()
        draw = ImageDraw.Draw(screen, "RGBA")

        def at(u, v):
            return round(ORIGIN[0] + x + u * z), round(ORIGIN[1] + y + v * z)

        for start, stop, (a, b, w, h) in highlights:
            if start <= t < stop:
                fade = min((t - start) / 0.11, (stop - t) / 0.11, 1)
                x1, y1 = at(a, b)
                x2, y2 = at(a + w, b + h)
                assert 10 <= x1 < x2 <= 1910 and 134 <= y1 < y2 <= 930, (t, state, a, b)
                for p, colour, alpha, line in [(10, bg, 165, 8), (9, amber, 255, 6)]:
                    draw.rounded_rectangle(
                        (x1 - p, y1 - p, x2 + p, y2 + p),
                        radius=14,
                        outline=f"#{colour}{round(alpha * fade):02x}",
                        width=line,
                    )
        u, v = at(*track(mouse, t))
        for click in clicks:
            if click - 0.10 < t < click + 0.33:
                progress = (t - click + 0.10) / 0.43
                r = round(26 + 21 * progress)
                fade = min(progress * 5, 1 - progress)
                draw.ellipse(
                    (u - r, v - r, u + r, v + r), outline=f"#{amber}{round(255 * fade):02x}", width=6
                )
        screen.paste(pointer, (u - 4, v - 4), pointer)
        return screen

    return frame


def encode(dest, frame, frame_count, overlay):
    target = dest.with_suffix(".pending.mp4")
    cmd = [
        ff,
        "-v",
        "error",
        "-y",
        "-f",
        "rawvideo",
        "-pix_fmt",
        "rgb24",
        "-s",
        "1920x1080",
        "-r",
        FPS,
        "-i",
        "-",
        "-filter_threads",
        2,
        "-vf",
        f"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass={overlay}",
        "-frames:v",
        frame_count,
        *video_options,
        target,
    ]
    with sp.Popen(list(map(str, cmd)), stdin=sp.PIPE) as encoder:
        for i in range(frame_count):
            if not i % (FPS * 6):
                print(dest.name, i // FPS, flush=True)
            encoder.stdin.write(frame(i / FPS).tobytes())
        encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError(f"Failed to encode {dest}")
    result = probe(target)
    assert (result["width"], result["height"]) == SIZE
    assert result["r_frame_rate"] == "60/1" and int(result["nb_frames"]) == frame_count
    target.replace(dest)
    print(dest, result["duration"], flush=True)
