// The hand styles: stable IDs (saved in the profile, sent to the lobby and the match; append only), names, unlock levels and
// looks. A style changes the floating hands' shell and their dark inner parts; the glowing strip keeps the player's (or
// team's) colour and team modes still tint the shell. Zero (Matching) follows the drone's own skin and covers older saves.
// Pure data, no scene access; DroneHands turns a look into materials.
public static class HandStyles
{
    public struct Look
    {
        // The drone skin whose surface (finish and pattern) the shell has, and the shell's own colour
        public int Surface, ShellRgb, InnerRgb;
    }

    public const int PlainInnerRgb = 0x0E0F14;

    private static readonly string[] Names = { "Matching", "Work Gloves", "Brass", "Signal", "Carbon Fiber", "Gilded", "Chrome", "Black Ice" };
    private static readonly int[] Levels = { 0, 4, 11, 17, 26, 32, 40, 48 };

    // (surfaces: DroneSkins' Ceramic 0, Graphite 1, Carbon 2, Chrome 4, Black Ice 12)
    private static readonly Look[] Looks =
    {
        new Look { InnerRgb = PlainInnerRgb },
        new Look { Surface = 1, ShellRgb = 0x343840, InnerRgb = 0xB08A4E },
        new Look { Surface = 4, ShellRgb = 0xD9A441, InnerRgb = 0x2A1D10 },
        new Look { Surface = 1, ShellRgb = 0xF07A1A, InnerRgb = PlainInnerRgb },
        new Look { Surface = 2, ShellRgb = 0x5B616C, InnerRgb = 0x8A93A2 },
        new Look { Surface = 0, ShellRgb = 0xF6F1E6, InnerRgb = 0xE9AE45 },
        new Look { Surface = 4, ShellRgb = 0xE2E6EC, InnerRgb = 0x3A3E46 },
        new Look { Surface = DroneSkins.BlackIce, ShellRgb = 0x101D2D, InnerRgb = 0x62DCEF },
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
