"""The nine sections of Containment 09, each with its landmark, cover, entrances for the infected and
its own detail. Coordinates are world metres (see kit.py); the section bounds are in
architecture.ROOMS. Infected spawns go in through props.bay (or stand on a deck or in a cell), with
the door that opens their section; the Hub has none."""
import math
from kit import (Local, box, deco, glow, obox, ngon, ring, vertex, stairs, deck, railing, pipe, vpipe, ibeam,
                 column, stripes, chevron, state_box, state_obox, state_ngon, sign, clear_rect,
                 spawns, infected, workshops, cooling_terminals, arena, SPAWN_LIFT, DECK, LOW, HALF)
import kit
from props import (crate, crate_stack, console, server_row, lockers, lab_table, energy_cell, tank, drone_shell,
                   charging_rack, robot_arm, floor_arm, warning_panel, vent, debris, scorch, bay,
                   LAMP, WARM, MINT, RED_TEXT)

REACTOR, RESEARCH, EXTRACTION = 1, 2, 3
POWER_VISUAL = -1
COOLING_VISUAL_START = -2


def barrier(x, z, yaw, length=4.0, accent="glow_white", material="cover"):
    """Low cover: a chamfered barrier with a lit top edge"""
    L = Local(x, z, yaw)
    h = length / 2
    L.box(material, -h, h, 0, LOW, -0.3, 0.3, True, True)
    L.box("trim", -h - 0.05, h + 0.05, 0, 0.18, -0.38, 0.38)
    L.box("trim", -h - 0.04, h + 0.04, LOW, LOW + 0.08, -0.34, 0.34)
    L.box("frame", -h + 0.2, -h + 0.5, 0.18, LOW, -0.33, 0.33)
    L.box("frame", h - 0.5, h - 0.2, 0.18, LOW, -0.33, 0.33)
    L.glow(accent, -h + 0.6, h - 0.6, LOW - 0.2, LOW - 0.12, 0.3, 0.33)
    L.glow(accent, -h + 0.6, h - 0.6, LOW - 0.2, LOW - 0.12, -0.33, -0.3)


def face_centre(x, z):
    """Yaw that turns a frame's front from (x, z) toward the middle of the Hub"""
    return math.degrees(math.atan2(-x, -z))


# ---------------------------------------------------------------- Hub

def hub():
    # The command console: an octagonal desk round a column, screens all round, the hologram above
    ngon("frame", 0, 0, 0, 0.25, 3.0, 8, 0, True, True)
    ngon("centre", 0, 0, 0.25, 1.05, 2.7, 8, 0, True, True)
    ngon("trim", 0, 0, 1.05, 1.13, 2.85, 8)
    ring("glow_mint", 0, 0, 0.6, 0.66, 2.72, 0.04, 8)
    ngon("steel", 0, 0, 1.05, 1.18, 2.2, 8)
    ring("dark_glass", 0, 0, 1.18, 1.62, 2.3, 0.1, 8, 0, False, True)
    ring("glow_mint", 0, 0, 1.24, 1.56, 2.37, 0.03, 8, skip=(1, 5))
    ring("glow_red", 0, 0, 1.24, 1.56, 2.37, 0.03, 8, skip=(0, 2, 3, 4, 6, 7))
    ngon("frame", 0, 0, 1.18, 2.9, 0.9, 8, 22.5, True, True)
    ngon("glow_mint", 0, 0, 2.2, 2.3, 0.95, 8, 22.5)
    ngon("trim", 0, 0, 2.9, 3.1, 1.3, 8, 22.5, False, True)
    ngon("glow_mint", 0, 0, 3.1, 3.13, 1.0, 8, 22.5)
    # The hologram: the facility's nine sections; locked ones red until their door opens
    for y in (3.5, 4.55):
        ring("glow_mint", 0, 0, y, y + 0.04, 1.45, 0.04, 8, 22.5)
    for k in range(8):
        vx, vz = vertex(0, 0, 1.45, 8, k, 22.5)
        glow("glow_mint", vx - 0.02, vx + 0.02, 3.54, 4.55, vz - 0.02, vz + 0.02)
    gated = {(0, 1): EXTRACTION, (1, 1): REACTOR, (-1, 1): RESEARCH}
    for col in (-1, 0, 1):
        for row in (-1, 0, 1):
            x0, z0 = col * 0.74 - 0.3, row * 0.74 - 0.3
            if (col, row) in gated:
                d = gated[(col, row)]
                state_box(d, "closed", "glow_red", x0, x0 + 0.6, 3.95, 3.99, z0, z0 + 0.6)
                state_box(d, "open", "glow_mint", x0, x0 + 0.6, 3.95, 3.99, z0, z0 + 0.6)
            else:
                glow("glow_white" if (col, row) == (0, 0) else "glow_mint", x0, x0 + 0.6, 3.95, 3.99, z0, z0 + 0.6)
    # Overhead: an octagonal truss ring hung from beams to the four walls
    ring("frame", 0, 0, 5.25, 5.6, 7.0, 0.4, 8, 0, False, True)
    ring("glow_white", 0, 0, 5.2, 5.25, 6.75, 0.12, 8)
    ring("trim", 0, 0, 5.6, 5.68, 7.0, 0.5, 8)
    for s in (-1, 1):
        ibeam("frame", "x", s * 7.2, s * 12.5, 0, 5.95)
        ibeam("frame", "z", s * 7.2, s * 12.5, 0, 5.95)
    for k in range(8):
        vx, vz = vertex(0, 0, 7.0, 8, k)
        deco("trim", vx - 0.04, vx + 0.04, 5.6, 5.95, vz - 0.04, vz + 0.04)
    # Floor: a walkway ring round the console and lines to each section, coloured as its accent
    ring("walkway", 0, 0, 0.01, 0.022, 4.3, 0.25, 8)
    for s in (-1, 1):
        for zz in (-6, 6):
            deco("tank" if s < 0 else "steel_cool", s * 4.4, s * 12.5, 0.012, 0.024, zz - 0.15, zz + 0.15)
            for xx in (8.0, 10.5):
                chevron("tank" if s < 0 else "steel_cool", s * xx, zz, 270 if s < 0 else 90)
    deco("mint", -0.15, 0.15, 0.012, 0.024, -12.5, -4.4)
    deco("blast", -0.15, 0.15, 0.012, 0.024, 4.4, 12.5)
    for zz in (8.0, 10.5):
        chevron("mint", 0, -zz, 180)
        chevron("blast", 0, zz, 0)
    # Four cover clusters on the diagonals: a low barrier facing the middle, a crate behind it
    for sx in (-1, 1):
        for sz in (-1, 1):
            barrier(sx * 7.6, sz * 7.6, face_centre(sx, sz), 4.0, "glow_white")
            crate(sx * 10.2, sz * 10.2, 1.2, 1.0, 1.2, face_centre(sx, sz))
    # Emergency status panels and the facility's name
    warning_panel(-12.5, -1.85, 90, 2.0, "QUARANTINE ACTIVE", width=2.0)
    warning_panel(-12.5, 1.85, 90, 2.0, "LOCKDOWN PROTOCOL", width=2.0)
    warning_panel(12.5, -1.85, 270, 2.0, "SYSTEM CORRUPTED", width=2.0)
    warning_panel(12.5, 1.85, 270, 2.0, "SECTOR STATUS", "glow_white", width=2.0)
    power_panel(-7.75, 12.5, 180, 1.9, "MAIN POWER")
    warning_panel(7.75, 12.5, 180, 1.9, "EMERGENCY POWER", "glow_warm", width=2.2, colour=WARM)
    sign(-7.75, 3.55, 12.37, 0, 0.55, LAMP, "CONTAINMENT 09")
    sign(7.75, 3.55, 12.37, 0, 0.36, LAMP, "LUNAR RESEARCH DIVISION")
    sign(0, 3.3, -12.37, 180, 0.42, LAMP, "COMMAND HUB")
    for x, z, yaw in ((-4, -9, 0), (4, -9, 0), (-4, 9, 180), (4, 9, 180), (-9, -2.5, 90), (-9, 2.5, 90), (9, -2.5, 270), (9, 2.5, 270)):
        spawns.append((x, SPAWN_LIFT, z, yaw))


