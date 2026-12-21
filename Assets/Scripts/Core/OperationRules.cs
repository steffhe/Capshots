// Pure rules for Containment 09's operation (Manager.CoopOperation.cs): the run has no numbered waves.
// It is a chain of thirteen objective encounters in three acts, each its own fight, with a preparation
// between them; a Facility alarm (an ordinary assault) fires when the squad lets a preparation run out
// without starting the next objective. A hidden threat level (objectives cleared + 1) stands in for the
// wave number: EffectiveWave maps it onto the old twenty-wave curve so enemy health, damage, unlocks,
// elites and the infection stages keep their tables. Shared by the host's encounter director, every
// client's HUD and EditMode tests. OperationEncounter values are networked: append only.
using System;
using System.Collections.Generic;

public enum OperationEncounter : byte
{
    None,
    Touchdown,
    CoolantRun,
    Reactor,
    CrewLog,
    TunnelLog,
    Warden,
    DeviceStage1,
    DeviceStage2,
    DeviceStage3,
    Overseer,
    Decode,
    PatientZero,
    Extraction,
    Alarm
}

public static class OperationRules
{
    public const int ObjectiveCount = 13;
    // The squad's preparation before the alarm fires
    public const float PreparationSeconds = 45f;

    // Hold encounters
    public const float LogDownloadSeconds = 30f;
    public const float DeviceStageSeconds = 40f;
    public const float DecodeSeconds = 45f;
    public const float ExtractionSeconds = 40f;
    // The Hive Mind joins the decode for its last this many seconds
    public const float DecodeHiveMindSeconds = 15f;
    public const float HoldReach = 4f;
    public const float HoldContestReach = 4.5f;
    // An abandoned hold (nobody at the objective in combat) gives up after this long and can be retried
    public const float HoldStallSeconds = 60f;
    // The coolant run fails when no new terminal starts for this long
    public const float CoolantStallSeconds = 75f;

    // Device stages: integrity (per mille) drained by infected at the device and by tripped conduits;
    // the stage's surge (with its elite) comes in for its last quarter
    public const int DeviceIntegrityFull = 1000;
    public const float DeviceAttackReach = 2.6f;
    public const int DrainPerInfectedSecond = 30;
    public const int DrainPerConduitSecond = 15;
    public const int ConduitFaults = 2;
    public const float ConduitReach = 2.5f;
    public const float SurgeAt = 0.75f;
    // Share of infected (by object id) the device draws away from the squad, and from how far
    public const int LureOneIn = 3;
    public const float LureRadius = 32f;
    // A lured infected turns on a survivor this close instead
    public const float LureInterceptReach = 5f;

    // Budget shares of an ordinary wave at the same effective wave
    public const float HoldShare = 0.7f, BossShare = 0.5f, TouchdownShare = 0.6f, AlarmShare = 0.65f;
    public const float AlarmGrowth = 0.15f;
    public const int MaxAlarmStreak = 6;

    // Scrap to every player in the run for each cleared objective
    public const int ObjectiveScrap = OutbreakEconomy.OperationObjective;

    // Threat level 1..13 on the old twenty-wave curve
    private static readonly int[] effective = { 1, 2, 4, 5, 7, 9, 10, 12, 14, 15, 17, 18, 20 };
    public static int EffectiveWave(int threat) => effective[Math.Max(1, Math.Min(effective.Length, threat)) - 1];

    public static int Bit(OperationEncounter encounter) => 1 << (int)encounter;
    public static bool Done(int progress, OperationEncounter encounter) => (progress & Bit(encounter)) != 0;
    public static int Complete(int progress, OperationEncounter encounter) => progress | Bit(encounter);

    public static bool IsObjective(OperationEncounter encounter) => encounter >= OperationEncounter.Touchdown && encounter <= OperationEncounter.Extraction;

    public static int ObjectivesDone(int progress)
    {
        int count = 0;
        for (var e = OperationEncounter.Touchdown; e <= OperationEncounter.Extraction; e++)
            if (Done(progress, e)) count++;
        return count;
    }

