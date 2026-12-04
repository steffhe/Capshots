// Outbreak's pure pacing contract; run by Unity EditMode tests.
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
}
