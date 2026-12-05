using System.Linq;
using NUnit.Framework;
using UnityEngine;

// Containment 09's main quest (QuestRules) and the quest's four-phase Patient Zero (InfectedRules)
public class QuestRulesTests
{
    [Test]
    public void EnergyNode_IsAppendedAndNeverRolledIntoAWave()
    {
        Assert.AreEqual(7, (int)InfectedKind.EnergyNode);
        for (int wave = 1; wave <= 40; wave++)
        {
            for (int squad = 1; squad <= WaveRules.MaxSurvivors; squad++)
                CollectionAssert.DoesNotContain(InfectedRules.BuildWave(wave, squad, CoopDifficulty.Hard, true), InfectedKind.EnergyNode);
        }
    }

    [Test]
    public void Step_FollowsTheOperationInOrder()
    {
        Assert.AreEqual(QuestStep.RestorePower, QuestRules.Step(false, 7, 3, 7, 25, true, true, false));
        Assert.AreEqual(QuestStep.RecoverLogs, QuestRules.Step(true, 3, 3, 0, 0, false, false, false));
        Assert.AreEqual(QuestStep.CollectCores, QuestRules.Step(true, 7, 2, 0, 0, false, false, false));
        Assert.AreEqual(QuestStep.Calibrate, QuestRules.Step(true, 7, 3, 5, 0, false, false, false));
        Assert.AreEqual(QuestStep.ChargeDevice, QuestRules.Step(true, 7, 3, 7, 24, false, false, false));
        Assert.AreEqual(QuestStep.DecodeTransmission, QuestRules.Step(true, 7, 3, 7, 25, false, false, false));
        Assert.AreEqual(QuestStep.OpenVault, QuestRules.Step(true, 7, 3, 7, 25, true, false, false));
        Assert.AreEqual(QuestStep.DefeatPatientZero, QuestRules.Step(true, 7, 3, 7, 25, true, true, false));
        Assert.AreEqual(QuestStep.Complete, QuestRules.Step(false, 0, 0, 0, 0, false, false, true));
    }

    [Test]
    public void Gates_NeedEverythingBeforeThem()
    {
        Assert.IsFalse(QuestRules.CanCalibrate(false, 7, 3));
        Assert.IsFalse(QuestRules.CanCalibrate(true, 6, 3));
        Assert.IsFalse(QuestRules.CanCalibrate(true, 7, 2));
        Assert.IsTrue(QuestRules.CanCalibrate(true, 7, 3));
        Assert.IsFalse(QuestRules.CanCharge(3, 0));
        Assert.IsTrue(QuestRules.CanCharge(7, 24));
        Assert.IsFalse(QuestRules.CanCharge(7, QuestRules.ChargeRequired));
        Assert.IsFalse(QuestRules.CanDecode(QuestRules.ChargeRequired - 1, false));
        Assert.IsTrue(QuestRules.CanDecode(QuestRules.ChargeRequired, false));
        Assert.IsFalse(QuestRules.CanDecode(QuestRules.ChargeRequired, true));
    }

