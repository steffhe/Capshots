// Outbreak run progression and boss contracts (Core/CoopRules, InfectedRules); run by Unity EditMode tests.
using System.Linq;
using NUnit.Framework;

public class CoopRulesTests
{
    [Test]
    public void Upgrades_FitThePackedValue_AndAreDescribed()
    {
        Assert.LessOrEqual(CoopRules.UpgradeCount, CoopRules.MaxUpgradeKinds);
        for (int i = 0; i < CoopRules.UpgradeCount; i++)
        {
            UpgradeDefinition definition = CoopRules.Definition((CoopUpgrade)i);
            Assert.IsNotEmpty(definition.Name);
            Assert.IsNotEmpty(definition.Description);
            Assert.That(definition.MaxLevel, Is.InRange(1, 3));
            Assert.Greater(CoopRules.Cost((CoopUpgrade)i), 0);
        }
    }

    [Test]
    public void UpgradeValues_AreAppendOnly()
    {
        Assert.AreEqual(0, (int)CoopUpgrade.ReinforcedShell);
        Assert.AreEqual(8, (int)CoopUpgrade.EmergencyRepair);
        Assert.AreEqual(14, (int)CoopUpgrade.Scavenger);
        Assert.AreEqual(4, (int)InfectedKind.PatientZero);
        Assert.AreEqual(5, (int)InfectedKind.Overloader);
        Assert.AreEqual(6, (int)InfectedKind.Corruptor);
        Assert.AreEqual(4, (int)InfectedAttack.Explode);
        Assert.AreEqual(5, (int)InfectedAttack.Support);
        Assert.AreEqual(8, (int)ChallengeStat.OutbreakWaves);
    }

    [Test]
    public void Levels_PackIndependently_AndStopAtMax()
    {
        long packed = 0;
        packed = CoopRules.AddLevel(packed, CoopUpgrade.Scavenger);
        packed = CoopRules.AddLevel(packed, CoopUpgrade.ReinforcedShell);
        packed = CoopRules.AddLevel(packed, CoopUpgrade.ReinforcedShell);
        packed = CoopRules.AddLevel(packed, CoopUpgrade.ReinforcedShell);
        Assert.AreEqual(1, CoopRules.Level(packed, CoopUpgrade.Scavenger));
        Assert.AreEqual(CoopRules.Definition(CoopUpgrade.ReinforcedShell).MaxLevel, CoopRules.Level(packed, CoopUpgrade.ReinforcedShell));
        Assert.AreEqual(0, CoopRules.Level(packed, CoopUpgrade.FieldMedic));
        Assert.IsFalse(CoopRules.CanTake(packed, CoopUpgrade.Scavenger));
        Assert.AreEqual(3, CoopRules.TotalLevels(packed));
    }

    [Test]
    public void Offer_IsDeterministic_DistinctAndTakeable()
    {
        int seed = CoopRules.NameSeed("PILOT");
        Assert.AreEqual(seed, CoopRules.NameSeed("PILOT"));
        for (int wave = 0; wave < 30; wave++)
        {
            var offer = CoopRules.Offer(wave, 0, seed);
            Assert.AreEqual(CoopRules.OfferSize, offer.Count);
            Assert.AreEqual(offer.Count, offer.Distinct().Count());
            CollectionAssert.AreEqual(offer, CoopRules.Offer(wave, 0, seed));
            Assert.IsFalse(CoopRules.Offer(wave, 0, seed, 0, true).Exists(CoopRules.DuplicatesMod));
        }

        // Everything maxed but one upgrade: only that one can be offered
        long nearlyFull = 0;
        for (int i = 0; i < CoopRules.UpgradeCount; i++)
        {
            if ((CoopUpgrade)i == CoopUpgrade.LastStand) continue;
            for (int level = 0; level < CoopRules.Definition((CoopUpgrade)i).MaxLevel; level++)
                nearlyFull = CoopRules.AddLevel(nearlyFull, (CoopUpgrade)i);
        }
        CollectionAssert.AreEqual(new[] { CoopUpgrade.LastStand }, CoopRules.Offer(3, nearlyFull, seed));
        Assert.IsEmpty(CoopRules.Offer(3, CoopRules.AddLevel(nearlyFull, CoopUpgrade.LastStand), seed));
    }

    [Test]
    public void Offer_LeavesSquadCardsOutForASurvivorWhoIsAlone()
    {
        int seed = CoopRules.NameSeed("PILOT");
        for (int wave = 0; wave < 60; wave++)
        {
            var offer = CoopRules.Offer(wave, 0, seed, wave, false, true);
            Assert.AreEqual(CoopRules.OfferSize, offer.Count);
            Assert.IsFalse(offer.Exists(CoopRules.NeedsSquad), $"wave {wave}");
        }
        // Only squad cards left to take: nothing to offer alone, all of them with a squad
        long rest = 0;
        for (int i = 0; i < CoopRules.UpgradeCount; i++)
        {
            if (CoopRules.NeedsSquad((CoopUpgrade)i)) continue;
            for (int level = 0; level < CoopRules.Definition((CoopUpgrade)i).MaxLevel; level++)
                rest = CoopRules.AddLevel(rest, (CoopUpgrade)i);
        }
        Assert.IsEmpty(CoopRules.Offer(3, rest, seed, 0, false, true));
        Assert.AreEqual(CoopRules.OfferSize, CoopRules.Offer(3, rest, seed).Count);
    }

    [TestCase(0, 0f, true, 1)]
    [TestCase(1, 2f, true, 2)]
    [TestCase(4, 2.9f, true, 5)]
    [TestCase(4, 3.5f, true, 1)]
    [TestCase(4, 1f, false, 0)]
    public void CapshotChain_GrowsInsideTheWindow(int chain, float seconds, bool capshot, int expected)
    {
        Assert.AreEqual(expected, CoopRules.NextChain(chain, seconds, capshot));
    }

    [Test]
    public void KillScrap_FollowsTheRewardTable()
    {
        Assert.AreEqual(10, CoopRules.KillScrap(InfectedKind.Standard, false, false, 0, 1, 0));
        Assert.AreEqual(20, CoopRules.KillScrap(InfectedKind.Standard, true, false, 1, 1, 0));
        Assert.AreEqual(30, CoopRules.KillScrap(InfectedKind.Rusher, false, true, 0, 1, 0));
        Assert.AreEqual(50, CoopRules.KillScrap(InfectedKind.Brute, false, false, 0, 1, 0));
        Assert.AreEqual(CoopRules.BossScrap, CoopRules.KillScrap(InfectedKind.PatientZero, false, false, 0, 1, 0));
        // The chain multiplier caps at 3x
        Assert.AreEqual(60, CoopRules.KillScrap(InfectedKind.Standard, true, false, 5, 1, 0));
        // Multi-kill bonus, capped
        Assert.AreEqual(20, CoopRules.KillScrap(InfectedKind.Standard, false, false, 0, 2, 0));
        Assert.AreEqual(40, CoopRules.KillScrap(InfectedKind.Standard, false, false, 0, 9, 0));
        long scavenger = CoopRules.AddLevel(0, CoopUpgrade.Scavenger);
        Assert.AreEqual(13, CoopRules.KillScrap(InfectedKind.Standard, false, false, 0, 1, scavenger));
    }

