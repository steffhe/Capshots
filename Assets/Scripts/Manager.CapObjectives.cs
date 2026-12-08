using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.AI;

// PvP only. The host owns the objective state and scores. Views derive from replicated state,
// so joining in progress never requires replaying an RPC history.
public partial class Manager
{
    public bool IsGoldenCap => mode == MatchMode.GoldenCap;
    public bool IsCapHeist => mode == MatchMode.CapHeist;
    public bool IsObjectiveCapMode => IsGoldenCap || IsCapHeist;
    [Networked] private NetworkBool CapObjectivesReady { get; set; }
    [Networked, Capacity(2)] private NetworkArray<Vector3> ObjectiveHomes => default;
    [Networked, Capacity(2)] private NetworkArray<Vector3> ObjectivePositions => default;
    [Networked, Capacity(2)] private NetworkArray<int> ObjectiveCarriers => default;
    [Networked, Capacity(2)] private NetworkArray<int> ObjectiveReturnTicks => default;
    [Networked, Capacity(2)] private NetworkArray<int> HeistScores => default;
    private TickTimer goldenPointTimer;
    private TickTimer nextObjectiveSetup;
    private TickTimer objectiveSetupTimeout;
    private Vector3[] migratedCapDrops;
    private float[] migratedCapSeconds;
    private bool objectiveFallback;
    private const byte TakenObjective = 0, DroppedObjective = 1, ReturnedObjective = 2, CapturedObjective = 3;
    private const int HeistCaptureXp = 100, HeistReturnXp = 25;
    private int objectiveDefenseKiller = -1, objectiveDefenseVictim = -1;
    private readonly CapPickup[] objectivePickups = new CapPickup[2];
    private readonly PlayerCap[] objectiveCarriedViews = new PlayerCap[2];
    private readonly ObjectiveHudMarker[] objectiveMarkers = new ObjectiveHudMarker[4];
    private readonly HeistBaseView[] heistBases = new HeistBaseView[2];
    private RectTransform objectiveHudLayer, carrierStatus;
    private Image carrierIcon, carrierAccent, carrierPulseFill;
    private float carrierAcquiredAt = -10f;
    private bool carrierWasHeld;
    private readonly Vector3[] objectiveHudCorners = new Vector3[4];
    private readonly List<Rect> objectiveHudExclusions = new List<Rect>(8);
    private Text carrierTitle, carrierDetail;
    // NavMeshPath allocates Unity native state: create only on the host, after Awake.
    private NavMeshPath objectivePath;
    private readonly Vector3[] objectiveViewPositions = new Vector3[2];
    private readonly Color[] objectiveViewColors = new Color[2];
    private Vector3 goldenLaunchFrom, goldenLaunchLanding;
    private int goldenLaunchReturnTick;
    private float goldenLaunchReceived = -10f;
    private int ObjectiveCount => IsGoldenCap ? 1 : 2;

    private int HeistScore(int team) => Object != null && Object.IsValid && team >= 0 && team < 2 ? HeistScores[team] : 0;
    public bool IsGoldenCarrier(int actor) => IsGoldenCap && actor >= 0 && Object != null && Object.IsValid &&
        CapObjectivesReady && ObjectiveCarriers[0] == actor + 1;

    public bool IsCapObjectiveCarrier(int actor)
    {
        if (!IsObjectiveCapMode || actor < 0 || Object == null || !Object.IsValid || !CapObjectivesReady) return false;
        for (int i = 0; i < ObjectiveCount; i++) if (ObjectiveCarriers[i] == actor + 1) return true;
        return false;
    }

    private Player ObjectivePlayer(int encoded)
    {
        if (encoded <= 0) return null;
        foreach (Player p in Player.All)
            if (p != null && p.ActorId + 1 == encoded && !p.IsDead && !p.IsDowned) return p;
        return null;
    }

    private bool ObjectiveHome(int i) => ObjectiveCarriers[i] == 0 && ObjectiveReturnTicks[i] == 0;
    private Vector3 ObjectiveAt(int i)
    {
        Player carrier = ObjectivePlayer(ObjectiveCarriers[i]);
        return carrier != null ? carrier.transform.position : ObjectivePositions[i];
    }

