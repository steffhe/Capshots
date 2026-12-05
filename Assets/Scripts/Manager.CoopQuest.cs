// Containment 09's optional main quest, Operation: Patient Zero (Core/QuestRules). Research logs hidden
// round the facility can be recovered at any time; once Reactor power is restored, special infected
// sometimes drop corrupted cores. With all three of each, terminals in the Labs, Reactor and Biodome
// can be calibrated, which brings the Labs' containment device online: eliminations near it charge it.
// The charged device lets the Observatory decode the transmission, which unseals the Containment
// Vault's door (team Scrap, Manager.CoopMap.cs). When every living survivor is inside the Vault during
// a preparation, the encounter wave starts: the quest's four-phase Patient Zero (InfectedDrone), its
// energy nodes and summons. Destroying it completes the operation: the other infected collapse, everyone
// in the run unlocks the Patient Zero Crown, and extraction opens at the Landing Bay shuttle (the
// squad gathers there to win), or the run keeps going with no final wave.
// Host: validates interactions (queued from RPCs and handled in TickCoopPower, like doors), drops and
// collects cores, counts device charge, holds preparation while part of the squad waits in the Vault
// and owns the extraction; quest progress, the encounter flag, a core on the floor, the Vault gather
// budget and a running extraction or evacuation are carried through host migration.
// Everyone: markers, prompts, the tracker and messages follow networked state and RPCs (cosmetic).
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public class CoopQuestPoint
{
    public QuestPointKind kind;
    public Vector3 position;
    // The floating marker (cosmetic, no collider), tinted by the Manager
    public Transform marker;
    public Renderer glow;
    public Vector3 markerRest;
}

public partial class Manager
{
    private enum QuestEvent : byte
    {
        Log,
        CoreDropped,
        CoreCollected,
        CoreLost,
        Calibrated,
        Charge,
        Charged,
        Decoded,
        EncounterStarting,
        ExtractionCalled,
        EvacuationCalled,
        EvacuationExpired,
        EvacuationArrived,
        CalibrationStarted,
        CalibrationFailed,
        CalibrationPulse,
    }

    // Recovered research logs and calibrated terminals: bit n for the n-th point of that kind
    [Networked] private byte QuestLogs { get; set; }
    [Networked] private byte QuestCores { get; set; }
    [Networked] private byte QuestCalibrated { get; set; }
    [Networked] private byte ActiveCalibration { get; set; }
    [Networked] private int CalibrationProgress { get; set; }
    [Networked] private int CalibrationTime { get; set; }
    [Networked] private int CalibrationPulseWait { get; set; }
    [Networked] private int CalibrationReinforcements { get; set; }
    [Networked] private int CalibrationSpawnDelay { get; set; }
    [Networked] private int QuestCharge { get; set; }
    [Networked] private NetworkBool QuestDecoded { get; set; }
    [Networked] private NetworkBool QuestComplete { get; set; }
    // The wave being prepared or fought is the Vault encounter (opened by the quest's Patient Zero)
    [Networked] private NetworkBool CoopQuestWave { get; set; }
    // Ticks this preparation may still be held while part of the squad waits in the Vault
    [Networked] private int VaultGatherTicks { get; set; }
    // A corrupted core lying where a special infected fell, until collected or it dissolves
    [Networked] private int QuestCoreMisses { get; set; }
    [Networked] private NetworkBool QuestCoreDropped { get; set; }
    [Networked] private Vector3 QuestCorePosition { get; set; }
    [Networked] private TickTimer QuestCoreTimer { get; set; }
    // Extraction: called at the shuttle; counts while the whole squad is gathered there
    [Networked] private NetworkBool ExtractionStarted { get; set; }
    [Networked] private NetworkBool EvacuationTravel { get; set; }
    [Networked] private TickTimer EvacuationDeadline { get; set; }
    private const byte EvacuationRequest = byte.MaxValue;
    [Networked] private int ExtractionTicks { get; set; }
    [Networked] private NetworkBool CoopExtracted { get; set; }

    private static readonly Color QuestColor = new Color(0.45f, 0.92f, 1f);
    private static readonly Color QuestDoneColor = new Color(0.43f, 0.94f, 0.56f);
    private static readonly Color QuestIdleColor = new Color(0.95f, 0.22f, 0.35f);
    private static readonly Color QuestReadyColor = new Color(1f, 0.76f, 0.3f);
    private static readonly string[] ResearchLogs =
    {
        "\"SUBJECT ZERO ANSWERED THE CAP SIGNAL. IT WASN'T SUPPOSED TO ANSWER.\"",
        "\"THE CORES SPREAD IT DRONE TO DRONE. WE SEALED IT IN THE VAULT AND CUT THE RELAY.\"",
        "\"IF YOU HEAR THIS, THE VAULT ONLY OPENS TO THE OBSERVATORY'S CODE. DON'T OPEN IT.\"",
    };

    private readonly List<CoopQuestPoint> questPoints = new List<CoopQuestPoint>();
    private readonly List<int> questLogPoints = new List<int>();
    private readonly List<int> questCalibrationPoints = new List<int>();
    private int questDevicePoint = -1, questDecoderPoint = -1, questExtractionPoint = -1;
    private readonly Dictionary<PlayerRef, byte> pendingQuestRequests = new Dictionary<PlayerRef, byte>();
    private int promptQuest = -1;
    private Text questTracker, questLoadout, questHeading, questStage;
    private Image[] questStageSegments;
    private float nextQuestTrackerRefresh;
    private const int QuestStageCount = 8;
    private Transform questCoreVisual;
    private MaterialPropertyBlock questBlock;

    // The map has every quest location, the Reactor objective and the Vault
    private bool HasQuest => questLogPoints.Count == QuestRules.LogCount && questCalibrationPoints.Count == QuestRules.CalibrationCount
        && questDevicePoint >= 0 && questDecoderPoint >= 0 && questExtractionPoint >= 0 && coopArena.HasValue && HasReactorPowerSystem;

    // The Vault's door can be bought once the transmission is decoded (or at once on a map without the quest)
    private bool VaultUnsealed => !HasQuest || QuestDecoded;

    private bool VaultOpen
    {
        get
        {
            foreach (CoopMapDoor door in coopDoors)
            {
                if (door.effect == CoopMapDoor.VaultEffect && !CoopRules.IsDoorOpen(OpenDoors, door.id)) return false;
            }
            return true;
        }
    }

