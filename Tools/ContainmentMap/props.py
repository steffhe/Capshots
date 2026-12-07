"""Props, each a main shape with a few secondary parts: crates, consoles, server racks, lockers,
lab tables, energy cells, containment tanks, drone shells, charging racks, robotic arms, warning
panels, and the infected spawn bays; and the visual-identity pieces: fans, beacons, abandoned caps,
scratched warnings, floating debris and the infection's growths. Each is written in a Local frame
(+z its front), so it can be placed and turned anywhere. Colliders are kept to the main shapes; small
parts have none, so nothing small catches a slide. Moving parts are kinetic groups (kit.kinetic)."""
import math
import kit
from kit import Local, ngon, ring, vertex, deco, box, sign, infected, SPAWN_LIFT, kinetic
import palette as P

RED_TEXT = P.rgb(P.NEON_ROSE)
LAMP = P.rgb(P.LAMP)
WARM = P.rgb(P.LAMP_WARM)
MINT = P.rgb(P.NEON_MINT)


def crate(x, z, w=1.4, h=1.2, d=1.4, yaw=0.0, material="crate", y=0.0, solid=True):
    """A cargo crate with banded edges"""
    L = Local(x, z, yaw, y)
    L.box(material, -w / 2, w / 2, 0, h, -d / 2, d / 2, solid, True)
    e = 0.05
    for y0, y1 in ((0, 0.12), (h - 0.12, h + 0.015)):
        L.box("trim", -w / 2 - e, w / 2 + e, y0, y1, -d / 2 - e, d / 2 + e)
    for sx in (-1, 1):
        for sz in (-1, 1):
            L.box("trim", sx * w / 2 - 0.08, sx * w / 2 + 0.08, 0.12, h - 0.12, sz * d / 2 - 0.08, sz * d / 2 + 0.08)
    L.box("hazard", -w * 0.3, w * 0.3, h * 0.55, h * 0.7, d / 2, d / 2 + 0.02)


def crate_stack(x, z, yaw=0.0, layout=((0, 0, 0), (1.5, 0, 0), (0.7, 1.2, 0.1))):
    for dx, dy, dz in layout:
        L = Local(x, z, yaw)
        cx, cz = L.at(dx, dz)
        crate(cx, cz, yaw=yaw + (dy * 9), y=dy, solid=True)


def console(x, z, yaw, width=2.2, screen="glow_white", material="steel", low=True, y=0.0):
    """A desk console: a cabinet with a kick plate, a stepped top, a tilted screen bank and a lit edge"""
    L = Local(x, z, yaw, y)
    w = width / 2
    L.box(material, -w, w, 0.08, 0.95, -0.45, 0.45, True, True)
    L.box("trim", -w + 0.05, w - 0.05, 0, 0.08, -0.4, 0.4)
    L.box("trim", -w - 0.04, w + 0.04, 0.95, 1.02, -0.5, 0.5)
    L.box("frame", -w + 0.1, w - 0.1, 1.02, 1.12, -0.2, 0.45)
    L.box("dark_glass", -w + 0.15, w - 0.15, 1.12, 1.62, -0.42, -0.3)
    L.glow(screen, -w + 0.25, w - 0.25, 1.2, 1.55, -0.3, -0.28)
    L.glow(screen, -w, w, 0.9, 0.93, 0.5, 0.52)
    if not low:
        L.box("frame", -0.1, 0.1, 1.62, 2.3, -0.4, -0.3)
        L.box("dark_glass", -0.7, 0.7, 2.0, 2.6, -0.44, -0.34)
        L.glow(screen, -0.6, 0.6, 2.08, 2.52, -0.34, -0.32)


