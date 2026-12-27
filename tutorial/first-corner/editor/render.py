"""Animate the WPF Script Editor and profile chapters without a live desktop.

Build the WPF debug assemblies and the localized shells in ../obs/window.
Run "dotnet run -- --motion" and "dotnet run -- --profile-ui" from this
directory, then "python render.py". Only Home uses the earlier ch05 captures.
"""

import json
import runpy
import subprocess as sp
import sys
from concurrent.futures import ProcessPoolExecutor
from contextlib import chdir
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageOps

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
WORK = HERE / "work"
with chdir(HERE):
    guide = runpy.run_path(str(ROOT / "timing/gui/render.py"))

ff, layer, width, mark, ease, fade = (guide[k] for k in ("ff", "layer", "width", "mark", "ease", "fade"))
bg, amber, sea, white = (guide[k] for k in ("bg", "amber", "sea", "white"))
FPS = 60
SECONDS = {"editor":66, "profile":30}


def labels(chapter, lang):
    def tr(zh,en):
        return zh if lang == "zh" else en

    overlays = []

    def badge(a,b,n,label):
        lines, r, txt, _ = layer(a,b)
        w = width(label,43) + 60
        r(60,49,w+76,73)
        r(60,49,76,73,amber,"00",1)
        txt(98,84,f"{n:02}",45,bg)
        txt(136+w/2,84,label,43)
        overlays.extend(lines)

    def result(a,b,label):
        lines, r, txt, _ = layer(a,b)
        w = width(label,43) + 78
        x = 1860-w
        r(x,49,w,73,bg,"0B")
        r(x,49,7,73,sea,"00",1)
        txt(x+w/2+4,84,label,43,white)
        overlays.extend(lines)

    if chapter == "editor":
        steps = [
            (0,"路书编辑器","Script Editor"),
            (4,"打开路书","Open script"),
            (9,"距离","Distance"),
            (14,"添加距离卡","Add a distance card"),
            (19,"修改米数","Edit the distance"),
            (25,"词条","Tokens"),
            (29.5,"按名称或别名搜索","Search by name or alias"),
            (34,"拖到距离卡上","Drag onto the distance card"),
            (40,"看到蓝线后松手","Release at the blue line"),
            (44,"移动已有词条","Move an existing token"),
            (51,"删除词条","Delete a token"),
            (56.7,"检查脚本","Check the script"),
            (60,"确认当前配置并保存","Check the profile and save"),
        ]
        result(6.4,8.95,tr("示例   /   内置赛段","Example   /   Bundled stage"))
        result(16.8,18.95,"240 m")
        result(22.45,24.95,tr("250 m   /   回车确认","250 m   /   Press Enter"))
        result(30.5,33.95,tr("右二   /   2_right","2 right   /   2_right"))
        result(38.25,41.61,tr("蓝线表示插入位置","Blue line marks the drop"))
        result(45.1,49.68,tr("拖到右二的右边缘","Drop on the right edge"))
        result(57.75,59.91,tr("脚本已同步","Script updated"))
        result(64.02,66,tr("已保存到 personal","Saved in personal"))
    else:
        steps = [
            (0,"当前配置","Active profile"),
            (5,"新建配置","New profile"),
            (10,"输入配置名称并启用","Name and activate the profile"),
            (16,"查看内置路书","Check the bundled script"),
            (20,"切回 personal","Switch back to personal"),
            (25,"下次加载赛段","Next stage load"),
        ]
        result(1.5,5,tr("personal   /   已保存","personal   /   Saved edits"))
        result(16,20,tr("Rally   /   原版","Rally   /   Original calls"))
        result(23.08,30,tr("personal   /   已修改","personal   /   Edited calls"))
    ends = [item[0] for item in steps[1:]] + [SECONDS[chapter]]
    voice = ROOT / "voice" / chapter
    cues = json.loads((voice/"manifest.json").read_text("utf-8-sig"))[lang]
    for n,((a,c,e),b,cue) in enumerate(zip(steps,ends,cues,strict=True),1):
        assert a <= cue["start"] < cue["end"] <= b
        badge(a,b-.03,n,tr(c,e))
    return guide["hdr"]+"".join(overlays)


