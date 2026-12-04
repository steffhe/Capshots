// Outbreak on sectioned maps (Containment 09, built by OfficeMap, which hands the layout over in
// SetCoopMap): scrap doors any survivor can buy, blast doors that open when the first boss wave starts,
// infected coming in only at spawn points in open sections, Patient Zero landing in the boss arena,
// Workshop terminals where scrap upgrades are bought, and the Research door's restored power (cheaper
// upgrades). Host: buys and opens doors (OpenDoors is networked and carried through host migration).
// Everyone: the door blocks, their status lights and the restored-power detail follow OpenDoors (so a
// late joiner or a new host sees them right). A door's collider goes the moment it opens; when it
// opens while you watch, its block sinks into the floor with a sound (cosmetic only), and the power
// coming back plays a cue. Also the local door / Workshop prompt (Ready key, or the pause menu on
// touch). Maps without these lines play as before.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public class CoopMapDoor
{
    public int id;
    public int cost;
    // "route" (more map), "power" (cheaper upgrades) or "boss" (opens for the first boss wave)
    public string effect;
    public string name;
    public Bounds bounds;
    // The door's unscaled root (block, labels and leaf detail) and where it stands when closed
    public GameObject body;
    public Collider collider;
    public Vector3 restPosition;
    // Sinking into the floor (cosmetic), run by this Manager
    public bool opening;
    public MonoBehaviour sinker;
    public bool ForSale => cost > 0 && effect != BossEffect;
    public const string BossEffect = "boss";
    public const string PowerEffect = "power";
}

// Detail shown while a door is closed (status lights, emergency power) or once it's open
public class CoopMapDoorVisual
{
    public int id;
    public bool whenOpen;
    public GameObject body;
}

public struct CoopMapSpawn
{
    public Transform point;
    // The door that opens its section (0: open from the start)
    public int door;
}

public partial class Manager
{
    // Doors opened so far: bit n for door id n (CoopRules.IsDoorOpen)
    [Networked] public byte OpenDoors { get; set; }

    private const float DoorSinkSeconds = 1.1f;
    private readonly List<CoopMapDoor> coopDoors = new List<CoopMapDoor>();
    private readonly List<CoopMapDoorVisual> coopDoorVisuals = new List<CoopMapDoorVisual>();
    // Whether the doors have been shown once: later changes are seen happening, so they animate
    private bool coopDoorsShown;
    private readonly List<CoopMapSpawn> coopInfectedSpawns = new List<CoopMapSpawn>();
    private readonly List<Vector3> coopWorkshops = new List<Vector3>();
    private readonly List<Transform> infectedSpawnCandidates = new List<Transform>();
    private Vector3? coopArena;
    private byte appliedDoors;
    private CoopMapDoor promptDoor;
    private Text coopPrompt;

    public bool HasWorkshop => coopWorkshops.Count > 0;

    internal void SetCoopMap(List<CoopMapDoor> doors, List<CoopMapDoorVisual> visuals, List<CoopMapSpawn> infected, List<Vector3> workshops, Vector3? arena)
    {
        coopDoors.Clear();
        coopDoors.AddRange(doors);
        coopDoorVisuals.Clear();
        coopDoorVisuals.AddRange(visuals);
        coopDoorsShown = false;
        coopInfectedSpawns.Clear();
        coopInfectedSpawns.AddRange(infected);
        coopWorkshops.Clear();
        coopWorkshops.AddRange(workshops);
        coopArena = arena;
        appliedDoors = 0;
    }

    // Research's power is back on: upgrades cost less
    public bool PowerRestored
    {
        get
        {
            if (!IsCoop || Object == null || !Object.IsValid) return false;
            foreach (CoopMapDoor door in coopDoors)
            {
                if (door.effect == CoopMapDoor.PowerEffect && CoopRules.IsDoorOpen(OpenDoors, door.id)) return true;
            }
            return false;
        }
    }

