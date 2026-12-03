#!/usr/bin/env python3
"""Generates Containment 09, the Outbreak map: Assets/Resources/Maps/Containment 09.txt (and
preview.png with --preview).

A lunar research facility in a 3 x 3 grid of sections round a central Hub, where the squad spawns:

    Research (NW)        Extraction (N)    Reactor (NE)
    Containment A (W)    Hub               Containment B (E)
    Containment A (SW)   Workshop (S)      Containment B (SE)

The Hub, Workshop and both containment wings are open from the start and make a loop. The Reactor
(250 scrap) and Research (350 scrap, restores power: upgrades cost less) are behind scrap doors any
survivor can unlock. Extraction is the boss arena: its three blast doors open when the first boss
wave starts, which closes the north loop. Everything is boxes in the Office map format, built by
OfficeMap when the scene loads, plus Outbreak lines: d (door), e (infected spawn, with the door that
opens its section), w (Workshop terminal) and a (where Patient Zero lands).

Standard library only. Run from the repository root:
    python3 Tools/ContainmentMap/generate.py --preview
"""
import math
import os
import struct
import sys
import zlib

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "MapPalette"))
import palette as P  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "Resources", "Maps", "Containment 09.txt")
PREVIEW = os.path.join(os.path.dirname(os.path.abspath(__file__)), "preview.png")

PLAYER_RADIUS, PLAYER_HEIGHT, STEP = 0.5, 2.0, 0.3
SPAWN_LIFT = 1.2

HALF = 40.0        # the playable square, as Prototype's (the scene's boundary walls and MoonSurface match it)
INNER = 13.0       # the section walls stand at x and z = +-13
WALL = 6.0         # outer and section walls: too tall to jump
THICK = 1.0
LOW_WALL = 1.2
OPENING = 4.5      # openings and doors: a lintel of wall above, where the signs go
DECK = 2.5
PARAPET = 1.0

# Door ids (bit in Manager.OpenDoors) and what opening them does
REACTOR, RESEARCH, EXTRACTION = 1, 2, 3
DOORS = {
    REACTOR: (250, "route", "REACTOR"),
    RESEARCH: (350, "power", "RESEARCH"),
    EXTRACTION: (0, "boss", "EXTRACTION"),
}

MATERIALS = {
    "floor": (*P.rgb(P.STEEL), 1, "tile", 2.0, 0.15, "opaque"),
    "pad": (*P.rgb(P.SLATE), 1, "tile", 1.0, 0.2, "opaque"),
    "edge": (*P.rgb(P.DEEP), 1, "tile", 2.0, 0.1, "opaque"),
    "wall": (*P.rgb(P.HAZE), 1, "tile", 1.0, 0.1, "opaque"),
    "centre": (*P.rgb(P.LIGHT), 1, "tile", 1.0, 0.15, "opaque"),
    "crate": (*P.rgb(P.MIST), 1, "tile", 0.5, 0.1, "opaque"),
    "trim": (*P.rgb(P.INK), 1, "none", 1.0, 0.4, "opaque"),
    "tank": (*P.rgb(P.TEAL), 1, "tile", 1.0, 0.3, "opaque"),
    "cell": (*P.rgb(P.ROSE), 1, "tile", 1.0, 0.3, "opaque"),
    "reactor": (*P.rgb(P.NAVY), 1, "tile", 1.0, 0.35, "opaque"),
    "door": (*P.rgb(P.OCHRE), 1, "tile", 1.0, 0.3, "opaque"),
    "blast": (*P.rgb(P.SIDE_RED), 1, "tile", 1.0, 0.3, "opaque"),
    "glow_white": (*P.rgb(P.LAMP), 1, "none", 1.0, 0.0, "glow"),
    "glow_warm": (*P.rgb(P.LAMP_WARM), 1, "none", 1.0, 0.0, "glow"),
    "glow_mint": (*P.rgb(P.NEON_MINT), 1, "none", 1.0, 0.0, "glow"),
    "glow_red": (*P.rgb(P.GLOW_RED), 1, "none", 1.0, 0.0, "glow"),
}


