#!/usr/bin/env python3
"""Renders Containment 09's map thumbnail (Assets/Resources/MapThumbnails/7.png, the scene's build
index) and a larger view (view.png) from the map's camera: the generated boxes, flat shaded by the
Moon preset's sun, over the lunar ground, stars and the Earth. A painter's-algorithm sketch, not
the game's renderer. Needs Pillow; run after generate.py, from the repository root:
    python3 Tools/ContainmentMap/thumbnail.py
"""
import math
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "MapPalette"))
sys.path.insert(0, HERE)
import generate  # noqa: E402
import kit  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
THUMB = os.path.join(ROOT, "Assets", "Resources", "MapThumbnails", "7.png")
VIEW = os.path.join(HERE, "view.png")
W, H, SS = 1280, 720, 2
FOV = 55.0


def norm(v):
    d = math.sqrt(sum(c * c for c in v)) or 1.0
    return tuple(c / d for c in v)


def cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def euler_forward(pitch, yaw):
    p, y = math.radians(pitch), math.radians(yaw)
    return (math.sin(y) * math.cos(p), -math.sin(p), math.cos(y) * math.cos(p))


class Camera:
    def __init__(self, x, y, z, pitch, yaw):
        self.pos = (x, y, z)
        self.fwd = euler_forward(pitch, yaw)
        self.right = norm((math.cos(math.radians(yaw)), 0.0, -math.sin(math.radians(yaw))))
        self.up = norm(cross(self.fwd, self.right))
        if self.up[1] < 0:
            self.up = tuple(-c for c in self.up)
        self.f = (H * SS / 2) / math.tan(math.radians(FOV / 2))

    def project(self, p):
        d = (p[0] - self.pos[0], p[1] - self.pos[1], p[2] - self.pos[2])
        z = dot(d, self.fwd)
        if z < 0.3:
            return None
        return (W * SS / 2 + dot(d, self.right) * self.f / z, H * SS / 2 - dot(d, self.up) * self.f / z), z


SUN = tuple(-c for c in euler_forward(32, -38))


def faces(b):
    """The six faces of a box as corner lists (split into pieces at most 4 m long) and normals"""
    r = math.radians(b.yaw)
    ax = (math.cos(r), 0.0, -math.sin(r))
    az = (math.sin(r), 0.0, math.cos(r))
    ay = (0.0, 1.0, 0.0)
    c = (b.cx, b.cy, b.cz)
    h = (b.sx / 2, b.sy / 2, b.sz / 2)
    axes = (ax, ay, az)
    for i in range(3):
        for s in (-1, 1):
            n = tuple(s * v for v in axes[i])
            u, v = axes[(i + 1) % 3], axes[(i + 2) % 3]
            hu, hv = h[(i + 1) % 3], h[(i + 2) % 3]
            centre = tuple(c[k] + n[k] * h[i] for k in range(3))
            nu, nv = max(1, int(2 * hu / 4.0 + 0.999)), max(1, int(2 * hv / 4.0 + 0.999))
            for a in range(nu):
                for bb in range(nv):
                    u0, u1 = -hu + 2 * hu * a / nu, -hu + 2 * hu * (a + 1) / nu
                    v0, v1 = -hv + 2 * hv * bb / nv, -hv + 2 * hv * (bb + 1) / nv
                    pts = [tuple(centre[k] + u[k] * uu + v[k] * vv for k in range(3)) for uu, vv in ((u0, v0), (u1, v0), (u1, v1), (u0, v1))]
                    yield pts, n


def colour(material, n, y):
    r, g, b = generate.MATERIALS[material][:3]
    kind = generate.MATERIALS[material][7]
    if kind in ("glow", "pulse"):
        return tuple(int(min(255, c * 255 * 1.25 + 30)) for c in (r, g, b))
    light = 0.42 + 0.75 * max(0.0, dot(n, SUN)) + (0.08 if n[1] > 0.5 else 0.0)
    light *= 0.86 + 0.14 * min(1.0, max(0.0, y / 6.0))
    return tuple(int(min(255, c * light * 255)) for c in (r, g, b))