def mod_station(x, z, yaw, kind, name):
    """An Outbreak modification station (CoopMod kind): a tall cabinet in its own colour, with a lit
    screen, breathing light bars down both sides and a ledge; its back stands against a wall. The game
    spins an emblem above it. Returns the interaction point and the emblem's position."""
    L = Local(x, z, yaw)
    glow_mat, pulse_mat = "station_%d" % kind, "station_pulse_%d" % kind
    L.box("steel_cool", -0.7, 0.7, 0.1, 2.3, -0.45, 0.35, True, True)
    L.box("trim", -0.75, 0.75, 0, 0.1, -0.5, 0.4)
    L.box("trim", -0.75, 0.75, 2.3, 2.4, -0.5, 0.4)
    L.box("dark_glass", -0.5, 0.5, 1.0, 1.85, 0.35, 0.4)
    L.glow(glow_mat, -0.42, 0.42, 1.08, 1.77, 0.4, 0.42)
    for sx in (-1, 1):
        L.glow(pulse_mat, sx * 0.68 - 0.04, sx * 0.68 + 0.04, 0.2, 2.2, 0.35, 0.4)
    L.box("frame", -0.55, 0.55, 0.85, 0.95, 0.35, 0.65)
    L.glow(glow_mat, -0.5, 0.5, 0.12, 0.16, 0.35, 0.37)
    L.sign(0, 3.5, -0.47, 0.26, LAMP, name, 2.6)
    L.clear(-1.1, 1.1, -0.5, 0.5)
    ix, iz = L.at(0, 1.7)
    hx, hz = L.at(0, 0)
    return (ix, L.y, iz), (hx, L.y + 2.8, hz)


def server_rack(x, z, yaw, width=0.9, height=2.4, lit="glow_white"):
    """A rack of servers: dark body, framed front, rows of status lights"""
    L = Local(x, z, yaw)
    w = width / 2
    L.box("server", -w, w, 0, height, -0.5, 0.5, True, True)
    L.box("trim", -w - 0.03, w + 0.03, height - 0.12, height + 0.04, -0.53, 0.53)
    L.box("frame", -w - 0.02, -w + 0.06, 0.05, height - 0.12, 0.5, 0.54)
    L.box("frame", w - 0.06, w + 0.02, 0.05, height - 0.12, 0.5, 0.54)
    for k in range(5):
        y = 0.35 + k * 0.4
        L.box("dark_glass", -w + 0.1, w - 0.1, y, y + 0.28, 0.5, 0.52)
        L.glow(lit if k % 2 == 0 else "glow_mint", -w + 0.14, -w + 0.14 + (0.25 if k % 3 else 0.45), y + 0.1, y + 0.16, 0.52, 0.53)


def server_row(x0, x1, z, yaw, lit="glow_white"):
    n = int((x1 - x0) / 0.95)
    for i in range(n):
        server_rack(x0 + 0.475 + i * 0.95, z, yaw, lit=lit)


def lockers(x, z, yaw, count=4, material="locker", label=None):
    """A bank of tall lockers against a wall (back at local z = 0)"""
    L = Local(x, z, yaw)
    w = count * 0.7
    L.clear(-w / 2 - 0.4, w / 2 + 0.4, -0.5, 0.7)
    L.box(material, -w / 2, w / 2, 0.15, 2.3, 0, 0.6, True, True)
    L.box("trim", -w / 2, w / 2, 0, 0.15, 0.02, 0.56)
    L.box("trim", -w / 2 - 0.03, w / 2 + 0.03, 2.3, 2.4, 0, 0.64)
    for i in range(count):
        u = -w / 2 + 0.7 * i
        L.box("trim", u + 0.68, u + 0.72, 0.2, 2.25, 0.6, 0.62)
        L.box("trim", u + 0.12, u + 0.56, 1.9, 1.98, 0.6, 0.62)
        L.box("trim", u + 0.12, u + 0.56, 1.7, 1.78, 0.6, 0.62)
        L.box("steel", u + 0.55, u + 0.6, 1.0, 1.3, 0.6, 0.64)
    if label:
        L.sign(0, 2.6, 0.05, 0.22, LAMP, label)


def lab_table(x, z, yaw, length=3.0, material="centre", equipment=True):
    """A lab bench (low cover) with instruments on top"""
    L = Local(x, z, yaw)
    h = length / 2
    L.box("frame", -h + 0.1, h - 0.1, 0, 0.9, -0.4, 0.4, True, True)
    L.box(material, -h, h, 0.9, 1.0, -0.55, 0.55, True, True)
    L.box("trim", -h + 0.2, h - 0.2, 0.0, 0.1, -0.35, 0.35)
    if equipment:
        L.box("steel", -h + 0.3, -h + 0.9, 1.0, 1.35, -0.3, 0.2)
        L.box("dark_glass", -h + 0.35, -h + 0.85, 1.12, 1.3, 0.2, 0.22)
        L.ngon("glass", 0.2, 0, 1.0, 1.4, 0.15, 8)
        L.ngon("glass", 0.6, 0.1, 1.0, 1.3, 0.12, 8)
        L.box("frame", h - 0.9, h - 0.3, 1.0, 1.08, -0.35, 0.35)
        L.box("frame", h - 0.65, h - 0.55, 1.08, 1.7, -0.05, 0.05)
        L.box("glow_teal", h - 0.85, h - 0.35, 1.7, 1.74, -0.1, 0.1)