    public static bool ActOneDone(int progress) =>
        Done(progress, OperationEncounter.Touchdown) && Done(progress, OperationEncounter.CoolantRun) && Done(progress, OperationEncounter.Reactor)
        && Done(progress, OperationEncounter.CrewLog) && Done(progress, OperationEncounter.TunnelLog);

    public static bool DeviceDone(int progress) => Done(progress, OperationEncounter.DeviceStage3);

    // The encounter that starts by itself when a preparation ends (None: the alarm fires instead)
    public static OperationEncounter NextAuto(int progress)
    {
        if (!Done(progress, OperationEncounter.Touchdown)) return OperationEncounter.Touchdown;
        if (ActOneDone(progress) && !Done(progress, OperationEncounter.Warden)) return OperationEncounter.Warden;
        if (DeviceDone(progress) && !Done(progress, OperationEncounter.Overseer)) return OperationEncounter.Overseer;
        return OperationEncounter.None;
    }

    // Whether the squad may start this objective now (from a preparation)
    public static bool Available(int progress, OperationEncounter encounter)
    {
        if (!IsObjective(encounter) || Done(progress, encounter)) return false;
        bool touchdown = Done(progress, OperationEncounter.Touchdown);
        switch (encounter)
        {
            case OperationEncounter.Touchdown: return true;
            case OperationEncounter.CoolantRun: return touchdown;
            case OperationEncounter.Reactor: return Done(progress, OperationEncounter.CoolantRun);
            case OperationEncounter.CrewLog:
            case OperationEncounter.TunnelLog: return touchdown;
            case OperationEncounter.Warden: return ActOneDone(progress);
            case OperationEncounter.DeviceStage1: return Done(progress, OperationEncounter.Warden);
            case OperationEncounter.DeviceStage2: return Done(progress, OperationEncounter.DeviceStage1);
            case OperationEncounter.DeviceStage3: return Done(progress, OperationEncounter.DeviceStage2);
            case OperationEncounter.Overseer: return DeviceDone(progress);
            case OperationEncounter.Decode: return Done(progress, OperationEncounter.Overseer);
            case OperationEncounter.PatientZero: return Done(progress, OperationEncounter.Decode);
            case OperationEncounter.Extraction: return Done(progress, OperationEncounter.PatientZero);
        }
        return false;
    }

    // The act an objective belongs to (1-3), and the act the squad is in
    public static int Act(OperationEncounter encounter) =>
        encounter <= OperationEncounter.TunnelLog ? 1 : encounter <= OperationEncounter.DeviceStage3 ? 2 : 3;
    public static int CurrentAct(int progress) => !ActOneDone(progress) ? 1 : !DeviceDone(progress) ? 2 : 3;

    public static bool IsHold(OperationEncounter encounter) =>
        encounter == OperationEncounter.CrewLog || encounter == OperationEncounter.TunnelLog || IsDeviceStage(encounter)
        || encounter == OperationEncounter.Decode;
    public static bool IsDeviceStage(OperationEncounter encounter) =>
        encounter >= OperationEncounter.DeviceStage1 && encounter <= OperationEncounter.DeviceStage3;
    public static int DeviceStage(OperationEncounter encounter) => IsDeviceStage(encounter) ? encounter - OperationEncounter.DeviceStage1 + 1 : 0;
    public static bool IsBoss(OperationEncounter encounter) =>
        encounter == OperationEncounter.Warden || encounter == OperationEncounter.Overseer || encounter == OperationEncounter.PatientZero;

    public static float HoldSeconds(OperationEncounter encounter) =>
        encounter == OperationEncounter.Decode ? DecodeSeconds : IsDeviceStage(encounter) ? DeviceStageSeconds
        : encounter == OperationEncounter.CrewLog || encounter == OperationEncounter.TunnelLog ? LogDownloadSeconds : 0f;