    [Test]
    public void Cores_DropFromSpecialInfectedAfterPower_OneAtATime()
    {
        Assert.IsTrue(QuestRules.DropsCore(InfectedKind.Brute, true, 0, false, 0));
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Brute, false, 0, false, 0), "before power");
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Standard, true, 0, false, 0), "not special");
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.PatientZero, true, 0, false, 0));
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.EnergyNode, true, 0, false, 0));
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Rusher, true, 0, true, 0), "one already on the floor");
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Rusher, true, QuestRules.CoreCount, false, 0), "enough cores");
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Rusher, true, 0, false, QuestRules.CoreDropChance));
    }

    [Test]
    public void VaultAndExtraction_AreCountedByPosition()
    {
        Vector3 arena = new Vector3(0f, -4f, 44f);
        Assert.IsTrue(QuestRules.InVault(new Vector3(5f, -4f, 48f), arena));
        Assert.IsFalse(QuestRules.InVault(new Vector3(5f, 0f, 48f), arena), "on the ledge above");
        Assert.IsFalse(QuestRules.InVault(new Vector3(0f, -4f, 44f + QuestRules.VaultRadius + 0.5f), arena));
        Vector3 shuttle = new Vector3(0f, 0f, -42.5f);
        Assert.IsTrue(QuestRules.AtExtraction(new Vector3(3f, 1f, -45f), shuttle));
        Assert.IsFalse(QuestRules.AtExtraction(new Vector3(QuestRules.ExtractionRadius + 1f, 0f, -42.5f), shuttle));
    }

    [Test]
    public void QuestBoss_MovesThroughItsFourPhases()
    {
        const int max = 10000;
        Assert.AreEqual(1, InfectedRules.NextQuestBossPhase(1, 7001, max, 0));
        Assert.AreEqual(2, InfectedRules.NextQuestBossPhase(1, 7000, max, 0));
        Assert.AreEqual(2, InfectedRules.NextQuestBossPhase(2, 7000, max, 1), "nodes still up");
        Assert.AreEqual(3, InfectedRules.NextQuestBossPhase(2, 7000, max, 0));
        Assert.AreEqual(3, InfectedRules.NextQuestBossPhase(3, 3001, max, 0));
        Assert.AreEqual(4, InfectedRules.NextQuestBossPhase(3, 3000, max, 0));
        Assert.AreEqual(4, InfectedRules.NextQuestBossPhase(4, 1, max, 0));
    }

    [Test]
    public void QuestBoss_TakesDamageByPhase()
    {
        Assert.AreEqual(InfectedRules.BossHullDamage(100, 2, true), InfectedRules.QuestBossDamage(100, 1, 2, true));
        Assert.AreEqual(0, InfectedRules.QuestBossDamage(100, 2, 0, true), "shielded while overloaded");
        Assert.Greater(InfectedRules.QuestBossDamage(100, 3, 0, true), 100);
        Assert.Less(InfectedRules.QuestBossDamage(100, 3, 0, false), 100);
        Assert.Greater(InfectedRules.QuestBossDamage(100, 4, 0, true), InfectedRules.QuestBossDamage(100, 4, 0, false));
    }

    [Test]
    public void QuestBoss_CantSkipAPhase_AndOnlyACapshotFinishesIt()
    {
        const int max = 10000;
        Assert.AreEqual(7000, InfectedRules.QuestBossHealthAfter(8000, 5000, max, 1, true), "stops at Overload");
        Assert.AreEqual(5000, InfectedRules.QuestBossHealthAfter(5000, 5000, max, 2, true), "nothing gets through");
        Assert.AreEqual(3000, InfectedRules.QuestBossHealthAfter(4000, 5000, max, 3, true), "stops at the final breach");
        Assert.AreEqual(1, InfectedRules.QuestBossHealthAfter(500, 900, max, 4, false), "a body shot can't finish it");
        Assert.AreEqual(1, InfectedRules.QuestBossHealthAfter(1, 900, max, 4, false));
        Assert.AreEqual(0, InfectedRules.QuestBossHealthAfter(500, 900, max, 4, true), "a capshot does");
        Assert.AreEqual(300, InfectedRules.QuestBossHealthAfter(500, 200, max, 4, false));
    }

    [Test]
    public void QuestBoss_HoldsStillAndOnlyStrikesFromRangeWhileOverloaded()
    {
        Assert.IsTrue(InfectedRules.QuestBossAttack(2, 2f, out InfectedAttack attack));
        Assert.AreEqual(InfectedAttack.Ranged, attack);
        Assert.IsFalse(InfectedRules.QuestBossAttack(2, InfectedRules.BossBoltRange + 1f, out _));
        Assert.IsTrue(InfectedRules.QuestBossAttack(1, 2f, out attack));
        Assert.AreEqual(InfectedAttack.Shockwave, attack);
        Assert.IsTrue(InfectedRules.QuestBossAttack(1, 15f, out attack), "bolts from the start");
        Assert.AreEqual(InfectedAttack.Ranged, attack);
        Assert.AreEqual(0f, InfectedRules.QuestBossSpeedScale(2));
        Assert.Greater(InfectedRules.QuestBossSpeedScale(4), 1f);
        Assert.Less(InfectedRules.QuestBossTempo(4), 1f);
        Assert.AreEqual(0f, InfectedRules.QuestBossSummonSeconds(2));
        Assert.Greater(InfectedRules.QuestBossSummonSeconds(1), InfectedRules.QuestBossSummonSeconds(4));
    }

    [Test]
    public void QuestEncounter_OpensWithOnePatientZero_AndHalfTheEscort()
    {
        for (int wave = 1; wave <= 25; wave++)
        {
            var encounter = InfectedRules.BuildQuestEncounter(wave, 2, CoopDifficulty.Normal, true);
            Assert.AreEqual(InfectedKind.PatientZero, encounter[0]);
            Assert.AreEqual(1, encounter.Count(kind => kind == InfectedKind.PatientZero));
            int escort = InfectedRules.BuildWave(wave, 2, CoopDifficulty.Normal, true).Count(kind => kind != InfectedKind.PatientZero);
            Assert.AreEqual((escort + 1) / 2, encounter.Count - 1);
            CollectionAssert.AreEqual(encounter, InfectedRules.BuildQuestEncounter(wave, 2, CoopDifficulty.Normal, true), "deterministic");
        }
        Assert.Greater(InfectedRules.QuestBossHealth(18, 2, CoopDifficulty.Normal), InfectedRules.BossHealth(18, 2, CoopDifficulty.Normal));
        Assert.Greater(InfectedRules.EnergyNodeHealth(4, CoopDifficulty.Normal), InfectedRules.EnergyNodeHealth(1, CoopDifficulty.Normal));
    }
    [Test]
    public void CorePityGuaranteesThirdEligibleKill()
    {
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Brute, true, 0, false, 99, 1));
        Assert.IsTrue(QuestRules.DropsCore(InfectedKind.Brute, true, 0, false, 99, 2));
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Brute, true, 0, true, 99, 2));
        Assert.IsFalse(QuestRules.DropsCore(InfectedKind.Standard, true, 0, false, 99, 2));
    }

    [Test]
    public void ExtractionRequiresGatheredLivingSquadAndSlowsWhenContested()
    {
        Assert.AreEqual(0, QuestRules.NextExtractionTicks(15, 1, 2, false, true, 0));
        Assert.AreEqual(0, QuestRules.NextExtractionTicks(15, 0, 0, false, true, 0));
        Assert.AreEqual(15, QuestRules.NextExtractionTicks(15, 2, 2, false, false, 0));
        Assert.AreEqual(16, QuestRules.NextExtractionTicks(15, 2, 2, false, true, 1));
        // Contested boarding advances on every other tick instead of stalling
        Assert.AreEqual(16, QuestRules.NextExtractionTicks(15, 2, 2, true, true, 0));
        Assert.AreEqual(15, QuestRules.NextExtractionTicks(15, 2, 2, true, true, 1));
    }

    [Test]
    public void BiodomePulseNeedsCombatRechargeAndAClearTerminal()
    {
        Assert.IsTrue(QuestRules.CanPulse(true, 0, false));
        Assert.IsFalse(QuestRules.CanPulse(false, 0, false));
        Assert.IsFalse(QuestRules.CanPulse(true, 5, false));
        Assert.IsFalse(QuestRules.CanPulse(true, 0, true));
        Assert.Greater(QuestRules.CalibrationReinforcements(2), 0, "Biodome purification brings local pressure");
    }

    [Test]
    public void VaultGatherHoldsPreparationOnlyForAPartialSquadWithinBudget()
    {
        Assert.IsTrue(QuestRules.HoldsPreparation(1, 2, 3f, 100));
        Assert.IsFalse(QuestRules.HoldsPreparation(0, 2, 3f, 100), "nobody waiting");
        Assert.IsFalse(QuestRules.HoldsPreparation(2, 2, 3f, 100), "everyone is in: the encounter starts instead");
        Assert.IsFalse(QuestRules.HoldsPreparation(1, 2, QuestRules.VaultGatherHoldSeconds + 1f, 100), "time left already");
        Assert.IsFalse(QuestRules.HoldsPreparation(1, 2, 3f, 0), "budget spent");
    }
    [Test]
    public void ReactorAssaultHasTwoFaultsAndBoundedReinforcements()
    {
        Assert.AreEqual(-1, QuestRules.ReactorFaultAt(0, 599, 1800));
        Assert.AreEqual(0, QuestRules.ReactorFaultAt(0, 600, 1800));
        Assert.AreEqual(-1, QuestRules.ReactorFaultAt(1, 1199, 1800));
        Assert.AreEqual(1, QuestRules.ReactorFaultAt(1, 1200, 1800));
        Assert.AreEqual(-1, QuestRules.ReactorFaultAt(2, 1800, 1800));
        Assert.AreEqual(9, QuestRules.ReactorReinforcementBudget(1));
        Assert.AreEqual(18, QuestRules.ReactorReinforcementBudget(4));
    }
    [Test]
    public void EvacuationRequiresEntireLivingSquadAtShuttle()
    {
        Assert.IsFalse(QuestRules.EvacuationArrived(0, 0));
        Assert.IsFalse(QuestRules.EvacuationArrived(1, 2));
        Assert.IsTrue(QuestRules.EvacuationArrived(1, 1));
        Assert.IsTrue(QuestRules.EvacuationArrived(4, 4));
    }
    [TestCase(InfectedKind.Standard, 1)]
    [TestCase(InfectedKind.Rusher, 2)]
    [TestCase(InfectedKind.Brute, 2)]
    [TestCase(InfectedKind.Sentinel, 2)]
    [TestCase(InfectedKind.Overloader, 2)]
    [TestCase(InfectedKind.Corruptor, 2)]
    [TestCase(InfectedKind.PatientZero, 3)]
    [TestCase(InfectedKind.EnergyNode, 0)]
    public void DeviceChargeRewardsThreatAndClampsAtGoal(InfectedKind kind, int gain)
    {
        Assert.AreEqual(gain, QuestRules.ChargeGain(kind));
        Assert.AreEqual(gain, QuestRules.AddCharge(0, kind));
        Assert.AreEqual(System.Math.Min(QuestRules.ChargeRequired, 24 + gain), QuestRules.AddCharge(24, kind));
    }

    [Test]
    public void CalibrationChallengesHaveDistinctGoals()
    {
        Assert.IsFalse(QuestRules.CalibrationComplete(0, 4, 600));
        Assert.IsTrue(QuestRules.CalibrationComplete(0, 5, 600));
        Assert.IsFalse(QuestRules.CalibrationComplete(1, 599, 600));
        Assert.IsTrue(QuestRules.CalibrationComplete(1, 600, 600));
        Assert.IsTrue(QuestRules.CalibrationComplete(2, 3, 600));
        Assert.AreEqual(10, QuestRules.CalibrationHoldProgress(10, true, true));
        Assert.AreEqual(11, QuestRules.CalibrationHoldProgress(10, true, false));
    }
}