def energy_cell(x, z, r=0.35, h=1.0, lit="glow_mint", y=0.0, solid=False):
    ngon("steel", x, z, y, y + h, r, 8, 22.5, solid, True)
    ngon(lit, x, z, y + h * 0.35, y + h * 0.65, r + 0.03, 8, 22.5)
    ngon("trim", x, z, y + h, y + h + 0.08, r * 0.7, 8, 22.5)


def tank(x, z, broken=False, lit="glow_teal", label=None):
    """A containment tank: plinth, glazed chamber with frame posts and bands, a mechanical crown and
    a feed pipe to the ceiling; broken ones have panes missing and glass on the floor"""
    a = 1.55
    ngon("frame", x, z, 0, 0.25, a + 0.45, 8, 0, True, True)
    ngon("tank", x, z, 0.25, 0.75, a + 0.3, 8, 0, True, True)
    ngon("trim", x, z, 0.75, 0.85, a + 0.35, 8)
    skip = (1, 2) if broken else ()
    ring("glass", x, z, 0.85, 3.45, a, 0.08, 8, 0, True, True, skip=skip)
    if broken:
        # The empty specimen column (solid: the broken panes let survivors in)
        ngon("trim", x, z, 0.85, 3.45, 0.45, 8, 0, True, True)
    else:
        # A glowing pool, and an infected drone drifting in it behind the glass
        ngon(lit, x, z, 0.85, 1.0, a - 0.1, 8)
        with kinetic("bob", "always", (x, 2.2, z), (0, 1, 0), 0.22, 0.16, (x * 37 + z * 11) % 360):
            drone_shell(x, 2.0, z, (x * 53 + z * 7) % 360, 1.0, "glow_red")
    for k in range(8):
        vx, vz = vertex(x, z, a + 0.02, 8, k)
        box("steel", vx - 0.1, vx + 0.1, 0.85, 3.45, vz - 0.1, vz + 0.1, False, True)
    ring("tank", x, z, 2.1, 2.25, a + 0.04, 0.12, 8, skip=skip)
    ngon("steel", x, z, 3.45, 4.0, a + 0.3, 8, 0, True, True)
    ngon(lit, x, z, 3.55, 3.65, a + 0.33, 8)
    ngon("tank", x, z, 4.0, 4.5, a - 0.25, 8, 0, False, True)
    ngon("frame", x, z, 4.5, 4.75, 0.6, 8)
    ngon("steel", x, z, 4.75, 5.95, 0.28, 8)
    ngon("trim", x, z, 5.5, 5.6, 0.36, 8)
    if broken:
        L = Local(x, z, 30)
        for i, (lx, lz, yw) in enumerate(((1.9, 0.6, 20), (2.4, -0.3, 75), (1.6, -1.2, 130), (2.9, 0.9, 45))):
            L.box("glass", lx - 0.35, lx + 0.35, 0, 0.05, lz - 0.2, lz + 0.2, yaw=yw)
        L.box("glow_red", 1.3, 2.6, 0, 0.012, -0.05, 0.05, yaw=25)
    if label:
        # On the crown's front face
        sign(x, 3.72, z - a - 0.33, 0, 0.22, LAMP, label, 2 * (a + 0.3) * math.tan(math.pi / 8) - 0.1)


def drone_shell(x, y, z, yaw=0.0, scale=1.0, lit="glow_white", broken=False):
    """A drone body: an octagonal hull, a lens, four arms with rotor rings (no collider)"""
    L = Local(x, z, yaw, y)
    s = scale
    L.ngon("hull", 0, 0, 0, 0.35 * s, 0.45 * s, 8)
    L.ngon("steel", 0, 0, 0.35 * s, 0.5 * s, 0.3 * s, 8)
    L.ngon("trim", 0, 0, -0.08 * s, 0, 0.32 * s, 8)
    L.box(lit, -0.12 * s, 0.12 * s, 0.1 * s, 0.25 * s, 0.4 * s, 0.47 * s)
    for k, ang in enumerate((45, 135, 225, 315)):
        if broken and k == 1:
            continue
        r = math.radians(ang)
        ax, az = math.sin(r) * 0.75 * s, math.cos(r) * 0.75 * s
        L.box("frame", ax / 2 - 0.05, ax / 2 + 0.05, 0.12 * s, 0.2 * s, az / 2 - 0.4 * s, az / 2 + 0.4 * s, yaw=ang)
        cx, cz = L.at(ax, az)
        ring("steel", cx, cz, y + 0.14 * s, y + 0.22 * s, 0.28 * s, 0.05 * s, 8)