    // Spawn anchors are drone centres (feet one metre lower). Marker anchors can be on the floor.
    // Search horizontally on the reference deck and require standing clearance and a real NavMesh path.
    private bool TryObjectiveFloor(Vector3 expectedFloor, out Vector3 floor, bool requireNavigation = true)
    {
        floor = expectedFloor;
        foreach (Vector3 offset in DominationRules.SearchOffsets(1.25f, 3))
        {
            Vector3 expected = expectedFloor + offset;
            if (!Physics.Raycast(expected + Vector3.up * 0.65f, Vector3.down, out RaycastHit hit, 1.35f,
                Player.WorldMask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.85f ||
                !CapObjectiveRules.SameDeck(expectedFloor.y, hit.point.y) || hit.point.y <= killHeight + 2f) continue;
            Vector3 snapped = hit.point;
            if (requireNavigation && !BotNavigation.SnapOnDeck(hit.point, 0.8f, CapObjectiveRules.DeckTolerance, out snapped)) continue;
            if (!Physics.Raycast(snapped + Vector3.up * 0.45f, Vector3.down, out hit, 0.9f, Player.WorldMask, QueryTriggerInteraction.Ignore) ||
                !CapObjectiveRules.SameDeck(expectedFloor.y, hit.point.y)) continue;
            if (Physics.CheckCapsule(hit.point + Vector3.up * 0.55f, hit.point + Vector3.up * 1.5f, 0.46f,
                Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            floor = snapped;
            return true;
        }
        return false;
    }

    private bool InitializeCapObjectives()
    {
        if (!BotNavigation.Ready) return false;
        if (objectivePath == null) objectivePath = new NavMeshPath();
        var candidates = new List<Vector3>();
        if (spawnPoints != null)
            foreach (Transform spawn in spawnPoints)
                if (spawn != null && TryObjectiveFloor(spawn.position - Vector3.up, out Vector3 floor) &&
                    !candidates.Exists(p => (p - floor).sqrMagnitude < 1f)) candidates.Add(floor);
        if (candidates.Count == 0) return false;

        // Select the largest mutually reachable spawn component, excluding decorative roofs, isolated
        // platforms and geometry outside the playable decks. Base pairs must have a complete path.
        var connected = new List<Vector3>();
        foreach (Vector3 seed in candidates)
        {
            var component = new List<Vector3>();
            foreach (Vector3 candidate in candidates)
                if (BotNavigation.ConnectedOnMesh(seed, candidate, objectivePath)) component.Add(candidate);
            if (component.Count > connected.Count) connected = component;
        }
        if (connected.Count == 0) return false;
        if (!DominationRules.FarthestPair(connected, out int first, out int second))
        {
            if (IsCapHeist) return false;
            first = second = 0;
        }
        Vector3 a = connected[first], b = connected[second], middle = (a + b) * 0.5f;
        Vector3 seedFloor = a;
        // Separate Heist bases from Domination's lateral A/C points; these preferred anchors
        // use the actual playable floor of each map. Every anchor still has to pass the path test.
        bool authored = TryAuthoredCapSites(seedFloor, out Vector3 authoredA, out Vector3 authoredMiddle, out Vector3 authoredB);
        if (authored) { a = authoredA; b = authoredB; middle = authoredMiddle; }
        foreach (ObjectiveMarker marker in FindObjectsByType<ObjectiveMarker>(FindObjectsSortMode.None))
        {
            if (!TryObjectiveFloor(marker.transform.position, out Vector3 floor) ||
                !BotNavigation.ConnectedOnMesh(seedFloor, floor, objectivePath)) continue;
            if (marker.label == "B" && !authored) middle = floor;
            else if (!authored && marker.label == "A") a = floor;
            else if (!authored && marker.label == "C") b = floor;
        }
        if (IsGoldenCap)
        {
            if (!TryObjectiveFloor(middle, out Vector3 centre) || !BotNavigation.ConnectedOnMesh(seedFloor, centre, objectivePath))
            {
                centre = connected[0];
                foreach (Vector3 spawn in connected)
                    if ((spawn - middle).sqrMagnitude < (centre - middle).sqrMagnitude) centre = spawn;
            }
            ObjectiveHomes.Set(0, centre + Vector3.up * 0.4f);
        }
        else
        {
            if ((a - b).sqrMagnitude < 36f || !BotNavigation.ConnectedOnMesh(a, b, objectivePath))
            { a = connected[first]; b = connected[second]; }
            if ((a - b).sqrMagnitude < 36f) return false;
            ObjectiveHomes.Set(0, a + Vector3.up * 0.4f);
            ObjectiveHomes.Set(1, b + Vector3.up * 0.4f);
        }
        CompleteObjectiveSetup();
        return true;
    }

    private bool TryAuthoredCapSites(Vector3 seed, out Vector3 a, out Vector3 middle, out Vector3 b)
    {
        a = middle = b = seed;
        Vector3 rawA, rawB, rawMiddle;
        switch (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
        {
            case "Office":
                rawA = new Vector3(-43.32f, .2f, -34.2f); rawB = new Vector3(37.48f, .2f, 29.8f); rawMiddle = new Vector3(6.28f, .2f, -3.96f); break;
            case "Downtown":
                rawA = new Vector3(-1f, .1f, -12f); rawB = new Vector3(-1f, .1f, 62f); rawMiddle = new Vector3(-1f, .1f, 30f); break;
            case "Prototype":
                rawA = new Vector3(-6f, .2f, -27.5f); rawB = new Vector3(6f, .2f, 27.5f); rawMiddle = new Vector3(0f, .2f, 0f); break;
            case "Map 2":
                rawA = new Vector3(-46.3f, -39.310703f, -24.9f); rawB = new Vector3(2.3f, -39f, 26.22f); rawMiddle = new Vector3(-16.165f, -39.310703f, -1.1f); break;
            case "Test Site 07":
                rawA = new Vector3(60f, .1f, 10f); rawB = new Vector3(60f, .1f, 80f); rawMiddle = new Vector3(60f, .15f, 45f); break;
            default: return false;
        }
        if (!TryObjectiveFloor(rawA, out a) || !TryObjectiveFloor(rawB, out b) ||
            !BotNavigation.ConnectedOnMesh(seed, a, objectivePath) || !BotNavigation.ConnectedOnMesh(seed, b, objectivePath) ||
            !BotNavigation.ConnectedOnMesh(a, b, objectivePath)) return false;
        if (!TryObjectiveFloor(rawMiddle, out middle) || !BotNavigation.ConnectedOnMesh(seed, middle, objectivePath)) middle = (a + b) * .5f;
        return (a - b).sqrMagnitude >= 36f;
    }

    // If the mesh is unavailable, use only the map's original, physically clear spawn decks.
    // Do not search roofs or accept arbitrary ray hits. A broken mesh must not stall the whole match.
    private bool InitializeObjectiveFallback()
    {
        var safe = new List<Vector3>();
        if (spawnPoints != null)
            foreach (Transform spawn in spawnPoints)
                if (spawn != null && TryObjectiveFloor(spawn.position - Vector3.up, out Vector3 floor, false) &&
                    !safe.Exists(p => (p - floor).sqrMagnitude < 1f)) safe.Add(floor);
        if (safe.Count == 0) return false;
        int a = 0, b = 0;
        float best = 0f;
        for (int i = 0; i < safe.Count; i++)
            for (int j = i + 1; j < safe.Count; j++)
            {
                if (!CapObjectiveRules.SameDeck(safe[i].y, safe[j].y)) continue;
                float d = (safe[i] - safe[j]).sqrMagnitude;
                if (d > best) { best = d; a = i; b = j; }
            }
        if (IsCapHeist && best < 36f) return false;
        if (IsGoldenCap)
        {
            Vector3 centre = (safe[a] + safe[b]) * .5f, selected = safe[a];
            foreach (Vector3 candidate in safe)
                if (CapObjectiveRules.SameDeck(candidate.y, centre.y) && (candidate - centre).sqrMagnitude < (selected - centre).sqrMagnitude) selected = candidate;
            ObjectiveHomes.Set(0, selected + Vector3.up * .4f);
        }
        else
        {
            ObjectiveHomes.Set(0, safe[a] + Vector3.up * .4f);
            ObjectiveHomes.Set(1, safe[b] + Vector3.up * .4f);
        }
        objectiveFallback = true;
        Debug.LogWarning("Cap objectives: navigation validation failed; using clear original spawn decks.");
        CompleteObjectiveSetup();
        return true;
    }

    private void CompleteObjectiveSetup()
    {
        for (int i = 0; i<ObjectiveCount; i++)
        {
            ReturnObjective(i);
            if (migratedCapDrops == null || migratedCapSeconds == null || i >= migratedCapDrops.Length || i >= migratedCapSeconds.Length || migratedCapSeconds[i] <= 0f) continue;
            if (!BotNavigation.Ready || objectiveFallback || !TryObjectiveFloor(migratedCapDrops[i] - Vector3.up * .4f, out Vector3 floor) ||
                !BotNavigation.ConnectedOnMesh(ObjectiveHomes[i] - Vector3.up * .4f, floor, objectivePath)) continue;
            ObjectivePositions.Set(i, floor + Vector3.up * .4f);
            ObjectiveReturnTicks.Set(i, Runner.Tick.Raw + Mathf.CeilToInt(Mathf.Min(CapObjectiveRules.ReturnSeconds, migratedCapSeconds[i]) / Runner.DeltaTime));
        }
        migratedCapDrops = null; migratedCapSeconds = null;
        CapObjectivesReady = true;
    }

    internal bool TryGoldenReplayDrop(out Vector3 landing)
    {
        landing = IsGoldenCap && CapObjectivesReady ? ObjectivePositions[0] : Vector3.zero;
        return IsGoldenCap && CapObjectivesReady && ObjectiveCarriers[0] == 0 && ObjectiveReturnTicks[0] != 0;
    }

    private void ReturnObjective(int i)
    {
        ObjectiveCarriers.Set(i, 0);
        ObjectivePositions.Set(i, ObjectiveHomes[i]);
        ObjectiveReturnTicks.Set(i, 0);
        if (IsGoldenCap) goldenPointTimer = TickTimer.None;
    }

    private void TakeObjective(int i, Player player)
    {
        ObjectiveCarriers.Set(i, player.ActorId + 1);
        ObjectivePositions.Set(i, player.transform.position);
        ObjectiveReturnTicks.Set(i, 0);
        if (IsGoldenCap) goldenPointTimer = TickTimer.CreateFromSeconds(Runner, 1f);
        RPC_ObjectiveEvent(i, TakenObjective, player.ActorId);
    }

    internal void ObjectiveCarrierKilled(PlayerRef victim, PlayerRef killer, string weapon, Vector3 ground, Vector3? capFrom = null, bool headshot = false)
    {
        if (!IsObjectiveCapMode || !HasStateAuthority || !CapObjectivesReady || State != GameState.Playing) return;
        for (int i = 0; i < ObjectiveCount; i++)
        {
            if (ObjectiveCarriers[i] != victim.PlayerId + 1) continue;
            if (killer.IsRealPlayer && killer != victim && AreEnemies(killer.PlayerId, victim.PlayerId))
            {
                objectiveDefenseKiller = killer.PlayerId;
                objectiveDefenseVictim = victim.PlayerId;
            }
            Player snatcher = IsGoldenCap && weapon == SnatchWeaponName && killer.IsRealPlayer && killer != victim
                ? ObjectivePlayer(killer.PlayerId + 1) : null;
            if (snatcher != null && !snatcher.IsProtected)
            {
                TakeObjective(i, snatcher);
                continue;
            }
            if (ground.y <= killHeight + 2f ||
                !Physics.Raycast(ground + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 2f, Player.WorldMask, QueryTriggerInteraction.Ignore))
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, -1);
                continue;
            }
            if (objectiveFallback || !BotNavigation.SnapOnDeck(hit.point, 0.8f, CapObjectiveRules.DeckTolerance, out Vector3 snapped) ||
                !BotNavigation.ConnectedOnMesh(ObjectiveHomes[i] - Vector3.up * 0.4f, snapped, objectivePath))
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, -1);
                continue;
            }
            ObjectiveCarriers.Set(i, 0);
            ObjectivePositions.Set(i, snapped + Vector3.up * 0.4f);
            ObjectiveReturnTicks.Set(i, Runner.Tick.Raw + Mathf.CeilToInt(CapObjectiveRules.ReturnSeconds / Runner.DeltaTime));
            goldenPointTimer = TickTimer.None;
            RPC_ObjectiveEvent(i, DroppedObjective, victim.PlayerId);
            if (IsGoldenCap && capFrom.HasValue)
                RPC_GoldenCapFlight(capFrom.Value, ObjectivePositions[i], ObjectiveReturnTicks[i], headshot);
        }
    }