    [Test]
    public void UpgradeEffects_ScaleOnlyWithTheirUpgrade()
    {
        Assert.AreEqual(100, CoopRules.MaxHealth(100, 0));
        long shell = CoopRules.AddLevel(CoopRules.AddLevel(0, CoopUpgrade.ReinforcedShell), CoopUpgrade.ReinforcedShell);
        Assert.AreEqual(150, CoopRules.MaxHealth(100, shell));
        Assert.AreEqual(1f, CoopRules.SpeedScale(shell));
        Assert.AreEqual(1.5f, CoopRules.ReviveSeconds(3f, CoopRules.AddLevel(0, CoopUpgrade.FieldMedic)), 0.0001f);
        // Guns start at GunStartScale against infected; their cards build it back up
        Assert.AreEqual(70, CoopRules.Damage(100, 0, CoopUpgrade.HeavyPellets, true, true));
        long pellets = CoopRules.AddLevel(0, CoopUpgrade.HeavyPellets);
        Assert.AreEqual(84, CoopRules.Damage(100, pellets, CoopUpgrade.HeavyPellets, false, false));
        Assert.AreEqual(70, CoopRules.Damage(100, pellets, CoopUpgrade.QuickDraw, false, false));
        long calibrated = CoopRules.AddLevel(pellets, CoopUpgrade.Calibration);
        Assert.AreEqual(78, CoopRules.Damage(100, calibrated, CoopUpgrade.QuickDraw, false, false));
        long headhunter = CoopRules.AddLevel(0, CoopUpgrade.Headhunter);
        Assert.AreEqual(91, CoopRules.Damage(100, headhunter, CoopUpgrade.QuickDraw, false, false, new CoopRules.HitContext { Headshot = true }));
        long momentum = CoopRules.AddLevel(0, CoopUpgrade.Momentum);
        Assert.AreEqual(91, CoopRules.Damage(100, momentum, CoopUpgrade.SustainedFire, false, false, new CoopRules.HitContext { MomentumHits = 50 }));
        long lastStand = CoopRules.AddLevel(0, CoopUpgrade.LastStand);
        Assert.AreEqual(135, CoopRules.Damage(100, lastStand, null, false, true));
        Assert.AreEqual(100, CoopRules.Damage(100, lastStand, null, false, false));
    }

    [Test]
    public void Records_KeepTheBestWavePerRunKind()
    {
        OutbreakRecords records = new OutbreakRecords();
        Assert.IsTrue(records.ClearWave(CoopDifficulty.Normal, false, 3));
        Assert.IsFalse(records.ClearWave(CoopDifficulty.Normal, false, 2));
        Assert.IsTrue(records.ClearWave(CoopDifficulty.Hard, false, 1));
        Assert.IsTrue(records.ClearWave(CoopDifficulty.Normal, true, 12));
        Assert.AreEqual(3, records.Best(CoopDifficulty.Normal, false));
        Assert.AreEqual(1, records.Best(CoopDifficulty.Hard, false));
        Assert.AreEqual(12, records.Best(CoopDifficulty.Hard, true));
        Assert.AreEqual(4, records.wavesCleared);
        records.FinishRun(true, 900);
        records.FinishRun(false, 300);
        Assert.AreEqual(1, records.victories);
        Assert.AreEqual(900, records.mostScrap);
    }

    [Test]
    public void BossWaves_OpenWithPatientZero()
    {
        for (int wave = 1; wave <= 20; wave++)
        {
            var composition = InfectedRules.BuildWave(wave, 2, CoopDifficulty.Normal);
            bool boss = wave % WaveRules.BossInterval == 0;
            Assert.AreEqual(boss, InfectedRules.IsBossWave(wave));
            Assert.AreEqual(boss, composition[0] == InfectedKind.PatientZero);
            Assert.AreEqual(boss ? 1 : 0, composition.Count(kind => kind == InfectedKind.PatientZero));
        }
    }

    [Test]
    public void BossHealth_ScalesWithSquadEncounterAndDifficulty()
    {
        int solo = InfectedRules.BossHealth(5, 1, CoopDifficulty.Normal);
        Assert.Greater(InfectedRules.BossHealth(5, 4, CoopDifficulty.Normal), solo);
        Assert.Greater(InfectedRules.BossHealth(10, 1, CoopDifficulty.Normal), solo);
        Assert.Greater(InfectedRules.BossHealth(5, 1, CoopDifficulty.Hard), solo);
    }

    [Test]
    public void BossAttack_AddsBoltsInPhaseTwo()
    {
        Assert.IsTrue(InfectedRules.BossAttack(1f, 3f, out InfectedAttack close));
        Assert.AreEqual(InfectedAttack.Shockwave, close);
        Assert.IsFalse(InfectedRules.BossAttack(1f, 15f, out _));
        Assert.IsTrue(InfectedRules.BossAttack(InfectedRules.BossPhaseTwo, 15f, out InfectedAttack far));
        Assert.AreEqual(InfectedAttack.Ranged, far);
        Assert.IsFalse(InfectedRules.BossAttack(0.2f, InfectedRules.BossBoltRange + 1f, out _));
    }

    [Test]
    public void Endless_KeepsScalingEnemiesPastTheFinalWave()
    {
        int last = InfectedRules.Health(InfectedKind.Standard, WaveRules.FinalWave, CoopDifficulty.Normal);
        Assert.Greater(InfectedRules.Health(InfectedKind.Standard, WaveRules.FinalWave + 5, CoopDifficulty.Normal), last);
        Assert.Greater(InfectedRules.Damage(InfectedKind.Standard, WaveRules.FinalWave + 5, CoopDifficulty.Normal),
            InfectedRules.Damage(InfectedKind.Standard, WaveRules.FinalWave, CoopDifficulty.Normal));
    }

    [Test]
    public void NewEnemies_UnlockOnTheirWaves_AndLeaveEarlierWavesAlone()
    {
        for (int wave = 1; wave <= 20; wave++)
        {
            for (int squad = 1; squad <= 4; squad++)
            {
                var composition = InfectedRules.BuildWave(wave, squad, CoopDifficulty.Normal);
                if (wave < 6) CollectionAssert.DoesNotContain(composition, InfectedKind.Overloader);
                if (wave < 9) CollectionAssert.DoesNotContain(composition, InfectedKind.Corruptor);
            }
        }
        var late = InfectedRules.BuildWave(12, 4, CoopDifficulty.Normal);
        CollectionAssert.Contains(late, InfectedKind.Overloader);
        CollectionAssert.Contains(late, InfectedKind.Corruptor);
        Assert.IsTrue(CoopRules.IsElite(InfectedKind.Corruptor));
        Assert.IsFalse(CoopRules.IsElite(InfectedKind.Overloader));
    }

    [Test]
    public void ContainmentFailure_BringsDangerousKindsEarly()
    {
        for (int squad = 1; squad <= 4; squad++)
        {
            CollectionAssert.DoesNotContain(InfectedRules.BuildWave(4, squad, CoopDifficulty.Normal), InfectedKind.Sentinel);
            CollectionAssert.Contains(InfectedRules.BuildWave(4, squad, CoopDifficulty.Normal, true), InfectedKind.Sentinel);
            CollectionAssert.DoesNotContain(InfectedRules.BuildWave(6, squad, CoopDifficulty.Normal), InfectedKind.Corruptor);
            CollectionAssert.Contains(InfectedRules.BuildWave(6, squad, CoopDifficulty.Normal, true), InfectedKind.Corruptor);
        }
    }

