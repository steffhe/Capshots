// Outbreak's pure pacing contract (WaveRules, the powered composition roll and the AI Director's special
// slots); run by Unity EditMode tests.
using System;
using NUnit.Framework;

public class WaveRulesTests
{
    [Test]
    public void Budget_GrowsAcrossWavesAndSquadSizes()
    {
        for (int players = 1; players <= 4; players++)
        {
            for (int wave = 1; wave <= 10; wave++)
            {
                int budget = WaveRules.Budget(wave, players);
                if (wave > 1) Assert.Greater(budget, WaveRules.Budget(wave - 1, players));
                if (players > 1) Assert.Greater(budget, WaveRules.Budget(wave, players - 1));
            }
        }
    }

    [TestCase(20, 11, 1)]
    [TestCase(20, 12, 0)]
    [TestCase(20, 13, 0)]
    [TestCase(1, 0, 1)]
    [TestCase(20, 0, 3)]
    [TestCase(0, 0, 0)]
    public void SpawnCount_RespectsBudgetAndConcurrentLimit(int remaining, int active, int expected)
    {
        Assert.AreEqual(expected, WaveRules.SpawnCount(remaining, active));
    }

    [Test]
    public void Budget_RejectsInvalidRunSettings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(WaveRules.MaxWave + 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(1, 5));
    }

    [Test]
    public void Budget_KeepsGrowingInEndless()
    {
        Assert.Greater(WaveRules.Budget(WaveRules.FinalWave + 1, 1), WaveRules.Budget(WaveRules.FinalWave, 1));
        Assert.Greater(WaveRules.Budget(40, 2), WaveRules.Budget(20, 2));
    }

    [Test]
    public void FinalWave_OnlyEndsStandardRuns()
    {
        Assert.IsFalse(WaveRules.IsFinalWave(WaveRules.FinalWave - 1, false));
        Assert.IsTrue(WaveRules.IsFinalWave(WaveRules.FinalWave, false));
        Assert.IsFalse(WaveRules.IsFinalWave(WaveRules.FinalWave, true));
        Assert.IsFalse(WaveRules.IsFinalWave(50, true));
    }

    [Test]
    public void FinalWave_ContainmentRunsTwentyWaves_OtherMapsTen()
    {
        Assert.AreEqual(20, WaveRules.FinalWaveFor("Containment 09"));
        Assert.AreEqual(WaveRules.FinalWave, WaveRules.FinalWaveFor("Test Site 07"));
        Assert.AreEqual(WaveRules.FinalWave, WaveRules.FinalWaveFor(null));
        Assert.IsFalse(WaveRules.IsFinalWave(WaveRules.FinalWave, false, 20));
        Assert.IsTrue(WaveRules.IsFinalWave(20, false, 20));
        Assert.IsFalse(WaveRules.IsFinalWave(20, true, 20));
    }

    [Test]
    public void PoweredRoll_LeansTowardsEveryDangerousKindWithoutPilingIntoTheLast()
    {
        // Where each share of InfectedRules.BuildWave's roll starts: Standards with Latchers, Rushers, then
        // the dangerous kinds (Brute, Overloader, Sentinel, Corruptor)
        int[] from = { 0, 50, 75, 82, 90, 95 };
        int Share(int roll)
        {
            int share = 0;
            while (share + 1 < from.Length && roll >= from[share + 1]) share++;
            return share;
        }

        int[] plain = new int[from.Length], powered = new int[from.Length];
        int previous = 0;
        for (int roll = 0; roll < 100; roll++)
        {
            int leaned = InfectedRules.PoweredRoll(roll);
            Assert.GreaterOrEqual(leaned, previous, "rolls keep their order");
            Assert.Less(leaned, 100);
            previous = leaned;
            plain[Share(roll)]++;
            powered[Share(leaned)]++;
        }
        Assert.AreEqual(plain[0] - InfectedRules.PoweredRollBoost, powered[0], "Standards give up the boost");
        Assert.AreEqual(plain[1], powered[1], "Rushers keep their share");
        for (int kind = 2; kind < from.Length; kind++)
        {
            Assert.Greater(powered[kind], plain[kind], "every dangerous kind gains");
            Assert.LessOrEqual(powered[kind], plain[kind] * 2, "none more than doubles");
        }
    }

    [Test]
    public void DirectorSpecialSlots_CountALatcherOnlyWhenTheDirectorSentIt()
    {
        Assert.IsTrue(DirectorRules.TakesSpecialSlot(InfectedKind.Spitter, false));
        Assert.IsTrue(DirectorRules.TakesSpecialSlot(InfectedKind.Bloater, false));
        Assert.IsTrue(DirectorRules.TakesSpecialSlot(InfectedKind.Latcher, true));
        Assert.IsFalse(DirectorRules.TakesSpecialSlot(InfectedKind.Latcher, false), "a wave's own Latcher leaves the slots to the Director");
        Assert.IsFalse(DirectorRules.TakesSpecialSlot(InfectedKind.Standard, true));
    }
}
