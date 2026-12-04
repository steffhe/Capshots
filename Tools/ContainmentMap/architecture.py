"""The facility's shell: the nine sections, the walls between them (panelled, with pilasters, light
strips and a cap), the openings and doors with their frames and signs, the ceilings round each
section's edge and the floor inlays."""
from kit import (HALF, INNER, WALL, THICK, OPENING, CLEAR, box, deco, glow, state_box, sign, doors, Box, stripes)
import palette as P

# Section: (x0, x1, z0, z1), the name on its signs, the accent for the lower wall band and its light
ROOMS = {
    "hub": ((-12.5, 12.5, -12.5, 12.5), "COMMAND HUB", "wall_lower", "glow_white"),
    "conta": ((-HALF, -13.5, -12.5, 12.5), "CONTAINMENT A", "tank", "glow_white"),
    "contb": ((13.5, HALF, -12.5, 12.5), "CONTAINMENT B", "steel_cool", "glow_white"),
    "cella": ((-HALF, -13.5, -HALF, -13.5), "CELL BLOCK A", "cell", "glow_white"),
    "cellb": ((13.5, HALF, -HALF, -13.5), "CELL BLOCK B", "ochre", "glow_warm"),
    "workshop": ((-12.5, 12.5, -HALF, -13.5), "WORKSHOP", "mint", "glow_warm"),
    "reactor": ((13.5, HALF, 13.5, HALF), "REACTOR", "reactor", "glow_warm"),
    "research": ((-HALF, -13.5, 13.5, HALF), "RESEARCH", "research", "glow_mint"),
    "extraction": ((-12.5, 12.5, 13.5, HALF), "EXTRACTION", "frame", "glow_white"),
}

DOOR_EFFECT = {}   # door id -> "route" / "power" / "boss" (filled by generate.py)
LAMP = P.rgb(P.LAMP)


def room_at(x, z):
    col = 0 if x < -INNER else (2 if x > INNER else 1)
    row = 0 if z < -INNER else (2 if z > INNER else 1)
    return [["cella", "workshop", "cellb"], ["conta", "hub", "contb"], ["research", "extraction", "reactor"]][row][col]


def _rect(axis, at, u0, u1, w0, w1):
    """x0, x1, z0, z1 of a strip along a wall: axis "x" is a wall at x = at running along z"""
    if axis == "x":
        return at + min(w0, w1), at + max(w0, w1), min(u0, u1), max(u0, u1)
    return min(u0, u1), max(u0, u1), at + min(w0, w1), at + max(w0, w1)


def _put(axis, at, material, u0, u1, y0, y1, w0, w1, solid=False, shadows=False):
    x0, x1, z0, z1 = _rect(axis, at, u0, u1, w0, w1)
    return box(material, x0, x1, y0, y1, z0, z1, solid, shadows)


def _point(axis, at, u, w):
    return (at + w, u) if axis == "x" else (u, at + w)


def _sign_yaw(axis, side):
    """Yaw of a sign on the face of a wall on side (-1/+1), read from that side"""
    if axis == "x":
        return 270.0 if side > 0 else 90.0
    return 180.0 if side > 0 else 0.0


