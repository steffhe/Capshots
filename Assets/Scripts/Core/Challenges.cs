using System;
using System.Collections.Generic;

// Daily and weekly challenges, and the player's lifetime statistics. Three daily challenges and one
// weekly one, the same for everyone on the same UTC day or week (picked from a seed), so friends can
// chase the same goals (players who haven't tried Outbreak get others in place of its challenges).
// Progress is saved with the profile (ProfileData.challenges); Manager.Challenges.cs counts the local
// player's own events and pays the XP. Pool indices are saved: append only.
public enum ChallengeStat
{
    Kills = 0,
    Capshots = 1,
    CapsGrabbed = 2,
    PointsCaptured = 3,
    MatchesPlayed = 4,
    Wins = 5,
    GrenadeKills = 6,
    MultiKills = 7,
    OutbreakWaves = 8,
    OutbreakContracts = 9,
    ContainmentExtractions = 10,
}

public struct ChallengeDefinition
{
    public ChallengeStat Stat;
    public int Target;
    public int Xp;

    public ChallengeDefinition(ChallengeStat stat, int target, int xp)
    {
        Stat = stat;
        Target = target;
        Xp = xp;
    }

    public string Title
    {
        get
        {
            switch (Stat)
            {
                case ChallengeStat.Kills: return $"GET {Target} ELIMINATIONS";
                case ChallengeStat.Capshots: return $"LAND {Target} CAPSHOT KILLS";
                case ChallengeStat.CapsGrabbed: return $"GRAB {Target} ENEMY CAPS";
                case ChallengeStat.PointsCaptured: return $"CAPTURE {Target} POINTS";
                case ChallengeStat.MatchesPlayed: return $"FINISH {Target} MATCHES";
                case ChallengeStat.Wins: return Target == 1 ? "WIN A MATCH" : $"WIN {Target} MATCHES";
                case ChallengeStat.GrenadeKills: return $"GET {Target} GRENADE KILLS";
                case ChallengeStat.MultiKills: return Target == 1 ? "GET A MULTI KILL" : $"GET {Target} MULTI KILLS";
                case ChallengeStat.OutbreakWaves: return $"CLEAR {Target} OUTBREAK WAVES";
                case ChallengeStat.OutbreakContracts: return $"COMPLETE {Target} FACILITY CONTRACTS";
                case ChallengeStat.ContainmentExtractions: return $"EXTRACT FROM CONTAINMENT {Target} TIMES";
            }
            return "";
        }
    }
}

public static class ChallengeRules
{
    public const int DailyCount = 3;

    public static readonly ChallengeDefinition[] DailyPool =
    {
        new ChallengeDefinition(ChallengeStat.Kills, 15, 250),
        new ChallengeDefinition(ChallengeStat.Capshots, 5, 250),
        new ChallengeDefinition(ChallengeStat.CapsGrabbed, 3, 250),
        new ChallengeDefinition(ChallengeStat.PointsCaptured, 3, 250),
        new ChallengeDefinition(ChallengeStat.MatchesPlayed, 3, 200),
        new ChallengeDefinition(ChallengeStat.Wins, 1, 300),
        new ChallengeDefinition(ChallengeStat.GrenadeKills, 2, 250),
        new ChallengeDefinition(ChallengeStat.MultiKills, 1, 250),
        new ChallengeDefinition(ChallengeStat.OutbreakWaves, 5, 250),
        new ChallengeDefinition(ChallengeStat.OutbreakContracts, 2, 300),
    };

    public static readonly ChallengeDefinition[] WeeklyPool =
    {
        new ChallengeDefinition(ChallengeStat.Kills, 100, 1500),
        new ChallengeDefinition(ChallengeStat.Capshots, 30, 1500),
        new ChallengeDefinition(ChallengeStat.Wins, 7, 1500),
        new ChallengeDefinition(ChallengeStat.MatchesPlayed, 15, 1200),
        new ChallengeDefinition(ChallengeStat.OutbreakWaves, 30, 1500),
        new ChallengeDefinition(ChallengeStat.ContainmentExtractions, 2, 1500),
    };

    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Days since 1 January 1970 (UTC)
    public static int DayNumber(DateTime utc) => (int)Math.Floor((utc - Epoch).TotalDays);
    // Weeks starting on Monday (1 January 1970 was a Thursday)
    public static int WeekNumber(int day) => (int)Math.Floor((day + 3) / 7.0);

    private static bool IsOutbreak(ChallengeStat stat) =>
        stat == ChallengeStat.OutbreakWaves || stat == ChallengeStat.OutbreakContracts || stat == ChallengeStat.ContainmentExtractions;

