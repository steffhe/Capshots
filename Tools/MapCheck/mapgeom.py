#!/usr/bin/env python3
"""Geometry checks and fixes for box-built maps (the OfficeMapData format: Office, Prototype,
Downtown, Containment 09).

    python3 Tools/MapCheck/mapgeom.py Assets/Resources/Maps/Downtown.txt [--limit N] [--strict]

Problems it looks for:
  dup        two identical drawn boxes
  hidden     a drawn opaque box entirely inside another one, so it can never be seen
  zfight     two drawn faces facing the same way in the same plane (within NEAR), overlapping,
             with different looks, at a spot that isn't buried in other geometry: they flicker
  float      a drawn box touching nothing: no face within 3 cm of any other box or the ground
  spawn      a spawn point whose drone would stand inside a collider

resolve() fixes dup, hidden and zfight in place: the face that moves is the smaller or the
non-colliding one, pushed NUDGE proud of the other so the depth buffer always has a winner. It
never moves a box the caller marks frozen. Floating boxes need a person to decide where they go,
so they are only reported. Generators call resolve() before writing (Tools/ContainmentMap) and
--strict fails when anything is left.
"""
import math
import sys
from collections import defaultdict

NEAR = 0.0075      # faces closer than this flicker at a distance
NUDGE = 0.008      # how far proud a moved face ends up (under 1 cm, so standing heights hold)
TOUCH = 0.03       # within this a box counts as resting on or fixed to another
CELL = 4.0
RUNTIME = []       # positions of machines built at load (filled by parse_lines)


class Box:
    """One box. c/s are world centre and the box's own size; yaw in degrees about y."""

    def __init__(self, mat, c, s, yaw=0.0, collider=True, drawn=True, kind="opaque", flags="-", tag="b", ref=None):
        self.mat, self.yaw, self.collider, self.drawn, self.kind = mat, yaw % 360.0, collider, drawn, kind
        self.flags, self.tag, self.ref = flags, tag, ref
        self.c, self.s = list(c), list(s)
        self.removed = False
        self.frozen = False
        self.update()

    def update(self):
        q = self.yaw
        f = q % 90.0
        if f > 90.0 - 1e-4:
            f = 0.0
        self.frame = round(f, 3)
        self.quarter = int(round((q - f) / 90.0)) % 4
        a = math.radians(f)
        self.cos, self.sin = math.cos(a), math.sin(a)
        x, y, z = self.c
        fc = (x * self.cos - z * self.sin, y, x * self.sin + z * self.cos)
        fs = self.frame_size()
        self.lo = [fc[k] - fs[k] / 2 for k in range(3)]
        self.hi = [fc[k] + fs[k] / 2 for k in range(3)]
        r = math.radians(self.yaw)
        ex = abs(math.cos(r)) * self.s[0] / 2 + abs(math.sin(r)) * self.s[2] / 2
        ez = abs(math.sin(r)) * self.s[0] / 2 + abs(math.cos(r)) * self.s[2] / 2
        self.wlo = (x - ex, y - self.s[1] / 2, z - ez)
        self.whi = (x + ex, y + self.s[1] / 2, z + ez)

    def size_index(self, axis):
        """Which of the box's own size components lies along frame axis 0/1/2"""
        if axis == 1 or self.quarter % 2 == 0:
            return axis
        return 2 - axis

    def frame_size(self):
        return [self.s[self.size_index(k)] for k in range(3)]

    def move_face(self, axis, sign, delta):
        """Grow (delta > 0) or shrink the face on frame axis/sign by delta metres"""
        self.s[self.size_index(axis)] += delta
        fc = [(self.lo[k] + self.hi[k]) / 2 for k in range(3)]
        fc[axis] += sign * delta / 2
        self.c = [fc[0] * self.cos + fc[2] * self.sin, fc[1], -fc[0] * self.sin + fc[2] * self.cos]
        self.update()

    def face_drawn(self, axis, sign):
        if axis == 1 and sign < 0 and "b" in self.flags:
            return False
        if axis == 1 and sign > 0 and "t" in self.flags:
            return False
        return True


# ------------------------------------------------------------------ map files

