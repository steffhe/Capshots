// A player's saved profile: name, level, XP, mouse sensitivity, challenges, lifetime stats and Outbreak records. Saved by
// Data.SaveProfile, and synced between devices by CloudProfile (merged by ProfileMerge).
[System.Serializable]
public class ProfileData
{
    public const string DefaultUsername = "DEFAULT USERNAME";

    public string username;
    public int level;
    public int xp;
    public float xsens;
    public float ysens;
    // The hat picked to wear (see Hats). Worn only while unlocked at this level, otherwise the cap.
    public int hat;
    // The face picked for the drone's screen (see Faces). Shown only while unlocked, otherwise the classic.
    public int face;
    public int gunFinish;
    // The drone skin picked (see DroneSkins). Worn only while unlocked at this level, otherwise Ceramic.
    public int droneSkin;
    // The hand style picked (see HandStyles). Worn only while unlocked at this level, otherwise Matching.
    public int handStyle;
    // The favourite hand gesture (HandVariants.Gesture): the emote key plays it, and the awards screen opens with it
    public int emote;
    // When the name, cap, face, finish, skin, hands, emote or sensitivity last changed (UTC ticks), so the newest change wins between devices
    public long picksUtc;
    public bool completedRangeDrill;
    // Completed the optional close-combat drill (shove, then snatch a cap from behind) without skipping a step
    public bool completedGrabDrill;
    // Completed the optional movement drill (sprint-jump, slide and slide-jump) without skipping a step
    public bool completedMovesDrill;
    // First session (MenuRules.FirstSession): began it with no matches played, and was offered Quick Play after it
    public bool newPlayerFlow;
    public bool offeredQuickPlay;
    // Won an offline Practice match: from then on Practice bots use the create tab's bot skill, not Easy
    public bool wonPractice;
    // Daily and weekly challenges, and lifetime totals (Challenges.cs)
    public ChallengeProgress challenges = new ChallengeProgress();
    public LifetimeStats stats = new LifetimeStats();
    public WeaponMastery mastery = new WeaponMastery();
    public WeaponMastery Mastery => mastery ?? (mastery = new WeaponMastery());
    // Outbreak personal records (CoopRules)
    public OutbreakRecords outbreak = new OutbreakRecords();

    public ProfileData()
    {
        this.username = DefaultUsername;
        this.level = 0;
        this.xp = 0;
        // About 11 cm of mouse travel for a full turn at 800 DPI (Look.DegreesPerCount): fine enough to
        // aim precisely, quick enough to turn round. Existing profiles keep their saved values.
        this.xsens = 60f;
        this.ysens = 60f;
    }

    // Makes sure the challenge and statistics records exist (older saves have none) and that the
    // challenges are today's and this week's
    public void PrepareChallenges(System.DateTime utcNow)
    {
        if (challenges == null) challenges = new ChallengeProgress();
        if (stats == null) stats = new LifetimeStats();
        if (outbreak == null) outbreak = new OutbreakRecords();
        outbreak.ResetLegacyContainmentRecords();
        challenges.Refresh(ChallengeRules.DayNumber(utcNow), outbreak.Tried);
    }

    // XP needed to go from this level to the next one
    public static int XpToNextLevel(int level)
    {
        return 2000 + 200 * level;
    }

    // Practice still gives progression, but cannot be the fastest way to farm account XP.
    public static int MatchXp(int amount, bool practicePvp)
        => amount <= 0 ? 0 : practicePvp ? System.Math.Max(1, amount / 2) : amount;

    // Lower combat payouts to make the early curve last beyond a few busy rounds.
    // Objective modes have separate score rewards, so combat pays 80% of ordinary PvP.
    public static int CombatXp(int amount, bool objectiveMode)
        => amount <= 0 ? 0 : objectiveMode ? amount * 2 / 5 : amount / 2;