def power_panel(x, z, yaw, y, text):
    """A status board whose bar turns from emergency red to mint when Reactor power is restored"""
    L = Local(x, z, yaw, y)
    L.clear(-1.5, 1.5, -0.5, 0.3)
    L.box("trim", -1.1, 1.1, 0, 0.9, 0, 0.06)
    L.box("dark_glass", -1.02, 1.02, 0.08, 0.82, 0.06, 0.08)
    for lx in (-0.9, 0.9):
        cx, cz = L.at(lx * 0.5, 0.095)
        state_obox(POWER_VISUAL, "closed", "glow_red", cx, y + 0.16, cz, 0.9, 0.08, 0.02, L.yaw)
        state_obox(POWER_VISUAL, "open", "glow_mint", cx, y + 0.16, cz, 0.9, 0.08, 0.02, L.yaw)
    L.sign(0, 0.52, 0.1, 0.26, LAMP, text)


# ---------------------------------------------------------------- Containment A

def containment_a():
    """Experimental laboratories: three containment tanks (one broken), teal and white"""
    tank(-21.5, 0, False, "glow_teal", "SUBJECT 001")
    tank(-30, -4.5, True, "glow_teal", "SUBJECT 002")
    tank(-30, 4.5, False, "glow_teal", "SUBJECT 003")
    ring("hazard", -30, -4.5, 0.01, 0.022, 2.45, 0.14, 16, materials=("hazard", "trim"))
    # Pipes joining the tanks' crowns
    pipe("steel", "x", -30, -21.5, 0, 5.3, 0.2)
    pipe("steel", "z", -4.5, 4.5, -30, 5.3, 0.2)
    pipe("tank", "x", -40, -30, 0, 5.3, 0.25)
    robot_arm(-26.6, -4.5, 270, 5.9, 2.0, 1.5)
    # Observation window on the west wall, with a bench in front
    clear_rect(-40.5, -39, -3.4, 3.4)
    deco("trim", -40, -39.84, 1.2, 4.1, -2.9, 2.9, True)
    deco("dark_glass", -39.84, -39.8, 1.4, 3.9, -2.65, 2.65)
    deco("glow_teal", -39.84, -39.78, 1.35, 1.42, -2.65, 2.65)
    for zz in (-0.9, 0.9):
        deco("steel", -39.86, -39.74, 1.4, 3.9, zz - 0.06, zz + 0.06)
    sign(-39.75, 4.35, 0, 270, 0.28, LAMP, "OBSERVATION")
    lab_table(-35.5, 0, 90, 3.0)
    # Medical consoles by the Hub doors, specimen cabinets on the north wall
    console(-17.6, -10.6, 0, 2.4, "glow_teal", "centre", low=False)
    console(-17.6, 10.6, 180, 2.4, "glow_teal", "centre", low=False)
    lockers(-35, 12.5, 180, 5, "hull", "SPECIMEN STORAGE")
    lockers(-18, 12.5, 180, 4, "hull")
    obox("hull", -16.9, 0.1, 9.3, 0.6, 0.2, 2.2, 75)        # a cabinet door torn off
    # Infected entrances: two broken chambers in the west wall, a maintenance hatch on the Hub wall
    bay(-HALF, -7, 90, "chamber", 0, label="SUBJECT 004")
    bay(-HALF, 7, 90, "chamber", 0, label="SUBJECT 005")
    bay(-13.5, 0, 270, "hatch", 0, label="MAINTENANCE")
    scorch(-37.3, -36.2, 3.0, 4.6, -9.6, -9.1)
    debris(-35.6, -7.4, 1, "glass", 4, 1.0)
    debris(-35.2, 6.4, 2, "steel", 3, 0.8)
    sign(-26.75, 3.2, -12.37, 180, 0.32, LAMP, "EXPERIMENTAL LABORATORIES")


# ---------------------------------------------------------------- Containment B