def charging_rack(x, z, yaw, bays=3, lit="glow_white"):
    """Wall rack of charging cradles (back at local z = 0), drones hanging in them"""
    L = Local(x, z, yaw)
    w = bays * 1.6
    L.clear(-w / 2 - 0.4, w / 2 + 0.4, -0.5, 1.2)
    L.box("frame", -w / 2, w / 2, 0, 0.5, 0, 0.9, True, True)
    L.box("trim", -w / 2, w / 2, 0.5, 0.58, 0, 0.95)
    L.box("frame", -w / 2, w / 2, 3.3, 3.6, 0, 1.1, False, True)
    for i in range(bays + 1):
        u = -w / 2 + 1.6 * i
        L.box("steel", u - 0.1, u + 0.1, 0.5, 3.3, 0.05, 0.4, True, True)
    for i in range(bays):
        u = -w / 2 + 0.8 + 1.6 * i
        L.box("trim", u - 0.04, u + 0.04, 2.6, 3.3, 0.5, 0.58)
        L.glow(lit, u - 0.35, u + 0.35, 3.25, 3.3, 0.7, 1.0)
        cx, cz = L.at(u, 0.6)
        drone_shell(cx, 2.1, cz, yaw + 180, 0.85, "glow_mint" if i % 2 == 0 else lit)
        L.glow("glow_mint", u - 0.25, u + 0.25, 0.58, 0.62, 0.3, 0.6)


def robot_arm(x, z, yaw, mount=5.9, reach=2.2, drop=2.4, material="steel", claw=True, power=None, amount=35.0, phase=0.0):
    """A ceiling-mounted arm: turret, upper arm out, forearm down, a two-finger claw (no collider).
    power ("faulty", "powered" or "always"): it sweeps about its turret, amount degrees each way."""
    L = Local(x, z, yaw)
    L.ngon("frame", 0, 0, mount - 0.35, mount, 0.55, 8)
    with kinetic("swing" if power else None, power, (x, mount, z), (0, 1, 0), 0.09, amount, phase):
        L.ngon(material, 0, 0, mount - 0.9, mount - 0.35, 0.32, 8)
        L.box(material, -0.18, 0.18, mount - 1.25, mount - 0.85, -0.2, reach)
        L.box("hazard", -0.19, 0.19, mount - 1.1, mount - 1.0, 0.3, 0.6)
        L.ngon("frame", 0, reach, mount - 1.35, mount - 0.75, 0.28, 8)
        L.box(material, -0.14, 0.14, mount - 1.25 - drop, mount - 1.25, reach - 0.14, reach + 0.14)
        L.ngon("trim", 0, reach, mount - 1.4 - drop, mount - 1.25 - drop, 0.22, 8)
        if claw:
            for s in (-1, 1):
                L.box("frame", s * 0.12 - 0.04, s * 0.12 + 0.04, mount - 1.85 - drop, mount - 1.4 - drop, reach - 0.06, reach + 0.06)
                L.box("frame", s * 0.08 - 0.04, s * 0.08 + 0.04, mount - 1.95 - drop, mount - 1.8 - drop, reach - 0.06, reach + 0.06)


def floor_arm(x, z, yaw, reach=1.8, material="steel", y=0.0):
    """A floor-standing assembly arm: a solid base with the arm reaching over a workpiece"""
    L = Local(x, z, yaw, y)
    L.ngon("frame", 0, 0, 0, 0.3, 0.6, 8, 0, True, True)
    L.ngon(material, 0, 0, 0.3, 1.6, 0.3, 8, 0, True, True)
    L.ngon("frame", 0, 0, 1.5, 1.9, 0.38, 8)
    L.box(material, -0.15, 0.15, 1.7, 2.0, 0, reach, True, True)
    L.ngon("frame", 0, reach, 1.6, 2.05, 0.2, 8, 0, True, True)
    L.box(material, -0.1, 0.1, 1.1, 1.7, reach - 0.1, reach + 0.1, True, True)
    L.box("hazard", -0.11, 0.11, 1.45, 1.55, reach - 0.11, reach + 0.11)
    for s in (-1, 1):
        L.box("trim", s * 0.1 - 0.03, s * 0.1 + 0.03, 0.85, 1.12, reach - 0.04, reach + 0.04)


