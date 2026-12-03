// Outbreak foundation: host-only wave pacing and survivor recovery; replicated phases drive the HUD.
// Enemies have their own network prefab and never consume player or competitive-bot slots.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    public bool IsCoop => mode == MatchMode.Outbreak;
    public bool CoopCombatActive => IsCoop && State == GameState.Playing && OutbreakPhase == CoopPhase.WaveActive;
    internal bool CoopMigrationPaused => coopResumeGrace.IsRunning && !coopResumeGrace.Expired(Runner);

    [Networked] public CoopPhase OutbreakPhase { get; set; }
    [Networked] public int OutbreakWave { get; set; }
    [Networked] private int InfectedToSpawn { get; set; }
    [Networked] private int InfectedAlive { get; set; }
    [Networked] private TickTimer CoopDeadline { get; set; }
    [Networked] private TickTimer InfectedSpawnTimer { get; set; }

    private NetworkObject infectedPrefab;
    private TickTimer coopResumeGrace;
    private bool coopSetupErrorShown;
    private List<InfectedCarry> pendingInfectedRestore;
    private HashSet<int> returningSurvivors;
    private string shownCoopLabel;
    private CoopPhase announcedCoopPhase;
    private int announcedCoopWave;

    private void InitializeCoop()
    {
        if (!IsCoop || !HasStateAuthority) return;
        infectedPrefab = Resources.Load<NetworkObject>(InfectedDrone.ResourceName);
        if (infectedPrefab == null)
            Debug.LogError("Outbreak: Infected Drone network prefab is missing. Reimport Assets/Editor/OutbreakSetup.cs.");
        BotNavigation.Build(spawnPoints);
    }

    private void TickCoop()
    {
        if (!IsCoop || !Runner.IsForward || State != GameState.Playing) return;
        // A missing enemy prefab is a setup error, not a lost match: say so once and hold the match
        // (it used to end it at once as a wave-0 defeat)
        if (infectedPrefab == null) infectedPrefab = Resources.Load<NetworkObject>(InfectedDrone.ResourceName);
        if (infectedPrefab == null)
        {
            if (!coopSetupErrorShown) RPC_CoopError("OUTBREAK ENEMY PREFAB IS MISSING (CAPSHOTS > SET UP OUTBREAK)");
            coopSetupErrorShown = true;
            return;
        }
        if (pendingInfectedRestore != null)
        {
            foreach (InfectedCarry enemy in pendingInfectedRestore)
            {
                Runner.Spawn(infectedPrefab, enemy.position, enemy.rotation, PlayerRef.None, (_, body) =>
                {
                    InfectedDrone infected = body.GetComponent<InfectedDrone>();
                    infected.Health = enemy.health;
                    infected.Telegraphing = enemy.telegraphing;
                    infected.AttackTimer = TickTimer.CreateFromSeconds(Runner, enemy.attackLeft);
                });
            }
            pendingInfectedRestore = null;
        }
        InfectedAlive = InfectedDrone.All.Count;
        if (OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat)
        {
            EndMatch();
            return;
        }

        if (OutbreakPhase == CoopPhase.Inactive)
        {
            BeginCoopPreparation();
            return;
        }

        if (OutbreakPhase == CoopPhase.Preparing)
        {
            if (!CoopDeadline.Expired(Runner) || pendingSpawns.Count > 0 || !BotNavigation.Ready) return;
            if (LivingSurvivors() == 0) return;
            OutbreakWave++;
            InfectedToSpawn = WaveRules.Budget(OutbreakWave, Mathf.Clamp(Stats.Count, 1, WaveRules.MaxSurvivors));
            OutbreakPhase = CoopPhase.WaveActive;
            InfectedSpawnTimer = TickTimer.None;
            return;
        }
        if (OutbreakPhase != CoopPhase.WaveActive) return;
        if (CoopMigrationPaused) return;
        if (LivingSurvivors() == 0)
        {
            // FinishDeath counts the final death and removes its body on the following tick.
            if (pendingSpawns.Count > 0 || Player.All.Count > 0) return;
            OutbreakPhase = CoopPhase.Defeat;
            EndMatch();
            return;
        }
        if (InfectedToSpawn == 0 && InfectedAlive == 0)
        {
            if (OutbreakWave == WaveRules.FinalWave)
            {
                OutbreakPhase = CoopPhase.Victory;
                EndMatch();
            }
            else BeginCoopPreparation();
            return;
        }
        if (!BotNavigation.Ready || !InfectedSpawnTimer.ExpiredOrNotRunning(Runner)) return;
        InfectedSpawnTimer = TickTimer.CreateFromSeconds(Runner, WaveRules.SpawnInterval);
        int count = WaveRules.SpawnCount(InfectedToSpawn, InfectedAlive);
        for (int i = 0; i < count; i++)
        {
            if (!TryInfectedSpawn(out Vector3 position)) break;
            Runner.Spawn(infectedPrefab, position, Quaternion.identity);
            InfectedToSpawn--;
            InfectedAlive++;
        }
    }

    private int LivingSurvivors()
    {
        int alive = 0;
        foreach (Player player in Player.All)
        {
            if (player != null && player.Object != null && player.Object.IsValid && !player.IsDead && !player.IsBot) alive++;
        }
        return alive;
    }

    private void BeginCoopPreparation()
    {
        OutbreakPhase = CoopPhase.Preparing;
        CoopDeadline = TickTimer.CreateFromSeconds(Runner, WaveRules.PreparationSeconds);
        foreach (PlayerRef player in StatsKeys())
        {
            Player body = Player.FindPlayer(player);
            if (body == null || body.IsDead) ScheduleSpawn(player);
            else body.RecoverForCoop();
        }
    }

    private bool TryInfectedSpawn(out Vector3 position)
    {
        position = default;
        float best = float.MinValue;
        bool found = false;
        // Existing spawn markers, snapped to the same walkable mesh used by competitive bots.
        foreach (Transform point in spawnPoints)
        {
            if (point == null || !BotNavigation.Snap(point.position, 4f, out Vector3 ground)) continue;
            bool occupied = false;
            foreach (InfectedDrone enemy in InfectedDrone.All)
            {
                if (enemy != null && !enemy.IsDead && (enemy.transform.position - ground).sqrMagnitude < 1f)
                {
                    occupied = true;
                    break;
                }
            }
            if (occupied) continue;
            bool reachable = false;
            float nearest = float.MaxValue;
            foreach (Player player in Player.All)
            {
                if (player == null || player.IsDead || player.Object == null || !player.Object.IsValid) continue;
                nearest = Mathf.Min(nearest, (player.transform.position - ground).sqrMagnitude);
                if (!reachable)
                    reachable = BotNavigation.FindPath(ground, player.transform.position, coopSpawnPath, out bool complete) && complete;
            }
            if (!reachable || nearest < 4f * 4f) continue;
            // Break distance ties deterministically.
            float score = nearest + ((Runner.Tick.Raw + InfectedToSpawn * 17 + point.GetSiblingIndex() * 31) & 31);
            if (score <= best) continue;
            best = score;
            position = ground + Vector3.up * 0.1f;
            found = true;
        }
        return found;
    }

    private readonly UnityEngine.AI.NavMeshPath coopSpawnPath = new UnityEngine.AI.NavMeshPath();

    internal void ReplaceStrandedInfected()
    {
        if (HasStateAuthority && CoopCombatActive) InfectedToSpawn++;
    }

    internal void InfectedKilled(PlayerRef attacker, string weapon, bool capshot)
    {
        if (!HasStateAuthority || !CoopCombatActive || !Stats.ContainsKey(attacker)) return;
        ChangeStats(attacker, 1, 0);
        if (capshot) CountCapshot(attacker);
        CountForAwards(attacker, PlayerRef.None, weapon, capshot, 0, 0, false, false);
        RPC_CoopElimination(attacker, weapon, capshot);
    }

    private void UpdateCoopHud()
    {
        if (!IsCoop) return;
        string label = OutbreakPhase == CoopPhase.Preparing
            ? $"NEXT WAVE IN {Mathf.CeilToInt(CoopDeadline.RemainingTime(Runner) ?? 0f)}"
            : OutbreakPhase == CoopPhase.WaveActive ? $"{InfectedAlive + InfectedToSpawn} INFECTED REMAIN"
            : OutbreakPhase == CoopPhase.Victory ? "CORRUPTION CONTAINED"
            : OutbreakPhase == CoopPhase.Defeat ? "SQUAD ELIMINATED" : "SURVIVE TOGETHER";
        if (shownCoopLabel != label)
        {
            shownCoopLabel = label;
            RefreshScoreStrip();
        }
        if (announcedCoopPhase == OutbreakPhase && announcedCoopWave == OutbreakWave) return;
        announcedCoopPhase = OutbreakPhase;
        announcedCoopWave = OutbreakWave;
        if (OutbreakPhase == CoopPhase.WaveActive) ShowMessage($"OUTBREAK  /  WAVE {OutbreakWave}");
        else if (OutbreakPhase == CoopPhase.Preparing)
            ShowMessage(OutbreakWave == 0 ? "PREPARE YOUR DRONES" : $"WAVE {OutbreakWave} CLEAR  /  SQUAD RECOVERED");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopElimination([RpcTarget] PlayerRef target, string weapon, NetworkBool capshot)
    {
        Summary.Kill(weapon, capshot);
        FeedbackUI.KillAnnounced("INFECTED", capshot, 0, weapon == SnatchWeaponName);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopDeath([RpcTarget] PlayerRef target)
    {
        Summary.Died();
        FeedbackUI.Died();
        ShowMessage(CoopCombatActive ? "ELIMINATED / RETURNING NEXT WAVE" : "RECOVERING DRONE");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CoopError(string message)
    {
        Debug.LogError(message);
        ShowMessage(message, PopupQueue.Kind.Urgent);
    }

    private struct InfectedCarry
    {
        public Vector3 position;
        public Quaternion rotation;
        public int health;
        public bool telegraphing;
        public float attackLeft;
    }

    private void SaveCoop(MigrationCarry saved)
    {
        if (!IsCoop) return;
        saved.coopPhase = OutbreakPhase;
        saved.coopWave = OutbreakWave;
        saved.coopRemaining = InfectedToSpawn;
        saved.coopPreparationLeft = CoopDeadline.RemainingTime(Runner) ?? 0f;
        saved.coopSurvivors = new HashSet<int>();
        foreach (Player player in Player.All)
        {
            if (player != null && !player.IsDead && player.Object != null && player.Object.IsValid)
                saved.coopSurvivors.Add(player.ActorId);
        }
        saved.infected = new List<InfectedCarry>();
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            saved.infected.Add(new InfectedCarry
            {
                position = enemy.transform.position, rotation = enemy.transform.rotation, health = enemy.Health,
                telegraphing = enemy.Telegraphing, attackLeft = enemy.AttackTimer.RemainingTime(Runner) ?? 0f,
            });
        }
    }

    private void RestoreCoop(MigrationCarry saved)
    {
        if (!IsCoop) return;
        OutbreakPhase = saved.coopPhase;
        OutbreakWave = saved.coopWave;
        InfectedToSpawn = saved.coopRemaining;
        CoopDeadline = TickTimer.CreateFromSeconds(Runner, saved.coopPreparationLeft);
        pendingInfectedRestore = saved.infected;
        returningSurvivors = saved.coopSurvivors;
        coopResumeGrace = TickTimer.CreateFromSeconds(Runner, 12f);
    }
}
