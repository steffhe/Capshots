"""Checks generated bounds, materials, spawn points, interactions and progressive door traversal
on a 0.25 m grid, with the player's size and step."""
from collections import deque
import kit
import math
from kit import HALF, SPAWN_LIFT, f

X_HALF, Z_HALF = 40.0, 40.0
MAX_HEIGHT = 7.6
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
    workshop_doors = (1, 2, 4, 6, 7)
    out += [("workshop", x, y, z, workshop_doors[i]) for i, (x, y, z) in enumerate(kit.workshops)]
    out += [("hub balcony", 0, 5, -29, 3), ("hub balcony", 0, 5, -7, 3)]
    for position, _, landing in kit.launch_pads:
        out.append(("launch pad", position[0], position[1], position[2], 3))
        out.append(("launch landing", landing[0], landing[1], landing[2], 3))
    out += [("arc trap", center[0], 0, center[2], door) for center, _, _, _, door in kit.traps]
    out += [("station %d" % kind, x, y, z, door) for kind, door, (x, y, z), _ in kit.stations]
    out += [("cooling terminal", x, y, z, 5) for x, y, z in kit.cooling_terminals]
    if kit.power_console is not None:
        x, y, z = kit.power_console
        out.append(("power console", x, y, z, 5))
    if kit.ammo_station is not None:
        x, y, z = kit.ammo_station
        out.append(("ammo station", x, y, z, 0))
    out += [("arena", x, y, z, 9) for x, y, z in kit.arena]
    out += [("quest " + kind, x, y, z, door) for kind, x, y, z, door in kit.quest]
    out += [("facility " + kind + " " + str(index), x, y, z, door) for kind, index, door, x, y, z in kit.facility_anchors]
    return out


def check(materials, door_ids):
    problems = []
    solid = [b for b in kit.boxes if b.collider] + [d for _, d in kit.doors]
    seen = set()
    for kind, index, door, x, y, z in kit.facility_anchors:
        key = (kind, index)
        if key in seen or (door != 0 and door not in door_ids):
            problems.append("invalid or duplicate facility anchor %s %d" % key)
        seen.add(key)
    # Optional props should not overlap pickup, repair or upgrade prompts, or sit on an infected spawn.
    fixed = [(kind, x, y, z) for kind, x, y, z, _ in points()
             if kind in ("spawn", "infected spawn", "workshop", "cooling terminal", "power console", "ammo station") or kind.startswith("station ")]
    optional = [(kind + " " + str(index), x, y, z) for kind, index, _, x, y, z in kit.facility_anchors]
    for i, (name, x, y, z) in enumerate(optional):
        for other, ox, oy, oz in fixed + optional[i + 1:]:
            if abs(y - oy) < 2.5 and math.hypot(x - ox, z - oz) < 3.5:
                problems.append("facility %s is crowded by %s" % (name, other))
    for kind, x, feet, z, _ in points():
        if not standing(solid, x, feet, z):
            problems.append("%s (%s, %s) isn't standing on anything" % (kind, f(x), f(z)))
        b = blocked(solid, x, feet, z)
        if b is not None:
            problems.append("%s (%s, %s) is blocked by a box at (%s, %s)" % (kind, f(x), f(z), f(b.cx), f(b.cz)))
        if abs(x) > X_HALF - 1 or abs(z) > Z_HALF - 1:
            problems.append("%s (%s, %s) is outside the map" % (kind, f(x), f(z)))
    for x, y, z, _ in kit.spawns:
        if not (-29 < x < 29 and -59 < z < -31):
            problems.append("squad spawn (%s, %s) is outside the Landing Bay" % (f(x), f(z)))
    for x, y, z, _ in kit.infected:
        if abs(x) < 29 and -29 < z < -1:
            problems.append("infected spawn (%s, %s) is in the Hub" % (f(x), f(z)))
    every = kit.boxes + [d for _, d in kit.doors] + [b for _, _, b in kit.door_visuals] + [b for _, b in kit.parts]
    for b in every:
        if b.material != "-" and b.material not in materials:
            problems.append("unknown material " + b.material)
        if (b.x0 < -X_HALF - 1.6 or b.x1 > X_HALF + 1.6 or b.z0 < -Z_HALF - 1.6
                or b.z1 > Z_HALF + 1.6 or b.y0 < -5.01 or b.y1 > MAX_HEIGHT):
            problems.append("a %s box at (%s, %s, %s) is outside the map" % (b.material, f(b.cx), f(b.cy), f(b.cz)))
    for d in door_ids:
        if not any(i == d for i, _ in kit.doors):
            problems.append("door %d has no boxes" % d)
        if not any(s[3] == d for s in kit.infected):
            problems.append("door %d opens no infected spawns" % d)
    # -1 power, -2..-4 cooling terminals, -10..-12 infection stages 1..3
    visual_ids = set(door_ids) | {-1, -2, -3, -4, -10, -11, -12}
    for d, state, _ in kit.door_visuals:
        if d not in visual_ids or state not in ("open", "closed", "leaf"):
            problems.append("door visual for unknown door %d or state %s" % (d, state))
    group_ids = {k[0] for k in kit.kinetics}
    for k in kit.kinetics:
        if k[1] not in ("spin", "swing", "bob") or k[2] not in ("always", "powered", "faulty"):
            problems.append("kinetic group %d has an unknown motion %s %s" % (k[0], k[1], k[2]))
        if not any(g == k[0] for g, _ in kit.parts):
            problems.append("kinetic group %d has no parts" % k[0])
    for g, b in kit.parts:
        if g not in group_ids:
            problems.append("a %s part belongs to no kinetic group" % b.material)
    for name, (x0, x1, y0, y1, z0, z1), _, _, density, sound, _ in kit.zones:
        if not (x0 < x1 and y0 < y1 and z0 < z1) or not 0 <= density <= 0.05 or not sound:
            problems.append("atmosphere zone %s is malformed" % name)
    if len(kit.cooling_terminals) != 3 or kit.power_console is None:
        problems.append("Reactor requires three cooling terminals and a power console")
    # Drone mods are sold at Workshops and the quest has no calibration step: only the Observatory's
    # Overcharger is a station, and no "calibrate" points (kept loadable for old maps only)
    if [kind for kind, _, _, _ in kit.stations] != [6]:
        problems.append("only the Overcharger (6) may be a station, not %s" % [k for k, _, _, _ in kit.stations])
    if any(q[0] == "calibrate" for q in kit.quest):
        problems.append("the quest no longer has calibration points")
    problems += kit.sign_problems
    problems += connectivity(door_ids)
    return problems


