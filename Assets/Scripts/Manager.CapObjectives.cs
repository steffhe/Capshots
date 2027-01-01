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
    // Host-only replay context; a new possession or migration starts a fresh highlight window.
    private readonly int[] objectiveCarryStart = new int[2];
    private int goldenHeldThisPossession;
    private TickTimer nextObjectiveSetup;
    private TickTimer objectiveSetupTimeout;
    private Vector3[] migratedCapDrops;
    private float[] migratedCapSeconds;
    private bool objectiveFallback;
    private const byte TakenObjective = 0, DroppedObjective = 1, ReturnedObjective = 2;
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
    private int carrierLastScore;
    private float carrierLastPointAt;
    private readonly Vector3[] objectiveHudCorners = new Vector3[4];
    private readonly List<Rect> objectiveHudExclusions = new List<Rect>(8);
    private Text carrierTitle, carrierDetail;
    // NavMeshPath allocates Unity native state: create only on the host, after Awake.
    private NavMeshPath objectivePath;
    private readonly Vector3[] objectiveViewPositions = new Vector3[2];
    private readonly Color[] objectiveViewColors = new Color[2];
    private const float HeistCarryHeight = 2f;
    private struct ObjectiveFlight
    {
        public Vector3 from, landing;
        public int returnTick;
        public int actor;
        public float received;
    }
    private readonly ObjectiveFlight[] objectiveFlights = new ObjectiveFlight[2];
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
    private bool TryObjectiveFloor(Vector3 expectedFloor, out Vector3 floor, bool requireNavigation = true, Vector3? dropOrigin = null)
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
            if (dropOrigin.HasValue && !ClearCapPath(dropOrigin.Value, snapped + Vector3.up * 0.4f)) continue;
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
        if (!PreferredCapSites(out Vector3 rawA, out Vector3 rawMiddle, out Vector3 rawB)) return false;
        if (!TryObjectiveFloor(rawA, out a) || !TryObjectiveFloor(rawB, out b) ||
            !BotNavigation.ConnectedOnMesh(seed, a, objectivePath) || !BotNavigation.ConnectedOnMesh(seed, b, objectivePath) ||
            !BotNavigation.ConnectedOnMesh(a, b, objectivePath)) return false;
        if (!TryObjectiveFloor(rawMiddle, out middle) || !BotNavigation.ConnectedOnMesh(seed, middle, objectivePath)) middle = (a + b) * .5f;
        return (a - b).sqrMagnitude >= 36f;
    }

    // Map 2's base A, Golden Cap and base B anchors in its Spawns group's frame (OrbitalPlatform keeps
    // its floor detail clear of them)
    internal static readonly Vector3[] OrbitCapAnchors =
    {
        new Vector3(-41.33f, -39.310703f, -19.85f), new Vector3(-23.13f, -39.310703f, 6.55f), new Vector3(-2.73f, -39f, 21.25f),
    };

    // World-space anchors also identify the two ends for arenas without SpawnSide components.
    private bool PreferredCapSites(out Vector3 rawA, out Vector3 rawMiddle, out Vector3 rawB)
    {
        rawA = rawMiddle = rawB = default;
        switch (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
        {
            case "Office":
                // Tools/OfficeMap/layout.py CAP_BASES and GOLDEN_CAP, kept off the spawn points
                rawA = new Vector3(-15.72f, .2f, -31f); rawB = new Vector3(37.32f, .2f, 34.6f); rawMiddle = new Vector3(21f, .2f, -12.6f); break;
            case "Downtown":
                // B sits west of the north street so it keeps 10 m from the spawn at (-1, 67)
                rawA = new Vector3(-1f, .1f, -12f); rawB = new Vector3(-6f, .1f, 58f); rawMiddle = new Vector3(-1f, .1f, 30f); break;
            case "Prototype":
                // Tools/PrototypeMap CAP_BASES: team 0 (blue) holds the north end, team 1 (red) the south
                rawA = new Vector3(0f, .2f, 22.5f); rawB = new Vector3(0f, .2f, -22.5f); rawMiddle = new Vector3(0f, .2f, 0f); break;
            case "Map 2":
                // Map 2 stores its anchors in the local frame of the shared Spawns group.
                if (spawnPoints == null || spawnPoints.Length == 0 || spawnPoints[0] == null) return false;
                Transform frame = spawnPoints[0].parent;
                if (frame == null) return false;
                // About 7 m in from the far south-west and north-east spawn points, and the middle
                // off the central one (Manager.Orbit.cs keeps added spawns 6 m from all three)
                rawA = frame.TransformPoint(OrbitCapAnchors[0]);
                rawB = frame.TransformPoint(OrbitCapAnchors[2]);
                rawMiddle = frame.TransformPoint(OrbitCapAnchors[1]);
                break;
            case "Test Site 07":
                // Front of each spawn lot (spawns at z 5/10 and 80/85), 7.1 m from the nearest spawn
                rawA = new Vector3(60f, .1f, 15f); rawB = new Vector3(60f, .1f, 75f); rawMiddle = new Vector3(60f, .15f, 45f); break;
            default: return false;
        }
        return true;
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
            if (!BotNavigation.Ready || objectiveFallback || !TryObjectiveFloor(migratedCapDrops[i] - Vector3.up * .4f, out Vector3 floor, dropOrigin: migratedCapDrops[i]) ||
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
        RecordReplayPickup(-100 - i, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap,
            ObjectiveHomes[i], ObjectiveHomes[i], float.PositiveInfinity, true, -1, Runner.Tick.Raw);
        ObjectiveCarriers.Set(i, 0);
        ObjectivePositions.Set(i, ObjectiveHomes[i]);
        ObjectiveReturnTicks.Set(i, 0);
        objectiveCarryStart[i] = 0;
        RecordReplayHeistBases(true);
        if (IsGoldenCap)
        {
            goldenPointTimer = TickTimer.None;
            goldenHeldThisPossession = 0;
        }
    }

    private void TakeObjective(int i, Player player)
    {
        if (activeReplayPickups.TryGetValue(-100-i, out ReplayPickupTrack previous) && previous.Carrier < 0)
            FinishReplayPickup(-100-i, Runner.Tick.Raw, 0);
        RecordReplayPickup(-100 - i, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap,
            player.transform.position, player.transform.position, float.PositiveInfinity, true, -1, Runner.Tick.Raw, player.ActorId);
        ObjectiveCarriers.Set(i, player.ActorId + 1);
        ObjectivePositions.Set(i, player.transform.position);
        ObjectiveReturnTicks.Set(i, 0);
        objectiveCarryStart[i] = Runner.Tick.Raw;
        RecordReplayHeistBases(true);
        if (IsGoldenCap)
        {
            goldenPointTimer = TickTimer.CreateFromSeconds(Runner, 1f);
            goldenHeldThisPossession = 0;
        }
        RPC_ObjectiveEvent(i, TakenObjective, player.ActorId);
    }

    internal void ObjectiveCarrierKilled(PlayerRef victim, PlayerRef killer, string weapon, Vector3 ground, Vector3 carrierPosition, bool headshot, int replayDeathTick = int.MinValue)
    {
        if (!IsObjectiveCapMode || !HasStateAuthority || !CapObjectivesReady || State != GameState.Playing) return;
        for (int i = 0; i < ObjectiveCount; i++)
        {
            if (ObjectiveCarriers[i] != victim.PlayerId + 1) continue;
            if (killer.IsRealPlayer && killer != victim && AreEnemies(killer.PlayerId, victim.PlayerId))
            {
                RecordAwardEvent(killer, AwardEvent.CarrierStop);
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
            if (objectiveFallback || !TryObjectiveFloor(hit.point, out Vector3 snapped, dropOrigin: carrierPosition) ||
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
            objectiveCarryStart[i] = 0;
            goldenHeldThisPossession = 0;
            RecordReplayHeistBases(true);
            RPC_ObjectiveEvent(i, DroppedObjective, victim.PlayerId);
            Vector3 from = carrierPosition + Vector3.up * (IsGoldenCap ? Player.HeadHeight : HeistCarryHeight);
            RecordReplayPickup(-100 - i, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap,
                ObjectivePositions[i], from, float.PositiveInfinity, false, victim.PlayerId, replayDeathTick == int.MinValue ? Runner.Tick.Raw : replayDeathTick);
            RPC_ObjectiveFlight(i, from, ObjectivePositions[i], ObjectiveReturnTicks[i], headshot, victim.PlayerId);
        }
    }

    // Cosmetic event only; replicated state still decides the drop, pickup and return.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ObjectiveFlight(int index, Vector3 from, Vector3 landing, int returnTick, bool headshot, int actor)
    {
        objectiveFlights[index] = new ObjectiveFlight
        {
            from = from, landing = landing, returnTick = returnTick, actor = actor, received = Time.time
        };
        // Headshots already emit the regular burst from the ragdoll.
        if (!headshot && !objectiveReplayActive && replayView == null)
            CapshotBurst.Spawn(from, (landing - from).normalized, ObjectiveColor(index));
    }

    private bool ObjectiveReach(Player p, Vector3 at, float radius)
    {
        Vector3 feet = p.transform.position + Vector3.up * p.bodyBottom;
        return CapObjectiveRules.SameDeck(feet.y, at.y - .4f) &&
            new Vector2(feet.x - at.x, feet.z - at.z).sqrMagnitude <= radius * radius &&
            ClearCapPath(p.transform.position, at);
    }

    private void RecordReplayHeistBases(bool force = false)
    {
        if (!IsCapHeist || !CapObjectivesReady || State != GameState.Playing || (!force && Runner.Tick.Raw % 40 != 0)) return;
        for (int i = 0; i < 2; i++)
            RecordReplayFx(KillReplayClip.FxHeistBase, i, ObjectiveHomes[i] - Vector3.up * .4f,
                new Vector3(ObjectiveHome(i) ? 1f : 0f, HeistScores[i], 0f), Runner.Tick.Raw);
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
        RecordReplayHeistBases();
        for (int i = 0; i < ObjectiveCount && State == GameState.Playing; i++)
        {
            int encoded = ObjectiveCarriers[i];
            // Objective setup can finish during deployment or after a host migration.
            // Seed a ground/carried interval on the first playing tick if needed.
            if (!activeReplayPickups.ContainsKey(-100 - i))
                RecordReplayPickup(-100 - i, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap,
                    ObjectivePositions[i], ObjectivePositions[i], float.PositiveInfinity, true, -1, Runner.Tick.Raw,
                    encoded > 0 ? encoded - 1 : -1);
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
                        ChangeStats(carrier.Owner, 1, 0);
                        int held = Stats.TryGet(carrier.Owner, out PlayerStats goldenScore) ? goldenScore.Kills : 0;
                        goldenHeldThisPossession++;
                        RecordAwardEvent(carrier.Owner, AwardEvent.Hold, goldenHeldThisPossession);
                        RememberObjectiveHighlight(HighlightKind.GoldenHold, carrier, carrier.transform.position, -1,
                            goldenHeldThisPossession >= 10 && goldenHeldThisPossession % 10 == 0 ? 45 : 0,
                            objectiveCarryStart[i]);
                        if (held > 0 && held % 5 == 0)
                            RPC_GoldenHoldXp(carrier.ActorId);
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
                        // Capture the returned enemy pickup on the scoring tick, before the highlight is frozen.
                        RecordReplayPickup(-100 - i, -1, Hats.Cap, ObjectiveHomes[i], ObjectiveHomes[i],
                            float.PositiveInfinity, true, -1, Runner.Tick.Raw);
                        ChangeStats(carrier.Owner, 1, 0);
                        HeistScores.Set(team, HeistScores[team] + 1);
                        int carryStart = objectiveCarryStart[i];
                        ReturnObjective(i);
                        RememberObjectiveHighlight(HighlightKind.HeistCapture, carrier, ObjectiveHomes[team], team, 55, carryStart);
                        RPC_HeistCapture(team, carrier.ActorId, HeistScores[0], HeistScores[1]);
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
                float d = (p.transform.position - ObjectivePositions[i]).sqrMagnitude;
                if (d < distance || (d == distance && best != null && p.ActorId < best.ActorId))
                {
                    if (!ObjectiveReach(p, ObjectivePositions[i], CapObjectiveRules.PickupRadius)) continue;
                    best = p;
                    distance = d;
                }
            }
            if (best == null) continue;
            if (IsCapHeist && GetTeam(best.ActorId) == i)
            {
                RecordAwardEvent(best.Owner, AwardEvent.Return);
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
            : actor >= 0 ? $"{name} RETURNED THE {objective}" : $"{objective} RETURNED HOME";
        FeedbackUI.AddKillFeedNote(message);
        if (actor >= 0 && (action == TakenObjective || action == ReturnedObjective))
            foreach (Player p in Player.All)
                if (p != null && p.Object != null && p.Object.IsValid && !p.IsDead && p.ActorId == actor)
                    p.CapAcquired(IsGoldenCap);
        if (actor != LocalActor)
        {
            // Cap Heist: your team's cap taken by the enemy, or brought home by a teammate (Cap Grab's cues)
            if (IsCapHeist && index == GetTeam(LocalActor))
            {
                if (action == TakenObjective) GameSfx.Play2D(GameSfx.CapLost, 0.058f);
                else if (action == ReturnedObjective && actor >= 0) GameSfx.Play2D(GameSfx.CapSaved, 0.038f);
            }
            // Golden Cap: someone else has it now
            else if (IsGoldenCap && action == TakenObjective && actor >= 0) GameSfx.Play2D(GameSfx.CapLost, 0.045f);
            return;
        }
        if (action == TakenObjective)
        {
            FeedbackUI.CapPickupSound(false, false, 0, steal: IsCapHeist);
            // The persistent possession card provides the acquisition animation itself.
            carrierAcquiredAt = Time.unscaledTime;
        }
        else if (IsCapHeist && action == ReturnedObjective)
        {
            int xp = AwardXp(HeistReturnXp, "CAP RECOVERED", showAwardPopup: false);
            FeedbackUI.Objective("CAP RECOVERED", $"+{xp} XP", "YOUR CAP IS HOME", UITheme.HudAccent, UITheme.ShieldIcon);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GoldenHoldXp(int actor)
    {
        if (actor == LocalActor) AwardXp(15, "GOLDEN CAP HOLD");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_HeistCapture(int team, int actor, int blueScore, int redScore)
    {
        string name = ChatUI.Escape(GetPlayerName(actor));
        FeedbackUI.AddKillFeedNote($"{name} CAPTURED THE {ObjectiveName(1 - team)}");
        if (heistBases[team] != null) heistBases[team].Pulse(true);
        ObjectivePlayer(actor + 1)?.CapAcquired(true);

        bool scorer = actor == LocalActor;
        int xp = scorer ? AwardXp(HeistCaptureXp, "CAP CAPTURED", showAwardPopup: false) : 0;
        string detail = scorer ? $"CAPTURE  ·  +{xp} XP" : $"{name} CAPTURED THE {ObjectiveName(1 - team)}";
        FeedbackUI.Objective($"{TeamNames[team]} SCORES", $"{TeamNames[0]} {blueScore}  –  {redScore} {TeamNames[1]}",
            detail, TeamColors[team], UITheme.ObjectiveBaseIcon);
        int localTeam = GetTeam(LocalActor);
        GameSfx.Play2D(localTeam >= 0 && localTeam != team ? GameSfx.PointLost : GameSfx.PointCaptured, 0.064f);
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
                if (objectivePickups[i] != null) { objectivePickups[i].Release(); objectivePickups[i] = null; }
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
                view.transform.position = carrier.transform.position + Vector3.up * HeistCarryHeight;
                view.transform.rotation = Quaternion.Euler(0f, carrier.transform.eulerAngles.y, 0f);
            }
            else
            {
                if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                Vector3 at = ObjectivePositions[i];
                ObjectiveFlight flight = objectiveFlights[i];
                bool launch = flight.returnTick != 0 && flight.returnTick == ObjectiveReturnTicks[i] &&
                    flight.landing == at && Time.time - flight.received < 0.75f;
                if (launch || objectivePickups[i] == null || objectiveViewPositions[i] != at || objectiveViewColors[i] != color)
                {
                    if (objectivePickups[i] != null) { objectivePickups[i].Release(); objectivePickups[i] = null; }
                    objectivePickups[i] = CapPickup.Acquire(-100 - i, at, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap, color, float.PositiveInfinity, false, launch ? flight.from : at, stationary: !launch, flightTint: launch ? PlayerCap.ColorFor(flight.actor) : color);
                    if (launch) objectiveFlights[i] = default;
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
        // Full width: the golden cap's markers stay at ObjectiveMarkerWidth, Outbreak's fit their text
        public float Width = ObjectiveMarkerWidth;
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
        return NewObjectiveHudMarker("Objective " + i, objectiveHudLayer);
    }

    // The objective marker card: an accent bar, an icon, a title and a status line, a progress track
    // along the bottom and an arrow round its edge. Also every Outbreak HUD marker (Manager.CoopPings.cs).
    private static ObjectiveHudMarker NewObjectiveHudMarker(string name, RectTransform layer)
    {
        var marker = new ObjectiveHudMarker();
        marker.Root = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard(name, layer, UITheme.HudAccent)).rectTransform;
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

    // Full size fits its text (at least ObjectiveMarkerWidth wide); compact shows the icon and one short line
    private const float ObjectiveMarkerWidth = 166f, CompactMarkerWidth = 78f;
    private static void LayoutObjectiveMarker(ObjectiveHudMarker marker, bool compact, float width = ObjectiveMarkerWidth)
    {
        marker.Compact = compact;
        float w = compact ? CompactMarkerWidth : width;
        marker.Root.sizeDelta = new Vector2(w, compact ? 46f : 54f);
        marker.Title.gameObject.SetActive(!compact);
        UITheme.Place(marker.Icon.rectTransform, new Vector2(0f, .5f), new Vector2(compact ? 7f : 12f, 0f), new Vector2(compact ? 22f : 27f, compact ? 22f : 27f));
        UITheme.Place(marker.Title.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -9f), new Vector2(w - 54f, 18f));
        UITheme.Place(marker.Detail.rectTransform, new Vector2(0f, 1f), new Vector2(compact ? 32f : 48f, compact ? -12f : -28f), new Vector2(compact ? 44f : w - 54f, 18f));
        ((RectTransform)marker.Fill.transform.parent).sizeDelta = new Vector2(compact ? 62f : w - 22f, 3f);
    }

    // Hysteresis prevents rapid size/layout changes around the distance and view thresholds
    private static bool ObjectiveMarkerCompact(bool wasCompact, float distance, Vector2 dir, bool behind)
    {
        if (TouchControls.UsingTouch && (behind || dir.sqrMagnitude > (wasCompact ? .18f : .22f) ||
            distance > (wasCompact ? 11f : 15f))) return true;
        return distance > (wasCompact ? 26f : 30f) &&
            (distance > (wasCompact ? 46f : 50f) || dir.sqrMagnitude > (wasCompact ? .025f : .045f) || behind);
    }

    private static void SizeMarker(ObjectiveHudMarker marker, Vector2 area, float pulse = 1f)
    {
        float scale = 1f;
        if (TouchControls.UsingTouch)
        {
            float desired = (marker.Compact ? 1.25f : 1.12f) * TouchControls.HudFactor;
            scale = Mathf.Min(desired, area.x * .36f / marker.Root.sizeDelta.x);
        }
        scale *= pulse;
        marker.Root.localScale = Vector3.one * scale;
        marker.Half = marker.Root.sizeDelta * (.5f * scale);
    }

    // Points the marker's arrow along 'way' (normalised), just outside its card
    private static void PointObjectiveMarkerArrow(ObjectiveHudMarker marker, Vector2 way)
    {
        Vector2 localHalf = marker.Root.sizeDelta * .5f;
        marker.Arrow.rectTransform.anchoredPosition = way * Mathf.Min((localHalf.x + 10f) / Mathf.Max(.001f, Mathf.Abs(way.x)), (localHalf.y + 10f) / Mathf.Max(.001f, Mathf.Abs(way.y)));
        marker.Arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f);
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
        int score = myind >= 0 && myind < playerInfo.Count ? playerInfo[myind].kills : 0;
        if (!carrierWasHeld)
        {
            carrierAcquiredAt = carrierLastPointAt = Time.unscaledTime;
            carrierLastScore = score;
        }
        bool pointAwarded = IsGoldenCap && score > carrierLastScore;
        if (pointAwarded) carrierLastPointAt = Time.unscaledTime;
        carrierLastScore = score;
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
        // Observe the replicated score, rather than restarting a free-running cosmetic timer.
        float sincePoint = Mathf.Max(0f, Time.unscaledTime - carrierLastPointAt);
        float pulse = HudFeedback.DecorativeMotion && !GameSettings.ReducedMotion && score > 0
            ? 1f - Mathf.Clamp01(sincePoint / .22f) : 0f;
        carrierPulseFill.color = Color.Lerp(color, Color.white, pulse * .65f);
        carrierTitle.color = Color.Lerp(UITheme.HudText, color, pulse);
        carrierPulseFill.fillAmount = Mathf.Clamp01(sincePoint);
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
        UpdateObjectiveScoreStatus(team);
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
            if (v.z <= 0f && dir.sqrMagnitude < .0001f) dir = Vector2.down;
            bool compact = ObjectiveMarkerCompact(marker.Compact, distance, dir, v.z <= 0f);
            if (marker.Compact != compact || marker.Root.sizeDelta.x != (compact ? CompactMarkerWidth : ObjectiveMarkerWidth))
                LayoutObjectiveMarker(marker, compact);
            int textKey = ((((meters * 32 + seconds) * 8 + statusCode) * 4 + deck + 1) * 2 + (compact ? 1 : 0)) * 4 + titleCode;
            if (textKey != marker.TextKey)
            {
                marker.TextKey = textKey;
                marker.Title.text = baseMarker ? (baseTeam == team ? "YOUR BASE" : "ENEMY BASE") : ObjectiveName(i);
                string distanceText = (deck > 0 ? "\u2191 " : deck < 0 ? "\u2193 " : "") + meters + "m";
                string status = statusCode == 0 ? "CAPTURE" : statusCode == 1 ? "CAP AWAY" : statusCode == 2 ? "RETURN " + seconds + "s" : statusCode == 3 ? "CARRIED" : "AVAILABLE";
                marker.Detail.text = compact ? distanceText : status + " \u00B7 " + distanceText;
            }
            SizeMarker(marker, hud.rect.size);
            Vector2 half = new Vector2(Mathf.Max(20f, hud.rect.width * .5f - marker.Half.x - 24f), Mathf.Max(20f, hud.rect.height * .5f - marker.Half.y - 42f));
            Vector2 pos = new Vector2(dir.x * hud.rect.width, dir.y * hud.rect.height);
            bool offscreen = v.z <= 0f || Mathf.Abs(pos.x) > half.x || Mathf.Abs(pos.y) > half.y;
            if (offscreen) pos *= Mathf.Min(half.x / Mathf.Max(.001f, Mathf.Abs(pos.x)), half.y / Mathf.Max(.001f, Mathf.Abs(pos.y)));
            Vector2 margin = marker.Half + Vector2.one * 22f;
            Vector2 target = HudRules.ObjectiveMarkerPosition(pos, margin, hud.rect.size, objectiveHudExclusions);
            if (!marker.Positioned || (target - marker.Smoothed).sqrMagnitude > 160000f) marker.Smoothed = target;
            else marker.Smoothed = Vector2.Lerp(marker.Smoothed, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime / .035f));
            marker.Positioned = true;
            marker.Smoothed = HudRules.ObjectiveMarkerPosition(marker.Smoothed, margin, hud.rect.size, objectiveHudExclusions);
            marker.Root.anchoredPosition = marker.Smoothed;
            // Reserve the actual rendered position before placing the next marker.
            objectiveHudExclusions.Add(new Rect(marker.Smoothed - marker.Half - Vector2.one * 12f, marker.Half * 2f + Vector2.one * 24f));
            Vector2 displacement = pos - marker.Smoothed;
            bool redirected = displacement.sqrMagnitude > 400f;
            marker.Arrow.gameObject.SetActive(offscreen || redirected);
            if (offscreen || redirected)
            {
                PointObjectiveMarkerArrow(marker, offscreen ? dir.normalized : displacement.normalized);
            }
        }
    }

    private void GatherObjectiveHudExclusions(RectTransform hud)
    {
        objectiveHudExclusions.Clear();
        AddObjectiveHudExclusion(hud, hud.Find("Ammo") as RectTransform);
        AddObjectiveHudExclusion(hud, hud.Find("Health") as RectTransform);
        AddObjectiveHudExclusion(hud, hud.Find("Timer") as RectTransform);
        AddObjectiveHudExclusion(hud, minimap);
        AddObjectiveHudExclusion(hud, carrierStatus);
        AddObjectiveHudExclusion(hud, scorePanel);
        AddObjectiveHudExclusion(hud, scoreGoalBackdrop != null ? scoreGoalBackdrop.rectTransform : null);
        foreach (Text label in capScoreLabels)
            if (label != null) AddObjectiveHudExclusion(hud, label.transform.parent as RectTransform);
        Vector2 size = hud.rect.size;
        // Kill feed and mobile controls are outside this HUD hierarchy.
        float top = size.y * .5f;
        float right = size.x * .5f;
        objectiveHudExclusions.Add(FeedbackUI.FeedBounds(right, top));
        if (TouchControls.UsingTouch)
        {
            TouchControls.ReserveControls(objectiveHudExclusions, hud, HudCanvasCamera(hud));
        }
    }

    private void AddObjectiveHudExclusion(RectTransform hud, RectTransform panel) => AddHudExclusion(objectiveHudExclusions, hud, panel);

    // Reserves a HUD panel's rect (in the layer's space, around its centre) so markers keep off it
    private void AddHudExclusion(List<Rect> exclusions, RectTransform hud, RectTransform panel)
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
        exclusions.Add(Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y));
    }

    private readonly Text[] capScoreLabels = new Text[2];
    private readonly Image[] capScorePlates = new Image[2];
    // Where each cap is, under the goal line. A stolen one's plate fills with its team's colour.
    private void UpdateObjectiveScoreStatus(int team)
    {
        if (!IsCapHeist || team < 0 || team > 1 || scoreGoal == null) return;
        for (int i = 0; i < 2; i++)
        {
            if (capScoreLabels[i] == null)
            {
                var panel = UITheme.NewAnnounceCard("Cap state", scoreGoal.transform.parent, TeamColors[i]);
                panel.raycastTarget = false;
                capScorePlates[i] = panel;
                UITheme.Place(panel.rectTransform, new Vector2(.5f, 1f), new Vector2(i == 0 ? -104f : 104f, -(UITheme.ScoreStripHeight + 34f)), new Vector2(198f, 27f));
                capScoreLabels[i] = UITheme.CreateHudLabel(panel.transform,"State","", UITheme.ScoreGoalSize, UITheme.HudText, TextAnchor.MiddleCenter);
                UITheme.Inset(capScoreLabels[i].rectTransform, 8f, 8f);
                capScoreLabels[i].horizontalOverflow = HorizontalWrapMode.Wrap;
                capScoreLabels[i].resizeTextForBestFit = true;
                capScoreLabels[i].resizeTextMinSize = 12;
                capScoreLabels[i].resizeTextMaxSize = UITheme.ScoreGoalSize;
                UITheme.SetFont(capScoreLabels[i], UITheme.FontRole.Data);
            }
            capScoreLabels[i].transform.parent.gameObject.SetActive(true);
            bool stolen = !ObjectiveHome(i) && ObjectiveCarriers[i] != 0;
            string stateText = stolen?"STOLEN":ObjectiveHome(i)?"AT BASE":"DROPPED";
            string status = (i == team?"YOUR CAP":"ENEMY CAP") +" / "+stateText;
            if (capScoreLabels[i].text != status) capScoreLabels[i].text = status;
            capScoreLabels[i].color = stolen ? UITheme.AccentInk : UITheme.HudText;
            capScorePlates[i].color = stolen ? TeamColors[i] : UITheme.HudTextPlate;
        }
    }
}
