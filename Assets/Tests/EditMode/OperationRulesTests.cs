using System.Linq;
using NUnit.Framework;

// Containment 09's operation (OperationRules): the objective chain, its threat curve and the device stages
public class OperationRulesTests
{
    [Test]
    public void EveryLegalOrderReachesExtractionWithoutSkippingOrRepeatingAnObjective()
    {
        var seen = new System.Collections.Generic.HashSet<int>();
        var pending = new System.Collections.Generic.Queue<int>();
        pending.Enqueue(0);
        while (pending.Count != 0)
        {
            int state = pending.Dequeue();
            if (!seen.Add(state)) continue;
            int done = OperationRules.ObjectivesDone(state);
            var automatic = OperationRules.NextAuto(state);
            if (automatic != OperationEncounter.None)
                Assert.IsTrue(OperationRules.Available(state, automatic), $"Invalid automatic encounter at {state}");
            bool advanced = false;
            foreach (OperationEncounter next in System.Enum.GetValues(typeof(OperationEncounter)))
            {
                if (!OperationRules.Available(state, next)) continue;
                Assert.IsTrue(OperationRules.IsObjective(next));
                Assert.IsFalse(OperationRules.Done(state, next));
                if (next == OperationEncounter.PatientZero) Assert.AreEqual(11, done);
                if (next == OperationEncounter.Extraction) Assert.AreEqual(12, done);
                int after = OperationRules.Complete(state, next);
                Assert.AreEqual(done + 1, OperationRules.ObjectivesDone(after));
                Assert.IsFalse(OperationRules.Available(after, next));
                pending.Enqueue(after);
                advanced = true;
            }
            Assert.AreEqual(done == 13, !advanced, $"Dead end or extra objective at {state}");
            Assert.AreEqual(done == 13, OperationRules.Done(state, OperationEncounter.Extraction));
        }
    }

    private static int Clear(params OperationEncounter[] encounters) =>
        encounters.Aggregate(0, (progress, e) => OperationRules.Complete(progress, e));

    private static readonly OperationEncounter[] ActOne =
    {
        OperationEncounter.Touchdown, OperationEncounter.CoolantRun, OperationEncounter.Reactor,
        OperationEncounter.CrewLog, OperationEncounter.TunnelLog
    };

    [Test]
    public void Encounters_AreAppendOnly()
    {
        Assert.AreEqual(0, (int)OperationEncounter.None);
        Assert.AreEqual(1, (int)OperationEncounter.Touchdown);
        Assert.AreEqual(13, (int)OperationEncounter.Extraction);
        Assert.AreEqual(14, (int)OperationEncounter.Alarm);
        Assert.AreEqual(OperationRules.ObjectiveCount, (int)OperationEncounter.Extraction);
    }

    [Test]
    public void EffectiveWave_SpansTheOldTwentyWaveCurveAndClamps()
    {
        Assert.AreEqual(1, OperationRules.EffectiveWave(0));
        Assert.AreEqual(1, OperationRules.EffectiveWave(1));
        Assert.AreEqual(20, OperationRules.EffectiveWave(OperationRules.ObjectiveCount));
        Assert.AreEqual(20, OperationRules.EffectiveWave(99));
        for (int threat = 2; threat <= OperationRules.ObjectiveCount; threat++)
            Assert.Greater(OperationRules.EffectiveWave(threat), OperationRules.EffectiveWave(threat - 1));
    }

    [Test]
    public void Chain_GatesEachObjectiveOnTheOnesBeforeIt()
    {
        Assert.IsTrue(OperationRules.Available(0, OperationEncounter.Touchdown));
        Assert.IsFalse(OperationRules.Available(0, OperationEncounter.CrewLog), "touchdown first");
        int touchdown = Clear(OperationEncounter.Touchdown);
        Assert.IsTrue(OperationRules.Available(touchdown, OperationEncounter.CoolantRun));
        Assert.IsTrue(OperationRules.Available(touchdown, OperationEncounter.TunnelLog), "logs in any order with the reactor");
        Assert.IsFalse(OperationRules.Available(touchdown, OperationEncounter.Reactor), "coolant before the reactor");
        Assert.IsFalse(OperationRules.Available(touchdown, OperationEncounter.Touchdown), "done");
        int act1 = Clear(ActOne);
        Assert.IsTrue(OperationRules.ActOneDone(act1));
        Assert.IsFalse(OperationRules.Available(act1, OperationEncounter.DeviceStage1), "the Warden has the last log");
        int warden = OperationRules.Complete(act1, OperationEncounter.Warden);
        Assert.IsTrue(OperationRules.Available(warden, OperationEncounter.DeviceStage1));
        Assert.IsFalse(OperationRules.Available(warden, OperationEncounter.DeviceStage2));
        Assert.IsFalse(OperationRules.Available(warden, OperationEncounter.Decode));
        Assert.IsFalse(OperationRules.Available(warden, OperationEncounter.Alarm), "the alarm isn't an objective");
    }

    [Test]
    public void NextAuto_StartsTouchdownAndBothBossesByThemselves()
    {
        Assert.AreEqual(OperationEncounter.Touchdown, OperationRules.NextAuto(0));
        Assert.AreEqual(OperationEncounter.None, OperationRules.NextAuto(Clear(OperationEncounter.Touchdown)), "the alarm instead");
        int act1 = Clear(ActOne);
        Assert.AreEqual(OperationEncounter.Warden, OperationRules.NextAuto(act1));
        int device = Clear(ActOne.Concat(new[] { OperationEncounter.Warden, OperationEncounter.DeviceStage1, OperationEncounter.DeviceStage2, OperationEncounter.DeviceStage3 }).ToArray());
        Assert.AreEqual(OperationEncounter.Overseer, OperationRules.NextAuto(device));
        Assert.AreEqual(OperationEncounter.None, OperationRules.NextAuto(OperationRules.Complete(device, OperationEncounter.Overseer)));
    }

