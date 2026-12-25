using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Fusion;

// Spawning: the host spawns each player's body after a short wait, at a spawn point away from
// enemies. Ragdolls of players who died.
public partial class Manager
{
    [Header("Respawn")]
    // Seconds from dying to coming back (the death camera, then the map view)
    public float respawnTime = 5f;
    // Seconds from joining the match to the first spawn
    public float joinSpawnTime = 3f;
    // Spawn points an enemy can see count as this many metres closer to the enemy
    public float spawnSightPenalty = 30f;
    // Random metres added to each spawn point's score, so the choice isn't always the same
    public float spawnRandomness = 5f;
    // In team modes, spawn points on the player's own side of the map (marked with SpawnSide) count as
    // this many metres farther from enemies. Untagged points use the arena's preferred ends when available.
    public float ownSideSpawnBonus = 25f;

    // The SpawnSide of each spawn point (null where there's none), looked up once
    private SpawnSide[] spawnSides;

    // Host only: players waiting to (re)spawn, and when
    private readonly Dictionary<PlayerRef, TickTimer> pendingSpawns = new Dictionary<PlayerRef, TickTimer>();
    private NetworkObject playerPrefabObject;

    // afterDeath: the longer wait after dying, rather than the one after joining
    private void ScheduleSpawn(PlayerRef player, bool afterDeath = false)
    {
        if (!HasStateAuthority || State == GameState.Ending) return;
        if (CoopCombatActive) return;
        pendingSpawns[player] = TickTimer.CreateFromSeconds(Runner, InRange ? 0.75f : afterDeath ? respawnTime : joinSpawnTime);
    }

    private void SpawnWaitingPlayers()
    {
        if (pendingSpawns.Count == 0) return;
        // The countdown shows the map's overview: nobody new comes in until the squad deploys together
        if (State == GameState.Starting && DeploysSquad && !IsLobby) return;

        List<PlayerRef> due = null;
        foreach (KeyValuePair<PlayerRef, TickTimer> entry in pendingSpawns)
        {
            if (!entry.Value.Expired(Runner)) continue;
            if (due == null) due = new List<PlayerRef>();
            due.Add(entry.Key);
        }
        if (due == null) return;

        foreach (PlayerRef player in due)
        {
            pendingSpawns.Remove(player);
            if (Stats.ContainsKey(player)) SpawnPlayer(player);
        }
    }

    private void SpawnPlayer(PlayerRef player)
    {
        Player previous = Player.FindPlayer(player);
        if (IsCoop && previous != null && previous.IsDead)
        {
            pendingSpawns[player] = TickTimer.CreateFromSeconds(Runner, 0.1f);
            return;
        }
        // Never two bodies for one player (bots aren't Fusion players, so they're looked up by body)
        NetworkObject existing;
        if (IsBot(player)) { if (Player.FindPlayer(player) != null) return; }
        else if (Runner.TryGetPlayerObject(player, out existing) && existing != null && existing.IsValid) return;

        if (playerPrefabObject == null) playerPrefabObject = Resources.Load<NetworkObject>(playerPrefab);
        if (playerPrefabObject == null)
        {
            Debug.LogError($"No network object prefab called '{playerPrefab}' in Resources. Run Capshots > Set Up Fusion.");
            return;
        }

        if (IsCoop && pendingCoopPlayerRestore.TryGetValue(player, out CoopPlayerCarry restore))
        {
            // Use the replicated survivor pose rather than sending the squad back to the Landing Bay.
            // Restore only live snapshots and reject positions already below the kill plane.
            if (restore.position.y > killHeight && float.IsFinite(restore.position.x)
                && float.IsFinite(restore.position.y) && float.IsFinite(restore.position.z))
            {
                if (IsBot(player))
                    Runner.Spawn(playerPrefabObject, restore.position, restore.rotation, PlayerRef.None,
                        (_, obj) => obj.GetComponent<Player>().BotId = player);
                else Runner.Spawn(playerPrefabObject, restore.position, restore.rotation, player);
                return;
            }
        }
        BalanceTeamsOnRespawn(player);
        Transform spawn = InRange ? RangeSpawn(IsBot(player)) : ChooseSpawnPoint(player);
        if (spawn == null)
        {
            pendingSpawns[player] = TickTimer.CreateFromSeconds(Runner, .25f);
            return;
        }
        RecordReplayFx(KillReplayClip.FxSpawn, player.PlayerId, spawn.position - Vector3.up, Vector3.zero, Runner.Tick.Raw);
        Vector3 position = spawn.position + Vector3.up * ArrivalDrop(spawn);
        if (IsBot(player)) SpawnBot(player, spawn, position);
        else Runner.Spawn(playerPrefabObject, position, InRange ? spawn.rotation : SpawnFacing(spawn), player);
    }