    [Test]
    public void DamageScrap_PaysTheSameTotalHoweverAnEnemyIsHit()
    {
        int health = 600, total = 0;
        foreach (int hit in new[] { 35, 120, 7, 260, 500 })
        {
            int after = System.Math.Max(0, health - hit);
            total += CoopRules.DamageScrap(health, after);
            health = after;
        }
        Assert.AreEqual(600 / CoopRules.DamageScrapHealth, total);
        Assert.AreEqual(0, CoopRules.DamageScrap(590, 510));
        Assert.AreEqual(0, CoopRules.DamageScrap(100, 120));
    }

    [Test]
    public void BossArmor_HalvesHullDamage_ThenTheCoreTakesExtraFromCapshots()
    {
        Assert.AreEqual(50, InfectedRules.BossHullDamage(100, 2, false));
        Assert.AreEqual(50, InfectedRules.BossHullDamage(100, 1, true));
        Assert.AreEqual(100, InfectedRules.BossHullDamage(100, 0, false));
        Assert.AreEqual(150, InfectedRules.BossHullDamage(100, 0, true));
        Assert.AreEqual(1, InfectedRules.BossHullDamage(1, 4, false));
        Assert.AreEqual(480, InfectedRules.BossPlateHealth(6000));
        Assert.AreEqual(50, InfectedRules.ShieldedDamage(100));
        Assert.AreEqual(1, InfectedRules.ShieldedDamage(1));
    }

    [Test]
    public void CoopAwards_GoToTheBestAtEachRole()
    {
        var players = new[]
        {
            new MatchAwards.Tally { actor = 1, name = "A", kills = 30, capshots = 12, revives = 0, downs = 2, scrapEarned = 900 },
            new MatchAwards.Tally { actor = 2, name = "B", kills = 10, capshots = 3, revives = 4, downs = 0, scrapEarned = 300 },
        };
        var awards = MatchAwards.ChooseCoop(players);
        Assert.AreEqual("A", awards.Single(a => a.title == "SHARPSHOOTER").name);
        Assert.AreEqual("A", awards.Single(a => a.title == "DRONE SLAYER").name);
        Assert.AreEqual("B", awards.Single(a => a.title == "LIFELINE").name);
        Assert.AreEqual("B", awards.Single(a => a.title == "UNTOUCHABLE").name);
        // Four revives and ten kills outrank raw scrap income under the normalized contribution formula.
        Assert.AreEqual("B", awards.Single(a => a.title == "MOST VALUABLE DRONE").name);
        Assert.AreEqual("70/100 CONTRIBUTION SCORE", awards.Single(a => a.title == "MOST VALUABLE DRONE").detail);
        Assert.IsEmpty(MatchAwards.ChooseCoop(new[] { players[0] }));
    }

    [Test]
    public void PoweredUpgradesCostLess()
    {
        Assert.AreEqual(CoopRules.Cost(CoopUpgrade.ReinforcedShell), CoopRules.Cost(CoopUpgrade.ReinforcedShell, false));
        Assert.AreEqual(48, CoopRules.Cost(CoopUpgrade.ReinforcedShell, true));
        Assert.AreEqual(88, CoopRules.Cost(CoopUpgrade.FieldMedic, true));
        Assert.AreEqual(136, CoopRules.Cost(CoopUpgrade.AdaptiveCore, true));
    }

    [Test]
    public void DoorsOpenOnceAndCostScrap()
    {
        ushort open = 0;
        Assert.IsTrue(CoopRules.IsDoorOpen(open, 0), "Sections behind no door are always open");
        Assert.IsFalse(CoopRules.IsDoorOpen(open, 1));
        Assert.IsFalse(CoopRules.CanBuyDoor(249, 250, open, 1));
        Assert.IsTrue(CoopRules.CanBuyDoor(250, 250, open, 1));
        open = CoopRules.OpenDoor(open, 1);
        Assert.IsTrue(CoopRules.IsDoorOpen(open, 1));
        Assert.IsFalse(CoopRules.IsDoorOpen(open, 2));
        Assert.IsFalse(CoopRules.CanBuyDoor(1000, 250, open, 1), "An open door can't be bought again");
        Assert.IsFalse(CoopRules.CanBuyDoor(1000, 0, open, 3), "Blast doors aren't for sale");
        Assert.IsFalse(CoopRules.CanBuyDoor(1000, 100, open, CoopRules.MaxDoorId + 1));
        Assert.AreEqual(open, CoopRules.OpenDoor(open, CoopRules.MaxDoorId + 1));
        open = CoopRules.OpenDoor(open, CoopRules.MaxDoorId);
        Assert.IsTrue(CoopRules.IsDoorOpen(open, CoopRules.MaxDoorId), "the highest Containment door fits in the mask");
        Assert.IsTrue(CoopRules.IsDoorOpen(open, 1), "opening a high-id door preserves earlier doors");
    }

    [Test]
    public void InfectedSpawnScore_PrefersHiddenEntrances_AtAMiddleDistance()
    {
        // Hidden beats seen at any distance, so a seen entrance is only a fallback
        Assert.Greater(CoopRules.InfectedSpawnScore(CoopRules.InfectedSpawnMinDistance, false, 0), CoopRules.InfectedSpawnScore(20f, true, 31));
        // Right on top of the squad and across the map both lose to the middle
        Assert.Greater(CoopRules.InfectedSpawnScore(18f, false, 0), CoopRules.InfectedSpawnScore(6f, false, 31));
        Assert.Greater(CoopRules.InfectedSpawnScore(18f, false, 0), CoopRules.InfectedSpawnScore(70f, false, 31));
        // Seen points still get a score, so a wave never stalls
        Assert.Greater(CoopRules.InfectedSpawnScore(20f, true, 0), float.MinValue);
        Assert.AreEqual(CoopRules.InfectedSpawnScore(15f, false, 3), CoopRules.InfectedSpawnScore(15f, false, 35));
    }

    [Test]
    public void GlitchDashes_BelongToTheirKinds_AndNeverOvershoot()
    {
        Assert.AreEqual(2, (int)InfectedMove.Dash);
        foreach (InfectedKind none in new[] { InfectedKind.PatientZero, InfectedKind.Overloader, InfectedKind.Corruptor, InfectedKind.EnergyNode })
            Assert.IsFalse(InfectedRules.TryDash(none, out _), none.ToString());
        Assert.IsTrue(InfectedRules.TryDash(InfectedKind.Sentinel, out DashDefinition evade));
        Assert.IsTrue(evade.Away);
        Assert.Less(evade.MaxRange, InfectedRules.Definition(InfectedKind.Sentinel).MinimumRange, "it blinks away from anyone inside its minimum range");
        foreach (InfectedKind kind in new[] { InfectedKind.Standard, InfectedKind.Rusher, InfectedKind.Brute })
        {
            Assert.IsTrue(InfectedRules.TryDash(kind, out DashDefinition dash));
            Assert.IsFalse(dash.Away);
            for (float distance = dash.MinRange; distance <= dash.MaxRange; distance += 0.5f)
                Assert.LessOrEqual(InfectedRules.DashSeconds(dash, distance) * dash.Speed, distance - dash.StopShort + 1e-3f, kind + " overshoots at " + distance);
            Assert.Less(InfectedRules.DashCooldown(dash, CoopDifficulty.Hard), InfectedRules.DashCooldown(dash, CoopDifficulty.Normal));
            Assert.Less(InfectedRules.DashTell(dash, CoopDifficulty.Hard), InfectedRules.DashTell(dash, CoopDifficulty.Normal));
        }
    }

