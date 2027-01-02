using Pattern = SurfacePatterns.Pattern;

// The drone skins: stable IDs (saved in the profile, sent to the lobby and the match; append only),
// names, unlock levels and how each one looks. A skin only changes the drone's shell and its metal
// trim; the glowing parts and the coloured skirt keep the player's (or team's) colour, and team modes
// still tint the shell, so players stay readable. Zero (Ceramic) is the default and covers older saves.
// Pure data, no scene access; SurfacePatterns draws the patterns and DroneBody turns a look into materials on every machine.
public static class DroneSkins
{
    public const int BlackIce = 12;

    public struct Look
    {
        public int ShellRgb;
        public float ShellSmoothness, ShellMetallic;
        public int TrimRgb;
        public float TrimSmoothness, TrimMetallic;
        public SurfacePatterns.Pattern Pattern;
        // The pattern's colours as they look on the untinted shell: the main ink and a second one
        // (camo's mid tone, pinstripes, flame edges); 0 is a darker shade of the shell
        public int InkRgb, Ink2Rgb;
        // Pattern repeats once round the shell, and as many over the same distance up it
        public float Tiling;
        // Picks another layout of the same pattern
        public int Seed;
        // Drawn on the guns' studio shader with the inks laid over the shell instead of multiplied into it, so they can be
        // brighter than it and keep their colour under a team tint: gold lines, glowing cracks
        public bool Cover;
        // With Cover: how metallic the inks are, how much they glow, and how strongly the shell turns violet to cyan with the view
        public float InkMetal, InkGlow, Film;
    }

    private static readonly string[] Names = { "Ceramic", "Graphite", "Carbon", "Camo", "Chrome", "Hexplate", "Racer", "Royal", "Obsidian", "Afterburn", "Arctic", "Supernova", "Black Ice", "Kintsugi" };
    private static readonly int[] Levels = { 0, 3, 8, 14, 22, 30, 38, 42, 50, 12, 33, 24, 36, 46 };