    private QuestStep CurrentQuestStep => QuestRules.Step(PowerRestored, QuestLogs, QuestCores, QuestCalibrated,
        QuestCharge, QuestDecoded, VaultOpen, QuestComplete);

    // Whether the run still ends at OutbreakFinalWave: not in Endless, nor once the operation is complete
    public bool OutbreakHasFinalWave => !OutbreakEndless && !(Object != null && Object.IsValid && QuestComplete);

    internal void SetCoopQuest(List<CoopQuestPoint> points)
    {
        questPoints.Clear();
        questLogPoints.Clear();
        questCalibrationPoints.Clear();
        questDevicePoint = questDecoderPoint = questExtractionPoint = -1;
        if (points != null)
        {
            foreach (CoopQuestPoint point in points)
            {
                int index = questPoints.Count;
                if (point.marker != null) point.markerRest = point.marker.position;
                questPoints.Add(point);
                switch (point.kind)
                {
                    case QuestPointKind.Log: questLogPoints.Add(index); break;
                    case QuestPointKind.Calibration: questCalibrationPoints.Add(index); break;
                    case QuestPointKind.Device: questDevicePoint = index; break;
                    case QuestPointKind.Decoder: questDecoderPoint = index; break;
                    case QuestPointKind.Extraction: questExtractionPoint = index; break;
                }
            }
        }
        pendingQuestRequests.Clear();
        promptQuest = -1;
    }

    #region Host

    private void ProcessCoopQuestRequests()
    {
        foreach (KeyValuePair<PlayerRef, byte> request in pendingQuestRequests)
            QuestInteract(request.Key, request.Value);
        pendingQuestRequests.Clear();
    }

    private void QuestInteract(PlayerRef player, byte index)
    {
        if (!HasQuest || !CoopPurchasesOpen || CoopMigrationPaused) return;
        if (index == EvacuationRequest)
        {
            Player caller = Player.FindPlayer(player);
            if (!QuestComplete || ExtractionStarted || caller == null || caller.IsDead || caller.IsDowned || !QuestRules.InVault(caller.transform.position, coopArena.Value)) return;
            ExtractionStarted = true;
            EvacuationTravel = true;
            EvacuationDeadline = TickTimer.CreateFromSeconds(Runner, QuestRules.EvacuationTravelSeconds);
            ExtractionTicks = 0;
            if (OutbreakPhase == CoopPhase.Preparing) CoopDeadline = TickTimer.CreateFromSeconds(Runner, 3f);
            RPC_QuestEvent((byte)QuestEvent.EvacuationCalled, 0, player);
            return;
        }
        if (index >= questPoints.Count) return;
        CoopQuestPoint point = questPoints[index];
        if (!PlayerNearObjective(player, point.position, QuestRules.InteractReach + CoopRules.ReachSlack)) return;
        switch (point.kind)
        {
            case QuestPointKind.Log:
            {
                int bit = 1 << questLogPoints.IndexOf(index);
                if ((QuestLogs & bit) != 0) return;
                QuestLogs |= (byte)bit;
                AwardTeamScrap(QuestRules.LogScrap);
                RPC_QuestEvent((byte)QuestEvent.Log, (byte)questLogPoints.IndexOf(index), player);
                break;
            }
            case QuestPointKind.Calibration:
            {
                int task = questCalibrationPoints.IndexOf(index);
                if (task < 0 || (QuestCalibrated & (1 << task)) != 0 || !QuestRules.CanCalibrate(PowerRestored, QuestLogs, QuestCores)) return;
                if (ActiveCalibration == 0)
                {
                    if (CoopQuestWave || ExtractionStarted || DedicatedReactor) return;
                    ActiveCalibration = (byte)(task + 1);
                    CalibrationProgress = 0; CalibrationTime = TicksFor(QuestRules.CalibrationTimeout);
                    CalibrationPulseWait = 0; CalibrationSpawnDelay = 0;
                    CalibrationReinforcements = QuestRules.CalibrationReinforcements(task);
                    RPC_QuestEvent((byte)QuestEvent.CalibrationStarted, (byte)task, player);
                }
                else if (ActiveCalibration == task + 1 && task == 2
                    && QuestRules.CanPulse(CoopCombatActive, CalibrationPulseWait, CalibrationContested(point.position)))
                {
                    CalibrationProgress++;
                    CalibrationPulseWait = TicksFor(QuestRules.BiodomePulseSeconds);
                    RPC_QuestEvent((byte)QuestEvent.CalibrationPulse, (byte)CalibrationProgress, player);
                }
                break;
            }
            case QuestPointKind.Decoder:
                if (!QuestRules.CanDecode(QuestCharge, QuestDecoded)) return;
                QuestDecoded = true;
                AwardTeamScrap(QuestRules.DecodeScrap);
                RPC_QuestEvent((byte)QuestEvent.Decoded, 0, player);
                break;
            case QuestPointKind.Extraction:
                if (!QuestComplete || ExtractionStarted) return;
                ExtractionStarted = true;
                ExtractionTicks = 0;
                if (OutbreakPhase == CoopPhase.Preparing) CoopDeadline = TickTimer.CreateFromSeconds(Runner, 3f);
                RPC_QuestEvent((byte)QuestEvent.ExtractionCalled, 0, player);
                break;
        }
    }