    [Test]
    public void Weaving_IsForTheChasers_AndSwingsBothWays()
    {
        Assert.AreEqual(0f, InfectedRules.Weave(InfectedKind.Brute, 1.3f, 0.2f));
        Assert.AreEqual(0f, InfectedRules.Weave(InfectedKind.Sentinel, 1.3f, 0.2f));
        float period = 1f / InfectedRules.WeaveFrequency(InfectedKind.Rusher);
        Assert.Greater(InfectedRules.Weave(InfectedKind.Rusher, period * 0.25f, 0f), 0f);
        Assert.Less(InfectedRules.Weave(InfectedKind.Rusher, period * 0.75f, 0f), 0f);
        Assert.LessOrEqual(System.Math.Abs(InfectedRules.Weave(InfectedKind.Standard, 0.37f, 0.4f)), InfectedRules.WeaveAmount(InfectedKind.Standard) + 1e-5f);
        Assert.Greater(InfectedRules.StutterInterval(InfectedKind.Rusher), 0f);
        Assert.AreEqual(0f, InfectedRules.StutterInterval(InfectedKind.Brute));
    }

    [Test]
    public void Difficulties_KeepTheirSentValues_AndScaleInOrder()
    {
        // Sent as a room property and saved in records: append only
        Assert.AreEqual(0, (int)CoopDifficulty.Normal);
        Assert.AreEqual(1, (int)CoopDifficulty.Hard);
        Assert.AreEqual(2, (int)CoopDifficulty.Casual);
        Assert.AreEqual(3, (int)CoopDifficulty.Nightmare);
        CoopDifficulty[] order = InfectedRules.DifficultyOrder;
        Assert.AreEqual(4, order.Length);
        for (int i = 1; i < order.Length; i++)
        {
            CoopDifficulty easier = order[i - 1], harder = order[i];
            Assert.Greater(InfectedRules.Health(InfectedKind.Standard, 5, harder), InfectedRules.Health(InfectedKind.Standard, 5, easier));
            Assert.Greater(InfectedRules.Damage(InfectedKind.Standard, 5, harder), InfectedRules.Damage(InfectedKind.Standard, 5, easier));
            Assert.Greater(InfectedRules.BuildWave(4, 2, harder).Count, InfectedRules.BuildWave(4, 2, easier).Count);
            Assert.Greater(InfectedRules.BossHealth(5, 2, harder), InfectedRules.BossHealth(5, 2, easier));
            Assert.Less(InfectedRules.SpawnInterval(5, harder), InfectedRules.SpawnInterval(5, easier));
            Assert.Greater(InfectedRules.MaxActive(harder), InfectedRules.MaxActive(easier));
        }
    }

    [Test]
    public void Records_KeepABestWavePerDifficulty()
    {
        var records = new OutbreakRecords();
        Assert.IsTrue(records.ClearWave(CoopDifficulty.Casual, false, 4));
        Assert.IsTrue(records.ClearWave(CoopDifficulty.Nightmare, false, 2));
        Assert.AreEqual(4, records.Best(CoopDifficulty.Casual, false));
        Assert.AreEqual(2, records.Best(CoopDifficulty.Nightmare, false));
        Assert.AreEqual(0, records.Best(CoopDifficulty.Normal, false));
    }

    [Test]
    public void WaveModifiers_SkipEarlyBossAndQuestWaves_AndChangeTheWave()
    {
        bool any = false;
        for (int wave = 1; wave <= 40; wave++)
        {
            WaveModifier modifier = InfectedRules.WaveModifierFor(wave);
            if (wave < InfectedRules.FirstModifiedWave || InfectedRules.IsBossWave(wave)) Assert.AreEqual(WaveModifier.None, modifier);
            Assert.AreEqual(WaveModifier.None, InfectedRules.WaveModifierFor(wave, true));
            if (modifier == WaveModifier.None) continue;
            any = true;
            Assert.IsNotEmpty(InfectedRules.ModifierName(modifier));
            Assert.IsNotEmpty(InfectedRules.ModifierBlurb(modifier));
        }
        Assert.IsTrue(any);

        Assert.Greater(InfectedRules.BuildWave(7, 2, CoopDifficulty.Normal, false, WaveModifier.Swarm).Count,
            InfectedRules.BuildWave(7, 2, CoopDifficulty.Normal).Count);
        Assert.Less(InfectedRules.BuildWave(7, 2, CoopDifficulty.Normal, false, WaveModifier.Armoured).Count,
            InfectedRules.BuildWave(7, 2, CoopDifficulty.Normal).Count);
        Assert.Greater(InfectedRules.Health(InfectedKind.Standard, 7, CoopDifficulty.Normal, WaveModifier.Armoured),
            InfectedRules.Health(InfectedKind.Standard, 7, CoopDifficulty.Normal));
        Assert.Greater(InfectedRules.Speed(InfectedKind.Standard, 7, CoopDifficulty.Normal, WaveModifier.Swift),
            InfectedRules.Speed(InfectedKind.Standard, 7, CoopDifficulty.Normal));
        Assert.Greater(InfectedRules.ModifierScrap(WaveModifier.ScrapSurge), 1f);
    }
    [Test]
    public void SeededRunsAreRepeatableAndVaryAcrossSeeds()
    {
        var first = InfectedRules.BuildWave(12, 2, CoopDifficulty.Normal, true, WaveModifier.None, 123);
        CollectionAssert.AreEqual(first, InfectedRules.BuildWave(12, 2, CoopDifficulty.Normal, true, WaveModifier.None, 123));
        bool different = false;
        for (int seed = 124; seed < 135; seed++)
            if (!System.Linq.Enumerable.SequenceEqual(first, InfectedRules.BuildWave(12, 2, CoopDifficulty.Normal, true, WaveModifier.None, seed))) different = true;
        Assert.IsTrue(different);
        CollectionAssert.AreEqual(CoopRules.Offer(5, 0, 42, 123), CoopRules.Offer(5, 0, 42, 123));
        for (int wave = 5; wave <= 20; wave += 5)
            Assert.AreEqual(WaveModifier.None, InfectedRules.WaveModifierFor(wave, false, 123));
    }
    // A reproducible gross-income baseline using the real wave and reward rules.
    // No player purchases, deaths, missed shots, chains or quest bonuses are assumed.
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void ContainmentEconomyBaseline(int squad)
    {
        int cumulative = 0;
        for (int wave = 1; wave <= WaveRules.FacilityFinalWave; wave++)
        {
            var modifier = InfectedRules.WaveModifierFor(wave, false, 123);
            int income = 0;
            foreach (var kind in InfectedRules.BuildWave(wave, squad, CoopDifficulty.Normal, wave >= 7, modifier, 123))
            {
                int health = kind == InfectedKind.PatientZero
                    ? InfectedRules.BossHealth(wave, squad, CoopDifficulty.Normal)
                    : InfectedRules.Health(kind, wave, CoopDifficulty.Normal, modifier);
                income += CoopRules.DamageScrap(health, 0);
                income += (int)System.Math.Ceiling(CoopRules.KillScrap(kind, false, false, 0, 1, 0) * InfectedRules.ModifierScrap(modifier));
            }
            Assert.Greater(income, 0);
            cumulative += income;
            TestContext.WriteLine($"Squad {squad}: wave {wave}, gross {income}, cumulative {cumulative}, mean per player {cumulative / squad}");
        }
    }
    [Test]
    public void ContainmentBossRolesRotateAndQuestKeepsPatientZero()
    {
        Assert.AreEqual(BossVariant.Warden, InfectedRules.BossVariantFor(5, true, false));
        Assert.AreEqual(BossVariant.Overseer, InfectedRules.BossVariantFor(10, true, false));
        Assert.AreEqual(BossVariant.HiveMind, InfectedRules.BossVariantFor(15, true, false));
        Assert.AreEqual(BossVariant.Warden, InfectedRules.BossVariantFor(20, true, false));
        Assert.AreEqual(BossVariant.PatientZero, InfectedRules.BossVariantFor(10, true, true));
        Assert.AreEqual(BossVariant.PatientZero, InfectedRules.BossVariantFor(10, false, false));
        Assert.IsTrue(InfectedRules.VariantBossAttack(BossVariant.Warden, 1f, 7f, out InfectedAttack attack));
        Assert.AreEqual(InfectedAttack.Shockwave, attack);
        Assert.IsFalse(InfectedRules.VariantBossAttack(BossVariant.Warden, 0.2f, 15f, out _));
        Assert.IsTrue(InfectedRules.VariantBossAttack(BossVariant.Overseer, 1f, 15f, out attack));
        Assert.AreEqual(InfectedAttack.Ranged, attack);
        Assert.Greater(InfectedRules.BossVariantSummonSeconds(BossVariant.HiveMind), 0f);
    }
    [Test]
    public void EncounterSelectionRespectsProgressionAndQuest()
    {
        for (int seed = 1; seed < 80; seed++)
        {
            Assert.AreEqual(WaveEncounter.None, InfectedRules.EncounterFor(2, seed, true, true));
            Assert.AreEqual(WaveEncounter.None, InfectedRules.EncounterFor(10, seed, true, true));
            Assert.AreEqual(WaveEncounter.None, InfectedRules.EncounterFor(8, seed, true, true, true));
            Assert.AreEqual(WaveEncounter.None, InfectedRules.EncounterFor(8, seed, false, true));
            var encounter = InfectedRules.EncounterFor(3, seed, true, false);
            Assert.IsTrue(encounter == WaveEncounter.None || encounter == WaveEncounter.Breach || encounter == WaveEncounter.HuntingParty);
            Assert.AreEqual(encounter, InfectedRules.EncounterFor(3, seed, true, false));
        }
    }

