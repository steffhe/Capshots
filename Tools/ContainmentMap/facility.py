"""Greybox layout for the ten-area, 140 x 120 m Containment 09 facility."""
import kit
from kit import box, deco, glow, obox, ngon, ring, stairs, deck, railing, sign, stripes
from props import (crate, crate_stack, console, lab_table, lockers, drone_shell, robot_arm,
                   warning_panel, tank, LAMP, WARM)

X_HALF, Z_HALF = 70.0, 60.0
WALL_HEIGHT, WALL_THICKNESS, OPENING_HEIGHT = 6.0, 1.0, 4.5
door_effects = {}


def _gate(axis, at, center, width, door_id, y=0.0):
    effect = door_effects[door_id]
    if axis == "x":
        body = kit.Box("blast" if effect == "boss" else "door", at, y + OPENING_HEIGHT / 2,
                       center, 1.2, OPENING_HEIGHT, width, True, True)
        state_box = lambda state, material, x0, x1, z0, z1: kit.state_box(
            door_id, state, material, x0, x1, y + 3.75, y + 4.15, z0, z1)
        state_box("closed", "glow_red", at - 0.65, at - 0.58, center - 0.45, center + 0.45)
        state_box("open", "glow_mint", at - 0.65, at - 0.58, center - 0.45, center + 0.45)
    else:
        body = kit.Box("blast" if effect == "boss" else "door", center, y + OPENING_HEIGHT / 2,
                       at, width, OPENING_HEIGHT, 1.2, True, True)
        state_box = lambda state, material, x0, x1, z0, z1: kit.state_box(
            door_id, state, material, x0, x1, y + 3.75, y + 4.15, z0, z1)
        state_box("closed", "glow_red", center - 0.45, center + 0.45, at - 0.65, at - 0.58)
        state_box("open", "glow_mint", center - 0.45, center + 0.45, at - 0.65, at - 0.58)
    kit.doors.append((door_id, body))
    kit.state_obox(door_id, "leaf", "trim", body.cx, body.cy, body.cz, body.sx, 0.12, body.sz, body.yaw)


def _wall_x(x, z0, z1, openings=(), y0=0.0, y1=WALL_HEIGHT):
    """Partition wall at x with openings listed as (z, width, door id or None)."""
    at = z0
    for center, width, door_id in sorted(openings):
        a, b = center - width / 2, center + width / 2
        if a > at:
            box("wall", x - WALL_THICKNESS / 2, x + WALL_THICKNESS / 2, y0, y1, at, a, True, True)
        if y1 > y0 + OPENING_HEIGHT:
            box("wall", x - WALL_THICKNESS / 2, x + WALL_THICKNESS / 2,
                y0 + OPENING_HEIGHT, y1, a, b, True, True)
        if door_id is not None:
            _gate("x", x, center, width, door_id, y0)
        at = b
    if at < z1:
        box("wall", x - WALL_THICKNESS / 2, x + WALL_THICKNESS / 2, y0, y1, at, z1, True, True)


def _wall_z(z, x0, x1, openings=(), y0=0.0, y1=WALL_HEIGHT):
    """Partition wall at z with openings listed as (x, width, door id or None)."""
    at = x0
    for center, width, door_id in sorted(openings):
        a, b = center - width / 2, center + width / 2
        if a > at:
            box("wall", at, a, y0, y1, z - WALL_THICKNESS / 2, z + WALL_THICKNESS / 2, True, True)
        if y1 > y0 + OPENING_HEIGHT:
            box("wall", a, b, y0 + OPENING_HEIGHT, y1,
                z - WALL_THICKNESS / 2, z + WALL_THICKNESS / 2, True, True)
        if door_id is not None:
            _gate("z", z, center, width, door_id, y0)
        at = b
    if at < x1:
        box("wall", at, x1, y0, y1, z - WALL_THICKNESS / 2, z + WALL_THICKNESS / 2, True, True)


def _area(name, x0, x1, z0, z1, material, accent, sign_y=4.5):
    deco(material, x0 + 1, x1 - 1, 0.012, 0.025, z0 + 1, z1 - 1)
    for xx in (x0 + 1.2, x1 - 1.2):
        deco(accent, xx - 0.12, xx + 0.12, 0.026, 0.04, z0 + 1.2, z1 - 1.2)
    for zz in (z0 + 1.2, z1 - 1.2):
        deco(accent, x0 + 1.2, x1 - 1.2, 0.026, 0.04, zz - 0.12, zz + 0.12)
    sign((x0 + x1) / 2, sign_y, (z0 + z1) / 2, 0, 0.45, LAMP, name)