    // Host tick: cores dissolve or are picked up, the Vault encounter starts once the squad is inside
    // it during a preparation, and extraction counts while everyone is at the shuttle
    private void TickCoopQuest()
    {
        if (!HasStateAuthority || !Runner.IsForward || !HasQuest || State != GameState.Playing || CoopMigrationPaused) return;
        if (OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;
        if (QuestCoreDropped)
        {
            if (QuestCoreTimer.Expired(Runner))
            {
                QuestCoreDropped = false;
                RPC_QuestEvent((byte)QuestEvent.CoreLost, QuestCores, PlayerRef.None);
            }
            else
            {
                foreach (Player player in Player.All)
                {
                    if (player == null || player.IsBot || player.IsDead || player.IsDowned
                        || !NearObjective(player.transform.position, QuestCorePosition, QuestRules.CorePickupReach)) continue;
                    QuestCoreDropped = false;
                    QuestCores = (byte)Mathf.Min(QuestRules.CoreCount, QuestCores + 1);
                    AwardTeamScrap(QuestRules.CoreScrap);
                    RPC_QuestEvent((byte)QuestEvent.CoreCollected, QuestCores, player.Owner);
                    break;
                }
            }
        }

        TickResearchCalibration();

        if (OutbreakPhase == CoopPhase.Preparing && QuestDecoded && !QuestComplete && !CoopQuestWave && VaultOpen)
        {
            int inside = SquadCount(position => QuestRules.InVault(position, coopArena.Value), out int alive);
            if (inside == alive && alive > 0)
            {
                CoopQuestWave = true;
                CoopDeadline = TickTimer.CreateFromSeconds(Runner, 3f);
                RPC_QuestEvent((byte)QuestEvent.EncounterStarting, 0, PlayerRef.None);
            }
            else if (QuestRules.HoldsPreparation(inside, alive, CoopDeadline.RemainingTime(Runner) ?? 0f, VaultGatherTicks))
            {
                VaultGatherTicks--;
                CoopDeadline = TickTimer.CreateFromSeconds(Runner, QuestRules.VaultGatherHoldSeconds);
            }
        }

        if (!ExtractionStarted) return;
        Vector3 shuttle = questPoints[questExtractionPoint].position;
        int gathered = SquadCount(position => QuestRules.AtExtraction(position, shuttle), out int squad);
        if (EvacuationTravel)
        {
            if (QuestRules.EvacuationArrived(gathered, squad))
            {
                EvacuationTravel = false;
                EvacuationDeadline = TickTimer.None;
                RPC_QuestEvent((byte)QuestEvent.EvacuationArrived, 0, PlayerRef.None);
            }
            else if (EvacuationDeadline.Expired(Runner))
            {
                EvacuationTravel = false;
                EvacuationDeadline = TickTimer.None;
                ExtractionStarted = false;
                ExtractionTicks = 0;
                RPC_QuestEvent((byte)QuestEvent.EvacuationExpired, 0, PlayerRef.None);
            }
            return;
        }
        if (OutbreakPhase != CoopPhase.WaveActive) return;
        bool contested = ExtractionContested(shuttle);
        bool humanUp = false;
        foreach (Player body in Player.All)
            if (body != null && !body.IsBot && !body.IsDead && !body.IsDowned) { humanUp = true; break; }
        ExtractionTicks = QuestRules.NextExtractionTicks(ExtractionTicks, gathered, squad, contested, humanUp, Runner.Tick.Raw);
        if (ExtractionTicks < TicksFor(QuestRules.ExtractionSeconds)) return;
        CoopExtracted = true;
        OutbreakPhase = CoopPhase.Victory;
    }

    private static bool ExtractionContested(Vector3 shuttle)
    {
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && NearObjective(enemy.transform.position, shuttle, QuestRules.ExtractionContestRadius)) return true;
        return false;
    }

