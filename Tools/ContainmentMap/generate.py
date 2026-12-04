#!/usr/bin/env python3
"""Generates Containment 09, the Outbreak map: Assets/Resources/Maps/Containment 09.txt (and
preview.png with --preview).

A lunar research facility in a 3 x 3 grid of sections round a central Hub, where the squad spawns:

    Research (NW)        Extraction (N)    Reactor (NE)
    Containment A (W)    Hub               Containment B (E)
    Cell Block A (SW)    Workshop (S)      Cell Block B (SE)

The Hub, Workshop, both containment labs and both cell blocks are open from the start and make a
loop. The Reactor (250 scrap) and Research (350 scrap, restores power: upgrades cost less) are behind
scrap doors any survivor can unlock. Extraction is the boss arena: its three blast doors open when
the first boss wave starts, which closes the north loop.

The map is built from a small kit (kit.py: boxes that can turn about y, n-sided prisms and rings,
stairs, decks, railings, pipes, beams), the facility's shell (architecture.py: panelled walls,
framed openings and doors, ceilings, floors), props (props.py) and the nine rooms (rooms.py).
validate.py checks it. Everything is written in the Office map format, built by OfficeMap when the
scene loads, plus Outbreak lines: d (door), v (a box shown by a door's state, or moving with it),
e (infected spawn, with the door that opens its section), w (Workshop terminal) and a (where
Patient Zero lands).

Standard library only. Run from the repository root:
    python3 Tools/ContainmentMap/generate.py --preview
"""
import math
import os
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "MapPalette"))
sys.path.insert(0, HERE)
import palette as P  # noqa: E402
import kit  # noqa: E402
import architecture  # noqa: E402
import rooms  # noqa: E402
import validate  # noqa: E402
from kit import HALF, OPENING, f  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "Assets", "Resources", "Maps", "Containment 09.txt")
PREVIEW = os.path.join(HERE, "preview.png")

# Door ids (bit in Manager.OpenDoors) and what opening them does
REACTOR, RESEARCH, EXTRACTION = rooms.REACTOR, rooms.RESEARCH, rooms.EXTRACTION
DOORS = {
    REACTOR: (250, "route", "REACTOR"),
    RESEARCH: (350, "power", "RESEARCH"),
    EXTRACTION: (0, "boss", "EXTRACTION"),
}


def mix(a, b, t):
    """A colour between two palette colours"""
    ca, cb = P.rgb(a), P.rgb(b)
    return tuple(round(ca[i] + (cb[i] - ca[i]) * t, 3) for i in range(3))


def m(colour, texture="none", tile=1.0, smooth=0.15, kind="opaque"):
    rgb = P.rgb(colour) if isinstance(colour, str) else colour
    return (*rgb, 1, texture, tile, smooth, kind)