def containment_b():
    """Robotics laboratory: a testing cage with a damaged drone, diagnostic station, arms, docks"""
    cx, cz = 27, 0
    for sx in (-1, 1):
        for sz in (-1, 1):
            column("frame", cx + sx * 3.2, cz + sz * 3.2, 0, 5.4, 0.28)
            deco("hazard", cx + sx * 3.2 - 0.36, cx + sx * 3.2 + 0.36, 1.0, 1.3, cz + sz * 3.2 - 0.36, cz + sz * 3.2 + 0.36)
    for s in (-1, 1):
        deco("frame", cx - 3.2, cx + 3.2, 5.0, 5.35, cz + s * 3.2 - 0.18, cz + s * 3.2 + 0.18, True)
        deco("frame", cx + s * 3.2 - 0.18, cx + s * 3.2 + 0.18, 5.0, 5.35, cz - 3.2, cz + 3.2, True)
        glow("glow_red", cx - 3.0, cx + 3.0, 4.94, 5.0, cz + s * 3.2 - 0.05, cz + s * 3.2 + 0.05)
    ngon("steel_cool", cx, cz, 0, 0.9, 1.0, 8, 22.5, True, True)
    ngon("trim", cx, cz, 0.9, 1.0, 1.1, 8, 22.5)
    ngon("glow_red", cx, cz, 1.0, 1.03, 0.7, 8, 22.5)
    drone_shell(cx, 2.5, cz, 20, 3.0, "glow_red", broken=True)
    for k in range(4):
        vx, vz = vertex(cx, cz, 1.4, 4, k, 20)
        deco("trim", vx - 0.03, vx + 0.03, 3.6, 5.0, vz - 0.03, vz + 0.03)
    obox("frame", 30.7, 0.1, -2.6, 0.2, 0.18, 2.3, 35)     # the rotor arm it lost
    ring("steel", 31.4, -3.4, 0, 0.2, 0.8, 0.12, 8, 10)
    stripes("x", cx - 3.6, cx + 3.6, cz - 3.75, cz - 3.5, 0, 0.015)
    stripes("x", cx - 3.6, cx + 3.6, cz + 3.5, cz + 3.75, 0, 0.015)
    sign(cx, 4.55, cz - 3.4, 0, 0.3, RED_TEXT, "TEST CHAMBER 2  /  MALFUNCTION")
    # Mechanical support frames across the room
    for x in (20.5, 31.5):
        for s in (-1, 1):
            column("frame", x, s * 11.9, 0, 5.95, 0.35)
        ibeam("frame", "z", -12.5, 12.5, x, 5.95, 0.6, 0.4)
        deco("hazard", x - 0.3, x + 0.3, 5.3, 5.36, -11.5, 11.5)
    # Diagnostic station facing the cage, a work bench under an arm, half-built shells
    console(34, 0, 270, 2.6, "glow_white", "steel_cool", low=False)
    lab_table(19.5, 0, 90, 3.0, "steel_cool", False)
    drone_shell(19.5, 1.0, -0.6, 90, 0.9, "glow_white")
    robot_arm(19.5, 3.0, 180, 5.9, 2.6, 1.6)
    lab_table(17.6, -10.6, 0, 3.4, "steel_cool", False)
    drone_shell(16.9, 1.0, -10.6, 30, 0.8, "trim", broken=True)
    drone_shell(18.4, 1.0, -10.5, 200, 0.8, "glow_white")
    robot_arm(35.5, -6, 0, 5.9, 1.6, 2.2)
    lockers(18, 12.5, 180, 5, "steel_cool", "EQUIPMENT")
    charging_rack(35.5, 12.5, 180, 2)
    # Infected entrances: two drone deployment bays in the east wall, a hatch on the south wall
    bay(HALF, -5, 270, "dock", 0, label="DEPLOYMENT 1")
    bay(HALF, 5, 270, "dock", 0, label="DEPLOYMENT 2")
    bay(36, -12.5, 0, "hatch", 0)
    debris(29.5, -4.0, 3, "steel_cool", 5, 1.3)
    scorch(26.0, 28.0, 0.02, 0.03, -1.6, 1.4)
    sign(26.75, 3.2, -12.37, 180, 0.32, LAMP, "DRONE DIAGNOSTICS")


# ---------------------------------------------------------------- Cell Block A

def cell_block_a():
    """Quarantine storage: five numbered cells (two broken out), an observation platform"""
    edges = [-36, -31.6, -27.2, -22.8, -18.4, -13.5]
    broken = (1, 3)
    clear_rect(-40.5, -36, -36.5, -13.5)
    for i in range(5):
        z0, z1 = edges[i], edges[i + 1]
        zc = (z0 + z1) / 2
        box("cell_wall", -HALF, -36.3, 0, 4.0, z0 - 0.2, z0 + 0.2)
        deco("ceiling", -HALF, -36.2, 4.0, 4.2, z0, z1, True)
        deco("frame", -36.5, -36.1, 3.7, 4.2, z0, z1, True)
        glow("glow_white" if i not in broken else "glow_red", -39.9, -39.6, 3.6, 3.7, z0 + 0.4, z1 - 0.4)
        sign(-36.08, 4.45, zc, 270, 0.32, LAMP if i not in broken else RED_TEXT, "C-0%d" % (i + 1))
        if i in broken:
            # Bars torn out, the door on the floor outside, a burn on the wall
            for zz in (z0 + 0.35, z1 - 0.35):
                deco("steel", -36.45, -36.35, 0, 3.7, zz - 0.05, zz + 0.05)
            obox("cell", -34.4, 0.08, zc + 0.4, 0.16, 0.16, 3.4, 15 if i == 1 else -22)
            scorch(-40, -39.95, 0.5, 3.4, zc - 1.2, zc + 1.0)
            debris(-35.2, zc - 0.6, i, "steel", 4, 0.9)
            infected.append((-38.3, SPAWN_LIFT, zc, 0))
        else:
            box("-", -36.6, -36.3, 0, 3.7, z0 + 0.2, z1, True, False)
            n = int((z1 - z0) / 0.36)
            for k in range(1, n):
                zz = z0 + (z1 - z0) * k / n
                deco("steel", -36.5, -36.4, 0, 3.7, zz - 0.04, zz + 0.04)
            for y in (0.9, 2.4):
                deco("cell", -36.6, -36.3, y, y + 0.18, z0 + 0.2, z1)
            deco("trim", -36.62, -36.28, 1.5, 1.85, zc - 0.25, zc + 0.25)
            glow("glow_red", -36.64, -36.62, 1.62, 1.72, zc - 0.08, zc + 0.08)
    stripes("z", -36, -13.5, -36.1, -35.4, 0, 0.015)
    # The observation platform along the south wall: stairs up from the floor and the east end,
    # a railing with a gap to drop from
    box("cell", -HALF, -20.5, 0, DECK, -HALF, -36)
    stripes("x", -36.2, -20.5, -36.04, -35.98, DECK - 0.25, DECK)
    deco("trim", -36.2, -20.5, 0, 0.3, -36.02, -35.94)
    stairs("cell", -32, -28.5, -36, -32.5, DECK, "-z", trim="trim")
    stairs("cell", -20.5, -17, -HALF, -36.5, DECK, "-x", trim="trim")
    railing(-36.2, -36.15, -20.5, -36.15, DECK, gaps=((-32, -28.5), (-25.5, -23)))
    railing(-20.5, -36.15, -20.5, -36.5, DECK)
    console(-27.5, -39.3, 0, 2.6, "glow_white", "steel", low=False, y=DECK)
    console(-23, -39.3, 0, 2.0, "glow_red", "steel", y=DECK)
    clear_rect(-40.5, -16, -40.5, -39)
    sign(-26, 5.05, -39.42, 180, 0.4, LAMP, "OBSERVATION")
    # Storage and a toppled barrier
    crate_stack(-22, -30, 10)
    crate(-17.5, -27.5, 1.2, 1.2, 1.2, -15)
    lockers(-13.5, -20.5, 270, 4, "locker", "EQUIPMENT")
    obox("cover", -27.0, LOW / 2, -24.0, 4.0, LOW, 0.6, 25, True, True)
    obox("trim", -27.0, LOW + 0.04, -24.0, 4.1, 0.08, 0.68, 25)
    obox("cover", -24.3, 0.3, -22.4, 0.6, 0.6, 2.6, -40, False, True)
    debris(-25.5, -22.8, 5, "cover", 4, 0.9)
    warning_panel(-31, -13.5, 180, 2.8, "QUARANTINE ACTIVE")
    warning_panel(-13.5, -32.5, 270, 2.8, "SUBJECT ESCAPE DETECTED")
    bay(-18, -13.5, 180, "hatch", 0)
    sign(-26.75, 3.0, -13.63, 0, 0.3, LAMP, "QUARANTINE STORAGE")