    // The way a fresh drone faces: the spawn point's own direction, unless a wall or cover is right in
    // front of it, then the most open of eight directions round it (nearer the authored one on a tie),
    // so nobody starts the match staring into a wall or down at a crate. Level, as Look starts at 0 pitch.
    private const float SpawnClearView = 5f, SpawnViewProbe = 30f;

    internal Quaternion SpawnFacing(Transform spawn)
    {
        Vector3 forward = Vector3.ProjectOnPlane(spawn.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 eye = spawn.position + Vector3.up * 0.5f;
        if (!Physics.Raycast(eye, forward, SpawnClearView, Player.WorldMask, QueryTriggerInteraction.Ignore))
            return Quaternion.LookRotation(forward, Vector3.up);
        // The spawn centroid approximates playable space even on asymmetric arenas.
        Vector3 inward = Vector3.zero;
        if (spawnPoints != null)
            foreach (Transform point in spawnPoints)
                if (point != null) inward += point.position - spawn.position;
        inward.y = 0f;
        inward.Normalize();
        Vector3 best = forward;
        float bestScore = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 direction = Quaternion.AngleAxis(i * 45f, Vector3.up) * forward;
            float clear = Physics.Raycast(eye, direction, out RaycastHit hit, SpawnViewProbe, Player.WorldMask, QueryTriggerInteraction.Ignore)
                ? hit.distance : SpawnViewProbe;
            // Don't reward an empty horizon more than a clear lane into the arena.
            float score = Mathf.Min(clear, 12f) + 4f * Vector3.Dot(direction, inward)
                - Mathf.Min(i, 8 - i) * 0.75f;
            if (clear < SpawnClearView) score -= 8f;
            if (score > bestScore) { bestScore = score; best = direction; }
        }
        return Quaternion.LookRotation(best, Vector3.up);
    }

    // Short-lived host hints. A migrated host starts cold and sees the restored live bodies.
    private readonly Dictionary<Transform, int> spawnUsedAt = new();
    private readonly Queue<(Vector3 Position, int Tick)> recentSpawnDeaths = new();
    private readonly List<Vector3> spawnBodies = new(MaxPlayers);
    private readonly List<Vector3> spawnThreats = new(MaxPlayers);

    internal void NoteSpawnDeath(Vector3 position)
    {
        if (!HasStateAuthority || !Runner.IsForward || IsCoop || InRange || State != GameState.Playing) return;
        if (recentSpawnDeaths.Count >= 32) recentSpawnDeaths.Dequeue();
        recentSpawnDeaths.Enqueue((position, Runner.Tick.Raw));
    }

    private static bool SpawnVisible(Vector3 eye, List<Vector3> threats, int mask)
    {
        foreach (Vector3 enemy in threats)
            if (!Physics.Linecast(eye, enemy, mask, QueryTriggerInteraction.Ignore)) return true;
        return false;
    }

