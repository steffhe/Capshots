// Containment 09's optional main quest, Operation: Patient Zero (Core/QuestRules), in five steps that
// the tracker shows from the start: (1) restore Reactor power; (2) recover three research logs hidden
// round the facility, which tell the story and what to do next; (3) once both are done, the Labs'
// containment device comes online: eliminations near it charge it, and while a survivor defends it
// it draws in a bounded number of extra infected; (4) the charged device sends the Vault's release
// code to the Observatory, where decoding it opens the Containment Vault's door; (5) when every living
// survivor is inside the Vault during a preparation, the encounter wave starts: the quest's four-phase
// Patient Zero (InfectedDrone), its energy nodes and summons. Destroying it completes the operation:
// the other infected collapse, everyone in the run unlocks the Patient Zero Crown, and extraction
// opens at the Landing Bay shuttle (the squad holds it together to win).
// Host: validates interactions (queued from RPCs and handled in TickCoopPower, like doors), counts
// device charge and its reinforcements, opens the Vault, holds preparation while part of the squad
// waits in the Vault and owns the extraction; quest progress, the encounter flag, the device's
// reinforcements, the Vault gather budget and a running extraction are carried through host migration.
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
        Charge,
        Charged,
        Decoded,
        EncounterStarting,
        ExtractionCalled,
    }

    // Recovered research logs: bit n for the n-th log on the map
    [Networked] private byte QuestLogs { get; set; }
    [Networked] private int QuestCharge { get; set; }
    // Extra infected the device has drawn in, and ticks until the next one
    [Networked] private int DeviceReinforcements { get; set; }
    [Networked] private int DeviceSpawnDelay { get; set; }
    [Networked] private NetworkBool QuestDecoded { get; set; }
    [Networked] private NetworkBool QuestComplete { get; set; }
    // The wave being prepared or fought is the Vault encounter (opened by the quest's Patient Zero)
    [Networked] private NetworkBool CoopQuestWave { get; set; }
    // Ticks this preparation may still be held while part of the squad waits in the Vault
    [Networked] private int VaultGatherTicks { get; set; }
    // Extraction: called at the shuttle; counts while the whole squad is gathered there
    [Networked] private NetworkBool ExtractionStarted { get; set; }
    [Networked] private int ExtractionTicks { get; set; }
    [Networked] private NetworkBool CoopExtracted { get; set; }

    private static readonly Color QuestColor = new Color(0.45f, 0.92f, 1f);
    private static readonly Color QuestDoneColor = new Color(0.43f, 0.94f, 0.56f);
    private static readonly Color QuestIdleColor = new Color(0.95f, 0.22f, 0.35f);
    private static readonly Color QuestReadyColor = new Color(1f, 0.76f, 0.3f);
    // Found in any order, so each says one part of what happened and what to do
    private static readonly string[] ResearchLogs =
    {
        "\"SUBJECT ZERO ANSWERED THE CAP SIGNAL AND INFECTED EVERY DRONE IT TOUCHED. WE SEALED IT IN THE VAULT UNDER THE OBSERVATORY.\"",
        "\"THE LABS' CONTAINMENT DEVICE CAN HOLD IT. IT FEEDS ON INFECTED ENERGY: DESTROY THEM RIGHT BESIDE IT TO CHARGE IT.\"",
        "\"A CHARGED DEVICE SENDS THE VAULT'S RELEASE CODE TO THE OBSERVATORY RECEIVER. GO IN TOGETHER, AND END IT.\"",
    };

    private readonly List<CoopQuestPoint> questPoints = new List<CoopQuestPoint>();
    private readonly List<int> questLogPoints = new List<int>();
    private int questDevicePoint = -1, questDecoderPoint = -1, questExtractionPoint = -1;
    private readonly Dictionary<PlayerRef, byte> pendingQuestRequests = new Dictionary<PlayerRef, byte>();
    private int promptQuest = -1;
    private Text questTracker, questLoadout, questHeading, questStage;
    private Image[] questStageSegments;
    private float nextQuestTrackerRefresh;
    private const int QuestStageCount = QuestRules.StepCount;
    private MaterialPropertyBlock questBlock;

    // The map has every quest location, the Reactor objective and the Vault
    private bool HasQuest => questLogPoints.Count == QuestRules.LogCount && questDevicePoint >= 0 && questDecoderPoint >= 0 && questExtractionPoint >= 0 && coopArena.HasValue && HasReactorPowerSystem;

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

    private QuestStep CurrentQuestStep => QuestRules.Step(PowerRestored, QuestLogs, QuestCharge, QuestDecoded, QuestComplete);

    // Whether the run still ends at OutbreakFinalWave: not in Endless, nor once the operation is complete
    public bool OutbreakHasFinalWave => !OutbreakEndless && !(Object != null && Object.IsValid && QuestComplete);

    internal void SetCoopQuest(List<CoopQuestPoint> points)
    {
        questPoints.Clear();
        questLogPoints.Clear();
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
        if (!PlayerNearObjective(player, point.position, QuestRules.InteractReach + CoopRules.ReachSlack)) return;
        switch (point.kind)
        {
            case QuestPointKind.Log:
            {
                int bit = 1 << questLogPoints.IndexOf(index);
                if ((QuestLogs & bit) != 0) return;
                QuestLogs |= (byte)bit;
                AwardTeamScrap(QuestRules.LogScrap, ScrapSource.Quest);
                RPC_QuestEvent((byte)QuestEvent.Log, (byte)questLogPoints.IndexOf(index), player);
                break;
            }
            case QuestPointKind.Decoder:
                if (!QuestRules.CanDecode(QuestCharge, QuestDecoded)) return;
                QuestDecoded = true;
                AwardTeamScrap(QuestRules.DecodeScrap, ScrapSource.Quest);
                OpenVaultDoors();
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

    // Host tick: the device draws in infected while defended, the Vault encounter starts once the squad
    // is inside it during a preparation, and extraction counts while everyone is at the shuttle
    private void TickCoopQuest()
    {
        if (!HasStateAuthority || !Runner.IsForward || !HasQuest || State != GameState.Playing || CoopMigrationPaused) return;
        if (OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;

        TickDeviceDefense();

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

    // A living human survivor near the online device: it is being defended
    private bool DeviceDefended(out Vector3 device)
    {
        device = default;
        if (questDevicePoint < 0 || !QuestRules.CanCharge(PowerRestored, QuestLogs, QuestCharge)) return false;
        device = questPoints[questDevicePoint].position;
        foreach (Player human in Player.All)
            if (human != null && !human.IsBot && !human.IsDead && !human.IsDowned && NearObjective(human.transform.position, device, QuestRules.ChargeRadius))
                return true;
        return false;
    }

    // Host: while the device is defended in combat, it draws in its bounded share of extra infected
    private void TickDeviceDefense()
    {
        if (!CoopCombatActive || CoopQuestWave || ExtractionStarted || DedicatedReactor || !DeviceDefended(out Vector3 device)) return;
        if (DeviceReinforcements >= QuestRules.DeviceReinforcementBudget(CoopSquadSize) || !EncounterCanSpawn) return;
        DeviceSpawnDelay = Mathf.Max(0, DeviceSpawnDelay - 1);
        if (DeviceSpawnDelay > 0 || SpawnSlots(1) == 0) return;
        DeviceSpawnDelay = TicksFor(QuestRules.DeviceReinforcementSeconds);
        if (!TryInfectedSpawn(out Vector3 entry, device, true, InfectedAlive == 0)) return;
        InfectedKind kind = DeviceReinforcements % 3 == 2 && OutbreakWave >= InfectedRules.Definition(InfectedKind.Rusher).UnlockWave
            ? InfectedKind.Rusher : InfectedKind.Standard;
        if (SpawnInfected(kind, entry, InfectedRules.Health(kind, OutbreakWave, OutbreakDifficulty, WaveModifier.None, OutbreakFinalWave)))
            DeviceReinforcements++;
    }

    // Host, from InfectedKilled (any elimination in combat, credited or not): device charge nearby
    private void QuestInfectedKilled(InfectedKind kind, Vector3 position)
    {
        if (!HasQuest || !HasStateAuthority || !QuestRules.CanCharge(PowerRestored, QuestLogs, QuestCharge)
            || !NearObjective(position, questPoints[questDevicePoint].position, QuestRules.ChargeRadius)) return;
        int before = QuestCharge;
        QuestCharge = QuestRules.AddCharge(QuestCharge, kind);
        if (QuestCharge >= QuestRules.ChargeRequired)
        {
            AwardTeamScrap(QuestRules.ChargeScrap, ScrapSource.Quest);
            RPC_QuestEvent((byte)QuestEvent.Charged, 0, PlayerRef.None);
        }
        else if (QuestCharge / 5 > before / 5) RPC_QuestEvent((byte)QuestEvent.Charge, (byte)QuestCharge, PlayerRef.None);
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
        if (!CoopPurchasesOpen || index >= questPoints.Count) return;
        pendingQuestRequests[player] = index;
    }

    private void SaveCoopQuest(MigrationCarry saved)
    {
        saved.questLogs = QuestLogs;
        saved.questCharge = QuestCharge;
        saved.deviceReinforcements = DeviceReinforcements;
        saved.deviceSpawnDelay = DeviceSpawnDelay;
        saved.questDecoded = QuestDecoded;
        saved.questComplete = QuestComplete;
        saved.questWave = CoopQuestWave;
        saved.vaultGatherTicks = VaultGatherTicks;
        saved.extractionStarted = ExtractionStarted;
        saved.extractionTicks = ExtractionTicks;
    }

    private void RestoreCoopQuest(MigrationCarry saved)
    {
        QuestLogs = saved.questLogs;
        QuestCharge = saved.questCharge;
        DeviceReinforcements = saved.deviceReinforcements;
        DeviceSpawnDelay = saved.deviceSpawnDelay;
        QuestDecoded = saved.questDecoded;
        QuestComplete = saved.questComplete;
        CoopQuestWave = saved.questWave;
        VaultGatherTicks = saved.vaultGatherTicks;
        ExtractionStarted = saved.extractionStarted;
        ExtractionTicks = saved.extractionTicks;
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
            case QuestEvent.Log:
                GameSfx.Play2D(GameSfx.PaChime, 0.5f);
                ShowMessage($"{who} RECOVERED RESEARCH LOG {value + 1}  ·  {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}  ·  +{QuestRules.LogScrap} SCRAP");
                if (value < ResearchLogs.Length) ShowMessage($"LOG {value + 1}: {ResearchLogs[value]}");
                break;
            case QuestEvent.Charge:
                FeedbackUI.AddKillFeedNote($"CONTAINMENT DEVICE {value * 100 / QuestRules.ChargeRequired}%");
                break;
            case QuestEvent.Charged:
                GameSfx.Play2D(GameSfx.PowerRestored, 0.5f, 1.3f);
                ShowMessage($"CONTAINMENT DEVICE CHARGED  /  RELEASE CODE SENT TO THE OBSERVATORY  /  +{QuestRules.ChargeScrap} SCRAP", PopupQueue.Kind.Urgent);
                break;
            case QuestEvent.Decoded:
                GameSfx.Play2D(GameSfx.PaChime, 0.7f, 0.8f);
                ShowMessage($"RELEASE CODE ACCEPTED  /  THE CONTAINMENT VAULT IS OPEN  /  +{QuestRules.DecodeScrap} SCRAP", PopupQueue.Kind.Urgent);
                ShowMessage("PATIENT ZERO WAKES WHEN THE WHOLE SQUAD IS IN THE VAULT DURING A PREPARATION");
                break;
            case QuestEvent.EncounterStarting:
                GameSfx.Play2D(GameSfx.Alert, 0.7f);
                ShowMessage("THE SQUAD IS IN THE VAULT  /  PATIENT ZERO AWAKENS", PopupQueue.Kind.Urgent);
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
        ShowMessage("CALL EXTRACTION AT THE LANDING BAY SHUTTLE");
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
                promptQuest = index;
                return $"{InteractKey()}  RECOVER RESEARCH LOG";
            case QuestPointKind.Device:
                if (QuestCharge >= QuestRules.ChargeRequired) return "CONTAINMENT DEVICE  ·  CHARGED";
                if (!PowerRestored) return "CONTAINMENT DEVICE  ·  NO POWER";
                if (!QuestRules.AllLogs(QuestLogs)) return $"CONTAINMENT DEVICE  ·  FIND THE RESEARCH LOGS  ·  {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}";
                return $"CONTAINMENT DEVICE  ·  {QuestCharge}/{QuestRules.ChargeRequired}  ·  DESTROY INFECTED BESIDE IT / SPECIALS CHARGE MORE";
            case QuestPointKind.Decoder:
                if (QuestDecoded) return "OBSERVATORY RECEIVER  ·  VAULT OPEN";
                if (!QuestRules.CanDecode(QuestCharge, QuestDecoded)) return "OBSERVATORY RECEIVER  ·  WAITING FOR THE LABS' DEVICE";
                promptQuest = index;
                return $"{InteractKey()}  DECODE THE VAULT'S RELEASE CODE";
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
        int seconds = Mathf.CeilToInt(Mathf.Max(0, TicksFor(QuestRules.ExtractionSeconds) - ExtractionTicks) * Runner.DeltaTime);
        if (OutbreakPhase == CoopPhase.Preparing) return "EXTRACTION  ·  INCOMING BREACH";
        if (gathered != alive || alive == 0) return $"EXTRACTION  ·  SQUAD AT THE SHUTTLE {gathered}/{alive}";
        return ExtractionContested(shuttle) ? $"EXTRACTION CONTESTED  ·  HALF SPEED  ·  {seconds}s" : $"DEFEND SHUTTLE  ·  {seconds}s CLEAR";
    }

    private string LocalQuestActionLabel
    {
        get
        {
            if (promptQuest < 0 || promptQuest >= questPoints.Count) return null;
            switch (questPoints[promptQuest].kind)
            {
                case QuestPointKind.Log: return "RECOVER RESEARCH LOG";
                case QuestPointKind.Decoder: return "DECODE THE RELEASE CODE";
                case QuestPointKind.Extraction: return "CALL EXTRACTION";
            }
            return null;
        }
    }

    // The markers: logs until recovered, the device red until it is online, then brightening from
    // amber to green as it charges, the receiver amber once it can decode, the extraction beacon once
    // the operation is complete
    private void UpdateQuestMarkers()
    {
        if (questBlock == null) questBlock = new MaterialPropertyBlock();
        float time = Time.time;
        bool deviceOnline = PowerRestored && QuestRules.AllLogs(QuestLogs);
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
                    show = false;
                    break;
                case QuestPointKind.Device:
                    float charge = (float)QuestCharge / QuestRules.ChargeRequired;
                    color = deviceOnline ? Color.Lerp(QuestReadyColor, QuestDoneColor, charge) : QuestIdleColor;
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
                heading = "RECOVER RESEARCH LOGS";
                objective = $"Find the logs hidden in the facility · {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}"; break;
            case QuestStep.ChargeDevice:
                heading = "CHARGE THE DEVICE";
                objective = $"Destroy infected beside the Labs' containment device · {QuestCharge}/{QuestRules.ChargeRequired}"; break;
            case QuestStep.DecodeTransmission:
                heading = "OPEN THE VAULT";
                objective = "Decode the release code at the Observatory receiver."; break;
            case QuestStep.DefeatPatientZero:
                heading = "DEFEAT PATIENT ZERO";
                objective = CoopQuestWave && OutbreakPhase == CoopPhase.WaveActive ? "Follow boss phase instructions." : VaultGatherStatus(); break;
            default:
                heading = ExtractionStarted ? "EXTRACTION" : "CONTAINMENT RESTORED";
                objective = ExtractionStarted ? ExtractionStatus() : "Call extraction at the Landing Bay shuttle."; break;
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