# ---------------------------------------------------------------- Cell Block B

def cell_block_b():
    """Drone assembly: a production line with two press stations, a maintenance deck"""
    z0, z1 = -32, -30
    box("frame", 17.5, 31.5, 0, 0.85, z0, z1)
    deco("trim", 17.4, 31.6, 0.85, 0.92, z0 - 0.05, z1 + 0.05)
    deco("steel", 17.5, 31.5, 0.92, 0.95, z0 + 0.15, z1 - 0.15)
    for s in (-1, 1):
        zz = z0 if s < 0 else z1
        deco("hazard", 17.5, 31.5, 0.6, 0.7, zz - 0.03, zz + 0.03)
    for k in range(9):
        x = 18.2 + k * 1.6
        deco("trim", x - 0.05, x + 0.05, 0.92, 0.96, z0 + 0.1, z1 - 0.1)
    for x in (19.2, 25.0, 29.8):
        drone_shell(x, 0.95, -31, 0, 0.8, "trim")
    for x0 in (20.0, 27.0):
        box("ochre", x0, x0 + 3, 0, 3.2, z0 - 1.0, z1 + 1.0)
        deco("trim", x0 - 0.1, x0 + 3.1, 3.2, 3.45, z0 - 1.1, z1 + 1.1, True)
        deco("steel", x0 + 0.4, x0 + 2.6, 3.45, 4.3, z0 - 0.6, z1 + 0.6, True)
        deco("frame", x0 + 1.2, x0 + 1.8, 4.3, 5.95, -31.3, -30.7)
        for s in (-1, 1):
            zz = z0 - 1.0 if s < 0 else z1 + 1.0
            deco("dark_glass", x0 + 0.5, x0 + 2.5, 1.4, 2.6, zz - 0.02 if s < 0 else zz, zz if s < 0 else zz + 0.02)
            glow("glow_warm", x0 + 0.6, x0 + 2.4, 1.5, 1.6, zz - 0.03 if s < 0 else zz, zz if s < 0 else zz + 0.03)
            deco("hazard", x0, x0 + 3, 0, 0.35, zz - 0.02 if s < 0 else zz, zz if s < 0 else zz + 0.02)
    floor_arm(24.5, -31.6, 0, 1.2, "steel", y=0.95)
    floor_arm(25.6, -30.4, 180, 1.1, "steel", y=0.95)
    sign(25.5, 4.6, -29.94, 180, 0.32, LAMP, "LINE 2  /  HALTED")
    sign(25.5, 4.6, -32.06, 0, 0.32, LAMP, "PRODUCTION LINE")
    # The maintenance deck along the east wall: stairs at both ends, a gap in the railing to drop
    deck("grate", 35.5, HALF, -HALF, -21.5, DECK)
    stairs("grate", 35.5, HALF, -21.5, -18, DECK, "-z", trim="hazard")
    stairs("grate", 32, 35.5, -HALF, -36.5, DECK, "+x", trim="hazard")
    railing(35.5, -36.5, 35.5, -21.5, DECK, gaps=((-31, -28.5),), glow_mat="glow_warm")
    clear_rect(35, 40.5, -40.5, -14.5)
    # A cargo transfer opening at deck level in the east wall, where infected come in
    deco("frame", 39.6, HALF, DECK, DECK + 3.2, -28.9, -28.4, True)
    deco("frame", 39.6, HALF, DECK, DECK + 3.2, -25.6, -25.1, True)
    deco("frame", 39.6, HALF, DECK + 2.8, DECK + 3.3, -28.9, -25.1, True)
    deco("dark_glass", 39.9, 39.96, DECK, DECK + 2.8, -28.4, -25.6)
    glow("glow_warm", 39.6, 39.7, DECK + 3.3, DECK + 3.38, -28.4, -25.6)
    sign(39.5, DECK + 3.8, -27, 90, 0.26, RED_TEXT, "CARGO TRANSFER")
    infected.append((38.2, DECK + SPAWN_LIFT, -27, 0))
    crate_stack(37.4, -24.2, 90, ((0, 0, 0), (1.5, 0, 0)))
    # Charging racks, components and crates
    charging_rack(32.4, -13.5, 180, 2, "glow_warm")
    crate_stack(17.2, -37.6, 0)
    crate(16.2, -20, 1.4, 1.2, 1.4, 20)
    energy_cell(19.8, -19.3, 0.35, 1.0, "glow_warm")
    energy_cell(20.6, -18.6, 0.35, 1.0, "glow_warm")
    vent(24, -13.5, 180, 3.4)
    bay(19, -13.5, 180, "dock", 0, label="DRONE DOCK")
    bay(24, -HALF, 0, "hatch", 0)
    sign(28.0, 3.0, -13.63, 0, 0.3, LAMP, "DRONE ASSEMBLY")


