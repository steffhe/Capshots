#!/usr/bin/env python3
"""Generates the ten-area, 140 x 120 m, three-level Containment 09 map and its top-down preview.

The facility layout lives in facility.py and uses kit.py and props.py. validate.py checks bounds,
spawn points, traversal in every door order and the launch pads' flights (--movement adds the slower
jump and air-dash reach check). The map is written in OfficeMap's format plus Outbreak
lines: d (door), v (door-state detail), e (infected spawn by door), w (Workshop terminal), q/r
(Reactor objective), n (energy refill), j (launch pad) and a (Patient Zero's arena); and for the
visual identity z (atmosphere zone), k (kinetic group) and x (a box moving with a kinetic group).

Standard library only. Run from the repository root:
    python3 Tools/ContainmentMap/generate.py --preview [--movement]
"""
import math
import os
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "MapPalette"))
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "MapCheck"))
sys.path.insert(0, HERE)
import mapgeom  # noqa: E402
import palette as P  # noqa: E402
import kit  # noqa: E402
import facility  # noqa: E402
import validate  # noqa: E402
from kit import f  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "Assets", "Resources", "Maps", "Containment 09.txt")
PREVIEW = os.path.join(HERE, "preview.png")

# Door ids (bits in Manager.OpenDoors) and what opening them does
DOORS = {
    1: (750, "route", "ENGINEERING"),
    2: (750, "route", "CREW QUARTERS"),
    3: (1000, "route", "CENTRAL HUB"),
    4: (1250, "route", "RESEARCH LAB"),
    5: (1250, "route", "REACTOR"),
    6: (1500, "powered", "BIODOME"),
    7: (1500, "powered", "CARGO YARD"),
    8: (2000, "route", "OBSERVATORY"),
    9: (2000, "vault", "CONTAINMENT VAULT"),
    10: (500, "powered", "LABORATORY ACCESS"),
    11: (500, "powered", "REACTOR ACCESS"),
    12: (500, "powered", "HUB TRANSIT"),
    13: (2000, "route", "OBSERVATORY EAST"),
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
    # Slowly breathing glows (OfficeMap pulses them): warnings and restored power
    "pulse_warm": m(P.LAMP_WARM, kind="pulse", smooth=0.0),
    "pulse_mint": m(P.NEON_MINT, kind="pulse", smooth=0.0),
    # The reactor's column of plasma (OfficeMap draws it with Resources/ReactorCore.shader)
    "reactor_core": m(P.LAMP_WARM, kind="glow", smooth=0.0),
    "moss": m(P.MOSS, "tile", 1.0, 0.05),
    "leaf": m(P.LEAF, "none", 1.0, 0.1),
    "leaf_dark": m(P.LEAF_DARK, "none", 1.0, 0.1),
    "bark": m(P.BARK, "tile", 1.0, 0.1),
    # The infection's growths (shown from infection stage 1)
    "corruption": m("#4A1640", "tile", 1.0, 0.6),
    "corruption_glow": m("#E0408C", kind="pulse", smooth=0.0),
    # Outside: the regolith round the buildings, rocks, roof membranes and solar panels
    "regolith": m("#5E5C59", "gravel", 2.0, 0.05),
    "regolith_dark": m("#45433F", "gravel", 1.0, 0.05),
    "roof": m(mix(P.STEEL, P.SLATE, 0.55), "panels", 2.0, 0.2),
    "solar": m("#1C2C52", "tile", 0.5, 0.75),
}

# Outbreak machines by CoopMod value (Manager.StationColor matches): a glow and a breathing light each
STATIONS = ("#5AB4FF", "#FFD54A", "#6EF08E", "#FF8E3C", "#FF63D8", "#C08CFF", "#7CF4FF")
for _kind, _colour in enumerate(STATIONS):
    MATERIALS["station_%d" % _kind] = m(_colour, kind="glow", smooth=0.0)
    MATERIALS["station_pulse_%d" % _kind] = m(_colour, kind="pulse", smooth=0.0)

