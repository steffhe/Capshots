"""Greybox layout for Containment 09, a 140 x 120 m lunar facility on three levels: the ground
floor (y 0), the Central Hub's balconies (y 5) and the underground (y -4: two maintenance tunnels,
the Reactor pit and the sunken, circular Containment Vault). Each of the ten areas has its own room
shape and palette ({area}_floor/_wall/_accent/_glow, defined in generate.py's AREAS). Every room
builds its own walls; corridors and skybridges join them, and the gated openings are the doors.
Visual identity: each area is an atmosphere zone (ZONES; generate.py gives the moods), machinery
moves (kinetic groups: spinning reactor rings, fans, faulty robot arms, the cargo crane), the story
is told in props (abandoned caps, clawed quarantine warnings, drones floating in their tanks, Patient
Zero's wreckage), and the infection grows across the floors in three stages (door visuals -10..-12).
Used by generate.py; validate.py checks it."""
import math
import kit
from kit import box, deco, glow, obox, ngon, ring, stairs, deck, railing, sign, stripes, column, collider_only, kinetic
from props import (crate, crate_stack, console, lab_table, lockers, drone_shell, robot_arm, floor_arm,
                   warning_panel, tank, bay, vent, debris, mod_station, ceiling_fan, beacon, abandoned_cap,
                   scratched_warning, floating_debris, growth, LAMP, WARM, RED_TEXT)

X_HALF, Z_HALF = 70.0, 60.0
WALL_HEIGHT, WALL_THICKNESS, OPENING_HEIGHT = 6.0, 1.0, 4.5
LOWER = -4.0            # the underground floor
HATCH_HEIGHT = 3.0      # tunnel and hatch gates
BALCONY = 5.0           # the Hub's upper level
door_effects = {}

# Atmosphere zones (x0, x1, z0, z1[, y0, y1]): where each area's mood holds. The smallest zone
# round the camera wins, so corridors and the tunnels take over from the rooms they pass by or under.
ZONES = {
    "landing": ((-16, 16, -60, -36), (-22, 22, -53, -47)),
    "workshop": ((-48, -22, -60, -40), (-30, -24, -40, -19)),
    "crew": ((22, 48, -60, -40), (24, 30, -40, -19)),
    "hub": ((-18, 18, -32, -4), (-24, -18, -25, -19), (18, 24, -25, -19), (-3, 3, -4, 2)),
    "labs": ((-54, -30, -16, 8), (-30, -18, -14, -8), (-47, -41, 8, 14)),
    "reactor": ((30, 58, -16, 12), (18, 30, -14, -8), (41, 47, 12, 18)),
    "biodome": ((-69, -34, 14, 47), (-34, -14, 21, 27)),
    "observatory": ((-14, 14, 2, 30),),
    "cargo": ((30, 69.5, 18, 59.5), (14, 30, 21, 27)),
    "vault": ((-16, 16, 30.5, 61),),
    "tunnels": ((-45, -41, -50, -6, -5, -0.5), (41, 45, -50, -10, -5, -0.5)),
}

# Openings in the ground slab: the Reactor pit, the Vault pit and the three tunnel stairwells
HOLES = [
    (36.0, 52.0, -10.0, 6.0),
    (-11.5, 11.5, 33.5, 56.5),
    (-45.0, -41.0, -50.0, -42.0),
    (-45.0, -41.0, -14.0, -6.0),
    (41.0, 45.0, -50.0, -42.0),
]


# ---------------------------------------------------------------- helpers

def _rects_minus(x0, x1, z0, z1, holes):
    """The rectangle x0..x1, z0..z1 less the holes, as rectangles (strips merged where they match)"""
    xs = sorted({x0, x1} | {v for h in holes for v in h[:2] if x0 < v < x1})
    strips = []
    for xa, xb in zip(xs, xs[1:]):
        cuts = sorted((max(z0, h[2]), min(z1, h[3])) for h in holes
                      if h[0] < xb and h[1] > xa and h[2] < z1 and h[3] > z0)
        spans, at = [], z0
        for c0, c1 in cuts:
            if c0 > at:
                spans.append((at, c0))
            at = max(at, c1)
        if at < z1:
            spans.append((at, z1))
        if strips and strips[-1][1] == xa and strips[-1][2] == spans:
            strips[-1][1] = xb
        else:
            strips.append([xa, xb, spans])
    return [(xa, xb, c0, c1) for xa, xb, spans in strips for c0, c1 in spans]


def _tint(material, x0, x1, z0, z1, y=0.0):
    """A floor finish (no collider) that leaves the slab's holes open"""
    for xa, xb, za, zb in _rects_minus(x0, x1, z0, z1, HOLES):
        deco(material, xa, xb, y + 0.004, y + 0.018, za, zb)


def _gate(axis, at, center, width, door_id, y=0.0, height=OPENING_HEIGHT):
    """A door block in an opening of a wall on axis ("x": the wall runs along z at x = at)"""
    material = "blast" if door_effects[door_id] == "boss" else "door"
    if axis == "x":
        body = kit.Box(material, at, y + height / 2, center, 1.2, height, width, True, True)
    else:
        body = kit.Box(material, center, y + height / 2, at, width, height, 1.2, True, True)
    kit.doors.append((door_id, body))
    ly0, ly1 = y + height - 0.75, y + height - 0.35
    for side in (-1, 1):
        a0, a1 = sorted((at + side * 0.58, at + side * 0.65))
        for state, light in (("closed", "glow_red"), ("open", "glow_mint")):
            if axis == "x":
                kit.state_box(door_id, state, light, a0, a1, ly0, ly1, center - 0.45, center + 0.45)
            else:
                kit.state_box(door_id, state, light, center - 0.45, center + 0.45, ly0, ly1, a0, a1)
    h0, h1 = y + height * 0.42, y + height * 0.5
    if axis == "x":
        kit.state_box(door_id, "leaf", "hazard", at - 0.62, at + 0.62, h0, h1, center - width / 2, center + width / 2)
    else:
        kit.state_box(door_id, "leaf", "hazard", center - width / 2, center + width / 2, h0, h1, at - 0.62, at + 0.62)


def _wall(axis, at, a0, a1, openings=(), y0=0.0, y1=WALL_HEIGHT, material="wall", inner=0, accent=None,
          opening_height=OPENING_HEIGHT):
    """A wall on the line at ("x": along z at x = at; "z": along x at z = at) from a0 to a1, with
    openings (centre, width, door id or None) under lintels. inner (+1/-1) is the side that faces
    into the room, where accent draws a band and the skirting"""
    t = WALL_THICKNESS / 2

    def put(mat, u0, u1, v0, v1, d0=-t, d1=t, solid=True):
        if u1 - u0 < 0.01:
            return
        if axis == "x":
            box(mat, at + d0, at + d1, v0, v1, u0, u1, solid, solid)
        else:
            box(mat, u0, u1, v0, v1, at + d0, at + d1, solid, solid)

    def segment(u0, u1):
        put(material, u0, u1, y0, y1)
        if inner and accent and u1 - u0 > 0.3:
            d0, d1 = sorted((inner * t, inner * (t + 0.04)))
            put(accent, u0, u1, y0 + 2.9, y0 + 3.05, d0, d1, False)
            put("trim", u0, u1, y0, y0 + 0.22, d0, d1, False)

    cur = a0
    for center, width, door_id in sorted(openings, key=lambda o: o[0]):
        a, b = center - width / 2, center + width / 2
        segment(cur, a)
        if y1 > y0 + opening_height:
            put(material, a, b, y0 + opening_height, y1)
        for edge in (a, b):
            put("trim", edge - 0.15, edge + 0.15, y0, y0 + opening_height + 0.2, -t - 0.08, t + 0.08, False)
        if door_id is not None:
            _gate(axis, at, center, width, door_id, y0, opening_height)
        cur = b
    segment(cur, a1)