def _dress(axis, at, u0, u1, side, lamp_gaps):
    """Panelling on one face of a wall segment"""
    t = THICK / 2
    x, z = _point(axis, at, (u0 + u1) / 2, side * 3)
    room = ROOMS[room_at(x, z)]
    accent, lamp = room[2], room[3]
    s = side
    _put(axis, at, "trim", u0, u1, 0, 0.3, s * t, s * (t + 0.1))
    _put(axis, at, accent, u0, u1, 0.3, 2.4, s * t, s * (t + 0.05))
    _put(axis, at, "trim", u0, u1, 2.4, 2.5, s * t, s * (t + 0.08))
    _put(axis, at, "wall_upper", u0, u1, 5.2, 5.85, s * t, s * (t + 0.05))
    # A light strip below the upper band, broken over openings
    at_u = u0
    for g0, g1 in sorted(lamp_gaps) + [(u1, u1)]:
        if g0 - at_u > 0.6:
            _put(axis, at, lamp, at_u + 0.3, g0 - 0.3, 5.08, 5.16, s * t, s * (t + 0.06))
        at_u = max(at_u, g1)
    # Pilasters every 4.5 m or so, clear of the ends
    length = u1 - u0
    count = int(length / 4.5)
    for i in range(1, count + 1):
        u = u0 + length * i / (count + 1)
        px0, px1, pz0, pz1 = _rect(axis, at, u - 0.4, u + 0.4, s * t, s * (t + 0.3))
        if any(px0 < c[1] and px1 > c[0] and pz0 < c[3] and pz1 > c[2] for c in CLEAR):
            continue
        _put(axis, at, "frame", u - 0.3, u + 0.3, 0, 5.85, s * t, s * (t + 0.22), False, True)
        _put(axis, at, "trim", u - 0.38, u + 0.38, 0, 0.45, s * t, s * (t + 0.3))
        _put(axis, at, "trim", u - 0.36, u + 0.36, 4.9, 5.2, s * t, s * (t + 0.28))


def _frame(axis, at, a, b, side, door_id, sides_dressed):
    """The frame round an opening on one face: jambs, a lintel beam, a sign plate and the sign; for
    doors, heavier jambs with hazard stripes, pistons and status lamps"""
    t = THICK / 2
    s = side
    heavy = door_id is not None
    depth = 0.5 if heavy else 0.3
    jamb = 0.9 if heavy else 0.6
    for u_in, u_out in ((a, a - jamb), (b, b + jamb)):
        _put(axis, at, "frame", u_in, u_out, 0, OPENING + 0.35, s * t, s * (t + depth), True, True)
        if heavy:
            # Hazard stripes up the jamb's face
            for k in range(8):
                m = "hazard" if k % 2 == 0 else "trim"
                _put(axis, at, m, u_in, u_out, 0.3 + k * 0.4, 0.7 + k * 0.4, s * (t + depth), s * (t + depth + 0.03))
            # Status screen in the jamb: red while locked, mint once open
            mid = (u_in + u_out) / 2
            _put(axis, at, "dark_glass", mid - 0.28, mid + 0.28, 3.65, 4.25, s * (t + depth), s * (t + depth + 0.04))
            x0, x1, z0, z1 = _rect(axis, at, mid - 0.22, mid + 0.22, s * (t + depth + 0.04), s * (t + depth + 0.07))
            state_box(door_id, "closed", "glow_red", x0, x1, 3.75, 4.15, z0, z1)
            state_box(door_id, "open", "glow_mint", x0, x1, 3.75, 4.15, z0, z1)
    # Lintel beam across the top, the sign plate above it
    _put(axis, at, "frame", a - jamb, b + jamb, OPENING + 0.35, OPENING + 0.6, s * t, s * (t + depth + 0.05), False, True)
    _put(axis, at, "trim", a - 0.1, b + 0.1, OPENING, OPENING + 0.35, s * t, s * (t + 0.12))
    if heavy:
        for u in (a + 0.7, b - 0.7):
            _put(axis, at, "steel", u - 0.16, u + 0.16, OPENING + 0.6, OPENING + 1.15, s * (t + 0.05), s * (t + 0.37))
            _put(axis, at, "trim", u - 0.2, u + 0.2, OPENING + 1.1, OPENING + 1.25, s * t, s * (t + 0.42))
        for u in (a + 0.25, b - 0.25):
            x0, x1, z0, z1 = _rect(axis, at, u - 0.14, u + 0.14, s * (t + 0.12), s * (t + 0.18))
            state_box(door_id, "closed", "glow_red", x0, x1, OPENING + 0.08, OPENING + 0.26, z0, z1)
            state_box(door_id, "open", "glow_mint", x0, x1, OPENING + 0.08, OPENING + 0.26, z0, z1)
    if sides_dressed:
        _put(axis, at, "trim", a - 0.2, b + 0.2, OPENING + 0.7, WALL - 0.75, s * t, s * (t + 0.06))
        # The sign names the section the opening leads to
        x, z = _point(axis, at, (a + b) / 2, -s * 3)
        name = ROOMS[room_at(x, z)][1]
        sx, sz = _point(axis, at, (a + b) / 2, s * (t + 0.09))
        sign(sx, (OPENING + 0.7 + WALL - 0.75) / 2, sz, _sign_yaw(axis, s), 0.62, LAMP, name)


