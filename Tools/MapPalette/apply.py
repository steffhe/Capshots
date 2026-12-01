"""Applies the map palette (palette.py, docs/gameplay/maps.md "Map style") to the stages built from
saved assets rather than a generator:

- Test Site 07: copies the colours in Assets/Editor/TestSite07/Kit.cs into its saved materials,
  so they match without rebuilding the kit in Unity.
- Proving Ground (Map 2) and the shared prototype/grid materials: sets their colours below.
- The SimplePoly town texture (Downtown, Proving Ground, Test Site 07 props and the menu scenery):
  remaps every swatch from the untouched original in source/ toward the palette.

Run from anywhere: python3 Tools/MapPalette/apply.py. It only rewrites colour lines and the texture,
so it can be run again after changing the palette. Needs Pillow for the texture.
"""
import colorsys
import os
import re
import sys

import palette as P

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
KIT = os.path.join(ROOT, "Assets", "Editor", "TestSite07", "Kit.cs")
KIT_MATERIALS = os.path.join(ROOT, "Assets", "Prefabs", "Test Site 07", "Materials")
TOWN_SOURCE = os.path.join(HERE, "source", "sptp_Main_Texture.png")
TOWN_TEXTURE = os.path.join(ROOT, "Assets", "SimplePoly - Town Pack", "Textures", "sptp_Main_Texture.png")

STARTER = "Assets/StarterAssets/Environment/Art/Materials/"
# path: (base colour hex, alpha). Textured materials multiply their texture by it.
MATERIALS = {
    "Assets/Materials/Concrete.mat": (P.HAZE, 1.0),
    "Assets/Materials/Concrete 1.mat": (P.LIGHT, 1.0),
    # Proving Ground's see-through barriers: glass, not the "you" cyan
    "Assets/Materials/Transparent 2.mat": (P.GLASS, 0.3),
    STARTER + "Blue_Mat.mat": (P.NAVY, 1.0),
    STARTER + "GreyBlue_Mat.mat": (P.STEEL, 1.0),
    STARTER + "GridWhite_01_Mat.mat": (P.HAZE, 1.0),
    STARTER + "GridBlue_01_Mat.mat": (P.MIST, 1.0),
    # Was a saturated orange, the opponent colour: the grid's own accent becomes ochre
    STARTER + "GridOrange_01_Mat.mat": (P.OCHRE, 1.0),
}


def num(v):
    return ("%.4f" % v).rstrip("0").rstrip(".") or "0"


def set_colour(text, prop, r, g, b, a):
    line = "    - %s: {r: %s, g: %s, b: %s, a: %s}" % (prop, num(r), num(g), num(b), num(a))
    new, n = re.subn(r"^    - %s: \{[^}]*\}" % prop, line, text, flags=re.M)
    return new, n


def patch(path, base, alpha, emission=None):
    with open(path, encoding="utf-8", newline="") as fh:
        text = fh.read()
    r, g, b = base
    text, n1 = set_colour(text, "_BaseColor", r, g, b, alpha)
    text, n2 = set_colour(text, "_Color", r, g, b, alpha)
    if emission is not None:
        text, _ = set_colour(text, "_EmissionColor", *emission)
    if n1 + n2 == 0:
        print("PROBLEM: no colour in " + os.path.relpath(path, ROOT))
        return False
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)
    return True


def kit_specs():
    """(name, rgb, emission rgba or None, alpha) from Kit.cs's Specs table."""
    f = r"([\d.]+)f"
    colour = r"C\(%s, %s, %s\)" % (f, f, f)
    spec = re.compile(r'\("(\w+)",\s*%s, [\d.]+f, [\d.]+f, (Color\.black|%s \* %s), %s\)' % (colour, colour, f, f))
    with open(KIT, encoding="utf-8") as fh:
        for m in spec.finditer(fh.read()):
            g = m.groups()
            rgb = tuple(float(x) for x in g[1:4])
            emission = None
            if g[4] != "Color.black":
                k = float(g[8])
                emission = tuple(float(x) * k for x in g[5:8]) + (k,)
            yield g[0], rgb, emission, float(g[9])


def town_colour(r, g, b):
    """One swatch of the town texture, moved onto the palette's terms: neutrals cool and navy-tinted,
    colours muted (warm oranges most, so they don't read as the opponent colour), no pure black or
    white."""
    h, l, s = colorsys.rgb_to_hls(r / 255.0, g / 255.0, b / 255.0)
    l = 0.1 + 0.82 * l
    if s < 0.12:
        h, s = 212 / 360.0, 0.14 if l < 0.85 else 0.1
    else:
        warm = 15 / 360.0 <= h <= 50 / 360.0
        s *= 0.45 if warm and s > 0.5 else 0.62
        # Pull hues a little toward the palette's navy
        h = h + (212 / 360.0 - h) * 0.08
    return tuple(int(round(c * 255)) for c in colorsys.hls_to_rgb(h, l, s))


def recolour_town():
    try:
        from PIL import Image
    except ImportError:
        print("PROBLEM: Pillow is needed for the town texture (pip install pillow)")
        return False
    image = Image.open(TOWN_SOURCE).convert("RGBA")
    cache = {}
    pixels = image.load()
    width, height = image.size
    for y in range(height):
        for x in range(width):
            r, g, b, a = pixels[x, y]
            key = (r, g, b)
            if key not in cache:
                cache[key] = town_colour(r, g, b)
            pixels[x, y] = cache[key] + (a,)
    image.save(TOWN_TEXTURE, optimize=True)
    return True


def main():
    ok = True
    count = 0
    for name, rgb, emission, alpha in kit_specs():
        path = os.path.join(KIT_MATERIALS, name + ".mat")
        if not os.path.exists(path):
            print("PROBLEM: no material " + os.path.relpath(path, ROOT))
            ok = False
            continue
        ok &= patch(path, rgb, alpha, emission)
        count += 1
    print("Test Site 07: %d materials from Kit.cs" % count)
    for rel, (hex_colour, alpha) in MATERIALS.items():
        ok &= patch(os.path.join(ROOT, rel), P.rgb(hex_colour), alpha)
    print("Shared materials: %d" % len(MATERIALS))
    if recolour_town():
        print("Wrote " + os.path.relpath(TOWN_TEXTURE, ROOT))
    else:
        ok = False
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