def _label(x, y, z, facing, height, colour, text):
    """Text readable from the facing direction (degrees: 0 = +z, 90 = +x)"""
    sign(x, y, z, facing + 180.0, height, colour, text)


def _room(area, x0, x1, z0, z1, name, openings=None, chamfers=None, height=WALL_HEIGHT, skip=(),
          name_side="n", floor=True, ceiling=True):
    """A room whose walls stand on the lines x0, x1, z0 and z1, corners cut by chamfers
    ({"sw": size, ...}), sides in skip left for the caller"""
    openings, chamfers = openings or {}, chamfers or {}
    c = lambda k: chamfers.get(k, 0.0)
    wall, accent = area + "_wall", area + "_accent"
    if "s" not in skip:
        _wall("z", z0, x0 + c("sw"), x1 - c("se"), openings.get("s", ()), 0, height, wall, 1, accent)
    if "n" not in skip:
        _wall("z", z1, x0 + c("nw"), x1 - c("ne"), openings.get("n", ()), 0, height, wall, -1, accent)
    if "w" not in skip:
        _wall("x", x0, z0 + c("sw"), z1 - c("nw"), openings.get("w", ()), 0, height, wall, 1, accent)
    if "e" not in skip:
        _wall("x", x1, z0 + c("se"), z1 - c("ne"), openings.get("e", ()), 0, height, wall, -1, accent)
    for corner, size in chamfers.items():
        cx = x0 + size / 2 if corner[1] == "w" else x1 - size / 2
        cz = z0 + size / 2 if corner[0] == "s" else z1 - size / 2
        yaw = 45 if corner in ("sw", "ne") else -45
        obox(wall, cx, height / 2, cz, size * math.sqrt(2) + 1, height, 1, yaw, True, True)
        obox(accent, cx, 2.975, cz, size * math.sqrt(2) - 0.4, 0.15, 1.08, yaw)
    if floor:
        _tint(area + "_floor", x0 + 0.5, x1 - 0.5, z0 + 0.5, z1 - 0.5)
        for xx in (x0 + 1.4, x1 - 1.4):
            _tint(accent, xx - 0.1, xx + 0.1, z0 + 1.4 + c("s" + ("w" if xx < 0 else "e")), z1 - 1.4, 0.016)
    if ceiling:
        band = 2.2
        deco("ceiling", x0 + 0.5, x1 - 0.5, height - 0.3, height - 0.1, z0 + 0.5, z0 + 0.5 + band)
        deco("ceiling", x0 + 0.5, x1 - 0.5, height - 0.3, height - 0.1, z1 - 0.5 - band, z1 - 0.5)
        deco("ceiling", x0 + 0.5, x0 + 0.5 + band, height - 0.3, height - 0.1, z0 + 0.5 + band, z1 - 0.5 - band)
        deco("ceiling", x1 - 0.5 - band, x1 - 0.5, height - 0.3, height - 0.1, z0 + 0.5 + band, z1 - 0.5 - band)
        for zz in (z0 + 0.5 + band, z1 - 0.5 - band):
            glow(area + "_glow", x0 + 0.5 + band, x1 - 0.5 - band, height - 0.34, height - 0.3, zz - 0.08, zz + 0.08)
    cx, cz = (x0 + x1) / 2, (z0 + z1) / 2
    y = min(height - 0.9, 5.3)
    if name_side == "n":
        _label(cx, y, z1 - 0.56, 180, 0.5, LAMP, name)
    elif name_side == "s":
        _label(cx, y, z0 + 0.56, 0, 0.5, LAMP, name)
    elif name_side == "w":
        _label(x0 + 0.56, y, cz, 90, 0.5, LAMP, name)
    else:
        _label(x1 - 0.56, y, cz, 270, 0.5, LAMP, name)


def _corridor(area, axis, a0, a1, c0, c1, height=WALL_HEIGHT, openings=None):
    """A roofed passage along axis from a0 to a1 between walls on the lines c0 and c1 (openings:
    {line: [(centre, width, door id or None)]} for side turns)"""
    wall = area + "_wall"
    other = "z" if axis == "x" else "x"
    for c in (c0, c1):
        _wall(other, c, a0, a1, (openings or {}).get(c, ()), 0, height, wall)
    if axis == "x":
        x0, x1, z0, z1 = a0, a1, c0 + 0.5, c1 - 0.5
    else:
        x0, x1, z0, z1 = c0 + 0.5, c1 - 0.5, a0, a1
    _tint(area + "_floor", x0, x1, z0, z1)
    deco("ceiling", x0, x1, 4.6, 4.8, z0, z1)
    if axis == "x":
        glow(area + "_glow", x0, x1, 4.56, 4.6, (z0 + z1) / 2 - 0.12, (z0 + z1) / 2 + 0.12)
        deco(area + "_accent", x0, x1, 0.018, 0.03, z0, z0 + 0.15)
        deco(area + "_accent", x0, x1, 0.018, 0.03, z1 - 0.15, z1)
    else:
        glow(area + "_glow", (x0 + x1) / 2 - 0.12, (x0 + x1) / 2 + 0.12, 4.56, 4.6, z0, z1)
        deco(area + "_accent", x0, x0 + 0.15, 0.018, 0.03, z0, z1)
        deco(area + "_accent", x1 - 0.15, x1, 0.018, 0.03, z0, z1)


def _skybridge(area, x0, x1, z0, z1):
    """A glazed bridge along x between walls on the lines z0 and z1: low wall, glass, frame and roof"""
    wall = area + "_wall"
    for z in (z0, z1):
        box(wall, x0, x1, 0, 1.1, z - 0.5, z + 0.5)
        box("glass", x0, x1, 1.1, 4.5, z - 0.12, z + 0.12)
        box("frame", x0, x1, 4.5, 5.2, z - 0.5, z + 0.5)
        n = max(1, int(round((x1 - x0) / 3.0)))
        for i in range(n + 1):
            x = x0 + (x1 - x0) * i / n
            deco("frame", x - 0.12, x + 0.12, 1.1, 4.5, z - 0.2, z + 0.2)
        glow(area + "_glow", x0, x1, 1.05, 1.1, z - 0.55 if z == z0 else z + 0.5, z - 0.5 if z == z0 else z + 0.55)
    deco("glass", x0, x1, 5.0, 5.08, z0, z1)
    for i in range(int((x1 - x0) / 3.0) + 1):
        x = x0 + 1.5 + 3.0 * i
        if x < x1:
            deco("frame", x - 0.1, x + 0.1, 5.0, 5.2, z0, z1)
    _tint(area + "_floor", x0, x1, z0 + 0.5, z1 - 0.5)
    stripes("x", x0, x1, (z0 + z1) / 2 - 0.1, (z0 + z1) / 2 + 0.1, 0.018, 0.03, (area + "_accent", "trim"), 1.0)


