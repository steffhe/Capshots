using System.Collections.Generic;

// The hats players can wear, and the level each one unlocks at. A hat is unlocked once the player's
// level reaches it, so nothing about unlocks is saved: only which hat is picked (ProfileData.hat).
// Exclusive hats don't unlock by level: the Patient Zero Crown is earned by completing Containment 09's
// main quest (OutbreakRecords.patientZeroOperations), so callers pass whether it's earned.
// A hat's number is its place in this list, which is what's saved and sent over the network: hats
// retain their IDs forever; unlock levels and display order can change independently.
// Every hat is drawn in the player's (or their team's) colour by PlayerCap.
public static class Hats
{
    public const int Cap = 0, Headset = 1, BackwardsCap = 2, TrafficCone = 3, Beanie = 4,
        Toadstool = 5, BucketHat = 6, Antenna = 7, GraduationCap = 8, HardHat = 9, Plunger = 10,
        MilitaryBeret = 11, PropellerBeanie = 12, BirthdayCake = 13, CowboyHat = 14, Siren = 15, TopHat = 16,
        RadarDish = 17, Sombrero = 18, JesterHat = 19, VikingHelmet = 20, PirateHat = 21,
        PlasmaGlobe = 22, Fishbowl = 23, Crown = 24, Ufo = 25, WizardHat = 26, DevilHorns = 27, Atom = 28, Halo = 29,
        AstronautHelmet = 30, ChefHat = 31, PartyHat = 32, KnightHelm = 33, Satellite = 34, RingedPlanet = 35, GoldenCap = 36,
        PatientZeroCrown = 37, ArchiveCap = 38, EvacuationCap = 39, NightmareCap = 40,
        VikingStriker = 41, EclipseHelmet = 42, SolarSystem = 43;

    // The "unlock level" of an exclusive hat: never reached by levelling
    public const int Exclusive = int.MaxValue;

    private static readonly string[] names =
    {
        "CAP", "GAMER HEADSET", "BACKWARDS CAP", "TRAFFIC CONE", "BEANIE",
        "TOADSTOOL", "BUCKET HAT", "ANTENNA", "GRADUATION CAP", "HARD HAT", "PLUNGER",
        "MILITARY BERET", "PROPELLER BEANIE", "BIRTHDAY CAKE", "COWBOY HAT", "SIREN", "TOP HAT",
        "RADAR DISH", "SOMBRERO", "JESTER HAT", "VIKING HELMET", "PIRATE HAT",
        "PLASMA GLOBE", "FISHBOWL", "CROWN", "UFO", "WIZARD HAT", "DEVIL HORNS", "ATOM", "HALO",
        "ASTRONAUT HELMET", "CHEF HAT", "PARTY HAT", "KNIGHT HELM", "SATELLITE", "RINGED PLANET", "GOLDEN CAP",
        "PATIENT ZERO CROWN", "ARCHIVIST", "EVACUATION COMMANDER", "NIGHTMARE SENTINEL",
        "VIKING STRIKER", "ECLIPSE EVA", "SOLAR SYSTEM",
    };

    // Early hats come within the first few matches; later ones are long-term goals, the golden cap last
    private static readonly int[] unlockLevels =
    {
        0, 39, 1, 10, 9, 19, 2, 31, 8, 29, 21, 4, 24, 26, 6, 28, 3, 41, 7, 22, 15, 5, 43, 37, 35, 40, 36, 45, 42, 47, 32, 13, 33, 14, 46, 48, 50, Exclusive, Exclusive, Exclusive, Exclusive, 44, 34, 38,
    };

    // The menu's background bots wear one of the first ten hats in unlock order, not the first ten
    // saved IDs. Bots in a match wear what their level unlocks (BotLogic.BotLook).
    public const int BotHatCount = 10;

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

    public static bool IsValid(int hat) => hat >= 0 && hat < names.Length;

    public static bool IsExclusive(int hat) => IsValid(hat) && unlockLevels[hat] == Exclusive;

    public static string Name(int hat) => IsValid(hat) ? names[hat] : names[Cap];

    public static int UnlockLevel(int hat) => IsValid(hat) ? unlockLevels[hat] : int.MaxValue;

    // earned: the player has completed what unlocks the exclusive hats
    public static bool IsUnlocked(int hat, int level, bool earned = false) =>
        IsValid(hat) && (IsExclusive(hat) ? earned : level >= unlockLevels[hat]);

    public static bool Earned(int hat, OutbreakRecords records) => records != null && (hat switch
    {
        PatientZeroCrown => records.PatientZeroCrownEarned,
        ArchiveCap => records.ArchiveCapEarned,
        EvacuationCap => records.EvacuationCapEarned,
        NightmareCap => records.NightmareCapEarned,
        _ => false
    });

    public static string Requirement(int hat) => hat switch
    {
        ArchiveCap => "Collect all six archives and solve the relay puzzle",
        EvacuationCap => "Extract from Containment on Hard or Nightmare",
        NightmareCap => "Extract from Containment on Nightmare",
        _ => "Complete Operation: Patient Zero"
    };

    // The hat to actually wear: the one picked if it's unlocked at this level, otherwise the cap
    public static int Wearable(int hat, int level, bool earned = false) => IsUnlocked(hat, level, earned) ? hat : Cap;

    // The hats unlocked by going from one level to another, in unlock order
    public static List<int> UnlockedBetween(int oldLevel, int newLevel)
    {
        List<int> unlocked = new List<int>();
        for (int i = 0; i < names.Length; i++)
        {
            if (!IsExclusive(i) && unlockLevels[i] > oldLevel && unlockLevels[i] <= newLevel) unlocked.Add(i);
        }
        unlocked.Sort((a, b) => unlockLevels[a].CompareTo(unlockLevels[b]));
        return unlocked;
    }

    // Whether going from one level to another unlocks any hat (UnlockedBetween, without the list)
    public static bool AnyUnlockedBetween(int oldLevel, int newLevel)
    {
        for (int i = 0; i < unlockLevels.Length; i++)
        {
            if (!IsExclusive(i) && unlockLevels[i] > oldLevel && unlockLevels[i] <= newLevel) return true;
        }
        return false;
    }

    // The next hat still to unlock by levelling at this level, or -1 if they're all unlocked
    public static int NextUnlock(int level)
    {
        int next = -1;
        for (int i = 0; i < names.Length; i++)
        {
            if (!IsExclusive(i) && unlockLevels[i] > level && (next < 0 || unlockLevels[i] < unlockLevels[next])) next = i;
        }
        return next;
    }
}
