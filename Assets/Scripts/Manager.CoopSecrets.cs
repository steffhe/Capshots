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
    }
    [Networked] private byte SecretArchives { get; set; }
    [Networked] private byte SecretRelayProgress { get; set; }
    [Networked] private NetworkBool SecretPuzzleComplete { get; set; }
    [Networked] private int SecretRunTicks { get; set; }
    private readonly List<SecretPoint> secrets = new List<SecretPoint>();
    private readonly Dictionary<PlayerRef, byte> secretRequests = new Dictionary<PlayerRef, byte>();
    private MaterialPropertyBlock secretBlock;
    private int promptSecret = -1;

    internal void BuildContainmentSecrets(Transform parent)
    {
        secrets.Clear(); secretRequests.Clear();
        if (!HasQuest) return;
        // Compact archive cartridges in existing rooms and relay alcoves; no new walkable geometry.
        AddSecret(parent, 0, 0, new Vector3(-10f, 0f, -44f));
        AddSecret(parent, 1, 1, new Vector3(-34f, 0f, -43.5f));
        AddSecret(parent, 2, 4, new Vector3(-48.4f, 0f, 4f));
        AddSecret(parent, 3, 5, new Vector3(37.5f, -4f, -6.5f));
        AddSecret(parent, 4, 6, new Vector3(-54f, 0f, 17.5f));
        AddSecret(parent, 5, 12, new Vector3(-10f, 0f, 21f));
        AddSecret(parent, RelayAction, 1, new Vector3(-24f, 0f, -47f));
        AddSecret(parent, RelayAction + 1, 4, new Vector3(-48.5f, 0f, -2.5f));
        AddSecret(parent, RelayAction + 2, 12, new Vector3(-10f, 0f, 13.5f));
        AddSecret(parent, CacheAction, 12, new Vector3(10.4f, 0f, 14.5f));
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
            if (action == CacheAction && (SecretRelayProgress < SecretRules.RelayCount || SecretPuzzleComplete)) continue;
            if (action >= RelayAction && action < CacheAction)
            {
                if (!PowerRestored) return "CLASSIFIED RELAY / RESTORE POWER";
                if (SecretRelayProgress >= SecretRules.RelayCount) return "RELAY NETWORK DECODED";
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
        if (SecretRunTicks < int.MaxValue) SecretRunTicks++;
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
                AwardTeamScrap(SecretRules.PuzzleReward);
                RPC_SecretNotice(CacheAction, 0);
            }
            else if (action >= RelayAction && action < RelayAction + SecretRules.RelayCount)
            {
                if (!PowerRestored || SecretRelayProgress >= SecretRules.RelayCount) continue;
                int before = SecretRelayProgress;
                SecretRelayProgress = (byte)SecretRules.NextRelay(OutbreakRunSeed, before, action - RelayAction);
                RPC_SecretNotice((byte)action, SecretRelayProgress);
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
        GameSfx.Play2D(GameSfx.PaChime, 0.35f);
        ShowMessage($"ARCHIVE {action + 1} / {SecretRules.ArchiveNames[action]}" + SecretClue(action));
        FeedbackUI.AddKillFeedNote(SecretRules.ArchiveText[action]);
        if (InRange || !Stats.ContainsKey(Runner.LocalPlayer)) return;
        bool earned = Profile.outbreak.ArchiveCapEarned;
        if (!Profile.outbreak.CollectArchive(action)) return;
        Data.SaveProfile(Launcher.myProfile);
        if (!earned && Profile.outbreak.ArchiveCapEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.ArchiveCap), 3);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_SecretNotice(byte action, byte result)
    {
        bool eligible = !InRange && Stats.ContainsKey(Runner.LocalPlayer);
        if (action < SecretRules.ArchiveCount)
        {
            PresentArchive(action);
        }
        else if (action == CacheAction)
        {
            GameSfx.Play2D(GameSfx.PowerRestored, 0.45f);
            ShowMessage($"CLASSIFIED CACHE RECOVERED / +{SecretRules.PuzzleReward} SCRAP EACH", PopupQueue.Kind.Urgent);
            if (eligible)
            {
                bool earned = Profile.outbreak.ArchiveCapEarned;
                Profile.outbreak.containmentPuzzleCompletions++;
                Data.SaveProfile(Launcher.myProfile);
                if (!earned && Profile.outbreak.ArchiveCapEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.ArchiveCap), 3);
            }
        }
        else
        {
            GameSfx.Play2D(result > 0 ? GameSfx.StationInstall : GameSfx.Alert, 0.35f);
            ShowMessage(result == SecretRules.RelayCount ? "RELAY DECODED / CLASSIFIED CACHE IN OBSERVATORY" :
                result > 0 ? $"RELAY ACCEPTED / {result}/{SecretRules.RelayCount}" : "RELAY SEQUENCE INCORRECT / CHECK THE ARCHIVE CLUES");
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
            Color color = done ? new Color(0.15f, 0.7f, 0.45f) : new Color(0.65f, 0.45f, 1f);
            secretBlock.SetColor("_BaseColor", color);
            secretBlock.SetColor("_Color", color);
            secretBlock.SetColor("_EmissionColor", color * 1.5f);
            point.lamp.SetPropertyBlock(secretBlock);
        }
    }
}