def _hatch(sx0, sx1, sz0, sz1, gate_side, door_id, area, label):
    """A hatch house round a tunnel stairwell (sx0..sx1, sz0..sz1), its gate on the gate_side ("s"/"n")"""
    wall = area + "_wall"
    if gate_side == "s":
        gz, zlo, zhi, far = sz0 - 0.6, sz0 - 1.2, sz1 + 0.5, (sz1, sz1 + 0.5)
    else:
        gz, zlo, zhi, far = sz1 + 0.6, sz0 - 0.5, sz1 + 1.2, (sz0 - 0.5, sz0)
    for xa, xb in ((sx0 - 0.5, sx0), (sx1, sx1 + 0.5)):
        box(wall, xa, xb, 0, 3.5, zlo, zhi)
        deco("hazard", xa - 0.02, xb + 0.02, 0.0, 0.3, zlo, zhi)
    box(wall, sx0 - 0.5, sx1 + 0.5, 0, 3.5, *far)
    _gate("z", gz, (sx0 + sx1) / 2, sx1 - sx0, door_id, 0.0, HATCH_HEIGHT)
    box(wall, sx0, sx1, HATCH_HEIGHT, 3.5, gz - 0.6, gz + 0.6)
    box("frame", sx0 - 0.6, sx1 + 0.6, 3.5, 3.7, zlo - 0.1, zhi + 0.1)
    glow("glow_warm", sx0 - 0.6, sx1 + 0.6, 3.46, 3.5, zlo - 0.12, zlo - 0.06)
    glow("glow_warm", sx0 - 0.6, sx1 + 0.6, 3.46, 3.5, zhi + 0.06, zhi + 0.12)
    facing = 180 if gate_side == "s" else 0
    _label((sx0 + sx1) / 2, 3.25, zlo - 0.02 if gate_side == "s" else zhi + 0.02, facing, 0.24, WARM, label)


def _tunnel(x0, x1, z0, z1, close=("s", "n")):
    """An underground passage (floor at LOWER, the slab as its ceiling) between x0 and x1"""
    box("grate", x0, x1, LOWER - 1, LOWER, z0, z1)
    for xa, xb in ((x0 - 0.5, x0), (x1, x1 + 0.5)):
        box("steel_cool", xa, xb, LOWER - 1, -1, z0 - 0.5, z1 + 0.5)
        deco("trim", min(xa, xb - 0.04) if xa < x0 else x1, x0 if xa < x0 else x1 + 0.04, LOWER, LOWER + 0.2, z0, z1)
    for d0, d1 in ((x0 - 0.04, x0), (x1, x1 + 0.04)):
        glow("glow_warm", d0, d1, LOWER + 2.1, LOWER + 2.18, z0, z1)
    if "s" in close:
        box("steel_cool", x0 - 0.5, x1 + 0.5, LOWER - 1, -1, z0 - 0.5, z0)
    if "n" in close:
        box("steel_cool", x0 - 0.5, x1 + 0.5, LOWER - 1, -1, z1, z1 + 0.5)
    deco("hazard", x0, x0 + 0.2, LOWER + 0.003, LOWER + 0.015, z0, z1)
    deco("hazard", x1 - 0.2, x1, LOWER + 0.003, LOWER + 0.015, z0, z1)
    z = z0 + 3
    while z < z1 - 1:
        glow("glow_white", (x0 + x1) / 2 - 0.5, (x0 + x1) / 2 + 0.5, -1.06, -1.0, z - 0.15, z + 0.15)
        deco("frame", x0, x1, -1.25, -1.0, z + 1.4, z + 1.6)
        z += 4


def _posts(xs, z, top):
    for x in xs:
        box("frame", x - 0.18, x + 0.18, 0, top - 0.2, z - 0.18, z + 0.18)
        deco("trim", x - 0.24, x + 0.24, 0, 0.3, z - 0.24, z + 0.24)


# CoopMod values (Assets/Scripts/Core/StationRules.cs), written to "u" lines: append only
SHIELD_PLUS, QUICKCHARGE, REBOOT, OVERDRIVE, CAP_AMPLIFIER, AMMO_FORGE, OVERCHARGER = range(7)


def _station(kind, door, x, z, yaw, name):
    """A drone modification station against a wall (its centre 1 m off the wall line), behind door"""
    interaction, emblem = mod_station(x, z, yaw, kind, name)
    kit.stations.append((kind, door, interaction, emblem))


def _paid_trap(x, z, lit, label_x, facing, door):
    """A Scrap-activated arc trap across a 6 m corridor running along z, labelled on one wall"""
    deco("hazard", x - 2.4, x + 2.4, 0.008, 0.035, z - 2, z + 2)
    for dz in (-1.2, 0, 1.2):
        glow(lit, x - 2.2, x + 2.2, 0.036, 0.055, z + dz - 0.08, z + dz + 0.08)
    _label(label_x, 2.6, z, facing, 0.24, WARM, "ARC TRAP  /  SCRAP ACTIVATED")
    kit.traps.append(((x, 0.9, z), (4.8, 1.8, 4), 0, True, door))


def _reset():
    for values in (kit.boxes, kit.doors, kit.door_visuals, kit.signs, kit.spawns, kit.infected,
                   kit.workshops, kit.cooling_terminals, kit.launch_pads, kit.traps, kit.stations, kit.arena,
                   kit.kinetics, kit.parts, kit.zones):
        values.clear()
    kit.power_console = None
    kit.ammo_station = None
    kit.CLEAR.clear()


# ---------------------------------------------------------------- areas

def _landing_bay():
    """Squad start: a hangar round a crashed shuttle; branches west (Engineering) and east (Crew)"""
    _room("landing", -16, 16, -60, -36, "LANDING BAY  /  SHUTTLE ARRIVAL",
          {"w": [(-50, 5, 1)], "e": [(-50, 5, 2)]}, {"nw": 5, "ne": 5}, 7.0, ceiling=False)
    # Landing pad markings round the wreck
    ring("landing_accent", 0, -51, 0.018, 0.03, 7.5, 0.35, 16)
    ring("landing_glow", 0, -51, 0.02, 0.032, 8.2, 0.08, 16)
    for x in (-12.5, 12.5):
        stripes("z", -58.5, -45, x - 0.2, x + 0.2, 0.018, 0.03)
    # The shuttle: hull, cockpit, a torn wing, engines and scattered debris (solid hull as cover)
    yaw = 12
    obox("hull", 0, 1.3, -51, 11, 2.6, 4.2, yaw, True, True)
    obox("landing_wall", 0, 2.75, -51, 9.5, 0.3, 3.4, yaw, False, True)
    nose = kit.Local(0, -51, yaw)
    nose.box("hull", 5.5, 7.4, 0, 2.0, -1.6, 1.6, True, True)
    nose.box("dark_glass", 6.2, 7.5, 1.4, 2.1, -1.3, 1.3)
    nose.box("frame", -6.4, -5.5, 0.3, 2.4, -1.8, 1.8, True, True)
    for s in (-1, 1):
        nose.glow("landing_glow", -6.5, -6.4, 0.7, 1.4, s * 1.2 - 0.4, s * 1.2 + 0.4)
    nose.box("frame", -2.0, 2.5, 0.9, 1.1, 2.1, 6.0, shadows=True)
    nose.box("frame", -1.5, 1.0, 0.0, 0.25, -6.5, -2.1, yaw=-20)
    nose.box("landing_accent", -4.8, -3.0, 2.6, 4.6, -0.15, 0.15, True, True)
    debris(-6, -55, 3, "hull", 6, 1.6)
    debris(6, -46.5, 5, "steel", 5, 1.2)
    # The squad that came before: caps left where they fell, a beacon still turning on the wreck,
    # the airlocks' warning lights, and the quarantine notice something clawed at
    for x, z, yaw, colour in ((-4.5, -47.5, 30, "hazard"), (10.5, -48.5, 200, "crew_accent"),
                              (-11, -52, 95, "landing_accent")):
        abandoned_cap(x, z, yaw, colour)
    bx, bz = nose.at(2.0, 0.0)
    beacon(bx, bz, 2.9, "glow_warm", speed=0.45)
    for x in (-9, 9):
        deco("frame", x - 0.3, x + 0.3, 5.0, 5.15, -59.5, -58.9)
        beacon(x, -59.2, 5.15, "glow_red", speed=0.6)
    scratched_warning(-15.45, -41, 90, 2.4, "QUARANTINE  -  DO NOT OPEN")
    # Cover between the spawns and the wreck, and stacks by the walls
    crate_stack(-8.5, -46, 0)
    crate_stack(6.5, -46, 180)
    crate(-13.5, -40.5, 1.6, 1.3, 1.6, 15)
    crate(13.5, -40.5, 1.6, 1.3, 1.6, -15)
    # Basic ammunition at the north wall
    console(0, -37.2, 180, 2.4, "glow_warm", "steel", low=False)
    _label(0, 3.4, -36.45, 180, 0.32, WARM, "BASIC AMMUNITION")
    kit.ammo_station = (0, 0, -39.5)
    kit.spawns.extend(((-7, kit.SPAWN_LIFT, -42, 180), (-3, kit.SPAWN_LIFT, -43, 180),
                       (3, kit.SPAWN_LIFT, -43, 180), (7, kit.SPAWN_LIFT, -42, 180)))
    bay(-9, -59.5, 0, "airlock", 0)
    bay(9, -59.5, 0, "airlock", 0)
    bay(-15.5, -56, 90, "dock", 0)
    bay(15.5, -56, 270, "dock", 0)
    kit.infected.extend(((-12.5, kit.SPAWN_LIFT, -44, 0), (12.5, kit.SPAWN_LIFT, -44, 0),
                         (-4.5, kit.SPAWN_LIFT, -57.5, 0), (4.5, kit.SPAWN_LIFT, -57.5, 0),
                         (0, kit.SPAWN_LIFT, -58, 0)))
    growth(3, 11, -57, 1.3, seed=1)
    growth(3, -13, -47.5, 1.0, seed=2)
    _corridor("landing", "x", -22, -16, -53, -47)
    _corridor("landing", "x", 16, 22, -53, -47)


