"""Checks generated bounds, materials, spawn points, interactions and door traversal on a 0.25 m grid,
with the player's size and step: one progression order step by step, then every order the doors can be
bought in (door_orders), the Hub launch pads' flights with the current air drag (launch_flights), and,
on request (generate.py --movement), where jumps and air dashes can take a player (movement)."""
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


def check(materials, door_ids, effects=None):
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
    problems += launch_flights()
    if effects is not None:
        problems += door_orders(door_ids, effects)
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


# ---------------------------------------------------------------- every door order

def _components(nodes):
    """Labels each standing node (cell, height) with its walking component"""
    comp = {}
    for cell, heights in nodes.items():
        for h in heights:
            if (cell, h) not in comp:
                label = len(comp)
                for n in _reach(nodes, (cell, h)):
                    comp[n] = label
    return comp


def door_orders(door_ids, effects):
    """Every order the doors can be opened in, on the graph of walking areas (with every door shut)
    and the doors between them: route doors when they can be walked to, powered doors once the
    Reactor's terminals and console can be, the Vault once the operation's locations can be. In
    each reachable state everything a door has opened (its infected spawns above all, so the infected
    can find the squad) must be walkable from the Landing Bay. Prints, without failing, the doors whose
    sections can be walked to another way first (Crew Quarters through the Hub, for example)."""
    problems = []
    base = [b for b in kit.boxes if b.collider]
    shut = _surfaces(base + [b for _, b in kit.doors])
    opened = _surfaces(base)
    comp = _components(shut)
    links = {}
    for d in door_ids:
        touched = set()
        for _, b in [door for door in kit.doors if door[0] == d]:
            r = PLAYER_RADIUS + CELL
            i0, i1 = int((b.x0 - r + HALF) / CELL), int((b.x1 + r + HALF) / CELL)
            j0, j1 = int((b.z0 - r + HALF) / CELL), int((b.z1 + r + HALF) / CELL)
            for i in range(i0, i1 + 1):
                for j in range(j0, j1 + 1):
                    for h in opened.get((i, j), ()):
                        if h in shut.get((i, j), ()):
                            continue
                        for k in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                            for h2 in shut.get(k, ()):
                                if abs(h2 - h) <= CLIMB + 1e-6:
                                    touched.add(comp[(k, h2)])
        links[d] = touched
        if len(touched) < 2:
            problems.append("door %d doesn't join two areas" % d)

    def area(x, feet, z):
        at = _node(shut, x, feet, z)
        return comp.get(at) if at else None

    sx, _, sz, _ = kit.spawns[0]
    start = area(sx, 0.0, sz)
    targets = [(kind, x, feet, z, d, area(x, feet, z)) for kind, x, feet, z, d in points()]
    for kind, x, _, z, _, a in targets:
        if a is None:
            problems.append("%s (%s, %s) is in no walking area" % (kind, f(x), f(z)))
    power = {a for kind, _, _, _, _, a in targets if kind in ("cooling terminal", "power console")}
    operation = {a for kind, _, _, _, _, a in targets if kind in ("quest log", "quest device", "quest conduit", "quest decode")}

    def closure(state):
        reached = {start}
        grew = True
        while grew:
            grew = False
            for d in state:
                if links[d] & reached and not links[d] <= reached:
                    reached |= links[d]
                    grew = True
        return reached

    first = frozenset()
    seen = {first}
    todo = deque([first])
    failed, early, every = set(), set(), set()
    while todo:
        state = todo.popleft()
        reached = closure(state)
        for kind, x, _, z, d, a in targets:
            if a is None:
                continue
            if (d == 0 or d in state) and a not in reached and (kind, x, z) not in failed:
                failed.add((kind, x, z))
                problems.append("%s (%s, %s) can't be walked to with doors %s open" % (
                    kind, f(x), f(z), ", ".join(str(i) for i in sorted(state)) or "none"))
            elif d > 0 and d not in state and a in reached:
                early.add(d)
        for d in door_ids:
            effect = effects.get(d, "route")
            if d in state or not links[d] & reached or effect == "boss":
                continue
            if effect in ("powered", "power") and not power <= reached:
                continue
            if effect == "vault" and not operation <= reached:
                continue
            nxt = state | {d}
            every |= nxt
            if nxt not in seen:
                seen.add(nxt)
                todo.append(nxt)
    for d in door_ids:
        if d not in every and effects.get(d) != "boss":
            problems.append("door %d can never be opened" % d)
    print("Door orders: %d door states checked; sections also reached another way (their infected spawns wait for "
          "their own door): %s" % (len(seen), ", ".join(str(d) for d in sorted(early)) or "none"))
    return problems


# ---------------------------------------------------------------- launch pads and jumps

