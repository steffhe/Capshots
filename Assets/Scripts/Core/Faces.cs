// The faces a drone can show on its dark face screen, and the level each one unlocks at, like Hats.
// Exclusive faces don't unlock by level: the Infected face is earned by winning an Outbreak run
// (OutbreakRecords.InfectedFaceEarned), so callers pass whether it's earned.
// A face's number is its place in this list, which is what's saved and sent over the network, so
// new faces go at the end. Drawn by DroneBody; a dead drone always shows X-es for eyes.
public static class Faces
{
    public const int Classic = 0, Blushing = 1, Happy = 2, Wink = 3, Sleepy = 4, Visor = 5,
        Angry = 6, Hearts = 7, Stars = 8, Cyclops = 9, Dots = 10, Sparkle = 11,
        Shades = 12, Scanner = 13, Dizzy = 14, Smirk = 15, Pixel = 16, Glitch = 17, Monocle = 18,
        Infected = 19, Mustache = 20, Cat = 21, Equalizer = 22, Skull = 23, Striker = 24, Overclocked = 25;

    // The "unlock level" of an exclusive face: never reached by levelling (the same as Hats.Exclusive)
    public const int Exclusive = Hats.Exclusive;

    private static readonly string[] names =
    {
        "CLASSIC", "BLUSHING", "HAPPY", "WINK", "SLEEPY", "VISOR",
        "ANGRY", "HEART EYES", "STAR EYES", "CYCLOPS", "DOT EYES", "SPARKLE EYES",
        "SHADES", "SCANNER", "DIZZY", "SMIRK", "PIXEL EYES", "GLITCH", "MONOCLE",
        "INFECTED", "MUSTACHE", "CAT", "EQUALIZER", "SKULL", "STRIKER", "OVERCLOCKED",
    };

    // The first unlock comes straight away; the rest are spread out between the hats
    private static readonly int[] unlockLevels =
    {
        0, 1, 3, 5, 7, 9, 11, 18, 25, 13, 15, 30, 17, 38, 23, 12, 27, 49, 20, Exclusive, 14, 16, 44, 34, 33, 29,
    };

    // Bots show one of the faces unlocked by level 9, like the hats they wear
    public const int BotFaceCount = 6;

    public static int Count => names.Length;

    // Stable IDs are independent of the order displayed in the wardrobe.
    public static int[] DisplayOrder()
    {
        var order = new int[Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        System.Array.Sort(order, (a, b) =>
        {
            int comparison = unlockLevels[a].CompareTo(unlockLevels[b]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });
        return order;
    }

    public static bool IsValid(int face) => face >= 0 && face < names.Length;

    public static bool IsExclusive(int face) => IsValid(face) && unlockLevels[face] == Exclusive;

    public static string Name(int face) => IsValid(face) ? names[face] : names[Classic];

    public static int UnlockLevel(int face) => IsValid(face) ? unlockLevels[face] : int.MaxValue;

    // earned: the player has done what unlocks this exclusive face (Earned)
    public static bool IsUnlocked(int face, int level, bool earned = false) =>
        IsValid(face) && (IsExclusive(face) ? earned : level >= unlockLevels[face]);

    public static bool Earned(int face, OutbreakRecords records) =>
        records != null && face == Infected && records.InfectedFaceEarned;

    public static string Requirement(int face) => face == Infected ? "Win an Outbreak run" : "";

    // The face to actually show: the one picked if it's unlocked at this level, otherwise the classic
    public static int Wearable(int face, int level, bool earned = false) => IsUnlocked(face, level, earned) ? face : Classic;

    // Whether going from one level to another unlocks any face
    public static bool AnyUnlockedBetween(int oldLevel, int newLevel)
    {
        for (int i = 0; i < unlockLevels.Length; i++)
        {
            if (unlockLevels[i] != Exclusive && unlockLevels[i] > oldLevel && unlockLevels[i] <= newLevel) return true;
        }
        return false;
    }

    // Whether this face has pink cheeks under its eyes
    public static bool HasCheeks(int face) => face == Blushing || face == Happy || face == Hearts || face == Sparkle;
}