    private static readonly Look[] Looks =
    {
        // Ceramic: glazed off-white shell, polished dark metal trim
        new Look { ShellRgb = 0xEDF0F5, ShellSmoothness = 0.9f, TrimRgb = 0x383D47, TrimSmoothness = 0.72f, TrimMetallic = 0.95f },
        // Graphite: soft-touch charcoal with a map's height lines drawn on it, satin gunmetal trim
        new Look { ShellRgb = 0x6E7582, ShellSmoothness = 0.42f, TrimRgb = 0x8A93A2, TrimSmoothness = 0.74f, TrimMetallic = 0.95f, Pattern = Pattern.Contours, Tiling = 1f, Seed = 3, InkRgb = 0x1A1C21, Ink2Rgb = 0x494E59 },
        // Carbon: clear-coated broad 2x2 twill weave, bright steel trim
        new Look { ShellRgb = 0x5B616C, ShellSmoothness = 0.9f, TrimRgb = 0xC4CAD3, TrimSmoothness = 0.88f, TrimMetallic = 1f, Pattern = Pattern.Carbon, Tiling = 4f, InkRgb = 0x15181D },
        // Camo: sand, olive and dark olive splinter plates, olive drab trim
        new Look { ShellRgb = 0xD3CCAE, ShellSmoothness = 0.36f, TrimRgb = 0x58603F, TrimSmoothness = 0.55f, TrimMetallic = 0.7f, Pattern = Pattern.Camo, Tiling = 1f, Seed = 1, InkRgb = 0x434B2E, Ink2Rgb = 0x868C59 },
        // Chrome: polished chrome shell, black chrome trim
        new Look { ShellRgb = 0xE2E6EC, ShellSmoothness = 0.9f, ShellMetallic = 1f, TrimRgb = 0x3A3E46, TrimSmoothness = 0.88f, TrimMetallic = 1f },
        // Hexplate: slate hexagons, solid at the tip and scattering up over white ceramic, titanium trim
        new Look { ShellRgb = 0xF1F3F6, ShellSmoothness = 0.82f, TrimRgb = 0xA3AAB5, TrimSmoothness = 0.84f, TrimMetallic = 1f, Pattern = Pattern.Hex, Tiling = 1f, InkRgb = 0x4A5464, Ink2Rgb = 0xB9C3D0 },
        // Racer: gloss white, an off-centre graphite stripe with a red pinstripe, chequers and a number 7, black chrome trim
        new Look { ShellRgb = 0xF4F5F7, ShellSmoothness = 0.9f, TrimRgb = 0x363A42, TrimSmoothness = 0.9f, TrimMetallic = 1f, Pattern = Pattern.Stripes, Tiling = 1f, InkRgb = 0x24272D, Ink2Rgb = 0xD8362E },
        // Royal: warm pearl shell dressed in gold like a jeweller's egg, polished gold trim
        new Look { ShellRgb = 0xF6EEDF, ShellSmoothness = 0.9f, ShellMetallic = 0.12f, TrimRgb = 0xF0B843, TrimSmoothness = 0.92f, TrimMetallic = 1f, Pattern = Pattern.Trellis, Tiling = 1f, InkRgb = 0xE0A02C, Cover = true, InkMetal = 1f },
        // Obsidian: knapped black glass, polished copper trim
        new Look { ShellRgb = 0x4A4B5E, ShellSmoothness = 0.95f, TrimRgb = 0xD7804F, TrimSmoothness = 0.9f, TrimMetallic = 1f, Pattern = Pattern.Facets, Tiling = 1f, Seed = 11, InkRgb = 0x0B0B10, Ink2Rgb = 0x23232F },
        // Afterburn: vermilion flames with amber edges, climbing warm porcelain
        new Look { ShellRgb = 0xFFF1DD, ShellSmoothness = .88f, TrimRgb = 0x45252A, TrimSmoothness = .78f, TrimMetallic = .85f, Pattern = Pattern.Flames, Tiling = 1f, InkRgb = 0xE33721, Ink2Rgb = 0xFF981F },
        // Arctic: two ranges of snowy peaks in glacier blue, satin blue steel trim
        new Look { ShellRgb = 0xEAF5FB, ShellSmoothness = .64f, TrimRgb = 0x72AFCA, TrimSmoothness = .85f, TrimMetallic = .85f, Pattern = Pattern.Peaks, Tiling = 1f, InkRgb = 0x2F5C86, Ink2Rgb = 0x86BBD6 },
        // Supernova: deep violet that turns cyan at the edges, with clouds of magenta gas and bright stars, cyan trim
        new Look { ShellRgb = 0x3A2382, ShellSmoothness = .92f, ShellMetallic = .55f, TrimRgb = 0x83DDE8, TrimSmoothness = .87f, TrimMetallic = .95f, Pattern = Pattern.Nebula, Tiling = 2f, Seed = 4, InkRgb = 0xEAFBFF, Ink2Rgb = 0xC93BB4, Cover = true, InkGlow = .35f, Film = .75f },
        // Black Ice: dark clear ice with glowing cyan cracks and frosted plates, ice blue trim
        new Look { ShellRgb = 0x101D2D, ShellSmoothness = .96f, ShellMetallic = .45f, TrimRgb = 0x62DCEF, TrimSmoothness = .90f, TrimMetallic = .88f, Pattern = Pattern.Ice, Tiling = 2f, Seed = 2, InkRgb = 0x35D6F5, Ink2Rgb = 0x7FB4D6, Cover = true, InkGlow = .4f },
        // Kintsugi: broken porcelain joined with gold
        new Look { ShellRgb = 0xF6F1E6, ShellSmoothness = .87f, ShellMetallic = .04f, TrimRgb = 0xE9AE45, TrimSmoothness = .92f, TrimMetallic = 1f, Pattern = Pattern.Mended, Tiling = 2f, Seed = 6, InkRgb = 0xDB9A2A, Cover = true, InkMetal = 1f },
    };

    public static int Count => Names.Length;
    public static int Valid(int id) => (uint)id < Count ? id : 0;
    public static string Name(int id) => Names[Valid(id)];
    public static int UnlockLevel(int id) => Levels[Valid(id)];
    public static int Wearable(int id, int level) => level >= UnlockLevel(id) ? Valid(id) : 0;
    public static Look LookOf(int id) => Looks[Valid(id)];

    public static int UnlockedMask(int level)
    {
        int mask = 0;
        for (int id = 1; id < Levels.Length; id++)
            if (Levels[id] <= level) mask |= 1 << id;
        return mask;
    }
}
