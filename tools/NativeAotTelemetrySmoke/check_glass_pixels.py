"""Check the packaged Liquid Glass HUD with a published NativeAotTelemetrySmoke.

Pass the fixture executable, unpacked application directory and screenshot directory.
Windows uses the packaged DX11 viewer and a test-owned target window. On Linux run
under xvfb-run with GTK3, WebKitGTK, Pillow and the X11 backend.
"""
import argparse
import ctypes
import os
from pathlib import Path
import subprocess
import sys
import time
from contextlib import contextmanager

from PIL import Image, ImageGrab


@contextmanager
def renderer(package, port):
    if sys.platform == "win32":
        import tkinter as tk
        from ctypes import wintypes
        user = ctypes.windll.user32
        user.SetProcessDPIAware()
        window = tk.Tk()
        window.title("ZTMZ Liquid Glass regression test")
        window.geometry("960x540+40+60")
        window.configure(background="#213248")
        window.update()
        user.GetParent.argtypes = [wintypes.HWND]
        user.GetParent.restype = wintypes.HWND
        handle = user.GetParent(window.winfo_id()) or window.winfo_id()
        viewer = package / "native-dashboard/win-x64/ztmz_dashboard_viewer.exe"
        process = subprocess.Popen([str(viewer), "--overlay-window", str(port), str(handle),
                                    str(os.getpid()), "1", "30"], creationflags=subprocess.CREATE_NO_WINDOW)
        def capture():
            if process.poll() is not None:
                raise RuntimeError(f"The overlay exited with code {process.returncode}")
            x, y = window.winfo_rootx(), window.winfo_rooty()
            return ImageGrab.grab((x, y, x + window.winfo_width(), y + window.winfo_height()),
                                  include_layered_windows=True)
        try:
            yield window.update, capture
        finally:
            window.destroy()
            process.terminate()
            process.wait(timeout=10)
    else:
        import gi
        gi.require_version("Gtk", "3.0")
        gi.require_version("Gdk", "3.0")
        versions = gi.Repository.get_default().enumerate_versions("WebKit2")
        gi.require_version("WebKit2", "4.1" if "4.1" in versions else "4.0")
        from gi.repository import Gdk, Gtk, WebKit2
        window = Gtk.Window()
        window.set_default_size(960, 540)
        web = WebKit2.WebView()
        window.add(web)
        window.show_all()
        web.load_uri(f"http://127.0.0.1:{port}/?mode=overlay")
        def update():
            while Gtk.events_pending():
                Gtk.main_iteration_do(False)
        def capture():
            surface = window.get_window()
            pixels = Gdk.pixbuf_get_from_window(surface, 0, 0, surface.get_width(), surface.get_height())
            mode = "RGBA" if pixels.get_has_alpha() else "RGB"
            return Image.frombytes(mode, (pixels.get_width(), pixels.get_height()), pixels.get_pixels(),
                                   "raw", mode, pixels.get_rowstride()).convert("RGB")
        try:
            yield update, capture
        finally:
            window.destroy()


def check(frames):
    damaged = frames["severe"]
    w, h = damaged.size
    # The engine is the sole available component, centered in the damage footer.
    # Match its newly red strokes, then check those same pixels in the next frames.
    red_strokes = []
    for y in range(h // 2, h * 9 // 10):
        for x in range(w // 2 - w // 18, w // 2 + w // 18):
            r, g, b = damaged.getpixel((x, y))[:3]
            if r > 155 and r - g > 75 and r - b > 60:
                red_strokes.append((x, y))
    if len(red_strokes) < 12:
        raise AssertionError("Missing red engine indicator in the center of the damage footer")
    # Exclude the localized caption below the icon.
    first_y = min(y for _, y in red_strokes)
    last_y = max(y for _, y in red_strokes)
    icon = [(x, y) for x, y in red_strokes if y < first_y + (last_y - first_y) * 0.6]
    if len(icon) < 8:
        raise AssertionError("Engine outline was missing above the damage caption")
    for state in ("healthy", "repaired"):
        neutral = 0
        for xy in icon:
            r, g, b = frames[state].getpixel(xy)[:3]
            neutral += b >= g >= r and r > 75 and b - r < 100
        if neutral < len(icon) * 0.6:
            raise AssertionError(f"{state}: only {neutral}/{len(icon)} engine pixels were muted")
    if sum(frames["missing"].getpixel(xy)[:3] == frames["repaired"].getpixel(xy)[:3]
           for xy in icon) > len(icon) * 0.2:
        raise AssertionError("The engine outline remained after telemetry became unavailable")
    print(f"PASS: {len(icon)} red engine-icon pixels, muted before damage and after repair, hidden when unavailable")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("fixture", "package", "screenshots"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    args.screenshots.mkdir(parents=True, exist_ok=True)
    package = args.package.resolve()
    with subprocess.Popen([str(args.fixture.resolve()), "--liquid-glass", str(package)],
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as host:
        try:
            port = next(int(line.split()[1]) for line in host.stdout if line.startswith("PORT "))
            with renderer(package, port) as (update, capture):
                frames = {}
                for label, state in (("healthy", "healthy"), ("severe", "severe"),
                                     ("repaired", "healthy"), ("missing", "unavailable")):
                    host.stdin.write(state + "\n")
                    host.stdin.flush()
                    until = time.monotonic() + (4 if label == "healthy" else 1)
                    while time.monotonic() < until:
                        update()
                        time.sleep(0.02)
                    frames[label] = capture()
                    frames[label].save(args.screenshots / (label + ".png"))
                check(frames)
        finally:
            host.stdin.close()
            try:
                host.wait(timeout=5)
            except subprocess.TimeoutExpired:
                host.kill()


if __name__ == "__main__":
    main()