def _fmt(v):
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def parse_lines(lines):
    """Boxes from a map file's lines (b, x and v). Box.ref is the line index."""
    del RUNTIME[:]
    kinds, looks, boxes, spawns = {}, {}, [], []
    for n, raw in enumerate(lines):
        p = raw.split()
        if not p or p[0].startswith("#"):
            continue
        if p[0] == "m":
            kinds[p[1]] = p[9] if len(p) > 9 else "opaque"
            looks[p[1]] = tuple(p[2:9])
        elif p[0] == "b":
            if len(p) > 10 and float(p[10]) != 0.0:
                continue  # pitched collider ramps
            flags = p[8]
            yaw = float(p[9]) if len(p) > 9 else 0.0
            drawn = p[1] != "-" and "o" not in flags
            boxes.append(Box(p[1], map(float, p[2:5]), map(float, p[5:8]), yaw, "o" in flags or "n" not in flags,
                             drawn, kinds.get(p[1], "none"), flags, "b", n))
        elif p[0] == "x":
            yaw = float(p[9]) if len(p) > 9 else 0.0
            boxes.append(Box(p[2], map(float, p[3:6]), map(float, p[6:9]), yaw, False, True, kinds.get(p[2], "none"), "n", "x", n))
        elif p[0] == "v":
            yaw = float(p[10]) if len(p) > 10 else 0.0
            boxes.append(Box(p[3], map(float, p[4:7]), map(float, p[7:10]), yaw, False, True, kinds.get(p[3], "none"), "n", "v", n))
        elif p[0] == "p":
            # Breakable glass panes: not boxes, but things are fixed to them
            boxes.append(Box("pane", map(float, p[1:4]), map(float, p[4:7]), 0.0, False, False, "glass", "n", "p", n))
        elif p[0] == "s":
            spawns.append((n, tuple(map(float, p[1:4]))))
        elif p[0] in ("u", "w", "n", "q", "r", "h"):
            # Machines the game builds at load (stations, terminals, facility props): file boxes
            # dressing them are attached to geometry this file doesn't hold
            at = p[2:5] if p[0] == "u" else p[4:7] if p[0] == "h" else p[1:4]
            RUNTIME.append(tuple(map(float, at)))
    return kinds, looks, boxes, spawns


def write_lines(lines, boxes):
    """The file's lines with resolved b boxes written back (removed ones dropped)"""
    out = list(lines)
    for b in boxes:
        if b.tag != "b":
            continue
        if b.removed:
            out[b.ref] = None
            continue
        p = out[b.ref].split()
        if b.mat == "-" and p[1] != "-":
            p[1] = "-"
            p[8] = "o"
        p[2:5] = [_fmt(v) for v in b.c]
        p[5:8] = [_fmt(v) for v in b.s]
        out[b.ref] = " ".join(p)
    return [l for l in out if l is not None]


# ------------------------------------------------------------------ analysis

def _grid(boxes, world=False):
    grid = defaultdict(list)
    for b in boxes:
        lo, hi = (b.wlo, b.whi) if world else (b.lo, b.hi)
        key = None if world else b.frame
        for gx in range(int(math.floor(lo[0] / CELL)), int(math.floor(hi[0] / CELL)) + 1):
            for gz in range(int(math.floor(lo[2] / CELL)), int(math.floor(hi[2] / CELL)) + 1):
                grid[(key, gx, gz)].append(b)
    return grid


def _near(grid, b, pad, world=False):
    lo, hi = (b.wlo, b.whi) if world else (b.lo, b.hi)
    key = None if world else b.frame
    seen = {id(b)}
    for gx in range(int(math.floor((lo[0] - pad) / CELL)), int(math.floor((hi[0] + pad) / CELL)) + 1):
        for gz in range(int(math.floor((lo[2] - pad) / CELL)), int(math.floor((hi[2] + pad) / CELL)) + 1):
            for o in grid.get((key, gx, gz), ()):
                if id(o) not in seen:
                    seen.add(id(o))
                    yield o