    // Cosmetic event only; replicated state still decides the drop, pickup and return.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GoldenCapFlight(Vector3 from, Vector3 landing, int returnTick, bool headshot)
    {
        goldenLaunchFrom = from;
        goldenLaunchLanding = landing;
        goldenLaunchReturnTick = returnTick;
        goldenLaunchReceived = Time.time;
        // Headshots already emit the regular burst from the ragdoll.
        if (!headshot && !objectiveReplayActive && replayView == null)
            CapshotBurst.Spawn(from, (landing - from).normalized, ObjectiveColor(0));
    }

    private bool ObjectiveReach(Player p, Vector3 at, float radius)
    {
        Vector3 feet = p.transform.position + Vector3.up * p.bodyBottom;
        return CapObjectiveRules.SameDeck(feet.y, at.y - .4f) &&
            new Vector2(feet.x - at.x, feet.z - at.z).sqrMagnitude <= radius * radius &&
            !Physics.Linecast(p.transform.position, at, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private void TickCapObjectives()
    {
        if (!IsObjectiveCapMode || InRange || !Runner.IsForward || (State != GameState.Playing && State != GameState.Starting && State != GameState.Deploying)) return;
        if (!CapObjectivesReady)
        {
            if (!objectiveSetupTimeout.IsRunning) objectiveSetupTimeout = TickTimer.CreateFromSeconds(Runner, 8f);
            if (!nextObjectiveSetup.ExpiredOrNotRunning(Runner)) return;
            nextObjectiveSetup = TickTimer.CreateFromSeconds(Runner, 1f);
            if (!InitializeCapObjectives())
            {
                if (!objectiveSetupTimeout.Expired(Runner)) return;
                if (!InitializeObjectiveFallback())
                {
                    if (State != GameState.Playing) return;
                    Debug.LogError("Cap objectives: no safe spawn-deck placement; ending invalid round.");
                    EndMatch();
                    return;
                }
            }
        }
        // Placement can complete during deployment so the first scored respawns already know their base.
        if (State != GameState.Playing) return;
        for (int i = 0; i < ObjectiveCount && State == GameState.Playing; i++)
        {
            int encoded = ObjectiveCarriers[i];
            if (encoded != 0)
            {
                Player carrier = ObjectivePlayer(encoded);
                // A dead body still present is processed by FinishDeath on the following tick.
                if (carrier == null)
                {
                    bool dying = false;
                    foreach (Player p in Player.All) if (p != null && p.ActorId + 1 == encoded && p.IsDead) { dying = true; break; }
                    if (!dying) { ReturnObjective(i); RPC_ObjectiveEvent(i, ReturnedObjective, -1); }
                    continue;
                }
                if (IsGoldenCap)
                {
                    if (goldenPointTimer.Expired(Runner))
                    {
                        RememberObjectiveHighlight(HighlightKind.GoldenHold, carrier, carrier.transform.position, -1);
                        ChangeStats(carrier.Owner, 1, 0);
                        goldenPointTimer = TickTimer.CreateFromSeconds(Runner, 1f);
                        ScoreCheck();
                    }
                }
                else
                {
                    int team = GetTeam(carrier.ActorId);
                    if (team < 0 || team == i) { ReturnObjective(i); RPC_ObjectiveEvent(i, ReturnedObjective, -1); continue; }
                    if (CapObjectiveRules.CanCapture(team, i, ObjectiveHome(team), ObjectiveReach(carrier, ObjectiveHomes[team], CapObjectiveRules.CaptureRadius)))
                    {
                        RememberObjectiveHighlight(HighlightKind.HeistCapture, carrier, ObjectiveHomes[team], team);
                        ChangeStats(carrier.Owner, 1, 0);
                        HeistScores.Set(team, HeistScores[team] + 1);
                        RPC_ObjectiveEvent(i, CapturedObjective, carrier.ActorId);
                        ReturnObjective(i);
                        ScoreCheck();
                    }
                }
                continue;
            }
            int deadline = ObjectiveReturnTicks[i];
            if (deadline != 0 && Runner.Tick.Raw >= deadline)
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, -1);
                continue;
            }
            Player best = null;
            float distance = float.MaxValue;
            foreach (Player p in Player.All)
            {
                if (p == null || p.IsDead || p.IsDowned || p.IsProtected || p.ActorId < 0) continue;
                int team = GetTeam(p.ActorId);
                if (!CapObjectiveRules.CanTake(i, team, IsGoldenCap, ObjectiveHome(i)) &&
                    !CapObjectiveRules.CanReturn(i, team, ObjectiveHome(i))) continue;
                if (!ObjectiveReach(p, ObjectivePositions[i], CapObjectiveRules.PickupRadius)) continue;
                float d = (p.transform.position - ObjectivePositions[i]).sqrMagnitude;
                if (d < distance || (d == distance && best != null && p.ActorId < best.ActorId))
                {
                    best = p;
                    distance = d;
                }
            }
            if (best == null) continue;
            if (IsCapHeist && GetTeam(best.ActorId) == i)
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, best.ActorId);
            }
            else TakeObjective(i, best);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ObjectiveEvent(int index, byte action, int actor)
    {
        string name = actor >= 0 ? ChatUI.Escape(GetPlayerName(actor)) : "";
        string objective = ObjectiveName(index);
        string message = action == TakenObjective ? $"{name} TOOK THE {objective}"
            : action == DroppedObjective ? $"{objective} DROPPED"
            : action == CapturedObjective ? $"{name} CAPTURED THE {objective}"
            : actor >= 0 ? $"{name} RETURNED THE {objective}" : $"{objective} RETURNED HOME";
        FeedbackUI.AddKillFeedNote(message);
        if (IsCapHeist && action == CapturedObjective && heistBases[1 - index] != null) heistBases[1 - index].Pulse();
        if (actor >= 0 && (action == TakenObjective || action == CapturedObjective || action == ReturnedObjective))
            foreach (Player p in Player.All)
                if (p != null && p.Object != null && p.Object.IsValid && !p.IsDead && p.ActorId == actor)
                    p.CapAcquired(action == CapturedObjective || IsGoldenCap);
        if (actor != LocalActor) return;
        if (action == TakenObjective)
        {
            FeedbackUI.Pickup();
            // The persistent possession card provides the acquisition animation itself.
            carrierAcquiredAt = Time.unscaledTime;
        }
        else if (IsCapHeist && action == ReturnedObjective)
        {
            AwardXp(HeistReturnXp, "CAP RECOVERED", showAwardPopup: false);
            FeedbackUI.Objective("CAP RECOVERED", $"+{HeistReturnXp} XP", "YOUR CAP IS HOME", UITheme.HudAccent, UITheme.ShieldIcon);
        }
        else if (action == CapturedObjective)
        {
            AwardXp(HeistCaptureXp, "CAP CAPTURED", showAwardPopup: false);
            FeedbackUI.Objective("CAP CAPTURED", "+1", $"TEAM SCORE  ·  +{HeistCaptureXp} XP", UITheme.HudAccent, UITheme.ObjectiveBaseIcon);
        }
    }