def render(cam):
    img = Image.new("RGB", (W * SS, H * SS), (3, 4, 8))
    draw = ImageDraw.Draw(img)
    rng = random.Random(9)
    for _ in range(900):
        x, y = rng.random() * W * SS, rng.random() * H * SS
        v = int(90 + rng.random() * 165)
        s = rng.choice((1, 1, 1, 2))
        draw.rectangle((x, y, x + s, y + s), fill=(v, v, min(255, v + 15)))
    # The Earth, low in the sky ahead
    ex, ey, er = W * SS * 0.79, H * SS * 0.17, H * SS * 0.075
    draw.ellipse((ex - er * 1.25, ey - er * 1.25, ex + er * 1.25, ey + er * 1.25), fill=(14, 22, 40))
    draw.ellipse((ex - er, ey - er, ex + er, ey + er), fill=(58, 104, 168))
    draw.ellipse((ex - er * 0.55, ey - er * 0.8, ex + er * 0.35, ey + er * 0.1), fill=(78, 132, 96))
    draw.chord((ex - er, ey - er, ex + er, ey + er), 200, 340, fill=(220, 232, 244))
    draw.chord((ex - er, ey - er, ex + er, ey + er), 30, 150, fill=(18, 30, 52))
    polys = []
    # The Moon's surface round the station
    for i in range(-40, 40):
        for j in range(-40, 40):
            x0, z0 = i * 8.0, j * 8.0
            if abs(x0 + 4) < 42 and abs(z0 + 4) < 42:
                continue
            g = 0.3 + 0.025 * math.sin(i * 1.7 + j * 0.9) + 0.02 * math.cos(i * 0.6 - j * 1.3)
            col = tuple(int(255 * g * k) for k in (1.0, 1.0, 1.04))
            polys.append(([(x0, -0.05, z0), (x0 + 8, -0.05, z0), (x0 + 8, -0.05, z0 + 8), (x0, -0.05, z0 + 8)], col, False))
    for b in kit.boxes + [d for _, d in kit.doors] + [v for _, s, v in kit.door_visuals if s != "open"]:
        if b.material == "-":
            continue
        for pts, n in faces(b):
            centre = tuple(sum(p[k] for p in pts) / 4 for k in range(3))
            if dot(n, tuple(centre[k] - cam.pos[k] for k in range(3))) >= 0:
                continue
            polys.append((pts, colour(b.material, n, centre[1]), True))
    drawn = []
    for pts, col, _ in polys:  # _: part of the station
        proj = [cam.project(p) for p in pts]
        if any(p is None for p in proj):
            continue
        depth = max(p[1] for p in proj)
        # The ground is under everything: drawn first
        drawn.append((depth + (1e4 if not _ else 0), [p[0] for p in proj], col))
    drawn.sort(key=lambda d: -d[0])
    for depth, pts, col in drawn:
        depth = depth - 1e4 if depth > 5e3 else depth
        fog = min(1.0, max(0.0, (depth - 90.0) / 400.0))
        col = tuple(int(c * (1 - fog) + 6 * fog) for c in col)
        draw.polygon(pts, fill=col)
    return img


def main():
    generate.layout()
    cam = Camera(*generate.CAMERA)
    img = render(cam)
    view = img.resize((W // 4 * 3, H // 4 * 3), Image.LANCZOS).filter(ImageFilter.SHARPEN)
    view.save(VIEW)
    thumb = img.resize((384, 216), Image.LANCZOS)
    thumb.save(THUMB)
    print("Wrote " + os.path.relpath(VIEW, ROOT) + " and " + os.path.relpath(THUMB, ROOT))


if __name__ == "__main__":
    main()
