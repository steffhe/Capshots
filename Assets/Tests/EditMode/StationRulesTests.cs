// Containment 09's modification stations, Weapon Overcharger and Scrap-activated arc traps
// (Core/StationRules); run by Unity EditMode tests.
using NUnit.Framework;

public class StationRulesTests
{
    [Test]
    public void Mods_AreAppendOnly_AndFitThePackedValue()
    {
        Assert.AreEqual(0, (int)CoopMod.ShieldPlus);
        Assert.AreEqual(5, (int)CoopMod.AmmoForge);
        Assert.AreEqual(6, (int)CoopMod.Overcharger);
        Assert.LessOrEqual(StationRules.ModCount, StationRules.MaxModKinds);
        for (int i = 0; i < StationRules.ModCount; i++)
        {
            ModDefinition definition = StationRules.Definition((CoopMod)i);
            Assert.IsNotEmpty(definition.Name);
            Assert.IsNotEmpty(definition.Description);
            Assert.That(definition.MaxLevel, Is.InRange(1, 15));
            Assert.Greater(definition.BaseCost, 0);
        }
    }

    [Test]
    public void Levels_PackIndependently_AndStopAtTheMaximum()
    {
        int packed = 0;
        packed = StationRules.AddLevel(packed, CoopMod.Overcharger);
        packed = StationRules.AddLevel(packed, CoopMod.ShieldPlus);
        packed = StationRules.AddLevel(packed, CoopMod.Overcharger);
        Assert.AreEqual(1, StationRules.Level(packed, CoopMod.ShieldPlus));
        Assert.AreEqual(2, StationRules.Level(packed, CoopMod.Overcharger));
        Assert.AreEqual(0, StationRules.Level(packed, CoopMod.AmmoForge));
        for (int i = 0; i < 5; i++) packed = StationRules.AddLevel(packed, CoopMod.Overcharger);
        Assert.AreEqual(StationRules.MaxOverchargeTier, StationRules.OverchargeTier(packed));
        Assert.AreEqual(1, StationRules.Level(packed, CoopMod.ShieldPlus));
    }

    [Test]
    public void Cost_RisesEachLevel_AndBuyingNeedsScrapAndPower()
    {
        int baseCost = StationRules.Definition(CoopMod.CapAmplifier).BaseCost;
        Assert.AreEqual(baseCost, StationRules.Cost(0, CoopMod.CapAmplifier));
        int levelOne = StationRules.AddLevel(0, CoopMod.CapAmplifier);
        Assert.AreEqual(baseCost * 2, StationRules.Cost(levelOne, CoopMod.CapAmplifier));
        Assert.IsTrue(StationRules.Definition(CoopMod.CapAmplifier).NeedsPower);
        Assert.IsFalse(StationRules.CanBuy(0, CoopMod.CapAmplifier, 100000, false), "powered stations are dark until power is restored");
        Assert.IsTrue(StationRules.CanBuy(0, CoopMod.CapAmplifier, baseCost, true));
        Assert.IsFalse(StationRules.CanBuy(0, CoopMod.CapAmplifier, baseCost - 1, true));
        Assert.IsTrue(StationRules.CanBuy(0, CoopMod.ShieldPlus, StationRules.Cost(0, CoopMod.ShieldPlus), false));

        int full = 0;
        for (int i = 0; i < StationRules.Definition(CoopMod.ShieldPlus).MaxLevel; i++) full = StationRules.AddLevel(full, CoopMod.ShieldPlus);
        Assert.AreEqual(0, StationRules.Cost(full, CoopMod.ShieldPlus));
        Assert.IsFalse(StationRules.CanBuy(full, CoopMod.ShieldPlus, 100000, true));
    }

    [Test]
    public void Effects_DoNothingUninstalled_AndHelpOnceInstalled()
    {
        Assert.AreEqual(100, StationRules.MaxHealth(100, 0));
        Assert.AreEqual(1f, StationRules.ChargeTimeScale(0));
        Assert.AreEqual(1f, StationRules.EnergyScale(0));
        Assert.AreEqual(0f, StationRules.ChainWindowBonus(0));
        int all = 0;
        for (int i = 0; i < StationRules.ModCount; i++) all = StationRules.AddLevel(StationRules.AddLevel(all, (CoopMod)i), (CoopMod)i);
        Assert.Greater(StationRules.MaxHealth(100, all), 100);
        Assert.That(StationRules.RegenDelayScale(all), Is.InRange(0.1f, 0.99f));
        Assert.That(StationRules.ChargeTimeScale(all), Is.InRange(0.1f, 0.99f));
        Assert.That(StationRules.ReviveTimeScale(all), Is.InRange(0.1f, 0.99f));
        Assert.Greater(StationRules.BleedOutScale(all), 1f);
        Assert.That(StationRules.RevivedHealthShare(all), Is.InRange(0.51f, 1f));
        Assert.Greater(StationRules.SpeedScale(all), 1f);
        Assert.Greater(StationRules.CapshotDamageScale(all), 1f);
        Assert.Greater(StationRules.EnergyScale(all), 1f);
    }

    [Test]
    public void Overcharger_ScalesWithTier_AndSustainedFireIsCapped()
    {
        Assert.AreEqual(0, StationRules.RicochetBounces(0));
        Assert.AreEqual(0, StationRules.PierceTargets(0));
        Assert.AreEqual(1f, StationRules.SustainedFireScale(10, 0));
        Assert.Greater(StationRules.RicochetBounces(3), StationRules.RicochetBounces(1));
        Assert.Greater(StationRules.ShockwaveDamage(2), StationRules.ShockwaveDamage(1));
        Assert.AreEqual(StationRules.SustainedFireScale(StationRules.SustainedFireMaxStreak, 3), StationRules.SustainedFireScale(500, 3));
        Assert.Greater(StationRules.SustainedFireScale(5, 3), StationRules.SustainedFireScale(5, 1));
        Assert.IsFalse(StationRules.CapshotBurst(2));
        Assert.IsTrue(StationRules.CapshotBurst(StationRules.MaxOverchargeTier));
        Assert.GreaterOrEqual(StationRules.RicochetDamage(1, 1), 1);
    }

    [Test]
    public void ArcTraps_NeedScrapPowerAWave_AndARestedTrap()
    {
        int cost = StationRules.TrapCost;
        Assert.IsTrue(StationRules.CanActivateTrap(cost, true, true, 0, 0));
        Assert.IsFalse(StationRules.CanActivateTrap(cost - 1, true, true, 0, 0));
        Assert.IsFalse(StationRules.CanActivateTrap(cost, false, true, 0, 0));
        Assert.IsFalse(StationRules.CanActivateTrap(cost, true, false, 0, 0));
        Assert.IsFalse(StationRules.CanActivateTrap(cost, true, true, 5, 0), "already running");
        Assert.IsFalse(StationRules.CanActivateTrap(cost, true, true, 0, 5), "cooling down");
    }

    [Test]
    public void CapAmplifier_WidensTheChainWindow()
    {
        float late = CoopRules.ChainWindow + 0.5f;
        Assert.AreEqual(1, CoopRules.NextChain(2, late, true));
        int amplified = StationRules.AddLevel(0, CoopMod.CapAmplifier);
        Assert.AreEqual(3, CoopRules.NextChain(2, late, true, CoopRules.ChainWindow + StationRules.ChainWindowBonus(amplified)));
    }
}