# ---------------------------------------------------------------- Workshop

def workshop():
    """The upgrade station: a calibration machine with two arms and the terminal, displays, benches"""
    zb = -HALF
    clear_rect(-5.5, 5.5, -40.5, -36.5)
    box("frame", -4.4, 4.4, 0, 0.4, zb, -36.9)
    box("hull", -3.8, 3.8, 0.4, 4.4, zb, -37.3)
    deco("steel", -4.2, 4.2, 4.4, 5.2, zb, -36.95, True)
    deco("trim", -4.3, 4.3, 5.2, 5.35, zb, -36.85)
    deco("mint", -3.85, 3.85, 0.4, 0.7, -37.32, -37.28)
    deco("dark_glass", -2.6, 2.6, 2.75, 4.15, -37.32, -37.26)
    glow("glow_mint", -2.5, 2.5, 2.8, 2.86, -37.26, -37.24)
    sign(0, 3.5, -37.2, 180, 0.8, MINT, "UPGRADES")
    # The power indicator: discounts once the Reactor is restored
    state_box(POWER_VISUAL, "closed", "glow_red", -1.2, 1.2, 4.0, 4.08, -37.26, -37.22)
    state_box(POWER_VISUAL, "open", "glow_mint", -1.2, 1.2, 4.0, 4.08, -37.26, -37.22)
    # The calibration cradle with a gun on it
    deco("frame", -1.6, 1.6, 1.3, 1.45, -37.3, -36.7, True)
    deco("trim", -1.4, 1.4, 1.45, 1.5, -37.25, -36.8)
    deco("steel", -0.9, 0.7, 1.75, 2.0, -37.1, -36.9)
    deco("frame", 0.7, 1.4, 1.8, 1.95, -37.05, -36.95)
    deco("frame", -0.5, -0.3, 1.5, 1.75, -37.05, -36.95)
    glow("glow_mint", -0.85, 0.65, 2.0, 2.03, -37.08, -36.92)
    # Two articulated arms on pylons, reaching over the cradle
    for s in (-1, 1):
        column("steel", s * 4.9, -38.4, 0, 5.2, 0.42)
        glow("glow_mint", s * 4.9 - 0.47, s * 4.9 + 0.47, 3.0, 3.08, -38.87, -37.93)
        L = Local(s * 4.9, -38.4, 270 if s > 0 else 90)
        L.box("frame", -0.25, 0.25, 4.1, 4.5, -0.25, 0.25)
        L.box("steel", -0.16, 0.16, 4.15, 4.45, 0, 2.6)
        L.ngon("frame", 0, 2.6, 3.95, 4.6, 0.24, 8)
        L.box("steel", -0.13, 0.13, 2.4, 4.0, 2.5, 2.75)
        L.box("hazard", -0.14, 0.14, 3.2, 3.32, 2.48, 2.77)
        L.ngon("trim", 0, 2.62, 2.25, 2.45, 0.2, 8)
        L.box("frame", -0.05, 0.05, 1.95, 2.3, 2.5, 2.62)
        L.box("frame", -0.05, 0.05, 1.95, 2.3, 2.66, 2.78)
        L.glow("glow_mint", -0.05, 0.05, 2.32, 2.36, 2.56, 2.72)
    # The terminal and the floor marking round the space where upgrades are chosen
    console(0, -36.2, 0, 2.4, "glow_mint", "steel", low=False)
    workshops.append((0, 0, -33.5))
    ring("mint", 0, -33.5, 0.012, 0.024, 3.6, 0.16, 16)
    ring("glow_mint", 0, -33.5, 0.012, 0.03, 3.8, 0.05, 16, skip=tuple(range(1, 16, 2)))
    # Energy conduits up the machine and along the ceiling toward the Hub
    for s in (-1, 1):
        pipe("steel", "z", -37.0, -13.5, s * 6.2, 5.45, 0.2)
        glow("glow_mint", s * 6.2 - 0.05, s * 6.2 + 0.05, 5.2, 5.24, -37.0, -13.5)
        deco("steel", s * 6.0, s * 6.4, 0, 5.45, -39.9, -39.5, True)
        glow("glow_mint", s * 6.17, s * 6.23, 0.4, 5.3, -39.5, -39.45)
    glow("glow_warm", -1.6, 1.6, 5.55, 5.6, -35, -32)
    deco("frame", -1.75, 1.75, 5.6, 5.7, -35.15, -31.85)
    # Weapon displays: the four forms of the gun
    displays = (("SHOTGUN", (0.9, 0.24, 1.2)), ("MACHINE GUN", (1.5, 0.16, 1.6)), ("PISTOL", (0.6, 0.14, 0.7)), ("SNIPER", (2.0, 0.1, 2.2)))
    for i, (name, (body, bore, length)) in enumerate(displays):
        s = -1 if i < 2 else 1
        zc = -35.4 if i % 2 == 0 else -31.6
        L = Local(s * 12.5, zc, 90 if s < 0 else 270, 1.4)
        L.clear(-1.5, 1.5, -0.5, 0.4)
        L.box("trim", -1.25, 1.25, 0, 1.4, 0, 0.06)
        L.box("dark_glass", -1.15, 1.15, 0.1, 1.3, 0.06, 0.08)
        L.box("steel", -body / 2, body / 2, 0.55, 0.85, 0.08, 0.22)
        L.box("frame", body / 2, body / 2 + length - body / 2, 0.7 - bore / 2, 0.7 + bore / 2, 0.1, 0.2)
        L.box("frame", -body / 2 + 0.05, -body / 2 + 0.25, 0.3, 0.55, 0.1, 0.2)
        L.glow("glow_mint", -body / 2, body / 2, 0.84, 0.87, 0.2, 0.23)
        L.sign(0, 1.6, 0.1, 0.2, MINT, name)
    # Benches and tool cabinets, low cover at the entrance
    lab_table(-11.4, -19.5, 90, 3.0, "steel")
    lab_table(11.4, -19.5, 90, 3.0, "steel")
    lockers(-8, -13.5, 180, 4, "locker", "TOOLS")
    lockers(8, -13.5, 180, 4, "locker", "TOOLS")
    barrier(-4.6, -19.6, 160, 3.0, "glow_warm")
    barrier(4.6, -19.6, 200, 3.0, "glow_warm")
    bay(-10, zb, 0, "hatch", 0, label="MAINTENANCE")
    bay(10, zb, 0, "hatch", 0, label="MAINTENANCE")


