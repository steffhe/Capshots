import math, clips
from measure import metrics, db
ref = None
items = [
 ("sniper", clips.sniper(), 0.16, 0.0),
 ("shotgun", clips.shotgun(), 0.16*1.3, -1.5),
 ("pistol", clips.pistol(), 0.16*0.71, -3.5),
 ("machinegun", clips.machinegun(), 0.16*0.77, -6.0),
 ("mag out", clips.mag_out(), 0.027, -13.5),
 ("mag in", clips.mag_in(), 0.027*1.1, -13.5),
 ("landing", clips.landing(), 0.06, -14.0),
 ("hover sprint", clips.hover_loop(), 0.04*1.21, -18.0),
 ("hover walk", clips.hover_loop(), 0.04*0.76, -22.0),
 ("fb kill", clips.fb_kill(), 0.179*0.6, -7.0),
 ("fb hit", clips.fb_hit(), 0.234*0.6, -10.5),
]
rows = []
for name, x, vol, target in items:
    m = metrics(x, loop=name.startswith("hover"))
    rows.append((name, {k: v + db(vol) for k, v in m.items()}, target))
for key in ("rms", "max50", "max125", "max400"):
    r0 = rows[0][1][key]
    errs = []
    s = f"{key:7s}"
    for name, m, target in rows:
        rel = m[key] - r0; errs.append(rel - target); s += f" {name}:{rel:+.1f}({target:+.0f})"
    print(s); print("   mean abs err (players only):", round(sum(abs(e) for e in errs[:9])/9, 2))
