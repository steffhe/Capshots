# Draws Assets/Textures/Bullethole.png: a scorched shot mark (a black hole with a soft, irregular
# lip, a dark heat-scorched ring, grey soot fading out and faint streaks), transparent at its edges.
# Usage: python3 Tools/Bullethole/generate.py Assets/Textures/Bullethole.png   (needs Pillow)
import math, random, sys
from PIL import Image
random.seed(7)
N = 200
c = (N - 1) / 2
# Irregular edge: a few low-frequency sine terms round the circle
terms = [(random.uniform(0.02, 0.05), k, random.uniform(0, 6.28)) for k in (3, 5, 7, 11)]
def edge(a):
    return 1 + sum(amp * math.sin(k * a + ph) for amp, k, ph in terms)
# Scorch streaks: angle, length (of radius), width (radians)
streaks = [(random.uniform(0, 6.28), random.uniform(0.9, 1.05), random.uniform(0.06, 0.12)) for _ in range(8)]
img = Image.new("RGBA", (N, N))
px = img.load()
R = c * 0.96
for y in range(N):
    for x in range(N):
        dx, dy = x - c, y - c
        r = math.hypot(dx, dy) / R
        a = math.atan2(dy, dx)
        e = edge(a)
        rr = r / e
        # Soot halo: fades out towards the edge
        soot = max(0.0, 1 - (rr / 0.9)) ** 1.1
        # Streaks reach further out than the halo
        streak = 0.0
        for sa, length, width in streaks:
            d = abs((a - sa + math.pi) % (2 * math.pi) - math.pi)
            if d < width:
                along = max(0.0, 1 - rr / length)
                streak = max(streak, (1 - d / width) ** 2 * along ** 1.2 * 0.75)
        alpha = max(soot * 0.95, streak)
        # Hole: solid near-black middle with a soft lip
        hole = min(1.0, max(0.0, (0.34 - rr) / 0.06))
        alpha = max(alpha, hole)
        # Colour: black hole, a thin hot-brown scorched lip round it, grey-brown soot outside
        lip = math.exp(-((rr - 0.41) / 0.07) ** 2)
        col = (
            22 * (1 - hole) + 38 * lip * (1 - hole),
            20 * (1 - hole) + 10 * lip * (1 - hole),
            19 * (1 - hole) + 2 * lip * (1 - hole),
        )
        # Grain so it isn't a perfect gradient
        n = random.uniform(0.85, 1.0)
        alpha = max(0.0, min(1.0, alpha * (n if hole < 1 else 1)))
        # Fully transparent at the texture's edge
        alpha *= min(1.0, max(0.0, (1 - r) / 0.08))
        px[x, y] = (int(col[0]), int(col[1]), int(col[2]), int(round(alpha * 255)))
img.save(sys.argv[1])
