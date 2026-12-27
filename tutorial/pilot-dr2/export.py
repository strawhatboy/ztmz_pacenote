"""Produce clean-language preview masters with localized, timed control callouts."""

from cut import Path, run
from PIL import ImageFont

header = """[Script Info]
ScriptType: v4.00+
PlayResX: 1920
PlayResY: 1080
ScaledBorderAndShadow: yes
WrapStyle: 2
YCbCr Matrix: TV.709

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Tag,Microsoft YaHei,56,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,0,0,5,0,0,0,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""


def sec(t):
    return f"0:00:{t:05.2f}"


def color(rgb):
    return rgb[4:] + rgb[2:4] + rgb[:2]


white = "FFFFFF"
bg = "0C1720"
amber = "FFCC45"
red = "FF705D"
mint = "52E6BE"
font = ImageFont.truetype("C:/Windows/Fonts/msyhbd.ttc", 100)


def labels(lang):
    cn = lang == "zh"
    lines = []

    def event(a, b, style, text, layer=2):
        lines.append(f"Dialogue: {layer},{sec(a)},{sec(b)},Tag,,0,0,0,,{{{style}}}{text}\n")

    def box(a, b, x, y, w, h, c=bg, alpha="14", layer=0):
        tags = rf"\an7\pos({x},{y})\1c&H{color(c)}&\alpha&H{alpha}&\fad(80,70)\p1"
        event(a, b, tags, f"m 0 0 l {w} 0 {w} {h} 0 {h} 0 0", layer)

    def text(a, b, x, y, s, size=54, c=white):
        event(a, b, rf"\an5\pos({x},{y})\fs{size}\1c&H{color(c)}&\fad(80,70)", s)

    def frame(a, b, x, y, w, h):
        for xx, yy, ww, hh in [(x, y, w, 5), (x, y + h - 5, w, 5), (x, y, 5, h), (x + w - 5, y, 5, h)]:
            box(a, b, xx, yy, ww, hh, amber, "00", 1)

    def badge(a, b, flag, caption, c, w):
        x, y = 68, 66
        box(a, b, x, y, w, 82)
        box(a, b, x, y, 158, 82, c, "00", 1)
        text(a, b, x + 79, y + 40, flag, 48 if cn else 43, bg)
        text(a, b, x + 158 + (w - 158) // 2, y + 40, caption, 47)

    badge(
        0.10,
        6.48,
        "调整前" if cn else "BEFORE",
        "游戏和 ZTMZ 同时报路书" if cn else "Game + ZTMZ",
        red,
        666 if cn else 498,
    )
    badge(
        21.70,
        29.25,
        "调整后" if cn else "AFTER",
        "只听到 ZTMZ 领航员" if cn else "ZTMZ only",
        mint,
        588 if cn else 435,
    )

    def step(a, b, n, caption, w):
        x, y = 1852 - w, 62
        box(a, b, x, y, w, 80)
        box(a, b, x, y, 82, 80, amber, "00", 1)
        text(a, b, x + 41, y + 39, str(n).zfill(2), 48, bg)
        text(a, b, x + 82 + (w - 82) // 2, y + 39, caption, 48)

    step(9.10, 11.04, 1, "暂停后点「选项」" if cn else "Pause and select Options", 444 if cn else 690)
    frame(9.19, 10.66, 143, 435, 470, 85)
    step(11.12, 13.05, 2, "点「音频」" if cn else "Select Audio", 344 if cn else 390)
    frame(11.19, 12.49, 143, 435, 470, 85)
    step(13.28, 18.29, 3, "领航员语音  →  0" if cn else "Co-driver volume  →  0", 472 if cn else 605)
    frame(13.36, 15.20, 112, 462, 1060, 67)
    frame(15.20, 18.30, 146, 435, 1400, 94)
    step(18.34, 20.25, 4, "点「应用」" if cn else "Select Apply", 344 if cn else 385)
    frame(18.44, 20.16, 111, 831, 377, 94)
    # Export the same step cards as transparent timeline overlays for local editing.
    overlay = Path(lang + "-guides.ass")
    overlay.write_text(header + "".join(lines), encoding="utf-8-sig")
    for nr, t in enumerate((1, 9.6, 11.7, 14, 16, 19, 23), 1):
        run(
            "-f",
            "lavfi",
            "-i",
            "color=black@0:s=1920x1080:r=60,format=rgba",
            "-vf",
            f"setpts=PTS+{t}/TB,ass={overlay}:alpha=1,format=rgba",
            "-frames:v",
            "1",
            f"media/{lang}-guide-{nr}.png",
        )
    cues = Path(lang + ".srt").read_text(encoding="utf-8").strip().split("\n\n")
    Path(lang + "-narration.srt").write_text("\n\n".join(cues[1:-1]) + "\n", encoding="utf-8")
    for cue in cues[1:-1]:
        _, span, s = cue.splitlines()
        a, b = [float(t.split(":")[-1].replace(",", ".")) for t in span.split(" --> ")]
        # Leave the bottom-left Apply button visible in the close-up.
        sz = 60 if cn else 59
        w = round(font.getlength(s) * sz / 100 * 0.83) + 78
        control = 14 < a < 19.85
        x = 960 if not control else 1238
        y = 975 if not control else 829
        box(a, b, x - w // 2, y - 42, w, 86, bg, "11")
        text(a, b, x, y, s, sz)
    Path(lang + ".ass").write_text(header + "".join(lines), encoding="utf-8-sig")


def master(lang):
    labels(lang)
    run(
        "-threads",
        "5",
        "-f",
        "concat",
        "-safe",
        "0",
        "-i",
        "clips.txt",
        "-i",
        "media/game.wav",
        "-i",
        "media/ztmz.wav",
        "-i",
        f"media/voice-{lang}.wav",
        "-filter_complex",
        f"[0:v]setpts=N/(60*TB),ass={lang}.ass,fade=in:d=0.10,fade=out:st=29.26:d=0.34[v];"
        "[1:a][2:a][3:a]amix=inputs=3:normalize=0,alimiter=limit=0.865:level=false:latency=true[a]",
        "-map",
        "[v]",
        "-map",
        "[a]",
        "-r",
        "60",
        "-pix_fmt",
        "yuv420p",
        "-c:v",
        "libx264",
        "-threads",
        "7",
        "-preset",
        "veryfast",
        "-crf",
        "16",
        "-color_primaries",
        "bt709",
        "-color_trc",
        "bt709",
        "-colorspace",
        "bt709",
        "-c:a",
        "aac",
        "-ar",
        "48000",
        "-b:a",
        "256k",
        "-movflags",
        "+faststart",
        "-t",
        "29.6",
        f"ZTMZ-DR2-{lang}.mp4",
    )
    print("Exported", lang, flush=True)


if __name__ == "__main__":
    for lang in ("zh", "en"):
        master(lang)