def analyse(boxes, looks, spawns=(), ground=True, floats=True):
    live = [b for b in boxes if not b.removed]
    drawn = [b for b in live if b.drawn and b.tag == "b" and b.kind in ("opaque", "glow", "pulse", "glass")]
    solid = [b for b in drawn if b.kind != "glass"]
    grid, solid_grid = _grid(drawn), _grid(solid)
    floor_grid = _grid([b for b in solid if b.collider or b.kind == "opaque"], world=True)
    issues = defaultdict(list)

    def on_floor(x, y, z, a, b):
        """An underside resting on (or within 3 cm of) another box's top is never seen"""
        for o in floor_grid.get((None, int(math.floor(x / CELL)), int(math.floor(z / CELL))), ()):
            # (a 2 cm margin: a box spanning two others rests on both, even over the seam)
            if o is not a and o is not b and o.wlo[0] - 0.02 <= x <= o.whi[0] + 0.02 and o.wlo[2] - 0.02 <= z <= o.whi[2] + 0.02 \
                    and y - TOUCH <= o.whi[1] <= y + 0.002:
                return True
        return False

    def buried(pt, frame, a, b):
        gx, gz = int(math.floor(pt[0] / CELL)), int(math.floor(pt[2] / CELL))
        for o in solid_grid.get((frame, gx, gz), ()):
            if o is not a and o is not b and all(o.lo[k] < pt[k] < o.hi[k] for k in range(3)):
                return True
        return False

    done = set()
    for a in drawn:
        for b in _near(grid, a, 0.05):
            key = (min(id(a), id(b)), max(id(a), id(b)))
            if key in done:
                continue
            done.add(key)
            ov = [min(a.hi[k], b.hi[k]) - max(a.lo[k], b.lo[k]) for k in range(3)]
            if min(ov) < -NEAR:
                continue
            if a.mat == b.mat and all(abs(a.lo[k] - b.lo[k]) < 1e-3 and abs(a.hi[k] - b.hi[k]) < 1e-3 for k in range(3)):
                issues["dup"].append((a, b, None))
                continue
            if a.kind == "opaque" and b.kind == "opaque":
                for inner, outer in ((a, b), (b, a)):
                    # Inside. A face flush with the outer's counts as buried only if it's an underside or
                    # looks the same; a differently coloured flush face is meant to show (an inset
                    # panel), so it's left for the zfight check, which pushes it proud instead
                    if all(outer.lo[k] - 1e-4 <= inner.lo[k] and inner.hi[k] <= outer.hi[k] + 1e-4 for k in range(3)):
                        same_look = inner.mat == outer.mat or looks.get(inner.mat) == looks.get(outer.mat)
                        flush = [(k, -1) for k in range(3) if abs(inner.lo[k] - outer.lo[k]) <= 1e-4] + \
                                [(k, 1) for k in range(3) if abs(inner.hi[k] - outer.hi[k]) <= 1e-4]
                        if same_look or all(k == 1 and sg < 0 for k, sg in flush):
                            issues["hidden"].append((inner, outer, None))
            same = a.mat == b.mat or looks.get(a.mat) == looks.get(b.mat)
            for axis in range(3):
                o1, o2 = [k for k in range(3) if k != axis]
                if ov[o1] <= 0.005 or ov[o2] <= 0.005:
                    continue
                for sign in (-1, 1):
                    pa = a.hi[axis] if sign > 0 else a.lo[axis]
                    pb = b.hi[axis] if sign > 0 else b.lo[axis]
                    d = abs(pa - pb)
                    # Identical untextured surfaces can't be told apart, so their overlap never shows
                    if d >= NEAR or (same and (d <= 0.0025 or (looks.get(a.mat) or ("",) * 5)[4] == "none")):
                        continue
                    if not (a.face_drawn(axis, sign) and b.face_drawn(axis, sign)):
                        continue
                    lo1, hi1 = max(a.lo[o1], b.lo[o1]), min(a.hi[o1], b.hi[o1])
                    lo2, hi2 = max(a.lo[o2], b.lo[o2]), min(a.hi[o2], b.hi[o2])
                    if axis == 1 and sign < 0:
                        fx, fz = (lo1 + hi1) / 2, (lo2 + hi2) / 2
                        wx, wz = fx * a.cos + fz * a.sin, -fx * a.sin + fz * a.cos
                        if on_floor(wx, min(pa, pb), wz, a, b):
                            continue
                    visible = False
                    for f1 in (0.5, 0.1, 0.9):
                        for f2 in (0.5, 0.1, 0.9):
                            pt = [0.0, 0.0, 0.0]
                            pt[axis] = max(pa, pb) + 0.01 if sign > 0 else min(pa, pb) - 0.01
                            pt[o1] = lo1 + (hi1 - lo1) * f1
                            pt[o2] = lo2 + (hi2 - lo2) * f2
                            if not buried(pt, a.frame, a, b):
                                visible = True
                                break
                        if visible:
                            break
                    if visible:
                        issues["zfight"].append((a, b, (axis, sign, d)))
    if floats:
        wgrid = _grid(live, world=True)
        for a in solid:
            if ground and -0.06 <= a.wlo[1] <= 0.06:
                continue
            if any(abs(a.c[0] - r[0]) < 2.0 and abs(a.c[2] - r[2]) < 2.0 and -0.5 < a.c[1] - r[1] < 3.5 for r in RUNTIME):
                continue
            if not any(max(max(a.wlo[k] - b.whi[k], b.wlo[k] - a.whi[k]) for k in range(3)) <= TOUCH
                       for b in _near(wgrid, a, 0.05, world=True)):
                issues["float"].append((a, None, None))
    colliders = [b for b in live if b.collider and b.frame == 0.0]
    for ref, pt in spawns:
        for b in colliders:
            cx = min(max(pt[0], b.wlo[0]), b.whi[0])
            cz = min(max(pt[2], b.wlo[2]), b.whi[2])
            if (cx - pt[0]) ** 2 + (cz - pt[2]) ** 2 < 0.45 ** 2 and b.wlo[1] < pt[1] + 0.9 and b.whi[1] > pt[1] - 0.95:
                issues["spawn"].append((b, None, (ref, pt)))
    return issues