# Each area's palette (base, accent, light) -> {area}_floor, _wall, _accent and _glow
AREAS = {
    "landing": ("#6B7A8F", "#C0935B", "#D8DEE6"),
    "workshop": ("#47525C", "#D4A456", "#7899A8"),
    "crew": ("#4F6460", "#E39B7B", "#9FD9C9"),
    "hub": ("#55606E", "#63D6C1", "#DCE6EF"),
    "labs": ("#573B6B", "#A97BE0", "#8FD1A5"),
    "reactor": ("#222B38", "#EBA33F", "#F07D59"),
    "biodome": ("#2A5E48", "#6BA957", "#BCE09A"),
    "observatory": ("#1E2E52", "#6CC8E8", "#AFBBEE"),
    "cargo": ("#545B6B", "#A9B6D0", "#D9BCA1"),
    "vault": ("#321A36", "#B83A6E", "#E37A92"),
}
for _area, (_base, _accent, _light) in AREAS.items():
    MATERIALS[_area + "_floor"] = m(mix(_base, P.DEEP, 0.5), "tile", 2.0, 0.15)
    MATERIALS[_area + "_wall"] = m(mix(_base, P.HAZE, 0.45), "panels", 3.0, 0.1)
    MATERIALS[_area + "_panel"] = m(mix(_base, P.DEEP, 0.3), "panels", 1.0, 0.2)
    MATERIALS[_area + "_accent"] = m(_accent, "tile", 1.0, 0.25)
    MATERIALS[_area + "_glow"] = m(_light, kind="glow", smooth=0.0)

# Each area's mood (ContainmentAtmosphere blends to it round the camera): fog colour and density,
# ambience loop (GameSfx.Ambience), dark until Reactor power is restored, and ambient brightness.
# The ambient light is the scene's sky tinted 35% toward the area's light.
SKY = (0.62, 0.66, 0.74)
ATMOSPHERE = {
    "landing": ("#8E9AA8", 0.006, "hangar", False, 1.0),
    "workshop": ("#7F7766", 0.006, "machinery", False, 0.98),
    "crew": ("#7F9690", 0.004, "quarters", False, 0.98),
    "hub": ("#93A6B5", 0.004, "hub", False, 1.05),
    "labs": ("#6E5A80", 0.006, "labs", True, 0.95),
    "reactor": ("#8A5A40", 0.006, "reactor", True, 0.9),
    "biodome": ("#4F7A5A", 0.007, "biodome", True, 0.98),
    "observatory": ("#5A6B9A", 0.003, "observatory", True, 0.92),
    "cargo": ("#8C9BB8", 0.003, "cargo", True, 1.0),
    "vault": ("#6A3050", 0.008, "vault", True, 0.78),
    "tunnels": ("#5C5048", 0.009, "machinery", True, 0.72),
}
AREA_LIGHT = {area: light for area, (_, _, light) in AREAS.items()}
AREA_LIGHT["tunnels"] = "#F0A060"


def zones():
    """Atmosphere zones from facility.ZONES and ATMOSPHERE"""
    for area, rects in facility.ZONES.items():
        fog, density, sound, dark, bright = ATMOSPHERE[area]
        light = P.rgb(AREA_LIGHT[area])
        ambient = tuple(round(min(1.0, (SKY[i] + (light[i] - SKY[i]) * 0.35) * bright), 3) for i in range(3))
        for r in rects:
            x0, x1, z0, z1 = r[:4]
            y0, y1 = r[4:] if len(r) > 4 else (-5.0, 12.0)
            kit.zone(area, x0, x1, y0, y1, z0, z1, ambient, P.rgb(fog), density, sound, dark)


# Preview colours for kinds of thing the top-down view should show
PREVIEW_SKIP = ("glow_", "pulse_", "station_")


def layout():
    facility.layout(DOORS)
    zones()
    clean_geometry()
    validate.HALF = facility.X_HALF
    validate.X_HALF = facility.X_HALF
    validate.Z_HALF = facility.Z_HALF
    validate.MAX_HEIGHT = facility.WALL_HEIGHT + 8.5


