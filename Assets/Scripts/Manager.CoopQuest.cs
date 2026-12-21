// Containment 09's operation, Operation: Patient Zero: its locations and the squad's interactions with
// them (the encounter chain itself is Manager.CoopOperation.cs, Core/OperationRules). During a
// preparation a survivor starts an objective at its location: a research log terminal (a download
// hold), the Labs' containment device (one of its three stages), the Observatory receiver (the decode
// hold, once the Overseer's cipher is in), the Vault (when every living survivor is inside it: the
// quest's four-phase Patient Zero, InfectedDrone) or the Landing Bay shuttle (extraction, once Patient
// Zero is down: charge a relay and return together). During a device stage a survivor restarts a
// tripped conduit. Destroying Patient Zero completes the operation: the other infected collapse and
// everyone in the run unlocks the Patient Zero Crown.
// Host: validates interactions (queued from RPCs and handled in TickCoopPower, like doors), holds
// preparation while part of the squad waits in the Vault and owns the extraction; quest progress, the
// encounter flag, the Vault gather budget and a running extraction are carried through host migration.
// Everyone: markers, prompts, the mission card and messages follow networked state and RPCs (cosmetic).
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
        EncounterStarting,
        ExtractionCalled,
    }

    // Recovered research logs: bit n for the n-th log on the map
    [Networked] private byte QuestLogs { get; set; }
    [Networked] private NetworkBool QuestDecoded { get; set; }
    [Networked] private NetworkBool QuestComplete { get; set; }
    // The wave being prepared or fought is the Vault encounter (opened by the quest's Patient Zero)
    [Networked] private NetworkBool CoopQuestWave { get; set; }
    // Ticks this preparation may still be held while part of the squad waits in the Vault
    [Networked] private int VaultGatherTicks { get; set; }
    // Both finales share a relay and boarding zone chosen once on the host.
    [Networked] private Vector3 ExtractionRelay { get; set; }
    [Networked] private Vector3 ExtractionExit { get; set; }
    [Networked] private NetworkBool ExtractionBoarding { get; set; }
    [Networked] private NetworkBool ExtractionStarted { get; set; }
    [Networked] private int ExtractionTicks { get; set; }
    [Networked] private NetworkBool CoopExtracted { get; set; }

    private static readonly Color QuestColor = new Color(0.45f, 0.92f, 1f);
    private static readonly Color QuestDoneColor = new Color(0.43f, 0.94f, 0.56f);
    private static readonly Color QuestIdleColor = new Color(0.95f, 0.22f, 0.35f);
    private static readonly Color QuestReadyColor = new Color(1f, 0.76f, 0.3f);
    // One per log, in order: the two terminals, then the Warden's data core
    private static readonly string[] ResearchLogs =
    {
        "\"SUBJECT ZERO ANSWERED THE CAP SIGNAL AND INFECTED EVERY DRONE IT TOUCHED. WE SEALED IT IN THE VAULT UNDER THE OBSERVATORY.\"",
        "\"THE LABS' CONTAINMENT DEVICE CAN HOLD IT, ONCE STABILIZED. THE WARDEN TOOK OUR LAST NOTES INTO ITS CORE.\"",
        "\"A STABLE DEVICE SENDS THE VAULT'S RELEASE CODE TO THE OBSERVATORY. THE OVERSEER HOLDS THE CIPHER. GO IN TOGETHER, AND END IT.\"",
    };

    private readonly List<CoopQuestPoint> questPoints = new List<CoopQuestPoint>();
    private readonly List<int> questLogPoints = new List<int>();
    private int questDevicePoint = -1, questDecoderPoint = -1, questExtractionPoint = -1;
    private readonly Dictionary<PlayerRef, byte> pendingQuestRequests = new Dictionary<PlayerRef, byte>();
    private int promptQuest = -1;
    private Text questTracker, questHeading, questStage, questKicker;
    private RectTransform questRail;
    private bool compactQuest;
    // The mission card: no scrap or mods line (the score strip has scrap, the Workshop the mods)
    private const float QuestTrackerHeight = 122f;
    private Image[] questStageSegments;
    private float nextQuestTrackerRefresh;
    private const int QuestStageCount = OperationRules.ObjectiveCount;
    private MaterialPropertyBlock questBlock;

    // The map has every quest location, the Reactor objective and the Vault
    private bool HasQuest => questLogPoints.Count >= QuestRules.MapLogPoints && questDevicePoint >= 0 && questDecoderPoint >= 0 && questExtractionPoint >= 0 && coopArena.HasValue && HasReactorPowerSystem;

    // Decoding the transmission opens the Vault's door (on a map without the quest it is bought like any other)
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

    // Whether the run ends at OutbreakFinalWave: not in Endless, nor on Containment's operation (it ends by extraction)
    public bool OutbreakHasFinalWave => !OutbreakEndless && !IsOperation;

    internal void SetCoopQuest(List<CoopQuestPoint> points)
    {
        questPoints.Clear();
        questLogPoints.Clear();
        questConduitPoints.Clear();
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
                    case QuestPointKind.Device: questDevicePoint = index; break;
                    case QuestPointKind.Decoder: questDecoderPoint = index; break;
                    case QuestPointKind.Extraction: questExtractionPoint = index; break;
                    case QuestPointKind.Conduit: questConduitPoints.Add(index); break;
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
        if (index >= questPoints.Count) return;
        CoopQuestPoint point = questPoints[index];
        float reach = point.kind == QuestPointKind.Device ? QuestRules.ChargeRadius * 0.5f : QuestRules.InteractReach;
        if (!PlayerNearObjective(player, point.position, reach + CoopRules.ReachSlack)) return;
        switch (point.kind)
        {
            case QuestPointKind.Log:
            {
                int log = questLogPoints.IndexOf(index);
                if (log < QuestRules.MapLogPoints) RequestOperationEncounter((OperationEncounter)((int)OperationEncounter.CrewLog + log));
                break;
            }
            case QuestPointKind.Device:
                RequestOperationEncounter(NextDeviceStage);
                break;
            case QuestPointKind.Decoder:
                RequestOperationEncounter(OperationEncounter.Decode);
                break;
            case QuestPointKind.Conduit:
                if (CoopCombatActive && ConduitTripped == questConduitPoints.IndexOf(index) + 1) RestoreConduit(player);
                break;
            case QuestPointKind.Extraction:
                if (!QuestComplete || ExtractionStarted || !RequestOperationEncounter(OperationEncounter.Extraction)) return;
                ExtractionStarted = true;
                ExtractionTicks = 0;
                RPC_QuestEvent((byte)QuestEvent.ExtractionCalled, 0, player);
                break;
        }
    }

    private OperationEncounter NextDeviceStage =>
        !OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage1) ? OperationEncounter.DeviceStage1
        : !OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage2) ? OperationEncounter.DeviceStage2 : OperationEncounter.DeviceStage3;

    // Host, as the transmission is decoded: the Vault's door opens, no Scrap needed
    private void OpenVaultDoors()
    {
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.effect != CoopMapDoor.VaultEffect || CoopRules.IsDoorOpen(OpenDoors, door.id)) continue;
            OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
            RPC_DoorOpened((byte)door.id, PlayerRef.None);
        }
        ApplyCoopDoors();
    }

    // Host tick: the Vault encounter starts once the squad is inside it during a preparation.
    private void TickCoopQuest()
    {
        if (!HasStateAuthority || !Runner.IsForward || !HasQuest || State != GameState.Playing || CoopMigrationPaused) return;
        if (OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;

        if (OutbreakPhase == CoopPhase.Preparing && QuestDecoded && !QuestComplete && !CoopQuestWave && VaultOpen
            && PendingEncounter == OperationEncounter.None)
        {
            int inside = SquadCount(position => QuestRules.InVault(position, coopArena.Value), out int alive);
            if (inside == alive && alive > 0 && RequestOperationEncounter(OperationEncounter.PatientZero))
            {
                CoopQuestWave = true;
                RPC_QuestEvent((byte)QuestEvent.EncounterStarting, 0, PlayerRef.None);
            }
            else if (QuestRules.HoldsPreparation(inside, alive, CoopDeadline.RemainingTime(Runner) ?? 0f, VaultGatherTicks))
            {
                VaultGatherTicks--;
                CoopDeadline = TickTimer.CreateFromSeconds(Runner, QuestRules.VaultGatherHoldSeconds);
            }
        }
    }

    // Finite survival starts the hold beside a survivor. The operation keeps its authored shuttle.
    private Vector3 SurvivalRelay()
    {
        Vector3 anchor = default;
        foreach (Player body in Player.All)
        {
            if (body == null || body.Object == null || !body.Object.IsValid || body.IsDead) continue;
            anchor = body.transform.position;
            if (!body.IsBot && !body.IsDowned) break;
        }
        return BotNavigation.SnapOnDeck(anchor, 3f, 2f, out Vector3 floor) ? floor : anchor;
    }

    // One bounded search at the transition. Check both travel directions and keep a local
    // hold on tiny or disconnected maps rather than pointing the squad at an unreachable exit.
    private void StartExtractionRoute(Vector3 anchor)
    {
        Vector3 remote = anchor;
        var path = coopSpawnPath ??= new UnityEngine.AI.NavMeshPath();
        for (int i = 0; i < 24; i++)
        {
            float angle = (OutbreakRunSeed % 360 + 30 * (i % 12)) * Mathf.Deg2Rad;
            float distance = i < 12 ? QuestRules.RelayDistance : 17f;
            Vector3 probe = anchor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
            if (!BotNavigation.SnapOnDeck(probe, 4f, 2f, out Vector3 point)
                || Vector3.Distance(anchor, point) < QuestRules.ExtractionRadius * 2f + 1f
                || !BotNavigation.PathDistance(anchor, point, path, out float outward) || outward > QuestRules.MaxRelayPath
                || !BotNavigation.PathDistance(point, anchor, path, out float back) || back > QuestRules.MaxRelayPath) continue;
            remote = point;
            break;
        }
        ExtractionStarted = true;
        ExtractionRelay = IsOperation ? remote : anchor;
        ExtractionExit = IsOperation ? anchor : remote;
        ExtractionBoarding = false;
        ExtractionTicks = 0;
        extractionSpawnTimer = TickTimer.None;
    }

    private Vector3 ExtractionTarget => ExtractionBoarding ? ExtractionExit : ExtractionRelay;
    private string ExtractionLabel => !ExtractionBoarding ? "CHARGE RELAY" : IsOperation ? "BOARD SHUTTLE" : "REACH EVAC";
    private int ExtractionGoal => TicksFor(IsOperation
        ? ExtractionBoarding ? QuestRules.OperationBoardSeconds : QuestRules.ExtractionSeconds - QuestRules.OperationBoardSeconds
        : ExtractionBoarding ? QuestRules.SurvivalBoardSeconds : QuestRules.SurvivalRelaySeconds);
    private float ExtractionFraction => Mathf.Clamp01((float)ExtractionTicks / Mathf.Max(1, ExtractionGoal));

    // Bots cover the objective without blocking human boarding. In survival a remaining
    // bot can finish a run, just as it could clear the last wave before the finale.
    private int ExtractionSquad(out int squad, out bool standingInside)
    {
        squad = 0;
        standingInside = false;
        int gathered = 0;
        bool botInside = false;
        Vector3 target = ExtractionTarget;
        foreach (Player body in Player.All)
        {
            if (body == null || body.Object == null || !body.Object.IsValid || body.IsDead) continue;
            if (body.IsBot && IsOperation) continue;
            Vector3 position = body.transform.position;
            bool inside = QuestRules.AtExtraction(position, target) && ClearExtractionPath(position, target);
            if (body.IsBot)
            {
                if (inside && !body.IsDowned) botInside = true;
                continue;
            }
            squad++;
            if (!inside) continue;
            gathered++;
            if (!body.IsDowned) standingInside = true;
        }
        if (squad == 0 && !IsOperation && botInside)
        {
            standingInside = true;
            squad = gathered = 1;
        }
        return gathered;
    }

    private void TickExtraction()
    {
        int gathered = ExtractionSquad(out int squad, out bool standingInside);
        // Downed humans still count in squad. TickCoop already holds during migration and
        // handles an empty field with the normal last stand. Bots alone cannot win the operation.
        if (IsOperation && squad == 0 && LivingSurvivors() > 0)
        {
            foreach (PlayerRef pending in pendingSpawns.Keys)
                if (!IsBot(pending)) return;
            OutbreakPhase = CoopPhase.Defeat;
            return;
        }
        bool contested = ExtractionContested(ExtractionTarget);
        ExtractionTicks = ExtractionBoarding
            ? QuestRules.NextExtractionTicks(ExtractionTicks, gathered, squad, contested, standingInside, Runner.Tick.Raw)
            : QuestRules.NextRelayTicks(ExtractionTicks, standingInside, contested, Runner.Tick.Raw);
        if (ExtractionTicks < ExtractionGoal) return;
        if (!ExtractionBoarding)
        {
            ExtractionBoarding = true;
            ExtractionTicks = 0;
            extractionSpawnTimer = TickTimer.None;
            return;
        }
        if (IsOperation)
        {
            OperationProgress = OperationRules.Complete(OperationProgress, OperationEncounter.Extraction);
            OutbreakWave = OperationRules.ObjectivesDone(OperationProgress);
            ContainmentClearedWave = Mathf.Max(ContainmentClearedWave, OutbreakWave);
        }
        CoopExtracted = true;
        OutbreakPhase = CoopPhase.Victory;
    }

    // Check above floor clutter, using the same world geometry for progress, contest and HUD.
    private static bool ClearExtractionPath(Vector3 position, Vector3 zone)
    {
        Vector3 height = Vector3.up * 1.2f;
        return !Physics.Linecast(position + height, zone + height, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private static bool ExtractionContested(Vector3 zone)
    {
        foreach (InfectedDrone enemy in InfectedDrone.All)
            if (enemy != null && !enemy.IsDead && NearObjective(enemy.transform.position, zone, QuestRules.ExtractionContestRadius)
                && ClearExtractionPath(enemy.transform.position, zone)) return true;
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

    // Host: the quest's Patient Zero is down. The operation is complete and everything left collapses.
    private void QuestBossDefeated()
    {
        QuestComplete = true;
        PacingMark("Patient Zero defeated");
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

    // Host: a boss calls infected up round itself (while there's room). They pay no Scrap, so a boss
    // fight can't be drawn out to earn from them.
    internal void SummonInfected(Vector3 near, int count)
    {
        if (!HasStateAuthority) return;
        for (int i = 0; i < count && SpawnSlots(1) > 0; i++)
        {
            float angle = (Runner.Tick.Raw * 37 + i * 360f / count) * Mathf.Deg2Rad;
            Vector3 point = near + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 3.5f;
            if (!BotNavigation.Snap(point, 3f, out Vector3 ground)) continue;
            InfectedKind kind = i % 2 == 1 && ScalingWave >= InfectedRules.Definition(InfectedKind.Rusher).UnlockWave
                ? InfectedKind.Rusher : InfectedKind.Standard;
            SpawnInfected(kind, ground + Vector3.up * 0.1f, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave),
                noScrap: true);
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_QuestInteract(byte index, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CoopPurchasesOpen || index >= questPoints.Count) return;
        pendingQuestRequests[player] = index;
    }

    private void SaveCoopQuest(MigrationCarry saved)
    {
        saved.questLogs = QuestLogs;
        saved.questDecoded = QuestDecoded;
        saved.questComplete = QuestComplete;
        saved.questWave = CoopQuestWave;
        saved.vaultGatherTicks = VaultGatherTicks;
        saved.extractionStarted = ExtractionStarted;
        saved.extractionTicks = ExtractionTicks;
        saved.extractionRelay = ExtractionRelay;
        saved.extractionExit = ExtractionExit;
        saved.extractionBoarding = ExtractionBoarding;
    }

    private void RestoreCoopQuest(MigrationCarry saved)
    {
        QuestLogs = saved.questLogs;
        QuestDecoded = saved.questDecoded;
        QuestComplete = saved.questComplete;
        CoopQuestWave = saved.questWave;
        VaultGatherTicks = saved.vaultGatherTicks;
        ExtractionStarted = saved.extractionStarted;
        ExtractionTicks = saved.extractionTicks;
        ExtractionRelay = saved.extractionRelay;
        ExtractionExit = saved.extractionExit;
        ExtractionBoarding = saved.extractionBoarding;
    }

    #endregion

    #region Everyone

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_QuestEvent(byte questEvent, byte value, PlayerRef player)
    {
        if (HasStateAuthority) PacingQuestEvent((QuestEvent)questEvent);
        string who = player == Runner.LocalPlayer ? "YOU" : Stats.TryGet(player, out PlayerStats stats) ? stats.Username.ToString() : "A SQUADMATE";
        switch ((QuestEvent)questEvent)
        {
            case QuestEvent.EncounterStarting:
                GameSfx.Play2D(GameSfx.Alert, 0.045f);
                ShowMessage("THE SQUAD IS IN THE VAULT  /  PATIENT ZERO AWAKENS", PopupQueue.Kind.Urgent);
                break;
            case QuestEvent.ExtractionCalled:
                GameSfx.Play2D(GameSfx.Alert, 0.045f);
                ShowMessage($"{who} CALLED EXTRACTION  /  CHARGE THE RELAY THEN RETURN", PopupQueue.Kind.Urgent);
                break;
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_QuestComplete()
    {
        ShowMessage("OPERATION: PATIENT ZERO COMPLETE  /  CONTAINMENT RESTORED", PopupQueue.Kind.Urgent);
        ShowMessage("CALL EXTRACTION AT THE LANDING BAY SHUTTLE");
        // Persistent operation rewards reconcile from QuestComplete, not this transient cue.
    }

    // Local, with the interaction prompt (Manager.RefreshCoopPrompt; the markers and the tracker are
    // UpdateCoopMap's): returns the prompt for the nearest quest location (or the text it was given)
    private string UpdateCoopQuest(Player me, bool able, string text)
    {
        promptQuest = -1;
        if (!HasQuest) return text;
        if (text != null || !able) return text;
        Vector3 position = me.transform.position;
        int nearest = -1;
        float best = float.MaxValue;
        for (int i = 0; i < questPoints.Count; i++)
        {
            CoopQuestPoint point = questPoints[i];
            if (point.kind == QuestPointKind.Extraction && !QuestComplete) continue;
            if (point.kind == QuestPointKind.Calibration) continue;
            if (point.kind == QuestPointKind.Log && (QuestLogs & (1 << questLogPoints.IndexOf(i))) != 0) continue;
            float reach = point.kind == QuestPointKind.Device ? QuestRules.ChargeRadius * 0.5f : QuestRules.InteractReach;
            if (!NearObjective(position, point.position, reach)) continue;
            float distance = (position - point.position).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = i;
        }
        if (nearest >= 0) return QuestPrompt(nearest);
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
            {
                int log = questLogPoints.IndexOf(index);
                if (log >= QuestRules.MapLogPoints) return null;
                OperationEncounter encounter = (OperationEncounter)((int)OperationEncounter.CrewLog + log);
                if (OperationRules.Done(OperationProgress, encounter)) return "RESEARCH LOG  ·  DOWNLOADED";
                if (ActiveEncounter == encounter && CoopCombatActive) return $"DOWNLOADING  ·  {HoldSecondsLeft}s  ·  STAY AT THE TERMINAL";
                return OperationStartPrompt(index, encounter, "DOWNLOAD RESEARCH LOG");
            }
            case QuestPointKind.Device:
            {
                if (OperationRules.DeviceDone(OperationProgress)) return "CONTAINMENT DEVICE  ·  STABLE";
                if (OperationRules.IsDeviceStage(ActiveEncounter) && CoopCombatActive)
                    return $"DEVICE STAGE {OperationRules.DeviceStage(ActiveEncounter)}/3  ·  {HoldSecondsLeft}s  ·  INTEGRITY {DeviceIntegrity / 10}%";
                if (!OperationRules.Done(OperationProgress, OperationEncounter.Warden)) return "CONTAINMENT DEVICE  ·  OFFLINE  ·  THE WARDEN HAS ITS LAST LOG";
                OperationEncounter stage = NextDeviceStage;
                return OperationStartPrompt(index, stage, $"START DEVICE STAGE {OperationRules.DeviceStage(stage)}/3");
            }
            case QuestPointKind.Decoder:
                if (QuestDecoded) return "OBSERVATORY RECEIVER  ·  VAULT OPEN";
                if (ActiveEncounter == OperationEncounter.Decode && CoopCombatActive) return $"DECODING  ·  {HoldSecondsLeft}s  ·  HOLD THE RECEIVER";
                if (!OperationRules.Done(OperationProgress, OperationEncounter.Overseer)) return "OBSERVATORY RECEIVER  ·  NEEDS THE OVERSEER'S CIPHER";
                return OperationStartPrompt(index, OperationEncounter.Decode, "DECODE THE VAULT'S RELEASE CODE");
            case QuestPointKind.Conduit:
                if (!CoopCombatActive || ConduitTripped != questConduitPoints.IndexOf(index) + 1) return null;
                promptQuest = index;
                return $"{InteractKey()}  RESTART CONDUIT {(char)('A' + ConduitTripped - 1)}";
            case QuestPointKind.Extraction:
                return ExtractionStarted ? ExtractionStatus() : OperationStartPrompt(index, OperationEncounter.Extraction, "CALL EXTRACTION");
        }
        return null;
    }

    // A preparation's prompt to start an objective at this point
    private string OperationStartPrompt(int index, OperationEncounter encounter, string action)
    {
        if (PendingEncounter == encounter) return $"{OperationRules.Name(encounter)}  ·  STARTING";
        if (OutbreakPhase != CoopPhase.Preparing) return $"{OperationRules.Name(encounter)}  ·  START IT DURING PREPARATION";
        if (PendingEncounter != OperationEncounter.None || !OperationRules.Available(OperationProgress, encounter)) return null;
        promptQuest = index;
        return $"{InteractKey()}  {action}";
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
        if (OutbreakPhase == CoopPhase.Preparing) return "RELAY FIRST  /  RETURN TO THE SHUTTLE";
        int gathered = ExtractionSquad(out int alive, out bool standingInside);
        int seconds = Mathf.CeilToInt(Mathf.Max(0, ExtractionGoal - ExtractionTicks) * Runner.DeltaTime);
        if (ExtractionBoarding && gathered != alive) return $"REGROUP  ·  {gathered}/{alive} IN ZONE  ·  {seconds}s";
        if (!standingInside) return ExtractionBoarding ? "WAITING FOR A SURVIVOR" : $"GET TO RELAY  ·  {seconds}s LEFT";
        if (ExtractionContested(ExtractionTarget)) return $"CONTESTED  ·  HALF SPEED  ·  {seconds}s";
        return ExtractionBoarding ? $"STAY TOGETHER  ·  {seconds}s" : $"HOLD RELAY  ·  {seconds}s";
    }

    private string LocalQuestActionLabel
    {
        get
        {
            if (promptQuest < 0 || promptQuest >= questPoints.Count) return null;
            switch (questPoints[promptQuest].kind)
            {
                case QuestPointKind.Log: return "DOWNLOAD RESEARCH LOG";
                case QuestPointKind.Device: return "START DEVICE STAGE";
                case QuestPointKind.Conduit: return "RESTART CONDUIT";
                case QuestPointKind.Decoder: return "DECODE THE RELEASE CODE";
                case QuestPointKind.Extraction: return "CALL EXTRACTION";
            }
            return null;
        }
    }

    // The markers: logs until downloaded, the device red until the Warden falls, then brightening from
    // amber to green by stage, conduits only while tripped, the receiver amber once it can decode, the
    // extraction beacon once the operation is complete
    private void UpdateQuestMarkers()
    {
        if (questBlock == null) questBlock = new MaterialPropertyBlock();
        float time = Time.time;
        bool deviceOnline = OperationRules.Done(OperationProgress, OperationEncounter.Warden);
        int stagesDone = OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage3) ? 3
            : OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage2) ? 2 : OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage1) ? 1 : 0;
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
                    int logIndex = questLogPoints.IndexOf(i);
                    show = logIndex < QuestRules.MapLogPoints && !OperationRules.Done(OperationProgress, (OperationEncounter)((int)OperationEncounter.CrewLog + logIndex));
                    glow = 1.5f + Mathf.Sin(time * 3f) * 0.6f;
                    break;
                case QuestPointKind.Calibration:
                    show = false;
                    break;
                case QuestPointKind.Conduit:
                    show = ConduitTripped == questConduitPoints.IndexOf(i) + 1 && OutbreakPhase == CoopPhase.WaveActive;
                    color = QuestIdleColor;
                    glow = 2f + Mathf.Sin(time * 8f) * 1.2f;
                    break;
                case QuestPointKind.Device:
                    float charge = (stagesDone + (OperationRules.IsDeviceStage(ActiveEncounter) ? HoldFraction : 0f)) / 3f;
                    color = deviceOnline ? Color.Lerp(QuestReadyColor, QuestDoneColor, charge) : QuestIdleColor;
                    glow = 1f + 4f * charge;
                    break;
                case QuestPointKind.Decoder:
                    color = QuestDecoded ? QuestDoneColor : OperationRules.Done(OperationProgress, OperationEncounter.Overseer) ? QuestReadyColor : QuestIdleColor;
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
    }

    // Persistent mission card: distinguish the overall operation, current task and actionable detail.
    private void UpdateQuestTracker()
    {
        bool show = HasQuest && coopHudLayer != null && coopHudLayer.gameObject.activeInHierarchy;
        if (questTracker == null)
        {
            if (!show) return;
            const float width = UITheme.HudClusterWidth, height = QuestTrackerHeight;
            Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Quest Tracker", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
            UITheme.Place(panel.rectTransform, new Vector2(0f, 0.5f),
                new Vector2(UITheme.HudMargin, 120f + TeammateRowHeight / 2f + UITheme.HudGap + height / 2f), new Vector2(width, height));
            Image rail = UITheme.NewImage("Mission accent", panel.transform, UITheme.Warning, 2f);
            UITheme.Place(rail.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -10f), new Vector2(4f, height - 20f));
            questRail = rail.rectTransform;
            compactQuest = false;
            Text kicker = UITheme.CreateHudLabel(panel.transform, "Operation", "OPERATION: PATIENT ZERO", UITheme.HudCaptionSize, UITheme.Warning, TextAnchor.MiddleLeft);
            UITheme.SetFont(kicker, UITheme.FontRole.Data);
            UITheme.Place(kicker.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -9f), new Vector2(width - 98f, 18f));
            FitHudText(kicker, 10);
            questKicker = kicker;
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
                    new Vector2(14f + n * (segmentWidth + 4f), -108f), new Vector2(segmentWidth, 5f));
                questStageSegments[n] = segment;
            }
        }
        // The top strip already counts objectives. Keep the current task and live
        // instruction readable, including conduit faults and defense progress.
        if (compactQuest != TouchFacilityHud)
        {
            compactQuest = TouchFacilityHud;
            questKicker.gameObject.SetActive(!compactQuest);
            questStage.gameObject.SetActive(!compactQuest);
            foreach (Image segment in questStageSegments) segment.gameObject.SetActive(!compactQuest);
            float panelHeight = compactQuest ? 84f : QuestTrackerHeight;
            ((RectTransform)questTracker.transform.parent).sizeDelta = new Vector2(UITheme.HudClusterWidth, panelHeight);
            questRail.sizeDelta = new Vector2(4f, panelHeight - 20f);
            questHeading.rectTransform.anchoredPosition = new Vector2(14f, compactQuest ? -4f : -29f);
            questTracker.rectTransform.anchoredPosition = new Vector2(14f, compactQuest ? -33f : -62f);
            nextQuestTrackerRefresh = 0f;
        }
        GameObject trackerPanel = questTracker.transform.parent.gameObject;
        if (trackerPanel.activeSelf != show) trackerPanel.SetActive(show);
        if (!show) return;
        // Text only needs a few refreshes a second; formatting it every frame churns garbage on WebGL
        if (Time.unscaledTime < nextQuestTrackerRefresh) return;
        nextQuestTrackerRefresh = Time.unscaledTime + 0.1f;
        int completed = OperationRules.ObjectivesDone(OperationProgress);
        bool done = QuestComplete && OperationRules.Done(OperationProgress, OperationEncounter.Extraction);
        // Objectives cleared, as on the score strip, the facility map and the Workshop
        string stage = done ? "COMPLETE" : $"{completed}/{QuestStageCount} DONE";
        string heading, objective;
        OperationEncounter encounter = OutbreakPhase == CoopPhase.WaveActive ? ActiveEncounter : PendingEncounter;
        if (encounter != OperationEncounter.None)
        {
            heading = OperationRules.Name(encounter);
            objective = OperationStatus(encounter);
        }
        else
        {
            heading = $"ACT {OperationRules.CurrentAct(OperationProgress)}  ·  PREPARATION";
            OperationEncounter auto = OperationRules.NextAuto(OperationProgress);
            objective = auto != OperationEncounter.None ? $"{OperationRules.Name(auto)} when preparation ends."
                : QuestDecoded && !QuestComplete ? VaultGatherStatus()
                : OperationRules.NextStep(OperationProgress).ToLowerInvariant() + (compactQuest ? "." : ". Or the alarm sounds.");
            if (objective.Length > 0) objective = char.ToUpperInvariant(objective[0]) + objective.Substring(1);
        }
        if (questStage.text != stage) questStage.text = stage;
        if (questHeading.text != heading) questHeading.text = heading;
        if (questTracker.text != objective) questTracker.text = objective;
        for (int n = 0; n < questStageSegments.Length; n++)
        {
            Color color = n < completed ? UITheme.HudAccent : n == completed ? UITheme.Warning : UITheme.HudTrack;
            if (questStageSegments[n].color != color) questStageSegments[n].color = color;
        }
    }

    // The tracker's live line for an encounter
    private string OperationStatus(OperationEncounter encounter)
    {
        if (OutbreakPhase == CoopPhase.Preparing) return "Starting.";
        if (OperationHoldFailed) return "Clear remaining infected, then retry during preparation.";
        if (OperationHoldDone) return "Done. Clear the remaining infected.";
        switch (encounter)
        {
            case OperationEncounter.CoolantRun:
                return $"Activate coolant terminals · {QuestRules.Count(CoolingTerminalsActivated)}/{RequiredCoolingTerminals}";
            case OperationEncounter.Reactor:
                return ReactorFault != 0 ? $"Restart coolant terminal {ReactorFault}."
                    : ReactorAssaultActive ? $"Defend reactor console · {ReactorDefenseSecondsRemaining}s" : "Clear the remaining infected.";
            case OperationEncounter.CrewLog:
            case OperationEncounter.TunnelLog:
            case OperationEncounter.Decode:
                return $"Stay at the terminal · {HoldSecondsLeft}s" + (HoldStallTicks > 0 ? " · nobody is on it" : "");
            case OperationEncounter.DeviceStage1:
            case OperationEncounter.DeviceStage2:
            case OperationEncounter.DeviceStage3:
                return $"Stabilizing · {HoldSecondsLeft}s · integrity {DeviceIntegrity / 10}%"
                    + (ConduitTripped != 0 ? $" · restart conduit {(char)('A' + ConduitTripped - 1)}" : "");
            case OperationEncounter.PatientZero:
                return "Follow boss phase instructions.";
            case OperationEncounter.Extraction:
                return ExtractionStatus();
            case OperationEncounter.Alarm:
                return "Survive. Start the next objective in the next preparation.";
            default:
                return "Clear the infected.";
        }
    }

    #endregion
}
