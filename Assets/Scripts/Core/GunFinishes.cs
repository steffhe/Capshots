// Stable IDs for the shared profile, lobby and match. Zero also covers older saves.
public static class GunFinishes
{
    // Replay frames pack each finish into three bits. ID 7 is the last available slot.
    private static readonly string[] Names = { "Titanium", "Onyx", "Ceramic", "Midnight", "Copper", "Arctic", "Gold", "Afterburn" };
    private static readonly int[] Levels = { 0, 5, 10, 18, 26, 35, 45, 16 };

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