# Neutrals do most of the work; each section's accent is muted, and floors stay darker than walls
MATERIALS = {
    "floor": m(P.SLATE, "tile", 2.0, 0.15),
    "floor_panel": m(mix(P.DEEP, P.SLATE, 0.45), "tile", 1.0, 0.2),
    "walkway": m(P.STEEL, "tile", 1.0, 0.15),
    "bay_floor": m(P.INK, "tile", 0.5, 0.2),
    "grate": m(P.SLATE, "tile", 0.5, 0.25),
    "pad": m(mix(P.SLATE, P.STEEL, 0.4), "tile", 1.0, 0.2),
    "light_paint": m(P.LIGHT, "none", 1.0, 0.1),
    "edge": m(P.DEEP, "tile", 2.0, 0.1),
    "wall": m(P.HAZE, "panels", 3.0, 0.1),
    "wall_lower": m(P.MIST, "tile", 1.0, 0.1),
    "wall_upper": m(P.MIST, "none", 1.0, 0.1),
    "ceiling": m(P.MIST, "tile", 1.0, 0.1),
    "centre": m(P.LIGHT, "tile", 1.0, 0.2),
    "hull": m(P.LIGHT, "panels", 1.0, 0.3),
    "crate": m(P.MIST, "tile", 0.5, 0.1),
    "cover": m(P.MIST, "tile", 1.0, 0.1),
    "locker": m(P.STEEL, "none", 1.0, 0.25),
    "server": m(P.DEEP, "none", 1.0, 0.3),
    "frame": m(P.SLATE, "none", 1.0, 0.3),
    "steel": m(P.STEEL, "none", 1.0, 0.35),
    "trim": m(P.INK, "none", 1.0, 0.4),
    "scorch": m(mix(P.INK, "#000000", 0.4), "none", 1.0, 0.0),
    "glass": m(P.GLASS, "none", 1.0, 0.85),
    "dark_glass": m(P.INK, "none", 1.0, 0.9),
    "hazard": m(P.OCHRE, "none", 1.0, 0.2),
    "tank": m(P.TEAL, "tile", 1.0, 0.3),
    "steel_cool": m(mix(P.STEEL, P.NAVY, 0.45), "tile", 1.0, 0.3),
    "cell": m(P.ROSE, "tile", 1.0, 0.25),
    "cell_wall": m(mix(P.DEEP, P.ROSE, 0.25), "tile", 1.0, 0.2),
    "ochre": m(mix(P.STEEL, P.OCHRE, 0.55), "tile", 1.0, 0.25),
    "mint": m(mix(P.TEAL, P.LIGHT, 0.35), "tile", 1.0, 0.25),
    "reactor": m(mix(P.DEEP, P.NAVY, 0.3), "tile", 1.0, 0.35),
    "research": m(mix(P.TEAL, P.STEEL, 0.5), "tile", 1.0, 0.25),
    "door": m(P.OCHRE, "tile", 1.0, 0.3),
    "blast": m(P.SIDE_RED, "tile", 1.0, 0.3),
    "glow_white": m(P.LAMP, kind="glow", smooth=0.0),
    "glow_warm": m(P.LAMP_WARM, kind="glow", smooth=0.0),
    "glow_mint": m(P.NEON_MINT, kind="glow", smooth=0.0),
    "glow_teal": m(P.TEAL, kind="glow", smooth=0.0),
    "glow_red": m(P.GLOW_RED, kind="glow", smooth=0.0),
    # Slowly breathing glows (OfficeMap pulses them): the reactor core and restored power
    "pulse_warm": m(P.LAMP_WARM, kind="pulse", smooth=0.0),
    "pulse_mint": m(P.NEON_MINT, kind="pulse", smooth=0.0),
}

# Preview colours for kinds of thing the top-down view should show
PREVIEW_SKIP = ("glow_", "pulse_")


def layout():
    architecture.DOOR_EFFECT.update({d: e for d, (_, e, _) in DOORS.items()})
    rooms.layout()
    architecture.shell(REACTOR, RESEARCH, EXTRACTION)
    architecture.ceilings()
    architecture.floors()
    for axis, at, centre, width in (("x", -13, -6, 5), ("x", -13, 6, 5), ("x", 13, -6, 5), ("x", 13, 6, 5), ("z", -13, 0, 6),
                                    ("z", -13, -26, 5), ("z", -13, 26, 5), ("x", -13, -26, 5), ("x", 13, -26, 5)):
        architecture.threshold(axis, at, centre, width)
    architecture.beams("conta", "z", (-26.5,))
    architecture.beams("contb", "x", (-6.5, 6.5))
    architecture.beams("cella", "x", (-26.5,))
    architecture.beams("cellb", "z", (25.5,))
    architecture.beams("workshop", "z", (-4.5, 4.5))
    architecture.beams("research", "x", (22.0,))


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