def sign_post(x, z, yaw, text, lit="glow_warm", colour=None, width=2.6):
    """A free-standing sign on two posts, readable from both sides (front: local +z)"""
    L = Local(x, z, yaw)
    for s in (-1, 1):
        L.box("frame", s * width / 2 - 0.07, s * width / 2 + 0.07, 0, 2.3, -0.07, 0.07, True, True)
        L.box("trim", s * width / 2 - 0.14, s * width / 2 + 0.14, 0, 0.12, -0.14, 0.14)
    L.box("trim", -width / 2, width / 2, 1.6, 2.24, -0.05, 0.05, False, True)
    for side in (1, -1):
        F = Local(x, z, yaw + (0 if side > 0 else 180))
        F.box("dark_glass", -width / 2 + 0.08, width / 2 - 0.08, 1.66, 2.18, 0.05, 0.06)
        F.glow(lit, -width / 2 + 0.1, width / 2 - 0.1, 1.66, 1.7, 0.06, 0.07)
        F.sign(0, 1.95, 0.08, 0.24, colour or WARM, text, width - 0.3)


def warning_panel(x, z, yaw, y=2.9, text="UNAUTHORIZED ACCESS", lit="glow_red", width=2.6, colour=None):
    """A wall panel (back at local z = 0) with a lit bar and a short message"""
    L = Local(x, z, yaw, y)
    L.clear(-width / 2 - 0.4, width / 2 + 0.4, -0.5, 0.3)
    L.box("trim", -width / 2, width / 2, 0, 0.9, 0, 0.06)
    L.box("dark_glass", -width / 2 + 0.08, width / 2 - 0.08, 0.08, 0.82, 0.06, 0.08)
    L.glow(lit, -width / 2 + 0.12, width / 2 - 0.12, 0.12, 0.2, 0.08, 0.1)
    L.sign(0, 0.52, 0.1, 0.26, colour or (RED_TEXT if lit == "glow_red" else LAMP), text, width - 0.3)


def vent(x, z, yaw, y=3.2, w=2.4, h=1.6, fan=None):
    """A wall ventilation unit with louvres (back at local z = 0); fan (a kinetic power): an exhaust
    fan turning in a dark throat instead"""
    L = Local(x, z, yaw, y)
    L.clear(-w / 2 - 0.4, w / 2 + 0.4, -0.5, 0.5)
    L.box("frame", -w / 2, w / 2, 0, h, 0, 0.35, False, True)
    L.box("trim", -w / 2 + 0.12, w / 2 - 0.12, 0.12, h - 0.12, 0.35, 0.37)
    if fan:
        r = min(w, h) / 2 - 0.15
        L.box("scorch", -r, r, h / 2 - r, h / 2 + r, 0.37, 0.39)
        hx, hz = L.at(0, 0.45)
        axis = (math.sin(math.radians(yaw)), 0, math.cos(math.radians(yaw)))
        with kinetic("spin", fan, (hx, y + h / 2, hz), axis, 0.8):
            L.ngon("steel", 0, 0.45, h / 2 - 0.12, h / 2 + 0.12, 0.12, 8)
            L.box("steel", -r, r, h / 2 - 0.09, h / 2 + 0.09, 0.42, 0.48)
            L.box("steel", -0.09, 0.09, h / 2 - r, h / 2 + r, 0.42, 0.48)
        for yy in (h / 2 - 0.03, h / 2 + 0.03):
            L.box("frame", -w / 2 + 0.14, w / 2 - 0.14, yy - 0.02, yy + 0.02, 0.52, 0.55)
        return
    n = int(h / 0.22)
    for k in range(n - 1):
        yy = 0.2 + k * 0.22
        L.box("steel", -w / 2 + 0.14, w / 2 - 0.14, yy, yy + 0.07, 0.37, 0.45)


def ceiling_fan(x, z, y, r=1.3, power="powered", speed=0.6, material="steel"):
    """A fan hanging from a ceiling at y: rod and motor fixed, four blades turning about y"""
    ngon("frame", x, z, y - 0.6, y, 0.06, 8)
    ngon(material, x, z, y - 0.8, y - 0.6, 0.22, 8)
    with kinetic("spin", power, (x, y - 0.85, z), (0, 1, 0), speed):
        ngon("trim", x, z, y - 0.9, y - 0.8, 0.16, 8)
        for yaw in (0, 90):
            kit.obox(material, x, y - 0.86, z, 0.28, 0.04, 2 * r, yaw + 12)


