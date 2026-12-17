// Stable IDs for the shared profile, lobby and match. Zero also covers older saves.
public static class GunFinishes
{
    private static readonly string[] Names = { "Titanium", "Onyx", "Ceramic", "Midnight", "Copper", "Arctic", "Gold" };
    private static readonly int[] Levels = { 0, 5, 10, 18, 26, 35, 45 };

    public static bool AnyUnlockedBetween(int seen, int level)
    {
        for (int id = 1; id < Levels.Length; id++)
            if (Levels[id] > seen && Levels[id] <= level) return true;
        return false;
    }

    public static int Count => Names.Length;
    public static int Valid(int id) => (uint)id < Count ? id : 0;
    public static string Name(int id) => Names[Valid(id)];
    public static int UnlockLevel(int id) => Levels[Valid(id)];
    public static int Wearable(int id, int level) => level >= UnlockLevel(id) ? Valid(id) : 0;
}