    // Only probe nearby exits for concealed points. Glass blocks movement but not sight.
    private float ExitExposure(Transform point, Vector3 eye, int mask)
    {
        int open = 0, exposed = 0;
        for (int i = 0; i < 4; i++)
        {
            Vector3 direction = i == 0 ? point.forward : i == 1 ? point.right : i == 2 ? -point.right : -point.forward;
            Vector3 exit = eye + direction * 3f;
            if (Physics.SphereCast(point.position, .45f, direction, out _, 3f, Player.WorldMask, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(exit, Vector3.down, 2.5f, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            open++;
            if (SpawnVisible(exit, spawnThreats, mask)) exposed++;
            else if (open - exposed >= 2) return 0f;
        }
        return open == exposed ? 16f : 6f;
    }

    private float SpawnObjectivePenalty(Vector3 body)
    {
        if (IsDomination)
            foreach (ControlPoint point in points)
                if ((point.position - body).sqrMagnitude < (point.radius + 2f) * (point.radius + 2f)) return 45f;
        if (IsObjectiveCapMode && CapObjectivesReady)
            for (int i = 0; i < ObjectiveCount; i++)
                if ((ObjectiveHomes[i] - body).sqrMagnitude < 25f ||
                    (ObjectiveAt(i) - body).sqrMagnitude < 25f) return 45f;
        return 0f;
    }

    private Transform ChooseSpawnPoint(PlayerRef forPlayer)
    {
        if (spawnSides == null || spawnSides.Length != spawnPoints.Length)
        {
            spawnSides = new SpawnSide[spawnPoints.Length];
            for (int i = 0; i < spawnPoints.Length; i++)
                if (spawnPoints[i] != null) spawnSides[i] = spawnPoints[i].GetComponent<SpawnSide>();
        }
        int tick = Runner.Tick.Raw;
        float dt = Runner.DeltaTime;
        while (recentSpawnDeaths.Count > 0 && (tick - recentSpawnDeaths.Peek().Tick) * dt >= 9f)
            recentSpawnDeaths.Dequeue();

        spawnBodies.Clear();
        spawnThreats.Clear();
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead || p.Owner == forPlayer) continue;
            // A drone still coming down from the sky counts where it will land
            Vector3 descent = State == GameState.Deploying && !p.IsGrounded ? Vector3.up * p.HeightAboveGround() : Vector3.zero;
            spawnBodies.Add(p.transform.position - descent);
            if (!IsCoop && AreEnemies(forPlayer.PlayerId, p.ActorId)) spawnThreats.Add(p.EyePosition - descent);
        }

        int team = IsTeamMode ? GetTeam(forPlayer.PlayerId) : -1;
        bool heist = IsCapHeist && CapObjectivesReady && team >= 0 && team <= 1;
        bool anchors = PreferredCapSites(out Vector3 a, out Vector3 middle, out Vector3 b);
        bool protectSites = IsObjectiveCapMode && (anchors || CapObjectivesReady);
        if (heist)
        {
            a = ObjectiveHomes[0];
            b = ObjectiveHomes[1];
            anchors = true;
        }
        int sightMask = Player.WorldMask & ~(1 << Layers.Glass);
        Transform best = null;
        int bestTier = int.MaxValue;
        float bestScore = float.MinValue;
        for (int i = 0; i < spawnPoints.Length; i++)
        {
            Transform point = spawnPoints[i];
            if (point == null) continue;
            SpawnSide side = spawnSides[i];
            Vector3 body = point.position;
            float age = spawnUsedAt.TryGetValue(point, out int used) ? (tick - used) * dt : float.PositiveInfinity;
            bool occupied = false;
            foreach (Vector3 other in spawnBodies)
            {
                Vector3 delta = other - body;
                if (Mathf.Abs(delta.y) < 2f && delta.x * delta.x + delta.z * delta.z < 1.44f)
                {
                    occupied = true;
                    break;
                }
            }
            // Retain a last resort for small, full arenas. Never delay a wave or a squad spawn.
            int tier = IsTeamMode && side != null && side.freeForAllOnly ? 16 : 0;
            if (occupied) tier += 8;
            if (age < .65f) tier += 4;
            float score = Random.Range(0f, spawnRandomness) - Mathf.Max(0f, 6f - age) * 3f;
            if (heist)
            {
                float own = Vector3.Distance(body, ObjectiveHomes[team]);
                float enemy = Vector3.Distance(body, ObjectiveHomes[1 - team]);
                if (!CapObjectiveRules.SafeHeistSpawn(own, enemy)) tier += 2;
                score += CapObjectiveRules.HeistSpawnBias(own, enemy);
            }
            if (tier > bestTier) continue;
            if (team >= 0)
            {
                // Respect explicit authoring. On untagged arenas keep the central band neutral.
                float bias = anchors ? Vector3.Distance(body, b) - Vector3.Distance(body, a) : 0f;
                int home = side != null ? side.team : bias > 8f ? 0 : bias < -8f ? 1 : -1;
                if (home == team) score += ownSideSpawnBonus;
            }
            // Deployment may precede navmesh completion. Keep the opening wave off the
            // intended homes too, then prefer the actual validated positions.
            if (protectSites && !CapObjectivesReady)
            {
                bool near = IsGoldenCap ? (body - middle).sqrMagnitude < 25f :
                    (body - a).sqrMagnitude < 25f || (body - b).sqrMagnitude < 25f;
                if (near) score -= 45f;
            }
            else score -= SpawnObjectivePenalty(body);
            float danger = 0f;
            foreach (var death in recentSpawnDeaths)
                if ((body - death.Position).sqrMagnitude < 64f)
                    danger = Mathf.Max(danger, 9f - (tick - death.Tick) * dt);
            score -= danger * 2.5f;
            if (spawnThreats.Count > 0)
            {
                Vector3 eye = body + Vector3.up * Player.HeadHeight;
                float closest = float.MaxValue;
                foreach (Vector3 enemy in spawnThreats) closest = Mathf.Min(closest, (eye - enemy).sqrMagnitude);
                if (closest < 36f) tier++;
                if (tier > bestTier) continue;
                score += Mathf.Min(45f, Mathf.Sqrt(closest));
                // Visibility can only lower the score. Skip probes for losing candidates.
                if (tier == bestTier && score <= bestScore) continue;
                if (SpawnVisible(eye, spawnThreats, sightMask)) score -= spawnSightPenalty;
                else score -= ExitExposure(point, eye, sightMask);
            }
            if (tier == bestTier && score <= bestScore) continue;
            bestTier = tier;
            bestScore = score;
            best = point;
        }
        if (best != null) spawnUsedAt[best] = tick;
        return best;
    }

    // Host only: tells every client to spawn its own ragdoll for a player who just died. The ragdolls
    // aren't networked objects: each client simulates its copy locally, so they never fight a network sync.
    // actor: the dead player's PlayerId, which picks their hat and its colour. capDrops: Cap Grab is
    // dropping their cap as a pickup (DropCap), so the body has none: the pickup is the cap.
    public void SpawnRagdoll(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 hitDirection, Vector3 hitOffset, float knockback, bool headshot, int actor, int launchSeed, bool capDrops = false, bool snatched = false, int recordedHat = -2)
    {
        RPC_SpawnRagdoll(position, rotation, velocity, hitDirection, hitOffset, knockback, headshot, actor, launchSeed, capDrops, snatched, recordedHat);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_SpawnRagdoll(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 hitDirection, Vector3 hitOffset, float knockback, NetworkBool headshot, int actor, int launchSeed, NetworkBool capDrops, NetworkBool snatched, int recordedHat)
    {
        FpsCounter.MarkEvent(FpsCounter.KillEvent);
        int hat = capDrops ? DeadPlayer.NoHat : recordedHat >= 0 ? recordedHat : GetPlayerHat(actor);
        // Camera targets and a hat that will be destroyed by the snatch animation must not
        // be recycled into a later death while another system still holds their reference.
        DeadPlayer dead = DeadPlayer.Acquire(position, rotation, PlayerCap.ColorFor(actor), IsTeamMode,
            hat, headshot, actor != LocalActor && !snatched, GetDroneSkin(actor));
        if (dead != null)
        {
            dead.Launch(velocity, hitDirection, hitOffset, knockback, headshot, PlayerCap.ColorFor(actor), hat, launchSeed);
            // Snatched: the cap stays on until the snatcher's hand gets there (DroneHands.SnatchReach)
            if (snatched) dead.LoseCap(DroneHands.SnatchReach - 0.06f, 0.08f);
            // Your own body: the death camera watches it fly
            if (actor == LocalActor)
            {
                DeathCam.Follow(dead.FocusPoint);
                localDeadBody = dead;
            }
        }

        // An ordinary kill shorts the drone out where the bullet hit; a cap shot has its own, bigger burst
        if (!headshot) KillSpark.SpawnDestruction(position + hitOffset, hitDirection, PlayerCap.ColorFor(actor));
    }
}