def beacon(x, z, y, lit="glow_warm", power="always", speed=0.5, base="frame"):
    """A rotating warning beacon: a squat base and a lit bar sweeping round on it"""
    ngon(base, x, z, y, y + 0.12, 0.22, 8)
    ngon("dark_glass", x, z, y + 0.12, y + 0.42, 0.16, 8)
    with kinetic("spin", power, (x, y, z), (0, 1, 0), speed):
        kit.obox(lit, x, y + 0.27, z, 0.06, 0.18, 0.36, 0)
        kit.obox(lit, x, y + 0.27, z, 0.3, 0.12, 0.05, 0)


def abandoned_cap(x, z, yaw, colour="hazard", y=0.0):
    """A survivor's cap left on the floor: a low crown and a brim (no collider)"""
    L = Local(x, z, yaw, y)
    L.ngon(colour, 0, 0, 0, 0.13, 0.15, 8)
    L.ngon("trim", 0, 0, 0.13, 0.15, 0.06, 8)
    L.box(colour, -0.13, 0.13, 0, 0.025, 0.08, 0.3)


WALL_GAP = 0.05  # scratched_warning's callers place the panel's back this far off the wall


def scratched_warning(x, z, yaw, y=2.4, text="QUARANTINE  -  DO NOT OPEN", lit="glow_red", width=2.8, colour=None):
    """A warning panel clawed at: three stepped scratches gouged across it and the wall below"""
    warning_panel(x, z, yaw, y, text, lit, width, colour)
    L = Local(x, z, yaw, y)
    for k in range(3):
        u = -0.5 + 0.35 * k
        for i in range(6):
            yy = 0.75 - 0.24 * i
            lx = u + 0.11 * i
            if yy - 0.13 >= 0.08:
                # Gouged into the panel's glass face
                L.box("scorch", lx - 0.08, lx + 0.08, yy - 0.13, yy, 0.08, 0.095)
            else:
                # Below the panel: on the wall itself (callers stand the panel WALL_GAP off it)
                top = min(yy, -0.01)
                L.box("scorch", lx - 0.08, lx + 0.08, top - 0.13, top, -WALL_GAP, -WALL_GAP + 0.015)


def floating_debris(cx, cz, y, radius, count=9, power="always", speed=0.012, seed=0, material="steel"):
    """Wreckage drifting round a point: chunks at different heights orbiting slowly about y"""
    with kinetic("spin", power, (cx, y, cz), (0, 1, 0), speed, 0, seed * 40):
        for i in range(count):
            a = math.radians(i * 360.0 / count + seed * 17)
            r = radius * (0.75 + 0.25 * ((i * 7 + seed) % 5) / 4.0)
            s = 0.25 + ((i * 3 + seed) % 4) * 0.12
            px, pz = cx + r * math.cos(a), cz + r * math.sin(a)
            py = y + ((i * 5 + seed) % 7 - 3) * 0.35
            kit.obox(material if i % 3 else "trim", px, py, pz, s * 1.4, s * 0.6, s, (i * 47 + seed * 13) % 180)
            if i % 4 == 0:
                kit.obox("glow_red", px, py + s * 0.32, pz, s * 0.3, 0.04, s * 0.3, 0)


def solar_array(x, z, yaw, cols=4, rows=2):
    """A field frame of solar panels on posts, low over the regolith (no colliders)"""
    L = Local(x, z, yaw)
    pw, pd = 1.9, 1.2
    w, d = cols * (pw + 0.15), rows * (pd + 0.15)
    for sx in (-w / 2 + 0.3, w / 2 - 0.3):
        for sz in (-d / 2 + 0.3, d / 2 - 0.3):
            L.box("frame", sx - 0.06, sx + 0.06, 0, 1.05, sz - 0.06, sz + 0.06, False, True)
    L.box("frame", -w / 2, w / 2, 1.05, 1.12, -d / 2, d / 2, False, True)
    for i in range(cols):
        for j in range(rows):
            px = -w / 2 + (i + 0.5) * (pw + 0.15)
            pz = -d / 2 + (j + 0.5) * (pd + 0.15)
            L.box("solar", px - pw / 2, px + pw / 2, 1.12, 1.17, pz - pd / 2, pz + pd / 2)
            L.box("glow_teal", px - 0.02, px + 0.02, 1.17, 1.175, pz - pd / 2 + 0.05, pz + pd / 2 - 0.05)