class Box:
    def __init__(self, material, x0, x1, y0, y1, z0, z1, collider=True, shadows=True):
        self.material = material
        self.x0, self.x1 = min(x0, x1), max(x0, x1)
        self.y0, self.y1 = min(y0, y1), max(y0, y1)
        self.z0, self.z1 = min(z0, z1), max(z0, z1)
        self.collider = collider
        self.shadows = shadows

    def mirrored(self, swap):
        """The same box mirrored across x = 0 (Containment A to Containment B)"""
        return Box(swap.get(self.material, self.material), -self.x1, -self.x0, self.y0, self.y1, self.z0, self.z1, self.collider, self.shadows)

    def centre_size(self):
        return ((self.x0 + self.x1) / 2, (self.y0 + self.y1) / 2, (self.z0 + self.z1) / 2,
                self.x1 - self.x0, self.y1 - self.y0, self.z1 - self.z0)

    def line(self):
        cx, cy, cz, sx, sy, sz = self.centre_size()
        flags = ("" if self.collider else "n") + ("" if self.shadows else "s")
        return "b %s %s %s %s %s %s %s %s" % (self.material, f(cx), f(cy), f(cz), f(sx), f(sy), f(sz), flags or "-")


def f(v):
    s = ("%.3f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


boxes = []
wing = []        # Containment A's own boxes, mirrored for Containment B
doors = []       # (id, Box)
spawns = []      # squad spawns (x, y, z, yaw)
infected = []    # (x, y, z, door id that opens the section, 0 = open from the start)
workshops = []   # (x, y, z)
arena = None
signs = []       # (x, y, z, yaw, height, (r, g, b), text)


def box(material, x0, x1, y0, y1, z0, z1, into=None, **kw):
    (boxes if into is None else into).append(Box(material, x0, x1, y0, y1, z0, z1, **kw))


def stairs(material, x0, x1, z0, z1, top, going, into=None):
    """Steps over x0..x1, z0..z1 rising to top in the direction going, each at most 0.25 m up"""
    count = max(1, int(math.ceil(top / 0.25 - 1e-6)))
    for i in range(count):
        t0, t1 = i / count, (i + 1) / count
        h = top * t1
        if going == "+x":
            box(material, x0 + (x1 - x0) * t0, x0 + (x1 - x0) * t1, 0, h, z0, z1, into)
        elif going == "-x":
            box(material, x1 - (x1 - x0) * t1, x1 - (x1 - x0) * t0, 0, h, z0, z1, into)
        elif going == "+z":
            box(material, x0, x1, 0, h, z0 + (z1 - z0) * t0, z0 + (z1 - z0) * t1, into)
        else:
            box(material, x0, x1, 0, h, z1 - (z1 - z0) * t1, z1 - (z1 - z0) * t0, into)


def glow(material, x0, x1, y0, y1, z0, z1, into=None):
    box(material, x0, x1, y0, y1, z0, z1, into, collider=False, shadows=False)


def wall_x(x, z0, z1, openings=(), into=None):
    """A section wall along z at x, with openings given as (centre z, width, door id or None)"""
    cuts = sorted((c - w / 2, c + w / 2, d) for c, w, d in openings)
    at = z0
    for a, b, d in cuts:
        if a > at:
            box("wall", x - THICK / 2, x + THICK / 2, 0, WALL, at, a, into)
        box("wall", x - THICK / 2, x + THICK / 2, OPENING, WALL, a, b, into)
        if d is not None:
            doors.append((d, Box("blast" if DOORS[d][1] == "boss" else "door", x - 0.6, x + 0.6, 0, OPENING, a, b)))
        at = b
    if at < z1:
        box("wall", x - THICK / 2, x + THICK / 2, 0, WALL, at, z1, into)


def wall_z(z, x0, x1, openings=(), into=None):
    cuts = sorted((c - w / 2, c + w / 2, d) for c, w, d in openings)
    at = x0
    for a, b, d in cuts:
        if a > at:
            box("wall", at, a, 0, WALL, z - THICK / 2, z + THICK / 2, into)
        box("wall", a, b, OPENING, WALL, z - THICK / 2, z + THICK / 2, into)
        if d is not None:
            doors.append((d, Box("blast" if DOORS[d][1] == "boss" else "door", a, b, 0, OPENING, z - 0.6, z + 0.6)))
        at = b
    if at < x1:
        box("wall", at, x1, 0, WALL, z - THICK / 2, z + THICK / 2, into)


LAMP = P.rgb(P.LAMP)


def layout():
    global arena
    I = INNER
    # Floor, outer walls and a glowing line round their foot
    box("floor", -HALF - 1, HALF + 1, -1, 0, -HALF - 1, HALF + 1)
    for s in (-1, 1):
        box("edge", s * HALF, s * (HALF + 1), 0, WALL, -HALF - 1, HALF + 1)
        box("edge", -HALF, HALF, 0, WALL, s * HALF, s * (HALF + 1))
        glow("glow_white", s * (HALF - 0.05), s * HALF, 0.3, 0.42, -HALF, HALF)
        glow("glow_white", -HALF, HALF, 0.3, 0.42, s * (HALF - 0.05), s * HALF)

    # --- Section walls. Hub: two openings each to the wings, one to the Workshop, the Extraction
    # blast door to the north
    wall_x(-I, -I - 0.5, I + 0.5, [(-6, 4, None), (6, 4, None)])
    wall_x(I, -I - 0.5, I + 0.5, [(-6, 4, None), (6, 4, None)])
    wall_z(-I, -I + 0.5, I - 0.5, [(0, 6, None)])
    wall_z(I, -I + 0.5, I - 0.5, [(0, 6, EXTRACTION)])
    # The wings to their south annexes; the annexes to the Workshop (open loop)
    wall_z(-I, -HALF, -I - 0.5, [(-26, 5, None)])
    wall_z(-I, I + 0.5, HALF, [(26, 5, None)])
    wall_x(-I, -HALF, -I - 0.5, [(-26, 4, None)])
    wall_x(I, -HALF, -I - 0.5, [(-26, 4, None)])
    # North: Containment A to Research and B to the Reactor through scrap doors; both to Extraction
    # through blast doors
    wall_z(I, -HALF, -I - 0.5, [(-26, 4, RESEARCH)])
    wall_z(I, I + 0.5, HALF, [(26, 4, REACTOR)])
    wall_x(-I, I + 0.5, HALF, [(26, 4, EXTRACTION)])
    wall_x(I, I + 0.5, HALF, [(26, 4, EXTRACTION)])

    # --- Hub: a lit command block in the middle and four low walls on the diagonals. Squad spawns
    # round it, none in the line of an opening.
    box("centre", -1.5, 1.5, 0, 3, -1.5, 1.5)
    glow("glow_mint", -1.55, 1.55, 2.4, 2.55, -1.55, 1.55)
    for sx in (-1, 1):
        for sz in (-1, 1):
            box("crate", sx * 5.5, sx * 9, 0, LOW_WALL, sz * 7, sz * 7.8)
    for x, z, yaw in ((-4, -9, 0), (4, -9, 0), (-4, 9, 180), (4, 9, 180), (-9, -2.5, 90), (-9, 2.5, 90), (9, -2.5, 270), (9, 2.5, 270)):
        spawns.append((x, SPAWN_LIFT, z, yaw))
    signs.append((0, 5.25, -I + 0.55, 180, 0.9, LAMP, "WORKSHOP"))
    signs.append((0, 5.25, I - 0.55, 0, 0.9, LAMP, "EXTRACTION"))
    signs.append((-I + 0.55, 4.8, 0, 270, 0.9, LAMP, "CONTAINMENT A"))
    signs.append((I - 0.55, 4.8, 0, 90, 0.9, LAMP, "CONTAINMENT B"))

    # --- Workshop (south): the upgrade terminal at the back, shelving along the sides, a low wall
    # to fight from at the entrance
    box("trim", -3, 3, 0, 1.1, -36.5, -35.5)
    box("centre", -0.6, 0.6, 0, 2.6, -37.5, -36.5)
    glow("glow_mint", -3.05, 3.05, 1.05, 1.15, -35.55, -35.45)
    glow("glow_mint", -0.5, 0.5, 1.6, 2.4, -36.55, -36.45)
    workshops.append((0, 0, -33.5))
    signs.append((0, 4.2, -39.4, 180, 1.0, P.rgb(P.NEON_MINT), "UPGRADES"))
    for sx in (-1, 1):
        box("crate", sx * 8, sx * 12, 0, 2.5, -39.5, -31)
        box("crate", sx * 8, sx * 10, 0, 1.5, -24, -22)
    box("wall", -4, 4, 0, LOW_WALL, -20.4, -19.6)
    for x in (-9, 9):
        infected.append((x, SPAWN_LIFT, -28, 0))

    # --- Containment A (west and south-west), mirrored for B: tanks of the infected sample, cell
    # blocks, a perch in the far corner with steps up
    W = wing
    for x, z in ((-20, -5), (-28, 4), (-35, -3)):
        box("tank", x - 1.5, x + 1.5, 0, 4, z - 1.5, z + 1.5, W)
        glow("glow_mint", x - 1.55, x + 1.55, 3.4, 3.55, z - 1.55, z + 1.55, W)
    box("crate", -24, -16, 0, LOW_WALL, 8.6, 9.4, W)
    box("crate", -38, -31, 0, LOW_WALL, -9.4, -8.6, W)
    box("cell", -24, -16, 0, 3, -24, -21, W)
    box("cell", -36, -30, 0, 3, -20, -17, W)
    box("crate", -21, -18, 0, 1.5, -33, -30, W)
    # The perch: 2.5 m up in the south-west corner, steps up from the north, parapet on the open sides
    box("cell", -39.5, -31, 0, DECK, -39.5, -31, W)
    stairs("cell", -39.5, -36.5, -27, -31, DECK, "-z", W)
    box("cell", -31.4, -31, DECK, DECK + PARAPET, -39.5, -31, W)
    box("cell", -36.5, -31, DECK, DECK + PARAPET, -31.4, -31, W)
    glow("glow_red", -31.05, -31, DECK - 0.35, DECK - 0.2, -39.5, -31, W)
    for x, z in ((-36, -8), (-36, 9), (-22, 4), (-34, -25), (-27, -36)):
        infected.append((x, SPAWN_LIFT, z, 0))
        infected.append((-x, SPAWN_LIFT, z, 0))
    signs.append((-26, 5.25, I - 0.55, 0, 0.9, LAMP, "RESEARCH"))
    signs.append((26, 5.25, I - 0.55, 0, 0.9, LAMP, "REACTOR"))
    boxes.extend(W)
    boxes.extend(b.mirrored({"tank": "tank"}) for b in W)

    # --- Reactor (north-east): the core in the middle, an L of catwalk 2.5 m up along the far
    # walls with steps at both ends
    box("reactor", 23, 29, 0, 5, 23, 29)
    for y in (1.5, 3.5):
        glow("glow_warm", 22.95, 29.05, y, y + 0.15, 22.95, 29.05)
    box("reactor", 34, 39.5, 0, DECK, 18, 39.5)
    box("reactor", 16, 34, 0, DECK, 34, 39.5)
    stairs("reactor", 35, 39, 14, 18, DECK, "+z")
    stairs("reactor", 16, 19.5, 30, 34, DECK, "+z")
    box("reactor", 33.6, 34, DECK, DECK + PARAPET, 22, 34)
    box("reactor", 20, 34, DECK, DECK + PARAPET, 33.6, 34)
    glow("glow_warm", 33.95, 34.05, DECK - 0.35, DECK - 0.2, 18, 34)
    box("crate", 17, 20, 0, LOW_WALL, 22.6, 23.4)
    box("crate", 29, 32, 0, LOW_WALL, 17.6, 18.4)
    for x, z in ((18, 18), (31, 20), (20, 28), (37, 37)):
        infected.append((x, SPAWN_LIFT + (DECK if (x >= 34 or z >= 34) else 0), z, REACTOR))

    # --- Research (north-west): lab benches, the power generator, and an office deck 2.5 m up
    # along the west wall with steps up from the east
    box("crate", -28, -20, 0, LOW_WALL, 18.6, 19.4)
    box("crate", -26, -16, 0, LOW_WALL, 24.6, 25.4)
    box("reactor", -24, -18, 0, 3.5, 31, 37)
    glow("glow_mint", -24.05, -17.95, 2.6, 2.8, 30.95, 37.05)
    box("trim", -39.5, -33, 0, DECK, 14, 27)
    stairs("trim", -33, -29, 22, 26, DECK, "-x")
    box("trim", -33.4, -33, DECK, DECK + PARAPET, 14, 21.6)
    glow("glow_mint", -33.05, -32.95, DECK - 0.35, DECK - 0.2, 14, 22)
    box("crate", -36, -32, 0, 3, 33, 37)
    for x, z in ((-16, 17), (-30, 31), (-36, 20), (-16, 37)):
        infected.append((x, SPAWN_LIFT + (DECK if x <= -33 and z <= 27 else 0), z, RESEARCH))

    # --- Extraction (north): the boss arena. Four pillars, a landing pad where Patient Zero comes
    # down, open ground round it
    for x, z in ((-6, 21), (6, 21), (-7, 32), (7, 32)):
        box("wall", x - 0.9, x + 0.9, 0, WALL, z - 0.9, z + 0.9)
    box("pad", -4.5, 4.5, 0, 0.2, 31, 38)
    glow("glow_red", -4.55, 4.55, 0.1, 0.22, 30.95, 31.05)
    glow("glow_red", -4.55, 4.55, 0.1, 0.22, 37.95, 38.05)
    arena = (0, 0.2, 35)
    for x, z in ((-10, 37), (10, 37), (0, 26)):
        infected.append((x, SPAWN_LIFT, z, EXTRACTION))


# ---------------------------------------------------------------- checks

def standing(solid, x, feet, z):
    return any(b.x0 <= x <= b.x1 and b.z0 <= z <= b.z1 and abs(b.y1 - feet) < 0.01 for b in solid)


def blocked(solid, x, feet, z):
    for b in solid:
        if (b.x0 < x + PLAYER_RADIUS and b.x1 > x - PLAYER_RADIUS and b.z0 < z + PLAYER_RADIUS and b.z1 > z - PLAYER_RADIUS
                and b.y0 < feet + PLAYER_HEIGHT and b.y1 > feet + 0.05):
            return b
    return None


def check(all_boxes):
    problems = []
    solid = [b for b in all_boxes if b.collider] + [d for _, d in doors]
    points = [("spawn", x, y - SPAWN_LIFT, z) for x, y, z, _ in spawns]
    points += [("infected spawn", x, y - SPAWN_LIFT, z) for x, y, z, _ in infected]
    points += [("workshop", x, y, z) for x, y, z in workshops]
    points += [("arena", arena[0], arena[1], arena[2])]
    for kind, x, feet, z in points:
        if not standing(solid, x, feet, z):
            problems.append("%s (%s, %s) isn't standing on anything" % (kind, f(x), f(z)))
        b = blocked(solid, x, feet, z)
        if b is not None:
            problems.append("%s (%s, %s) is blocked by a box at (%s, %s)" % (kind, f(x), f(z), f((b.x0 + b.x1) / 2), f((b.z0 + b.z1) / 2)))
        if abs(x) > HALF - 1 or abs(z) > HALF - 1:
            problems.append("%s (%s, %s) is outside the map" % (kind, f(x), f(z)))
    for x, y, z, _ in spawns:
        if abs(x) > INNER - 1 or abs(z) > INNER - 1:
            problems.append("squad spawn (%s, %s) is outside the Hub" % (f(x), f(z)))
    for b in all_boxes + [d for _, d in doors]:
        if b.material not in MATERIALS:
            problems.append("unknown material " + b.material)
    for d in DOORS:
        if not any(i == d for i, _ in doors):
            problems.append("door %d has no boxes" % d)
    return problems


# ---------------------------------------------------------------- preview

def write_png(path, width, height, pixels):
    raw = b"".join(b"\x00" + bytes(pixels[y * width * 3:(y + 1) * width * 3]) for y in range(height))

    def chunk(kind, data):
        c = struct.pack(">I", len(data)) + kind + data
        return c + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as fh:
        fh.write(png)


def preview(all_boxes, path, scale=8):
    size = int((2 * HALF + 2) * scale)
    pixels = bytearray(size * size * 3)
    top = [-2.0] * (size * size)
    for b in sorted(all_boxes + [d for _, d in doors], key=lambda b: b.y1):
        if (not b.collider and b.material.startswith("glow")) or b.y0 >= OPENING - 0.01:
            continue
        r, g, bl = MATERIALS[b.material][:3]
        shade = min(1.0, 0.75 + b.y1 * 0.05)
        for py in range(max(0, int((HALF + 1 - b.z1) * scale)), min(size, int(math.ceil((HALF + 1 - b.z0) * scale)))):
            for px in range(max(0, int((b.x0 + HALF + 1) * scale)), min(size, int(math.ceil((b.x1 + HALF + 1) * scale)))):
                i = py * size + px
                if b.y1 >= top[i]:
                    top[i] = b.y1
                    pixels[i * 3:i * 3 + 3] = bytes(int(min(255, c * shade * 255)) for c in (r, g, bl))

    def dot(x, z, colour, radius=5):
        cx, cy = (x + HALF + 1) * scale, (HALF + 1 - z) * scale
        for py in range(int(cy - radius), int(cy + radius + 1)):
            for px in range(int(cx - radius), int(cx + radius + 1)):
                d = math.hypot(px - cx, py - cy)
                if 0 <= px < size and 0 <= py < size and d <= radius:
                    pixels[(py * size + px) * 3:(py * size + px) * 3 + 3] = bytes((255, 255, 255) if d > radius - 1.5 else colour)
    for x, _, z, _ in spawns:
        dot(x, z, (112, 203, 255))
    for x, _, z, d in infected:
        dot(x, z, (255, 166, 108) if d == 0 else (180, 90, 60))
    for x, _, z in workshops:
        dot(x, z, (117, 223, 202), 7)
    dot(arena[0], arena[2], (240, 140, 160), 8)
    write_png(path, size, size, pixels)


def main():
    layout()
    problems = check(boxes)
    lines = ["# Generated by Tools/ContainmentMap/generate.py. Don't edit by hand."]
    for name, (r, g, b, a, tex, tile, smooth, kind) in MATERIALS.items():
        lines.append("m %s %s %s %s %s %s %s %s %s" % (name, f(r), f(g), f(b), f(a), tex, f(tile), f(smooth), kind))
    lines += [b.line() for b in boxes]
    for x, y, z, yaw, height, (r, g, b), text in signs:
        lines.append("l %s %s %s %s %s %s %s %s %s" % (f(x), f(y), f(z), f(yaw), f(height), f(r), f(g), f(b), text))
    for d, b in doors:
        cost, effect, name = DOORS[d]
        cx, cy, cz, sx, sy, sz = b.centre_size()
        lines.append("d %d %d %s %s %s %s %s %s %s %s %s" % (d, cost, effect, b.material, f(cx), f(cy), f(cz), f(sx), f(sy), f(sz), name))
    lines += ["s %s %s %s %s" % (f(x), f(y), f(z), f(yaw)) for x, y, z, yaw in spawns]
    lines += ["e %s %s %s %d" % (f(x), f(y), f(z), d) for x, y, z, d in infected]
    lines += ["w %s %s %s" % (f(x), f(y), f(z)) for x, y, z in workshops]
    lines.append("a %s %s %s" % (f(arena[0]), f(arena[1]), f(arena[2])))
    # The map view: high over the Workshop, looking north across the Hub
    lines.append("c 0 62 -58 45 0")
    with open(OUT, "w", newline="\n") as fh:
        fh.write("\n".join(lines) + "\n")
    print("Wrote %s: %d boxes, %d doors, %d squad spawns, %d infected spawns" % (
        os.path.relpath(OUT, ROOT), len(boxes), len(doors), len(spawns), len(infected)))
    if "--preview" in sys.argv:
        preview(boxes, PREVIEW)
        print("Wrote " + os.path.relpath(PREVIEW, ROOT))
    for p in problems:
        print("PROBLEM: " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