    private int UpgradeCost(CoopUpgrade upgrade) => CoopRules.Cost(upgrade, PowerRestored);

    // On a map with a Workshop, scrap upgrades are bought at a terminal (boss free picks anywhere)
    private bool AtWorkshop(PlayerRef player, float slack)
    {
        if (!HasWorkshop) return true;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || body.IsDowned) return false;
        Vector3 position = body.transform.position;
        float reach = CoopRules.WorkshopReach + slack;
        foreach (Vector3 terminal in coopWorkshops)
        {
            Vector3 offset = position - terminal;
            if (Mathf.Abs(offset.y) < 3f && offset.x * offset.x + offset.z * offset.z <= reach * reach) return true;
        }
        return false;
    }

    private static bool NearDoor(CoopMapDoor door, Vector3 position, float slack)
    {
        float reach = CoopRules.DoorReach + slack;
        return door.bounds.SqrDistance(position) <= reach * reach;
    }

    // Navigation covers the squad spawns and every infected spawn, so the whole map gets a mesh
    private Transform[] CoopNavigationPoints()
    {
        if (coopInfectedSpawns.Count == 0) return spawnPoints;
        var points = new List<Transform>(spawnPoints);
        foreach (CoopMapSpawn spawn in coopInfectedSpawns)
        {
            if (spawn.point != null) points.Add(spawn.point);
        }
        return points.ToArray();
    }

    // Where infected may come in now: the map's infected spawns in open sections, or the squad spawns
    private List<Transform> InfectedSpawnPoints()
    {
        infectedSpawnCandidates.Clear();
        if (coopInfectedSpawns.Count == 0)
        {
            infectedSpawnCandidates.AddRange(spawnPoints);
            return infectedSpawnCandidates;
        }
        foreach (CoopMapSpawn spawn in coopInfectedSpawns)
        {
            if (spawn.point != null && CoopRules.IsDoorOpen(OpenDoors, spawn.door)) infectedSpawnCandidates.Add(spawn.point);
        }
        return infectedSpawnCandidates;
    }

    // Patient Zero lands in the arena, when the map has one
    private bool TryArenaSpawn(out Vector3 position)
    {
        position = default;
        if (!coopArena.HasValue || !BotNavigation.Snap(coopArena.Value, 4f, out Vector3 ground)) return false;
        position = ground + Vector3.up * 0.1f;
        return true;
    }

    // Host, as a boss wave starts: the blast doors open (and stay open)
    private void OpenBossDoors()
    {
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.effect != CoopMapDoor.BossEffect || CoopRules.IsDoorOpen(OpenDoors, door.id)) continue;
            OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
            RPC_DoorOpened((byte)door.id, PlayerRef.None);
        }
        ApplyCoopDoors();
    }

    private CoopMapDoor DoorWithId(int id)
    {
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.id == id) return door;
        }
        return null;
    }

    // Everyone: the door blocks and door detail follow OpenDoors. A door's collider follows it at once;
    // only the block's sinking is animated, and only for a change seen happening (not the state found
    // on joining). On the host, opened doors leave the navigation mesh.
    private void ApplyCoopDoors()
    {
        if (coopDoors.Count == 0 || Object == null || !Object.IsValid) return;
        bool animate = coopDoorsShown;
        coopDoorsShown = true;
        if (appliedDoors == OpenDoors) return;
        byte open = OpenDoors;
        byte cued = 0;
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.body == null) continue;
            bool isOpen = CoopRules.IsDoorOpen(open, door.id);
            if (door.collider != null) door.collider.enabled = !isOpen;
            // (A sink left unfinished by a Manager that's gone, after host migration, is finished here)
            if (isOpen && door.body.activeSelf && (!door.opening || door.sinker != this))
            {
                if (animate)
                {
                    StartCoroutine(SinkDoor(door));
                    GameSfx.PlayAt(GameSfx.DoorOpen, door.restPosition, 0.8f, 45f);
                    bool newlyOpen = !CoopRules.IsDoorOpen(appliedDoors, door.id);
                    if (newlyOpen && door.effect == CoopMapDoor.PowerEffect && !CoopRules.IsDoorOpen(cued, door.id))
                    {
                        cued = CoopRules.OpenDoor(cued, door.id);
                        GameSfx.Play2D(GameSfx.PowerRestored, 0.55f);
                    }
                }
                else
                {
                    door.opening = false;
                    door.body.transform.position = door.restPosition;
                    door.body.SetActive(false);
                }
            }
            else if (!isOpen && (!door.body.activeSelf || door.opening))
            {
                // Closed again (a new run): back in place
                door.opening = false;
                door.body.transform.position = door.restPosition;
                door.body.SetActive(true);
            }
            if (isOpen && HasStateAuthority) BotNavigation.RemoveObstacle(door.collider);
        }
        foreach (CoopMapDoorVisual visual in coopDoorVisuals)
        {
            bool show = CoopRules.IsDoorOpen(open, visual.id) == visual.whenOpen;
            if (visual.body != null && visual.body.activeSelf != show) visual.body.SetActive(show);
        }
        appliedDoors = open;
    }

    // Cosmetic: the opened block sinks into the floor, then is hidden. Its collider is already off.
    private System.Collections.IEnumerator SinkDoor(CoopMapDoor door)
    {
        door.opening = true;
        door.sinker = this;
        Transform t = door.body.transform;
        float depth = door.bounds.size.y + 0.1f;
        for (float time = 0f; time < DoorSinkSeconds; time += Time.deltaTime)
        {
            if (!door.opening || t == null) yield break;
            float k = Mathf.SmoothStep(0f, 1f, time / DoorSinkSeconds);
            t.position = door.restPosition + Vector3.down * depth * k;
            yield return null;
        }
        if (!door.opening || t == null) yield break;
        door.opening = false;
        door.body.SetActive(false);
        t.position = door.restPosition;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_OpenDoor(byte id, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!IsCoop || State != GameState.Playing || OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) return;
        CoopMapDoor door = DoorWithId(id);
        if (door == null || !door.ForSale || !Stats.TryGet(player, out PlayerStats stats)) return;
        if (!CoopRules.CanBuyDoor(stats.Scrap, door.cost, OpenDoors, door.id)) return;
        Player body = Player.FindPlayer(player);
        if (body == null || body.IsDead || body.IsDowned) return;
        bool near = false;
        foreach (CoopMapDoor part in coopDoors)
        {
            if (part.id == door.id && NearDoor(part, body.transform.position, CoopRules.ReachSlack)) near = true;
        }
        if (!near) return;
        stats.Scrap -= door.cost;
        Stats.Set(player, stats);
        OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
        ApplyCoopDoors();
        RPC_DoorOpened(id, player);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_DoorOpened(byte id, PlayerRef opener)
    {
        CoopMapDoor door = DoorWithId(id);
        if (door == null) return;
        ApplyCoopDoors();
        foreach (CoopMapDoor part in coopDoors)
        {
            if (part.id == id) WarpFlash.Spawn(new Vector3(part.bounds.center.x, part.bounds.min.y, part.bounds.center.z), UITheme.Capshot, false);
        }
        if (door.effect == CoopMapDoor.BossEffect)
        {
            ShowMessage($"{door.name} BLAST DOORS OPEN  /  PATIENT ZERO IS IN THE ARENA", PopupQueue.Kind.Urgent);
            return;
        }
        string who = opener == Runner.LocalPlayer ? "YOU" : Stats.TryGet(opener, out PlayerStats stats) ? stats.Username.ToString() : "A SQUADMATE";
        string effect = door.effect == CoopMapDoor.PowerEffect
            ? $"  /  POWER RESTORED: UPGRADES {Mathf.RoundToInt((1f - CoopRules.PoweredCostScale) * 100f)}% CHEAPER"
            : "";
        ShowMessage($"{door.name} UNLOCKED BY {who}{effect}");
    }

    // Local, every frame in Outbreak: doors follow OpenDoors, and the prompt for a door or Workshop in
    // reach, with the Ready key to buy the door (the Workshop's picker is opened by UpdateCoopUpgrades)
    private void UpdateCoopMap()
    {
        ApplyCoopDoors();
        promptDoor = null;
        string text = null;
        Player me = Player.FindPlayer(Runner.LocalPlayer);
        bool able = State == GameState.Playing && me != null && !me.IsDead && !me.IsDowned
            && OutbreakPhase != CoopPhase.Victory && OutbreakPhase != CoopPhase.Defeat;
        if (able && coopDoors.Count > 0)
        {
            CoopMapDoor nearest = null;
            float best = float.MaxValue;
            foreach (CoopMapDoor door in coopDoors)
            {
                if (!door.ForSale || CoopRules.IsDoorOpen(OpenDoors, door.id) || !NearDoor(door, me.transform.position, 0f)) continue;
                float distance = door.bounds.SqrDistance(me.transform.position);
                if (distance < best)
                {
                    best = distance;
                    nearest = door;
                }
            }
            if (nearest != null)
            {
                int scrap = LocalScrap;
                if (scrap >= nearest.cost)
                {
                    promptDoor = nearest;
                    text = $"{InteractKey()}  UNLOCK {nearest.name}  ·  {nearest.cost} SCRAP";
                }
                else text = $"{nearest.name}  ·  {nearest.cost} SCRAP NEEDED  ({scrap})";
            }
        }
        if (text == null && able && HasWorkshop && OutbreakPhase == CoopPhase.Preparing && AtWorkshop(Runner.LocalPlayer, 0f))
        {
            text = LocalUpgradeAvailable ? $"{InteractKey()}  WORKSHOP  ·  CHOOSE UPGRADE"
                : Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) && stats.UpgradeWave == OutbreakWave + 1 ? "WORKSHOP  ·  UPGRADE TAKEN THIS PREPARATION"
                : "WORKSHOP  ·  NOT ENOUGH SCRAP";
        }
        if (text == null && able && HasWorkshop && OutbreakPhase == CoopPhase.WaveActive && AtWorkshop(Runner.LocalPlayer, 0f))
            text = "WORKSHOP  ·  OPENS BETWEEN WAVES";
        SetCoopPrompt(text);
        if (promptDoor != null && !MenuDialog.IsOpen && GameInput.Pressed(GameInput.Ready)) RPC_OpenDoor((byte)promptDoor.id);
    }

    private static string InteractKey() => TouchControls.UsingTouch ? "MENU:"
        : "[" + GameInput.BindingText(GameInput.Ready, GameInput.KeyboardBindingIndex(GameInput.Ready)) + "]";

    // The pause menu's door button (touch players have no Ready key)
    public string LocalDoorLabel => promptDoor != null ? $"UNLOCK {promptDoor.name}  ·  {promptDoor.cost} SCRAP" : null;

    public void UnlockPromptDoor()
    {
        if (promptDoor != null && Object != null && Object.IsValid) RPC_OpenDoor((byte)promptDoor.id);
    }

    private void SetCoopPrompt(string text)
    {
        if (coopPrompt == null)
        {
            if (text == null || coopHudLayer == null) return;
            coopPrompt = UITheme.CreateHudLabel(coopHudLayer, "Prompt", "", UITheme.HudCaptionSize + 4, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(coopPrompt, UITheme.FontRole.Data);
            UITheme.Place(coopPrompt.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 230f), new Vector2(720f, 34f));
            UITheme.AddCombatOutline(coopPrompt);
        }
        bool show = text != null;
        if (coopPrompt.gameObject.activeSelf != show) coopPrompt.gameObject.SetActive(show);
        if (show && coopPrompt.text != text) coopPrompt.text = text;
    }
}