def clean_geometry():
    """Tools/MapCheck: drops duplicate and buried boxes and pushes coplanar faces (z-fighting)
    apart, so the layout code can place trims and panels flush without flicker."""
    looks = {name: m for name, m in MATERIALS.items()}
    shapes = []
    for i, b in enumerate(kit.boxes):
        kind = MATERIALS[b.material][7] if b.material in MATERIALS else "none"
        flags = "o" if b.material == "-" else ("" if b.collider else "n") or "-"
        shapes.append(mapgeom.Box(b.material, (b.cx, b.cy, b.cz), (b.sx, b.sy, b.sz), b.yaw, b.collider,
                                  b.material != "-", kind, flags, "b", i))
    fixed = mapgeom.resolve(shapes, looks, nudge=0.009)  # survives f()'s 3 decimals
    out = []
    for g, b in zip(shapes, kit.boxes):
        if g.removed:
            continue
        nb = kit.Box(g.mat, g.c[0], g.c[1], g.c[2], g.s[0], g.s[1], g.s[2], b.collider, b.shadows, g.yaw)
        out.append(nb)
    kit.boxes[:] = out
    print("Geometry: %s" % (", ".join("%s %d" % kv for kv in sorted(fixed.items())) or "clean"))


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
    width = int((2 * facility.X_HALF + 2) * scale)
    height = int((2 * facility.Z_HALF + 2) * scale)
    pixels = bytearray(width * height * 3)
    top = [-2.0] * (width * height)
    shown = [b for b in kit.boxes if b.material != "-"] + [d for _, d in kit.doors]
    for b in sorted(shown, key=lambda b: b.y1):
        if b.material.startswith(PREVIEW_SKIP) or b.y0 >= facility.OPENING_HEIGHT - 0.01:
            continue
        r, g, bl = MATERIALS[b.material][:3]
        shade = min(1.0, 0.72 + b.y1 * 0.06)
        colour = bytes(int(min(255, c * shade * 255)) for c in (r, g, bl))
        for py in range(max(0, int((facility.Z_HALF + 1 - b.z1) * scale)), min(height, int(math.ceil((facility.Z_HALF + 1 - b.z0) * scale)))):
            for px in range(max(0, int((b.x0 + facility.X_HALF + 1) * scale)), min(width, int(math.ceil((b.x1 + facility.X_HALF + 1) * scale)))):
                i = py * width + px
                if b.y1 >= top[i] and (not b.yaw or b.covers(px / scale - facility.X_HALF - 1, facility.Z_HALF + 1 - py / scale)):
                    top[i] = b.y1
                    pixels[i * 3:i * 3 + 3] = colour

    def dot(x, z, colour, radius=5):
        cx, cy = (x + facility.X_HALF + 1) * scale, (facility.Z_HALF + 1 - z) * scale
        for py in range(int(cy - radius), int(cy + radius + 1)):
            for px in range(int(cx - radius), int(cx + radius + 1)):
                d = math.hypot(px - cx, py - cy)
                if 0 <= px < width and 0 <= py < height and d <= radius:
                    pixels[(py * width + px) * 3:(py * width + px) * 3 + 3] = bytes((255, 255, 255) if d > radius - 1.5 else colour)
    for x, _, z, _ in kit.spawns:
        dot(x, z, (112, 203, 255))
    for x, _, z, d in kit.infected:
        dot(x, z, (255, 166, 108) if d == 0 else (180, 90, 60))
    for x, _, z in kit.workshops:
        dot(x, z, (117, 223, 202), 7)
    for x, _, z in kit.cooling_terminals:
        dot(x, z, (255, 190, 110), 6)
    for kind, _, (x, _, z), _ in kit.stations:
        dot(x, z, tuple(int(STATIONS[kind][i:i + 2], 16) for i in (1, 3, 5)), 6)
    if kit.power_console is not None:
        dot(kit.power_console[0], kit.power_console[2], (255, 100, 100), 7)
    for x, _, z in kit.arena:
        dot(x, z, (240, 140, 160), 8)
    for _, x, _, z, _ in kit.quest:
        dot(x, z, (115, 235, 255), 4)
    for kind, _, _, x, _, z in kit.facility_anchors:
        colour = {"utility": (255, 206, 100), "contract": (255, 126, 90), "archive": (180, 155, 230),
                  "relay": (120, 230, 175), "pickup": (220, 220, 220), "cache": (170, 240, 255)}[kind]
        dot(x, z, colour, 3)
    write_png(path, width, height, pixels)