def _door_leaf(axis, at, a, b, door_id, effect):
    """The door block and the details that move with it"""
    if axis == "x":
        body = Box("blast" if effect == "boss" else "door", at, OPENING / 2, (a + b) / 2, 1.2, OPENING, b - a, True, True)
    else:
        body = Box("blast" if effect == "boss" else "door", (a + b) / 2, OPENING / 2, at, b - a, OPENING, 1.2, True, True)
    doors.append((door_id, body))

    def leaf(material, u0, u1, y0, y1, w0, w1):
        x0, x1, z0, z1 = _rect(axis, at, u0, u1, w0, w1)
        state_box(door_id, "leaf", material, x0, x1, y0, y1, z0, z1)
    mid = (a + b) / 2
    for s in (-1, 1):
        w0, w1 = s * 0.6, s * 0.66
        leaf("trim", mid - 0.05, mid + 0.05, 0.05, OPENING - 0.05, w0, w1)
        for y in (0.45, 3.85):
            leaf("frame", a + 0.1, b - 0.1, y, y + 0.16, w0, w1)
        leaf("centre", mid - 1.5, mid + 1.5, 2.25, 3.45, w0, s * 0.62)
        leaf("trim", a + 0.3, b - 0.3, 1.6, 1.85, w0, s * 0.7)
        for u in (a + 0.45, b - 0.45):
            leaf("steel", u - 0.15, u + 0.15, 1.45, 2.0, w0, s * 0.74)
        if effect == "boss":
            count = int((b - a) / 0.5)
            for k in range(count):
                u0 = a + (b - a) * k / count
                leaf("hazard" if k % 2 == 0 else "trim", u0, u0 + (b - a) / count, 0.0, 0.4, w0, s * 0.64)
        else:
            leaf("trim", a + 0.1, b - 0.1, 0.0, 0.3, w0, s * 0.64)


def wall(axis, at, a0, a1, openings=(), faces=(-1, 1)):
    """A wall along one axis at `at`, from a0 to a1, with openings (centre, width, door id or None).
    faces: the sides that get panelling and frames"""
    t = THICK / 2
    cuts = sorted((c - w / 2, c + w / 2, d) for c, w, d in openings)
    at_u = a0
    segments = []
    for a, b, d in cuts:
        if a > at_u:
            segments.append((at_u, a))
        _put(axis, at, "wall", a, b, OPENING, WALL, -t, t, True, True)
        if d is not None:
            _door_leaf(axis, at, a, b, d, DOOR_EFFECT[d])
        at_u = b
    if at_u < a1:
        segments.append((at_u, a1))
    for u0, u1 in segments:
        _put(axis, at, "wall", u0, u1, 0, WALL, -t, t, True, True)
    # The cap along the whole top
    _put(axis, at, "trim", a0, a1, WALL - 0.1, WALL + 0.12, -t - 0.12 if -1 in faces else -t, t + 0.12 if 1 in faces else t, False, True)
    gaps = [(a - 1.0, b + 1.0) for a, b, _ in cuts]
    for s in faces:
        for u0, u1 in segments:
            _dress(axis, at, u0, u1, s, gaps)
        for a, b, d in cuts:
            _frame(axis, at, a, b, s, d, True)


