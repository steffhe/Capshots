# The Capshots map palette: one set of colours every stage is built from, derived from the UI
# palette in docs/gameplay/ui-audio-visuals.md. The rules and roles are in docs/gameplay/maps.md
# ("Map style"). Colours are sRGB hex, as entered in a material.
#
# Used by Tools/PrototypeMap/generate.py, Tools/OfficeMap/generate.py and Tools/MapPalette/apply.py. Test Site 07's kit
# (Assets/Editor/TestSite07/Kit.cs) holds the same values in C#; keep them in step.

# Neutrals: cool, navy-tinted greys from the UI's Backdrop / Surface / Border / Muted / Text ramp.
# Most of every map is these.
INK = "#1E2835"      # darkest: trim, dark metal, window voids
DEEP = "#2F3C4C"     # map edges, asphalt, deep shadow surfaces
SLATE = "#4A5869"    # dark floors, roofs
STEEL = "#6C7A8B"    # floors, metal, cover
MIST = "#98A5B4"     # cover, concrete, fences
HAZE = "#C3CCD6"     # walls and large vertical surfaces
LIGHT = "#E3E8EE"    # landmarks, paint, white surfaces

# Earth: natural materials, pulled toward the neutrals so they sit with them
SAND = "#C9B897"
SAND_DARK = "#AE9C7C"
CLAY = "#A9806A"     # mesa rock, terracotta roofs
BRICK = "#94604F"
BONE = "#D6D2C8"     # warm off-white render
MOSS = "#74866A"     # grass
LEAF = "#6B7F58"
LEAF_DARK = "#4F6347"
PINE = "#3F5A4A"
WOOD = "#8C7360"
BARK = "#5F4E43"
BURLAP = "#A89A7E"

# Accents: buildings and props that give a district its identity. Muted; never as saturated as a
# player, a cap or an effect.
TEAL = "#6FA6A4"     # muted relative of the UI's mint
ROSE = "#B8726B"
OCHRE = "#CDAE6E"
NAVY = "#3E5A80"
GLASS = "#B8D3E0"

# Team sides: large surfaces marking a team's half (muted), and their light strips (full strength,
# the team colours of Manager.Teams: blue #4D99FF, red #FF594D)
SIDE_BLUE = "#4F76A8"
SIDE_RED = "#A85650"
GLOW_BLUE = "#4D99FF"
GLOW_RED = "#FF594D"

# Emissive
LAMP = "#F4F8FC"         # the UI's text white: light panels and strips
LAMP_WARM = "#FFE6B8"    # streetlights and dials, sparingly
NEON_MINT = "#75DFCA"    # the UI's mint
NEON_ROSE = "#F08CA0"


def rgb(hex_colour):
    """(r, g, b) floats 0-1 from '#RRGGBB'."""
    h = hex_colour.lstrip("#")
    return tuple(round(int(h[i:i + 2], 16) / 255.0, 3) for i in (0, 2, 4))
