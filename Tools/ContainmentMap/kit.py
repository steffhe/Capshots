"""The construction kit for Containment 09: boxes (optionally turned about y), and the shapes the
rooms are built from: n-sided prisms and rings, stairs, decks, railings, pipes, beams and the
section walls with their panelling, door frames and signs. Everything lands in the module-level
lists below, which generate.py writes out. Boxes made inside a kinetic() block become the moving
parts of a kinetic group instead (no colliders); zones are the areas' atmosphere.

Units are metres: x west to east, z south to north, y up. Yaw is in degrees, as Unity's: a box
turned by yaw has its local x along (cos, -sin) and its local z along (sin, cos) in world (x, z).
"""
import contextlib
import math

HALF = 40.0        # the playable square (the scene's boundary walls and MoonSurface match it)
INNER = 13.0       # section walls stand at x and z = +-13
WALL = 6.0         # walls: too tall to jump
THICK = 1.0
LOW = 1.1          # low cover
OPENING = 4.5      # openings and doors, with a lintel above where the signs go
DECK = 2.5
STEP = 0.25
SPAWN_LIFT = 1.2

boxes = []          # Box
doors = []          # (id, Box): the door blocks
door_visuals = []   # (id, state, Box): "open"/"closed" shown by door state, "leaf" moves with the door
signs = []          # (x, y, z, yaw, height, (r, g, b), text)
spawns = []         # squad spawns (x, y, z, yaw)
infected = []       # (x, y, z, door id that opens its section, 0 = open from the start)
workshops = []      # (x, y, z)
cooling_terminals = []  # Reactor cooling terminal interaction points (x, y, z)
power_console = None    # Reactor console objective point (x, y, z)
ammo_station = None     # Landing Bay energy refill point (x, y, z)
launch_pads = []         # (position, velocity, landing): deterministic Outbreak traversal pads
traps = []               # (center, size, phase offset ticks, paid only, door id): power-gated arc-floor hazards
facility_anchors = []    # (kind, stable id, door id, x, feet y, z)
stations = []            # (CoopMod kind, door id, interaction (x, y, z), emblem (x, y, z)): Outbreak machines
arena = []          # [(x, y, z)]: where Patient Zero lands
quest = []          # (kind, x, y, z, door id): main-quest locations ("log", "calibrate", "device", "decode", "extract")
kinetics = []       # (id, motion, power, pivot (x, y, z), axis (x, y, z), speed, amount, phase): moving prop groups
parts = []          # (group id, Box): boxes that move with a kinetic group (never colliders)
zones = []          # (name, (x0, x1, y0, y1, z0, z1), ambient rgb, fog rgb, fog density, sound, dark before power)
_group = None
CLEAR = []          # (x0, x1, z0, z1): wall space taken by props, kept free of pilasters