def shell(reactor, research, extraction):
    """Floor, outer walls and section walls, with every opening as it was: the Hub opens to both
    wings twice and to the Workshop; the wings to their south annexes, the annexes to the Workshop;
    Containment A to Research and B to the Reactor through scrap doors; Extraction's three blast
    doors from the Hub, Research and the Reactor"""
    I = INNER
    box("floor", -HALF - 1, HALF + 1, -1, 0, -HALF - 1, HALF + 1)
    # Outer walls, panelled inside only
    wall("x", -HALF - 0.5, -HALF, HALF, faces=(1,))
    wall("x", HALF + 0.5, -HALF, HALF, faces=(-1,))
    wall("z", -HALF - 0.5, -HALF - 1, HALF + 1, faces=(1,))
    wall("z", HALF + 0.5, -HALF - 1, HALF + 1, faces=(-1,))
    # Hub
    wall("x", -I, -I - 0.5, I + 0.5, [(-6, 5, None), (6, 5, None)])
    wall("x", I, -I - 0.5, I + 0.5, [(-6, 5, None), (6, 5, None)])
    wall("z", -I, -I + 0.5, I - 0.5, [(0, 6, None)])
    wall("z", I, -I + 0.5, I - 0.5, [(0, 6, extraction)])
    # The wings to their annexes, the annexes to the Workshop
    wall("z", -I, -HALF, -I - 0.5, [(-26, 5, None)])
    wall("z", -I, I + 0.5, HALF, [(26, 5, None)])
    wall("x", -I, -HALF, -I - 0.5, [(-26, 5, None)])
    wall("x", I, -HALF, -I - 0.5, [(-26, 5, None)])
    # North: scrap doors to Research and the Reactor, blast doors into Extraction
    wall("z", I, -HALF, -I - 0.5, [(-26, 5, research)])
    wall("z", I, I + 0.5, HALF, [(26, 5, reactor)])
    wall("x", -I, I + 0.5, HALF, [(26, 5, extraction)])
    wall("x", I, I + 0.5, HALF, [(26, 5, extraction)])


def ceilings(open_middle=("extraction",)):
    """A dropped ceiling 2.2 m deep round each section's edge with a light line along its inner
    edge, and two beams across the open middle"""
    for key, ((x0, x1, z0, z1), _, _, lamp) in ROOMS.items():
        d = 2.2 if key not in open_middle else 1.4
        y0, y1 = 5.7, 5.95
        for (a0, a1, b0, b1) in ((x0, x1, z0, z0 + d), (x0, x1, z1 - d, z1), (x0, x0 + d, z0 + d, z1 - d), (x1 - d, x1, z0 + d, z1 - d)):
            deco("ceiling", a0, a1, y0, y1, b0, b1, shadows=True)
        glow(lamp, x0 + d, x1 - d, y0 - 0.04, y0, z0 + d - 0.12, z0 + d)
        glow(lamp, x0 + d, x1 - d, y0 - 0.04, y0, z1 - d, z1 - d + 0.12)
        glow(lamp, x0 + d - 0.12, x0 + d, y0 - 0.04, y0, z0 + d, z1 - d)
        glow(lamp, x1 - d, x1 - d + 0.12, y0 - 0.04, y0, z0 + d, z1 - d)


def beams(key, axis, at_list, y=5.95):
    (x0, x1, z0, z1) = ROOMS[key][0]
    from kit import ibeam
    for p in at_list:
        if axis == "x":
            ibeam("frame", "x", x0, x1, p, y)
        else:
            ibeam("frame", "z", z0, z1, p, y)


def floors():
    """Each section's darker floor field, inset from its walls, with a lighter walkway border"""
    for key, ((x0, x1, z0, z1), _, _, _) in ROOMS.items():
        deco("floor_panel", x0 + 1.4, x1 - 1.4, 0, 0.01, z0 + 1.4, z1 - 1.4)
        for (a0, a1, b0, b1) in ((x0 + 1.2, x1 - 1.2, z0 + 1.2, z0 + 1.4), (x0 + 1.2, x1 - 1.2, z1 - 1.4, z1 - 1.2),
                                 (x0 + 1.2, x0 + 1.4, z0 + 1.4, z1 - 1.4), (x1 - 1.4, x1 - 1.2, z0 + 1.4, z1 - 1.4)):
            deco("walkway", a0, a1, 0, 0.012, b0, b1)


def threshold(axis, at, centre, width):
    """Hazard stripes on the floor through an opening"""
    a, b = centre - width / 2, centre + width / 2
    if axis == "x":
        stripes("z", a, b, at - 0.9, at + 0.9, 0, 0.015)
    else:
        stripes("x", a, b, at - 0.9, at + 0.9, 0, 0.015)