    private bool ConsumeObjectiveDefense(int killer, int victim)
    {
        bool stoppedCarrier = objectiveDefenseKiller == killer && objectiveDefenseVictim == victim;
        if (stoppedCarrier) objectiveDefenseKiller = objectiveDefenseVictim = -1;
        if (!IsDomination) return stoppedCarrier;
        int team = GetTeam(killer);
        if (team < 0) return stoppedCarrier;
        foreach (Player p in Player.All)
            if (p != null && p.ActorId == killer && !p.IsDead)
                for (int i = 0; i < points.Count; i++)
                    if (PointOwner(i) == team && OnPoint(i, p.transform.position)) return true;
        return stoppedCarrier;
    }

    // Bots use the same objectives as players, rather than a separate scoring system.
    public bool TryCapObjectiveGoal(Player player, out Vector3 goal)
    {
        goal = Vector3.zero;
        if (!IsObjectiveCapMode || !CapObjectivesReady || player == null || State != GameState.Playing) return false;
        if (IsGoldenCap)
        {
            if (IsGoldenCarrier(player.ActorId))
            {
                Player nearest = null;
                float distance = float.MaxValue;
                foreach (Player enemy in Player.All)
                {
                    if (enemy == null || enemy == player || enemy.IsDead) continue;
                    float d = (enemy.transform.position - player.transform.position).sqrMagnitude;
                    if (d < distance) { nearest = enemy; distance = d; }
                }
                if (nearest == null || spawnPoints == null) return false;
                float best = float.MinValue;
                foreach (Transform spawn in spawnPoints)
                {
                    if (spawn == null) continue;
                    float score = (spawn.position - nearest.transform.position).sqrMagnitude - 0.4f * (spawn.position - player.transform.position).sqrMagnitude;
                    if (score > best) { best = score; goal = spawn.position; }
                }
                return best > float.MinValue;
            }
            goal = ObjectiveAt(0);
            return true;
        }
        int team = GetTeam(player.ActorId);
        if (team < 0 || team > 1) return false;
        if (ObjectiveCarriers[1 - team] == player.ActorId + 1)
            goal = ObjectiveHome(team) ? ObjectiveHomes[team] : ObjectiveAt(team);
        else if (!ObjectiveHome(team)) goal = ObjectiveAt(team);
        else if (ObjectiveCarriers[1 - team] != 0)
        {
            Player carrier = ObjectivePlayer(ObjectiveCarriers[1 - team]);
            goal = carrier != null ? Vector3.Lerp(carrier.transform.position, ObjectiveHomes[team], 0.35f) : ObjectiveAt(1 - team);
        }
        else goal = ObjectiveAt(1 - team);
        return true;
    }