    [Test]
    public void SpecialWaveCompositionStillHonorsThreatBudgetAndUnlocks()
    {
        foreach (WaveEncounter encounter in System.Enum.GetValues(typeof(WaveEncounter)))
        {
            var wave = InfectedRules.BuildWave(12, 4, CoopDifficulty.Normal, false, WaveModifier.None, 123, encounter);
            Assert.AreEqual(WaveRules.Budget(12, 4), System.Linq.Enumerable.Sum(wave, kind => InfectedRules.Definition(kind).ThreatCost));
        }
        Assert.AreEqual(InfectedKind.Overloader, InfectedRules.EncounterKind(WaveEncounter.ChainReaction, 10, 6, InfectedKind.Standard));
        Assert.AreEqual(InfectedKind.Standard, InfectedRules.EncounterKind(WaveEncounter.ChainReaction, 10, 3, InfectedKind.Standard));
        Assert.AreEqual(2, InfectedRules.SpawnCount(10, 10, CoopDifficulty.Normal, WaveEncounter.Breach));
    }
    [Test]
    public void BarricadesDelayAtMostThreeSpawnAttemptsAndRepairOnlyInPreparation()
    {
        int hp = CoopRules.BarricadeMaxIntegrity;
        for (int i = 0; i < 3; i++) hp = CoopRules.DamageBarricade(hp);
        Assert.AreEqual(0, hp);
        Assert.AreEqual(0, CoopRules.DamageBarricade(hp));
        Assert.IsTrue(CoopRules.CanRepairBarricade(0, 60, true));
        Assert.IsFalse(CoopRules.CanRepairBarricade(0, 59, true));
        Assert.IsFalse(CoopRules.CanRepairBarricade(0, 60, false));
        Assert.IsFalse(CoopRules.CanRepairBarricade(3, 60, true));
    }
    [Test]
    public void FacilityUtilitiesAndContractsHaveBoundedRules()
    {
        Assert.IsTrue(FacilityRules.CanActivate(150, FacilityUtility.Turret, true, true, 0, 0));
        Assert.IsFalse(FacilityRules.CanActivate(149, FacilityUtility.Turret, true, true, 0, 0));
        Assert.IsFalse(FacilityRules.CanActivate(150, FacilityUtility.Turret, false, true, 0, 0));
        Assert.IsFalse(FacilityRules.CanActivate(150, FacilityUtility.Turret, true, false, 0, 0));
        Assert.IsFalse(FacilityRules.CanActivate(150, FacilityUtility.Turret, true, true, 1, 0));
        Assert.IsFalse(FacilityRules.CanActivate(150, FacilityUtility.Turret, true, true, 0, 1));
        Assert.IsTrue(FacilityRules.CanActivate(100, FacilityUtility.Repair, true, false, 0, 0));
        Assert.IsTrue(FacilityRules.ContractAvailable(0, 0, 1));
        Assert.IsFalse(FacilityRules.ContractAvailable(2, 0, 1));
        Assert.IsFalse(FacilityRules.ContractAvailable(0, 1, 1));
        Assert.AreEqual(11, FacilityRules.ContractProgress(10, true, false, true));
        Assert.AreEqual(10, FacilityRules.ContractProgress(10, true, true, true));
        Assert.AreEqual(10, FacilityRules.ContractProgress(10, true, false, false));
        Assert.IsFalse(FacilityRules.ContractSucceeded(FacilityContract.Recovery, 1, 1000, 0));
        Assert.IsTrue(FacilityRules.ContractSucceeded(FacilityContract.Recovery, 2, 1000, 0));
        Assert.IsTrue(FacilityRules.ContractSucceeded(FacilityContract.Communications, 1000, 1000, 0));
        Assert.IsFalse(FacilityRules.ContractSucceeded(FacilityContract.Lockdown, 1000, 1000, 7));
        Assert.IsTrue(FacilityRules.ContractSucceeded(FacilityContract.Lockdown, 1000, 1000, 8));
    }
    [TestCase(1, 6, 8, 10)]
    [TestCase(2, 8, 11, 14)]
    [TestCase(3, 10, 14, 17)]
    [TestCase(4, 12, 16, 20)]
    public void ActivePressureScalesProportionally(int squad, int normal, int hard, int nightmare)
    {
        Assert.AreEqual(normal, FacilityBalance.ActiveLimit(12, squad));
        Assert.AreEqual(hard, FacilityBalance.ActiveLimit(16, squad));
        Assert.AreEqual(nightmare, FacilityBalance.ActiveLimit(20, squad));
    }

