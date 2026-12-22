// Outbreak's AI Director (rules in Core/DirectorRules), host only unless noted. It keeps a stress level for
// each survivor from the damage they take, going down and infected close by, and paces a paced wave from it:
// quicker spawns while the squad is calm, and a relax (the wave's LULL stage) once someone has held at the
// peak, until the squad has calmed down and thinned the field. From DirectorRules.SpecialFirstWave it sends
// special infected on its own timer, outside the wave's composition: the Spitter (acid pools, burned here
// every pulse), the Bloater (bile marks survivors for every infected and calls a horde onto them) and the
// Latcher (only those it sent count against its special slots, not a wave's own Latchers). Acid, bile and
// the horde's remaining count are not carried through host migration (stress restarts at zero); the
// fight's relax and special counts are. Every machine draws the acid pools and the bile on a survivor
// (cosmetic RPCs) and gets the first-sighting callouts. An infected's death and burst effects are also
// sent from here (cosmetic RPCs), because the enemy itself is despawned in the tick it dies.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    [Networked] private byte DirectorRelaxes { get; set; }
    [Networked] private int DirectorPeakTicks { get; set; }
    [Networked] private int DirectorSpecials { get; set; }
    [Networked] private TickTimer DirectorSpecialTimer { get; set; }
    [Networked] private int DirectorHordePending { get; set; }
    [Networked] private int DirectorHordeIndex { get; set; }
    [Networked] private TickTimer DirectorHordeTimer { get; set; }
    [Networked] private TickTimer DirectorHordeCooldown { get; set; }
    [Networked] private PlayerRef DirectorHordeTarget { get; set; }
    [Networked] private Vector3 DirectorHordeFocus { get; set; }

    private struct SurvivorStress
    {
        public float stress, sinceHurt;
        public int health;
        public bool downed;
    }

    private struct AcidPool
    {
        public Vector3 center;
        public float radius;
        public int endTick, nextTick, damage;
    }

    // Host
    private readonly Dictionary<PlayerRef, SurvivorStress> directorStress = new Dictionary<PlayerRef, SurvivorStress>();
    private float directorSquadStress;
    private readonly Dictionary<PlayerRef, int> nextAcidTick = new Dictionary<PlayerRef, int>();
    private readonly List<AcidPool> acidPools = new List<AcidPool>();
    // The survivors as an acid pulse began (burning one can change Player.All)
    private readonly List<Player> acidSurvivors = new List<Player>();
    private readonly Dictionary<PlayerRef, int> biledUntilTick = new Dictionary<PlayerRef, int>();
    // Every machine, cosmetic
    private readonly Dictionary<PlayerRef, float> biledShownUntil = new Dictionary<PlayerRef, float>();
    private readonly Dictionary<PlayerRef, Renderer> bileMarks = new Dictionary<PlayerRef, Renderer>();
    private int seenSpecials;

    // Host, as a wave or operation encounter starts
    private void DirectorFightStarted()
    {
        DirectorRelaxes = 0;
        DirectorPeakTicks = 0;
        DirectorSpecials = 0;
        DirectorSpecialTimer = TickTimer.None;
        DirectorHordePending = 0;
        DirectorHordeIndex = 0;
        DirectorHordeTimer = TickTimer.None;
        DirectorHordeTarget = PlayerRef.None;
        directorStress.Clear();
        directorSquadStress = 0f;
        acidPools.Clear();
        nextAcidTick.Clear();
        if (biledUntilTick.Count > 0)
        {
            biledUntilTick.Clear();
            RPC_ClearBile();
        }
    }

    // Host, every tick of an active wave or encounter with a survivor up
    private void TickCoopDirector()
    {
        TickSurvivorStress();
        TickAcidPools();
        TickDirectorHorde();
        TickDirectorSpecials();
    }

    private void TickSurvivorStress()
    {
        float dt = Runner.DeltaTime;
        float squad = 0f;
        foreach (Player survivor in Player.All)
        {
            if (survivor == null || survivor.Object == null || !survivor.Object.IsValid || survivor.IsDead) continue;
            if (!directorStress.TryGetValue(survivor.Owner, out SurvivorStress entry))
                entry = new SurvivorStress { health = survivor.Health, sinceHurt = DirectorRules.DecayDelay };
            if (survivor.Health < entry.health)
            {
                entry.stress = DirectorRules.AddDamage(entry.stress, entry.health - survivor.Health, survivor.MaxHealthNow);
                entry.sinceHurt = 0f;
            }
            else entry.sinceHurt += dt;
            bool downed = survivor.IsDowned;
            if (downed && !entry.downed)
            {
                entry.stress = Mathf.Min(1f, entry.stress + DirectorRules.DownedStress);
                entry.sinceHurt = 0f;
            }
            entry.downed = downed;
            entry.health = survivor.Health;
            int nearby = 0;
            Vector3 at = survivor.transform.position;
            foreach (InfectedDrone enemy in InfectedDrone.All)
                if (enemy != null && !enemy.IsDead && enemy.Kind != InfectedKind.EnergyNode
                    && (enemy.transform.position - at).sqrMagnitude < DirectorRules.NearbyRadius * DirectorRules.NearbyRadius
                    && ++nearby >= DirectorRules.NearbyCap) break;
            entry.stress = DirectorRules.Step(entry.stress, nearby, entry.sinceHurt, dt);
            directorStress[survivor.Owner] = entry;
            Weapon weapon = survivor.OwnWeapon;
            float pressure = downed || weapon == null || weapon.Object == null || !weapon.Object.IsValid ? 0f
                : DirectorRules.ResourcePressure((float)survivor.Health / Mathf.Max(1, survivor.MaxHealthNow),
                    weapon.EnergyFraction, weapon.GrenadeCount);
            squad = Mathf.Max(squad, Mathf.Clamp01(entry.stress + pressure));
        }
        directorSquadStress = squad;
        if (squad >= DirectorRules.PeakAt) DirectorPeakTicks++;
        else DirectorPeakTicks = 0;
    }

    // Host, from SpawnCoopWave: the paced wave's stage (the relax and the surge) and its build-up spawn
    // interval. False: hold spawning this tick (relaxing).
    private bool DirectorPace(bool paced, int total, ref float interval)
    {
        WaveStage = DirectorRules.NextStage(WaveStage, paced, InfectedSpawnIndex, total);
        if (paced && (WaveStage == WaveRules.StageBuildUp || WaveStage == WaveRules.StageAfterLull)
            && DirectorRules.ShouldRelax(DirectorPeakTicks * Runner.DeltaTime, DirectorRelaxes, InfectedSpawnIndex, total))
        {
            WaveStage = WaveRules.StageLull;
            WaveLullTicks = 0;
            DirectorRelaxes++;
            PacingMark($"director relax {DirectorRelaxes} at {InfectedSpawnIndex}/{total} spawned");
        }
        if (WaveStage == WaveRules.StageLull)
        {
            WaveLullTicks++;
            if (!DirectorRules.RelaxOver(WaveLullTicks * Runner.DeltaTime, directorSquadStress, InfectedAlive, CoopSquadSize)) return false;
            WaveStage = WaveRules.StageAfterLull;
            DirectorPeakTicks = 0;
            InfectedSpawnTimer = TickTimer.None;
        }
        if (WaveStage == WaveRules.StageSurge) interval *= WaveRules.SurgeIntervalScale;
        else if (paced) interval *= DirectorRules.SpawnIntervalScale(directorSquadStress);
        return true;
    }

    // The quest boss's fights are its own; specials come while a fight is still coming in or a hold runs
    private bool DirectorFightOpen => !CoopQuestWave && !(IsOperation && ActiveEncounter == OperationEncounter.PatientZero)
        && (InfectedToSpawn > 0 || (IsOperation && OperationRules.IsHold(ActiveEncounter) && (HoldFlags & (HoldDoneFlag | HoldFailedFlag)) == 0));

    private void TickDirectorSpecials()
    {
        if (!DirectorSpecialTimer.IsRunning)
        {
            DirectorSpecialTimer = TickTimer.CreateFromSeconds(Runner, DirectorRules.SpecialOpening);
            return;
        }
        if (!DirectorSpecialTimer.Expired(Runner)) return;
        int alive = 0, mask = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead || !DirectorRules.IsSpecial(enemy.Kind)) continue;
            mask |= 1 << (int)enemy.Kind;
            if (DirectorRules.TakesSpecialSlot(enemy.Kind, enemy.DirectorSpecial)) alive++;
        }
        bool relaxing = WaveStage == WaveRules.StageLull;
        if (!DirectorRules.CanSendSpecial(ScalingWave, DirectorFightOpen, relaxing, directorSquadStress, alive, CoopSquadSize)
            || SpawnSlots(1) <= 0 || !BotNavigation.Ready || !TryInfectedSpawn(out Vector3 position, null, false, false))
        {
            DirectorSpecialTimer = TickTimer.CreateFromSeconds(Runner, 3f);
            return;
        }
        InfectedKind kind = DirectorRules.PickSpecial(OutbreakRunSeed + FightKey, ScalingWave, DirectorSpecials, mask);
        if (!SpawnInfected(kind, position, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, OutbreakModifier, OutbreakFinalWave), directorSpecial: true))
        {
            DirectorSpecialTimer = TickTimer.CreateFromSeconds(Runner, 3f);
            return;
        }
        DirectorSpecials++;
        DirectorSpecialTimer = TickTimer.CreateFromSeconds(Runner, DirectorRules.SpecialInterval(OutbreakDifficulty));
        PacingMark($"director sent a {kind.ToString().ToLowerInvariant()} (stress {directorSquadStress:0.00})");
    }

    #region Acid

    // Host: a Spitter's acid lands (snapped to the floor below) and burns survivors in it every pulse
    internal void SpawnAcid(Vector3 point, float radius, float seconds, int damage)
    {
        if (!HasStateAuthority || !CoopCombatActive) return;
        Vector3 center = BotNavigation.Snap(point, 3f, out Vector3 ground) ? ground : point;
        int pulse = Mathf.Max(1, Mathf.RoundToInt(InfectedRules.AcidPulseSeconds / Runner.DeltaTime));
        acidPools.Add(new AcidPool
        {
            center = center, radius = radius, damage = damage,
            nextTick = Runner.Tick.Raw + pulse,
            endTick = Runner.Tick.Raw + Mathf.CeilToInt(seconds / Runner.DeltaTime),
        });
        RPC_Acid(center, radius, seconds);
    }

    private void TickAcidPools()
    {
        int tick = Runner.Tick.Raw;
        int pulse = Mathf.Max(1, Mathf.RoundToInt(InfectedRules.AcidPulseSeconds / Runner.DeltaTime));
        for (int i = acidPools.Count - 1; i >= 0; i--)
        {
            AcidPool pool = acidPools[i];
            if (tick >= pool.endTick) { acidPools.RemoveAt(i); continue; }
            if (tick < pool.nextTick) continue;
            pool.nextTick = tick + pulse;
            acidPools[i] = pool;
            acidSurvivors.Clear();
            acidSurvivors.AddRange(Player.All);
            foreach (Player survivor in acidSurvivors)
            {
                if (!InAcid(survivor, pool)) continue;
                // Staggered pools also share one damage interval per survivor.
                if (nextAcidTick.TryGetValue(survivor.Owner, out int next) && tick < next) continue;
                nextAcidTick[survivor.Owner] = tick + pulse;
                survivor.TakeDamage(pool.damage, PlayerRef.None, "SPITTER ACID", false, Vector3.up, Vector3.up * 0.3f, pool.center);
            }
        }
    }

    private static bool InAcid(Player survivor, AcidPool pool)
    {
        if (survivor == null || survivor.Object == null || !survivor.Object.IsValid || survivor.IsDead || survivor.IsDowned) return false;
        Vector3 offset = survivor.transform.position - pool.center;
        return offset.y > -1f && offset.y < 2.2f && offset.x * offset.x + offset.z * offset.z <= pool.radius * pool.radius;
    }

    // Host, for squad bots: an acid pool they're standing in (or at the edge of)
    internal bool TryAcidHazard(Vector3 feet, out Vector3 center, out float radius)
    {
        foreach (AcidPool pool in acidPools)
        {
            Vector3 offset = feet - pool.center;
            if (Mathf.Abs(offset.y) > 2.5f || offset.x * offset.x + offset.z * offset.z > (pool.radius + 0.8f) * (pool.radius + 0.8f)) continue;
            center = pool.center;
            radius = pool.radius;
            return true;
        }
        center = default;
        radius = 0f;
        return false;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Acid(Vector3 center, float radius, float seconds)
    {
        Color acid = InfectedDrone.AccentColor(InfectedKind.Spitter);
        InfectedFx.Pool(center, radius, acid, seconds);
        KillSpark.SpawnSmall(center + Vector3.up * 0.2f, Vector3.up * 2f, acid, 5);
        GameSfx.PlayAt(GameSfx.Slide, center, 0.082f, 30f, 0.55f);
    }

    #endregion

    #region Bile and hordes

    // Host: these survivors were biled; every infected goes for them, and (unless one was called lately)
    // a horde comes for the first of them
    internal void BileSurvivors(List<PlayerRef> victims, Vector3 at)
    {
        if (!HasStateAuthority || !CoopCombatActive || victims.Count == 0) return;
        int until = Runner.Tick.Raw + Mathf.CeilToInt(InfectedRules.BileSeconds / Runner.DeltaTime);
        foreach (PlayerRef victim in victims)
        {
            biledUntilTick[victim] = until;
            RPC_Biled(victim);
        }
        if (!DirectorHordeCooldown.ExpiredOrNotRunning(Runner)) return;
        DirectorHordeCooldown = TickTimer.CreateFromSeconds(Runner, DirectorRules.HordeCooldown);
        DirectorHordePending = Mathf.Max(DirectorHordePending, DirectorRules.HordeSize(CoopSquadSize, OutbreakDifficulty));
        DirectorHordeTarget = victims[0];
        DirectorHordeFocus = at;
        DirectorHordeTimer = TickTimer.None;
        PacingMark($"bile horde of {DirectorHordePending} called");
        RPC_Horde();
    }

    // Host: a called horde still has infected to come (the fight doesn't end before they have)
    private bool DirectorHordeComing => DirectorHordePending > 0;

    // Host: whether every infected should go for this survivor first
    internal bool IsBiled(PlayerRef player) =>
        HasStateAuthority && Runner != null && biledUntilTick.TryGetValue(player, out int until) && Runner.Tick.Raw < until;

    private void TickDirectorHorde()
    {
        if (DirectorHordePending <= 0 || !DirectorHordeTimer.ExpiredOrNotRunning(Runner) || !BotNavigation.Ready) return;
        DirectorHordeTimer = TickTimer.CreateFromSeconds(Runner, DirectorRules.HordeBurstSeconds);
        Player target = Player.FindPlayer(DirectorHordeTarget);
        Vector3 focus = target != null && !target.IsDead && !target.IsDowned ? target.transform.position : DirectorHordeFocus;
        int count = SpawnSlots(Mathf.Min(DirectorHordePending, InfectedRules.DifficultyFor(OutbreakDifficulty).burst));
        for (int i = 0; i < count; i++)
        {
            // Nowhere to come from: the horde is called off rather than holding the fight open
            if (!TryInfectedSpawn(out Vector3 position, focus, false, false) && !TryInfectedSpawn(out position, null, false, true))
            {
                DirectorHordePending = 0;
                break;
            }
            InfectedKind kind = DirectorRules.HordeKind(DirectorHordeIndex, ScalingWave);
            if (!SpawnInfected(kind, position, InfectedRules.Health(kind, ScalingWave, OutbreakDifficulty, OutbreakModifier, OutbreakFinalWave))) break;
            DirectorHordeIndex++;
            DirectorHordePending--;
        }
    }

    // Ordered with RPC_Biled even if clients skip the preparation phase between snapshots.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ClearBile()
    {
        biledShownUntil.Clear();
        foreach (Renderer mark in bileMarks.Values)
            if (mark != null) mark.enabled = false;
        nextCoopSummaryRefresh = 0f;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Biled(PlayerRef victim)
    {
        biledShownUntil[victim] = Time.time + InfectedRules.BileSeconds;
        if (victim == Runner.LocalPlayer)
        {
            FeedbackUI.Callout("BILED", "EVERY INFECTED IS COMING FOR YOU  /  STICK WITH YOUR SQUAD", 2, false, false, priority: HudAttention.Priority.Urgent);
            GameSfx.Play2D(GameSfx.Alert, 0.04f, 0.7f);
        }
        else ShowMessage($"{CoopName(victim)} IS BILED  /  COVER THEM", PopupQueue.Kind.Urgent);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Horde()
    {
        ShowMessage("HORDE INCOMING  /  BACK TO BACK", PopupQueue.Kind.Urgent);
        GameSfx.Play2D(GameSfx.InfectedScreech, 0.067f, 0.55f);
    }

    // Every machine, every frame: a pulsing bile mark under each biled survivor
    private void UpdateBileMarks()
    {
        if (biledShownUntil.Count == 0) return;
        Color bile = InfectedDrone.AccentColor(InfectedKind.Bloater) * 1.8f;
        float alpha = 0.6f + 0.3f * Mathf.Sin(Time.time * 8f * InfectedFx.Motion);
        foreach (KeyValuePair<PlayerRef, float> entry in biledShownUntil)
        {
            bileMarks.TryGetValue(entry.Key, out Renderer mark);
            Player survivor = Player.FindPlayer(entry.Key);
            bool show = Time.time < entry.Value && OutbreakPhase == CoopPhase.WaveActive
                && survivor != null && !survivor.IsDead && !survivor.IsDowned;
            if (show && mark == null)
            {
                mark = InfectedFx.CreateMarking(null, "Bile Mark");
                bileMarks[entry.Key] = mark;
            }
            if (mark == null) continue;
            if (show) InfectedFx.Place(mark, survivor.transform.position + Vector3.up * 0.05f, 1.4f, bile, InfectedFx.Sigil, 0f, alpha, 2f);
            else if (mark.enabled) mark.enabled = false;
        }
    }

    #endregion

    // Every machine, as a special appears: its cry where it is, and the first of each kind in a
    // run says what it does
    internal void NoteSpecialSeen(InfectedKind kind, Vector3 position)
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        GameSfx.PlayAt(GameSfx.SpecialVoice(kind), position + Vector3.up, 0.15f, 70f, 1f);
        int bit = 1 << (int)kind;
        if ((seenSpecials & bit) != 0) return;
        seenSpecials |= bit;
        ShowMessage(kind == InfectedKind.Spitter ? "SPITTER  /  LOBS ACID: GET OUT OF THE GREEN"
            : kind == InfectedKind.Latcher ? "LATCHER  /  SHOOT IT OFF THEIR BACK"
            : "BLOATER  /  BURSTS IN BILE THAT DRAWS THE HORDE: POP IT FROM RANGE",
            PopupQueue.Kind.Urgent);
    }

    #region Infected death effects

    // Host, from InfectedDrone as it dies: its body and effects on every machine. Sent here rather than on
    // the enemy, which is despawned this tick (an RPC on it could arrive after it has gone).
    internal void InfectedDeath(InfectedDrone infected, Vector3 direction, Vector3 offset, bool capshot, bool snatched)
    {
        RPC_InfectedDeath(infected.Object.Id, infected.transform.position, direction, offset, (byte)infected.Kind, capshot, snatched, infected.QuestBoss);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_InfectedDeath(NetworkId id, Vector3 position, Vector3 direction, Vector3 offset, byte kind, NetworkBool capshot, NetworkBool snatched, NetworkBool questBoss)
    {
        if (Runner.TryFindObject(id, out NetworkObject found) && found.TryGetComponent(out InfectedDrone infected))
            infected.ShowDeath(direction, offset, capshot, snatched);
        // This machine's copy has gone already: no body to dress, only the burst where it was
        else InfectedDrone.ShowDeathAt(position, direction, (InfectedKind)kind, capshot && questBoss);
    }

    // Host, from InfectedDrone: an Overloader's blast, a Bloater's bile (by kind) or a Volatile elite's burst
    internal void InfectedBurst(Vector3 center, InfectedKind kind, EliteAffix elite = EliteAffix.None)
    {
        RPC_InfectedBurst(center, (byte)kind, (byte)elite);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_InfectedBurst(Vector3 center, byte kind, byte elite)
    {
        InfectedDrone.ShowBurst(center, (InfectedKind)kind, (EliteAffix)elite);
    }

    #endregion

    private void SaveCoopDirector(MigrationCarry saved)
    {
        saved.coopDirectorRelaxes = DirectorRelaxes;
        saved.coopDirectorSpecials = DirectorSpecials;
    }

    private void RestoreCoopDirector(MigrationCarry saved)
    {
        DirectorRelaxes = saved.coopDirectorRelaxes;
        DirectorSpecials = saved.coopDirectorSpecials;
    }
}