def _workshop():
    """Engineering: fabrication benches, the first Workshop and the hatch down to tunnel 10"""
    _room("workshop", -48, -22, -60, -40, "ENGINEERING WORKSHOP",
          {"e": [(-50, 5, None)], "n": [(-27, 5, None)]}, {"se": 4}, name_side="s")
    lab_table(-34, -50, 90, 5.0, "workshop_accent")
    lab_table(-29, -50, 90, 5.0, "steel_cool", False)
    robot_arm(-31.5, -53, 0, 5.6, 2.0, 1.6, power="faulty", amount=40)
    floor_arm(-37.5, -56.5, 30)
    drone_shell(-29, 1.0, -48.5, 20, 1.0, "workshop_glow")
    crate_stack(-46, -57, 90)
    vent(-30, -59.5, 0, 3.2, fan="powered")
    growth(3, -44, -45, 1.1, seed=3)
    console(-36, -41, 180, 2.6, "workshop_glow", "steel_cool", low=False)
    _label(-36, 3.3, -40.45, 180, 0.3, LAMP, "WORKSHOP  /  MODIFICATIONS")
    kit.workshops.append((-36, 0, -43.5))
    _station(QUICKCHARGE, 1, -31.5, -41, 180, "QUICKCHARGE")
    _station(AMMO_FORGE, 1, -47, -53, 90, "AMMO FORGE")
    bay(-36, -59.5, 0, "hatch", 1)
    kit.infected.append((-26, kit.SPAWN_LIFT, -44, 1))
    _hatch(-45, -41, -50, -42, "s", 10, "workshop", "TUNNEL 10  /  LABORATORY ACCESS")
    # The west branch north to the Hub
    _corridor("workshop", "z", -40, -19, -30, -24, openings={-24: [(-22, 5, None)]})
    _paid_trap(-27, -32, "workshop_glow", -29.44, 90, 1)
    _wall("z", -19, -30, -24, (), 0, WALL_HEIGHT, "workshop_wall")
    _corridor("workshop", "x", -24, -18, -25, -19)


def _crew_quarters():
    """Crew Quarters: bunks, lockers and medical bay, the second Workshop and tunnel 11's hatch"""
    _room("crew", 22, 48, -60, -40, "CREW QUARTERS",
          {"w": [(-50, 5, None)], "n": [(27, 5, None)]}, {"sw": 4}, name_side="s")
    lockers(47.45, -54, 270, 6, "locker", "CREW")
    lockers(47.45, -46, 270, 4, "hull", "MEDICAL")
    for i, x in enumerate((30, 34)):
        box("crew_accent", x - 1.0, x + 1.0, 0, 0.55, -59.4, -56.4, True, True)
        deco("hull", x - 0.95, x + 0.95, 0.55, 0.7, -59.3, -56.5)
        box("frame", x - 1.0, x + 1.0, 1.9, 2.05, -59.4, -56.4, True, True)
        deco("hull", x - 0.95, x + 0.95, 2.05, 2.2, -59.3, -56.5)
    lab_table(37, -48, 0, 3.6, "crew_accent", False)
    # Ceiling fans on a beam across the room, still until the Reactor is back on
    deco("frame", 22.5, 47.5, 5.7, 5.9, -50.15, -49.85)
    for x, speed in ((30, 0.55), (40, 0.5)):
        ceiling_fan(x, -50, 5.7, 1.2, "powered", speed)
    abandoned_cap(33.5, -52, 140, "hull")
    scratched_warning(43, -40.55, 180, 2.4, "LOCKDOWN IN EFFECT", "glow_warm", 2.4)
    growth(3, 26, -52, 1.1, seed=4)
    growth(3, 44, -43, 0.9, seed=5)
    lab_table(30, -45, 90, 3.0, "hull", True)
    console(36, -41, 180, 2.6, "crew_glow", "steel_cool", low=False)
    _label(36, 3.3, -40.45, 180, 0.3, LAMP, "WORKSHOP  /  MODIFICATIONS")
    kit.workshops.append((36, 0, -43.5))
    _station(SHIELD_PLUS, 2, 31.5, -41, 180, "SHIELD+")
    _station(OVERDRIVE, 2, 23, -54.5, 90, "OVERDRIVE")
    _station(REBOOT, 2, 44.5, -59, 0, "REBOOT")
    bay(39, -59.5, 0, "chamber", 2)
    kit.infected.append((26, kit.SPAWN_LIFT, -44, 2))
    _hatch(41, 45, -50, -42, "s", 11, "crew", "TUNNEL 11  /  REACTOR ACCESS")
    _corridor("crew", "z", -40, -19, 24, 30, openings={24: [(-22, 5, None)]})
    _paid_trap(27, -32, "crew_glow", 29.44, 270, 2)
    _wall("z", -19, 24, 30, (), 0, WALL_HEIGHT, "crew_wall")
    _corridor("crew", "x", 18, 24, -25, -19)