    [Test]
    public void CasualRouteFundCompensatesForLowerEnemyIncome()
    {
        Assert.AreEqual(0, FacilityBalance.WaveFund(0, CoopDifficulty.Casual));
        Assert.AreEqual(157, FacilityBalance.WaveFund(1, CoopDifficulty.Casual));
        Assert.AreEqual(375, FacilityBalance.WaveFund(20, CoopDifficulty.Casual));
        foreach (var difficulty in new[] { CoopDifficulty.Normal, CoopDifficulty.Hard, CoopDifficulty.Nightmare })
            Assert.AreEqual(FacilityBalance.WaveFund(8), FacilityBalance.WaveFund(8, difficulty));
    }

    [TestCase(1, CoopDifficulty.Casual, 4.5f, 1)]
    [TestCase(1, CoopDifficulty.Normal, 3.5f, 1)]
    [TestCase(1, CoopDifficulty.Hard, 3f, 1)]
    [TestCase(1, CoopDifficulty.Nightmare, 2.5f, 1)]
    [TestCase(4, CoopDifficulty.Normal, 2f, 2)]
    [TestCase(4, CoopDifficulty.Nightmare, 2f, 2)]
    public void ExtractionPressureRespectsSquadAndDifficulty(int squad, CoopDifficulty difficulty, float interval, int burst)
    {
        Assert.AreEqual(interval, FacilityBalance.ExtractionInterval(squad, difficulty));
        Assert.AreEqual(burst, FacilityBalance.ExtractionBurst(squad));
    }

    [Test]
    public void ShieldedBossIsDeprioritizedComparedWithEnergyNodes()
    {
        Assert.Greater(SquadCombatRules.TargetWeight(InfectedKind.PatientZero, true, false, 5f), 1f);
        Assert.Less(SquadCombatRules.TargetWeight(InfectedKind.EnergyNode, false, false, 10f), 1f);
        Assert.AreEqual(1f, SquadCombatRules.TargetWeight(InfectedKind.PatientZero, false, false, 5f));
    }

    [Test]
    public void FacilityFundAndDoorCostsRemainBounded()
    {
        Assert.AreEqual(400, FacilityBalance.DoorCost(1, 750));
        Assert.AreEqual(600, FacilityBalance.DoorCost(3, 1000));
        Assert.AreEqual(1500, FacilityBalance.DoorCost(9, 2000));
        Assert.AreEqual(0, FacilityBalance.DoorCost(1, 0));
        Assert.AreEqual(123, FacilityBalance.DoorCost(99, 123));
        Assert.AreEqual(0, FacilityBalance.WaveFund(0));
        Assert.AreEqual(125, FacilityBalance.WaveFund(1));
        Assert.AreEqual(300, FacilityBalance.WaveFund(20));
        Assert.AreEqual(FacilityBalance.MaximumFund, FacilityBalance.AddFund(1750, 300));
        Assert.AreEqual(20, FacilityBalance.Contribution(50, 20));
        Assert.AreEqual(0, FacilityBalance.Contribution(50, -1));
    }

    [Test]
    public void ContainmentScalesByEffectiveSquadAndItsOwnFinalWave()
    {
        Assert.AreEqual(1, FacilityBalance.EffectiveSquad(1, 0));
        Assert.AreEqual(3, FacilityBalance.EffectiveSquad(1, 3));
        Assert.AreEqual(3, FacilityBalance.EffectiveSquad(2, 2));
        Assert.AreEqual(4, FacilityBalance.EffectiveSquad(4, 0));
        Assert.AreEqual(6, FacilityBalance.ActiveLimit(12, 1));
        Assert.AreEqual(12, FacilityBalance.ActiveLimit(12, 4));
        Assert.AreEqual(1, InfectedRules.SpawnCount(20, 5, CoopDifficulty.Normal, WaveEncounter.Breach, 6));
        Assert.AreEqual(0, InfectedRules.SpawnCount(20, 6, CoopDifficulty.Normal, WaveEncounter.Breach, 6));
        int normal = InfectedRules.Health(InfectedKind.Standard, 20, CoopDifficulty.Normal);
        int facility = InfectedRules.Health(InfectedKind.Standard, 20, CoopDifficulty.Normal, WaveModifier.None, WaveRules.FacilityFinalWave);
        Assert.Less(facility, normal);
        Assert.Greater(InfectedRules.Health(InfectedKind.Standard, 21, CoopDifficulty.Normal, WaveModifier.None, WaveRules.FacilityFinalWave), facility);
        Assert.Less(InfectedRules.Damage(InfectedKind.Standard, 20, CoopDifficulty.Normal, WaveRules.FacilityFinalWave), InfectedRules.Damage(InfectedKind.Standard, 20, CoopDifficulty.Normal));
    }