# Player.Move's air movement (Core/MovementRules), in m/s and m/s^2: gravity (ProjectSettings), the jump,
# sprinting speed (the air soft cap) and the air drag above it, the 40 Hz tick. Keep them in step with
# the Player prefab; ContainmentMapTests flies the launch pads with the real rules.
GRAVITY, JUMP_SPEED, SPRINT_SPEED, AIR_DRAG, TICK = -20.0, 10.4, 15.0, 8.0, 1.0 / 40
DASH_SPEEDS = (2.0, 6.0, 10.0, 15.0, 19.0, 23.0)  # up to a slide jump's carry with Overdrive and an air dash
PAD_TRIGGER = 1.5                            # a body is launched within 1.5 m of a pad's centre (OutbreakLaunchPad)


def _index(solid):
    idx = {}
    for b in solid:
        for i in range(int(math.floor(b.x0 - 1)), int(math.floor(b.x1 + 1)) + 1):
            for j in range(int(math.floor(b.z0 - 1)), int(math.floor(b.z1 + 1)) + 1):
                idx.setdefault((i, j), []).append(b)
    return idx


def _hits(idx, x, feet, z, radius=PLAYER_RADIUS - 0.1):
    return any(b.y0 < feet + PLAYER_HEIGHT - 0.1 and b.y1 > feet + 0.05 and b.covers(x, z, radius)
               for b in idx.get((int(math.floor(x)), int(math.floor(z))), ()))


def _fly(idx, x, feet, z, vx, vy, vz, drag_above=None):
    """Where a body launched at (x, feet, z) comes to rest: tick by tick, with gravity and, above
    drag_above, the air drag; a wall stops its horizontal speed, a ceiling its rise. Returns the
    landing (x, height, z), or None if it falls below the map."""
    for _ in range(400):
        if drag_above is not None:
            speed = math.hypot(vx, vz)
            if speed > drag_above:
                k = max(drag_above, speed - AIR_DRAG * TICK) / speed
                vx, vz = vx * k, vz * k
        vy += GRAVITY * TICK
        nx, ny, nz = x + vx * TICK, feet + vy * TICK, z + vz * TICK
        if vy < 0:
            for b in idx.get((int(math.floor(nx)), int(math.floor(nz))), ()):
                if feet >= b.y1 - 1e-6 >= ny - 1e-6 and b.covers(nx, nz, 0.1):
                    return nx, b.y1, nz
        if _hits(idx, nx, ny, nz):
            if vy > 0 and not _hits(idx, nx, feet, nz):
                ny, vy = feet, 0.0
            elif not _hits(idx, x, ny, z):
                nx, nz, vx, vz = x, z, 0.0, 0.0
            else:
                return None
        if ny < -6:
            return None
        x, feet, z = nx, ny, nz
    return None


def _pad_flight(speed, up, drop, cap):
    """MovementRules.PadFlight: how far a launch goes before it comes back down to drop"""
    vertical, height, distance, peak = up, 0.0, 0.0, 0.0
    for _ in range(2000):
        if speed > cap:
            speed = max(cap, speed - AIR_DRAG * TICK)
        vertical += GRAVITY * TICK
        height += vertical * TICK
        distance += speed * TICK
        peak = max(peak, height)
        if vertical < 0 and peak < drop:
            return -1.0
        if vertical < 0 and height <= drop:
            return distance - speed * (height - drop) / vertical
    return -1.0


def _pad_launch(x, y, z, landing, up, cap):
    """MovementRules.PadLaunch: the launch aimed at the landing from where the body stands"""
    dx, dz = landing[0] - x, landing[2] - z
    distance = math.hypot(dx, dz)
    low, high = 0.0, 200.0
    for _ in range(32):
        mid = (low + high) / 2
        if _pad_flight(mid, up, landing[1] - y, cap) < distance:
            low = mid
        else:
            high = mid
    return dx / distance * high, up, dz / distance * high


def launch_flights():
    """Each powered launch pad, taken from anywhere on its trigger (and, along the launch, from as far
    as the body can stand and still touch it), with any gun's sprinting speed (Overdrive included) as
    the drag's floor, must clear the railings and ceilings and set the player down within 1.5 m of
    its landing point"""
    problems = []
    idx = _index([b for b in kit.boxes if b.collider])
    reach = PAD_TRIGGER + 0.5
    for position, velocity, landing in kit.launch_pads:
        px, py, pz = position
        length = math.hypot(landing[0] - px, landing[2] - pz) or 1.0
        ax, az = (landing[0] - px) / length, (landing[2] - pz) / length
        failed = False
        for along in (-reach, 0.0, reach):
            for side in (-PAD_TRIGGER, 0.0, PAD_TRIGGER):
                for cap in (0.7 * SPRINT_SPEED, SPRINT_SPEED, 1.25 * SPRINT_SPEED):
                    x, z = px + ax * along - az * side, pz + az * along + ax * side
                    if failed or _hits(idx, x, py, z):
                        continue
                    vx, vy, vz = _pad_launch(x, py, z, landing, velocity[1], cap)
                    end = _fly(idx, x, py, z, vx, vy, vz, cap)
                    if (end is None or abs(end[1] - landing[1]) > 0.01
                            or math.hypot(end[0] - landing[0], end[2] - landing[2]) > 1.5):
                        failed = True
                        problems.append("launch pad (%s, %s) taken at (%s, %s) with a %s m/s air cap lands at %s, not at (%s, %s, %s)" % (
                            f(px), f(pz), f(x), f(z), f(cap), "nothing" if end is None else "(%s, %s, %s)" % tuple(f(v) for v in end),
                            *(f(v) for v in landing)))
    return problems