    // Today's three daily challenges: indices into DailyPool, all different. outbreak false (a player
    // who hasn't tried it yet) passes over Outbreak's and draws on, so the others still match everyone's.
    public static int[] DailyFor(int day, bool outbreak = true)
    {
        Random random = new Random(Seed(day, 7919));
        List<int> pool = new List<int>();
        for (int i = 0; i < DailyPool.Length; i++) pool.Add(i);
        List<int> picks = new List<int>();
        while (picks.Count < DailyCount && pool.Count > 0)
        {
            int at = random.Next(pool.Count);
            if (outbreak || !IsOutbreak(DailyPool[pool[at]].Stat)) picks.Add(pool[at]);
            pool.RemoveAt(at);
        }
        return picks.ToArray();
    }

    // This week's challenge: an index into WeeklyPool (outbreak: as DailyFor)
    public static int WeeklyFor(int week, bool outbreak = true)
    {
        Random random = new Random(Seed(week, 104729));
        int pick = random.Next(WeeklyPool.Length);
        while (!outbreak && IsOutbreak(WeeklyPool[pick].Stat)) pick = random.Next(WeeklyPool.Length);
        return pick;
    }

    private static int Seed(int value, int salt) => unchecked(value * 486187739 + salt);
}

// Saved progress on the current challenges. Refresh starts a new day or week over.
[Serializable]
public class ChallengeProgress
{
    public int day = -1;
    public int[] daily = new int[ChallengeRules.DailyCount];
    public int[] dailyProgress = new int[ChallengeRules.DailyCount];
    public int week = -1;
    public int weekly = -1;
    public int weeklyProgress;

    // Brings the challenges up to this day and week. Returns true if anything changed. outbreak:
    // whether new ones may ask for Outbreak; those already drawn stay for their day or week.
    public bool Refresh(int today, bool outbreak = true)
    {
        bool changed = false;
        if (day != today || daily == null || daily.Length != ChallengeRules.DailyCount)
        {
            day = today;
            daily = ChallengeRules.DailyFor(today, outbreak);
            dailyProgress = new int[daily.Length];
            changed = true;
        }
        int thisWeek = ChallengeRules.WeekNumber(today);
        if (week != thisWeek)
        {
            week = thisWeek;
            weekly = ChallengeRules.WeeklyFor(thisWeek, outbreak);
            weeklyProgress = 0;
            changed = true;
        }
        return changed;
    }

    public ChallengeDefinition Daily(int slot) => ChallengeRules.DailyPool[daily[slot]];
    public ChallengeDefinition Weekly => ChallengeRules.WeeklyPool[weekly];

    // Counts an event towards the current challenges. Returns the ones it completed (empty if none).
    public List<ChallengeDefinition> Add(ChallengeStat stat, int amount)
    {
        List<ChallengeDefinition> completed = new List<ChallengeDefinition>();
        if (amount <= 0 || daily == null || dailyProgress == null) return completed;
        for (int i = 0; i < daily.Length && i < dailyProgress.Length; i++)
        {
            ChallengeDefinition c = Daily(i);
            if (c.Stat != stat || dailyProgress[i] >= c.Target) continue;
            dailyProgress[i] = Math.Min(c.Target, dailyProgress[i] + amount);
            if (dailyProgress[i] >= c.Target) completed.Add(c);
        }
        if (weekly >= 0 && weekly < ChallengeRules.WeeklyPool.Length)
        {
            ChallengeDefinition w = Weekly;
            if (w.Stat == stat && weeklyProgress < w.Target)
            {
                weeklyProgress = Math.Min(w.Target, weeklyProgress + amount);
                if (weeklyProgress >= w.Target) completed.Add(w);
            }
        }
        return completed;
    }
}

// Totals over every match the player has finished or played in (saved with the profile)
[Serializable]
public class LifetimeStats
{
    public int matches;
    public int wins;
    public int kills;
    public int deaths;
    public int assists;
    public int capshots;
    public int capsGrabbed;
    public int pointsCaptured;
    public int bestStreak;
    public int collateralEliminations, doubleCapshots, tripleCapshots, bestSniperShot;
    public bool twoBirds, perfectAlignment, threadTheNeedle;
    public int secondsPlayed;
    public int challengesCompleted;
    // The last few results, oldest first: W won, L didn't (RecordResult). recentUtc stamps the newest,
    // so the newer device's list wins in a merge (ProfileMerge)
    public string recent = "";
    public long recentUtc;
    public const int RecentCount = 5;

    public void RecordResult(bool won, long utcTicks)
    {
        string list = (recent ?? "") + (won ? "W" : "L");
        recent = list.Length > RecentCount ? list.Substring(list.Length - RecentCount) : list;
        recentUtc = utcTicks;
    }

    public string KillDeathRatio => (deaths == 0 ? kills : (float)kills / deaths).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    public string WinRate => matches == 0 ? "0%" : $"{Math.Round(100.0 * wins / matches)}%";
    public string TimePlayed => secondsPlayed >= 3600 ? $"{secondsPlayed / 3600}H {secondsPlayed / 60 % 60}M" : $"{secondsPlayed / 60}M";
}