def comms_mast(x, z, height=12.0):
    """A lattice mast with a dish near the top and a beacon on it"""
    for k in range(3):
        a = math.radians(90 + 120 * k)
        px, pz = x + 0.45 * math.cos(a), z + 0.45 * math.sin(a)
        ngon("steel", px, pz, 0, height, 0.06, 8)
    for y in range(1, int(height), 2):
        ngon("frame", x, z, y - 0.05, y + 0.05, 0.55, 8)
    ngon("trim", x, z, 0, 0.3, 1.0, 8, 0, True, True)
    L = Local(x, z, 210, height - 2.5)
    L.box("frame", -0.1, 0.1, -0.1, 0.1, 0, 0.9)
    for r, t in ((1.3, 0.5), (1.0, 0.75), (0.6, 0.95)):
        L.box("hull", -r, r, -r, r, t, t + 0.12)
    L.box("frame", -0.05, 0.05, -0.05, 0.05, 0.95, 2.0)
    beacon(x, z, height, "glow_red", speed=0.3)


def rock(x, z, size=1.0, seed=0):
    """A lunar boulder: a few overlapping turned blocks"""
    for i in range(3):
        a = math.radians(seed * 47 + i * 120)
        s = size * (0.9 - 0.2 * i)
        kit.obox("regolith_dark", x + 0.3 * size * math.cos(a), s * 0.32, z + 0.3 * size * math.sin(a),
                 s * 1.3, s * 0.65, s, (seed * 31 + i * 57) % 180, False, True)


def growth(stage, x, z, size=1.0, y=0.0, seed=0, lit="corruption_glow", flesh="corruption"):
    """The infection spreading across a floor: shown from infection stage 1..3 (door visuals -10..-12),
    flat creeping blobs, a few spines and glowing pustules (no collider)"""
    door = -9 - stage
    L = Local(x, z, seed * 37 % 360, y)

    def put(material, lx, lz, w, h, d, ly=0.0, turn=0.0):
        px, pz = L.at(lx, lz)
        kit.state_obox(door, "open", material, px, y + ly + h / 2, pz, w, h, d, L.yaw + turn)
    for i in range(5):
        a = math.radians(i * 72 + seed * 29)
        r = size * (0.25 + 0.15 * ((i + seed) % 3))
        w = size * (0.7 + 0.12 * ((i * 3 + seed) % 4))
        put(flesh, r * math.cos(a), r * math.sin(a), w, 0.04 + 0.015 * (i % 2), w * 0.7, 0.004, i * 23)
    for i in range(3):
        a = math.radians(i * 120 + seed * 53 + 40)
        r = size * 0.45
        put(flesh, r * math.cos(a), r * math.sin(a), 0.12 * size, 0.5 * size + 0.15 * i, 0.12 * size, 0.0, i * 31)
        put(lit, r * 0.6 * math.cos(a + 1.1), r * 0.6 * math.sin(a + 1.1), 0.16 * size, 0.09, 0.16 * size, 0.04, i * 17)


def debris(x, z, seed=0, material="steel", count=5, spread=1.2):
    """Flat scattered parts on the floor (no collider)"""
    for i in range(count):
        a = (seed * 37 + i * 71) % 360
        r = spread * (0.3 + ((seed * 13 + i * 29) % 10) / 14.0)
        px, pz = x + r * math.cos(math.radians(a)), z + r * math.sin(math.radians(a))
        s = 0.2 + ((seed + i * 7) % 5) * 0.08
        m = material if i % 3 else "trim"
        Local(px, pz, a * 1.7).box(m, -s, s, 0, 0.06 + (i % 2) * 0.06, -s * 0.6, s * 0.6)


def scorch(x0, x1, y0, y1, z0, z1):
    """A burn mark on a wall: a dark patch with a darker core"""
    deco("scorch", x0, x1, y0, y1, z0, z1)