def _hub():
    """The Central Hub: a two-storey atrium with balconies, launch pads, a one-way drop and the hologram"""
    _room("hub", -18, 18, -32, -4, "CENTRAL HUB",
          {"w": [(-22, 5, 3), (-11, 5, 4)], "e": [(-22, 5, 3), (-11, 5, 5)], "n": [(0, 5, 12)]},
          height=9.0, name_side="s", ceiling=False)
    deco("ceiling", -17.5, 17.5, 8.7, 8.9, -31.5, -29.5)
    deco("ceiling", -17.5, 17.5, 8.7, 8.9, -6.5, -4.5)
    glow("hub_glow", -17.5, 17.5, 8.66, 8.7, -29.6, -29.4)
    glow("hub_glow", -17.5, 17.5, 8.66, 8.7, -6.6, -6.4)
    for z0, z1, edge in ((-31.5, -26.5, -26.5), (-9.5, -4.5, -9.5)):
        box("hub_floor", -17.5, 17.5, BALCONY - 0.2, BALCONY, z0, z1)
        deco("hub_accent", -17.5, 17.5, BALCONY - 0.36, BALCONY - 0.18, edge - 0.06, edge + 0.06)
        glow("hub_glow", -17.5, 17.5, BALCONY - 0.42, BALCONY - 0.36, edge - 0.04, edge + 0.04)
    _posts((-16.5, -8.75, -2.5, 2.5, 8.75, 16.5), -26.9, BALCONY)
    _posts((-15, -7.5, 0, 7.5), -9.1, BALCONY)
    stairs("grate", -8, -5, -26.5, -16.5, BALCONY, "-z", trim="hub_accent")
    stairs("grate", 5, 8, -26.5, -16.5, BALCONY, "-z", trim="hub_accent")
    stairs("grate", 11, 14, -19.5, -9.5, BALCONY, "+z", trim="hub_accent")
    railing(-17.5, -26.5, 17.5, -26.5, BALCONY, gaps=((-14.5, -11.5), (-8, -5), (5, 8), (11.5, 14.5)),
            glow_mat="hub_glow")
    railing(-17.5, -9.5, 17.5, -9.5, BALCONY, gaps=((-14.5, -11.5), (-4, -1), (11, 14)), glow_mat="hub_glow")
    deco("hazard", -4, -1, BALCONY - 0.01, BALCONY + 0.005, -9.5, -9.1)
    _label(-2.5, BALCONY + 1.5, -9.3, 180, 0.3, WARM, "ONE-WAY DROP")
    # Launch pads: across the atrium between the balconies, dark red until Reactor power is restored
    for x, z, vz, land in ((13, -29, 24, -7), (-13, -7, -24, -29)):
        deco("hub_accent", x - 1.4, x + 1.4, BALCONY, BALCONY + 0.03, z - 1.4, z + 1.4)
        for state, light in (("open", "glow_warm"), ("closed", "glow_red")):
            kit.state_box(-1, state, light, x - 1.1, x + 1.1, BALCONY + 0.03, BALCONY + 0.06, z - 1.1, z + 1.1)
        kit.chevron("trim", x, z, 0 if vz > 0 else 180, 0.9, BALCONY + 0.075)
        kit.launch_pads.append(((x, BALCONY, z), (0, 11, vz), (x, BALCONY, land)))
        _label(x, BALCONY + 2.6, -31.45 if vz > 0 else -4.55, 0 if vz > 0 else 180, 0.28, WARM, "LAUNCH PAD")
    # The plinth and its hologram of the facility
    ngon("frame", 0, -18, 0, 0.3, 3.5, 8, 0, True, True)
    ngon("hub_wall", 0, -18, 0.3, 1.0, 2.8, 8, 0, True, True)
    ring("hub_glow", 0, -18, 1.0, 1.05, 2.85, 0.06, 8)
    ngon("dark_glass", 0, -18, 1.0, 1.08, 2.5, 8)
    for x0, x1, z0, z1 in ((-16, 16, -60, -36), (-48, -22, -60, -40), (22, 48, -60, -40), (-18, 18, -32, -4),
                           (-54, -30, -16, 8), (30, 58, -16, 12), (-69, -34, 14, 47), (-14, 14, 2, 30),
                           (30, 69.5, 18, 59.5)):
        s = 0.045
        glow("hub_glow", x0 * s + 0.08, x1 * s - 0.08, 2.4, 2.43, -18 + (z0 + 45) * s + 0.08, -18 + (z1 + 45) * s - 0.08)
    with kinetic("spin", "always", (0, 3.2, -18), (0, 1, 0), 0.04):
        ring("hub_glow", 0, -18, 3.2, 3.25, 2.9, 0.05, 16)
        for k in range(3):
            a = math.radians(120 * k)
            obox("pulse_mint", 2.95 * math.cos(a), 3.225, -18 + 2.95 * math.sin(a), 0.18, 0.12, 0.18, 0)
    with kinetic("spin", "powered", (0, 2.42, -18), (0, -1, 0), 0.12):
        ring("pulse_mint", 0, -18, 2.4, 2.44, 0.68, 0.05, 16, 0, skip=(), materials=None)
    warning_panel(-17.45, -16, 90, 2.0, "SECTOR STATUS", "hub_glow", colour=LAMP)
    warning_panel(17.45, -16, 270, 2.0, "TRANSIT OFFLINE", "glow_red")
    crate(-12.5, -16.5, 1.5, 1.1, 1.5, 20, "cover")
    crate(10.5, -23.5, 1.5, 1.1, 1.5, -20, "cover")
    growth(2, -6, -14, 1.2, seed=6)
    growth(2, 15, -7, 1.0, BALCONY, seed=7)
    bay(-12, -31.5, 0, "dock", 3)
    bay(12, -31.5, 0, "dock", 3)
    _corridor("hub", "z", -4, 2, -3, 3)


def _labs():
    """Research Laboratories: specimen tanks, benches, the third Workshop; north to the Biodome"""
    _room("labs", -54, -30, -16, 8, "RESEARCH LABORATORIES",
          {"e": [(-11, 5, None)], "n": [(-44, 5, 6)]}, {"ne": 5, "sw": 4}, name_side="w")
    for x, z, broken, label in ((-36, 1.5, False, "SUBJECT 01"), (-36, -4.5, True, "SUBJECT 02"),
                                (-50, -10, True, "SUBJECT 03")):
        tank(x, z, broken, "labs_glow", label)
    lab_table(-49, -2, 0, 4.0, "labs_accent")
    lab_table(-49, 2.5, 0, 3.0, "centre")
    robot_arm(-38, 5, 180, 5.6, 1.8, 1.8, power="faulty", amount=30, phase=120)
    scratched_warning(-53.45, -7, 90, 2.4, "SUBJECT 03  -  CONTAINMENT FAILED", width=3.0)
    abandoned_cap(-41, -10, 250, "labs_accent")
    growth(1, -44, -12, 1.2, seed=8)
    growth(1, -33, 6, 1.0, seed=9)
    console(-52.9, 4, 90, 2.4, "labs_glow", "steel_cool", low=False)
    _label(-53.44, 3.3, 4, 90, 0.3, LAMP, "WORKSHOP  /  MODIFICATIONS")
    kit.workshops.append((-50.4, 0, 4))
    _station(CAP_AMPLIFIER, 4, -31, -3, 270, "CAP AMPLIFIER")
    bay(-36, -15.5, 0, "chamber", 4)
    kit.infected.append((-50.5, kit.SPAWN_LIFT, 0.25, 4))
    _hatch(-45, -41, -14, -6, "n", 10, "labs", "TUNNEL 10  /  ENGINEERING")
    _corridor("labs", "x", -30, -18, -14, -8)
    _corridor("labs", "z", 8, 14, -47, -41)


