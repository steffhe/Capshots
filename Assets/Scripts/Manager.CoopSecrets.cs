using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Optional archive hunt and a deterministic relay puzzle. Never required for Patient Zero.
public partial class Manager
{
    private const int RelayAction = 16, CacheAction = 24;
    private const float SecretReach = 2.4f;
    private sealed class SecretPoint
    {
        public int door;
        public int action;
        public Vector3 position;
        public GameObject root;
        public Renderer lamp;
        // The lamp's colour as last set (-1: not yet)
        public int shownState = -1;
    }
    [Networked] private byte SecretArchives { get; set; }
    [Networked] private byte SecretRelayProgress { get; set; }
    [Networked] private NetworkBool SecretPuzzleComplete { get; set; }
    // The run's clock, brought up to date once a second (it only shows whole seconds)
    [Networked] private int SecretRunTicks { get; set; }
    private int secretRunTicksPending;
    // A wrong relay locks the relay network for a while (SecretRules.RelayLockoutSeconds)
    [Networked] private TickTimer SecretRelayLockout { get; set; }
    private readonly List<SecretPoint> secrets = new List<SecretPoint>();
    private readonly Dictionary<PlayerRef, byte> secretRequests = new Dictionary<PlayerRef, byte>();
    private MaterialPropertyBlock secretBlock;
    private int promptSecret = -1;
    private MenuDialog runJournal;

    public bool CanOpenRunJournal => CanOpenFacilityMap && HasQuest;

