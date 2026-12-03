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
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(11, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => WaveRules.Budget(1, 5));
    }
}