def bay(x, z, yaw, kind, door, y=0.0, label=None):
    """An infected entrance against a wall (its back at local z = 0, open along +z): fins, a header
    and a roof round a 3.2 m wide, 2.6 m deep recess, dressed by kind ("chamber": a broken
    containment chamber, "hatch": a maintenance tunnel, "dock": a drone deployment bay, "airlock",
    "cargo": a cargo transfer opening). The spawn point stands inside."""
    L = Local(x, z, yaw, y)
    w, d = 1.6, 2.6
    L.clear(-w - 0.9, w + 0.9, -0.5, d)
    for s in (-1, 1):
        L.box("frame", s * w, s * (w + 0.5), 0, 4.2, 0, d, True, True)
        L.box("trim", s * (w - 0.02), s * (w + 0.52), 0, 0.3, d - 0.1, d + 0.06)
    L.box("frame", -w - 0.5, w + 0.5, 3.6, 4.2, d - 0.5, d, True, True)
    L.box("ceiling", -w, w, 4.0, 4.2, 0, d - 0.5)
    L.box("trim", -w, w, 0.0, 3.6, 0, 0.12)
    L.box("bay_floor", -w, w, 0, 0.015, 0, d)
    stripes_local(L, -w, w, d - 0.35, d, 0.018)
    if kind == "chamber":
        L.box("glass", -w, -w + 0.5, 0.3, 3.6, d - 0.25, d - 0.15, True)
        L.box("glass", w - 0.3, w, 0.3, 1.4, d - 0.25, d - 0.15, True)
        L.box("glass", w - 0.9, w - 0.3, 0, 0.05, d + 0.3, d + 0.8, yaw=30)
        L.box("glass", -0.4, 0.3, 0, 0.05, d + 0.6, d + 1.0, yaw=-20)
        L.glow("glow_red", -w + 0.2, w - 0.2, 3.2, 3.3, 0.12, 0.16)
        L.box("tank", -w + 0.1, w - 0.1, 0, 0.25, 0.15, 1.0)
    elif kind == "hatch":
        L.box("dark_glass", -w + 0.25, w - 0.25, 0.3, 3.0, 0.12, 0.14)
        L.box("frame", -w + 0.15, w - 0.15, 3.0, 3.2, 0.12, 0.3)
        for s in (-1, 1):
            for k in range(6):
                L.box("hazard" if k % 2 == 0 else "trim", s * w, s * (w + 0.5), 0.4 + k * 0.5, 0.9 + k * 0.5, d, d + 0.03)
        L.glow("glow_warm", -0.4, 0.4, 3.5, 3.6, d - 0.52, d - 0.5)  # under the header
    elif kind == "dock":
        L.box("frame", -w, w, 2.9, 3.05, 0.1, 1.1)
        L.box("steel", -0.08, 0.08, 2.6, 2.9, 0.5, 0.7)
        cx, cz = L.at(0, 0.6)
        drone_shell(cx, y + 2.3, cz, yaw + 180, 0.8, "glow_red", broken=True)
        L.glow("glow_mint", -w + 0.2, w - 0.2, 3.3, 3.35, 0.12, 0.16)
        L.box("steel", -w + 0.05, -w + 0.3, 0.3, 2.6, 0.12, 0.4, True, True)
    elif kind == "airlock":
        L.box("blast", -w, w, 3.0, 3.6, d - 0.6, d - 0.1)
        for s in (-1, 1):
            L.box("steel", s * (w + 0.1) - 0.15, s * (w + 0.1) + 0.15, 4.2, 5.0, d - 0.3, d)
            L.box("hazard", s * w - 0.04, s * w + 0.04, 0.3, 3.6, d - 0.45, d - 0.05)
        L.glow("glow_red", -0.5, 0.5, 3.7, 3.85, d + 0.0, d + 0.04)
    elif kind == "cargo":
        L.box("crate", -w + 0.1, -w + 1.0, 0, 0.9, 0.2, 1.1, True, True)
        L.box("trim", -w + 0.05, -w + 1.05, 0.9, 0.98, 0.15, 1.15)
        L.box("frame", -w, w, 3.1, 3.3, 0.1, 0.4)
        L.glow("glow_warm", -w + 0.2, w - 0.2, 3.32, 3.38, 0.2, 0.3)
    if label:
        L.sign(0, 4.55, d + 0.04, 0.26, RED_TEXT, label, 2 * w + 0.8)
    sx, sz = L.at(0.35 if kind == "cargo" else 0, 1.6 if kind != "cargo" else 1.75)
    infected.append((sx, y + SPAWN_LIFT, sz, door))


def stripes_local(L, a0, a1, b0, b1, y):
    count = max(1, int(round((a1 - a0) / 0.4)))
    for i in range(count):
        u0 = a0 + (a1 - a0) * i / count
        L.box("hazard" if i % 2 == 0 else "trim", u0, u0 + (a1 - a0) / count, y - 0.012, y, b0, b1)