# ---------------------------------------------------------------- walking

def _surfaces(solid):
    """For each grid cell, the heights a player can stand at there (the floor, or the top of a solid
    box below head height), and the cells kept clear of each"""
    n = int(2 * HALF / CELL)
    index = {}
    floor_cells = set()
    for b in solid:
        if abs(b.y1) <= 0.001 and b.y0 < -0.5:
            i0, i1 = max(0, int((b.x0 - PLAYER_RADIUS + HALF) / CELL)), min(n - 1, int((b.x1 + PLAYER_RADIUS + HALF) / CELL))
            j0, j1 = max(0, int((b.z0 - PLAYER_RADIUS + HALF) / CELL)), min(n - 1, int((b.z1 + PLAYER_RADIUS + HALF) / CELL))
            for i in range(i0, i1 + 1):
                for j in range(j0, j1 + 1):
                    # A dilated bounding rectangle is only the broad phase, not floor support.
                    # Otherwise the grid invents a strip of ground across pit and hatch edges.
                    x, z = -HALF + (i + 0.5) * CELL, -HALF + (j + 0.5) * CELL
                    if b.covers(x, z):
                        floor_cells.add((i, j))
            continue      # floor slabs define the y=0 surface, but not a blocker above it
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
            heights = {0.0} if (i, j) in floor_cells else set()
            for b in near:
                if b.y1 <= MAX_HEIGHT and b.covers(x, z):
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
        open_now = kind in ("spawn", "ammo station") or (kind == "infected spawn" and d == 0)
        if open_now and not inside:
            problems.append("%s (%s, %s) can't be walked to from the Landing Bay at the start" % (kind, f(x), f(z)))
    hub = (0, 0, -12)
    if _node(nodes, *hub) in reached:
        problems.append("the Hub can be reached without opening a branch")
    for branch in (1, 2):
        nodes, reached = walk({branch})
        if _node(nodes, *hub) in reached:
            problems.append("the Hub can be reached through branch %d without opening its gate" % branch)
        nodes, reached = walk({branch, 3})
        if _node(nodes, *hub) not in reached:
            problems.append("branch %d cannot reach the Hub after its gate opens" % branch)
    # The tunnels below the ground floor open only with their own power doors
    everything = set(door_ids)
    for door, tunnel in ((10, (-43, -4.0, -30)), (11, (43, -4.0, -30))):
        nodes, reached = walk(everything - {door})
        if _node(nodes, *tunnel) in reached:
            problems.append("tunnel %d can be reached without opening its door" % door)
    opened = set()
    progression = (1, 3, 4, 5, 2, 6, 7, 12, 8, 10, 11, 13, 9)
    for door in progression:
        if door not in door_ids:
            continue
        opened.add(door)
        nodes, reached = walk(opened)
        for kind, x, feet, z, d in targets:
            if d > 0 and d not in opened:
                continue
            at = _node(nodes, x, feet, z)
            if at is None or at not in reached:
                problems.append("%s (%s, %s) can't be walked to after door %d opens" % (kind, f(x), f(z), door))
    return problems