    // Each operation boss is one of the existing variants
    public static BossVariant BossFor(OperationEncounter encounter) =>
        encounter == OperationEncounter.Warden ? BossVariant.Warden
        : encounter == OperationEncounter.Overseer ? BossVariant.Overseer
        : encounter == OperationEncounter.Decode ? BossVariant.HiveMind : BossVariant.PatientZero;

    // The elite that leads each device stage's surge
    public static InfectedKind StageElite(OperationEncounter encounter) =>
        encounter == OperationEncounter.DeviceStage1 ? InfectedKind.Brute
        : encounter == OperationEncounter.DeviceStage2 ? InfectedKind.Sentinel : InfectedKind.Corruptor;

    // Conduit faults during a device stage: like the Reactor's, at a third and two thirds of the hold
    public static int ConduitFaultAt(int resolved, int progressTicks, int requiredTicks)
    {
        if (resolved < 0 || resolved >= ConduitFaults || requiredTicks <= 0) return -1;
        return progressTicks >= (long)requiredTicks * (resolved + 1) / 3 ? resolved : -1;
    }

    // Integrity after one tick: each infected at the device and each tripped conduit drain it
    public static int DrainIntegrity(int integrity, int attackers, int trippedConduits, int tick, int ticksPerSecond)
    {
        int perSecond = Math.Max(0, attackers) * DrainPerInfectedSecond + Math.Max(0, trippedConduits) * DrainPerConduitSecond;
        if (perSecond <= 0 || ticksPerSecond <= 0) return integrity;
        // Whole per-mille steps spread evenly over the second, so it never drains in bursts
        int before = perSecond * (tick % ticksPerSecond) / ticksPerSecond;
        int after = perSecond * (tick % ticksPerSecond + 1) / ticksPerSecond;
        return Math.Max(0, integrity - (after - before));
    }

    public static float AlarmScale(int streak) => 1f + AlarmGrowth * Math.Max(0, Math.Min(MaxAlarmStreak, streak));

    // Alarms in a row (1 = the first since an objective was cleared) pay less Scrap for their eliminations,
    // and none for damage after the first, so letting preparations run out isn't a way to earn
    public static float AlarmScrapScale(int alarmsInARow) => alarmsInARow <= 1 ? 1f : alarmsInARow == 2 ? 0.5f : 0.25f;

    // The wave an encounter's composition is drawn from: the effective wave, stepped off a boss wave (an
    // operation brings its bosses as objectives, not every fifth wave)
    public static int CompositionWave(int threat)
    {
        int wave = EffectiveWave(threat);
        return InfectedRules.IsBossWave(wave) ? wave - 1 : wave;
    }

    private static int EncounterSeed(int runSeed, OperationEncounter encounter, int alarmStreak) =>
        runSeed == 0 ? 0 : unchecked(runSeed + (int)encounter * 7919 + alarmStreak * 104729) | 1;

    // An encounter's composition: an ordinary wave's at the composition wave, cut to the encounter's
    // share; boss encounters open with their boss. Reactor defense and extraction bring their own.
    public static List<InfectedKind> BuildEncounter(OperationEncounter encounter, int threat, int survivors, CoopDifficulty difficulty,
        bool powered, int runSeed, int alarmStreak, WaveModifier modifier = WaveModifier.None, WaveEncounter flavour = WaveEncounter.None)
    {
        if (encounter == OperationEncounter.Reactor || encounter == OperationEncounter.Extraction || encounter == OperationEncounter.None)
            return new List<InfectedKind>();
        List<InfectedKind> plan = InfectedRules.BuildWave(CompositionWave(threat), survivors, difficulty, powered, modifier,
            EncounterSeed(runSeed, encounter, alarmStreak), flavour);
        float share = encounter == OperationEncounter.Alarm ? AlarmShare * AlarmScale(alarmStreak)
            : encounter == OperationEncounter.Touchdown ? TouchdownShare
            : IsBoss(encounter) ? BossShare : HoldShare;
        int count = Math.Max(1, Math.Min(plan.Count, (int)Math.Ceiling(plan.Count * share)));
        plan.RemoveRange(count, plan.Count - count);
        if (IsBoss(encounter)) plan.Insert(0, InfectedKind.PatientZero);
        return plan;
    }