    // Conservative gross-income model: no capshots, chains, multi-kills, utility/quest rewards,
    // deaths or misses. A basic 60-scrap card per human per wave, team purchases in route order.
    // Prints route milestones, balances and wave sizes for CI; this is not a runtime playtest.
    [TestCase(1, 0)]
    [TestCase(1, 3)]
    [TestCase(2, 2)]
    [TestCase(4, 0)]
    public void FacilityRouteEconomyScenario(int humans, int bots)
    {
        int squad = FacilityBalance.EffectiveSquad(humans, bots);
        int fund = FacilityBalance.StartingFund, personal = 0, gate = 0;
        int[] route = { 1, 3, 5, 4, 2, 6, 10, 12, 9 };
        int[] openedAt = new int[route.Length];
        for (int wave = 1; wave <= WaveRules.FacilityFinalWave; wave++)
        {
            bool powered = gate >= 3;
            var encounter = InfectedRules.EncounterFor(wave, 123, true, powered);
            var modifier = encounter == WaveEncounter.None ? InfectedRules.WaveModifierFor(wave, false, 123) : WaveModifier.None;
            var composition = InfectedRules.BuildWave(wave, squad, CoopDifficulty.Normal, powered, modifier, 123, encounter);
            foreach (var kind in composition)
            {
                int hp = kind == InfectedKind.PatientZero
                    ? (int)System.Math.Round(InfectedRules.BossHealth(wave, squad, CoopDifficulty.Normal) * InfectedRules.BossVariantHealthScale(InfectedRules.BossVariantFor(wave, true, false)))
                    : InfectedRules.Health(kind, wave, CoopDifficulty.Normal, modifier, WaveRules.FacilityFinalWave);
                personal += CoopRules.DamageScrap(hp, 0);
                personal += (int)System.Math.Ceiling(CoopRules.KillScrap(kind, false, false, 0, 1, 0) * InfectedRules.ModifierScrap(modifier));
            }
            personal -= System.Math.Min(personal, humans * 60);
            fund = FacilityBalance.AddFund(fund, FacilityBalance.WaveFund(wave));
            while (gate < route.Length)
            {
                int price = FacilityBalance.DoorCost(route[gate], 1);
                if (fund + personal < price) break;
                int shared = FacilityBalance.Contribution(fund, price);
                fund -= shared; personal -= price - shared;
                openedAt[gate++] = wave;
            }
            Assert.GreaterOrEqual(personal, 0);
            Assert.GreaterOrEqual(fund, 0);
            TestContext.WriteLine($"Humans {humans}, bots {bots}, wave {wave}: enemies {composition.Count}, fund {fund}, personal pool {personal}, route gates {gate}/{route.Length}");
        }
        Assert.Greater(openedAt[0], 0);
        Assert.LessOrEqual(openedAt[0], 3);
        Assert.Greater(openedAt[1], 0);
        Assert.LessOrEqual(openedAt[1], 5);
        Assert.Greater(openedAt[2], 0);
        Assert.LessOrEqual(openedAt[2], 8);
        TestContext.WriteLine("Affordability milestones: " + string.Join(", ", openedAt));
    }
    [Test]
    public void ContainmentRewardGatesAreIndependentAndRecordsOnlyImprove()
    {
        var records = new OutbreakRecords { patientZeroOperations = 1 };
        Assert.IsTrue(Hats.Earned(Hats.PatientZeroCrown, records));
        Assert.IsFalse(Hats.Earned(Hats.ArchiveCap, records));
        Assert.IsFalse(Hats.Earned(Hats.EvacuationCap, records));
        for (int n = 0; n < SecretRules.ArchiveCount; n++) Assert.IsTrue(records.CollectArchive(n));
        Assert.IsFalse(records.CollectArchive(0));
        Assert.IsFalse(records.ArchiveCapEarned);
        records.containmentPuzzleCompletions++;
        Assert.IsTrue(records.ArchiveCapEarned);
        records.RecordExtraction(CoopDifficulty.Hard, 500);
        records.RecordExtraction(CoopDifficulty.Hard, 600);
        Assert.AreEqual(500, records.fastestExtractionHard);
        Assert.IsTrue(records.EvacuationCapEarned);
        Assert.IsFalse(records.NightmareCapEarned);
        records.RecordExtraction(CoopDifficulty.Nightmare, 700);
        Assert.IsTrue(records.NightmareCapEarned);
    }
    [Test]
    public void RelayPuzzleIsDeterministicAndRequiresCorrectSequence()
    {
        for (int seed = 0; seed < 12; seed++)
        {
            int progress = 0, seen = 0;
            for (int step = 0; step < SecretRules.RelayCount; step++)
            {
                int relay = SecretRules.RelayAt(seed, step);
                Assert.AreEqual(0, seen & (1 << relay));
                seen |= 1 << relay;
                progress = SecretRules.NextRelay(seed, progress, relay);
                Assert.AreEqual(step + 1, progress);
            }
            Assert.AreEqual(7, seen);
            Assert.AreEqual(0, SecretRules.NextRelay(seed, 0, SecretRules.RelayAt(seed, 1)));
        }
    }
    [Test]
    public void EncounterReliabilityPreservesBudgetAndAllowsRecovery()
    {
        Assert.AreEqual(2, EncounterReliability.SpawnSlots(8, 6, 4));
        Assert.AreEqual(0, EncounterReliability.SpawnSlots(8, 9, 4));
        Assert.IsFalse(EncounterReliability.AllowFallback(3, 0));
        Assert.IsTrue(EncounterReliability.AllowFallback(4, 0));
        Assert.IsFalse(EncounterReliability.AllowFallback(4, 1));
        Assert.IsFalse(EncounterReliability.CanEndWave(0, 0, true, false));
        Assert.IsFalse(EncounterReliability.CanEndWave(0, 0, false, true));
        Assert.IsTrue(EncounterReliability.CanEndWave(0, 0, false, false));
        Assert.AreEqual(11, EncounterReliability.NextStall(10, false, true, true));
        Assert.AreEqual(0, EncounterReliability.NextStall(10, true, true, true));
        Assert.AreEqual(0, EncounterReliability.NextStall(10, false, true, false));
    }
    [TestCase(0f, 1.2f, false)]
    [TestCase(4f, 2f, false)]
    [TestCase(6.25f, 0f, true)]
    [TestCase(0f, 4f, true)]
    [TestCase(0f, -4f, true)]
    public void RecoverySpawnRequiresSafeHorizontalSeparationOnSameDeck(float squaredDistance, float vertical, bool expected)
    {
        Assert.AreEqual(expected, EncounterReliability.RecoverySeparated(squaredDistance, vertical));
    }

    [Test]
    public void MigrationTimerSnapshotsDoNotConsumeReconnectGrace()
    {
        Assert.AreEqual(-1f, EncounterReliability.TimerRemaining(false, 0f, 12f));
        Assert.AreEqual(7f, EncounterReliability.TimerRemaining(true, 19f, 12f));
        Assert.AreEqual(7f, EncounterReliability.TimerRemaining(true, 10f, 3f));
        Assert.AreEqual(0f, EncounterReliability.TimerRemaining(true, 1f, 3f));
    }
    [Test]
    public void ContainmentBest_IsSeparateFromGeneralRecordsAndDifficulty()
    {
        var records = new OutbreakRecords();
        records.ClearWave(CoopDifficulty.Hard, false, 30);
        records.RecordContainmentWave(CoopDifficulty.Hard, false, 17);
        records.RecordContainmentWave(CoopDifficulty.Hard, false, 12);
        records.RecordContainmentWave(CoopDifficulty.Normal, true, 25);
        Assert.AreEqual(17, records.ContainmentBest(CoopDifficulty.Hard, false));
        Assert.AreEqual(0, records.ContainmentBest(CoopDifficulty.Normal, false));
        Assert.AreEqual(25, records.ContainmentBest(CoopDifficulty.Hard, true));
        Assert.AreEqual(30, records.Best(CoopDifficulty.Hard, false));
    }

    [Test]
    public void EndlessWavePastBudgetLimitStillBuildsDeterministicBossWave()
    {
        int wave = WaveRules.MaxWave + 1;
        var composition = InfectedRules.BuildWave(wave, 1, CoopDifficulty.Normal, true, WaveModifier.None, 123);
        Assert.IsNotEmpty(composition);
        Assert.AreEqual(InfectedKind.PatientZero, composition[0]);
        CollectionAssert.AreEqual(composition, InfectedRules.BuildWave(wave, 1, CoopDifficulty.Normal, true, WaveModifier.None, 123));
    }