    // Short score-limit matches cannot pay the same flat bonus as an eight-minute match.
    public static int CompletionXp(int completion, int victory, bool won, float activeSeconds)
    {
        float fraction = System.Math.Max(0f, System.Math.Min(1f, activeSeconds / 480f));
        int total = System.Math.Max(0, completion) + (won ? System.Math.Max(0, victory) : 0);
        return (int)System.Math.Round(total * fraction, System.MidpointRounding.AwayFromZero);
    }

    public static bool CountsForChallenges(bool practicePvp) => !practicePvp;

    // Adds XP and levels up as many times as the XP allows. Returns the number of levels gained.
    public int AddXp(int amount)
    {
        int levelsGained = 0;
        xp += amount;
        while (xp >= XpToNextLevel(level))
        {
            xp -= XpToNextLevel(level);
            level++;
            levelsGained++;
        }
        return levelsGained;
    }

    public ProfileData (string u, int l, int x, float xs, float ys)
    {
        this.username = u;
        this.level = l;
        this.xp = x;
        this.xsens = xs;
        this.ysens = ys;
    }

}


// Independent PvP weapon progression, saved locally with the existing profile. No combat bonuses.
[System.Serializable]
public class WeaponMastery
{
    private static readonly string[] Forms = { "Shotgun", "Machine Gun", "Pistol", "Sniper Rifle" };
    private static readonly int[] Thresholds = { 0, 10, 25, 50, 100, 200, 400, 700, 1000, 1500 };
    public int[] kills = new int[4];
    public int[] capshots = new int[4];

    public static string Name(int slot) => slot >= 0 && slot < Forms.Length ? Forms[slot] : "";

    // The gun form with the most kills, or -1 before the first
    public int MainGun()
    {
        Ensure();
        int best = -1;
        for (int i = 0; i < Forms.Length; i++)
            if (kills[i] > 0 && (best < 0 || kills[i] > kills[best])) best = i;
        return best;
    }

    public int Kills(int slot)
    {
        Ensure();
        return slot >= 0 && slot < Forms.Length ? System.Math.Max(0, kills[slot]) : 0;
    }

    public static int Slot(string weapon)
    {
        for (int i = 0; i < Forms.Length; i++)
            if (string.Equals(Forms[i], weapon, System.StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void Ensure()
    {
        if (kills == null || kills.Length != Forms.Length) System.Array.Resize(ref kills, Forms.Length);
        if (capshots == null || capshots.Length != Forms.Length) System.Array.Resize(ref capshots, Forms.Length);
    }

    public int Points(int slot)
    {
        Ensure();
        return slot >= 0 && slot < Forms.Length ? System.Math.Max(0, kills[slot]) + System.Math.Max(0, capshots[slot]) : 0;
    }

    public int Level(int slot)
    {
        int points = Points(slot), level = 1;
        while (level < Thresholds.Length && points >= Thresholds[level]) level++;
        return level;
    }

    // How far through the current mastery level, 0 to 1 (1 at the top level)
    public float LevelProgress(int slot)
    {
        int level = Level(slot);
        if (level >= Thresholds.Length) return 1f;
        int from = Thresholds[level - 1], to = Thresholds[level];
        return to > from ? System.Math.Max(0f, System.Math.Min(1f, (Points(slot) - from) / (float)(to - from))) : 1f;
    }

    public string Progress(int slot)
    {
        int level = Level(slot);
        return level >= Thresholds.Length ? "MAX" : $"{Points(slot)}/{Thresholds[level]}";
    }

    public bool Record(string weapon, bool capshot)
    {
        int slot = Slot(weapon);
        if (slot < 0) return false;
        Ensure();
        int before = Level(slot);
        kills[slot]++;
        if (capshot) capshots[slot]++;
        return Level(slot) > before;
    }
}

public static class AssistRules
{
    public static bool Qualifies(int damage, int maxHealth, float age) =>
        maxHealth > 0 && damage >= System.Math.Ceiling(maxHealth * 0.2) && age >= 0f && age <= 8f;
}