    private Color ObjectiveColor(int i) => IsGoldenCap ? new Color(1f, 0.76f, 0.24f) : TeamColors[i];
    private string ObjectiveName(int i) => IsGoldenCap ? "GOLDEN CAP" : TeamNames[i] + " CAP";

    private void UpdateCapObjectiveView()
    {
        if (!IsObjectiveCapMode || Object == null || !Object.IsValid || !CapObjectivesReady) return;
        for (int i = 0; i < ObjectiveCount; i++)
        {
            if (IsCapHeist)
            {
                if (heistBases[i] == null) heistBases[i] = HeistBaseView.Create(transform, ObjectiveHomes[i] - Vector3.up * 0.4f, TeamColors[i]);
                heistBases[i].gameObject.SetActive(!objectiveReplayActive && replayView == null);
                heistBases[i].Show(TeamColors[i], ObjectiveHome(i), HeistScores[i]);
            }
            if (objectiveReplayActive || replayView != null)
            {
                if (objectivePickups[i] != null) objectivePickups[i].gameObject.SetActive(false);
                if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                continue;
            }
            if (objectivePickups[i] != null) objectivePickups[i].gameObject.SetActive(true);
            bool carried = ObjectiveCarriers[i] != 0;
            Color color = ObjectiveColor(i);
            if (carried)
            {
                if (objectivePickups[i] != null) Destroy(objectivePickups[i].gameObject);
                if (!IsCapHeist) continue; // the Golden Cap is worn on the carrier's actual head
                Player carrier = ObjectivePlayer(ObjectiveCarriers[i]);
                if (carrier == null || carrier == Player.Local)
                {
                    if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                    continue;
                }
                if (objectiveCarriedViews[i] == null)
                {
                    GameObject anchor = new GameObject("Carried team cap");
                    anchor.transform.SetParent(transform, false);
                    objectiveCarriedViews[i] = PlayerCap.Attach(anchor.transform, color, false, Hats.Cap);
                }
                PlayerCap view = objectiveCarriedViews[i];
                view.gameObject.SetActive(true);
                if (objectiveViewColors[i] != color)
                {
                    view.SetColor(color);
                    objectiveViewColors[i] = color;
                }
                view.transform.position = carrier.transform.position + Vector3.up * 2f;
                view.transform.rotation = Quaternion.Euler(0f, carrier.transform.eulerAngles.y, 0f);
            }
            else
            {
                if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                Vector3 at = ObjectivePositions[i];
                bool launch = IsGoldenCap && !ObjectiveHome(i) && goldenLaunchReturnTick == ObjectiveReturnTicks[i] &&
                    goldenLaunchLanding == at && Time.time - goldenLaunchReceived < 0.75f;
                if (launch || objectivePickups[i] == null || objectiveViewPositions[i] != at || objectiveViewColors[i] != color)
                {
                    if (objectivePickups[i] != null) Destroy(objectivePickups[i].gameObject);
                    objectivePickups[i] = CapPickup.Create(-100 - i, at, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap, color, float.PositiveInfinity, false, launch ? goldenLaunchFrom : at, stationary: !launch);
                    if (launch) goldenLaunchReceived = -10f;
                    objectivePickups[i].transform.SetParent(transform, true);
                    objectiveViewPositions[i] = at;
                    objectiveViewColors[i] = color;
                }
            }
        }
    }

    private sealed class ObjectiveHudMarker
    {
        public RectTransform Root;
        public Image Accent, Icon, Arrow, Fill;
        public Text Title, Detail;
        public bool Compact;
        public Vector2 Desired, Half, Smoothed;
        public bool Positioned;
        public bool Visible;
        // What the title and detail last showed, so their strings are only rebuilt when it changes
        public int TextKey = int.MinValue;
    }