def _tunnels():
    """Under the ground floor: tunnel 10 (Engineering to the Labs) and 11 (Crew Quarters to the Reactor pit)"""
    _tunnel(-45, -41, -50, -6)
    stairs("grate", -45, -41, -50, -42, 0.0, "-z", LOWER, "hazard")
    stairs("grate", -45, -41, -14, -6, 0.0, "+z", LOWER, "hazard")
    _tunnel(41, 45, -50, -10, close=("s",))
    stairs("grate", 41, 45, -50, -42, 0.0, "-z", LOWER, "hazard")
    _gate("z", -10.6, 43, 4, 11, LOWER, HATCH_HEIGHT)
    kit.infected.append((-43, LOWER + kit.SPAWN_LIFT, -28, 10))
    kit.infected.append((43, LOWER + kit.SPAWN_LIFT, -30, 11))
    _label(-43, LOWER + 2.6, -41.9, 0, 0.24, WARM, "TUNNEL 10")
    _label(43, LOWER + 2.6, -41.9, 0, 0.24, WARM, "TUNNEL 11  /  REACTOR")


def _reactor():
    """The Reactor Core: a pit round the core with three cooling terminals, the power console on the ledge"""
    _room("reactor", 30, 58, -16, 12, "REACTOR CORE",
          {"w": [(-11, 5, None)], "n": [(44, 5, 7)]}, {"se": 5, "ne": 5}, 7.0, name_side="e")
    _corridor("reactor", "x", 18, 30, -14, -8)
    _corridor("reactor", "z", 12, 18, 41, 47)
    # The pit: floor, retaining walls under the slab's edge, railings round the ledge, two stairs
    box("reactor_floor", 35.5, 52.5, LOWER - 1, LOWER, -10.5, 6.5)
    box("reactor_wall", 35.5, 36, LOWER - 1, -1, -10.5, 6.5)
    box("reactor_wall", 52, 52.5, LOWER - 1, -1, -10.5, 6.5)
    box("reactor_wall", 35.5, 52.5, LOWER - 1, -1, 6, 6.5)
    box("reactor_wall", 35.5, 41, LOWER - 1, -1, -10.5, -10)
    box("reactor_wall", 45, 52.5, LOWER - 1, -1, -10.5, -10)
    for x0, x1, z0, z1 in ((36, 36.04, -10, 6), (51.96, 52, -10, 6), (36, 52, 5.96, 6), (36, 41, -10, -9.96), (45, 52, -10, -9.96)):
        glow("reactor_glow", x0, x1, -2.1, -2.0, z0, z1)
    stairs("grate", 36, 40, -2, 6, 0.0, "+z", LOWER, "hazard")
    stairs("grate", 48, 52, -10, -2, 0.0, "-z", LOWER, "hazard")
    railing(36, -10, 52, -10, 0, gaps=((48, 52),), glow_mat="reactor_glow")
    railing(36, 6, 52, 6, 0, gaps=((36, 40),), glow_mat="reactor_glow")
    railing(36, -10, 36, 6, 0, glow_mat="reactor_glow")
    railing(52, -10, 52, 6, 0, glow_mat="reactor_glow")
    # The core: a column of light rising from the pit, held by rings and pipes
    cx, cz = 44, -2
    ngon("frame", cx, cz, LOWER, LOWER + 0.6, 3.4, 8, 0, True, True)
    ngon("pulse_warm", cx, cz, LOWER + 0.6, 9.0, 2.6, 8, 22.5, True, True)
    # Its rings turn once power is restored, each against the next
    for i, y in enumerate((LOWER + 2.0, 1.5, 5.0, 8.4)):
        with kinetic("spin", "powered", (cx, y, cz), (0, 1 if i % 2 else -1, 0), 0.12 + 0.03 * i):
            ring("reactor_accent", cx, cz, y, y + 0.35, 2.9, 0.4, 8, 22.5)
            for k in range(4):
                a = math.radians(90 * k + 30 * i)
                obox("steel", cx + 3.25 * math.cos(a), y + 0.175, cz + 3.25 * math.sin(a), 0.5, 0.25, 0.12,
                     90 - math.degrees(a))
    ring("frame", cx, cz, 9.0, 9.4, 3.0, 0.6, 8, 22.5)
    for k in range(4):
        a = math.radians(45 + 90 * k)
        x, z = cx + 5.4 * math.cos(a), cz + 5.4 * math.sin(a)
        obox("steel", (cx + x) / 2, 7.6, (cz + z) / 2, 0.4, 0.4, 5.4, -math.degrees(a) + 90)
    # Cooling terminals in the pit (fronts toward their interaction points)
    stations = ((37, -6, 90, (39.5, LOWER, -6)), (51, 2, 270, (48.8, LOWER, 2)), (44, 5.3, 180, (44, LOWER, 3.1)))
    for i, (x, z, yaw, interaction) in enumerate(stations):
        console(x, z, yaw, 2.2, "glow_red", "steel", low=False, y=LOWER)
        kit.cooling_terminals.append(interaction)
        L = kit.Local(x, z, yaw, LOWER)
        lx0, lz0 = L.at(-0.55, 0.3)
        lx1, lz1 = L.at(0.55, 0.36)
        for state, light in (("closed", "glow_red"), ("open", "glow_mint")):
            kit.state_box(-2 - i, state, light, lx0, lx1, LOWER + 1.7, LOWER + 1.78, lz0, lz1)
        L.sign(0, 2.85, 0.1, 0.2, WARM, "COOLING TERMINAL %d" % (i + 1))
    # The power console on the west ledge, looking over the pit
    console(31.2, -2, 90, 3.0, "glow_red", "steel", low=False)
    kit.power_console = (33.2, 0, -2)
    for state, light in (("closed", "glow_red"), ("open", "glow_mint")):
        kit.state_box(-1, state, light, 31.7, 31.78, 2.4, 2.5, -2.8, -0.8)
    kit.state_box(-1, "open", "pulse_mint", cx - 2.0, cx + 2.0, 9.4, 9.5, cz - 2.0, cz + 2.0)
    kit.state_box(-1, "closed", "glow_red", cx - 2.0, cx + 2.0, 9.4, 9.5, cz - 2.0, cz + 2.0)
    _label(30.56, 3.6, -2, 90, 0.3, WARM, "REACTOR POWER CONTROL")
    warning_panel(57.45, -8, 270, 2.8, "COOLANT PRESSURE LOW", "glow_warm", colour=WARM)
    for x, z, bx0, bx1 in ((31.1, -15, 30.5, 31.5), (56.9, 0, 56.5, 57.5)):
        deco("frame", bx0, bx1, 6.45, 6.6, z - 0.3, z + 0.3)
        beacon(x, z, 6.6, "glow_warm", "faulty", 0.7)
    growth(2, 41, -8, 1.0, LOWER, seed=10)
    growth(2, 55, -12, 1.2, seed=11)
    crate_stack(33, -13.5, 0)
    crate_stack(55, 9, 225)
    bay(57.5, 0, 270, "hatch", 5)
    kit.infected.append((39.5, LOWER + kit.SPAWN_LIFT, -8.8, 5))


