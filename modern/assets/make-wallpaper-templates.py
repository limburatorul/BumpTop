"""Draws the guides for wallpapers made for the room: floor, walls, and one picture for both.
The numbers are the room's own (Desk.Camera, Shaders.hlsl: Sheet, Panorama), for a 16:9 screen with a taskbar."""
import math, os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

FOOT = 96 / 2160                    # what the taskbar covers
RX, RZ = 10 * 16 / 9 / (1 - FOOT), 10
FOV, PITCH = 0.60, 1.02
tan, aspect = math.tan(FOV / 2), 16 / 9
fwd = np.array([0, -math.sin(PITCH), -math.cos(PITCH)]); up = np.array([0, math.cos(PITCH), -math.sin(PITCH)])
far = RX / (0.985 * tan * aspect)
eye = np.array([0, 0, RZ]) - fwd * far - up * ((-1 + 2 * FOOT) * far * tan)
top = fwd + up * tan
REACH = eye[1] - top[1] / top[2] * (eye[2] + RZ)

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "wallpaper-templates"); os.makedirs(out, exist_ok=True)
font = lambda size: ImageFont.truetype("segoeui.ttf", size)
BACK, SIDE, FLOOR, HIDDEN, LINE = (58, 84, 120), (46, 68, 98), (70, 100, 90), (30, 32, 38), (255, 196, 80)

def seen(x, y, z):
    """Is the point on the screen, above the taskbar?"""
    d = np.stack([x, y, z], -1) - eye
    w = d @ fwd
    sx, sy = d[..., 0] / (w * tan * aspect), (d @ up) / (w * tan)
    return (abs(sx) <= 1) & (sy <= 1) & (sy >= -1 + 2 * FOOT)

def write(d, x, y, text, size, fill=(255, 255, 255)):
    d.multiline_text((x, y), text, font=font(size), fill=fill, anchor="mm", align="center")

def grid(d, w, h, step):
    for x in range(0, w, step): d.line((x, 0, x, h), fill=(255, 255, 255, 40), width=2)
    for y in range(0, h, step): d.line((0, y, w, y), fill=(255, 255, 255, 40), width=2)

# floor
W, H = 3840, 2160
im = Image.new("RGB", (W, H), FLOOR); d = ImageDraw.Draw(im, "RGBA"); grid(d, W, H, 120)
bar = int(2 * RZ / (2 * RX / aspect) * H)
d.rectangle((0, bar, W, H), fill=HIDDEN); write(d, W / 2, (bar + H) / 2, "taskbar", 48)
d.rectangle((W * .12, H * .14, W * .88, H * .84), outline=LINE, width=6)
write(d, W / 2, H * .18, "FLOOR  3840 × 2160", 90); write(d, W / 2, H * .5, "keep what matters inside the frame:\nthe edges fall into the corners' shade", 64)
write(d, W / 2, 60, "far edge, meets the back wall", 48)
im.save(os.path.join(out, "floor-3840x2160.png"))

# walls: one strip, left, back, right
W, H = 7680, 1200
around = 4 * RZ + 2 * RX; wide = max(around, 12 * W / H)
px, py = np.meshgrid((np.arange(W) + .5) / W, (np.arange(H) + .5) / H)
at = (px - .5) * wide + around / 2; y = 6 - (py - .5) * wide * H / W
left, right = at < 2 * RZ, at > 2 * RZ + 2 * RX
x = np.where(left, -RX, np.where(right, RX, at - 2 * RZ - RX)); z = np.where(left, RZ - at, np.where(right, at - around + RZ, -RZ))
ok = seen(x, np.maximum(y, 0), z)
pic = np.where(ok[..., None], np.where((left | right)[..., None], SIDE, BACK), HIDDEN).astype(np.uint8)
im = Image.fromarray(pic); d = ImageDraw.Draw(im, "RGBA"); grid(d, W, H, 100)
a, b = (int(((v - around / 2) / wide + .5) * W) for v in (2 * RZ, 2 * RZ + 2 * RX))
for v in (a, b): d.line((v, 0, v, H), fill=LINE, width=8)
write(d, W / 2, H * .62, "BACK WALL", 130); write(d, W / 2, H * .78, f"strip 7680 × 1200: left wall 0–{a}, back wall {a}–{b}, right wall {b}–{W}", 60)
write(d, W / 2, H * .13, "never seen from the usual place", 56); write(d, W / 2, H * .96, "floor line", 48)
write(d, a * .72, H * .5, "LEFT WALL", 90); write(d, W - a * .72, H * .5, "RIGHT WALL", 90)
im.save(os.path.join(out, "walls-7680x1200.png"))

# one picture for floor and walls
W, H = 3840, 2160
k = 25 / (25 - REACH); wide = 2 * RX * k; deep = wide * H / W
def uv(x, y, z):
    f = 25 / (25 - y); return ((x * f / wide + .5) * W, ((z - RZ) * f / deep + RZ / RX * aspect) * H)
im = Image.new("RGB", (W, H), SIDE); d = ImageDraw.Draw(im, "RGBA")
fl, bl, br, fr = uv(-RX, 0, RZ), uv(-RX, 0, -RZ), uv(RX, 0, -RZ), uv(RX, 0, RZ)
tl, tr = uv(-RX, REACH, -RZ), uv(RX, REACH, -RZ)
d.polygon([bl, br, tr, tl], fill=BACK); d.polygon([bl, br, fr, fl], fill=FLOOR)
d.rectangle((0, fl[1], W, H), fill=HIDDEN); grid(d, W, H, 120)
d.line([fl, bl, br, fr], fill=LINE, width=8); d.line([bl, tl], fill=LINE, width=8); d.line([br, tr], fill=LINE, width=8)
write(d, W / 2, (bl[1] + fl[1]) / 2, f"FLOOR\n{bl[0]:.0f}–{br[0]:.0f} across, {bl[1]:.0f}–{fl[1]:.0f} down", 80)
write(d, W / 2, bl[1] / 2, "BACK WALL", 90); write(d, bl[0] / 2, H * .55, "LEFT\nWALL", 70); write(d, W - bl[0] / 2, H * .55, "RIGHT\nWALL", 70)
write(d, W / 2, (fl[1] + H) / 2, "taskbar", 48)
im.save(os.path.join(out, "one-picture-3840x2160.png"))
print(f"room {2*RX:.1f} x {2*RZ}, back wall seen up to {REACH:.2f}, side walls up to {y[ok].max():.2f}; strip folds {a} {b}; sheet floor {bl} {fr}, back wall top {tl} {tr}")
