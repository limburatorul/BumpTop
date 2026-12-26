"""Draws desklabs.ico: the app's own room seen by its own camera, just after its pile was bumped.
Ray-marched, so light and shadow are true. Small sizes get fewer, larger things.   python make-icon.py [preview.png]"""
import sys
import numpy as np
from PIL import Image

def rot(yaw, pitch, roll):
    y, p, r = np.radians([yaw, pitch, roll])
    Y = np.array([[np.cos(y), 0, np.sin(y)], [0, 1, 0], [-np.sin(y), 0, np.cos(y)]])
    X = np.array([[1, 0, 0], [0, np.cos(p), -np.sin(p)], [0, np.sin(p), np.cos(p)]])
    Z = np.array([[np.cos(r), -np.sin(r), 0], [np.sin(r), np.cos(r), 0], [0, 0, 1]])
    return Y @ X @ Z

def srgb(h): return (np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)]) / 255) ** 2.2

# centre, half size, thickness, turn (yaw, pitch, roll), colour
BIG = [((-0.62, 0.17, 0.42), 1.22, 0.17, (-7, 0, 0), "1b2a6b"), ((-0.46, 0.51, 0.34), 1.22, 0.17, (5, 0, 0), "1f9bff"),
       ((-0.22, 0.85, 0.30), 1.22, 0.17, (17, 0, 0), "ffffff"), ((0.92, 2.00, -0.62), 1.22, 0.17, (34, 16, -27), "ff3d2e")]
SMALL = [((-0.62, 0.26, 0.62), 1.62, 0.26, (4, 0, 0), "ffffff"), ((0.72, 1.75, -0.62), 1.62, 0.26, (26, 14, -22), "ff3d2e")]
FLOOR, ROOM, WALL = srgb("ffb400"), (3.1, 2.75), 2.6

def render(slabs, size, over=2):
    n = size * over
    slabs = [(np.array(c), h, t, rot(*a), srgb(col)) for c, h, t, a, col in slabs]
    def slab(p, s):
        c, h, t, R, _ = s
        q = (p - c) @ R
        d = np.abs(q[..., [0, 2]]) - (h - 0.36)
        flat = np.linalg.norm(np.maximum(d, 0), axis=-1) + np.minimum(d.max(-1), 0) - 0.36
        e = np.stack([flat, np.abs(q[..., 1]) - t], -1) + 0.06
        return np.linalg.norm(np.maximum(e, 0), axis=-1) + np.minimum(e.max(-1), 0) - 0.06
    def things(p): return np.stack([slab(p, s) for s in slabs], -1)
    def room(p): return np.minimum.reduce([p[..., 1], ROOM[0] - np.abs(p[..., 0]), p[..., 2] + ROOM[1]])

    pitch, fov = 1.02, 0.60       # Desk.cs has the same two
    f = np.array([0, -np.sin(pitch), -np.cos(pitch)]); u = np.array([0, np.cos(pitch), -np.sin(pitch)])
    eye = np.array([0, 0.55, 0.12]) - f * 10.4
    v, h = np.mgrid[0:n, 0:n]; k = np.tan(fov / 2) * 1.02
    d = f + ((h + .5) / n * 2 - 1)[..., None] * k * np.array([1, 0, 0]) + (1 - (v + .5) / n * 2)[..., None] * k * u
    d = (d / np.linalg.norm(d, axis=-1, keepdims=True)).reshape(-1, 3)
    t = np.full(len(d), 5.0)
    for _ in range(90):
        p = eye + d * t[:, None]
        t += np.minimum(things(p).min(-1), room(p))
    p = eye + d * t[:, None]
    parts = np.concatenate([things(p), room(p)[:, None]], -1)
    which = parts.argmin(-1)
    def scene(q): return np.minimum(things(q).min(-1), room(q))
    e = 0.002
    normal = np.stack([scene(p + np.eye(3)[i] * e) - scene(p - np.eye(3)[i] * e) for i in range(3)], -1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True) + 1e-9
    light = np.array([-0.62, 1.25, 0.10]); light /= np.linalg.norm(light)
    lit, s = np.ones(len(p)), np.full(len(p), 0.03)
    for _ in range(45):
        c = things(p + normal * 0.02 + light * s[:, None]).min(-1)
        lit = np.minimum(lit, np.clip(0.5 + 5.5 * c / s, 0, 1)); s += np.clip(c, 0.03, 0.3)
    near = np.ones(len(p))
    for a in (0.12, 0.3, 0.6): near -= np.clip(a - scene(p + normal * a), 0, a) * 0.42
    colour = np.array([s[4] for s in slabs] + [FLOOR])[which]
    wall = (which == len(slabs)) & (normal[:, 1] < 0.5)
    colour = np.where(wall[:, None], srgb("a83c00") * np.exp(-p[:, 1:2] * 0.22), colour)
    face = np.clip(normal @ light, 0, 1)
    shade = (0.40 + 0.72 * face * lit) * np.clip(near, 0.25, 1)
    tint = np.where(lit[:, None] < 0.99, np.array([1.0, 0.93, 0.90]), 1)
    half = light - d; half /= np.linalg.norm(half, axis=-1, keepdims=True)
    shine = np.where(which < len(slabs), np.clip((normal * half).sum(-1), 0, 1) ** 70 * 0.22 * lit, 0)
    out = np.clip(colour * shade[:, None] * tint + shine[:, None], 0, 1) ** (1 / 2.2)
    # the tile: the studio's rounded square
    q = np.abs(np.stack([(h + .5) / n * 2 - 1, (v + .5) / n * 2 - 1], -1)) - 0.55
    edge = np.linalg.norm(np.maximum(q, 0), axis=-1) + np.minimum(q.max(-1), 0) - 0.43
    alpha = np.clip(0.5 - edge * n / 2, 0, 1)
    image = Image.fromarray((np.dstack([out.reshape(n, n, 3), alpha]) * 255 + 0.5).astype(np.uint8), "RGBA")
    return image.resize((size, size), Image.LANCZOS)

if __name__ == "__main__":
    large, small = render(BIG, 256, 3), render(SMALL, 128, 3)
    pictures = [(small if s <= 32 else large).resize((s, s), Image.LANCZOS) for s in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
    if len(sys.argv) > 1:
        sheet = Image.new("RGB", (1100, 540), (32, 34, 40)); sheet.paste((238, 238, 240), (560, 270, 1100, 540))
        sheet.paste(large, (14, 14), large)
        for row, ground in enumerate((20, 290)):
            x = 575
            for i in pictures[:7]: sheet.paste(i, (x, ground), i); x += i.width + 14
        x = 575
        for i in pictures[:4]:
            z = i.resize((i.width * 4, i.width * 4), Image.NEAREST); sheet.paste(z, (x, 110), z); x += z.width + 8
        sheet.save(sys.argv[1])
    pictures[-1].save("desklabs.ico", sizes=[i.size for i in pictures], append_images=pictures[:-1])
