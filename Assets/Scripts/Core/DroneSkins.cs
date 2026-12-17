// The drone skins: stable IDs (saved in the profile, sent to the lobby and the match; append only),
// names, unlock levels and how each one looks. A skin only changes the drone's shell and its metal
// trim; the glowing parts and the coloured skirt keep the player's (or team's) colour, and team modes
// still tint the shell, so players stay readable. Zero (Ceramic) is the default and covers older saves.
// Pure data, no scene access; DroneBody turns a look into materials on every machine.
public static class DroneSkins
{
    public enum Pattern { None, Carbon, Camo, Hex, Stripes }

    public struct Look
    {
        public int ShellRgb;
        public float ShellSmoothness, ShellMetallic;
        public int TrimRgb;
        public float TrimSmoothness, TrimMetallic;
        public Pattern Pattern;
        // Pattern repeats across the shell's UVs
        public float Tiling;
    }

    private static readonly string[] Names = { "Ceramic", "Graphite", "Carbon", "Camo", "Chrome", "Hexplate", "Racer", "Royal", "Obsidian" };
    // Between the gun finish unlocks (0, 5, 10, 18, 26, 35, 45) so most level ups bring something
    private static readonly int[] Levels = { 0, 3, 8, 14, 22, 30, 38, 42, 50 };

    private static readonly Look[] Looks =
    {
        // Ceramic: glazed off-white shell, polished dark metal trim
        new Look { ShellRgb = 0xEDF0F5, ShellSmoothness = 0.9f, TrimRgb = 0x383D47, TrimSmoothness = 0.72f, TrimMetallic = 0.95f },
        // Graphite: matte dark grey shell, satin gunmetal trim
        new Look { ShellRgb = 0x4A4E57, ShellSmoothness = 0.32f, TrimRgb = 0x6B7280, TrimSmoothness = 0.55f, TrimMetallic = 0.9f },
        // Carbon: clear-coated carbon weave, bright steel trim
        new Look { ShellRgb = 0x5A5F69, ShellSmoothness = 0.86f, TrimRgb = 0xB8BEC8, TrimSmoothness = 0.8f, TrimMetallic = 1f, Pattern = Pattern.Carbon, Tiling = 6f },
        // Camo: grey splinter camo, olive-dark trim
        new Look { ShellRgb = 0xC9CCC4, ShellSmoothness = 0.35f, TrimRgb = 0x3C4034, TrimSmoothness = 0.45f, TrimMetallic = 0.7f, Pattern = Pattern.Camo, Tiling = 2f },
        // Chrome: mirror shell, black trim
        new Look { ShellRgb = 0xD8DCE3, ShellSmoothness = 0.95f, ShellMetallic = 1f, TrimRgb = 0x1C1E23, TrimSmoothness = 0.85f, TrimMetallic = 0.6f },
        // Hexplate: white ceramic with engraved hex panels, titanium trim
        new Look { ShellRgb = 0xF2F3F6, ShellSmoothness = 0.8f, TrimRgb = 0x8E949E, TrimSmoothness = 0.7f, TrimMetallic = 1f, Pattern = Pattern.Hex, Tiling = 5f },
        // Racer: gloss white with grey racing stripes, black chrome trim
        new Look { ShellRgb = 0xF4F5F7, ShellSmoothness = 0.92f, TrimRgb = 0x26282E, TrimSmoothness = 0.9f, TrimMetallic = 1f, Pattern = Pattern.Stripes, Tiling = 1f },
        // Royal: pearl shell, gold trim
        new Look { ShellRgb = 0xF7F1E6, ShellSmoothness = 0.93f, ShellMetallic = 0.25f, TrimRgb = 0xD9A93E, TrimSmoothness = 0.85f, TrimMetallic = 1f },
        // Obsidian: glossy black glass, copper trim
        new Look { ShellRgb = 0x18191D, ShellSmoothness = 0.96f, TrimRgb = 0xC0714A, TrimSmoothness = 0.8f, TrimMetallic = 1f },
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