# ------------------------------------------------------------------ fixes

def _face_area(b, axis):
    o1, o2 = [k for k in range(3) if k != axis]
    return (b.hi[o1] - b.lo[o1]) * (b.hi[o2] - b.lo[o2])


def resolve(boxes, looks, passes=8, log=None, nudge=NUDGE):
    """Fixes dup, hidden and zfight problems in place. Returns the counts it fixed. A generator
    that rounds coordinates passes a nudge that survives its rounding."""
    fixed = defaultdict(int)
    for _ in range(passes):
        issues = analyse(boxes, looks, floats=False)
        if not (issues["dup"] or issues["hidden"] or issues["zfight"]):
            break
        for a, b, _x in issues["dup"]:
            if not (a.removed or b.removed):
                gone = b if not b.frozen else a
                if b.collider and not a.collider:
                    a.collider = True
                    a.flags = a.flags.replace("n", "") or "-"
                gone.removed = True
                fixed["dup"] += 1
        for inner, outer, _x in issues["hidden"]:
            if inner.removed or outer.removed or inner.frozen:
                continue
            if inner.collider and not outer.collider:
                inner.mat, inner.drawn = "-", False   # keep it as an invisible collider
            else:
                inner.removed = True
            fixed["hidden"] += 1
        moved = set()
        for a, b, (axis, sign, d) in issues["zfight"]:
            if a.removed or b.removed:
                continue
            key = (id(a), id(b), axis, sign)
            if key in moved:
                continue
            moved.add(key)
            # The box that moves: not a frozen one, rather one without a collider, else the
            # smaller face (a trim or panel moves off a wall, never the wall)
            cands = [x for x in (a, b) if not x.frozen]
            if not cands:
                continue
            cands.sort(key=lambda x: (x.collider, _face_area(x, axis)))
            m = cands[0]
            other = b if m is a else a
            face = m.hi[axis] if sign > 0 else m.lo[axis]
            if axis == 1 and sign < 0:
                # Undersides: lift the mover's instead of pushing it down, so nothing grows
                # through a floor or below the map
                delta = -((other.lo[axis] + nudge) - face)
                if delta >= 0 or delta < -0.02 or m.hi[1] - m.lo[1] + delta < 0.004:
                    continue
            else:
                delta = ((other.hi[axis] if sign > 0 else other.lo[axis]) + sign * nudge - face) * sign
                if delta <= 0 or delta > 0.02:
                    continue
            m.move_face(axis, sign, delta)
            fixed["zfight"] += 1
            if log is not None:
                log.append("moved %s face %s%s by %.4f off %s" % (m.mat, "+-"[sign < 0], "xyz"[axis], delta, other.mat))
    return fixed


def check_file(path, limit=20, fix=False, frozen=None, strict=False):
    lines = open(path, encoding="utf-8").read().split("\n")
    kinds, looks, boxes, spawns = parse_lines(lines)
    if frozen:
        for b in boxes:
            b.frozen = frozen(b)
    if fix:
        fixed = resolve(boxes, looks)
        print("%s: fixed %s" % (path, dict(fixed)))
        lines = write_lines(lines, boxes)
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("\n".join(lines))
        kinds, looks, boxes, spawns = parse_lines(lines)
    issues = analyse(boxes, looks, spawns)
    print("%s: %s" % (path, ", ".join("%s %d" % (k, len(issues.get(k, []))) for k in ("dup", "hidden", "zfight", "float", "spawn"))))
    for k in ("dup", "hidden", "zfight", "float", "spawn"):
        for a, b, extra in issues.get(k, [])[:limit]:
            s = "  [%s] line %d %s at (%s)" % (k, a.ref + 1, a.mat, ", ".join("%.2f" % v for v in a.c))
            if b is not None:
                s += " / line %d %s" % (b.ref + 1, b.mat)
            if k == "zfight":
                s += " (%s%s, %.4f m)" % ("+-"[extra[1] < 0], "xyz"[extra[0]], extra[2])
            print(s)
    bad = sum(len(issues.get(k, [])) for k in ("dup", "hidden", "zfight", "spawn"))
    return 1 if strict and bad else 0


if __name__ == "__main__":
    args = sys.argv[1:]
    limit = int(args[args.index("--limit") + 1]) if "--limit" in args else 20
    status = 0
    for p in [a for a in args if a.endswith(".txt")]:
        status |= check_file(p, limit, strict="--strict" in args)
    sys.exit(status)
