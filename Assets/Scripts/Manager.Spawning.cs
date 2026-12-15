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
    // this many metres farther from enemies. Maps without SpawnSide markers aren't affected.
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
        RecordReplayFx(KillReplayClip.FxSpawn, player.PlayerId, spawn.position - Vector3.up, Vector3.zero, Runner.Tick.Raw);
        if (IsBot(player)) SpawnBot(player, spawn);
        else Runner.Spawn(playerPrefabObject, spawn.position, spawn.rotation, player);
    }

    // Picks the spawn point farthest from living enemies, avoiding points an enemy can see. On maps whose
    // spawn points are marked with SpawnSide, a team prefers its own side and lane-only points are left
    // out of team modes.
    private Transform ChooseSpawnPoint(PlayerRef forPlayer)
    {
        if (spawnSides == null || spawnSides.Length != spawnPoints.Length)
        {
            spawnSides = new SpawnSide[spawnPoints.Length];
            for (int i = 0; i < spawnPoints.Length; i++) spawnSides[i] = spawnPoints[i] != null ? spawnPoints[i].GetComponent<SpawnSide>() : null;
        }
        bool teamMode = IsTeamMode;
        int team = teamMode ? (IsCapHeist && Stats.TryGet(forPlayer,out PlayerStats heistStats) ? heistStats.Team : GetTeam(forPlayer.PlayerId)) : -1;

        // The points this mode can use, and those on the player's own side
        List<Transform> usable = new List<Transform>(spawnPoints.Length);
        List<Transform> ownSide = new List<Transform>();
        for (int i = 0; i < spawnPoints.Length; i++)
        {
            SpawnSide side = spawnSides[i];
            if (teamMode && side != null && side.freeForAllOnly) continue;
            usable.Add(spawnPoints[i]);
            if (team >= 0 && side != null && side.team == team) ownSide.Add(spawnPoints[i]);
        }
        if (usable.Count == 0) usable.AddRange(spawnPoints);
        if (IsCapHeist && CapObjectivesReady && team >= 0 && team <= 1)
        {
            List<Transform> safe = usable.FindAll(p => p != null && CapObjectiveRules.SafeHeistSpawn(Vector3.Distance(p.position,ObjectiveHomes[team]), Vector3.Distance(p.position,ObjectiveHomes[1-team])));
            if (safe.Count >= 2) { usable=safe; ownSide.RemoveAll(p=>!usable.Contains(p)); }
        }

        List<Vector3> enemyEyes = new List<Vector3>();
        foreach (Player p in Player.All)
        {
            if (p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            if (p.Owner == forPlayer) continue;
            if (!AreEnemies(forPlayer.PlayerId, p.ActorId)) continue;
            enemyEyes.Add(p.normalCam != null ? p.normalCam.transform.position : p.transform.position + Vector3.up * 1.5f);
        }

        if (enemyEyes.Count == 0 || usable.Count <= 1)
        {
            // Nobody to avoid: anywhere on our own side, if the map has sides
            List<Transform> pool = ownSide.Count > 0 ? ownSide : usable;
            return pool[Random.Range(0, pool.Count)];
        }

        // Players' own bodies and glass walls shouldn't block line of sight
        int sightMask = ~((1 << Layers.RemotePlayer) | (1 << Layers.LocalPlayer) | (1 << Layers.Hitbox) | (1 << Layers.Glass) | (1 << Layers.Ragdoll));

        Transform best = usable[0];
        float bestScore = float.MinValue;

        foreach (Transform point in usable)
        {
            Vector3 eye = point.position + Vector3.up * 1.6f;
            float closest = float.MaxValue;
            bool seen = false;

            foreach (Vector3 enemy in enemyEyes)
            {
                closest = Mathf.Min(closest, Vector3.Distance(eye, enemy));
                if (!seen && !Physics.Linecast(eye, enemy, sightMask, QueryTriggerInteraction.Ignore)) seen = true;
            }

            float score = closest - (seen ? spawnSightPenalty : 0f) + Random.Range(0f, spawnRandomness);
            if (ownSide.Count > 0 && ownSide.Contains(point)) score += ownSideSpawnBonus;
            if (IsCapHeist && CapObjectivesReady && team >= 0 && team <= 1)
                score += CapObjectiveRules.HeistSpawnBias(Vector3.Distance(point.position,ObjectiveHomes[team]),Vector3.Distance(point.position,ObjectiveHomes[1-team]));
            if (score > bestScore)
            {
                bestScore = score;
                best = point;
            }
        }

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
        int hat = capDrops ? DeadPlayer.NoHat : recordedHat >= 0 ? recordedHat : GetPlayerHat(actor);
        // Camera targets and a hat that will be destroyed by the snatch animation must not
        // be recycled into a later death while another system still holds their reference.
        DeadPlayer dead = DeadPlayer.Acquire(position, rotation, PlayerCap.ColorFor(actor), IsTeamMode,
            hat, headshot, actor != LocalActor && !snatched);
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