def _biodome():
    """The Biodome: a ring path round the central tree, hydroponic planters and a raised walkway"""
    _room("biodome", -69, -34, 14, 47, "BIODOME",
          {"s": [(-44, 5, None)], "e": [(24, 5, None)]}, {"sw": 6, "se": 6, "ne": 6, "nw": 6}, 7.0,
          name_side="n", ceiling=False)
    cx, cz = -51.5, 30.5
    ring("walkway", cx, cz, 0.018, 0.032, 9.0, 1.6, 16)
    ring("biodome_glow", cx, cz, 0.02, 0.034, 9.85, 0.08, 16)
    ngon("biodome_accent", cx, cz, 0, 0.8, 3.0, 8, 0, True, True)
    ngon("moss", cx, cz, 0.8, 0.86, 2.7, 8)
    ngon("bark", cx, cz, 0.8, 7.0, 0.7, 8, 22.5, True, True)
    ngon("leaf", cx, cz, 5.5, 7.5, 4.2, 8, 22.5, False, True)
    with kinetic("swing", "always", (cx, 7.0, cz), (1, 0, 0.4), 0.11, 2.5):
        ngon("leaf_dark", cx, cz, 7.5, 9.0, 3.0, 8, 0, False, True)
        ngon("leaf", cx, cz, 9.0, 9.8, 1.6, 8, 22.5, False, True)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        obox("bark", cx + 1.6 * math.cos(a), 5.2, cz + 1.6 * math.sin(a), 0.3, 0.3, 2.6, 90 - math.degrees(a))
    # Planters with crops (low cover)
    for x, z, w, d in ((-62.5, 24, 3, 5), (-62.5, 36, 3, 5), (-40.5, 34, 3, 5), (-51.5, 19.5, 5, 2.4),
                       (-46, 40, 4, 2.4)):
        box("biodome_wall", x - w / 2, x + w / 2, 0, 0.85, z - d / 2, z + d / 2, True, True)
        deco("moss", x - w / 2 + 0.15, x + w / 2 - 0.15, 0.85, 0.9, z - d / 2 + 0.15, z + d / 2 - 0.15)
        for i in range(int(w)):
            for j in range(int(d)):
                deco("leaf", x - w / 2 + 0.3 + i, x - w / 2 + 0.75 + i, 0.9, 1.35, z - d / 2 + 0.3 + j, z - d / 2 + 0.75 + j)
    # Raised walkway along the north wall
    deck("grate", -57, -46, 42, 46.5, 2.5, edge="biodome_accent")
    stairs("grate", -61, -57, 42, 46.5, 2.5, "+x", trim="biodome_accent")
    stairs("grate", -46, -41, 42, 46.5, 2.5, "-x", trim="biodome_accent")
    railing(-57, 42, -46, 42, 2.5, glow_mat="biodome_glow")
    # The dome's ribs overhead (no colliders)
    ring("biodome_accent", cx, cz, 11.0, 11.3, 6.0, 0.35, 16)
    for k in range(8):
        a = math.radians(45 * k)
        r0, r1 = 6.0, 15.5
        mx, mz = cx + (r0 + r1) / 2 * math.cos(a), cz + (r0 + r1) / 2 * math.sin(a)
        obox("biodome_accent", mx, 9.2, mz, 0.3, 0.3, r1 - r0, 90 - math.degrees(a))
    console(-56, 15, 0, 2.4, "biodome_glow", "steel_cool", low=False)
    _label(-56, 3.3, 14.56, 0, 0.3, LAMP, "WORKSHOP  /  MODIFICATIONS")
    kit.workshops.append((-56, 0, 17.5))
    abandoned_cap(-47, 37.5, 60, "biodome_accent")
    growth(1, -60.5, 30, 1.4, seed=12)
    growth(1, -45, 22, 1.1, seed=13)
    bay(-68.5, 30, 90, "airlock", 6)
    kit.infected.extend(((-44, kit.SPAWN_LIFT, 30, 6), (-60, kit.SPAWN_LIFT, 40, 6)))
    _skybridge("biodome", -34, -14, 21, 27)


def _observatory():
    """The Observatory: a tiered telescope platform under a dome ring, the Weapon Overcharger, and
    the Vault's blast doors"""
    _room("observatory", -14, 14, 2, 30, "OBSERVATORY",
          {"s": [(0, 5, None)], "w": [(24, 5, 8)], "e": [(24, 5, 13)], "n": [(0, 6, 9)]},
          {"sw": 5, "se": 5}, 8.0, name_side="s", ceiling=False)
    cx, cz = 0, 16
    for apothem, y in ((6.5, 0.25), (5.0, 0.5), (3.5, 0.75)):
        ngon("observatory_wall", cx, cz, y - 0.25, y, apothem, 8, 0, True, True)
        ring("observatory_glow", cx, cz, y - 0.02, y + 0.005, apothem - 0.06, 0.08, 8)
    column("steel", cx, cz, 0.75, 2.4, 0.7, "trim", "observatory_accent")
    # The telescope sweeps the sky once power is back
    with kinetic("spin", "powered", (cx, 2.4, cz), (0, 1, 0), 0.015):
        L = kit.Local(cx, cz, 30, 2.4)
        L.box("observatory_accent", -0.6, 0.6, 0.6, 1.8, -3.5, 2.0)
        L.box("dark_glass", -0.5, 0.5, 0.7, 1.7, 2.0, 2.1)
        L.box("frame", -0.65, 0.65, 0.55, 1.85, -2.0, -1.8)
        L.box("frame", -0.65, 0.65, 0.55, 1.85, 0.8, 1.0)
        L.box("frame", -0.2, 0.2, 0.0, 0.7, -0.2, 0.2)
    ring("observatory_glow", cx, cz, 7.6, 7.72, 11.0, 0.25, 16)
    ring("observatory_accent", cx, cz, 7.72, 8.0, 11.0, 0.5, 16)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        obox("observatory_accent", cx + 5 * math.cos(a), 8.6, cz + 5 * math.sin(a), 0.25, 0.25, 10, 90 - math.degrees(a))
    deco("dark_glass", -13.5, -13.46, 1.2, 5.5, 8, 20)
    deco("dark_glass", 13.46, 13.5, 1.2, 5.5, 8, 20)
    # The Weapon Overcharger: the strongest machine, its console lit in the overcharge colour
    console(12.9, 12, 270, 3.0, "station_%d" % OVERCHARGER, "steel_cool", low=False)
    L = kit.Local(12.9, 12, 270)
    for sx in (-1, 1):
        L.glow("station_pulse_%d" % OVERCHARGER, sx * 1.58 - 0.05, sx * 1.58 + 0.05, 0.1, 2.6, -0.42, -0.3)
    _label(13.44, 3.5, 12, 270, 0.3, LAMP, "WEAPON OVERCHARGER")
    hx, hz = L.at(0, 0.4)
    kit.stations.append((OVERCHARGER, 12, (10.4, 0, 12), (hx, 2.95, hz)))
    stripes("x", -3, 3, 28.6, 29.4, 0.018, 0.03)
    _label(0, 5.4, 29.44, 180, 0.4, RED_TEXT, "CONTAINMENT VAULT  /  PATIENT ZERO")
    growth(2, -9, 8, 1.1, seed=14)
    growth(2, 8, 24, 1.0, seed=15)
    kit.infected.extend(((-5, kit.SPAWN_LIFT, 6, 12), (-10, kit.SPAWN_LIFT, 19, 8), (10, kit.SPAWN_LIFT, 26, 13)))


