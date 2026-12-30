// The drone skins: stable IDs (saved in the profile, sent to the lobby and the match; append only),
// names, unlock levels and how each one looks. A skin only changes the drone's shell and its metal
// trim; the glowing parts and the coloured skirt keep the player's (or team's) colour, and team modes
// still tint the shell, so players stay readable. Zero (Ceramic) is the default and covers older saves.
// Pure data, no scene access; DroneBody turns a look into materials on every machine.
public static class DroneSkins
{
    public const int Supernova = 11, BlackIce = 12, Kintsugi = 13;

    public enum Pattern { None, Carbon, Camo, Hex, Stripes, Flames }

    public struct Look
    {
        public int ShellRgb;
        public float ShellSmoothness, ShellMetallic;
        public int TrimRgb;
        public float TrimSmoothness, TrimMetallic;
        public Pattern Pattern;
        // The pattern's colours as they look on the untinted shell: the main ink and a second one
        // (camo's mid tone, hex plates, racing pinstripes, flame edges); 0 is a darker shade of the shell
        public int InkRgb, Ink2Rgb;
        // Pattern repeats once round the shell, and over the same distance up it (0: as many)
        public float Tiling, TilingUp;
        // Picks another splinter layout, so two camo skins don't share one
        public int Seed;
    }

    private static readonly string[] Names = { "Ceramic", "Graphite", "Carbon", "Camo", "Chrome", "Hexplate", "Racer", "Royal", "Obsidian", "Afterburn", "Arctic", "Supernova", "Black Ice", "Kintsugi" };
    private static readonly int[] Levels = { 0, 3, 8, 14, 22, 30, 38, 42, 50, 12, 33, 24, 36, 46 };

    private static readonly Look[] Looks =
    {
        // Ceramic: glazed off-white shell, polished dark metal trim
        new Look { ShellRgb = 0xEDF0F5, ShellSmoothness = 0.9f, TrimRgb = 0x383D47, TrimSmoothness = 0.72f, TrimMetallic = 0.95f },
        // Graphite: soft-touch charcoal shell, satin gunmetal trim
        new Look { ShellRgb = 0x43474F, ShellSmoothness = 0.42f, TrimRgb = 0x8A93A2, TrimSmoothness = 0.74f, TrimMetallic = 0.95f },
        // Carbon: clear-coated broad 2x2 twill weave, bright steel trim
        new Look { ShellRgb = 0x5B616C, ShellSmoothness = 0.9f, TrimRgb = 0xC4CAD3, TrimSmoothness = 0.88f, TrimMetallic = 1f, Pattern = Pattern.Carbon, Tiling = 3f, InkRgb = 0x15181D },
        // Camo: sand, olive and dark olive splinter plates, olive drab trim
        new Look { ShellRgb = 0xD3CCAE, ShellSmoothness = 0.36f, TrimRgb = 0x58603F, TrimSmoothness = 0.55f, TrimMetallic = 0.7f, Pattern = Pattern.Camo, Tiling = 1f, Seed = 1, InkRgb = 0x434B2E, Ink2Rgb = 0x868C59 },
        // Chrome: polished chrome shell, black chrome trim
        new Look { ShellRgb = 0xE2E6EC, ShellSmoothness = 0.9f, ShellMetallic = 1f, TrimRgb = 0x3A3E46, TrimSmoothness = 0.88f, TrimMetallic = 1f },
        // Hexplate: white ceramic plates in three tones with engraved grooves, titanium trim
        new Look { ShellRgb = 0xF1F3F6, ShellSmoothness = 0.82f, TrimRgb = 0xA3AAB5, TrimSmoothness = 0.84f, TrimMetallic = 1f, Pattern = Pattern.Hex, Tiling = 3f, TilingUp = 3.4641016f, InkRgb = 0x6F7884, Ink2Rgb = 0xBFC8D4 },
        // Racer: gloss white, twin graphite racing stripes with silver pinstripes down the front and back, black chrome trim
        new Look { ShellRgb = 0xF4F5F7, ShellSmoothness = 0.9f, TrimRgb = 0x363A42, TrimSmoothness = 0.9f, TrimMetallic = 1f, Pattern = Pattern.Stripes, Tiling = 1f, InkRgb = 0x24272D, Ink2Rgb = 0x9AA2AE },
        // Royal: warm pearl shell, polished gold trim
        new Look { ShellRgb = 0xF6EEDF, ShellSmoothness = 0.9f, ShellMetallic = 0.25f, TrimRgb = 0xF0B843, TrimSmoothness = 0.92f, TrimMetallic = 1f },
        // Obsidian: glossy black glass, polished copper trim
        new Look { ShellRgb = 0x18191D, ShellSmoothness = 0.9f, TrimRgb = 0xD7804F, TrimSmoothness = 0.9f, TrimMetallic = 1f },
        // Afterburn: vermilion flames with amber edges, climbing warm porcelain
        new Look { ShellRgb = 0xFFF1DD, ShellSmoothness = .88f, TrimRgb = 0x45252A, TrimSmoothness = .78f, TrimMetallic = .85f, Pattern = Pattern.Flames, Tiling = 1f, InkRgb = 0xE33721, Ink2Rgb = 0xFF981F },
        // Arctic: glacier blue splinter plates with satin blue steel edges
        new Look { ShellRgb = 0xE7F4FA, ShellSmoothness = .64f, TrimRgb = 0x72AFCA, TrimSmoothness = .85f, TrimMetallic = .85f, Pattern = Pattern.Camo, Tiling = 1f, Seed = 5, InkRgb = 0x385978, Ink2Rgb = 0x91BDD0 },
        new Look { ShellRgb = 0x643CA8, ShellSmoothness = .92f, ShellMetallic = .84f, TrimRgb = 0x83DDE8, TrimSmoothness = .87f, TrimMetallic = .95f },
        new Look { ShellRgb = 0x101D2D, ShellSmoothness = .96f, ShellMetallic = .62f, TrimRgb = 0x62DCEF, TrimSmoothness = .90f, TrimMetallic = .88f },
        new Look { ShellRgb = 0xF6F1E6, ShellSmoothness = .87f, ShellMetallic = .08f, TrimRgb = 0xE9AE45, TrimSmoothness = .92f, TrimMetallic = 1f },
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