    private ObjectiveHudMarker BuildObjectiveMarker(int i)
    {
        if (objectiveHudLayer == null)
        {
            objectiveHudLayer = UITheme.NewRect("Cap objectives", Hud.transform);
            UITheme.Stretch(objectiveHudLayer);
            UITheme.IsolateCanvas(objectiveHudLayer);
        }
        var marker = new ObjectiveHudMarker();
        marker.Root = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Objective " + i, objectiveHudLayer, UITheme.HudAccent)).rectTransform;
        UITheme.Place(marker.Root, new Vector2(.5f, .5f), Vector2.zero, new Vector2(166f, 54f));
        marker.Accent = marker.Root.Find("Accent").GetComponent<Image>();
        marker.Icon = UITheme.NewImage("Icon", marker.Root, Color.white, 0f);
        UITheme.Place(marker.Icon.rectTransform, new Vector2(0f, .5f), new Vector2(12f, 0f), new Vector2(27f, 27f));
        marker.Icon.preserveAspect = true;
        marker.Title = UITheme.CreateHudLabel(marker.Root, "Title", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleLeft);
        UITheme.Place(marker.Title.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -9f), new Vector2(112f, 18f));
        UITheme.SetFont(marker.Title, UITheme.FontRole.Data);
        marker.Detail = UITheme.CreateHudLabel(marker.Root, "Detail", "", UITheme.HudCaptionSize - 2, UITheme.HudMuted, TextAnchor.MiddleLeft);
        UITheme.Place(marker.Detail.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -28f), new Vector2(112f, 18f));
        UITheme.SetFont(marker.Detail, UITheme.FontRole.Data);
        Image track = UITheme.NewImage("Return track", marker.Root, UITheme.HudTrack, 1f);
        UITheme.Place(track.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 4f), new Vector2(144f, 3f));
        marker.Fill = UITheme.NewImage("Return fill", track.transform, Color.white, 1f);
        UITheme.Stretch(marker.Fill.rectTransform);
        marker.Fill.type = Image.Type.Filled;
        marker.Fill.fillMethod = Image.FillMethod.Horizontal;
        marker.Arrow = UITheme.NewImage("Direction", marker.Root, Color.white, 0f);
        marker.Arrow.sprite = ArrowSprite();
        UITheme.Place(marker.Arrow.rectTransform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(16f, 16f));
        return marker;
    }

    private void UpdateCarrierStatus(bool held, int team)
    {
        if (carrierStatus == null)
        {
            carrierStatus = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Objective possession", objectiveHudLayer, UITheme.HudAccent)).rectTransform;
            UITheme.Place(carrierStatus, new Vector2(.5f, .5f), new Vector2(0f, -UITheme.AnnounceSecondRow), new Vector2(292f, 62f));
            carrierStatus.pivot = new Vector2(.5f, 1f);
            carrierAccent = carrierStatus.Find("Accent").GetComponent<Image>();
            carrierIcon = UITheme.NewImage("Icon", carrierStatus, Color.white, 0f);
            UITheme.Place(carrierIcon.rectTransform, new Vector2(0f, .5f), new Vector2(15f, 0f), new Vector2(34f, 34f));
            carrierIcon.preserveAspect = true;
            carrierTitle = UITheme.CreateHudLabel(carrierStatus,"Title","", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleLeft);
            UITheme.SetFont(carrierTitle, UITheme.FontRole.Data);
            UITheme.Place(carrierTitle.rectTransform, new Vector2(0f, 1f), new Vector2(60f, -10f), new Vector2(222f, 22f));
            carrierDetail = UITheme.CreateHudLabel(carrierStatus,"Instruction","", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
            UITheme.Place(carrierDetail.rectTransform, new Vector2(0f, 1f), new Vector2(60f, -34f), new Vector2(222f, 20f));
            var track = UITheme.NewImage("Scoring track", carrierStatus, UITheme.HudTrack, 1f);
            UITheme.Place(track.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 4f), new Vector2(270f, 3f));
            carrierPulseFill = UITheme.NewImage("Scoring pulse", track.transform, Color.white, 0f);
            UITheme.Stretch(carrierPulseFill.rectTransform);
            carrierPulseFill.type = Image.Type.Filled;
            carrierPulseFill.fillMethod = Image.FillMethod.Horizontal;
        }
        carrierStatus.gameObject.SetActive(held);
        if (!held) { carrierWasHeld = false; return; }
        if (!carrierWasHeld) carrierAcquiredAt = Time.unscaledTime;
        carrierWasHeld = true;
        float age = Time.unscaledTime - carrierAcquiredAt;
        bool acquiring = age < 1.2f;
        carrierStatus.localScale = Vector3.one * (HudFeedback.DecorativeMotion ? 1f + .075f * Mathf.Max(0f, 1f - age / .25f) : 1f);
        bool blocked = IsCapHeist && !ObjectiveHome(team);
        Color color = IsGoldenCap ? ObjectiveColor(0) : blocked ? UITheme.Danger : TeamColors[team];
        carrierIcon.sprite = IsGoldenCap ? UITheme.ObjectiveCapIcon : blocked ? UITheme.ShieldIcon : UITheme.ObjectiveBaseIcon;
        carrierAccent.color = carrierIcon.color = color;
        carrierTitle.text = IsGoldenCap ? (acquiring ? "GOLDEN CAP ACQUIRED" : "GOLDEN CAP HELD") : "ENEMY CAP STOLEN";
        carrierPulseFill.transform.parent.gameObject.SetActive(IsGoldenCap);
        // The host owns the score; this is a decorative one-second cadence, not a scoring timer.
        carrierPulseFill.color = color;
        carrierPulseFill.fillAmount = Mathf.Repeat(Mathf.Max(0f, age), 1f);
        carrierDetail.text = IsGoldenCap ? "STAY ALIVE  ·  +1 POINT / SEC" : blocked ? "RECOVER YOUR CAP TO SCORE" : "RETURN TO YOUR BASE";
    }

    private void UpdateCapObjectiveMarkers()
    {
        Player local = Player.Local;
        if (Hud == null || !Hud.activeInHierarchy || objectiveReplayActive || replayView != null || local == null || local.normalCam == null || local.IsDead)
        {
            if (objectiveHudLayer != null) objectiveHudLayer.gameObject.SetActive(false);
            carrierWasHeld = false;
            foreach (var marker in objectiveMarkers) if (marker != null) marker.Positioned = false;
            foreach (Text label in capScoreLabels) if (label != null) label.transform.parent.gameObject.SetActive(false);
            return;
        }
        if (objectiveHudLayer != null) objectiveHudLayer.gameObject.SetActive(true);
        RectTransform hud = (RectTransform)Hud.transform;
        int team = GetTeam(local.ActorId);
        bool returning = IsCapHeist && team >= 0 && team <= 1 && ObjectiveCarriers[1 - team] == local.ActorId + 1;
        bool holding = IsGoldenCap ? IsGoldenCarrier(local.ActorId) : returning;
        // Ensure the objective layer exists even when no marker is visible.
        if (objectiveHudLayer == null) objectiveMarkers[0] = BuildObjectiveMarker(0);
        UpdateCarrierStatus(holding, team);
        GatherObjectiveHudExclusions(hud);
        for (int i = 0; i < ObjectiveCount + (IsCapHeist ? 2 : 0); i++)
        {
            var marker = objectiveMarkers[i] ?? (objectiveMarkers[i] = BuildObjectiveMarker(i));
            bool baseMarker = i >= ObjectiveCount;
            int baseTeam = baseMarker ? i - ObjectiveCount : -1;
            bool held = !baseMarker && ObjectiveCarriers[i] == local.ActorId + 1;
            // Both bases remain identifiable when their cap is away. Don't stack two markers when it is home.
            bool show = !held && (!baseMarker || !ObjectiveHome(baseTeam) || (returning && baseTeam == team));
            if (returning && !baseMarker && i == team && ObjectiveHome(team)) show = false;
            marker.Root.gameObject.SetActive(show);
            marker.Visible = show;
            if (!show) { marker.Positioned = false; continue; }
            Vector3 at = baseMarker ? ObjectiveHomes[baseTeam] : ObjectiveAt(i);
            Color color = ObjectiveColor(baseMarker ? baseTeam : i);
            bool dropped = !baseMarker && ObjectiveCarriers[i] == 0 && !ObjectiveHome(i);
            int seconds = dropped ? Mathf.Max(0, Mathf.CeilToInt((ObjectiveReturnTicks[i] - Runner.Tick.Raw) * Runner.DeltaTime)) : 0;
            marker.Icon.sprite = baseMarker ? UITheme.ObjectiveBaseIcon : UITheme.ObjectiveCapIcon;
            marker.Accent.color = marker.Icon.color = marker.Arrow.color = marker.Fill.color = color;
            float distance = Vector3.Distance(local.transform.position, at);
            int deck = CapObjectiveRules.DeckDirection(at.y - local.transform.position.y + .6f);
            int meters = Mathf.Min(9999, Mathf.RoundToInt(distance));
            int statusCode = baseMarker ? (ObjectiveHome(baseTeam) ? 0 : 1) : dropped ? 2 : ObjectiveCarriers[i] != 0 ? 3 : 4;
            int titleCode = baseMarker ? (baseTeam == team ? 1 : 2) : 0;
            marker.Fill.transform.parent.gameObject.SetActive(dropped);
            marker.Fill.fillAmount = dropped ? seconds / CapObjectiveRules.ReturnSeconds : 0f;
            Vector3 v = local.normalCam.WorldToViewportPoint(at + Vector3.up * 1.8f);
            Vector2 dir = new Vector2(v.x - .5f, v.y - .5f);
            if (v.z <= 0f) dir = -dir;
            if (dir.sqrMagnitude < .0001f) dir = Vector2.down;
            // Hysteresis prevents rapid size/layout changes around the distance and view thresholds.
            bool compact = distance > (marker.Compact ? 26f : 30f) &&
                (distance > (marker.Compact ? 46f : 50f) || dir.sqrMagnitude > (marker.Compact ? .025f : .045f) || v.z <= 0f);
            if (TouchControls.UsingTouch && distance > (marker.Compact ? 13f : 17f)) compact = true;
            if (marker.Compact != compact || marker.Root.sizeDelta.x != (compact ? 78f : 166f))
            {
                marker.Compact = compact;
                marker.Root.sizeDelta = new Vector2(compact ? 78f : 166f, compact ? 46f : 54f);
                marker.Title.gameObject.SetActive(!compact);
                UITheme.Place(marker.Icon.rectTransform, new Vector2(0f, .5f), new Vector2(compact ? 7f : 12f, 0f), new Vector2(compact ? 22f : 27f, compact ? 22f : 27f));
                UITheme.Place(marker.Detail.rectTransform, new Vector2(0f, 1f), new Vector2(compact ? 32f : 48f, compact ? -12f : -28f), new Vector2(compact ? 44f : 112f, 18f));
                ((RectTransform)marker.Fill.transform.parent).sizeDelta = new Vector2(compact ? 62f : 144f, 3f);
            }
            int textKey = ((((meters * 32 + seconds) * 8 + statusCode) * 4 + deck + 1) * 2 + (compact ? 1 : 0)) * 4 + titleCode;
            if (textKey != marker.TextKey)
            {
                marker.TextKey = textKey;
                marker.Title.text = baseMarker ? (baseTeam == team ? "YOUR BASE" : "ENEMY BASE") : ObjectiveName(i);
                string distanceText = (deck > 0 ? "\u2191 " : deck < 0 ? "\u2193 " : "") + meters + "m";
                string status = statusCode == 0 ? "CAPTURE" : statusCode == 1 ? "CAP AWAY" : statusCode == 2 ? "RETURN " + seconds + "s" : statusCode == 3 ? "CARRIED" : "AVAILABLE";
                marker.Detail.text = compact ? distanceText : status + " \u00B7 " + distanceText;
            }
            marker.Half = marker.Root.sizeDelta * .5f;
            Vector2 half = new Vector2(Mathf.Max(20f, hud.rect.width * .5f - marker.Half.x - 24f), Mathf.Max(20f, hud.rect.height * .5f - marker.Half.y - 42f));
            Vector2 pos = new Vector2(dir.x * hud.rect.width, dir.y * hud.rect.height);
            bool offscreen = v.z <= 0f || Mathf.Abs(pos.x) > half.x || Mathf.Abs(pos.y) > half.y;
            if (offscreen) pos *= Mathf.Min(half.x / Mathf.Max(.001f, Mathf.Abs(pos.x)), half.y / Mathf.Max(.001f, Mathf.Abs(pos.y)));
            marker.Desired = AvoidObjectiveHud(pos, marker.Half + Vector2.one * 12f, hud.rect.size);
            // Separation below uses the desired positions; render only the final, damped positions.
            marker.Root.anchoredPosition = pos;
            marker.Arrow.gameObject.SetActive(offscreen);
            if (offscreen)
            {
                Vector2 way = dir.normalized;
                marker.Arrow.rectTransform.anchoredPosition = way * Mathf.Min((marker.Half.x + 10f) / Mathf.Max(.001f, Mathf.Abs(way.x)), (marker.Half.y + 10f) / Mathf.Max(.001f, Mathf.Abs(way.y)));
                marker.Arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
            }
        }
        SeparateObjectiveMarkers(hud.rect.size);
        foreach (var marker in objectiveMarkers)
        {
            if (marker == null || !marker.Visible) continue;
            Vector2 target = marker.Root.anchoredPosition;
            if (!marker.Positioned || (target - marker.Smoothed).sqrMagnitude > 160000f) marker.Smoothed = target;
            else marker.Smoothed = Vector2.Lerp(marker.Smoothed, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime / .035f));
            marker.Positioned = true;
            marker.Smoothed = AvoidObjectiveHud(marker.Smoothed, marker.Half + Vector2.one * 12f, hud.rect.size);
            marker.Root.anchoredPosition = marker.Smoothed;
        }
        UpdateObjectiveScoreStatus(team);
    }

    private void GatherObjectiveHudExclusions(RectTransform hud)
    {
        objectiveHudExclusions.Clear();
        AddObjectiveHudExclusion(hud, hud.Find("Ammo") as RectTransform);
        AddObjectiveHudExclusion(hud, hud.Find("Health") as RectTransform);
        AddObjectiveHudExclusion(hud, hud.Find("Timer") as RectTransform);
        AddObjectiveHudExclusion(hud, minimap);
        AddObjectiveHudExclusion(hud, carrierStatus);
        Vector2 size = hud.rect.size;
        // Kill feed and mobile controls are outside this HUD hierarchy.
        float top = size.y * .5f;
        float right = size.x * .5f;
        objectiveHudExclusions.Add(new Rect(right - Mathf.Min(320f, size.x * .3f), top - 150f, Mathf.Min(320f, size.x * .3f), 150f));
        if (TouchControls.UsingTouch)
        {
            objectiveHudExclusions.Add(new Rect(-right, -top, size.x * .27f, size.y * .34f));
            objectiveHudExclusions.Add(new Rect(right - size.x * .30f, -top, size.x * .30f, size.y * .40f));
        }
    }

    private void AddObjectiveHudExclusion(RectTransform hud, RectTransform panel)
    {
        if (panel == null || !panel.gameObject.activeInHierarchy) return;
        panel.GetWorldCorners(objectiveHudCorners);
        Vector2 lo = hud.InverseTransformPoint(objectiveHudCorners[0]);
        Vector2 hi = lo;
        for (int i = 1; i < 4; i++)
        {
            Vector2 p = hud.InverseTransformPoint(objectiveHudCorners[i]);
            lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p);
        }
        objectiveHudExclusions.Add(Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y));
    }

    private Vector2 AvoidObjectiveHud(Vector2 pos, Vector2 half, Vector2 screen)
    {
        Vector2 bound = Vector2.Max(Vector2.zero, screen * .5f - half - new Vector2(8f, 8f));
        for (int pass = 0; pass < 4; pass++)
        {
            foreach (Rect panel in objectiveHudExclusions)
            {
                Rect blocked = Rect.MinMaxRect(panel.xMin - half.x, panel.yMin - half.y, panel.xMax + half.x, panel.yMax + half.y);
                if (!blocked.Contains(pos)) continue;
                Vector2 best = pos; float cost = float.PositiveInfinity;
                void Candidate(Vector2 p)
                {
                    if (Mathf.Abs(p.x) > bound.x || Mathf.Abs(p.y) > bound.y) return;
                    float d = (p - pos).sqrMagnitude;
                    if (d < cost) { best = p; cost = d; }
                }
                Candidate(new Vector2(blocked.xMin - 1f, pos.y));
                Candidate(new Vector2(blocked.xMax + 1f, pos.y));
                Candidate(new Vector2(pos.x, blocked.yMin - 1f));
                Candidate(new Vector2(pos.x, blocked.yMax + 1f));
                pos = best;
            }
        }
        return new Vector2(Mathf.Clamp(pos.x, -bound.x, bound.x), Mathf.Clamp(pos.y, -bound.y, bound.y));
    }

    private void SeparateObjectiveMarkers(Vector2 screen)
    {
        for (int i = 0; i < objectiveMarkers.Length; i++)
        {
            var marker = objectiveMarkers[i];
            if (marker == null || !marker.Visible) continue;
            Vector2 pos = marker.Desired;
            for (int pass = 0; pass < 4; pass++)
            {
                for (int j = 0; j < i; j++)
                {
                    var other = objectiveMarkers[j];
                    if (other == null || !other.Visible) continue;
                    Vector2 delta = pos - other.Root.anchoredPosition;
                    Vector2 space = marker.Half + other.Half + new Vector2(12f, 10f);
                    if (Mathf.Abs(delta.x) >= space.x || Mathf.Abs(delta.y) >= space.y) continue;
                    float up = other.Root.anchoredPosition.y + space.y, down = other.Root.anchoredPosition.y - space.y;
                    float bound = screen.y * .5f - marker.Half.y - 42f;
                    if (up <= bound && (down < -bound || Mathf.Abs(up - marker.Desired.y) < Mathf.Abs(down - marker.Desired.y))) pos.y = up;
                    else if (down >= -bound) pos.y = down;
                    else pos.x = other.Root.anchoredPosition.x + (delta.x >= 0f ? space.x : -space.x);
                    pos.x = Mathf.Clamp(pos.x, -screen.x * .5f + marker.Half.x + 24f, screen.x * .5f - marker.Half.x - 24f);
                }
            }
            marker.Root.anchoredPosition = AvoidObjectiveHud(pos, marker.Half + Vector2.one * 12f, screen);
        }
    }

    private readonly Text[] capScoreLabels = new Text[2];
    private void UpdateObjectiveScoreStatus(int team)
    {
        if (!IsCapHeist || team < 0 || team > 1 || scoreGoal == null) return;
        for (int i = 0; i < 2; i++)
        {
            if (capScoreLabels[i] == null)
            {
                var panel = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Cap state", scoreGoal.transform.parent, TeamColors[i]));
                UITheme.Place(panel.rectTransform, new Vector2(.5f, 1f), new Vector2(i == 0 ? -104f : 104f, -(UITheme.ScoreStripHeight + 34f)), new Vector2(198f, 27f));
                capScoreLabels[i] = UITheme.CreateHudLabel(panel.transform,"State","", UITheme.HudCaptionSize, TeamColors[i], TextAnchor.MiddleCenter);
                UITheme.Stretch(capScoreLabels[i].rectTransform);
                UITheme.SetFont(capScoreLabels[i], UITheme.FontRole.Data);
            }
            capScoreLabels[i].transform.parent.gameObject.SetActive(true);
            string stateText = ObjectiveHome(i)?"AT BASE":ObjectiveCarriers[i] != 0?"STOLEN":"DROPPED";
            string status = (i == team?"YOUR CAP":"ENEMY CAP") +"  /  "+stateText;
            if (capScoreLabels[i].text != status) capScoreLabels[i].text = status;
            capScoreLabels[i].color = TeamColors[i];
        }
    }
}