# ---------------------------------------------------------------- output

# The map view: outside the south-west corner, looking north-east across the Hub to the reactor and hangar
CAMERA = (-78.0, 55.0, -92.0, 24.0, 38.0)


def main():
    layout()
    problems = validate.check(MATERIALS, sorted(DOORS), {d: effect for d, (_, effect, _) in DOORS.items()})
    if "--movement" in sys.argv:
        problems += validate.movement(sorted(DOORS))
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
    lines += ["q %s %s %s" % (f(x), f(y), f(z)) for x, y, z in kit.cooling_terminals]
    if kit.power_console is not None:
        lines.append("r %s %s %s" % tuple(f(v) for v in kit.power_console))
    if kit.ammo_station is not None:
        lines.append("n %s %s %s" % tuple(f(v) for v in kit.ammo_station))
    for position, velocity, landing in kit.launch_pads:
        lines.append("j %s" % " ".join(f(v) for v in position + velocity + landing))
    for center, size, phase, paid, _ in kit.traps:
        lines.append("t %s %d%s" % (" ".join(f(v) for v in center + size), phase, " paid" if paid else ""))
    for kind, _, position, emblem in kit.stations:
        lines.append("u %d %s" % (kind, " ".join(f(v) for v in position + emblem)))
    for x, y, z in kit.arena:
        lines.append("a %s %s %s" % (f(x), f(y), f(z)))
    for kind, x, y, z, _ in kit.quest:
        lines.append("o %s %s %s %s" % (kind, f(x), f(y), f(z)))
    for kind, index, door, x, y, z in kit.facility_anchors:
        lines.append("h %s %d %d %s %s %s" % (kind, index, door, f(x), f(y), f(z)))
    for name, (x0, x1, y0, y1, z0, z1), ambient, fog, density, sound, dark in kit.zones:
        lines.append("z %s %s %s %s %s %s %s %s %s %s %s %d" % (
            name, f(x0), f(x1), f(y0), f(y1), f(z0), f(z1), " ".join(f(v) for v in ambient),
            " ".join(f(v) for v in fog), f(density), sound, 1 if dark else 0))
    for gid, motion, power, pivot, axis, speed, amount, phase in kit.kinetics:
        lines.append("k %d %s %s %s %s %s %s %s" % (gid, motion, power, " ".join(f(v) for v in pivot),
                                                   " ".join(f(v) for v in axis), f(speed), f(amount), f(phase)))
    for gid, b in kit.parts:
        lines.append("x %d %s %s%s" % (gid, b.material, b.fields(), " " + f(b.yaw) if b.yaw else ""))
    lines.append("c %s %s %s %s %s" % tuple(f(v) for v in CAMERA))
    # Merge meshes by quadrant (the map spans about +-70 m, so 72 m cells split it only at the
    # centre): about 230 draw groups instead of about 460 in 48 m squares
    lines.append("g 72")
    with open(OUT, "w", newline="\n") as fh:
        fh.write("\n".join(lines) + "\n")
    solid = sum(1 for b in kit.boxes if b.collider)
    print("Wrote %s: %d boxes (%d with colliders, %d turned), %d door blocks, %d door visuals, %d signs, %d squad spawns, %d infected spawns, %d zones, %d kinetic groups (%d parts)" % (
        os.path.relpath(OUT, ROOT), len(kit.boxes), solid, sum(1 for b in kit.boxes if b.yaw), len(kit.doors),
        len(kit.door_visuals), len(kit.signs), len(kit.spawns), len(kit.infected), len(kit.zones), len(kit.kinetics),
        len(kit.parts)))
    if "--preview" in sys.argv:
        preview(PREVIEW)
        print("Wrote " + os.path.relpath(PREVIEW, ROOT))
    for p in problems:
        print("PROBLEM: " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