def _reset():
    for values in (kit.boxes, kit.doors, kit.door_visuals, kit.signs, kit.spawns, kit.infected,
                   kit.workshops, kit.cooling_terminals, kit.launch_pads, kit.traps, kit.arena):
        values.clear()
    kit.power_console = None
    kit.ammo_station = None
    kit.CLEAR.clear()


def layout(door_definitions):
    _reset()
    kit.HALF = X_HALF
    door_effects.clear()
    door_effects.update({door_id: effect for door_id, (_, effect, _) in door_definitions.items()})

    # Leave an opening in the Hub floor for the lower maintenance route.
    box("floor", -X_HALF - 1, 17, -1, 0, -Z_HALF - 1, Z_HALF + 1)
    box("floor", 27, X_HALF + 1, -1, 0, -Z_HALF - 1, Z_HALF + 1)
    box("floor", 17, 27, -1, 0, -Z_HALF - 1, -27)
    box("floor", 17, 27, -1, 0, -5, Z_HALF + 1)

    # Ten distinct areas arranged as two early branches, the hub, and three late-game loops.
    _area("LANDING BAY  /  SHUTTLE ARRIVAL", -30, 30, -60, -30, "floor_panel", "ochre")
    _area("ENGINEERING WORKSHOP", -70, -30, -60, -30, "floor_panel", "steel_cool")
    _area("CREW QUARTERS", 30, 70, -60, -30, "floor_panel", "mint")
    _area("CENTRAL HUB", -30, 30, -30, 0, "walkway", "glow_white")
    _area("RESEARCH LABORATORIES", -70, -30, -30, 0, "research", "glow_teal")
    _area("REACTOR CORE", 30, 70, -30, 0, "reactor", "glow_warm")
    _area("BIODOME", -70, -30, 0, 60, "mint", "glow_mint")
    _area("EXTERNAL CARGO YARD", 30, 70, 0, 60, "ochre", "glow_warm")
    _area("OBSERVATORY", -30, 30, 0, 30, "steel_cool", "glow_white")
    deco("blast", -18, 18, 8.012, 8.025, 24, 60)
    sign(0, 12.5, 42, 0, 0.45, LAMP, "CONTAINMENT VAULT  /  PATIENT ZERO")

    # The outer shell and zone boundaries make the locked routes authoritative in geometry too.
    _wall_x(-X_HALF - 0.5, -Z_HALF, Z_HALF)
    _wall_x(X_HALF + 0.5, -Z_HALF, Z_HALF)
    _wall_z(-Z_HALF - 0.5, -X_HALF, X_HALF)
    _wall_z(Z_HALF + 0.5, -X_HALF, X_HALF)
    _wall_x(-30, -Z_HALF, 30, [(-45, 5, 1), (-26, 5, 3), (-15, 5, 4), (15, 5, 8)])
    _wall_x(30, -Z_HALF, 30, [(-45, 5, 2), (-26, 5, 3), (-15, 5, 5), (15, 5, 13)])
    _wall_x(0, 30, Z_HALF)
    _wall_z(-30, -X_HALF, X_HALF, [(-62, 5, None), (-50, 5, None),
                                    (50, 5, None), (62, 5, None)])
    _wall_z(-22, -70, -30, [(-62, 5, 10)])
    _wall_z(-22, 30, 70, [(62, 5, 11)])
    _wall_z(0, -X_HALF, X_HALF, [(-50, 5, 6), (0, 14, 12), (50, 5, 7)])
    _wall_z(30, -30, 30)

    # Landing Bay: shuttle wreckage, cargo cover, four spawn routes and basic ammo console.
    obox("frame", 0, 1.1, -47, 8.0, 2.2, 3.2, 12, True, True)
    obox("steel", 0, 2.2, -47, 5.4, 0.2, 2.4, 12, False, True)
    glow("glow_warm", -2.4, 2.4, 2.3, 2.38, -48.1, -45.9)
    crate_stack(-20, -40, 25)
    crate_stack(20, -40, -25)
    console(0, -35, 180, 2.2, "glow_warm", "steel", low=False)
    sign(0, 3.8, -39.5, 180, 0.35, WARM, "BASIC AMMUNITION")
    kit.ammo_station = (0, 0, -38)
    kit.spawns.extend(((-8, kit.SPAWN_LIFT, -49, 0), (8, kit.SPAWN_LIFT, -49, 180),
                       (-8, kit.SPAWN_LIFT, -56, 0), (8, kit.SPAWN_LIFT, -56, 180)))
    kit.infected.extend(((-26, kit.SPAWN_LIFT, -47, 0), (26, kit.SPAWN_LIFT, -47, 0),
                         (-20, kit.SPAWN_LIFT, -56, 0), (20, kit.SPAWN_LIFT, -56, 0)))
    kit.infected.extend(((-25, kit.SPAWN_LIFT, -35, 0), (25, kit.SPAWN_LIFT, -35, 0),
                         (-22, kit.SPAWN_LIFT, -54, 0), (22, kit.SPAWN_LIFT, -54, 0),
                         (0, kit.SPAWN_LIFT, -56, 0)))

    # Workshop and crew services are alternative first purchases.
    lab_table(-52, -46, 90, 5.0, "steel_cool")
    robot_arm(-58, -43, 180, 5.8, 2.2, 1.6)
    drone_shell(-44, 1.0, -48, 20, 1.0, "glow_white")
    console(-42, -35, 270, 2.6, "glow_mint", "steel_cool", low=False)
    kit.workshops.append((-44.5, 0, -35))
    kit.infected.append((-64, kit.SPAWN_LIFT, -46, 1))
    lockers(49, -55, 180, 6, "locker", "CREW")
    lockers(64, -55, 180, 4, "hull", "MEDICAL")
    lab_table(50, -42, 90, 4.0, "centre", False)
    console(64, -35, 270, 2.6, "glow_teal", "steel_cool", low=False)
    kit.workshops.append((61.5, 0, -35))
    crate_stack(45, -49, 0)
    kit.infected.append((64, kit.SPAWN_LIFT, -46, 2))

    # Hub: two-storey atrium with an accessible upper circuit and a central facility hologram.
    ngon("frame", 0, -15, 0, 0.25, 4.0, 8, 0, True, True)
    ngon("centre", 0, -15, 0.25, 1.1, 3.4, 8, 0, True, True)
    ring("glow_mint", 0, -15, 1.12, 1.18, 3.5, 0.05, 8)
    console(0, -15, 0, 3.4, "glow_mint", "steel", low=False)
    deck("grate", -14, -5, -27, -4, 2.5, edge="trim")
    stairs("grate", -5, -1, -26, -16, 2.5, "-x", trim="trim")
    railing(-14, -4.1, -5, -4.1, 2.5, gaps=((-10, -7),), glow_mat="glow_white")
    deck("grate", 5, 14, -27, -4, 2.5, edge="trim")
    stairs("grate", 1, 5, -26, -16, 2.5, "+x", trim="trim")
    railing(5, -4.1, 14, -4.1, 2.5, gaps=((7, 10),), glow_mat="glow_white")
    box("grate", -5, 5, 2.3, 2.5, -8, -5, True, True)
    for x, velocity, landing in (
            (-8, (13, 8, 0), (8, 2.5, -10)),
            (8, (-13, 8, 0), (-8, 2.5, -10))):
        obox("glow_warm", x, 2.58, -10, 2.8, 0.16, 2.8, 0, False, False)
        kit.launch_pads.append(((x, 2.5, -10), velocity, landing))
    sign(-8.5, 3.75, -4.1, 180, 0.32, WARM, "ONE-WAY DROP")
    sign(8.5, 3.75, -4.1, 180, 0.32, WARM, "ONE-WAY DROP")

    # Crawl-only maintenance tunnel; the two ramps stay within the Hub so they cannot bypass its gates.
    box("steel_cool", 17, 17.4, -2.5, -0.55, -22, -10, True, True)
    box("steel_cool", 26.6, 27, -2.5, -0.55, -22, -10, True, True)
    box("frame", 17, 27, -2.7, -2.5, -22, -10, True, True)
    box("frame", 17, 27, -0.75, -0.55, -22, -10, True, True)
    stairs("grate", 20, 24, -27, -22, 0, "-z", bottom=-2.5, trim="trim")
    stairs("grate", 20, 24, -10, -5, 0, "+z", bottom=-2.5, trim="trim")
    railing(17, -27, 17, -22, 0, glow_mat="glow_warm")
    railing(27, -27, 27, -22, 0, glow_mat="glow_warm")
    railing(17, -10, 17, -5, 0, glow_mat="glow_warm")
    railing(27, -10, 27, -5, 0, glow_mat="glow_warm")
    sign(22, -0.1, -16, 0, 0.28, WARM, "MAINTENANCE TUNNEL  /  CROUCH")
    warning_panel(-14.8, -15, 90, 2.9, "SECTOR STATUS")
    warning_panel(14.8, -15, 270, 2.9, "TRANSIT DISABLED")
    kit.spawns.extend(((-8, kit.SPAWN_LIFT, -15, 90), (8, kit.SPAWN_LIFT, -15, 270)))
    kit.infected.extend(((-15, kit.SPAWN_LIFT, -35, 3), (15, kit.SPAWN_LIFT, -35, 3),
                         (-15, kit.SPAWN_LIFT, -52, 3)))

    # Laboratories: broken specimen chambers, experimental bench and a second modification station.
    for x, z, broken in ((-57, -15, False), (-49, -17, True), (-39, -15, False)):
        from props import tank
        tank(x, z, broken, "glow_teal", "SUBJECT 0%d" % (1 + int(abs(x + 49) / 8)))
    lab_table(-51, -5, 90, 5.0, "centre")
    robot_arm(-40, -7, 270, 5.8, 2.0, 1.7)
    console(-35, -25, 90, 2.4, "glow_teal", "steel_cool", low=False)
    kit.workshops.append((-32.5, 0, -25))
    kit.infected.extend(((-62, kit.SPAWN_LIFT, -8, 4), (-42, kit.SPAWN_LIFT, -5, 4)))
    kit.infected.append((-62, kit.SPAWN_LIFT, -26, 10))

    # Reactor objective and elevated catwalk, with infected entries at ground and deck height.
    cx, cz = 50, -15
    ngon("frame", cx, cz, 0, 0.25, 4.0, 8, 0, True, True)
    ngon("pulse_warm", cx, cz, 0.25, 4.5, 3.1, 8, 0, True, True)
    ring("frame", cx, cz, 1.0, 1.2, 3.5, 0.3, 8)
    ring("glow_warm", cx, cz, 4.5, 4.58, 3.3, 0.12, 8)
    deck("grate", 58, 69, -28, -2, 2.5, edge="hazard")
    stairs("grate", 54, 58, -20, -12, 2.5, "+x", trim="hazard")
    railing(58, -2, 58, -28, 2.5, gaps=((-19, -13),), glow_mat="glow_warm")
    stations = ((39, -9, 0), (61, -8, 90), (42, -18, 270))
    for i, (x, z, yaw) in enumerate(stations):
        console(x, z, yaw, 2.2, "glow_red", "steel", low=False)
        interaction = ((x, 0, z - 1.4) if yaw == 0 else
                       (x + (3.0 if yaw == 90 else -3.0), 0, z))
        kit.cooling_terminals.append(interaction)
        kit.state_box(-2 - i, "closed", "glow_red", x - 0.55, x + 0.55, 1.7, 1.78, z - 0.34, z - 0.3)
        kit.state_box(-2 - i, "open", "glow_mint", x - 0.55, x + 0.55, 1.7, 1.78, z - 0.34, z - 0.3)
        sign(x, 2.2, z - 0.7, 0, 0.2, WARM, "COOLING TERMINAL %d" % (i + 1))
    console(cx, -8, 0, 3.0, "glow_red", "steel", low=False)
    kit.power_console = (cx, 0, -4.0)
    kit.state_box(-1, "closed", "glow_red", cx - 0.8, cx + 0.8, 2.5, 2.58, -2.0, -1.94)
    kit.state_box(-1, "open", "glow_mint", cx - 0.8, cx + 0.8, 2.5, 2.58, -2.0, -1.94)
    warning_panel(66, -4, 270, 2.7, "COOLANT PRESSURE LOW", "glow_warm", colour=WARM)
    kit.infected.extend(((38, kit.SPAWN_LIFT, -25, 5), (68, kit.SPAWN_LIFT, -18, 5),
                         (67, kit.DECK + kit.SPAWN_LIFT, -7, 5)))
    kit.infected.append((62, kit.SPAWN_LIFT, -26, 11))

    # Biodome and cargo survival loops.
    ngon("frame", -50, 18, 0, 0.6, 2.3, 8, 0, True, True)
    ngon("mint", -50, 18, 0.6, 5.4, 1.3, 8, 22.5, True, True)
    ring("glow_mint", -50, 18, 5.4, 5.55, 1.45, 0.25, 8)
    ring("glow_teal", -50, 18, 0.02, 0.05, 12.0, 0.12, 16)
    ring("walkway", -50, 18, 0.03, 0.05, 18.0, 0.18, 16)
    deck("grate", -66, -62, 5, 28, 2.5, edge="glow_mint")
    stairs("grate", -66, -62, -5, 5, 2.5, "+z", trim="glow_mint")
    railing(-66, 5, -62, 5, 2.5, gaps=((-65, -63),), glow_mat="glow_mint")
    kit.workshops.append((-57, 0, 3))
    for p in ((-63, 8), (-37, 8), (-63, 28), (-37, 28)):
        crate(*p, 1.5, 1.2, 1.5, 20, "cover")
    kit.infected.extend(((-62, kit.SPAWN_LIFT, 14, 6), (-34, kit.SPAWN_LIFT, 6, 6),
                         (-65, kit.SPAWN_LIFT, 49, 6)))

    for x, z, yaw in ((39, 11, 0), (55, 11, 0), (39, 22, 0), (55, 22, 0)):
        box("ochre", x - 3.5, x + 3.5, 0, 3.2, z - 1.3, z + 1.3, True, True)
        deco("trim", x - 3.6, x + 3.6, 3.2, 3.4, z - 1.4, z + 1.4)
        stripes("x", x - 3.2, x + 3.2, z - 1.4, z - 1.2, 0, 0.02)
    crate_stack(63, 5, 90)
    crate_stack(63, 27, -90)
    for (x, z), phase in zip(((43, 42), (54, 42), (54, 52)), (0, 106, 213)):
        deco("hazard", x - 2, x + 2, 0.008, 0.035, z - 2, z + 2)
        deco("glow_warm", x - 1.4, x + 1.4, 0.036, 0.055, z - 1.4, z + 1.4)
        sign(x, 2.4, z, 0, 0.24, WARM, "POWERED ARC GRID")
        kit.traps.append(((x, 0.9, z), (4, 1.8, 4), phase))
    console(36, 3, 90, 2.2, "glow_warm", "steel", low=False)
    kit.infected.extend(((36, kit.SPAWN_LIFT, 54, 7), (65, kit.SPAWN_LIFT, 48, 7),
                         (65, kit.SPAWN_LIFT, 4, 7)))

    # Observatory: the expensive overcharger and a direct powered shortcut to the Hub.
    console(18, 5, 180, 3.2, "glow_white", "steel_cool", low=False)
    sign(18, 3.5, 8, 180, 0.3, LAMP, "WEAPON OVERCHARGER")
    for i, x in enumerate((-8, -4, 0, 4, 8)):
        obox("frame", x, 1.1, 20, 1.0, 2.2, 0.5, 0, True, True)
        glow("glow_white", x - 0.35, x + 0.35, 2.2, 2.27, 19.7, 20.3)
    kit.workshops.append((18, 0, 2.5))
    kit.infected.extend(((-35, kit.SPAWN_LIFT, 7, 8), (35, kit.SPAWN_LIFT, 24, 13)))
    kit.infected.append((-20, kit.SPAWN_LIFT, 5, 12))

    # The upper Vault is the third level; a broad stair leaves Observatory and infected can follow.
    stairs("grate", -5, 5, 0, 30, 8.0, "+z", trim="hazard")
    box("floor_panel", -18, -5, 7.9, 8.0, 24, 60, True, False)
    box("floor_panel", 5, 18, 7.9, 8.0, 24, 60, True, False)
    box("floor_panel", -5, 5, 7.9, 8.0, 31, 60, True, False)
    _wall_x(-18, 24, 60, (), 8, 14)
    _wall_x(18, 24, 60, (), 8, 14)
    _wall_z(60, -18, 18, (), 8, 14)
    _wall_z(24, -18, 18, [(-0.0, 10, None)], 8, 14)
    _gate("z", 30, 0, 6, 9, 8)
    ngon("blast", 9, 43, 8, 8.3, 7.0, 12, 0, False, False)
    ring("glow_red", 9, 43, 8.3, 8.45, 7.2, 0.24, 12)
    drone_shell(9, 11.0, 43, 15, 3.5, "glow_red", broken=True)
    robot_arm(0, 47, 180, 13.8, 4.0, 3.5, "blast")
    warning_panel(15.5, 44, 270, 10.5, "CONTAINMENT BREACH")
    kit.arena.append((9, 8.0, 43))
    kit.infected.extend(((-13, 9.2, 34, 9), (13, 9.2, 54, 9)))

    # Section labels and objective lights follow networked state.
    kit.state_box(-1, "open", "glow_mint", 49.2, 50.8, 4.7, 4.8, -4.1, -4.0)
    kit.state_box(-1, "closed", "glow_red", 49.2, 50.8, 4.7, 4.8, -4.1, -4.0)

    # Squad starts in the Landing Bay, not the Hub.
    kit.spawns[:] = [(x, y, z, yaw) for x, y, z, yaw in kit.spawns
                     if -29 < x < 29 and -59 < z < -31]