# ---------------------------------------------------------------- Reactor

def reactor():
    """Engineering: the reactor in the middle, two heat exchangers, an L of catwalk"""
    cx, cz = 25.5, 25.5
    ngon("frame", cx, cz, 0, 0.25, 4.7, 8, 0, True, True)
    ring("hazard", cx, cz, 0.25, 0.262, 4.45, 0.3, 16, materials=("hazard", "trim"))
    ngon("reactor", cx, cz, 0.25, 1.6, 3.7, 8, 0, True, True)
    ngon("trim", cx, cz, 1.5, 1.66, 3.82, 8)
    ngon("pulse_warm", cx, cz, 1.66, 3.34, 3.2, 8, 0, True)
    for k in range(8):
        vx, vz = vertex(cx, cz, 3.45, 8, k)
        box("steel", vx - 0.2, vx + 0.2, 1.66, 3.34, vz - 0.2, vz + 0.2)
    ring("frame", cx, cz, 1.66, 1.86, 3.55, 0.3, 8, 0, False, True)
    ring("frame", cx, cz, 3.14, 3.34, 3.55, 0.3, 8, 0, False, True)
    ngon("reactor", cx, cz, 3.34, 4.7, 3.7, 8, 0, True, True)
    ngon("glow_warm", cx, cz, 4.0, 4.1, 3.74, 8)
    ngon("steel", cx, cz, 4.7, 5.6, 2.8, 8, 0, False, True)
    ngon("reactor", cx, cz, 5.6, 6.6, 1.8, 8, 0, False, True)
    ngon("trim", cx, cz, 6.6, 7.4, 1.0, 8, 22.5, False, True)
    ngon("pulse_warm", cx, cz, 6.95, 7.05, 1.08, 8, 22.5)
    sign(cx, 2.5, cz - 3.75, 0, 0.36, WARM, "REACTOR CORE 01")
    sign(cx, 2.5, cz + 3.75, 180, 0.36, WARM, "REACTOR CORE 01")
    # Heavy cooling pipes from the housing to the walls, overhead
    for a0, a1, axis, p in ((cx + 3.7, HALF, "x", cz), (cz + 3.7, HALF, "z", cx), (13.5, cx - 3.7, "x", cz), (13.5, cz - 3.7, "z", cx)):
        pipe("steel", axis, a0, a1, p, 5.05, 0.42, "frame", 2.5)
    # Two heat exchangers, joined to the core by diagonal pipes
    for hx, hz in ((32.8, 18.2), (18.2, 32.8)):
        ngon("reactor", hx, hz, 0, 4.2, 1.0, 8, 22.5, True, True)
        ngon("frame", hx, hz, 0, 0.4, 1.2, 8, 22.5)
        ngon("frame", hx, hz, 4.2, 4.5, 1.15, 8, 22.5)
        for y in (1.2, 2.2, 3.2):
            ngon("trim", hx, hz, y, y + 0.12, 1.06, 8, 22.5)
        ngon("glow_warm", hx, hz, 2.6, 2.7, 1.05, 8, 22.5)
        mx, mz = (hx + cx) / 2, (hz + cz) / 2
        length = math.hypot(hx - cx, hz - cz) - 4.4
        obox("steel", mx, 3.9, mz, 0.6, 0.6, length, math.degrees(math.atan2(hx - cx, hz - cz)), False, True)
        obox("frame", mx, 3.9, mz, 0.72, 0.72, 0.2, math.degrees(math.atan2(hx - cx, hz - cz)))
    # The catwalk: an L along the east and north walls, stairs at both ends, gaps to drop through
    deck("grate", 36, HALF, 20.5, HALF, DECK)
    deck("grate", 20.5, 36, 36, HALF, DECK)
    stairs("grate", 36, HALF, 17, 20.5, DECK, "+z", trim="hazard")
    stairs("grate", 17, 20.5, 36, HALF, DECK, "+x", trim="hazard")
    railing(36, 20.5, 36, 36, DECK, gaps=((27, 29.5),), glow_mat="glow_warm")
    railing(20.5, 36, 36, 36, DECK, gaps=((25.5, 28),), glow_mat="glow_warm")
    clear_rect(13, 40.5, 35.5, 40.5)
    clear_rect(35.5, 40.5, 13, 40.5)
    vent(21.5, HALF, 180, 3.3)
    vent(30.5, HALF, 180, 3.3)
    vent(HALF, 21.5, 270, 3.3)
    # Three cooling stations feed the core. Their interaction anchors are in front of the consoles.
    stations = (
        (20.4, 17.0, 180, 20.4, 18.3),
        (34.0, 23.5, 90, 32.7, 23.5),
        (16.5, 30.0, 180, 16.5, 31.2),
    )
    for i, (x, z, yaw, px, pz) in enumerate(stations):
        console(x, z, yaw, 2.2, "glow_red", "steel", low=False)
        visual = COOLING_VISUAL_START - i
        state_box(visual, "closed", "glow_red", x - 0.55, x + 0.55, 1.72, 1.78, z - 0.34, z - 0.3)
        state_box(visual, "open", "glow_mint", x - 0.55, x + 0.55, 1.72, 1.78, z - 0.34, z - 0.3)
        sign(x, 2.15, z - 0.7, 0, 0.2, WARM, "COOLING TERMINAL %d" % (i + 1))
        cooling_terminals.append((px, 0, pz))
    # Defend this console after all three cooling circuits are online.
    console(cx, 17.0, 0, 3.2, "glow_red", "steel", low=False)
    kit.power_console = (cx, 0, 15.8)
    state_box(POWER_VISUAL, "closed", "glow_red", cx - 0.8, cx + 0.8, 2.52, 2.58, 16.55, 16.6)
    state_box(POWER_VISUAL, "open", "glow_mint", cx - 0.8, cx + 0.8, 2.52, 2.58, 16.55, 16.6)
    sign(cx, 2.6, 16.35, 0, 0.25, WARM, "REACTOR CONTROL")

    # Electrical cabinets and safety markings
    lockers(13.5, 32.5, 90, 6, "reactor", "HIGH VOLTAGE")
    for z in (30.6, 34.4):
        glow("glow_warm", 14.05, 14.1, 2.0, 2.1, z - 0.1, z + 0.1)
    warning_panel(19.5, 13.5, 0, 2.8, "COOLANT PRESSURE LOW", "glow_warm", colour=WARM)
    sign(cx, 3.6, 13.63, 0, 0.3, WARM, "ENGINEERING")
    # Infected: an airlock on the south wall, the service tunnel under the catwalk, two on top
    bay(18.8, 13.5, 0, "airlock", REACTOR, label="SERVICE AIRLOCK")
    infected.append((38.0, SPAWN_LIFT, 22.8, REACTOR))
    infected.append((38.2, DECK + SPAWN_LIFT, 31.0, REACTOR))
    infected.append((31.0, DECK + SPAWN_LIFT, 38.2, REACTOR))
    deco("dark_glass", 39.9, 39.96, 0.2, 2.2, 21.6, 24.0)
    deco("frame", 39.6, HALF, 2.0, 2.25, 21.4, 24.2)
    sign(39.5, 1.9, 22.8, 90, 0.2, RED_TEXT, "SERVICE TUNNEL")