    [Test]
    public void RunReceiptsAreIdempotentAndIndependentAcrossRuns()
    {
        var records = new OutbreakRecords();
        var receipt = records.Receipt(123L);
        Assert.AreEqual(4, receipt.TakeWaves(4));
        Assert.AreEqual(0, receipt.TakeWaves(4));
        Assert.AreEqual(0, receipt.TakeWaves(2));
        Assert.AreEqual(2, receipt.TakeWaves(6));
        Assert.AreEqual(2, receipt.TakeContracts(3));
        Assert.AreEqual(1, receipt.TakeContracts(7));
        Assert.AreEqual(0, receipt.TakeContracts(3));
        Assert.AreEqual(2, receipt.TakeBosses(2));
        Assert.AreEqual(0, receipt.TakeBosses(2));
        receipt.extraction = true;
        Assert.IsTrue(records.Receipt(123L).extraction);
        Assert.IsFalse(records.Receipt(124L).extraction);
    }
    [Test]
    public void SquadCombatPrioritiesAndReviveChecks()
    {
        Assert.IsTrue(SquadCombatRules.ReviveReachable(4f, 0.5f, 3f, true));
        Assert.IsFalse(SquadCombatRules.ReviveReachable(4f, 2f, 3f, true));
        Assert.IsFalse(SquadCombatRules.ReviveReachable(1f, 0f, 3f, false));
        Assert.Less(SquadCombatRules.TargetWeight(InfectedKind.EnergyNode, false, false, 10f), 1f);
        Assert.Less(SquadCombatRules.TargetWeight(InfectedKind.Overloader, false, true, 5f), 1f);
        Assert.Greater(SquadCombatRules.TargetWeight(InfectedKind.Standard, true, false, 5f), 1f);
        Assert.IsFalse(SquadCombatRules.ShouldRepath(1f, true, false));
        Assert.IsTrue(SquadCombatRules.ShouldRepath(1f, false, false));
    }
    [Test]
    public void InfectedDecisionsStaggerAndSpreadPressure()
    {
        Assert.Greater(SquadCombatRules.DecisionSeconds(InfectedKind.Standard, 7), SquadCombatRules.DecisionSeconds(InfectedKind.Standard, 0));
        Assert.Less(SquadCombatRules.DecisionSeconds(InfectedKind.Rusher, 0), SquadCombatRules.DecisionSeconds(InfectedKind.Standard, 0));
        Assert.Greater(SquadCombatRules.PursuitScore(100f, 0f, 4, false, true), SquadCombatRules.PursuitScore(100f, 0f, 0, false, true));
        Assert.Less(SquadCombatRules.PursuitScore(100f, 0f, 0, true, true), 100f);
        Assert.Greater(SquadCombatRules.PursuitScore(100f, 4f, 0, false, true), 100f);
        Assert.IsTrue(SquadCombatRules.BossWantsSpace(BossVariant.Overseer, 8f));
        Assert.IsFalse(SquadCombatRules.BossWantsSpace(BossVariant.Overseer, 10f));
        Assert.IsFalse(SquadCombatRules.BossWantsSpace(BossVariant.Warden, 3f));
        Assert.IsTrue(SquadCombatRules.BossWantsSpace(BossVariant.HiveMind, 4f));
    }
    [Test]
    public void BreachWarningPrecedesOpeningAndReadyWindowExpires()
    {
        Assert.IsFalse(BreachStageRules.Ready(36));
        Assert.IsFalse(BreachStageRules.Open(36, 16));
        Assert.IsTrue(BreachStageRules.Open(16, 16));
        Assert.AreEqual(-480, BreachStageRules.Advance(1, 480));
        Assert.IsTrue(BreachStageRules.Ready(-480));
        Assert.AreEqual(0, BreachStageRules.Advance(-1, 480));
        Assert.Greater(BreachStageRules.Priority(-1), BreachStageRules.Priority(1));
    }
    [Test]
    public void UtilityPulseBudgetsAndSquadRepairAreBounded()
    {
        Assert.AreEqual(1800, FacilityRules.Duration(FacilityUtility.Turret) * FacilityRules.Damage(FacilityUtility.Turret));
        Assert.AreEqual(2100, FacilityRules.Duration(FacilityUtility.Discharge) * FacilityRules.Damage(FacilityUtility.Discharge) * FacilityRules.PulseTargets(FacilityUtility.Discharge));
        Assert.AreEqual(140, FacilityRules.RepairedHealth(60, 200));
        Assert.AreEqual(200, FacilityRules.RepairedHealth(190, 200));
        Assert.IsTrue(FacilityRules.IsUtilityWeapon(FacilityRules.Name(FacilityUtility.Turret)));
        Assert.IsFalse(FacilityRules.IsUtilityWeapon("Pistol"));
    }

    [Test]
    public void DifficultySummary_ComesFromTheDifficultyTable()
    {
        StringAssert.Contains("HEALTH 100%", InfectedRules.DifficultySummary(CoopDifficulty.Normal));
        StringAssert.Contains($"UP TO {WaveRules.MaxActive} AT ONCE", InfectedRules.DifficultySummary(CoopDifficulty.Normal));
        StringAssert.Contains("HEALTH 80%", InfectedRules.DifficultySummary(CoopDifficulty.Casual));
        StringAssert.Contains("DAMAGE 65%", InfectedRules.DifficultySummary(CoopDifficulty.Casual));
        StringAssert.Contains("DAMAGE 150%", InfectedRules.DifficultySummary(CoopDifficulty.Nightmare));
    }

    [Test]
    public void ScrapLedger_TotalsBySourceAndSink_AndSplitsBots()
    {
        var ledger = new ScrapLedger();
        Assert.IsTrue(ledger.Empty);
        ledger.Earn(ScrapSource.Kill, 30, false);
        ledger.Earn(ScrapSource.Kill, 20, true);
        ledger.Earn(ScrapSource.Fund, 150, false);
        ledger.Earn(ScrapSource.Damage, -5, false);
        ledger.Spend(ScrapSink.DoorFund, 400, false);
        ledger.Spend(ScrapSink.Door, 50, true);
        Assert.AreEqual(50, ledger.Earned(ScrapSource.Kill));
        Assert.AreEqual(0, ledger.Earned(ScrapSource.Damage), "negative amounts are ignored");
        Assert.AreEqual(200, ledger.TotalEarned);
        Assert.AreEqual(450, ledger.TotalSpent);
        Assert.AreEqual(20, ledger.BotEarned);
        Assert.AreEqual(50, ledger.BotSpent);
        Assert.AreEqual("earn_kill", ScrapLedger.Key(ScrapSource.Kill));
        Assert.AreEqual("spend_door_fund", ScrapLedger.Key(ScrapSink.DoorFund));
        ledger.Clear();
        Assert.IsTrue(ledger.Empty);
        Assert.AreEqual(0, ledger.BotEarned);
    }

    [Test]
    public void OutbreakEconomy_IsTheSourceOfEveryPrice()
    {
        Assert.AreEqual(OutbreakEconomy.Overcharger * 2, StationRules.Cost(StationRules.AddLevel(0, CoopMod.Overcharger), CoopMod.Overcharger));
        Assert.AreEqual(OutbreakEconomy.DoorPrices[3], FacilityBalance.DoorCost(3, 1));
        Assert.AreEqual(OutbreakEconomy.TacticalConsole, FacilityRules.Cost(FacilityUtility.Turret));
        Assert.AreEqual(OutbreakEconomy.CheapConsole, FacilityRules.Cost(FacilityUtility.Scanner));
        Assert.AreEqual(OutbreakEconomy.EpicCard, CoopRules.Cost(UpgradeRarity.Epic));
        Assert.AreEqual(OutbreakEconomy.WaveFundBase + OutbreakEconomy.WaveFundPerWave * OutbreakEconomy.WaveFundGrowthWaves, FacilityBalance.WaveFund(30));
        Assert.AreEqual(CoopRules.MaxDoorId + 1, OutbreakEconomy.DoorPrices.Length);
    }
}
