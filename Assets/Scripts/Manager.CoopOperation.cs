// Containment 09's operation (Core/OperationRules): no numbered waves. The run is a chain of thirteen
// objective encounters, each its own fight, with a preparation between them. The squad starts most of
// them at their objective during a preparation (the coolant terminals, the Reactor console, a log
// terminal, the Labs' device, the Observatory receiver, the Vault, the shuttle); Touchdown, the
// Containment Warden and the Security Overseer start by themselves when a preparation ends. If a
// preparation runs out with nothing started, a Facility alarm (an ordinary assault, bigger each time
// in a row) comes for the squad instead. OutbreakWave counts cleared objectives; the threat level is
// one more, and ScalingWave (OperationRules.EffectiveWave) stands in for the wave in every enemy table.
// Host: starts, ticks and finishes encounters (holds, the device's integrity and conduit faults, the
// stage surges, the decode's Hive Mind), draws infected to the device, and carries everything through
// host migration. Everyone: the encounter, progress and integrity are networked for the HUD.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    // Containment 09 with its Reactor and quest: the operation replaces numbered waves
    public bool IsOperation => IsCoop && FacilityBalanceEnabled;

    // Objectives done: bit n for OperationEncounter n
    [Networked] public int OperationProgress { get; private set; }
    // The encounter being fought (WaveActive) and the one a squad action asked to start next (Preparing)
    [Networked] public OperationEncounter ActiveEncounter { get; private set; }
    [Networked] private OperationEncounter PendingEncounter { get; set; }
    // Alarms in a row since the last cleared objective
    [Networked] public byte AlarmStreak { get; private set; }
    // A hold's progress, how long it has gone undefended, and the device's integrity (per mille)
    [Networked] public int HoldTicks { get; private set; }
    [Networked] private int HoldStallTicks { get; set; }
    [Networked] public int DeviceIntegrity { get; private set; }
    // The tripped conduit (index + 1, 0 = none) and how many were restarted this stage
    [Networked] public byte ConduitTripped { get; private set; }
    [Networked] private byte ConduitFaultsResolved { get; set; }
    // Bit 0: the hold is done; bit 1: its surge or Hive Mind has come; bit 2: it failed
    [Networked] private byte HoldFlags { get; set; }
    [Networked] private TickTimer operationTrickleTimer { get; set; }

    private const byte HoldDoneFlag = 1, HoldSurgeFlag = 2, HoldFailedFlag = 4;
    // Host only: when a surge or the Hive Mind that found no entrance yet may try again
    private int surgeRetryTick;
    private readonly List<int> questConduitPoints = new List<int>();

    // Cleared objectives + 1 on Containment; the wave elsewhere
    public int ThreatLevel => IsOperation ? Mathf.Min(OperationRules.ObjectiveCount, OutbreakWave + 1) : OutbreakWave;
    // The wave every enemy table reads
    public int ScalingWave => IsOperation ? OperationRules.EffectiveWave(ThreatLevel) : Mathf.Max(1, OutbreakWave);
    // The fight under way is a boss fight (music, PA)
    public bool OutbreakBossFight => IsOperation
        ? OutbreakPhase == CoopPhase.WaveActive && (OperationRules.IsBoss(ActiveEncounter) || (ActiveEncounter == OperationEncounter.Decode && (HoldFlags & HoldSurgeFlag) != 0))
        : InfectedRules.IsBossWave(OutbreakWave);
    public bool OperationHoldDone => (HoldFlags & HoldDoneFlag) != 0;
    private bool OperationHoldFailed => (HoldFlags & HoldFailedFlag) != 0;
    // A late interaction during cleanup must leave a terminal available to restart a failed run.
    private bool CoolantRunOpen => ActiveEncounter == OperationEncounter.CoolantRun && CoopCombatActive
        && !OperationHoldFailed && !OperationHoldDone;
    private int HoldTicksRequired => Mathf.CeilToInt(OperationRules.HoldSeconds(ActiveEncounter) / Runner.DeltaTime);
    public float HoldFraction => HoldTicksRequired > 0 ? Mathf.Clamp01((float)HoldTicks / HoldTicksRequired) : 0f;
    public int HoldSecondsLeft => Mathf.CeilToInt(Mathf.Max(0, HoldTicksRequired - HoldTicks) * Runner.DeltaTime);
    // Alarms in a row pay less Scrap for their eliminations, and none for damage (OperationRules.AlarmScrapScale)
    private bool RepeatedAlarm => IsOperation && ActiveEncounter == OperationEncounter.Alarm && AlarmStreak > 1;
    private float AlarmScrapScale => IsOperation && ActiveEncounter == OperationEncounter.Alarm ? OperationRules.AlarmScrapScale(AlarmStreak) : 1f;

    // Host: a squad action asks for this objective's encounter; it starts when the preparation's short
    // countdown ends (the same 3 s as the Reactor and the Vault)
    private bool RequestOperationEncounter(OperationEncounter encounter)
    {
        if (!IsOperation || OutbreakPhase != CoopPhase.Preparing || PendingEncounter != OperationEncounter.None
            || !OperationRules.Available(OperationProgress, encounter)) return false;
        PendingEncounter = encounter;
        CoopDeadline = TickTimer.CreateFromSeconds(Runner, 3f);
        RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.Starting, 0);
        return true;
    }

    // Host, as a preparation ends: the requested objective, the next automatic one, or the alarm
    private void StartOperationEncounter()
    {
        OperationEncounter encounter = PendingEncounter != OperationEncounter.None ? PendingEncounter : OperationRules.NextAuto(OperationProgress);
        if (encounter == OperationEncounter.None)
        {
            encounter = OperationEncounter.Alarm;
            AlarmStreak = (byte)Mathf.Min(OperationRules.MaxAlarmStreak + 1, AlarmStreak + 1);
        }
        PendingEncounter = OperationEncounter.None;
        ActiveEncounter = encounter;
        pendingCoopUpgradePicks.Clear();
        ordinarySpawnFailures = 0;
        CoopSquadSize = WaveSquadSize();
        CoopPoweredWave = CoopPowerRestored;
        HoldTicks = 0; HoldStallTicks = 0; HoldFlags = 0;
        DeviceIntegrity = OperationRules.DeviceIntegrityFull;
        ConduitTripped = 0; ConduitFaultsResolved = 0;
        operationTrickleTimer = TickTimer.None;
        surgeRetryTick = 0;
        coopWavePlan = null;
        InfectedSpawnIndex = 0;
        InfectedToSpawn = CoopWaveComposition().Count;
        WaveStage = WaveRules.StageBuildUp;
        WaveLullTicks = 0;
        StragglerTicks = 0;
        DirectorFightStarted();
        if (encounter == OperationEncounter.Extraction) StartExtractionRoute(questPoints[questExtractionPoint].position);
        InfectedSpawnTimer = TickTimer.None;
        OutbreakPhase = CoopPhase.WaveActive;
        if (encounter == OperationEncounter.Warden || encounter == OperationEncounter.Overseer) OpenBossDoors();
        PacingWaveStarted();
    }

    // Host tick of an encounter in combat (after the squad's last-stand check)
    private void TickOperationWave()
    {
        OperationEncounter encounter = ActiveEncounter;
        if (encounter == OperationEncounter.Reactor)
        {
            // TickCoopPower runs the console defense and its own reinforcements; once those have all come
            // in, a trickle keeps coming at the console until the defense timer runs out
            if (ReactorAssaultActive)
            {
                if (ReactorReinforcements == 0 && ReactorSquadNearby()) TickOperationTrickle(coopPowerConsole.Value);
                return;
            }
            if (InfectedDrone.All.Count > 0) return;
            DedicatedReactor = false;
            FinishOperationEncounter(PowerRestored);
            return;
        }
        if (encounter == OperationEncounter.Extraction)
        {
            // TickExtraction advances both stages and wins the run
            TickExtractionSpawns();
            return;
        }
        if (encounter == OperationEncounter.CoolantRun && (HoldFlags & (HoldDoneFlag | HoldFailedFlag)) == 0) TickCoolantRun();
        if (OperationRules.IsHold(encounter) && (HoldFlags & (HoldDoneFlag | HoldFailedFlag)) == 0) TickOperationHold(encounter);
        bool goalOpen = (encounter == OperationEncounter.CoolantRun || OperationRules.IsHold(encounter)) && (HoldFlags & (HoldDoneFlag | HoldFailedFlag)) == 0;
        if (!goalOpen && (HoldFlags & (HoldDoneFlag | HoldFailedFlag)) != 0) InfectedToSpawn = 0;
        StragglerTicks = !goalOpen && !BossAlive() && WaveRules.IsStragglerPhase(InfectedToSpawn + DirectorHordePending, InfectedAlive) ? StragglerTicks + 1 : 0;
        if (InfectedToSpawn == 0 && InfectedAlive == 0 && !goalOpen && !DirectorHordeComing)
        {
            bool success = encounter == OperationEncounter.PatientZero ? QuestComplete
                : encounter == OperationEncounter.Alarm || (HoldFlags & HoldFailedFlag) == 0;
            FinishOperationEncounter(success);
            return;
        }
        Vector3? focus = OperationObjective(encounter, out Vector3 objective) ? objective : (Vector3?)null;
        if (goalOpen && InfectedToSpawn == 0) TickOperationTrickle(objective);
        else SpawnCoopWave(focus, encounter == OperationEncounter.Alarm || encounter == OperationEncounter.Touchdown);
    }

    // Host: the coolant run is done once every terminal runs, and fails when no new terminal starts
    // for a while (the started ones stay on)
    private void TickCoolantRun()
    {
        int started = QuestRules.Count(CoolingTerminalsActivated);
        if (CoolingTerminalsActivated == RequiredCoolingMask)
        {
            HoldFlags |= HoldDoneFlag;
            return;
        }
        if (started != HoldTicks)
        {
            HoldTicks = started;
            HoldStallTicks = 0;
        }
        else if (++HoldStallTicks >= TicksFor(OperationRules.CoolantStallSeconds))
        {
            HoldFlags |= HoldFailedFlag;
            RPC_OperationEvent((byte)OperationEncounter.CoolantRun, (byte)OperationEventKind.Failed, 0);
        }
    }

    // Host: a hold's progress (a survivor at the objective, uncontested; at the device, no conduit down),
    // the device's integrity, conduit faults, the stage surge and the decode's Hive Mind
    private void TickOperationHold(OperationEncounter encounter)
    {
        if (!OperationObjective(encounter, out Vector3 target)) { HoldFlags |= HoldFailedFlag; return; }
        bool device = OperationRules.IsDeviceStage(encounter);
        float reach = device ? QuestRules.ChargeRadius : OperationRules.HoldReach;
        bool defended = false;
        foreach (Player player in Player.All)
            if (player != null && !player.IsDead && !player.IsDowned && NearObjective(player.transform.position, target, reach)) { defended = true; break; }
        bool contested = false;
        int attackers = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead || enemy.Kind == InfectedKind.EnergyNode) continue;
            if (device && NearObjective(enemy.transform.position, target, OperationRules.DeviceAttackReach)) attackers++;
            else if (!device && NearObjective(enemy.transform.position, target, OperationRules.HoldContestReach)) contested = true;
        }
        int required = HoldTicksRequired;
        if (device)
        {
            if (ConduitTripped == 0 && questConduitPoints.Count > 0)
            {
                int fault = OperationRules.ConduitFaultAt(ConduitFaultsResolved, HoldTicks, required);
                if (fault >= 0)
                {
                    ConduitTripped = (byte)(1 + (fault + OutbreakRunSeed % questConduitPoints.Count + (int)encounter) % questConduitPoints.Count);
                    RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.ConduitTripped, ConduitTripped);
                }
            }
            if (ConduitTripped != 0 && BotAtConduit(ConduitTripped - 1)) RestoreConduit(PlayerRef.None);
            DeviceIntegrity = OperationRules.DrainIntegrity(DeviceIntegrity, attackers, ConduitTripped != 0 ? 1 : 0, Runner.Tick.Raw, Mathf.RoundToInt(1f / Runner.DeltaTime));
            if (DeviceIntegrity <= 0)
            {
                HoldFlags |= HoldFailedFlag;
                RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.Failed, 0);
                return;
            }
            contested = ConduitTripped != 0;
        }
        HoldStallTicks = defended ? 0 : HoldStallTicks + 1;
        if (HoldStallTicks >= TicksFor(OperationRules.HoldStallSeconds))
        {
            HoldFlags |= HoldFailedFlag;
            RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.Failed, 0);
            return;
        }
        if (defended && !contested) HoldTicks = Mathf.Min(required, HoldTicks + 1);
        if ((HoldFlags & HoldSurgeFlag) == 0 && Runner.Tick.Raw >= surgeRetryTick)
        {
            if (device && HoldTicks >= required * OperationRules.SurgeAt) SendStageSurge(encounter, target);
            else if (encounter == OperationEncounter.Decode && HoldTicks >= required - TicksFor(OperationRules.DecodeHiveMindSeconds)) SendDecodeHiveMind(target);
        }
        if (HoldTicks >= required)
        {
            HoldFlags |= HoldDoneFlag;
            RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.HoldComplete, 0);
        }
    }

    private bool BotAtConduit(int index)
    {
        if (index < 0 || index >= questConduitPoints.Count) return false;
        Vector3 conduit = questPoints[questConduitPoints[index]].position;
        foreach (Player bot in Player.All)
            if (bot != null && bot.IsBot && !bot.IsDead && !bot.IsDowned && NearObjective(bot.transform.position, conduit, OperationRules.ConduitReach)) return true;
        return false;
    }

    // Host: a survivor (or a bot standing at it) restarts the tripped conduit
    private void RestoreConduit(PlayerRef player)
    {
        if (ConduitTripped == 0) return;
        byte conduit = ConduitTripped;
        ConduitTripped = 0;
        ConduitFaultsResolved++;
        RPC_ConduitRestored(conduit, player);
    }

    // Host: an entrance that isn't ready yet (its warning, a barricade) or a full field puts a surge off;
    // it tries again shortly instead of being lost
    private void RetrySurgeLater() =>
        surgeRetryTick = Runner.Tick.Raw + TicksFor(spawnWaitingOnBreach ? breachRetrySeconds : 0.5f);

    // Host: the device stage's surge: its elite (seeded affix) and a burst of escort round the device.
    // It counts as sent (and is announced) once the elite is in; the elite comes even on a full field.
    private void SendStageSurge(OperationEncounter encounter, Vector3 device)
    {
        InfectedKind eliteKind = OperationRules.StageElite(encounter);
        EliteAffix affix = (EliteAffix)(1 + Mathf.Abs((OutbreakRunSeed % 1000) + (int)encounter) % 4);
        int extra = Mathf.Max(1, SpawnSlots(2 + CoopSquadSize / 2));
        for (int i = 0; i < extra; i++)
        {
            InfectedKind kind = i == 0 ? eliteKind : (i % 2 == 0 ? InfectedKind.Rusher : InfectedKind.Standard);
            int health = InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave);
            if (i == 0) health = Mathf.CeilToInt(health * InfectedRules.EliteHealthScale);
            if (!TryInfectedSpawn(out Vector3 entry, device, true, true)
                || !SpawnInfected(kind, entry, health, false, i == 0 && InfectedRules.CanBeElite(kind) ? affix : EliteAffix.None))
            {
                if (i == 0) RetrySurgeLater();
                return;
            }
            if (i > 0) continue;
            HoldFlags |= HoldSurgeFlag;
            RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.Surge, 0);
        }
    }

    // Host: the Hive Mind joins the decode for its last seconds
    private void SendDecodeHiveMind(Vector3 receiver)
    {
        int health = Mathf.RoundToInt(InfectedRules.BossHealth(ScalingWave, CoopSquadSize, OutbreakDifficulty) * InfectedRules.BossVariantHealthScale(BossVariant.HiveMind));
        if (!TryInfectedSpawn(out Vector3 entry, receiver, true, true) || !SpawnInfected(InfectedKind.PatientZero, entry, health))
        {
            RetrySurgeLater();
            return;
        }
        HoldFlags |= HoldSurgeFlag;
        RPC_OperationEvent((byte)OperationEncounter.Decode, (byte)OperationEventKind.Surge, 0);
    }

    // Host: once a goal's own infected have all come in, a small group keeps coming at the objective
    // until it's done (like extraction)
    private void TickOperationTrickle(Vector3 objective)
    {
        if (!EncounterCanSpawn || !operationTrickleTimer.ExpiredOrNotRunning(Runner)) return;
        operationTrickleTimer = TickTimer.CreateFromSeconds(Runner, FacilityBalance.ExtractionInterval(CoopSquadSize, OutbreakDifficulty) + 1f);
        int target = Mathf.Min(CoopActiveLimit, Mathf.Clamp(CoopSquadSize + 2, 3, 6));
        int count = EncounterReliability.SpawnSlots(target, Mathf.Max(InfectedAlive, InfectedDrone.All.Count), FacilityBalance.ExtractionBurst(CoopSquadSize));
        List<InfectedKind> plan = CoopWaveComposition();
        for (int i = 0; i < count; i++)
        {
            if (!TryInfectedSpawn(out Vector3 entry, objective, true, InfectedAlive == 0)) break;
            InfectedKind kind = plan.Count > 0 ? plan[(Runner.Tick.Raw / 7 + i) % plan.Count] : InfectedKind.Standard;
            if (kind == InfectedKind.PatientZero) kind = InfectedKind.Standard;
            if (!SpawnInfected(kind, entry, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave))) break;
        }
    }

    // Host: the encounter is over (its infected cleared). A cleared objective counts, raises the
    // threat and pays; a failed one can be started again from the next preparation.
    private void FinishOperationEncounter(bool success)
    {
        OperationEncounter encounter = ActiveEncounter;
        CoopQuestWave = false;
        ConduitTripped = 0;
        if (success && OperationRules.IsObjective(encounter))
        {
            OperationProgress = OperationRules.Complete(OperationProgress, encounter);
            OutbreakWave = OperationRules.ObjectivesDone(OperationProgress);
            ContainmentClearedWave = Mathf.Max(ContainmentClearedWave, OutbreakWave);
            AlarmStreak = 0;
            switch (encounter)
            {
                case OperationEncounter.CrewLog: QuestLogs |= 1; break;
                case OperationEncounter.TunnelLog: QuestLogs |= 2; break;
                // The Warden carried the third log: its data core
                case OperationEncounter.Warden: QuestLogs |= 4; break;
                case OperationEncounter.Decode:
                    QuestDecoded = true;
                    OpenVaultDoors();
                    break;
            }
            AwardTeamScrap(OperationRules.ObjectiveScrap, ScrapSource.Quest);
            PacingWaveCleared();
            RPC_ObjectiveCleared((byte)encounter, OperationProgress, GrantFacilityFund());
        }
        else
        {
            PacingWaveCleared();
            // A failed hold was announced as it failed
            if (encounter != OperationEncounter.Alarm && !OperationHoldFailed)
                RPC_OperationEvent((byte)encounter, (byte)OperationEventKind.Failed, 0);
        }
        HoldFlags = 0;
        ActiveEncounter = OperationEncounter.None;
        BeginCoopPreparation();
    }

    // Where an encounter is fought (its objective), if it has one
    private bool OperationObjective(OperationEncounter encounter, out Vector3 position)
    {
        position = default;
        switch (encounter)
        {
            case OperationEncounter.CoolantRun:
            case OperationEncounter.Reactor:
                if (!coopPowerConsole.HasValue) return false;
                position = coopPowerConsole.Value; return true;
            case OperationEncounter.CrewLog:
            case OperationEncounter.TunnelLog:
                int log = encounter - OperationEncounter.CrewLog;
                if (log >= questLogPoints.Count) return false;
                position = questPoints[questLogPoints[log]].position; return true;
            case OperationEncounter.DeviceStage1:
            case OperationEncounter.DeviceStage2:
            case OperationEncounter.DeviceStage3:
                if (questDevicePoint < 0) return false;
                position = questPoints[questDevicePoint].position; return true;
            case OperationEncounter.Decode:
                if (questDecoderPoint < 0) return false;
                position = questPoints[questDecoderPoint].position; return true;
            case OperationEncounter.PatientZero:
                if (!coopArena.HasValue) return false;
                position = coopArena.Value; return true;
            case OperationEncounter.Extraction:
                if (questExtractionPoint < 0) return false;
                position = ExtractionTarget; return true;
        }
        return false;
    }

    // Host, from InfectedDrone: during a device stage, two infected in three within reach go for the
    // device instead of the squad, unless a survivor gets in their way
    internal bool TryOperationLure(uint id, Vector3 from, out Vector3 destination)
    {
        destination = default;
        if (!IsOperation || !CoopCombatActive || !OperationRules.IsDeviceStage(ActiveEncounter) || OperationHoldDone
            || id % OperationRules.LureOneIn == 0 || questDevicePoint < 0) return false;
        destination = questPoints[questDevicePoint].position;
        if ((from - destination).sqrMagnitude > OperationRules.LureRadius * OperationRules.LureRadius) return false;
        foreach (Player player in Player.All)
            if (player != null && !player.IsDead && !player.IsDowned
                && (player.transform.position - from).sqrMagnitude < OperationRules.LureInterceptReach * OperationRules.LureInterceptReach) return false;
        return true;
    }

    // The tripped conduit's position (bots go and restart it; the HUD marks it)
    internal bool TryTrippedConduit(out Vector3 position)
    {
        position = default;
        int index = ConduitTripped - 1;
        if (index < 0 || index >= questConduitPoints.Count) return false;
        position = questPoints[questConduitPoints[index]].position;
        return true;
    }

    // Host, for bots: the hold under way (or the tripped conduit)
    private bool TryOperationBotObjective(out Vector3 position, out float radius)
    {
        radius = 4f;
        if (OperationHoldFailed || OperationHoldDone) { position = default; return false; }
        if (ActiveEncounter == OperationEncounter.CoolantRun)
        {
            for (int i = 0; i < coopCoolingTerminals.Count; i++)
            {
                if ((CoolingTerminalsActivated & (1 << i)) != 0) continue;
                position = coopCoolingTerminals[i];
                radius = 3f;
                return true;
            }
            position = default;
            return false;
        }
        if (OperationRules.IsDeviceStage(ActiveEncounter) && TryTrippedConduit(out position)) { radius = 1.5f; return true; }
        if (OperationRules.IsHold(ActiveEncounter) && OperationObjective(ActiveEncounter, out position))
        {
            radius = OperationRules.IsDeviceStage(ActiveEncounter) ? 5f : 3f;
            return true;
        }
        position = default;
        return false;
    }

    private enum OperationEventKind : byte
    {
        Starting,
        ConduitTripped,
        Surge,
        HoldComplete,
        Failed
    }

    // value: the tripped conduit (index + 1). Sent with the event, since the networked state may arrive after it.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_OperationEvent(byte encounterValue, byte kindValue, byte value)
    {
        var encounter = (OperationEncounter)encounterValue;
        var kind = (OperationEventKind)kindValue;
        string name = OperationRules.Name(encounter);
        switch (kind)
        {
            case OperationEventKind.Starting:
                ShowMessage($"{name}  /  STARTING", PopupQueue.Kind.Urgent);
                break;
            case OperationEventKind.ConduitTripped:
                GameSfx.Play2D(GameSfx.Alert, 0.045f, 1.1f);
                ShowMessage($"CONDUIT {(char)('A' + Mathf.Max(1, value) - 1)} TRIPPED  /  RESTART IT  ·  THE DEVICE IS LOSING INTEGRITY", PopupQueue.Kind.Urgent);
                break;
            case OperationEventKind.Surge:
                GameSfx.Play2D(GameSfx.Alert, 0.045f, 0.85f);
                FeedbackUI.Callout(encounter == OperationEncounter.Decode ? "HIVE MIND INCOMING" : "STAGE SURGE",
                    encounter == OperationEncounter.Decode ? "IT WANTS THE RECEIVER  ·  KEEP DECODING" : $"AN ELITE {OperationRules.StageElite(encounter).ToString().ToUpperInvariant()} LEADS IT  ·  PROTECT THE DEVICE", 2, false, false, priority: HudAttention.Priority.High);
                break;
            case OperationEventKind.HoldComplete:
                GameSfx.Play2D(GameSfx.PowerRestored, 0.086f, 1.2f);
                ShowMessage($"{name} COMPLETE  /  CLEAR THE REMAINING INFECTED", PopupQueue.Kind.Urgent);
                break;
            case OperationEventKind.Failed:
                GameSfx.Play2D(GameSfx.Alert, 0.045f, 0.7f);
                ShowMessage($"{name} FAILED  /  START IT AGAIN FROM THE NEXT PREPARATION", PopupQueue.Kind.Urgent);
                break;
        }
    }

    // A cleared objective: one urgent line with everything it paid, then what's next and (as a tip, so it
    // stays up long enough to read) the research log it recovered. progress and fund come with the event,
    // since the networked state may arrive after it.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ObjectiveCleared(byte encounterValue, int progress, int fund)
    {
        var encounter = (OperationEncounter)encounterValue;
        GameSfx.Play2D(GameSfx.PaChime, 0.058f);
        string reward = $"+{OperationRules.ObjectiveScrap} SCRAP" + (fund > 0 ? $"  ·  +{fund} FACILITY FUND" : "");
        ShowMessage(TouchControls.UsingTouch ? $"{OperationRules.Name(encounter)} CLEARED  ·  {reward}"
            : $"OBJECTIVE CLEARED  ·  {OperationRules.Name(encounter)}  ·  {reward}  ·  OPERATION {OperationRules.ObjectivesDone(progress)}/{OperationRules.ObjectiveCount}",
            PopupQueue.Kind.Urgent);
        string next = OperationRules.NextStep(progress);
        if (encounter == OperationEncounter.Overseer) ShowMessage("THE OVERSEER CARRIED THE CIPHER  /  DECODE THE RELEASE CODE AT THE OBSERVATORY RECEIVER");
        else if (encounter == OperationEncounter.Decode) ShowMessage("RELEASE CODE ACCEPTED  /  THE VAULT IS OPEN  ·  " + next);
        else if (next.Length > 0 && !TouchControls.UsingTouch) ShowMessage("NEXT  ·  " + next);
        string log = encounter == OperationEncounter.CrewLog ? ResearchLogs[0] : encounter == OperationEncounter.TunnelLog ? ResearchLogs[1] : encounter == OperationEncounter.Warden ? ResearchLogs[2] : null;
        if (log != null) ShowMessage((encounter == OperationEncounter.Warden ? "THE WARDEN'S DATA CORE  ·  LOG: " : "LOG: ") + log, PopupQueue.Kind.Tip);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ConduitRestored(byte conduit, PlayerRef player)
    {
        GameSfx.Play2D(GameSfx.StationInstall, 0.067f);
        string who = player == PlayerRef.None ? "A SQUAD BOT" : player == Runner.LocalPlayer ? "YOU" : CoopName(player);
        ShowMessage($"{who} RESTARTED CONDUIT {(char)('A' + conduit - 1)}  /  THE DEVICE IS STABILIZING");
    }

    private static string OperationBlurb(OperationEncounter encounter)
    {
        switch (encounter)
        {
            case OperationEncounter.Touchdown: return "HOLD THE LANDING BAY";
            case OperationEncounter.CoolantRun: return "START ALL THREE COOLANT TERMINALS";
            case OperationEncounter.Reactor: return "HOLD THE REACTOR CONSOLE  ·  RESTART FAILING COOLANT";
            case OperationEncounter.CrewLog:
            case OperationEncounter.TunnelLog: return $"STAY AT THE TERMINAL  ·  {OperationRules.LogDownloadSeconds:0}s DOWNLOAD";
            case OperationEncounter.Warden: return "IT CARRIES THE LAST RESEARCH LOG";
            case OperationEncounter.DeviceStage1:
            case OperationEncounter.DeviceStage2:
            case OperationEncounter.DeviceStage3: return "KEEP THEM OFF THE DEVICE  ·  RESTART TRIPPED CONDUITS";
            case OperationEncounter.Overseer: return "IT CARRIES THE CIPHER";
            case OperationEncounter.Decode: return $"HOLD THE RECEIVER  ·  {OperationRules.DecodeSeconds:0}s";
            case OperationEncounter.PatientZero: return "END IT";
            case OperationEncounter.Extraction: return "CHARGE THE RELAY THEN RETURN TO THE SHUTTLE";
            default: return "";
        }
    }

    private void SaveOperation(MigrationCarry saved)
    {
        saved.operationProgress = OperationProgress;
        saved.activeEncounter = ActiveEncounter;
        saved.pendingEncounter = PendingEncounter;
        saved.alarmStreak = AlarmStreak;
        saved.holdTicks = HoldTicks;
        saved.holdStallTicks = HoldStallTicks;
        saved.deviceIntegrity = DeviceIntegrity;
        saved.conduitTripped = ConduitTripped;
        saved.conduitFaultsResolved = ConduitFaultsResolved;
        saved.holdFlags = HoldFlags;
        saved.operationTrickleLeft = SaveEncounterTimer(operationTrickleTimer);
    }

    private void RestoreOperation(MigrationCarry saved)
    {
        OperationProgress = saved.operationProgress;
        ActiveEncounter = saved.activeEncounter;
        PendingEncounter = saved.pendingEncounter;
        AlarmStreak = saved.alarmStreak;
        HoldTicks = saved.holdTicks;
        HoldStallTicks = saved.holdStallTicks;
        DeviceIntegrity = saved.deviceIntegrity;
        ConduitTripped = saved.conduitTripped;
        ConduitFaultsResolved = saved.conduitFaultsResolved;
        HoldFlags = saved.holdFlags;
        operationTrickleTimer = RestoreEncounterTimer(saved.operationTrickleLeft);
    }
}