def _cargo_yard():
    """The External Cargo Yard: two container islands make a figure eight; arc traps in each lane"""
    _room("cargo", 30, 69.5, 18, 59.5, "EXTERNAL CARGO YARD",
          {"s": [(44, 5, None)], "w": [(24, 5, None)]}, skip=("n", "e"), name_side="w", ceiling=False)
    for z0, z1, x0, x1 in ((59, 60, 30, 70), ):
        box("cargo_wall", x0, x1, 0, 1.2, z0, z1)
        collider_only(x0, x1, 1.2, 6, z0, z1)
    box("cargo_wall", 69, 70, 0, 1.2, 18, 60)
    collider_only(69, 70, 1.2, 6, 18, 60)
    for x in range(30, 71, 4):
        box("frame", x - 0.15, x + 0.15, 1.2, 4.5, 59.35, 59.65, False, True)
    for z in range(18, 61, 4):
        box("frame", 69.35, 69.65, 1.2, 4.5, z - 0.15, z + 0.15, False, True)
    deco("cargo_accent", 30, 70, 4.3, 4.5, 59.3, 59.7)
    deco("cargo_accent", 69.3, 69.7, 4.3, 4.5, 18, 60)
    for x0, x1 in ((37, 45), (53, 61)):
        for i, (z0, z1) in enumerate(((28, 31.5), (31.5, 35), (35, 38.5), (38.5, 42))):
            m = ("cargo_accent", "cargo_wall", "ochre", "steel_cool")[(i + int(x0)) % 4]
            box(m, x0 + 0.05, x1 - 0.05, 0, 2.8, z0 + 0.05, z1 - 0.05, True, True)
            for x in (x0 + 0.05, x1 - 0.05):
                deco("trim", x - 0.06, x + 0.06, 0, 2.8, z0 + 0.05, z1 - 0.05)
            for k in (2, 4, 6):
                deco("trim", x0 + k - 0.03, x0 + k + 0.03, 0.2, 2.6, z0, z0 + 0.08)
            if i in (1, 2):
                box(m, x0 + 0.5, x1 - 0.5, 2.8, 5.4, z0 + 0.1, z1 - 0.1, True, True)
    for (x, z), phase in zip(((34, 35), (49, 35), (65, 35)), (0, 106, 213)):
        deco("hazard", x - 2, x + 2, 0.008, 0.035, z - 2, z + 2)
        glow("cargo_glow", x - 1.4, x + 1.4, 0.036, 0.055, z - 1.4, z + 1.4)
        _label(x, 2.6, z - 2.0, 180, 0.24, WARM, "POWERED ARC GRID")
        kit.traps.append(((x, 0.9, z), (4, 1.8, 4), phase, False, 7))
    # A gantry crane across the yard
    for x in (33, 66.5):
        column("cargo_accent", x, 47, 0, 9.0, 0.45)
    kit.ibeam("cargo_accent", "x", 32.5, 67, 47, 9.4, 0.6, 0.5)
    with kinetic("bob", "powered", (48.5, 8.2, 47), (1, 0, 0), 0.03, 12.5):
        box("steel", 47, 50, 7.6, 8.8, 46.2, 47.8, False, True)
        deco("frame", 48.45, 48.55, 4.6, 7.6, 46.95, 47.05)
        deco("hazard", 48.1, 48.9, 4.3, 4.6, 46.6, 47.4)
        deco("trim", 48.4, 48.6, 3.9, 4.3, 46.9, 47.1)
    crate_stack(57, 52, 30)
    crate_stack(39, 54, -20)
    crate(64, 23, 1.6, 1.3, 1.6, 10)
    abandoned_cap(47, 24.5, 320, "cargo_accent")
    growth(2, 50, 26, 1.3, seed=16)
    growth(2, 35, 44, 1.0, seed=17)
    bay(30.5, 50, 90, "cargo", 7)
    kit.infected.extend(((60, kit.SPAWN_LIFT, 47, 7), (66, kit.SPAWN_LIFT, 22, 7)))
    _skybridge("cargo", 14, 30, 21, 27)


def _vault():
    """The Containment Vault: a sunken round arena behind the Observatory's blast doors"""
    cx, cz = 0, 45
    ring("vault_wall", cx, cz, LOWER - 1, 6.0, 15.0, 1.0, 16, 0, True, True, skip=(12,))
    ring("vault_glow", cx, cz, 2.9, 3.05, 14.47, 0.06, 16, skip=(12,))
    ring("floor", cx, cz, -1, -0.01, 16.0, 1.5, 16, skip=tuple(k for k in range(16) if k not in (2, 6, 10, 14)))
    box("vault_floor", -12, 12, LOWER - 1, LOWER, 33, 57)
    ring("vault_accent", cx, cz, LOWER - 1, 0.0, 13.0, 3.0, 16, 0, True, True)
    ring("hazard", cx, cz, 0.0, 0.012, 11.8, 0.5, 16, skip=(0, 8))
    ring("-", cx, cz, 0.0, 1.05, 11.65, 0.12, 16, 0, True, False, skip=(0, 8))
    ring("frame", cx, cz, 0.98, 1.06, 11.65, 0.12, 16, skip=(0, 8))
    ring("vault_glow", cx, cz, 0.94, 0.98, 11.65, 0.08, 16, skip=(0, 8))
    stairs("grate", 6, 11.5, 43, 47, 0.0, "+x", LOWER, "hazard")
    stairs("grate", -11.5, -6, 43, 47, 0.0, "-x", LOWER, "hazard")
    box("vault_accent", -4, 4, LOWER - 1, LOWER + 1, 53, 56, True, True)
    stairs("grate", -2, 2, 49, 53, LOWER + 1, "+z", LOWER, "hazard")
    for x in (-6, 6):
        column("vault_wall", x, 50, LOWER, 2.0, 0.6, "trim", "vault_accent")
    ring("vault_glow", cx, cz, LOWER + 0.003, LOWER + 0.016, 7.5, 0.15, 16)
    ring("vault_accent", cx, cz, LOWER + 0.002, LOWER + 0.014, 4.0, 1.2, 16)
    # Patient Zero's broken cradle overhead
    ring("vault_accent", cx, cz, 8.0, 8.4, 6.0, 0.6, 16)
    ring("glow_red", cx, cz, 7.9, 8.0, 6.0, 0.2, 16)
    # Patient Zero's empty shell drifts in it; wreckage circles the arena; red beacons on the rim
    with kinetic("bob", "always", (cx, 9.0, cz + 2), (0, 1, 0), 0.08, 0.35):
        drone_shell(cx, 9.0, cz + 2, 15, 3.0, "glow_red", broken=True)
    floating_debris(cx, cz, 5.6, 8.5, 10, seed=3)
    for k in range(4):
        a = math.radians(45 + 90 * k)
        beacon(cx + 15 * math.cos(a), cz + 15 * math.sin(a), 6.0, "glow_red", speed=0.35 + 0.05 * k)
    growth(1, -5, 49, 1.4, LOWER, seed=18)
    growth(1, 7, 39, 1.2, LOWER, seed=19)
    growth(1, -12.8, 45, 1.0, 0.015, seed=20)
    for k in range(4):
        a = math.radians(45 + 90 * k)
        obox("frame", cx + 10 * math.cos(a), 7.2, cz + 10 * math.sin(a), 0.3, 0.3, 9, 90 - math.degrees(a))
    warning_panel(0, 59.5, 180, 2.0, "CONTAINMENT BREACH")
    kit.arena.append((cx, LOWER, cz - 1))
    kit.infected.extend(((-6, LOWER + kit.SPAWN_LIFT, 40, 9), (6, LOWER + kit.SPAWN_LIFT, 40, 9)))




def layout(door_definitions):
    _reset()
    kit.HALF = X_HALF
    door_effects.clear()
    door_effects.update({door_id: effect for door_id, (_, effect, _) in door_definitions.items()})

    for x0, x1, z0, z1 in _rects_minus(-X_HALF - 1, X_HALF + 1, -Z_HALF - 1, Z_HALF + 1, HOLES):
        box("floor", x0, x1, -1, 0, z0, z1)

    _landing_bay()
    _workshop()
    _crew_quarters()
    _hub()
    _labs()
    _tunnels()
    _reactor()
    _biodome()
    _observatory()
    _cargo_yard()
    _vault()