def shifted(rect, dx, dy):
    x,y,w,h = rect
    return x+dx,y+dy,w,h


def middle(rect):
    x,y,w,h = rect
    return x+w/2,y+h/2


def tween(t, keys):
    """Interpolate a camera rectangle or pointer in logical WPF coordinates."""
    if t <= keys[0][0]:
        return keys[0][1]
    for (a,start),(b,stop) in zip(keys,keys[1:]):
        if t <= b:
            q = ease(t,a,b)
            return tuple(x+(y-x)*q for x,y in zip(start,stop))
    return keys[-1][1]


@lru_cache(1)
def pointer():
    image = Image.new("RGBA",(180,210))
    d = ImageDraw.Draw(image)
    path = [(4,4),(5,45),(16,35),(25,54),(34,50),(25,31),(40,31),(4,4)]
    path = [(x*4,y*4) for x,y in path]
    d.polygon(path,fill="#13202B")
    d.line(path,fill="white",width=10,joint="curve")
    return image.resize((45,53),Image.Resampling.LANCZOS)


def camera(chapter, lang):
    zh = lang == "zh"
    folder = WORK/"motion"
    native = WORK/"operations"
    layout = json.loads((folder/f"{lang}-layout.json").read_text())
    popup = json.loads((native/f"{lang}-profile.json").read_text())
    op = layout["operation"]
    shell = Image.open(ROOT/"obs/window"/f"{lang}-editor.png").convert("RGB")
    sw, sh = shell.width//2, shell.height//2
    px,py = (121 if zh else 146),138
    wx,wy = px+layout["editor"][0],py+layout["editor"][1]
    assert (sw,sh) == (px+1162,758)
    query = "search-2" if zh else "search-7"
    dx,dy = (sw-410)//2,(sh-235)//2
    dropx,dropy = px+850,py+528
    wide = (sw/2-960, -150, 1920)
    upper = (sw-610,92,590)
    distance = (sw-609,292,585)
    active = (sw-603,513,599)
    row = (sw-603,171,585)
    toolbar = (0,16,633)
    dialog = (sw/2-332,sh/2-187,664)
    menu = (5,348,69 if zh else 94,57)
    home = sorted((ROOT.parent/"ch05"/f"{lang}-12-begin").glob("*.png"))

    def panel(key):
        return shifted(layout[key],px,py)

    def element(state, key):
        return shifted(op[state][key],wx,wy)

    def tip(state):
        x,y = op[state]["pointer"]
        return wx+x,wy+y

    @lru_cache(3)
    def background(state):
        im = shell.copy()
        with Image.open(folder/f"{lang}-{state}.png") as surface:
            im.paste(surface,(px*2,py*2))
        return im

    @lru_cache(3)
    def image(state):
        if state=="home":
            clear = next(p for p in home if int(p.stem)>=2900)
            with Image.open(home[0]) as start, Image.open(clear) as clean:
                # Clear the recorded mouse halo using the same Home pixels.
                patch = (221,245,279,301)
                start.paste(clean.crop(patch),patch)
                return start.convert("RGB").resize((2360,1520),Image.Resampling.BICUBIC)
        if state.startswith("native-"):
            base = image("saved")
            im = Image.blend(base,Image.new("RGB",base.size,"#111820"),.27)
            with Image.open(native/f"{lang}-{state}.png") as dialog_image:
                im.paste(dialog_image,(dx*2,dy*2))
            return im
        if state=="dropdown":
            im = image("rally").copy()
            with Image.open(native/f"{lang}-dropdown.png") as dropdown:
                im.paste(dropdown,((dropx-30)*2,dropy*2),dropdown)
            return im
        # Only the WebView changes while a pointer is held down.
        surround = query if state.startswith("drag-") else "collapsed" if state.startswith("move-") else state
        im = background(surround).copy()
        with Image.open(folder/f"{lang}-{state}-content.png") as content:
            im.paste(content,(wx*2,wy*2))
        return im

    @lru_cache(1)
    def extended(state):
        return ImageOps.expand(image(state),border=(860,460),fill="#"+bg)

    @lru_cache(2)
    def crop(state,view):
        x,y,w = view
        base = image(state)
        if x<0 or y<0 or (x+w)*2>base.width or (y+w*9/16)*2>base.height:
            base = extended(state)
            x += 430
            y += 230
        return base.resize((1920,1080),Image.Resampling.BICUBIC,
                           box=(x*2,y*2,(x+w)*2,(y+w*9/16)*2))

    def draw(t,state,view,focuses,mouse=None,click=None,marker=None):
        frame = crop(state,view).copy()
        x,y,w = view
        scale = 1920/w

        def point(a,b):
            return round((a-x)*scale), round((b-y)*scale)

        for rect,start,stop,success in focuses:
            if start <= t < stop:
                a,b,c,d = rect
                l,u = point(a,b)
                r,v = point(a+c,b+d)
                mark(frame,(l-6,u-6,r+6,v+6),fade(t,start,stop,.14),success)
        if marker:
            # Point to the native insertion line from the neighbouring blank
            # margin. Keep the marker, distance digits and drag ghost clear.
            a,b,c,d = element(state,"marker")
            x0,y0 = point(a+c,b+d*.81)
            arrow = ImageDraw.Draw(frame,"RGBA")
            tip = x0+14
            tail = tip+round(79*marker)
            span = min(21,(tail-tip)//2)
            for color,stroke in (("#FFFFFF",14),("#087BBE",8)):
                arrow.line((tail,y0,tip,y0),fill=color,width=stroke)
                arrow.line([(tip+span,y0-span),(tip,y0),(tip+span,y0+span)],fill=color,width=stroke,joint="curve")
        if mouse is not None:
            a,b = point(*mouse)
            d = ImageDraw.Draw(frame,"RGBA")
            d.ellipse((a-23,b-23,a+23,b+23),fill=(255,214,45,61),outline=(223,161,0,205),width=2)
            if click and abs(t-click) < .2:
                radius = round(24+17*ease(t,click-.2,click+.2))
                d.ellipse((a-radius,b-radius,a+radius,b+radius),outline=(220,128,0,230),width=5)
            frame.paste(pointer(),(a-4,b-4),pointer())
        return frame

    def editor(t):
        if t < 3.1:
            view = tween(t,[(.63,(-370,-150,1920)),(2.07,(0,214,568))])
            mouse = tween(t,[(.63,(250,275)),(2.37,middle(menu))])
            return draw(t,"home",view,[(menu,.45,3.1,False)],mouse,2.94)
        view = tween(t,[
            (3.79,wide),(5.24,toolbar),(6.35,toolbar),(7.94,wide),(8.97,wide),
            (10.85,upper),(16.57,upper),(18.19,distance),(23.62,distance),
            (25.42,upper),(32.88,upper),(35.12,(sw-728,139,713)),
            (38.12,(sw-728,349,713)),(41.91,(sw-728,349,713)),
            (43.37,(sw-1045,142,1021)),(43.85,(sw-1045,142,1021)),
            (45.42,(sw-639,254,615)),(49.75,(sw-639,254,615)),
            (51.74,(sw-492,347,475)),(55.7,(sw-492,347,475)),
            (56.77,(0,0,sw)),(57.98,(36,35,568)),(58.8,(36,35,568)),
            (59.62,(0,0,sw)),(60.52,(sw-798,398,790)),(61.34,(sw-798,398,790)),
            (62.22,(0,0,sw)),(63.23,toolbar),(64.22,toolbar),(65.81,wide),
        ])
        states = [
            (3.1,"empty"),(6.29,"original"),(12.46,"distance"),(14.26,"distance-2"),
            (14.56,"distance-24"),(14.83,"distance-240"),(16.48,"added"),
            (20.73,"correct"),(21.48,"correct-2"),(21.72,"correct-25"),
            (21.96,"correct-250"),(23.43,"corrected"),(26.77,"tokens"),
            (41.74,"dropped"),(43.78,"collapsed"),(49.69,"moved"),(52.83,"hover"),
            (54.35,"cross"),(55.48,"edited"),(63.92,"saved")
        ]
        states.extend((30.15+i*(.67 if zh else .24), f"search-{i+1}") for i in range(2 if zh else 7))
        state = max((a,k) for a,k in states if a<=t)[1]
        focus = []
        mouse,click,marker = None,None,None

        def highlight(rect,a,b,mint=False):
            focus.append((rect,a,b,mint))

        def action(rect,a,b,origin):
            return tween(t,[(a,origin),(b,middle(rect))])

        if t<9:
            highlight(panel("open"),4,6.45)
            if 4<=t<6.35:
                mouse = action(panel("open"),4.25,5.61,(px+292,py+149))
                click = 6.12
        elif t<16.65:
            button = element("original","distance")
            add = element("distance","add")
            highlight(button,9.65,12.52)
            highlight(element("distance","input"),12.76,15.18)
            highlight(add,15.18,16.6)
            if 9.35<=t<12.7:
                mouse = action(button,9.6,11.21,(wx+551,wy+132))
                click = 12.32
            if 15.08<=t<16.53:
                mouse = action(add,15.08,16,(wx+871,wy+92))
                click = 16.34
        elif t<24.84:
            highlight(element("added","added"),17.25,19.08,True)
            highlight(element("added","number"),19.12,20.73)
            highlight(element("correct","inline"),20.8,23.43)
            highlight(element("corrected","added"),23.43,24.58,True)
            if 19.05<=t<20.82:
                mouse = action(element("added","number"),19.12,20.22,(wx+710,wy+375))
                click = 20.59
        elif t<35.12:
            tokens = element("corrected","tokens")
            highlight(tokens,25,26.81)
            highlight(element("tokens","search"),27,31.95)
            highlight(element(query,"result"),32,35.11)
            if t<26.84:
                mouse = action(tokens,25,26.02,(wx+820,wy+159))
                click = 26.61
            elif t<29.56:
                mouse = action(element("tokens","search"),26.85,28.39,middle(tokens))
                click = 29.32
            elif t>=32.47:
                mouse = tween(t,[(32.47,(wx+876,wy+70)),(34.33,tip("drag-00"))])
        elif t<41.74:
            # Hold at a real valid drop before the pointer covers the metres.
            state = f"drag-{min(142,round((t-35.12)*FPS)):02}"
            mouse = tip(state)
            highlight(element(state,"added"),36.69,37.31)
            if t>38.26:
                marker = ease(t,38.26,38.61)
        elif t<46.35:
            if t<43.78:
                highlight(element("dropped","right"),41.83,42.92,True)
                highlight(element("dropped","tokens"),43.15,43.77)
                mouse = action(element("dropped","tokens"),42.15,43.53,tip("drag-142"))
                click = 43.69
            else:
                highlight(element("collapsed","extra"),44.44,46.35)
                mouse = tween(t,[(44.2,middle(element("collapsed","tokens"))),(45.87,tip("move-00"))])
        elif t < 49.69:
            state = f"move-{min(75,round((t-46.35)*FPS)):02}"
            mouse = tip(state)
            highlight(element(state,"right"),46.35,47.12)
            if t>48.03:
                marker = ease(t,48.03,48.38)
        elif t < 55.7:
            extra = element("moved","moved")
            cross = element("cross","cross")
            highlight(extra,49.82,51.12,True)
            highlight(extra,51.25,54.4)
            highlight(cross,54.34,55.54)
            if t>=51.62:
                mouse = tween(t,[(51.72,(wx+796,wy+351)),(52.83,middle(extra)),
                                 (53.53,middle(extra)),(54.43,middle(cross))])
                click = 55.35
        else:
            highlight((wx+60,wy,185,62),57.07,59.25,True)
            highlight(panel("choice"),60,61.84,True)
            highlight(panel("save"),62.44,64)
            highlight(panel("choice"),65.01,65.95,True)
            if 62.35<=t<64.21:
                mouse = action(panel("save"),62.46,63.36,(px+300,py+136))
                click = 63.78
        return draw(t,state,view,focus,mouse,click,marker)

    def profile(t):
        view = tween(t,[
            (.64,wide),(2.42,active),(8.22,active),(9.63,wide),
            (10.99,dialog),(14.72,dialog),(15.95,wide),(17.45,row),(18.95,row),
            (20.4,active),(22.98,active),(24.58,row),(25.95,row),
            (27.48,active),(28.08,active),(29.75,wide)
        ])
        states = [(0,"saved"),(9.54,"native-0"),(14.71,"rally"),(21.26,"dropdown"),(22.9,"personal")]
        states.extend((11.04+i*.24,f"native-{i+1}") for i in range(5))
        state = max((a,k) for a,k in states if a<=t)[1]
        name = shifted(popup["input"],dx,dy)
        activate = shifted(popup["activate"],dx,dy)
        personal = shifted(popup["personal"],dropx,dropy)
        first = element("rally","first")
        focus = [
            (panel("choice"),1.45,4.98,True),
            (panel("add"),5.06,8.27,False),
            (name,10.23,12.23,False),
            (activate,12.38,14.63,False),
            ((first[0],first[1],first[2]*3,first[3]),16.56,19.21,False),
            (panel("choice"),19.9,21.28,False),
            (personal,21.36,22.88,False),
            ((first[0],first[1],first[2]*2,first[3]),23.88,26.14,True),
            (panel("choice"),27.03,29.83,True)
        ]
        mouse,click = None,None
        if 5<=t<8.43:
            mouse = tween(t,[(5.4,middle(panel("choice"))),(7.36,middle(panel("add")))])
            click = 8.08
        elif 9.98<=t<11:
            mouse = tween(t,[(10.05,(dx+331,dy+149)),(10.72,middle(name))])
            click = 10.84
        elif 12.36<=t<14.76:
            mouse = tween(t,[(12.43,middle(name)),(13.65,middle(activate))])
            click = 14.54
        elif 20<=t<22.93:
            x,y = middle(panel("choice"))
            mouse = tween(t,[(20,(x-65,y-67)),(20.96,(x+56,y)),(21.33,(x+56,y)),(22.27,middle(personal))])
            click = 21.15 if t<22 else 22.76
        return draw(t,state,view,focus,mouse,click)

    return editor if chapter=="editor" else profile


def render(chapter,lang):
    dest = ROOT/"media"/f"guide-{lang}-{chapter}.mp4"
    output = WORK / f"{lang}-{chapter}"
    output.mkdir(exist_ok=True)
    (output/"steps.ass").write_text(labels(chapter,lang),encoding="utf-8-sig")
    frame = camera(chapter,lang)
    count = SECONDS[chapter]*FPS
    temp = output/dest.name
    print(f"Rendering {temp.name} ({count} frames)",flush=True)
    args = [ff,"-nostdin","-y","-v","error","-f","rawvideo","-pix_fmt","rgb24","-s","1920x1080",
            "-framerate","60","-i","-","-filter_threads","2",
            "-vf","scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,ass=steps.ass",
            "-c:v","libx264","-threads","4","-preset","veryfast","-crf","15","-color_primaries","bt709",
            "-color_trc","bt709","-colorspace","bt709","-movflags","+faststart","-an",temp]
    with sp.Popen(args,cwd=output,stdin=sp.PIPE) as pipeline:
        for i in range(count):
            pipeline.stdin.write(frame(i/FPS).tobytes())
    if pipeline.returncode:
        raise sp.CalledProcessError(pipeline.returncode,args)
    probe = json.loads(sp.check_output([ff.with_name("ffprobe.exe"),"-v","error","-show_streams","-of","json",temp]))
    stream, = probe["streams"]
    assert (stream["nb_frames"],stream["avg_frame_rate"],stream["color_space"]) == (str(count),"60/1","bt709")
    assert (stream["width"],stream["height"],stream["codec_name"]) == (1920,1080,"h264")
    tile = "4x9" if chapter=="editor" else "3x5"
    sp.run([ff,"-nostdin","-y","-xerror","-v","error","-i",temp,"-vf",f"fps=1/2,scale=432:243,tile={tile}",
            "-frames:v","1","-q:v","2",output/"check.jpg"],check=True)
    temp.replace(dest)
    print(f"Ready {dest.name}",flush=True)


if __name__ == "__main__":
    with ProcessPoolExecutor(max_workers=2) as pool:
        jobs = [pool.submit(render,chapter,lang) for chapter in (sys.argv[1:] or SECONDS) for lang in ("zh","en")]
        for job in jobs:
            job.result()
