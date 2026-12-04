"""Checks on the generated layout: every spawn, the Workshop and the arena stand on something, clear
and inside the map; materials exist; doors fit; nothing sticks out of the map; and, on a 0.5 m grid
with the player's size and step, which of them can be walked to from the Hub with the doors as they
start (only the open sections' spawns) and with each door opened in turn (that door's too)."""
from collections import deque
import kit
from kit import HALF, INNER, SPAWN_LIFT, f

PLAYER_RADIUS, PLAYER_HEIGHT, CLIMB = 0.5, 2.0, 0.3
CELL = 0.25


def standing(solid, x, feet, z):
    return any(b.covers(x, z) and abs(b.y1 - feet) < 0.01 for b in solid)


def blocked(solid, x, feet, z):
    for b in solid:
        if b.covers(x, z, PLAYER_RADIUS) and b.y0 < feet + PLAYER_HEIGHT and b.y1 > feet + 0.05:
            return b
    return None


def points():
    out = [("spawn", x, y - SPAWN_LIFT, z, -1) for x, y, z, _ in kit.spawns]
    out += [("infected spawn", x, y - SPAWN_LIFT, z, d) for x, y, z, d in kit.infected]
    out += [("workshop", x, y, z, -1) for x, y, z in kit.workshops]
    out += [("arena", x, y, z, -2) for x, y, z in kit.arena]
    return out


def check(materials, door_ids):
    problems = []
    solid = [b for b in kit.boxes if b.collider] + [d for _, d in kit.doors]
    for kind, x, feet, z, _ in points():
        if not standing(solid, x, feet, z):
            problems.append("%s (%s, %s) isn't standing on anything" % (kind, f(x), f(z)))
        b = blocked(solid, x, feet, z)
        if b is not None:
            problems.append("%s (%s, %s) is blocked by a box at (%s, %s)" % (kind, f(x), f(z), f(b.cx), f(b.cz)))
        if abs(x) > HALF - 1 or abs(z) > HALF - 1:
            problems.append("%s (%s, %s) is outside the map" % (kind, f(x), f(z)))
    for x, y, z, _ in kit.spawns:
        if abs(x) > INNER - 1 or abs(z) > INNER - 1:
            problems.append("squad spawn (%s, %s) is outside the Hub" % (f(x), f(z)))
    for x, y, z, _ in kit.infected:
        if abs(x) < INNER and abs(z) < INNER:
            problems.append("infected spawn (%s, %s) is in the Hub" % (f(x), f(z)))
    every = kit.boxes + [d for _, d in kit.doors] + [b for _, _, b in kit.door_visuals]
    for b in every:
        if b.material != "-" and b.material not in materials:
            problems.append("unknown material " + b.material)
        if b.x0 < -HALF - 1.6 or b.x1 > HALF + 1.6 or b.z0 < -HALF - 1.6 or b.z1 > HALF + 1.6 or b.y0 < -1.01 or b.y1 > 7.6:
            problems.append("a %s box at (%s, %s, %s) is outside the map" % (b.material, f(b.cx), f(b.cy), f(b.cz)))
    for d in door_ids:
        if not any(i == d for i, _ in kit.doors):
            problems.append("door %d has no boxes" % d)
        if not any(s[3] == d for s in kit.infected):
            problems.append("door %d opens no infected spawns" % d)
    for d, state, _ in kit.door_visuals:
        if d not in door_ids or state not in ("open", "closed", "leaf"):
            problems.append("door visual for unknown door %d or state %s" % (d, state))
    problems += connectivity(door_ids)
    return problems


# ---------------------------------------------------------------- walking

def _surfaces(solid):
    """For each grid cell, the heights a player can stand at there (the floor, or the top of a solid
    box below head height), and the cells kept clear of each"""
    n = int(2 * HALF / CELL)
    index = {}
    for b in solid:
        if b.y1 <= 0.001 and b.y0 < -0.5:
            continue      # the floor slab
        i0, i1 = max(0, int((b.x0 - PLAYER_RADIUS + HALF) / CELL)), min(n - 1, int((b.x1 + PLAYER_RADIUS + HALF) / CELL))
        j0, j1 = max(0, int((b.z0 - PLAYER_RADIUS + HALF) / CELL)), min(n - 1, int((b.z1 + PLAYER_RADIUS + HALF) / CELL))
        for i in range(i0, i1 + 1):
            for j in range(j0, j1 + 1):
                index.setdefault((i, j), []).append(b)
    nodes = {}
    for i in range(n):
        for j in range(n):
            x, z = -HALF + (i + 0.5) * CELL, -HALF + (j + 0.5) * CELL
            near = index.get((i, j), [])
            heights = {0.0}
            for b in near:
                if b.y1 <= 3.0 and b.covers(x, z):
                    heights.add(round(b.y1, 3))
            ok = []
            for h in heights:
                # The capsule's round foot rides over low things close by: only what's above the knee
                # counts at full radius
                if any(b.y0 < h + PLAYER_HEIGHT and b.y1 > h + CLIMB and b.covers(x, z, PLAYER_RADIUS - 0.1 if b.y1 > h + 0.9 else 0.1)
                       for b in near):
                    continue
                ok.append(h)
            if ok:
                nodes[(i, j)] = ok
    return nodes


def _reach(nodes, start):
    seen = {start}
    todo = deque([start])
    while todo:
        (i, j), h = todo.popleft()
        for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            k = (i + di, j + dj)
            for h2 in nodes.get(k, ()):
                if abs(h2 - h) <= CLIMB + 1e-6 and (k, h2) not in seen:
                    seen.add((k, h2))
                    todo.append((k, h2))
    return seen


def _node(nodes, x, feet, z):
    i, j = int((x + HALF) / CELL), int((z + HALF) / CELL)
    for h in nodes.get((i, j), ()):
        if abs(h - feet) < 0.05:
            return ((i, j), h)
    return None


def connectivity(door_ids):
    problems = []
    base = [b for b in kit.boxes if b.collider]
    sx, _, sz, _ = kit.spawns[0]
    targets = points()

    def walk(open_doors):
        solid = base + [b for d, b in kit.doors if d not in open_doors]
        nodes = _surfaces(solid)
        start = _node(nodes, sx, 0.0, sz)
        return nodes, (_reach(nodes, start) if start else set())

    nodes, reached = walk(set())
    for kind, x, feet, z, d in targets:
        at = _node(nodes, x, feet, z)
        inside = at is not None and at in reached
        open_now = kind in ("spawn", "workshop") or (kind == "infected spawn" and d == 0)
        if open_now and not inside:
            problems.append("%s (%s, %s) can't be walked to from the Hub at the start" % (kind, f(x), f(z)))
        if not open_now and inside:
            problems.append("%s (%s, %s) is reachable before its door opens" % (kind, f(x), f(z)))
    for opened in [{d} for d in door_ids] + [set(door_ids)]:
        nodes, reached = walk(opened)
        for kind, x, feet, z, d in targets:
            if kind == "arena":
                d = max(door_ids)
            if d not in opened and not (len(opened) == len(door_ids)):
                continue
            at = _node(nodes, x, feet, z)
            if at is None or at not in reached:
                problems.append("%s (%s, %s) can't be walked to with door(s) %s open" % (kind, f(x), f(z), sorted(opened)))
    return problems