# ---------------------------------------------------------------- Research

def research():
    """Power restoration: the generator (dark until the door opens), server banks, an office deck"""
    gx, gz = -28.5, 32
    box("steel", gx - 2.0, gx + 2.0, 0, 4.4, gz - 2.0, gz + 2.0)
    deco("trim", gx - 2.1, gx + 2.1, 4.4, 4.6, gz - 2.1, gz + 2.1, True)
    deco("research", gx - 1.6, gx + 1.6, 4.6, 5.4, gz - 1.6, gz + 1.6, True)
    deco("dark_glass", gx - 1.3, gx + 1.3, 1.2, 3.6, gz - 2.04, gz - 2.0)
    state_box(POWER_VISUAL, "open", "pulse_mint", gx - 1.15, gx + 1.15, 1.35, 3.45, gz - 2.07, gz - 2.04)
    state_box(POWER_VISUAL, "closed", "glow_red", gx - 0.6, gx + 0.6, 3.25, 3.4, gz - 2.07, gz - 2.04)
    sign(gx, 4.0, gz - 2.12, 0, 0.3, LAMP, "GENERATOR")
    for s in (-1, 1):
        cx = gx + s * 4.2
        ngon("research", cx, gz, 0, 0.4, 1.6, 8, 22.5, True, True)
        ngon("steel", cx, gz, 0.4, 5.0, 1.4, 8, 22.5, True, True)
        ngon("trim", cx, gz, 5.0, 5.3, 1.1, 8, 22.5, False, True)
        vpipe("steel", cx, gz, 5.3, 5.95, 0.3)
        for y in (1.2, 2.4, 3.6):
            ngon("trim", cx, gz, y - 0.06, y + 0.21, 1.46, 8, 22.5)
            state_ngon(POWER_VISUAL, "open", "pulse_mint", cx, gz, y, y + 0.15, 1.5, 8, 22.5)
            state_ngon(POWER_VISUAL, "closed", "trim", cx, gz, y, y + 0.15, 1.49, 8, 22.5)
        box("frame", min(cx, gx) + (0 if s > 0 else 1.4), max(cx, gx) - (1.4 if s > 0 else 0), 1.0, 1.6, gz - 0.4, gz + 0.4)
    # Power conduits along the ceiling: dark until the power is back
    for axis, a0, a1, p in (("z", 13.5, gz - 2.0, -26.5), ("x", gx + 2.0, -13.5, 33.5)):
        pipe("steel", axis, a0, a1, p, 5.45, 0.22)
        if axis == "z":
            state_box(POWER_VISUAL, "open", "glow_mint", p - 0.05, p + 0.05, 5.18, 5.22, a0, a1)
            state_box(POWER_VISUAL, "closed", "glow_red", p - 0.05, p + 0.05, 5.18, 5.22, a0, a0 + 0.6)
        else:
            state_box(POWER_VISUAL, "open", "glow_mint", a0, a1, 5.18, 5.22, p - 0.05, p + 0.05)
    # Server banks: one along the north wall, one free-standing row
    server_row(-24, -15, 39.5, 180, "glow_mint")
    server_row(-19.4, -15.4, 33.5, 180, "glow_mint")
    server_row(-19.4, -15.4, 32.5, 0, "glow_mint")
    clear_rect(-24.5, -14.5, 38.5, 40.5)
    infected.append((-17.5, SPAWN_LIFT, 36.5, RESEARCH))
    deco("dark_glass", -18.4, -16.6, 0, 0.015, 35.6, 37.4)
    stripes("x", -18.6, -16.4, 35.4, 35.6, 0, 0.018)
    stripes("x", -18.6, -16.4, 37.4, 37.6, 0, 0.018)
    # The observation office: a deck along the west wall with stairs from the east and the north
    deck("grate", -HALF, -34, 14, 27, DECK)
    stairs("grate", -34, -30, 22, 26, DECK, "-x", trim="trim")
    stairs("grate", -HALF, -36.5, 27, 30.5, DECK, "-z", trim="trim")
    railing(-34, 14, -34, 27, DECK, gaps=((22, 26), (16.5, 19)))
    railing(-36.5, 27, -34, 27, DECK)
    for z in (14.2, 18.6, 22.0, 26.0, 26.8):
        deco("steel", -34.08, -33.92, DECK + 1.05, 5.2, z - 0.08, z + 0.08)
    deco("frame", -34.2, -33.8, 5.0, 5.25, 14, 27, True)
    deco("glass", -34.04, -33.96, 4.35, 4.95, 14.2, 26.8)
    deco("ceiling", -HALF, -34, 5.25, 5.45, 14, 27, True)
    glow("glow_mint", -36.0, -35.8, 5.2, 5.25, 14.5, 26.5)
    console(-38.6, 17.5, 90, 2.2, "glow_mint", "research", low=False, y=DECK)
    console(-38.6, 23.5, 90, 2.2, "glow_white", "research", y=DECK)
    clear_rect(-40.5, -33.5, 13.5, 31)
    sign(-34.25, 5.12, 20.5, 90, 0.2, LAMP, "OBSERVATION OFFICE")
    infected.append((-37.0, DECK + SPAWN_LIFT, 20.0, RESEARCH))
    # Lab benches and instruments
    lab_table(-24, 19.5, 0, 4.0, "centre")
    lab_table(-19, 25.5, 90, 3.0, "centre")
    energy_cell(-30.3, 26.2, 0.32, 1.1, "glow_mint")
    energy_cell(-29.4, 25.6, 0.32, 1.1, "glow_mint")
    warning_panel(-13.5, 31.0, 270, 2.6, "POWER RESTORATION", "glow_mint", colour=MINT)
    sign(-26.75, 3.2, 13.63, 0, 0.3, LAMP, "RESEARCH DIVISION")
    bay(-36.5, HALF, 180, "hatch", RESEARCH)
    bay(-13.5, 18.5, 270, "airlock", RESEARCH, label="AIRLOCK R2")


