// A player's saved profile: name, level, XP, mouse sensitivity, challenges, lifetime stats and Outbreak records. Saved by Data.SaveProfile.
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
    public bool completedRangeDrill;
    // The range drill's grab steps (shove, then snatch a cap from behind), added after the rest: a
    // player who finished the drill before them gets just these steps next time in the range
    public bool completedGrabDrill;
    // Daily and weekly challenges, and lifetime totals (Challenges.cs)
    public ChallengeProgress challenges = new ChallengeProgress();
    public LifetimeStats stats = new LifetimeStats();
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
        challenges.Refresh(ChallengeRules.DayNumber(utcNow));
    }

    // XP needed to go from this level to the next one
    public static int XpToNextLevel(int level)
    {
        return 500 + 250 * level;
    }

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