    private static bool CalibrationContested(Vector3 terminal)
    {
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && NearObjective(enemy.transform.position, terminal, QuestRules.CalibrationContestRadius)) return true;
        return false;
    }

    // How many survivors still in the run (not eliminated) are where the test says, out of them all
    private int SquadCount(System.Func<Vector3, bool> test, out int alive)
    {
        alive = 0;
        int count = 0;
        foreach (Player player in Player.All)
        {
            if (player == null || player.Object == null || !player.Object.IsValid || player.IsBot || player.IsDead) continue;
            alive++;
            if (test(player.transform.position)) count++;
        }
        return count;
    }

    private bool TryCalibrationPosition(out Vector3 position)
    {
        position = default;
        if (ActiveCalibration == 0 || ActiveCalibration > questCalibrationPoints.Count) return false;
        position = questPoints[questCalibrationPoints[ActiveCalibration - 1]].position;
        return true;
    }

    private string CalibrationStatus()
    {
        int task = ActiveCalibration - 1;
        if (task < 0 || task >= QuestRules.CalibrationCount) return "";
        int seconds = Mathf.CeilToInt(Mathf.Max(0, CalibrationTime) * Runner.DeltaTime);
        string progress = task == 0 ? $"{CalibrationProgress}/{QuestRules.LabCalibrationKills} LOCAL ELIMINATIONS"
            : task == 1 ? $"{Mathf.CeilToInt(Mathf.Max(0, TicksFor(QuestRules.ReactorCalibrationHold) - CalibrationProgress) * Runner.DeltaTime)}s HOLD"
            : $"{CalibrationProgress}/{QuestRules.BiodomeCalibrationPulses} PULSES" + (CalibrationPulseWait > 0 ? $" / RECHARGE {Mathf.CeilToInt(CalibrationPulseWait * Runner.DeltaTime)}s" : " / READY");
        return QuestRules.CalibrationName(task) + " / " + progress + " / " + seconds + "s";
    }

    private void TickResearchCalibration()
    {
        if (!TryCalibrationPosition(out Vector3 position) || !CoopCombatActive) return;
        int task = ActiveCalibration - 1;
        bool present = false;
        foreach (Player human in Player.All)
            if (human != null && !human.IsBot && !human.IsDead && !human.IsDowned && NearObjective(human.transform.position, position, QuestRules.CalibrationRadius))
            { present = true; break; }
        if (task == 1)
            CalibrationProgress = QuestRules.CalibrationHoldProgress(CalibrationProgress, present, CalibrationContested(position));
        if (CalibrationPulseWait > 0) CalibrationPulseWait--;
        CalibrationTime--;
        if (QuestRules.CalibrationComplete(task, CalibrationProgress, TicksFor(QuestRules.ReactorCalibrationHold)))
        {
            QuestCalibrated |= (byte)(1 << task);
            ActiveCalibration = 0; CalibrationReinforcements = 0;
            AwardTeamScrap(QuestRules.CalibrationScrap);
            RPC_QuestEvent((byte)QuestEvent.Calibrated, (byte)QuestRules.Count(QuestCalibrated), PlayerRef.None);
            return;
        }
        if (CalibrationTime <= 0)
        {
            ActiveCalibration = 0; CalibrationReinforcements = 0;
            RPC_QuestEvent((byte)QuestEvent.CalibrationFailed, (byte)task, PlayerRef.None);
            return;
        }
        if (!present || CalibrationReinforcements <= 0 || !EncounterCanSpawn) return;
        CalibrationSpawnDelay = Mathf.Max(0, CalibrationSpawnDelay - 1);
        if (CalibrationSpawnDelay > 0 || SpawnSlots(1) == 0) return;
        CalibrationSpawnDelay = TicksFor(3f);
        if (TryInfectedSpawn(out Vector3 entry, position, true, InfectedAlive == 0))
        {
            InfectedKind kind = task == 1 ? InfectedKind.Rusher : InfectedKind.Standard;
            if (SpawnInfected(kind, entry, InfectedRules.Health(kind, OutbreakWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave)))
                CalibrationReinforcements--;
        }
    }

    // Host, from InfectedKilled (any elimination in combat, credited or not): device charge nearby and
    // the chance of a corrupted core
    private void QuestInfectedKilled(InfectedKind kind, Vector3 position)
    {
        if (!HasQuest || !HasStateAuthority) return;
        if (ActiveCalibration == 1 && kind != InfectedKind.EnergyNode && TryCalibrationPosition(out Vector3 sample) && NearObjective(position, sample, QuestRules.CalibrationRadius))
            CalibrationProgress = Mathf.Min(QuestRules.LabCalibrationKills, CalibrationProgress + 1);
        if (QuestRules.CanCharge(QuestCalibrated, QuestCharge) && kind != InfectedKind.EnergyNode
            && NearObjective(position, questPoints[questDevicePoint].position, QuestRules.ChargeRadius))
        {
            int before = QuestCharge;
            QuestCharge = QuestRules.AddCharge(QuestCharge, kind);
            if (QuestCharge >= QuestRules.ChargeRequired) RPC_QuestEvent((byte)QuestEvent.Charged, 0, PlayerRef.None);
            else if (QuestCharge / 5 > before / 5) RPC_QuestEvent((byte)QuestEvent.Charge, (byte)QuestCharge, PlayerRef.None);
        }
        if (!PowerRestored || !QuestRules.IsSpecial(kind) || QuestCoreDropped || QuestCores >= QuestRules.CoreCount) return;
        int roll = (int)(unchecked((uint)(Runner.Tick.Raw * 7919 + QuestCores * 104729 + Mathf.RoundToInt(position.x * 13f + position.z * 7f))) % 100u);
        if (!QuestRules.DropsCore(kind, PowerRestored, QuestCores, QuestCoreDropped, roll, QuestCoreMisses))
        {
            QuestCoreMisses++;
            return;
        }
        QuestCoreMisses = 0;
        QuestCorePosition = BotNavigation.Snap(position, 3f, out Vector3 ground) ? ground : position;
        QuestCoreDropped = true;
        QuestCoreTimer = TickTimer.CreateFromSeconds(Runner, QuestRules.CoreLifetime);
        RPC_QuestEvent((byte)QuestEvent.CoreDropped, QuestCores, PlayerRef.None);
    }

    // Host: the quest's Patient Zero is down. The operation is complete and everything left collapses.
    private void QuestBossDefeated()
    {
        QuestComplete = true;
        InfectedToSpawn = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All.ToArray())
        {
            if (enemy != null && !enemy.IsDead) enemy.Collapse();
        }
        RPC_QuestComplete();
    }

    // Host, as the quest boss overloads: its energy nodes round the arena
    internal void SpawnBossNodes(Vector3 bossPosition)
    {
        if (!HasStateAuthority) return;
        Vector3 center = coopArena ?? bossPosition;
        int health = InfectedRules.EnergyNodeHealth(CoopSquadSize, OutbreakDifficulty);
        for (int i = 0; i < InfectedRules.EnergyNodes; i++)
        {
            float angle = (45f + 360f * i / InfectedRules.EnergyNodes) * Mathf.Deg2Rad;
            Vector3 point = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * InfectedRules.EnergyNodeRadius;
            Vector3 position = BotNavigation.Snap(point, 4f, out Vector3 ground) ? ground : point;
            SpawnInfected(InfectedKind.EnergyNode, position + Vector3.up * 0.1f, health);
        }
    }

    // Host: the quest boss calls infected up round itself (while there's room)
    internal void SummonInfected(Vector3 near, int count)
    {
        if (!HasStateAuthority) return;
        for (int i = 0; i < count && SpawnSlots(1) > 0; i++)
        {
            float angle = (Runner.Tick.Raw * 37 + i * 360f / count) * Mathf.Deg2Rad;
            Vector3 point = near + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 3.5f;
            if (!BotNavigation.Snap(point, 3f, out Vector3 ground)) continue;
            InfectedKind kind = i % 2 == 1 && OutbreakWave >= InfectedRules.Definition(InfectedKind.Rusher).UnlockWave
                ? InfectedKind.Rusher : InfectedKind.Standard;
            SpawnInfected(kind, ground + Vector3.up * 0.1f, InfectedRules.Health(kind, OutbreakWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave));
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_QuestInteract(byte index, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CoopPurchasesOpen || (index != EvacuationRequest && index >= questPoints.Count)) return;
        pendingQuestRequests[player] = index;
    }

    private void SaveCoopQuest(MigrationCarry saved)
    {
        saved.questLogs = QuestLogs;
        saved.questCores = QuestCores;
        saved.questCalibrated = QuestCalibrated;
        saved.activeCalibration = ActiveCalibration;
        saved.calibrationProgress = CalibrationProgress; saved.calibrationTime = CalibrationTime;
        saved.calibrationPulseWait = CalibrationPulseWait; saved.calibrationReinforcements = CalibrationReinforcements; saved.calibrationSpawnDelay = CalibrationSpawnDelay;
        saved.questCharge = QuestCharge;
        saved.questDecoded = QuestDecoded;
        saved.questComplete = QuestComplete;
        saved.questWave = CoopQuestWave;
        saved.vaultGatherTicks = VaultGatherTicks;
        saved.questCoreMisses = QuestCoreMisses;
        saved.questCoreDropped = QuestCoreDropped;
        saved.questCorePosition = QuestCorePosition;
        saved.questCoreLeft = SaveEncounterTimer(QuestCoreTimer);
        saved.extractionStarted = ExtractionStarted;
        saved.extractionTicks = ExtractionTicks;
        saved.evacuationTravel = EvacuationTravel;
        saved.evacuationLeft = SaveEncounterTimer(EvacuationDeadline);
    }

    private void RestoreCoopQuest(MigrationCarry saved)
    {
        QuestLogs = saved.questLogs;
        QuestCores = saved.questCores;
        QuestCalibrated = saved.questCalibrated;
        ActiveCalibration = saved.activeCalibration;
        CalibrationProgress = saved.calibrationProgress; CalibrationTime = saved.calibrationTime;
        CalibrationPulseWait = saved.calibrationPulseWait; CalibrationReinforcements = saved.calibrationReinforcements; CalibrationSpawnDelay = saved.calibrationSpawnDelay;
        QuestCharge = saved.questCharge;
        QuestDecoded = saved.questDecoded;
        QuestComplete = saved.questComplete;
        CoopQuestWave = saved.questWave;
        VaultGatherTicks = saved.vaultGatherTicks;
        QuestCoreMisses = saved.questCoreMisses;
        QuestCoreDropped = saved.questCoreDropped;
        QuestCorePosition = saved.questCorePosition;
        QuestCoreTimer = RestoreEncounterTimer(saved.questCoreLeft);
        ExtractionStarted = saved.extractionStarted;
        ExtractionTicks = saved.extractionTicks;
        EvacuationTravel = saved.evacuationTravel;
        EvacuationDeadline = saved.evacuationTravel ? RestoreEncounterTimer(saved.evacuationLeft) : TickTimer.None;
    }

    #endregion

    #region Everyone

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_QuestEvent(byte questEvent, byte value, PlayerRef player)
    {
        string who = player == Runner.LocalPlayer ? "YOU" : Stats.TryGet(player, out PlayerStats stats) ? stats.Username.ToString() : "A SQUADMATE";
        switch ((QuestEvent)questEvent)
        {
            case QuestEvent.Log:
                GameSfx.Play2D(GameSfx.PaChime, 0.5f);
                ShowMessage($"{who} RECOVERED RESEARCH LOG {value + 1}  ·  {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}  ·  +{QuestRules.LogScrap} SCRAP");
                if (value < ResearchLogs.Length) FeedbackUI.AddKillFeedNote($"LOG {value + 1}: {ResearchLogs[value]}");
                break;
            case QuestEvent.CoreDropped:
                FeedbackUI.AddKillFeedNote("A CORRUPTED CORE FELL FROM THE INFECTED  ·  PICK IT UP");
                break;
            case QuestEvent.CoreCollected:
                GameSfx.Play2D(GameSfx.CapCollected, 0.6f);
                ShowMessage($"{who} COLLECTED A CORRUPTED CORE  ·  {value}/{QuestRules.CoreCount}  ·  +{QuestRules.CoreScrap} SCRAP");
                break;
            case QuestEvent.CoreLost:
                FeedbackUI.AddKillFeedNote("THE CORRUPTED CORE DISSOLVED");
                break;
            case QuestEvent.CalibrationStarted:
                ShowMessage(QuestRules.CalibrationName(value) + " / COMPLETE LOCAL OBJECTIVE DURING COMBAT", PopupQueue.Kind.Urgent); break;
            case QuestEvent.CalibrationFailed:
                ShowMessage(QuestRules.CalibrationName(value) + " / TIMED OUT / RETRY AT TERMINAL"); break;
            case QuestEvent.CalibrationPulse:
                GameSfx.Play2D(GameSfx.StationInstall, 0.45f);
                ShowMessage($"PURIFICATION PULSE {value}/{QuestRules.BiodomeCalibrationPulses}"); break;
            case QuestEvent.Calibrated:
                GameSfx.Play2D(GameSfx.StationInstall, 0.6f);
                ShowMessage(value >= QuestRules.CalibrationCount
                    ? "RESEARCH EQUIPMENT CALIBRATED  /  CONTAINMENT DEVICE ONLINE: ELIMINATE INFECTED NEAR IT IN THE LABS"
                    : $"{who} CALIBRATED A RESEARCH TERMINAL  ·  {value}/{QuestRules.CalibrationCount}  ·  +{QuestRules.CalibrationScrap} SCRAP");
                break;
            case QuestEvent.Charge:
                FeedbackUI.AddKillFeedNote($"CONTAINMENT DEVICE {value * 100 / QuestRules.ChargeRequired}%");
                break;
            case QuestEvent.Charged:
                GameSfx.Play2D(GameSfx.PowerRestored, 0.5f, 1.3f);
                ShowMessage("CONTAINMENT DEVICE CHARGED  /  THE OBSERVATORY IS RECEIVING A TRANSMISSION", PopupQueue.Kind.Urgent);
                break;
            case QuestEvent.Decoded:
                GameSfx.Play2D(GameSfx.PaChime, 0.7f, 0.8f);
                ShowMessage($"TRANSMISSION DECODED  /  PATIENT ZERO IS IN THE CONTAINMENT VAULT  /  +{QuestRules.DecodeScrap} SCRAP", PopupQueue.Kind.Urgent);
                ShowMessage("THE VAULT DOOR IS UNSEALED  /  ENTER TOGETHER DURING A PREPARATION");
                break;
            case QuestEvent.EncounterStarting:
                GameSfx.Play2D(GameSfx.Alert, 0.7f);
                ShowMessage("THE SQUAD IS IN THE VAULT  /  PATIENT ZERO AWAKENS", PopupQueue.Kind.Urgent);
                break;
            case QuestEvent.EvacuationCalled:
                // The encounter card handles the transition cue; retain the explicit travel instruction.
                ShowFacilityPa("EMERGENCY EVACUATION / RETURN TO THE LANDING BAY WITHIN 90 SECONDS");
                break;
            case QuestEvent.EvacuationExpired:
                ShowFacilityPa("EVACUATION WINDOW MISSED / SURVIVE AND CALL EXTRACTION AT THE LANDING BAY");
                break;
            case QuestEvent.EvacuationArrived:
                ShowFacilityPa("SQUAD AT LANDING BAY / SECURE THE SHUTTLE FOR DEPARTURE");
                break;
            case QuestEvent.ExtractionCalled:
                GameSfx.Play2D(GameSfx.Alert, 0.6f);
                ShowMessage($"{who} CALLED EXTRACTION  /  DEFEND THE SHUTTLE AND REGROUP", PopupQueue.Kind.Urgent);
                break;
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_QuestComplete()
    {
        ShowMessage("OPERATION: PATIENT ZERO COMPLETE  /  CONTAINMENT RESTORED", PopupQueue.Kind.Urgent);
        ShowMessage("EXTRACT AT THE LANDING BAY SHUTTLE, OR KEEP SURVIVING WITH NO FINAL WAVE");
        // Persistent operation rewards reconcile from QuestComplete, not this transient cue.
    }

    // Local, every frame in Outbreak (from UpdateCoopMap): markers and the tracker follow quest state;
    // returns the prompt for the nearest quest location (or the text it was given)
    private string UpdateCoopQuest(Player me, bool able, string text)
    {
        promptQuest = -1;
        if (!HasQuest) return text;
        UpdateQuestMarkers();
        UpdateQuestTracker();
        if (text != null || !able) return text;
        Vector3 position = me.transform.position;
        int nearest = -1;
        float best = float.MaxValue;
        for (int i = 0; i < questPoints.Count; i++)
        {
            CoopQuestPoint point = questPoints[i];
            if (point.kind == QuestPointKind.Extraction && !QuestComplete) continue;
            if (point.kind == QuestPointKind.Log && (QuestLogs & (1 << questLogPoints.IndexOf(i))) != 0) continue;
            float reach = point.kind == QuestPointKind.Device ? QuestRules.ChargeRadius * 0.5f : QuestRules.InteractReach;
            if (!NearObjective(position, point.position, reach)) continue;
            float distance = (position - point.position).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = i;
        }
        if (nearest >= 0) return QuestPrompt(nearest);
        if (QuestComplete && !ExtractionStarted && QuestRules.InVault(position, coopArena.Value))
        {
            promptQuest = EvacuationRequest;
            return $"{InteractKey()}  REQUEST EMERGENCY EVACUATION  ·  90s TO LANDING BAY";
        }
        if (OutbreakPhase == CoopPhase.Preparing && QuestDecoded && !QuestComplete && VaultOpen && QuestRules.InVault(position, coopArena.Value))
        {
            int inside = SquadCount(p => QuestRules.InVault(p, coopArena.Value), out int alive);
            return CoopQuestWave ? "THE VAULT IS SEALING  ·  PATIENT ZERO AWAKENS"
                : $"PATIENT ZERO WAKES WHEN THE WHOLE SQUAD IS IN THE VAULT  ·  {inside}/{alive}" + (VaultGatherTicks > 0 ? "  ·  WAITING FOR THE REST" : "");
        }
        return null;
    }

    private string QuestPrompt(int index)
    {
        CoopQuestPoint point = questPoints[index];
        switch (point.kind)
        {
            case QuestPointKind.Log:
                promptQuest = index;
                return $"{InteractKey()}  RECOVER RESEARCH LOG";
            case QuestPointKind.Calibration:
                if ((QuestCalibrated & (1 << questCalibrationPoints.IndexOf(index))) != 0) return "RESEARCH TERMINAL  ·  CALIBRATED";
                if (!PowerRestored) return "RESEARCH TERMINAL  ·  NO POWER";
                if (!QuestRules.CanCalibrate(true, QuestLogs, QuestCores))
                    return $"RESEARCH TERMINAL  ·  AWAITING DATA  ·  LOGS {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}  ·  CORES {QuestCores}/{QuestRules.CoreCount}";
                int task = questCalibrationPoints.IndexOf(index);
                if (ActiveCalibration != 0)
                {
                    if (ActiveCalibration != task + 1) return "ANOTHER CALIBRATION ACTIVE";
                    if (task == 2 && CoopCombatActive && CalibrationPulseWait == 0)
                    {
                        if (CalibrationContested(point.position)) return "PURIFICATION CONTESTED  ·  CLEAR THE TERMINAL";
                        promptQuest = index;
                        return InteractKey() + "  RELEASE PURIFICATION PULSE";
                    }
                    return CalibrationStatus();
                }
                promptQuest = index;
                return InteractKey() + "  START " + QuestRules.CalibrationName(task);
            case QuestPointKind.Device:
                return QuestRules.AllCalibrated(QuestCalibrated)
                    ? QuestCharge >= QuestRules.ChargeRequired ? "CONTAINMENT DEVICE  ·  CHARGED"
                    : $"CONTAINMENT DEVICE  ·  {QuestCharge}/{QuestRules.ChargeRequired}  ·  ELIMINATE INFECTED NEARBY / SPECIALS CHARGE FASTER"
                    : "CONTAINMENT DEVICE  ·  OFFLINE";
            case QuestPointKind.Decoder:
                if (QuestDecoded) return "OBSERVATORY RECEIVER  ·  PATIENT ZERO: CONTAINMENT VAULT";
                if (!QuestRules.CanDecode(QuestCharge, QuestDecoded)) return "OBSERVATORY RECEIVER  ·  NO SIGNAL";
                promptQuest = index;
                return $"{InteractKey()}  DECODE THE TRANSMISSION";
            case QuestPointKind.Extraction:
                if (!ExtractionStarted)
                {
                    promptQuest = index;
                    return $"{InteractKey()}  CALL EXTRACTION";
                }
                return ExtractionStatus();
        }
        return null;
    }

    private string VaultGatherStatus()
    {
        const string idle = "Enter the Vault together during preparation.";
        if (OutbreakPhase != CoopPhase.Preparing || !VaultOpen || !coopArena.HasValue) return idle;
        int inside = SquadCount(p => QuestRules.InVault(p, coopArena.Value), out int alive);
        if (inside == 0) return idle;
        return $"Squad in the Vault · {inside}/{alive}" + (VaultGatherTicks > 0 ? " · waiting for the rest" : "");
    }

    private string ExtractionStatus()
    {
        Vector3 shuttle = questPoints[questExtractionPoint].position;
        int gathered = SquadCount(p => QuestRules.AtExtraction(p, shuttle), out int alive);
        if (EvacuationTravel) return $"EVACUATE TO LANDING BAY  ·  {Mathf.CeilToInt(EvacuationDeadline.RemainingTime(Runner) ?? 0f)}s  ·  {gathered}/{alive}";
        int seconds = Mathf.CeilToInt(Mathf.Max(0, TicksFor(QuestRules.ExtractionSeconds) - ExtractionTicks) * Runner.DeltaTime);
        if (OutbreakPhase == CoopPhase.Preparing) return "EXTRACTION  ·  INCOMING BREACH";
        if (gathered != alive || alive == 0) return $"EXTRACTION  ·  SQUAD AT THE SHUTTLE {gathered}/{alive}";
        return ExtractionContested(shuttle) ? $"EXTRACTION CONTESTED  ·  HALF SPEED  ·  {seconds}s" : $"DEFEND SHUTTLE  ·  {seconds}s CLEAR";
    }

    private string LocalQuestActionLabel
    {
        get
        {
            if (promptQuest == EvacuationRequest) return "REQUEST EMERGENCY EVACUATION";
            if (promptQuest < 0 || promptQuest >= questPoints.Count) return null;
            switch (questPoints[promptQuest].kind)
            {
                case QuestPointKind.Log: return "RECOVER RESEARCH LOG";
                case QuestPointKind.Calibration: return ActiveCalibration == 3 ? "RELEASE PURIFICATION PULSE" : "START CALIBRATION";
                case QuestPointKind.Decoder: return "DECODE THE TRANSMISSION";
                case QuestPointKind.Extraction: return "CALL EXTRACTION";
            }
            return null;
        }
    }

    // The markers: logs until recovered, terminals red, amber when they can be used and green once
    // used, the device brightening as it charges, the extraction beacon once the operation is complete;
    // and the dropped core
    private void UpdateQuestMarkers()
    {
        if (questBlock == null) questBlock = new MaterialPropertyBlock();
        float time = Time.time;
        bool canCalibrate = QuestRules.CanCalibrate(PowerRestored, QuestLogs, QuestCores);
        for (int i = 0; i < questPoints.Count; i++)
        {
            CoopQuestPoint point = questPoints[i];
            if (point.marker == null) continue;
            bool show = true;
            Color color = QuestColor;
            float glow = 2.5f;
            switch (point.kind)
            {
                case QuestPointKind.Log:
                    show = (QuestLogs & (1 << questLogPoints.IndexOf(i))) == 0;
                    glow = 1.5f + Mathf.Sin(time * 3f) * 0.6f;
                    break;
                case QuestPointKind.Calibration:
                    bool calibrated = (QuestCalibrated & (1 << questCalibrationPoints.IndexOf(i))) != 0;
                    color = calibrated ? QuestDoneColor : ActiveCalibration == questCalibrationPoints.IndexOf(i) + 1 ? QuestColor : canCalibrate ? QuestReadyColor : QuestIdleColor;
                    if (!calibrated && ActiveCalibration == questCalibrationPoints.IndexOf(i) + 1) glow = 2.8f + Mathf.Sin(time * 2f) * 0.45f;
                    break;
                case QuestPointKind.Device:
                    float charge = (float)QuestCharge / QuestRules.ChargeRequired;
                    color = QuestRules.AllCalibrated(QuestCalibrated) ? Color.Lerp(QuestReadyColor, QuestDoneColor, charge) : QuestIdleColor;
                    glow = 1f + 4f * charge;
                    break;
                case QuestPointKind.Decoder:
                    color = QuestDecoded ? QuestDoneColor : QuestCharge >= QuestRules.ChargeRequired ? QuestReadyColor : QuestIdleColor;
                    break;
                case QuestPointKind.Extraction:
                    show = QuestComplete;
                    color = QuestDoneColor;
                    glow = ExtractionStarted ? 2.5f + Mathf.Sin(time * 2f) * 0.45f : 1.5f;
                    break;
            }
            if (point.marker.gameObject.activeSelf != show) point.marker.gameObject.SetActive(show);
            if (!show) continue;
            if (point.kind != QuestPointKind.Extraction)
            {
                point.marker.rotation = Quaternion.Euler(45f, HudFeedback.DecorativeMotion ? time * 45f + i * 40f : 0f, 45f);
                point.marker.position = point.markerRest + Vector3.up * (HudFeedback.DecorativeMotion ? Mathf.Sin(time * 1.6f + i) * 0.07f : 0f);
            }
            if (point.glow == null) continue;
            questBlock.SetColor("_BaseColor", color);
            questBlock.SetColor("_Color", color);
            questBlock.SetColor("_EmissionColor", color * glow);
            point.glow.SetPropertyBlock(questBlock);
        }

        bool core = QuestCoreDropped && State == GameState.Playing;
        if (core && questCoreVisual == null)
        {
            GameObject made = GameObject.CreatePrimitive(PrimitiveType.Cube);
            made.name = "Corrupted Core";
            Destroy(made.GetComponent<Collider>());
            Renderer renderer = made.GetComponent<Renderer>();
            renderer.sharedMaterial = DroneBody.GlowMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Color corruption = InfectedDrone.CorruptionColor;
            questBlock.SetColor("_BaseColor", corruption);
            questBlock.SetColor("_Color", corruption);
            questBlock.SetColor("_EmissionColor", corruption * 4f);
            renderer.SetPropertyBlock(questBlock);
            made.transform.localScale = Vector3.one * 0.35f;
            questCoreVisual = made.transform;
        }
        if (questCoreVisual == null) return;
        if (questCoreVisual.gameObject.activeSelf != core) questCoreVisual.gameObject.SetActive(core);
        if (!core) return;
        questCoreVisual.SetPositionAndRotation(QuestCorePosition + Vector3.up * (0.8f + Mathf.Sin(time * 3f) * 0.12f),
            Quaternion.Euler(45f, time * 120f, 45f));
    }

    // Persistent mission card: distinguish the overall operation, current task and actionable detail.
    private void UpdateQuestTracker()
    {
        bool show = HasQuest && coopHudLayer != null && coopHudLayer.gameObject.activeInHierarchy;
        if (questTracker == null)
        {
            if (!show) return;
            const float width = UITheme.HudClusterWidth, height = 146f;
            Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Quest Tracker", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
            UITheme.Place(panel.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(UITheme.HudMargin, 120f + TeammateRowHeight / 2f + UITheme.HudGap + height / 2f), new Vector2(width, height));
            Image rail = UITheme.NewImage("Mission accent", panel.transform, UITheme.Warning, 2f);
            UITheme.Place(rail.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -10f), new Vector2(4f, height - 20f));
            Text kicker = UITheme.CreateHudLabel(panel.transform, "Operation", "OPERATION: PATIENT ZERO", UITheme.HudCaptionSize, UITheme.Warning, TextAnchor.MiddleLeft);
            UITheme.SetFont(kicker, UITheme.FontRole.Data);
            UITheme.Place(kicker.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -9f), new Vector2(width - 98f, 18f));
            FitHudText(kicker, 10);
            questStage = UITheme.CreateHudLabel(panel.transform, "Stage", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleRight);
            UITheme.SetFont(questStage, UITheme.FontRole.Data);
            UITheme.Place(questStage.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -9f), new Vector2(72f, 18f));
            FitHudText(questStage, 10);
            questHeading = UITheme.CreateHudLabel(panel.transform, "Task", "", UITheme.HudLabelSize + 3, UITheme.HudText, TextAnchor.MiddleLeft);
            UITheme.SetFont(questHeading, UITheme.FontRole.Display);
            UITheme.Place(questHeading.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -29f), new Vector2(width - 28f, 29f));
            FitHudText(questHeading, 15);
            questTracker = UITheme.CreateHudLabel(panel.transform, "Instruction", "", UITheme.HudLabelSize - 2, UITheme.HudText, TextAnchor.UpperLeft);
            UITheme.SetFont(questTracker, UITheme.FontRole.Body);
            FitHudText(questTracker, 12);
            UITheme.Place(questTracker.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -62f), new Vector2(width - 28f, 44f));
            questStageSegments = new Image[QuestStageCount];
            float segmentWidth = (width - 28f - (QuestStageCount - 1) * 4f) / QuestStageCount;
            for (int n = 0; n < QuestStageCount; n++)
            {
                Image segment = UITheme.NewImage("Mission step " + (n + 1), panel.transform, UITheme.HudTrack, 2f);
                UITheme.Place(segment.rectTransform, new Vector2(0f, 1f),
                    new Vector2(14f + n * (segmentWidth + 4f), -110f), new Vector2(segmentWidth, 5f));
                questStageSegments[n] = segment;
            }
            questLoadout = UITheme.CreateHudLabel(panel.transform, "Loadout", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
            UITheme.SetFont(questLoadout, UITheme.FontRole.Data);
            FitHudText(questLoadout, 10);
            UITheme.Place(questLoadout.rectTransform, new Vector2(0f, 0f), new Vector2(14f, 7f), new Vector2(width - 28f, 19f));
        }
        GameObject trackerPanel = questTracker.transform.parent.gameObject;
        if (trackerPanel.activeSelf != show) trackerPanel.SetActive(show);
        if (!show) return;
        // Text only needs a few refreshes a second; formatting it every frame churns garbage on WebGL
        if (Time.unscaledTime < nextQuestTrackerRefresh) return;
        nextQuestTrackerRefresh = Time.unscaledTime + 0.1f;
        QuestStep step = CurrentQuestStep;
        int completed = Mathf.Clamp((int)step, 0, QuestStageCount);
        string stage = step == QuestStep.Complete ? "COMPLETE" : $"{completed + 1:00}/{QuestStageCount:00}";
        string heading, objective;
        switch (step)
        {
            case QuestStep.RestorePower:
                heading = "RESTORE POWER";
                objective = ReactorFault != 0 ? $"Restart coolant terminal {ReactorFault}."
                    : ReactorAssaultActive ? $"Defend reactor console · {ReactorDefenseSecondsRemaining}s"
                    : CoolingTerminalsActivated != RequiredCoolingMask
                        ? $"Activate coolant terminals · {QuestRules.Count(CoolingTerminalsActivated)}/{RequiredCoolingTerminals}"
                        : "Start reactor defense during preparation.";
                break;
            case QuestStep.RecoverLogs:
                heading = "RECOVER RESEARCH";
                objective = $"Research logs · {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}"; break;
            case QuestStep.CollectCores:
                heading = "COLLECT CORES";
                objective = (QuestCoreDropped ? "Collect the dropped core" : "Eliminate special infected") + $" · {QuestCores}/{QuestRules.CoreCount}"; break;
            case QuestStep.Calibrate:
                heading = "CALIBRATE TERMINALS";
                objective = ActiveCalibration != 0 ? CalibrationStatus() : $"Research terminals · {QuestRules.Count(QuestCalibrated)}/{QuestRules.CalibrationCount}"; break;
            case QuestStep.ChargeDevice:
                heading = "CHARGE THE DEVICE";
                objective = $"Eliminate infected near the Labs device · {QuestCharge}/{QuestRules.ChargeRequired}"; break;
            case QuestStep.DecodeTransmission:
                heading = "DECODE TRANSMISSION";
                objective = "Use the Observatory receiver."; break;
            case QuestStep.OpenVault:
                heading = "UNLOCK THE VAULT";
                objective = "Open the containment gate."; break;
            case QuestStep.DefeatPatientZero:
                heading = "DEFEAT PATIENT ZERO";
                objective = CoopQuestWave && OutbreakPhase == CoopPhase.WaveActive ? "Follow boss phase instructions." : VaultGatherStatus(); break;
            default:
                heading = ExtractionStarted ? "EXTRACTION" : "CONTAINMENT RESTORED";
                objective = ExtractionStarted ? ExtractionStatus() : "Request evacuation or continue surviving."; break;
        }
        if (questStage.text != stage) questStage.text = stage;
        if (questHeading.text != heading) questHeading.text = heading;
        if (questTracker.text != objective) questTracker.text = objective;
        for (int n = 0; n < questStageSegments.Length; n++)
        {
            Color color = n < completed ? UITheme.HudAccent : n == completed ? UITheme.Warning : UITheme.HudTrack;
            if (questStageSegments[n].color != color) questStageSegments[n].color = color;
        }
        int mods = 0, tiers = 0;
        if (Stats.TryGet(Runner.LocalPlayer, out PlayerStats localStats))
        {
            for (int i = 0; i < StationRules.ModCount; i++)
            {
                int level = StationRules.Level(localStats.Mods, (CoopMod)i);
                if (level > 0) { mods++; tiers += level; }
            }
        }
        string loadout = $"MODS {mods}/{StationRules.ModCount}  ·  TIERS {tiers}  ·  {LocalScrap} SCRAP";
        if (questLoadout.text != loadout) questLoadout.text = loadout;
    }

    #endregion
}