    // Seeded flavour of a log download or an alarm (Breach, Hunting Party, ...), as ordinary waves had
    public static WaveEncounter FlavourFor(OperationEncounter encounter, int threat, int runSeed, bool powered, int alarmStreak) =>
        encounter == OperationEncounter.CrewLog || encounter == OperationEncounter.TunnelLog || encounter == OperationEncounter.Alarm
            ? InfectedRules.EncounterFor(Math.Max(3, CompositionWave(threat)), EncounterSeed(runSeed, encounter, alarmStreak), true, powered)
            : WaveEncounter.None;

    // Wave modifiers only roll on alarms
    public static WaveModifier ModifierFor(OperationEncounter encounter, int threat, int runSeed, int alarmStreak) =>
        encounter == OperationEncounter.Alarm && FlavourFor(encounter, threat, runSeed, false, alarmStreak) == WaveEncounter.None
            ? InfectedRules.WaveModifierFor(Math.Max(3, CompositionWave(threat)), false, EncounterSeed(runSeed, encounter, alarmStreak))
            : WaveModifier.None;

    public static string Name(OperationEncounter encounter)
    {
        switch (encounter)
        {
            case OperationEncounter.Touchdown: return "TOUCHDOWN";
            case OperationEncounter.CoolantRun: return "COOLANT RUN";
            case OperationEncounter.Reactor: return "REACTOR DEFENSE";
            case OperationEncounter.CrewLog: return "CREW QUARTERS LOG";
            case OperationEncounter.TunnelLog: return "TUNNEL 10 LOG";
            case OperationEncounter.Warden: return "CONTAINMENT WARDEN";
            case OperationEncounter.DeviceStage1: return "DEVICE STAGE 1";
            case OperationEncounter.DeviceStage2: return "DEVICE STAGE 2";
            case OperationEncounter.DeviceStage3: return "DEVICE STAGE 3";
            case OperationEncounter.Overseer: return "SECURITY OVERSEER";
            case OperationEncounter.Decode: return "DECODE";
            case OperationEncounter.PatientZero: return "PATIENT ZERO";
            case OperationEncounter.Extraction: return "EXTRACTION";
            case OperationEncounter.Alarm: return "FACILITY ALARM";
            default: return "";
        }
    }

    // What to do next, for the tracker and the field guide (from completed objectives)
    public static string NextStep(int progress)
    {
        if (!Done(progress, OperationEncounter.Touchdown)) return "HOLD THE LANDING BAY";
        if (!ActOneDone(progress))
        {
            if (!Done(progress, OperationEncounter.CoolantRun)) return "RESTORE POWER: START THE COOLANT TERMINALS IN THE REACTOR";
            if (!Done(progress, OperationEncounter.Reactor)) return "RESTORE POWER: START THE REACTOR CONSOLE DEFENSE";
            return "DOWNLOAD THE RESEARCH LOGS (CREW QUARTERS BUNKS, TUNNEL 10)";
        }
        if (!Done(progress, OperationEncounter.Warden)) return "THE CONTAINMENT WARDEN IS COMING";
        if (!DeviceDone(progress)) return "STABILIZE THE LABS' CONTAINMENT DEVICE";
        if (!Done(progress, OperationEncounter.Overseer)) return "THE SECURITY OVERSEER IS COMING";
        if (!Done(progress, OperationEncounter.Decode)) return "DECODE THE RELEASE CODE AT THE OBSERVATORY RECEIVER";
        if (!Done(progress, OperationEncounter.PatientZero)) return "ENTER THE VAULT TOGETHER AND END PATIENT ZERO";
        if (!Done(progress, OperationEncounter.Extraction)) return "CALL EXTRACTION AT THE LANDING BAY SHUTTLE";
        return "";
    }
}