# ---------------------------------------------------------------- Extraction

def extraction():
    """The shuttle hangar: the landing pad where Patient Zero comes down, four pillars, a gantry,
    the hangar door; open to the sky"""
    px, pz = 0, 31
    ngon("pad", px, pz, 0, 0.2, 5.5, 8, 0, True, True)
    ring("trim", px, pz, 0.2, 0.212, 5.25, 0.25, 8)
    ring("hazard", px, pz, 0.2, 0.214, 4.6, 0.3, 16, materials=("hazard", "pad"))
    deco("light_paint", px - 0.3, px + 0.3, 0.2, 0.215, pz - 3.0, pz + 3.0)
    deco("light_paint", px - 2.2, px + 2.2, 0.2, 0.215, pz - 0.3, pz + 0.3)
    for k in range(8):
        vx, vz = vertex(px, pz, 5.6, 8, k)
        glow("glow_warm", vx - 0.15, vx + 0.15, 0.2, 0.32, vz - 0.15, vz + 0.15)
    arena.append((px, 0.2, pz))
    # Four pillars
    for x, z in ((-8, 21), (8, 21), (-8, 32.5), (8, 32.5)):
        ngon("steel", x, z, 0, 1.2, 1.25, 8, 22.5, True, True)
        ngon("frame", x, z, 1.2, 5.95, 1.0, 8, 22.5, True, True)
        ngon("hazard", x, z, 1.0, 1.25, 1.27, 8, 22.5)
        ngon("trim", x, z, 5.6, 5.95, 1.15, 8, 22.5, False, True)
        ngon("glow_white", x, z, 4.3, 4.4, 1.03, 8, 22.5)
    # The hangar door in the north wall
    clear_rect(-9, 9, 39, 40.5)
    box("frame", -7.6, -6.5, 0, 5.95, 39.0, HALF)
    box("frame", 6.5, 7.6, 0, 5.95, 39.0, HALF)
    deco("frame", -7.6, 7.6, 5.2, 5.95, 39.0, HALF, True)
    for i in range(4):
        x0 = -6.5 + i * 3.25
        deco("blast", x0 + 0.05, x0 + 3.2, 0, 5.2, 39.6, HALF, True)
        deco("trim", x0 + 0.05, x0 + 3.2, 2.4, 2.6, 39.55, 39.6)
    stripes("x", -6.5, 6.5, 39.5, 39.6, 0, 0.5)
    glow("glow_white", -6.4, 6.4, 4.7, 4.8, 39.5, 39.55)
    sign(0, 3.6, 39.48, 0, 0.9, LAMP, "EXTRACTION BAY")
    for s in (-1, 1):
        for k in range(8):
            deco("hazard" if k % 2 == 0 else "trim", s * 7.6 - (0.03 if s > 0 else -0.03), s * 7.6, 0.3 + k * 0.6, 0.9 + k * 0.6, 39.0, 40.0)
    # The gantry crane overhead, rails along the walls
    for s in (-1, 1):
        ibeam("frame", "z", 13.5, HALF, s * 11.0, 5.75, 0.5, 0.4)
    for zz in (26.6, 27.4):
        ibeam("steel", "x", -11.2, 11.2, zz, 5.55, 0.5, 0.3)
    deco("ochre", -1.0, 1.0, 4.85, 5.1, 26.4, 27.6, True)
    deco("trim", -0.04, 0.04, 3.6, 4.85, 26.96, 27.04)
    deco("frame", -0.35, 0.35, 3.25, 3.6, 26.65, 27.35)
    glow("glow_warm", -0.9, 0.9, 4.8, 4.85, 26.5, 27.5)
    # Perimeter: fuel lines along the side walls, maintenance lockers by the door
    for s in (-1, 1):
        pipe("ochre", "z", 14.5, 39.0, s * 12.15, 3.4, 0.16, "trim", 4.0)
        pipe("steel", "z", 14.5, 39.0, s * 12.15, 3.9, 0.12, None)
    sign(0, 5.1, 13.63, 0, 0.5, LAMP, "LAUNCH CONTROL")
    # Infected: airlocks either side of the hangar door, cargo bays by the Hub door
    bay(-10.3, HALF, 180, "airlock", EXTRACTION, label="AIRLOCK 1")
    bay(10.3, HALF, 180, "airlock", EXTRACTION, label="AIRLOCK 2")
    bay(-8.5, 13.5, 0, "cargo", EXTRACTION)
    bay(8.5, 13.5, 0, "cargo", EXTRACTION)


def layout():
    hub()
    containment_a()
    containment_b()
    cell_block_a()
    cell_block_b()
    workshop()
    reactor()
    research()
    extraction()