    public void OpenRunJournal()
    {
        if (!CanOpenRunJournal || MenuDialog.IsOpen) return;
        int stages = (OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage1) ? 1 : 0)
            + (OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage2) ? 1 : 0) + (OperationRules.Done(OperationProgress, OperationEncounter.DeviceStage3) ? 1 : 0);
        string operation = $"OBJECTIVES {OperationRules.ObjectivesDone(OperationProgress)}/{OperationRules.ObjectiveCount}  ·  ACT {OperationRules.CurrentAct(OperationProgress)}  /  {OutbreakDifficulty.ToString().ToUpperInvariant()}\n"
            + $"REACTOR  /  {(PowerRestored ? "ONLINE" : "OFFLINE")}\n"
            + $"RESEARCH LOGS {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}  ·  DEVICE STAGE {stages}/3\n"
            + $"RELEASE CODE {(QuestDecoded ? "DECODED" : "PENDING")}  ·  VAULT {(VaultOpen ? "OPEN" : "SEALED")}\n"
            + $"CONTAINMENT {(QuestComplete ? "RESTORED" : "IN PROGRESS")}\n"
            + $"CONTRACTS {QuestRules.Count(FacilityContractsDone)}/{facilityContracts.Count}  ·  RELAYS {SecretRelayProgress}/{SecretRules.RelayCount}\n"
            + $"CLASSIFIED CACHE {(SecretPuzzleComplete ? "RECOVERED" : "NOT FOUND")}";
        int seed = OutbreakRunSeed;
        runJournal = Launcher.OpenFieldJournal(Profile.outbreak, SecretArchives, operation,
            file => file % 2 == 0 ? $"RELAY {file / 2 + 1}: {SecretRules.RelayName(SecretRules.RelayAt(seed, file / 2))}" : "");
    }

    internal void BuildContainmentSecrets(Transform parent, List<OfficeMapData.FacilityAnchor> anchors)
    {
        secrets.Clear(); secretRequests.Clear();
        if (!HasQuest) return;
        var archives = anchors.FindAll(a => a.kind == "archive");
        var relays = anchors.FindAll(a => a.kind == "relay");
        var caches = anchors.FindAll(a => a.kind == "cache");
        if (archives.Count != SecretRules.ArchiveCount || relays.Count != SecretRules.RelayCount || caches.Count != 1)
        {
            Debug.LogWarning("Outbreak: incomplete optional archive anchors; secret quest disabled.");
            return;
        }
        foreach (var a in archives) AddSecret(parent, a.id, a.door, a.position);
        foreach (var a in relays) AddSecret(parent, RelayAction + a.id, a.door, a.position);
        foreach (var a in caches) AddSecret(parent, CacheAction, a.door, a.position);
    }

    private void AddSecret(Transform parent, int action, int door, Vector3 position)
    {
        var root = new GameObject("Classified " + SecretActionLabel(action));
        root.transform.SetParent(parent, false); root.transform.position = position;
        GameObject Part(string name, Vector3 offset, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name; part.transform.SetParent(root.transform, false);
            part.transform.localPosition = offset; part.transform.localScale = size;
            part.GetComponent<Collider>().enabled = false;
            var renderer = part.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part;
        }
        bool relay = action >= RelayAction && action < CacheAction;
        bool cache = action == CacheAction;
        float width = cache ? 0.9f : relay ? 0.52f : 0.32f;
        Part("Classified case", Vector3.up * (relay ? 0.65f : 0.23f), new Vector3(width, relay ? 0.8f : 0.26f, width * 0.8f), GunParts.MaterialOf(GunDesign.Finish.Graphite));
        Renderer lamp = Part("Data light", Vector3.up * (relay ? 1.08f : 0.39f), new Vector3(width * 0.65f, 0.05f, width * 0.55f), DroneBody.GlowMaterial).GetComponent<Renderer>();
        secrets.Add(new SecretPoint { action = action, door = door, root = root, position = position, lamp = lamp });
        root.SetActive(false);
    }

    private string SecretActionLabel(int action) => action == CacheAction ? "OPEN CLASSIFIED CACHE" :
        action >= RelayAction ? "ACTIVATE RELAY " + SecretRules.RelayName(action - RelayAction) : "READ ARCHIVE " + (action + 1);

    private string SecretClue(int archive)
    {
        // Three archive files each reveal one piece of this run's relay sequence.
        if (archive % 2 != 0) return "";
        int step = archive / 2;
        return $" / RELAY {step + 1}: {SecretRules.RelayName(SecretRules.RelayAt(OutbreakRunSeed, step))}";
    }

    private string SecretPrompt(Player me)
    {
        if (!FacilityBalanceEnabled) return null;
        foreach (var point in secrets)
        {
            if (!FacilityAccessible(point.door) || !NearObjective(me.transform.position, point.position, SecretReach)) continue;
            int action = point.action;
            if (action < RelayAction && CoopCombatActive && HudFeedback.RecentCombat) continue;
            if (action == CacheAction && (SecretRelayProgress < SecretRules.RelayCount || SecretPuzzleComplete)) continue;
            if (action >= RelayAction && action < CacheAction)
            {
                if (!PowerRestored) return "CLASSIFIED RELAY / RESTORE POWER";
                if (SecretRelayProgress >= SecretRules.RelayCount) return "RELAY NETWORK DECODED";
                if (!SecretRelayLockout.ExpiredOrNotRunning(Runner))
                    return $"RELAY NETWORK RESETTING  ·  {Mathf.CeilToInt(SecretRelayLockout.RemainingTime(Runner) ?? 0f)}s  ·  CHECK THE ARCHIVE CLUES";
            }
            if (action < RelayAction && (SecretArchives & (1 << action)) != 0)
            {
                promptSecret = action;
                return InteractKey() + " REREAD " + SecretRules.ArchiveNames[action] + SecretClue(action);
            }
            promptSecret = action;
            return InteractKey() + " " + SecretActionLabel(action);
        }
        return null;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SecretInteract(byte action, RpcInfo info = default)
    {
        if (!FacilityBalanceEnabled || !CoopPurchasesOpen || CoopMigrationPaused) return;
        PlayerRef actor = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (actor.IsRealPlayer && !IsBotActor(actor.PlayerId)) secretRequests[actor] = action;
    }

    private void TickContainmentSecrets()
    {
        if (!HasStateAuthority || !Runner.IsForward || !FacilityBalanceEnabled || !CoopPurchasesOpen || CoopMigrationPaused)
        { secretRequests.Clear(); return; }
        if (++secretRunTicksPending >= TicksFor(1f))
        {
            SecretRunTicks = (int)System.Math.Min(int.MaxValue, (long)SecretRunTicks + secretRunTicksPending);
            secretRunTicksPending = 0;
        }
        foreach (var request in secretRequests)
        {
            int action = request.Value;
            SecretPoint point = secrets.Find(p => p.action == action);
            if (point == null || !FacilityAccessible(point.door) || !PlayerNearObjective(request.Key, point.position, SecretReach + CoopRules.ReachSlack)) continue;
            if (action < SecretRules.ArchiveCount)
            {
                int bit = 1 << action;
                if ((SecretArchives & bit) != 0)
                {
                    RPC_ReadArchive(request.Key, (byte)action);
                    continue;
                }
                SecretArchives |= (byte)bit;
                RPC_SecretNotice((byte)action, 0);
            }
            else if (action == CacheAction)
            {
                if (!PowerRestored || SecretRelayProgress != SecretRules.RelayCount || SecretPuzzleComplete) continue;
                SecretPuzzleComplete = true;
                AwardTeamScrap(SecretRules.PuzzleReward, ScrapSource.Secret);
                RPC_SecretNotice(CacheAction, 0);
            }
            else if (action >= RelayAction && action < RelayAction + SecretRules.RelayCount)
            {
                if (!PowerRestored || SecretRelayProgress >= SecretRules.RelayCount || !SecretRelayLockout.ExpiredOrNotRunning(Runner)) continue;
                int before = SecretRelayProgress;
                SecretRelayProgress = (byte)SecretRules.NextRelay(OutbreakRunSeed, before, action - RelayAction);
                bool wrong = SecretRelayProgress <= before;
                if (wrong) SecretRelayLockout = TickTimer.CreateFromSeconds(Runner, SecretRules.RelayLockoutSeconds);
                RPC_SecretNotice((byte)action, wrong ? (byte)0 : SecretRelayProgress);
            }
        }
        secretRequests.Clear();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReadArchive([RpcTarget] PlayerRef player, byte action)
    {
        if (action < SecretRules.ArchiveCount) PresentArchive(action);
    }

    private void PresentArchive(byte action)
    {
        GameSfx.Play2D(GameSfx.PaChime, 0.046f);
        ShowMessage($"ARCHIVE {action + 1} / {SecretRules.ArchiveNames[action]}" + SecretClue(action));
        FeedbackUI.AddKillFeedNote(SecretRules.ArchiveText[action]);
        // Archive ownership is reconciled from the replicated discovery mask.
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_SecretNotice(byte action, byte result)
    {
        if (action < SecretRules.ArchiveCount)
        {
            PresentArchive(action);
        }
        else if (action == CacheAction)
        {
            GameSfx.Play2D(GameSfx.PowerRestored, 0.086f);
            ShowMessage($"CLASSIFIED CACHE RECOVERED / +{SecretRules.PuzzleReward} SCRAP EACH", PopupQueue.Kind.Urgent);
            // Cache credit reconciles from SecretPuzzleComplete.
        }
        else
        {
            GameSfx.Play2D(result > 0 ? GameSfx.StationInstall : GameSfx.Alert, result > 0 ? 0.047f : 0.035f);
            ShowMessage(result == SecretRules.RelayCount ? "RELAY DECODED / CLASSIFIED CACHE IN OBSERVATORY" :
                result > 0 ? $"RELAY ACCEPTED / {result}/{SecretRules.RelayCount}"
                : $"RELAY SEQUENCE INCORRECT / NETWORK RESETS FOR {SecretRules.RelayLockoutSeconds:0}s  ·  CHECK THE ARCHIVE CLUES");
        }
    }

    private void UpdateContainmentSecretVisuals()
    {
        if (!FacilityBalanceEnabled || Object == null || !Object.IsValid) return;
        secretBlock ??= new MaterialPropertyBlock();
        foreach (var point in secrets)
        {
            int action = point.action;
            bool visible = FacilityAccessible(point.door) && (action != CacheAction || SecretRelayProgress >= SecretRules.RelayCount && !SecretPuzzleComplete);
            if (point.root.activeSelf != visible) point.root.SetActive(visible);
            if (!visible) continue;
            bool done = action < RelayAction ? (SecretArchives & (1 << action)) != 0 :
                action < CacheAction && SecretRelayProgress >= SecretRules.RelayCount;
            int state = done ? 1 : 0;
            if (point.shownState == state) continue;
            point.shownState = state;
            Color color = done ? new Color(0.15f, 0.7f, 0.45f) : new Color(0.65f, 0.45f, 1f);
            secretBlock.SetColor("_BaseColor", color);
            secretBlock.SetColor("_Color", color);
            secretBlock.SetColor("_EmissionColor", color * 1.5f);
            point.lamp.SetPropertyBlock(secretBlock);
        }
    }
}
