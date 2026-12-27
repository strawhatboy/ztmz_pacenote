"""Chapter 09. Show and hide the Car Damage dashboard using real WPF UI captures."""

import os
import sys
from pathlib import Path

folder = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(folder.parent))
from effects.render import badge, movie, upper_note
from mix.render import (
    WINDOW,
    fade,
    glide,
    map_time,
    mark,
    sequence,
    zoom,
)

os.chdir(folder)


def labels(zh):
    def t(c, e):
        return c if zh else e

    lines = []
    badge(lines, 0, 4.27, "01", t("主页   /   游戏悬浮仪表盘", "Home   /   Overlay HUD"))
    badge(lines, 4.34, 7.38, "02", t("游戏仪表盘", "In-game display"))
    badge(lines, 7.46, 10.37, "03", t("选择仪表盘", "Choose a dashboard"))
    badge(lines, 10.48, 14.12, "04", t("在游戏中显示", "Show in game"))
    badge(lines, 14.19, 17.76, "05", t("隐藏仪表盘", "Hide dashboard"))
    badge(lines, 17.87, 22.10, "06", t("蓝色表示已选中", "Blue means selected"))
    upper_note(lines, 10.76, 14.11, t("显示器图标", "Monitor icon"))
    upper_note(lines, 14.22, 17.78, t("带斜线的眼睛", "Crossed-out eye"))
    return lines


def camera(lang):
    source = sequence(lang, "12-begin")
    shift = 0 if lang == "zh" else 25
    # Cut directly between complete WPF pages, omitting the unloaded panel at 5.2 s.
    home = [(0, 0), (4.32, 3.50), (7.39, 5.18)]
    controls = [(7.40, 5.54), (10.44, 9.30), (14.16, 13.20), (17.81, 17.00)]

    hud = (0, 229, 643)
    dashboard = (95, 95, 1075)
    buttons = (754, 205, 414)

    def frame(t):
        if t < 7.40:
            x, y, w = glide(t, .56, 2.02, WINDOW, hud)
            path = source(map_time(t, home))
        else:
            if t < 10.70:
                x, y, w = glide(t, 7.78, 9.40, WINDOW, dashboard)
            elif t < 19.4:
                x, y, w = glide(t, 10.70, 11.89, dashboard, buttons)
            else:
                x, y, w = glide(t, 19.4, 21.47, buttons, dashboard)
            path = source(map_time(t, controls))
        im = zoom(path, x, y, w).copy()
        scale = 1920 / w

        def box(l, top, r, bottom):
            return (
                round((l - x) * scale),
                round((top - y) * scale),
                round((r - x) * scale),
                round((bottom - y) * scale),
            )

        if t < 7.40:
            mark(im, box(120 + shift, 380, 581 + shift, 445), fade(t, 0.75, 4.27, 0.19))
            mark(im, box(491 + shift, 395, 547 + shift, 431), fade(t, 2.13, 4.27, 0.20), True)
            mark(im, box(3, 407, 76 + shift, 469), fade(t, 4.39, 7.39, 0.21))
        elif t < 11.42:
            mark(im, box(118 + shift, 279, 1141, 347), fade(t, 9.59, 11.13, 0.18))
        else:
            show, hide = box(1005, 293, 1044, 333), box(973, 293, 1012, 333)
            mark(im, show, fade(t, 11.69, 13.03, 0.13))
            mark(im, show, fade(t, 13.06, 14.12, 0.12), True)
            mark(im, hide, fade(t, 14.23, 16.20, 0.15))
            mark(im, hide, fade(t, 16.24, 21.87, 0.13), True)
        return im

    return frame


if __name__ == "__main__":
    for lang in sys.argv[1:] or ("zh", "en"):
        movie(f"../media/guide-{lang}-hud.mp4", 22, camera(lang), labels(lang == "zh"))
