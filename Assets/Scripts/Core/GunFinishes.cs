using Pattern = SurfacePatterns.Pattern;

// The weapon finishes and the patterns laid over them (GunParts has their colours).
// Stable IDs for the shared profile, lobby and match. Zero also covers older saves.
public static class GunFinishes
{
    // Replay samples carry four bits per finish. Append only.
    private static readonly string[] Names = { "Titanium", "Onyx", "Ceramic", "Midnight", "Copper", "Arctic", "Gold", "Afterburn", "Supernova", "Black Ice", "Kintsugi" };
    private static readonly int[] Levels = { 0, 5, 10, 18, 26, 35, 45, 16, 28, 37, 47 };

    // A pattern laid over some of a gun's parts: its inks, how many times it repeats in a metre, how metallic the inks are,
    // how much they glow and how strongly the paint turns violet to cyan with the view
    public struct Coat
    {
        public Pattern Pattern;
        public int InkRgb, Ink2Rgb, Seed;
        public float Tiling, InkMetal, InkGlow, Film;
        // Which parts wear it, a bit each: 1 chassis, 2 mechanisms, 4 panels, 8 accents, 16 grips
        public int Roles;
    }

    private static readonly Coat[] Coats =
    {
        default,
        // Onyx: thin gold and smoke veins in black stone
        new Coat { Pattern = Pattern.Veins, InkRgb = 0xD9B26A, Ink2Rgb = 0x6E7482, Seed = 3, Tiling = 3.2f, InkMetal = .8f, Roles = 5 },
        default,
        // Midnight: a star map
        new Coat { Pattern = Pattern.Stars, InkRgb = 0xEAF3FF, Ink2Rgb = 0x86A6E0, Seed = 5, Tiling = 4f, InkGlow = .25f, Roles = 1 },
        // Copper: verdigris
        new Coat { Pattern = Pattern.Patina, InkRgb = 0x4FAF9C, Ink2Rgb = 0x2F6F66, Seed = 2, Tiling = 3.2f, Roles = 1 },
        // Arctic: splinters of ice
        new Coat { Pattern = Pattern.Frost, InkRgb = 0x3F7FA6, Ink2Rgb = 0xB9E0F0, Seed = 4, Tiling = 3.6f, Roles = 1 },
        // Gold: engraved scrollwork on every part
        new Coat { Pattern = Pattern.Engraved, InkRgb = 0x8A5A18, Ink2Rgb = 0xF2C25A, Seed = 1, Tiling = 2.8f, InkMetal = 1f, Roles = 31 },
        // Afterburn: flames
        new Coat { Pattern = Pattern.Licks, InkRgb = 0xFFC93C, Ink2Rgb = 0xFF7A1A, Tiling = 3.6f, Roles = 1 },
        new Coat { Pattern = Pattern.Nebula, InkRgb = 0xEAFBFF, Ink2Rgb = 0xC93BB4, Seed = 4, Tiling = 2.6f, InkGlow = .35f, Film = .75f, Roles = 5 },
        new Coat { Pattern = Pattern.Ice, InkRgb = 0x35D6F5, Ink2Rgb = 0x7FB4D6, Seed = 2, Tiling = 2.4f, InkGlow = .4f, Roles = 5 },
        new Coat { Pattern = Pattern.Mended, InkRgb = 0xDB9A2A, Seed = 6, Tiling = 3f, InkMetal = 1f, Roles = 5 },
    };

    public static Coat CoatOf(int id) => Coats[Valid(id)];

    // Stable IDs let the picker acknowledge just the cards that entered the viewport.
    public static int UnlockedMask(int level)
    {
        int mask = 0;
        for (int id = 1; id < Levels.Length; id++)
            if (Levels[id] <= level) mask |= 1 << id;
        return mask;
    }

    public static int Count => Names.Length;
    public static int Valid(int id) => (uint)id < Count ? id : 0;
    public static string Name(int id) => Names[Valid(id)];
    public static int UnlockLevel(int id) => Levels[Valid(id)];
    public static int Wearable(int id, int level) => level >= UnlockLevel(id) ? Valid(id) : 0;
}