def _jumps(nodes, idx, sources, stride=3):
    """From standing nodes near an edge, jumps in 16 directions at DASH_SPEEDS (constant: an early
    air dash), yielding (source, landing node)"""
    for (i, j), h in sources:
        if i % stride or j % stride:
            continue
        if all(any(abs(h2 - h) <= CLIMB + 0.01 for h2 in nodes.get((i + di, j + dj), ()))
               for di in (-4, 0, 4) for dj in (-4, 0, 4)):
            continue
        x, z = -HALF + (i + 0.5) * CELL, -HALF + (j + 0.5) * CELL
        for k in range(16):
            a = k * math.pi / 8
            for speed in DASH_SPEEDS:
                end = _fly(idx, x, h, z, speed * math.cos(a), JUMP_SPEED, speed * math.sin(a))
                if end is not None:
                    at = _node(nodes, end[0], end[1], end[2])
                    if at is not None:
                        yield ((i, j), h), at


def _inside(x, z):
    return any(x0 <= x <= x1 and z0 <= z <= z1 for _, (x0, x1, _, _, z0, z1), _, _, _, _, _ in kit.zones)


def movement(door_ids):
    """Where jumps and air dashes take a player, with no doors open, every route door but the Vault,
    and all of them: never outside the facility or onto a roof (above 5.9 m), never to something a
    shut door holds, and never somewhere no walk, jump or drop leads back from (small ledges
    excepted). Slow, so generate.py runs it with --movement only."""
    problems = []
    base = [b for b in kit.boxes if b.collider]
    sx, _, sz, _ = kit.spawns[0]
    vault = {d for d in door_ids if d == 9}
    for open_doors in (set(), set(door_ids) - vault, set(door_ids)):
        label = ", ".join(str(d) for d in sorted(open_doors)) or "none"
        solid = base + [b for d, b in kit.doors if d not in open_doors]
        nodes, idx = _surfaces(solid), _index(solid)
        start = _node(nodes, sx, 0.0, sz)
        walked = _reach(nodes, start)
        reached, frontier, edges = set(walked), set(walked), []
        while frontier:
            new = set()
            for source, at in _jumps(nodes, idx, frontier):
                edges.append((source, at))
                if at in reached:
                    continue
                (i, j), h = at
                x, z = -HALF + (i + 0.5) * CELL, -HALF + (j + 0.5) * CELL
                if h > 5.9 or not _inside(x, z):
                    problems.append("doors %s: a jump from (%s, %s, %s) reaches (%s, %s, %s), outside the facility or on a roof" % (
                        label, f(-HALF + (source[0][0] + 0.5) * CELL), f(source[1]), f(-HALF + (source[0][1] + 0.5) * CELL), f(x), f(h), f(z)))
                    return problems
                for n in _reach(nodes, at):
                    if n not in reached:
                        reached.add(n)
                        new.add(n)
            frontier = new
        for kind, x, feet, z, d in points():
            if d > 0 and d not in open_doors:
                at = _node(nodes, x, feet, z)
                if at in reached and at not in walked:
                    problems.append("doors %s: %s (%s, %s) behind door %d can be jumped to" % (label, kind, f(x), f(z), d))
        # Dead ends: walking areas with no way back to the Landing Bay's
        comp, count = {}, 0
        for n in reached:
            if n not in comp:
                for m in _reach(nodes, n):
                    comp[m] = count
                count += 1
        leads = {}
        for source, at in edges:
            if source in comp and at in comp and comp[source] != comp[at]:
                leads.setdefault(comp[source], set()).add(comp[at])
        back = {comp[start]}
        grew = True
        while grew:
            grew = False
            for k, outs in leads.items():
                if k not in back and outs & back:
                    back.add(k)
                    grew = True
        sizes = {}
        for n, k in comp.items():
            sizes.setdefault(k, []).append(n)
        for k, members in sizes.items():
            if k not in back and len(members) >= 40:
                (i, j), h = members[0]
                problems.append("doors %s: (%s, %s, %s) is a dead end: no walk, jump or drop leads back" % (
                    label, f(-HALF + (i + 0.5) * CELL), f(h), f(-HALF + (j + 0.5) * CELL)))
        print("Movement: doors %s: %d standing places walked to, %d more by jumping" % (label, len(walked), len(reached) - len(walked)))
    return problems