def f(v):
    s = ("%.3f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


class Box:
    def __init__(self, material, cx, cy, cz, sx, sy, sz, collider=True, shadows=True, yaw=0.0):
        yaw = yaw % 360.0
        if abs(yaw % 180.0) < 1e-6 or abs(yaw % 180.0 - 180.0) < 1e-6:
            yaw = 0.0
        elif abs(yaw % 180.0 - 90.0) < 1e-6:
            yaw, sx, sz = 0.0, sz, sx
        self.material = material
        self.cx, self.cy, self.cz = cx, cy, cz
        self.sx, self.sy, self.sz = abs(sx), abs(sy), abs(sz)
        self.yaw = yaw
        self.collider = collider
        self.shadows = shadows
        r = math.radians(yaw)
        c, s = abs(math.cos(r)), abs(math.sin(r))
        hx = (c * self.sx + s * self.sz) / 2
        hz = (s * self.sx + c * self.sz) / 2
        self.x0, self.x1 = cx - hx, cx + hx
        self.y0, self.y1 = cy - self.sy / 2, cy + self.sy / 2
        self.z0, self.z1 = cz - hz, cz + hz

    def centre_size(self):
        return self.cx, self.cy, self.cz, self.sx, self.sy, self.sz

    def covers(self, x, z, margin=0.0):
        """Whether (x, z) is inside the box's footprint grown by margin"""
        r = math.radians(self.yaw)
        dx, dz = x - self.cx, z - self.cz
        lx = dx * math.cos(r) - dz * math.sin(r)
        lz = dx * math.sin(r) + dz * math.cos(r)
        return abs(lx) <= self.sx / 2 + margin and abs(lz) <= self.sz / 2 + margin

    def fields(self):
        return "%s %s %s %s %s %s" % (f(self.cx), f(self.cy), f(self.cz), f(self.sx), f(self.sy), f(self.sz))

    def line(self):
        if self.material == "-":
            flags = "o"
        else:
            flags = ("" if self.collider else "n") + ("" if self.shadows else "s")
        out = "b %s %s %s" % (self.material, self.fields(), flags or "-")
        return out + (" " + f(self.yaw) if self.yaw else "")


def _aa(material, x0, x1, y0, y1, z0, z1, collider, shadows):
    x0, x1, y0, y1, z0, z1 = min(x0, x1), max(x0, x1), min(y0, y1), max(y0, y1), min(z0, z1), max(z0, z1)
    return Box(material, (x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2, x1 - x0, y1 - y0, z1 - z0, collider, shadows)


def _add(b):
    if _group is None:
        boxes.append(b)
    else:
        b.collider = False
        b.shadows = False
        parts.append((_group, b))
    return b


@contextlib.contextmanager
def kinetic(motion, power="always", pivot=(0.0, 0.0, 0.0), axis=(0.0, 1.0, 0.0), speed=0.1, amount=0.0, phase=0.0):
    """Boxes made inside move together (OfficeMap/ContainmentAtmosphere, cosmetic): "spin" (speed turns a
    second), "swing" (amount degrees each way) about axis through pivot, or "bob" (amount metres along
    axis). power: "always", "powered" (still until Reactor power) or "faulty" (twitching until then).
    motion None: an ordinary, static block."""
    global _group
    if motion is None:
        yield None
        return
    assert _group is None, "kinetic groups don't nest"
    gid = len(kinetics) + 1
    kinetics.append((gid, motion, power, tuple(pivot), tuple(axis), speed, amount, phase))
    _group = gid
    try:
        yield gid
    finally:
        _group = None


def zone(name, x0, x1, y0, y1, z0, z1, ambient, fog, density, sound, dark):
    zones.append((name, (min(x0, x1), max(x0, x1), min(y0, y1), max(y0, y1), min(z0, z1), max(z0, z1)),
                  ambient, fog, density, sound, dark))


def box(material, x0, x1, y0, y1, z0, z1, solid=True, shadows=True):
    """A solid box (the usual: walls, cover, floors)"""
    return _add(_aa(material, x0, x1, y0, y1, z0, z1, solid, shadows))


def deco(material, x0, x1, y0, y1, z0, z1, shadows=False):
    """Detail with no collider: panels, trims, anything out of reach or too small to bump into"""
    return box(material, x0, x1, y0, y1, z0, z1, False, shadows)


def glow(material, x0, x1, y0, y1, z0, z1):
    return box(material, x0, x1, y0, y1, z0, z1, False, False)


def collider_only(x0, x1, y0, y1, z0, z1):
    """An invisible collider (railings)"""
    return box("-", x0, x1, y0, y1, z0, z1, True, False)


def obox(material, cx, cy, cz, sx, sy, sz, yaw, solid=False, shadows=False):
    return _add(Box(material, cx, cy, cz, sx, sy, sz, solid, shadows, yaw))


def state_box(door, state, material, x0, x1, y0, y1, z0, z1):
    """Shown only while a door is closed ("closed") or open ("open"), or part of its moving leaf ("leaf")"""
    door_visuals.append((door, state, _aa(material, x0, x1, y0, y1, z0, z1, False, False)))


def state_obox(door, state, material, cx, cy, cz, sx, sy, sz, yaw=0.0):
    door_visuals.append((door, state, Box(material, cx, cy, cz, sx, sy, sz, False, False, yaw)))


def state_ngon(door, state, material, cx, cz, y0, y1, apothem, n=8, rot=0.0):
    side = 2 * apothem * math.tan(math.pi / n)
    for k in range(n // 2):
        state_obox(door, state, material, cx, (y0 + y1) / 2, cz, side, y1 - y0, 2 * apothem, rot + k * 360.0 / n)


def clear_rect(x0, x1, z0, z1):
    CLEAR.append((min(x0, x1), max(x0, x1), min(z0, z1), max(z0, z1)))


# Advance widths of the world font (Barlow Medium, UITheme.SetWorldFont) in ems; OfficeMap sets a
# sign's font size so one em is 1.3 times the sign's height
ADVANCE = {
    'A': .63, 'B': .624, 'C': .607, 'D': .618, 'E': .598, 'F': .565, 'G': .613, 'H': .645, 'I': .26, 'J': .579,
    'K': .616, 'L': .57, 'M': .715, 'N': .673, 'O': .622, 'P': .593, 'Q': .582, 'R': .613, 'S': .588, 'T': .574,
    'U': .641, 'V': .601, 'W': .878, 'X': .604, 'Y': .585, 'Z': .551, '0': .566, '1': .352, '2': .544, '3': .524,
    '4': .57, '5': .523, '6': .523, '7': .481, '8': .527, '9': .525, ' ': .2, '/': .426, '-': .4, '.': .275,
    '+': .495, ':': .348, "'": .145, '!': .328, ',': .264,
}
SIGN_EM = 1.3
MIN_SIGN = 0.12
sign_problems = []


def text_width(text, height):
    """How wide a sign's text is drawn, in metres"""
    return sum(ADVANCE.get(c, 0.65) for c in text) * SIGN_EM * height


def sign(x, y, z, yaw, height, colour, text, width=None):
    """Text at (x, y, z) facing along yaw. width: the space it's on; the text shrinks to fit inside it"""
    if width is not None:
        height = min(height, 0.94 * width / max(0.01, text_width(text, 1.0)))
        if height < MIN_SIGN:
            sign_problems.append("sign %r doesn't fit in %s m" % (text, f(width)))
    signs.append((x, y, z, yaw, height, colour, text))


class Local:
    """A frame at (cx, cz) turned by yaw: props are written in it, local +z being their front"""

    def __init__(self, cx, cz, yaw=0.0, y=0.0):
        self.cx, self.cz, self.yaw, self.y = cx, cz, yaw % 360.0, y
        r = math.radians(self.yaw)
        self.c, self.s = math.cos(r), math.sin(r)

    def at(self, lx, lz):
        return self.cx + lx * self.c + lz * self.s, self.cz - lx * self.s + lz * self.c

    def box(self, material, lx0, lx1, y0, y1, lz0, lz1, solid=False, shadows=False, yaw=0.0):
        x, z = self.at((lx0 + lx1) / 2, (lz0 + lz1) / 2)
        return obox(material, x, self.y + (y0 + y1) / 2, z, abs(lx1 - lx0), abs(y1 - y0), abs(lz1 - lz0), self.yaw + yaw, solid, shadows)

    def clear(self, lx0, lx1, lz0, lz1):
        xs, zs = zip(*(self.at(a, b) for a in (lx0, lx1) for b in (lz0, lz1)))
        clear_rect(min(xs), max(xs), min(zs), max(zs))

    def glow(self, material, lx0, lx1, y0, y1, lz0, lz1):
        return self.box(material, lx0, lx1, y0, y1, lz0, lz1)

    def ngon(self, material, lx, lz, y0, y1, apothem, n=8, rot=0.0, solid=False, shadows=False):
        x, z = self.at(lx, lz)
        return ngon(material, x, z, self.y + y0, self.y + y1, apothem, n, rot + self.yaw, solid, shadows)

    def sign(self, lx, y, lz, height, colour, text, width=None):
        """Text on a face looking along local +z (read from in front), shrunk to fit width"""
        x, z = self.at(lx, lz)
        sign(x, self.y + y, z, self.yaw + 180.0, height, colour, text, width)


def ngon(material, cx, cz, y0, y1, apothem, n=8, rot=0.0, solid=False, shadows=False):
    """A regular n-sided prism (n even): the union of n/2 strips through the middle, each as long as
    the prism is wide across its faces and as wide as one face"""
    side = 2 * apothem * math.tan(math.pi / n)
    out = []
    for k in range(n // 2):
        out.append(obox(material, cx, (y0 + y1) / 2, cz, side, y1 - y0, 2 * apothem, rot + k * 360.0 / n, solid, shadows))
    return out


def ring(material, cx, cz, y0, y1, apothem, thick, n=8, rot=0.0, solid=False, shadows=False, skip=(), materials=None):
    """The faces of an n-sided ring: one slab per face, centred on the apothem. skip leaves faces out;
    materials alternates per face"""
    side = 2 * (apothem + thick / 2) * math.tan(math.pi / n)
    for k in range(n):
        if k in skip:
            continue
        a = math.radians(rot + k * 360.0 / n)
        # Face k looks along angle a (measured from +x toward +z); its slab runs along the tangent
        x, z = cx + apothem * math.cos(a), cz + apothem * math.sin(a)
        m = materials[k % len(materials)] if materials else material
        obox(m, x, (y0 + y1) / 2, z, thick, y1 - y0, side, -math.degrees(a), solid, shadows)


def vertex(cx, cz, apothem, n, k, rot=0.0):
    """Corner k of an n-gon (between faces k and k + 1)"""
    a = math.radians(rot + (k + 0.5) * 360.0 / n)
    r = apothem / math.cos(math.pi / n)
    return cx + r * math.cos(a), cz + r * math.sin(a)


def stairs(material, x0, x1, z0, z1, top, going, bottom=0.0, trim=None):
    """Steps over x0..x1, z0..z1 from bottom up to top in the direction going (+x, -x, +z, -z),
    none more than STEP high; trim draws a nosing on each step"""
    count = max(1, int(math.ceil((top - bottom) / STEP - 1e-6)))
    for i in range(count):
        t0, t1 = i / count, (i + 1) / count
        h = bottom + (top - bottom) * t1
        if going == "+x":
            a, b, c, d = x0 + (x1 - x0) * t0, x0 + (x1 - x0) * t1, z0, z1
        elif going == "-x":
            a, b, c, d = x1 - (x1 - x0) * t1, x1 - (x1 - x0) * t0, z0, z1
        elif going == "+z":
            a, b, c, d = x0, x1, z0 + (z1 - z0) * t0, z0 + (z1 - z0) * t1
        else:
            a, b, c, d = x0, x1, z1 - (z1 - z0) * t1, z1 - (z1 - z0) * t0
        box(material, a, b, bottom, h, c, d)
        # Art pass: a darker riser on each step's face and a stepped stringer plate either side
        prev = bottom + (top - bottom) * t0
        r = 0.012
        if going == "+x":
            deco("trim", a - r, a, prev, h - 0.04, c + 0.05, d - 0.05)
        elif going == "-x":
            deco("trim", b, b + r, prev, h - 0.04, c + 0.05, d - 0.05)
        elif going == "+z":
            deco("trim", a + 0.05, b - 0.05, prev, h - 0.04, c - r, c)
        else:
            deco("trim", a + 0.05, b - 0.05, prev, h - 0.04, d, d + r)
        if going in ("+x", "-x"):
            for z in (c - 0.05, d):
                deco("frame", a, b, bottom, h + 0.12, z, z + 0.05)
        else:
            for x in (a - 0.05, b):
                deco("frame", x, x + 0.05, bottom, h + 0.12, c, d)
        if trim:
            n = 0.06
            if going == "+x":
                deco(trim, a, a + n, h - 0.04, h + 0.005, c, d)
            elif going == "-x":
                deco(trim, b - n, b, h - 0.04, h + 0.005, c, d)
            elif going == "+z":
                deco(trim, a, b, h - 0.04, h + 0.005, c, c + n)
            else:
                deco(trim, a, b, h - 0.04, h + 0.005, d - n, d)


def deck(material, x0, x1, z0, z1, top, posts="frame", post_every=4.0, edge="trim"):
    """A raised floor 0.2 m thick on posts, with headroom under it"""
    box(material, x0, x1, top - 0.2, top, z0, z1)
    deco(edge, x0 - 0.04, x1 + 0.04, top - 0.32, top - 0.18, z0 - 0.04, z1 + 0.04, shadows=True)
    nx = max(1, int(round((x1 - x0) / post_every)))
    nz = max(1, int(round((z1 - z0) / post_every)))
    for i in range(nx + 1):
        for j in range(nz + 1):
            if 0 < i < nx and 0 < j < nz:
                continue
            x = min(x1 - 0.2, max(x0 + 0.2, x0 + (x1 - x0) * i / nx))
            z = min(z1 - 0.2, max(z0 + 0.2, z0 + (z1 - z0) * j / nz))
            box(posts, x - 0.18, x + 0.18, 0, top - 0.2, z - 0.18, z + 0.18)


def railing(x0, z0, x1, z1, y, gaps=(), material="frame", glow_mat=None):
    """A railing 1.05 m high along an axis-aligned line, posts every 1.5 m, with an invisible collider;
    gaps are (from, to) along the line where it's open (a safe drop)"""
    along_x = abs(x1 - x0) >= abs(z1 - z0)
    a0, a1 = (min(x0, x1), max(x0, x1)) if along_x else (min(z0, z1), max(z0, z1))
    fixed = z0 if along_x else x0
    cuts = sorted(gaps)
    spans, at = [], a0
    for g0, g1 in cuts:
        if g0 > at:
            spans.append((at, g0))
        at = max(at, g1)
    if at < a1:
        spans.append((at, a1))

    def put(mat, u0, u1, yy0, yy1, w=0.05, solid=False):
        if along_x:
            box(mat, u0, u1, yy0, yy1, fixed - w, fixed + w, solid, False)
        else:
            box(mat, fixed - w, fixed + w, yy0, yy1, u0, u1, solid, False)
    for u0, u1 in spans:
        put("-", u0, u1, y, y + 1.05, 0.06, True)
        put(material, u0, u1, y + 0.98, y + 1.06, 0.06)
        put(material, u0, u1, y + 0.5, y + 0.55, 0.035)
        if glow_mat:
            put(glow_mat, u0, u1, y + 0.94, y + 0.98, 0.04)
        count = max(1, int(round((u1 - u0) / 1.5)))
        for i in range(count + 1):
            u = u0 + (u1 - u0) * i / count
            put(material, u - 0.05, u + 0.05, y, y + 1.0, 0.05)


def pipe(material, axis, a0, a1, p, q, r, flange="trim", flange_every=3.0, solid=False):
    """A horizontal pipe of radius r along axis ("x": p is z; "z": p is x) at height q: two crossed
    slabs make an octagonal section, with flanges"""
    k = r * 0.83

    def put(mat, u0, u1, h, w, shadows=False):
        if axis == "x":
            box(mat, u0, u1, q - h, q + h, p - w, p + w, solid, shadows)
        else:
            box(mat, p - w, p + w, q - h, q + h, u0, u1, solid, shadows)
    put(material, a0, a1, k, r, True)
    put(material, a0, a1, r, k)
    if flange and flange_every:
        count = max(1, int((a1 - a0) / flange_every))
        for i in range(1, count + 1):
            u = a0 + (a1 - a0) * i / (count + 1)
            put(flange, u - 0.08, u + 0.08, r * 1.18, r * 1.18)


def vpipe(material, x, z, y0, y1, r, flange="trim"):
    ngon(material, x, z, y0, y1, r, 8)
    if flange:
        for y in (y0 + 0.15, y1 - 0.15):
            ngon(flange, x, z, y - 0.07, y + 0.07, r * 1.2, 8)


def ibeam(material, axis, a0, a1, p, y, depth=0.45, width=0.3, shadows=True):
    """An I-beam with its top at y: web and two flanges"""
    def put(u0, u1, y0, y1, w, sh):
        if axis == "x":
            deco(material, u0, u1, y0, y1, p - w, p + w, sh)
        else:
            deco(material, p - w, p + w, y0, y1, u0, u1, sh)
    put(a0, a1, y - depth, y, 0.06, shadows)
    put(a0, a1, y - 0.07, y, width / 2, False)
    put(a0, a1, y - depth, y - depth + 0.07, width / 2, False)


def column(material, x, z, y0, y1, half=0.4, base="trim", cap="trim", solid=True, n=8):
    """An n-sided column with a wider foot and capital"""
    ngon(material, x, z, y0, y1, half, n, 0, solid, True)
    ngon(base, x, z, y0, y0 + 0.35, half + 0.12, n)
    # The capital stands a little proud of the shaft, so their tops never share a plane
    ngon(cap, x, z, y1 - 0.3, y1 + 0.02, half + 0.1, n)


def stripes(axis, a0, a1, fixed0, fixed1, y0, y1, mats=("hazard", "trim"), width=0.4):
    """Alternating hazard stripes along an axis (thin boxes for floors or frames)"""
    count = max(1, int(round((a1 - a0) / width)))
    for i in range(count):
        u0, u1 = a0 + (a1 - a0) * i / count, a0 + (a1 - a0) * (i + 1) / count
        m = mats[i % len(mats)]
        if axis == "x":
            deco(m, u0, u1, y0, y1, fixed0, fixed1)
        else:
            deco(m, fixed0, fixed1, y0, y1, u0, u1)


def chevron(material, x, z, direction, size=0.7, y=0.03):
    """A floor arrow pointing along direction (degrees: 0 = +z, 90 = +x)"""
    L = Local(x, z, direction)
    arm = size * 0.72
    L.box(material, -size / 4 - 0.07, -size / 4 + 0.07, y - 0.012, y, -size / 4 - arm / 2, -size / 4 + arm / 2, yaw=45)
    L.box(material, size / 4 - 0.07, size / 4 + 0.07, y - 0.012, y, -size / 4 - arm / 2, -size / 4 + arm / 2, yaw=-45)