    [Test]
    public void ObjectivesDone_CountsEveryObjectiveOnce()
    {
        int all = 0;
        for (var e = OperationEncounter.Touchdown; e <= OperationEncounter.Extraction; e++) all = OperationRules.Complete(all, e);
        Assert.AreEqual(OperationRules.ObjectiveCount, OperationRules.ObjectivesDone(all));
        Assert.AreEqual(OperationRules.ObjectiveCount, OperationRules.ObjectivesDone(OperationRules.Complete(all, OperationEncounter.Alarm)));
        Assert.AreEqual(3, OperationRules.CurrentAct(Clear(ActOne.Concat(new[] { OperationEncounter.Warden, OperationEncounter.DeviceStage3 }).ToArray())));
    }

    [Test]
    public void Holds_UseTheAgreedDurations()
    {
        Assert.AreEqual(45f, OperationRules.HoldSeconds(OperationEncounter.Decode));
        Assert.AreEqual(40f, OperationRules.ExtractionSeconds);
        Assert.AreEqual(45f, OperationRules.PreparationSeconds);
        Assert.AreEqual(OperationRules.DeviceStageSeconds, OperationRules.HoldSeconds(OperationEncounter.DeviceStage2));
        Assert.AreEqual(0f, OperationRules.HoldSeconds(OperationEncounter.Warden));
        Assert.IsFalse(OperationRules.IsHold(OperationEncounter.CoolantRun));
    }

    [Test]
    public void ConduitFaults_TripAtThirdsOfTheStage()
    {
        Assert.AreEqual(-1, OperationRules.ConduitFaultAt(0, 99, 300));
        Assert.AreEqual(0, OperationRules.ConduitFaultAt(0, 100, 300));
        Assert.AreEqual(-1, OperationRules.ConduitFaultAt(1, 199, 300));
        Assert.AreEqual(1, OperationRules.ConduitFaultAt(1, 200, 300));
        Assert.AreEqual(-1, OperationRules.ConduitFaultAt(OperationRules.ConduitFaults, 300, 300));
    }

    [Test]
    public void DeviceIntegrity_DrainsSmoothlyPerAttackerAndConduit()
    {
        int integrity = OperationRules.DeviceIntegrityFull;
        for (int tick = 0; tick < 40; tick++) integrity = OperationRules.DrainIntegrity(integrity, 2, 1, tick, 40);
        Assert.AreEqual(OperationRules.DeviceIntegrityFull - 2 * OperationRules.DrainPerInfectedSecond - OperationRules.DrainPerConduitSecond, integrity);
        Assert.AreEqual(500, OperationRules.DrainIntegrity(500, 0, 0, 3, 40), "undisturbed");
        Assert.AreEqual(0, OperationRules.DrainIntegrity(0, 4, 1, 7, 40));
    }

    [Test]
    public void Encounters_BringTheirBossAndNeverAnotherOne()
    {
        for (var e = OperationEncounter.Touchdown; e <= OperationEncounter.Alarm; e++)
        {
            for (int threat = 1; threat <= OperationRules.ObjectiveCount; threat++)
            {
                var plan = OperationRules.BuildEncounter(e, threat, 2, CoopDifficulty.Normal, true, 12345, 0);
                int bosses = plan.Count(k => k == InfectedKind.PatientZero);
                Assert.AreEqual(OperationRules.IsBoss(e) ? 1 : 0, bosses, e + " at threat " + threat);
                if (OperationRules.IsBoss(e)) Assert.AreEqual(InfectedKind.PatientZero, plan[0]);
                if (e == OperationEncounter.Reactor || e == OperationEncounter.Extraction) CollectionAssert.IsEmpty(plan);
                else Assert.Greater(plan.Count, 0, e.ToString());
            }
        }
    }

    [Test]
    public void Alarms_GrowWithTheStreakUpToACap()
    {
        int quiet = OperationRules.BuildEncounter(OperationEncounter.Alarm, 6, 4, CoopDifficulty.Normal, true, 0, 1).Count;
        int loud = OperationRules.BuildEncounter(OperationEncounter.Alarm, 6, 4, CoopDifficulty.Normal, true, 0, OperationRules.MaxAlarmStreak).Count;
        Assert.GreaterOrEqual(loud, quiet);
        Assert.AreEqual(OperationRules.AlarmScale(OperationRules.MaxAlarmStreak), OperationRules.AlarmScale(OperationRules.MaxAlarmStreak + 3));
    }

    [Test]
    public void AlarmsInARow_PayLessScrap()
    {
        Assert.AreEqual(1f, OperationRules.AlarmScrapScale(0));
        Assert.AreEqual(1f, OperationRules.AlarmScrapScale(1));
        Assert.AreEqual(0.5f, OperationRules.AlarmScrapScale(2));
        Assert.AreEqual(0.25f, OperationRules.AlarmScrapScale(3));
        Assert.AreEqual(0.25f, OperationRules.AlarmScrapScale(OperationRules.MaxAlarmStreak + 1));
    }
}
