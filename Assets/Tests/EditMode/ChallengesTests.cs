using System;
using System.Linq;
using NUnit.Framework;

public class ChallengesTests
{
    [Test]
    public void DailyFor_PicksThreeDifferentChallenges_SameForEveryone()
    {
        for (int day = 19000; day < 19100; day++)
        {
            int[] picks = ChallengeRules.DailyFor(day);
            Assert.AreEqual(ChallengeRules.DailyCount, picks.Length);
            Assert.AreEqual(picks.Length, picks.Distinct().Count());
            Assert.IsTrue(picks.All(p => p >= 0 && p < ChallengeRules.DailyPool.Length));
            CollectionAssert.AreEqual(picks, ChallengeRules.DailyFor(day));
        }
    }

    [Test]
    public void WeekNumber_StartsOnMonday()
    {
        int sunday = ChallengeRules.DayNumber(new DateTime(2026, 11, 29, 23, 0, 0, DateTimeKind.Utc));
        int monday = ChallengeRules.DayNumber(new DateTime(2026, 11, 30, 1, 0, 0, DateTimeKind.Utc));
        int nextSunday = ChallengeRules.DayNumber(new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));
        Assert.AreEqual(ChallengeRules.WeekNumber(sunday) + 1, ChallengeRules.WeekNumber(monday));
        Assert.AreEqual(ChallengeRules.WeekNumber(monday), ChallengeRules.WeekNumber(nextSunday));
    }

    [Test]
    public void Refresh_StartsANewDayOver()
    {
        ChallengeProgress progress = new ChallengeProgress();
        Assert.IsTrue(progress.Refresh(20000));
        progress.dailyProgress[0] = 1;
        Assert.IsFalse(progress.Refresh(20000));
        Assert.AreEqual(1, progress.dailyProgress[0]);
        Assert.IsTrue(progress.Refresh(20001));
        Assert.AreEqual(0, progress.dailyProgress[0]);
    }

    [Test]
    public void Add_CompletesOnceAtTheTarget()
    {
        ChallengeProgress progress = new ChallengeProgress();
        progress.Refresh(20000);
        ChallengeDefinition first = progress.Daily(0);
        Assert.AreEqual(0, progress.Add(first.Stat, first.Target - 1).Count(c => c.Stat == first.Stat && c.Target == first.Target));
        Assert.AreEqual(1, progress.Add(first.Stat, 5).Count(c => c.Stat == first.Stat && c.Target == first.Target));
        Assert.AreEqual(first.Target, progress.dailyProgress[0]);
        Assert.AreEqual(0, progress.Add(first.Stat, 1).Count(c => c.Stat == first.Stat && c.Target == first.Target));
    }

    [Test]
    public void Titles_AreFilledIn()
    {
        foreach (ChallengeDefinition c in ChallengeRules.DailyPool.Concat(ChallengeRules.WeeklyPool))
        {
            Assert.IsNotEmpty(c.Title);
            Assert.Greater(c.Target, 0);
            Assert.Greater(c.Xp, 0);
        }
    }

    [Test]
    public void LifetimeStats_Ratios()
    {
        LifetimeStats stats = new LifetimeStats { kills = 30, deaths = 20, matches = 4, wins = 1, secondsPlayed = 3720 };
        Assert.AreEqual("1.50", stats.KillDeathRatio);
        Assert.AreEqual("25%", stats.WinRate);
        Assert.AreEqual("1H 2M", stats.TimePlayed);
        Assert.AreEqual("0%", new LifetimeStats().WinRate);
    }
}