def preview(path, scale=8):
    """Top down: what stands below the lintels, shaded by height"""
    size = int((2 * HALF + 2) * scale)
    pixels = bytearray(size * size * 3)
    top = [-2.0] * (size * size)
    shown = [b for b in kit.boxes if b.material != "-"] + [d for _, d in kit.doors]
    for b in sorted(shown, key=lambda b: b.y1):
        if b.material.startswith(PREVIEW_SKIP) or b.y0 >= OPENING - 0.01:
            continue
        r, g, bl = MATERIALS[b.material][:3]
        shade = min(1.0, 0.72 + b.y1 * 0.06)
        colour = bytes(int(min(255, c * shade * 255)) for c in (r, g, bl))
        for py in range(max(0, int((HALF + 1 - b.z1) * scale)), min(size, int(math.ceil((HALF + 1 - b.z0) * scale)))):
            for px in range(max(0, int((b.x0 + HALF + 1) * scale)), min(size, int(math.ceil((b.x1 + HALF + 1) * scale)))):
                i = py * size + px
                if b.y1 >= top[i] and (not b.yaw or b.covers(px / scale - HALF - 1, HALF + 1 - py / scale)):
                    top[i] = b.y1
                    pixels[i * 3:i * 3 + 3] = colour

    def dot(x, z, colour, radius=5):
        cx, cy = (x + HALF + 1) * scale, (HALF + 1 - z) * scale
        for py in range(int(cy - radius), int(cy + radius + 1)):
            for px in range(int(cx - radius), int(cx + radius + 1)):
                d = math.hypot(px - cx, py - cy)
                if 0 <= px < size and 0 <= py < size and d <= radius:
                    pixels[(py * size + px) * 3:(py * size + px) * 3 + 3] = bytes((255, 255, 255) if d > radius - 1.5 else colour)
    for x, _, z, _ in kit.spawns:
        dot(x, z, (112, 203, 255))
    for x, _, z, d in kit.infected:
        dot(x, z, (255, 166, 108) if d == 0 else (180, 90, 60))
    for x, _, z in kit.workshops:
        dot(x, z, (117, 223, 202), 7)
    for x, _, z in kit.arena:
        dot(x, z, (240, 140, 160), 8)
    write_png(path, size, size, pixels)


# ---------------------------------------------------------------- output

# The map view: outside the south-west corner, looking north-east across the Hub to the reactor and hangar
CAMERA = (-36.0, 27.0, -58.0, 24.0, 32.0)


def main():
    layout()
    problems = validate.check(MATERIALS, sorted(DOORS))
    lines = ["# Generated by Tools/ContainmentMap/generate.py. Don't edit by hand."]
    for name, (r, g, b, a, tex, tile, smooth, kind) in MATERIALS.items():
        lines.append("m %s %s %s %s %s %s %s %s %s" % (name, f(r), f(g), f(b), f(a), tex, f(tile), f(smooth), kind))
    lines += [b.line() for b in kit.boxes]
    for x, y, z, yaw, height, (r, g, b), text in kit.signs:
        lines.append("l %s %s %s %s %s %s %s %s %s" % (f(x), f(y), f(z), f(yaw % 360), f(height), f(r), f(g), f(b), text))
    for d, b in kit.doors:
        cost, effect, name = DOORS[d]
        lines.append("d %d %d %s %s %s %s" % (d, cost, effect, b.material, b.fields(), name))
    for d, state, b in kit.door_visuals:
        lines.append("v %d %s %s %s%s" % (d, state, b.material, b.fields(), " " + f(b.yaw) if b.yaw else ""))
    lines += ["s %s %s %s %s" % (f(x), f(y), f(z), f(yaw)) for x, y, z, yaw in kit.spawns]
    lines += ["e %s %s %s %d" % (f(x), f(y), f(z), d) for x, y, z, d in kit.infected]
    lines += ["w %s %s %s" % (f(x), f(y), f(z)) for x, y, z in kit.workshops]
    for x, y, z in kit.arena:
        lines.append("a %s %s %s" % (f(x), f(y), f(z)))
    lines.append("c %s %s %s %s %s" % tuple(f(v) for v in CAMERA))
    # Merge meshes by quadrant: about 150 draw groups instead of about 350 in 32 m squares
    lines.append("g 48")
    with open(OUT, "w", newline="\n") as fh:
        fh.write("\n".join(lines) + "\n")
    solid = sum(1 for b in kit.boxes if b.collider)
    print("Wrote %s: %d boxes (%d with colliders, %d turned), %d door blocks, %d door visuals, %d signs, %d squad spawns, %d infected spawns" % (
        os.path.relpath(OUT, ROOT), len(kit.boxes), solid, sum(1 for b in kit.boxes if b.yaw), len(kit.doors),
        len(kit.door_visuals), len(kit.signs), len(kit.spawns), len(kit.infected)))
    if "--preview" in sys.argv:
        preview(PREVIEW)
        print("Wrote " + os.path.relpath(PREVIEW, ROOT))
    for p in problems:
        print("PROBLEM: " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
