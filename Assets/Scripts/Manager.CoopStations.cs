// Outbreak's machines on Containment 09 (Core/StationRules): the six drone modifications, sold at every
// Workshop terminal (in the Workshop menu, Manager.CoopUpgrades.cs; older maps may still place them on
// wall stations), and the Observatory's Weapon Overcharger station, bought with personal Scrap at any
// point in the run, and the
// arc traps any survivor can pay to discharge rapidly for a while. Host: validates purchases (queued
// from RPCs and handled in TickCoopPower, like doors), owns trap boost and cooldown timers, applies
// station damage bonuses and the Overcharger's arcs (pistol ricochet, machine gun sustained fire,
// shotgun shockwave, sniper pierce, capshot burst at tier 3). Levels live in PlayerStats.Mods, so they
// follow rejoining and host migration; trap timers are carried through migration. Everyone: station
// emblems, prompts, install and arc sounds and sparks (cosmetic, from RPCs; RPC_OverchargeFx is
// unreliable).
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public class CoopMapStation
{
    public CoopMod kind;
    // Where a survivor stands to use it
    public Vector3 position;
    // The spinning emblem above it (cosmetic) and where it floats
    public Transform emblem;
    public Vector3 emblemRest;
    public StationMachine machine;
}

public partial class Manager
{
    public const string OverchargeWeaponName = "OVERCHARGE ARC";

    private const int MaxCoopTraps = 8;
    // How long a bought trap's discharge stays lit, in ticks
    private const int TrapBoostActiveTicks = 10;

    private struct OverchargeState
    {
        public int streak;
        public int lastHitTick;
        // The last tick a shotgun shockwave or capshot burst went off, so a spread of pellets over
        // several infected sets off just one of each
        public int lastShockwaveTick;
        public int lastCapBurstTick;
    }

    private enum OverchargeFx : byte
    {
        Arc = 0,
        Burst = 1,
        Spark = 2,
    }

    // Bought arc trap discharge cycles and their cooldowns, ticks remaining, by trap index
    [Networked, Capacity(MaxCoopTraps)] private NetworkArray<int> TrapBoostTicks => default;
    [Networked, Capacity(MaxCoopTraps)] private NetworkArray<int> TrapCooldownTicks => default;

    private readonly List<CoopMapStation> coopStations = new List<CoopMapStation>();
    private readonly List<StationMachine> workshopMachines = new List<StationMachine>();
    internal void SetWorkshopMachines(List<StationMachine> machines)
    {
        workshopMachines.Clear();
        if (machines != null) workshopMachines.AddRange(machines);
    }
    private readonly Dictionary<PlayerRef, byte> pendingStationRequests = new Dictionary<PlayerRef, byte>();
    // Modification kinds asked for at a Workshop terminal
    private readonly Dictionary<PlayerRef, byte> pendingWorkshopMods = new Dictionary<PlayerRef, byte>();
    private readonly Dictionary<PlayerRef, byte> pendingTrapRequests = new Dictionary<PlayerRef, byte>();
    // Host only, and host-local (restarts after migration): each attacker's Overcharger state
    private readonly Dictionary<PlayerRef, OverchargeState> overchargeStates = new Dictionary<PlayerRef, OverchargeState>();
    private readonly List<InfectedDrone> overchargeTargets = new List<InfectedDrone>();
    private readonly List<InfectedDrone> overchargeHit = new List<InfectedDrone>();
    private CoopMapStation promptStation;
    private bool promptStationReady;
    private CoopMapTrap promptTrap;
    private bool promptTrapReady;
    private bool[] trapWasActive = new bool[0];
    // Host only: who bought each trap's discharge, for its kill and damage credit (cleared by a migration,
    // like the consoles' owners)
    private readonly PlayerRef[] trapOwners = new PlayerRef[MaxCoopTraps];

    // The station colours, matching the map's "station_<kind>" glow materials (Tools/ContainmentMap)
    // Shared by every place that sells upgrades: Workshop beacons and the facility map's marks
    public static readonly Color UpgradeColor = new Color(0.76f, 0.59f, 1f);

    public static Color StationColor(CoopMod mod)
    {
        switch (mod)
        {
            case CoopMod.ShieldPlus: return new Color(0.353f, 0.706f, 1f);
            case CoopMod.QuickCharge: return new Color(1f, 0.835f, 0.29f);
            case CoopMod.Reboot: return new Color(0.431f, 0.941f, 0.557f);
            case CoopMod.Overdrive: return new Color(1f, 0.557f, 0.235f);
            case CoopMod.CapAmplifier: return new Color(1f, 0.388f, 0.847f);
            case CoopMod.AmmoForge: return new Color(0.753f, 0.549f, 1f);
            default: return new Color(0.486f, 0.957f, 1f);
        }
    }

    private static bool IsGunWeapon(string weapon) =>
        weapon == "Shotgun" || weapon == "Machine Gun" || weapon == "Sniper Rifle" || weapon == "Pistol";

    private void SetCoopStations(List<CoopMapStation> stations)
    {
        coopStations.Clear();
        if (stations != null)
        {
            foreach (CoopMapStation station in stations)
            {
                if (station.emblem != null) station.emblemRest = station.emblem.position;
                coopStations.Add(station);
            }
        }
        workshopMachines.Clear();
        pendingStationRequests.Clear();
        pendingWorkshopMods.Clear();
        pendingTrapRequests.Clear();
        promptStation = null;
        promptTrap = null;
        trapWasActive = new bool[coopTraps.Count];
    }

    private int TicksFor(float seconds) => Mathf.CeilToInt(seconds / Runner.DeltaTime);

    #region Host

    private void ProcessCoopStationRequests()
    {
        foreach (KeyValuePair<PlayerRef, byte> request in pendingStationRequests)
            BuyMod(request.Key, request.Value);
        pendingStationRequests.Clear();
        foreach (KeyValuePair<PlayerRef, byte> request in pendingWorkshopMods)
            BuyWorkshopMod(request.Key, request.Value);
        pendingWorkshopMods.Clear();
        foreach (KeyValuePair<PlayerRef, byte> request in pendingTrapRequests)
            ActivateTrap(request.Key, request.Value);
        pendingTrapRequests.Clear();
    }

    private bool CoopPurchasesOpen => IsCoop && !CoopMigrationPaused && State == GameState.Playing
        && OutbreakPhase != CoopPhase.Victory && OutbreakPhase != CoopPhase.Defeat;

    // The six drone modifications are sold at Workshops; the Overcharger keeps its own station
    public bool WorkshopSellsMod(CoopMod kind) => HasWorkshop && StationRules.IsValid((int)kind) && kind != CoopMod.Overcharger;

    private void BuyMod(PlayerRef player, byte index)
    {
        if (!CoopPurchasesOpen || index >= coopStations.Count) return;
        CoopMapStation station = coopStations[index];
        if (!PlayerNearObjective(player, station.position, StationRules.StationReach + CoopRules.ReachSlack)) return;
        InstallMod(player, station.kind, station.position);
    }

    private void BuyWorkshopMod(PlayerRef player, byte kind)
    {
        if (!CoopPurchasesOpen || !WorkshopSellsMod((CoopMod)kind) || !AtWorkshop(player, CoopRules.ReachSlack)) return;
        Player body = Player.FindPlayer(player);
        if (body != null) InstallMod(player, (CoopMod)kind, body.transform.position);
    }

    private void InstallMod(PlayerRef player, CoopMod kind, Vector3 at)
    {
        if (!StationRules.IsValid((int)kind) || !Stats.TryGet(player, out PlayerStats stats)) return;
        if (!StationRules.CanBuy(stats.Mods, kind, stats.Scrap, PowerRestored)) return;
        int price = StationRules.Cost(stats.Mods, kind);
        stats.Scrap -= price; stats.ScrapSpent += price;
        LedgerSpend(player, kind == CoopMod.Overcharger ? ScrapSink.Overcharger : ScrapSink.Mod, price);
        stats.Mods = StationRules.AddLevel(stats.Mods, kind);
        Stats.Set(player, stats);
        RPC_ModInstalled(player, (byte)kind, (byte)StationRules.Level(stats.Mods, kind), at);
    }

    private void ActivateTrap(PlayerRef player, byte index)
    {
        if (!CoopPurchasesOpen || index >= coopTraps.Count || index >= MaxCoopTraps
            || !Stats.TryGet(player, out PlayerStats stats)) return;
        if (!StationRules.CanActivateTrap(stats.Scrap, PowerRestored, OutbreakPhase == CoopPhase.WaveActive,
            TrapBoostTicks[index], TrapCooldownTicks[index])) return;
        Player body = Player.FindPlayer(player);
        float reach = StationRules.TrapReach + CoopRules.ReachSlack;
        if (body == null || body.IsDead || body.IsDowned
            || coopTraps[index].bounds.SqrDistance(body.transform.position) > reach * reach) return;
        stats.Scrap -= StationRules.TrapCost;
        stats.ScrapSpent += StationRules.TrapCost;
        LedgerSpend(player, ScrapSink.Trap, StationRules.TrapCost);
        Stats.Set(player, stats);
        TrapBoostTicks.Set(index, TicksFor(StationRules.TrapBoostSeconds));
        trapOwners[index] = player;
        RPC_TrapActivated(player, index);
    }

    // Host tick: bought discharge cycles run down (only in a fight, where they discharge), then the trap recharges
    private void TickCoopTrapTimers()
    {
        int count = Mathf.Min(coopTraps.Count, MaxCoopTraps);
        for (int i = 0; i < count; i++)
        {
            int boost = TrapBoostTicks[i];
            if (boost > 0)
            {
                if (OutbreakPhase != CoopPhase.WaveActive) continue;
                TrapBoostTicks.Set(i, boost - 1);
                if (boost == 1) TrapCooldownTicks.Set(i, TicksFor(StationRules.TrapCooldownSeconds));
            }
            else if (TrapCooldownTicks[i] > 0) TrapCooldownTicks.Set(i, TrapCooldownTicks[i] - 1);
        }
    }

    private bool TrapBoosted(int index) => index < MaxCoopTraps && TrapBoostTicks[index] > 0;

    private void SaveCoopTraps(MigrationCarry saved)
    {
        saved.coopTrapBoost = new int[MaxCoopTraps];
        saved.coopTrapCooldown = new int[MaxCoopTraps];
        for (int i = 0; i < MaxCoopTraps; i++)
        {
            saved.coopTrapBoost[i] = TrapBoostTicks[i];
            saved.coopTrapCooldown[i] = TrapCooldownTicks[i];
        }
    }

    private void RestoreCoopTraps(MigrationCarry saved)
    {
        for (int i = 0; i < MaxCoopTraps; i++)
        {
            TrapBoostTicks.Set(i, saved.coopTrapBoost != null && i < saved.coopTrapBoost.Length ? Mathf.Max(0, saved.coopTrapBoost[i]) : 0);
            TrapCooldownTicks.Set(i, saved.coopTrapCooldown != null && i < saved.coopTrapCooldown.Length ? Mathf.Max(0, saved.coopTrapCooldown[i]) : 0);
        }
        System.Array.Clear(trapOwners, 0, trapOwners.Length);
    }

    // Host, from CoopOutgoingDamage: Cap Amplifier on gun capshots, and the Overcharger's machine gun
    // building electrical damage over a sustained burst
    private int StationOutgoingDamage(PlayerRef attacker, string weapon, int damage, bool headshot)
    {
        if (!IsGunWeapon(weapon)) return damage;
        int mods = CoopModsOf(attacker);
        if (mods == 0) return damage;
        float scale = headshot ? StationRules.CapshotDamageScale(mods) : 1f;
        int tier = StationRules.OverchargeTier(mods);
        if (tier > 0 && weapon == "Machine Gun")
        {
            overchargeStates.TryGetValue(attacker, out OverchargeState state);
            int now = Runner.Tick.Raw;
            bool sustained = state.lastHitTick != 0 && (now - state.lastHitTick) * Runner.DeltaTime <= StationRules.SustainedFireWindow;
            // Pellets of one shot don't add to the streak, only further shots do
            if (!sustained) state.streak = 0;
            else if (now != state.lastHitTick) state.streak = Mathf.Min(StationRules.SustainedFireMaxStreak, state.streak + 1);
            state.lastHitTick = now;
            overchargeStates[attacker] = state;
            scale *= StationRules.SustainedFireScale(state.streak, tier);
        }
        return scale == 1f ? damage : Mathf.Max(1, Mathf.RoundToInt(damage * scale));
    }

    // Host, from InfectedDrone.TakeDamage after a gun hit landed: the attacker's Weapon Overcharger
    // carries it on to other infected. Its own hits use OverchargeWeaponName, so they never chain.
    internal void Overcharge(PlayerRef attacker, string weapon, bool headshot, InfectedDrone target, Vector3 direction, int damage)
    {
        if (!HasStateAuthority || !Runner.IsForward || !IsCoop || target == null || !IsGunWeapon(weapon)) return;
        int tier = StationRules.OverchargeTier(CoopModsOf(attacker));
        if (tier <= 0) return;
        overchargeStates.TryGetValue(attacker, out OverchargeState state);
        int now = Runner.Tick.Raw;
        Vector3 origin = target.transform.position + Vector3.up;
        overchargeTargets.Clear();
        overchargeTargets.AddRange(InfectedDrone.All);
        overchargeHit.Clear();
        overchargeHit.Add(target);

        switch (weapon)
        {
            case "Pistol":
                Vector3 from = origin;
                for (int bounce = 0; bounce < StationRules.RicochetBounces(tier); bounce++)
                {
                    InfectedDrone next = NearestOverchargeTarget(from, StationRules.RicochetRange(tier));
                    if (next == null) break;
                    Vector3 to = next.transform.position + Vector3.up;
                    overchargeHit.Add(next);
                    RPC_OverchargeFx(from, to, (byte)OverchargeFx.Arc);
                    next.TakeDamage(StationRules.RicochetDamage(damage, tier), attacker, OverchargeWeaponName, false, (to - from).normalized);
                    from = to;
                }
                break;
            case "Machine Gun":
                if (state.streak > 0 && state.streak % 4 == 0) RPC_OverchargeFx(origin, origin, (byte)OverchargeFx.Spark);
                break;
            case "Shotgun":
                Player shooter = Player.FindPlayer(attacker);
                if (state.lastShockwaveTick == now || shooter == null
                    || (shooter.transform.position - target.transform.position).sqrMagnitude > StationRules.ShockwaveRange * StationRules.ShockwaveRange) break;
                state.lastShockwaveTick = now;
                float radius = StationRules.ShockwaveRadius(tier);
                RPC_OverchargeFx(target.transform.position, target.transform.position + Vector3.up * radius, (byte)OverchargeFx.Burst);
                foreach (InfectedDrone enemy in overchargeTargets)
                {
                    if (enemy == null || enemy.IsDead) continue;
                    Vector3 offset = enemy.transform.position - target.transform.position;
                    if (offset.sqrMagnitude > radius * radius) continue;
                    Vector3 away = new Vector3(offset.x, 0f, offset.z);
                    if (away.sqrMagnitude < 0.01f) away = new Vector3(direction.x, 0f, direction.z);
                    enemy.Push(away.normalized * StationRules.ShockwavePush(tier) + Vector3.up * 2f);
                    if (enemy != target)
                        enemy.TakeDamage(StationRules.ShockwaveDamage(tier), attacker, OverchargeWeaponName, false, away.normalized);
                }
                break;
            case "Sniper Rifle":
                Vector3 ray = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.zero;
                if (ray == Vector3.zero) break;
                int pierced = 0;
                Vector3 end = origin + ray * StationRules.PierceLength;
                while (pierced < StationRules.PierceTargets(tier))
                {
                    InfectedDrone next = null;
                    float best = float.MaxValue;
                    foreach (InfectedDrone enemy in overchargeTargets)
                    {
                        if (enemy == null || enemy.IsDead || overchargeHit.Contains(enemy)) continue;
                        Vector3 point = enemy.transform.position + Vector3.up;
                        float along = Vector3.Dot(point - origin, ray);
                        if (along <= 0f || along > StationRules.PierceLength || along >= best) continue;
                        if ((point - (origin + ray * along)).sqrMagnitude > StationRules.PierceWidth * StationRules.PierceWidth) continue;
                        if (Physics.Linecast(origin, point, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
                        best = along;
                        next = enemy;
                    }
                    if (next == null) break;
                    overchargeHit.Add(next);
                    pierced++;
                    next.TakeDamage(StationRules.PierceDamage(damage, tier), attacker, OverchargeWeaponName, false, ray);
                }
                if (pierced > 0) RPC_OverchargeFx(origin, end, (byte)OverchargeFx.Arc);
                break;
        }

        if (headshot && StationRules.CapshotBurst(tier) && state.lastCapBurstTick != now)
        {
            state.lastCapBurstTick = now;
            float radius = StationRules.CapshotBurstRadius;
            RPC_OverchargeFx(target.transform.position, target.transform.position + Vector3.up * radius, (byte)OverchargeFx.Burst);
            foreach (InfectedDrone enemy in overchargeTargets)
            {
                if (enemy == null || enemy.IsDead || overchargeHit.Contains(enemy)) continue;
                Vector3 offset = enemy.transform.position - target.transform.position;
                if (offset.sqrMagnitude > radius * radius) continue;
                enemy.TakeDamage(StationRules.CapshotBurstDamage(damage), attacker, OverchargeWeaponName, false, offset.normalized);
            }
        }
        overchargeStates[attacker] = state;
        overchargeTargets.Clear();
        overchargeHit.Clear();
    }

    // The nearest living infected in sight of a point, not hit yet by this overcharge
    private InfectedDrone NearestOverchargeTarget(Vector3 from, float range)
    {
        InfectedDrone nearest = null;
        float best = range * range;
        foreach (InfectedDrone enemy in overchargeTargets)
        {
            if (enemy == null || enemy.IsDead || overchargeHit.Contains(enemy)) continue;
            Vector3 point = enemy.transform.position + Vector3.up;
            float distance = (point - from).sqrMagnitude;
            if (distance > best || Physics.Linecast(from, point, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            best = distance;
            nearest = enemy;
        }
        return nearest;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_BuyMod(byte station, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CoopPurchasesOpen || station >= coopStations.Count) return;
        pendingStationRequests[player] = station;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_BuyWorkshopMod(byte kind, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CoopPurchasesOpen || !StationRules.IsValid(kind)) return;
        pendingWorkshopMods[player] = kind;
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_ActivateTrap(byte trap, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!CoopPurchasesOpen || trap >= coopTraps.Count) return;
        pendingTrapRequests[player] = trap;
    }

    #endregion

    #region Everyone

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ModInstalled(PlayerRef player, byte kind, byte level, Vector3 at)
    {
        if (!StationRules.IsValid(kind)) return;
        CoopMod mod = (CoopMod)kind;
        ModDefinition definition = StationRules.Definition(mod);
        Color color = StationColor(mod);
        GameSfx.PlayAt(GameSfx.StationInstall, at, 0.105f, 30f, 0.85f + 0.06f * kind);
        WarpFlash.Spawn(at, color, true);
        bool stationPulse = false;
        foreach (CoopMapStation station in coopStations)
        {
            if (station.kind != mod || (station.position - at).sqrMagnitude >= 9f) continue;
            if (station.emblem != null) KillSpark.SpawnSmall(station.emblem.position, Vector3.up * 2f, color, 8);
            if (station.machine != null) station.machine.Purchase(mod);
            stationPulse = true;
        }
        if (!stationPulse) PulseWorkshop(at, mod);
        string tier = $"{definition.Name} {level}/{definition.MaxLevel}";
        if (player == Runner.LocalPlayer) FeedbackUI.Callout("MODIFICATION INSTALLED", $"{tier}  ·  {definition.Description}", 1, false, icon: UITheme.EquipmentIcon(kind, true), priority: HudAttention.Priority.Low);
        else FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(player.PlayerId))} INSTALLED {tier}");
    }

    private void PulseWorkshop(Vector3 at, CoopMod? mod)
    {
        StationMachine nearest = null;
        float best = (CoopRules.WorkshopReach + CoopRules.ReachSlack) * (CoopRules.WorkshopReach + CoopRules.ReachSlack);
        foreach (StationMachine machine in workshopMachines)
        {
            if (machine == null) continue;
            Vector3 offset = machine.Interaction - at;
            float distance = offset.x * offset.x + offset.z * offset.z;
            if (Mathf.Abs(offset.y) >= 3f || distance > best) continue;
            nearest = machine;
            best = distance;
        }
        if (nearest != null) nearest.Purchase(mod);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_TrapActivated(PlayerRef player, byte index)
    {
        if (index >= coopTraps.Count) return;
        GameSfx.PlayAt(GameSfx.ArcZap, coopTraps[index].bounds.center, 0.27f, 40f, 0.8f);
        string who = player == Runner.LocalPlayer ? "YOU" : Stats.TryGet(player, out PlayerStats stats)
            ? stats.Username.ToString()
            : "A SQUADMATE";
        ShowMessage($"{who} ACTIVATED AN ARC TRAP  /  {StationRules.TrapBoostSeconds:0}s OF DISCHARGES", PopupQueue.Kind.Minor);
    }

    // Cosmetic only, so unreliable: arcs between infected, shockwaves and bursts, sustained-fire sparks
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_OverchargeFx(Vector3 from, Vector3 to, byte kind)
    {
        Color color = StationColor(CoopMod.Overcharger);
        switch ((OverchargeFx)kind)
        {
            case OverchargeFx.Arc:
                Vector3 step = (to - from) / 4f;
                for (int i = 0; i <= 4; i++) KillSpark.SpawnSmall(from + step * i, step.normalized, color, 3);
                GameSfx.PlayAt(GameSfx.ArcZap, to, 0.15f, 35f, Random.Range(0.9f, 1.15f));
                break;
            case OverchargeFx.Burst:
                WarpFlash.Spawn(from, color, false);
                KillSpark.SpawnSmall(from + Vector3.up, Vector3.up * (to - from).magnitude, color, 10);
                GameSfx.PlayAt(GameSfx.ArcZap, from, 0.21f, 40f, 0.75f);
                break;
            default:
                KillSpark.SpawnSmall(from, Vector3.up, color, 4);
                GameSfx.PlayAt(GameSfx.ArcZap, from, 0.09f, 25f, 1.3f);
                break;
        }
    }

    // Local, every frame: station emblems spin (only while they have the power they need, larger with
    // the local survivor's level)
    private void UpdateStationVisuals()
    {
        bool powered = PowerRestored;
        int mods = 0;
        int scrap = 0;
        if (Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats))
        {
            mods = stats.Mods;
            scrap = stats.Scrap;
        }
        foreach (StationMachine machine in workshopMachines)
            if (machine != null) machine.ShowState(powered, mods, scrap);
        foreach (CoopMapStation station in coopStations)
        {
            if (station.machine != null) station.machine.ShowState(powered, mods, scrap);
            if (station.emblem == null) continue;
            bool lit = powered || !StationRules.Definition(station.kind).NeedsPower;
            if (station.emblem.gameObject.activeSelf != lit) station.emblem.gameObject.SetActive(lit);
            if (!lit) continue;
            int level = StationRules.Level(mods, station.kind);
            if (HudFeedback.DecorativeMotion && GameSettings.HudAnimations)
            {
                station.emblem.Rotate(Vector3.up, (60f + 40f * level) * Time.deltaTime, Space.World);
                station.emblem.position = station.emblemRest + Vector3.up * (0.08f * Mathf.Sin(Time.time * 2f + (int)station.kind));
            }
            else station.emblem.position = station.emblemRest;
            station.emblem.localScale = Vector3.one * (0.32f + 0.06f * level);
        }
    }

    // Local, with the interaction prompt (Manager.RefreshCoopPrompt): the station or trap prompt near the local survivor
    private string UpdateCoopStations(Player me, bool able, string text)
    {
        promptStation = null;
        promptStationReady = false;
        promptTrap = null;
        promptTrapReady = false;
        if (text != null || !able || me == null) return text;
        bool powered = PowerRestored;
        int mods = 0;
        int scrap = 0;
        if (Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats))
        {
            mods = stats.Mods;
            scrap = stats.Scrap;
        }

        Vector3 position = me.transform.position;
        float bestStation = StationRules.StationReach * StationRules.StationReach;
        for (int i = 0; i < coopStations.Count; i++)
        {
            Vector3 offset = position - coopStations[i].position;
            float distance = offset.x * offset.x + offset.z * offset.z;
            if (Mathf.Abs(offset.y) >= 3f || distance > bestStation) continue;
            bestStation = distance;
            promptStation = coopStations[i];
        }
        // A Workshop terminal right next to the station keeps its own prompt when it's closer
        if (promptStation != null)
        {
            foreach (Vector3 workshop in coopWorkshops)
            {
                Vector3 offset = position - workshop;
                if (Mathf.Abs(offset.y) < 3f && offset.x * offset.x + offset.z * offset.z < bestStation) promptStation = null;
            }
        }
        if (promptStation != null)
        {
            CoopMod kind = promptStation.kind;
            ModDefinition definition = StationRules.Definition(kind);
            int level = StationRules.Level(mods, kind);
            int cost = StationRules.Cost(mods, kind);
            if (level >= definition.MaxLevel) return $"{definition.Name}  ·  FULLY INSTALLED";
            if (definition.NeedsPower && !powered) return $"{definition.Name}  ·  RESTORE REACTOR POWER";
            string upgrade = $"{definition.Name}  {level} → {level + 1}/{definition.MaxLevel}";
            if (scrap < cost) return $"{upgrade}  ·  {cost} SCRAP NEEDED";
            promptStationReady = true;
            return $"{InteractKey()}  {upgrade}  ·  {cost} SCRAP\n{definition.Description}";
        }

        float reach = StationRules.TrapReach;
        float bestTrap = reach * reach;
        int trapIndex = -1;
        for (int i = 0; i < coopTraps.Count && i < MaxCoopTraps; i++)
        {
            float distance = coopTraps[i].bounds.SqrDistance(position);
            if (distance > bestTrap) continue;
            bestTrap = distance;
            trapIndex = i;
        }
        if (trapIndex < 0) return null;
        promptTrap = coopTraps[trapIndex];
        if (!powered) return "ARC TRAP  ·  RESTORE REACTOR POWER";
        if (TrapBoostTicks[trapIndex] > 0)
            return (OutbreakPhase == CoopPhase.WaveActive ? "ARC TRAP DISCHARGING" : "ARC TRAP CHARGED FOR THE NEXT FIGHT")
                + $"  ·  {Mathf.CeilToInt(TrapBoostTicks[trapIndex] * Runner.DeltaTime)}s";
        if (TrapCooldownTicks[trapIndex] > 0)
            return $"ARC TRAP RECHARGING  ·  {Mathf.CeilToInt(TrapCooldownTicks[trapIndex] * Runner.DeltaTime)}s";
        if (OutbreakPhase != CoopPhase.WaveActive) return "ARC TRAP  ·  ARMS DURING A FIGHT";
        if (scrap < StationRules.TrapCost) return $"ARC TRAP  ·  {StationRules.TrapCost} SCRAP NEEDED";
        promptTrapReady = true;
        return $"{InteractKey()}  ACTIVATE ARC TRAP  ·  {StationRules.TrapCost} SCRAP";
    }

    private string LocalStationActionLabel
    {
        get
        {
            if (promptStation != null && promptStationReady)
            {
                ModDefinition definition = StationRules.Definition(promptStation.kind);
                int mods = Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) ? stats.Mods : 0;
                int level = StationRules.Level(mods, promptStation.kind);
                return $"INSTALL {definition.Name} {level} → {level + 1}/{definition.MaxLevel}  ·  {StationRules.Cost(mods, promptStation.kind)} SCRAP";
            }
            if (promptTrap != null && promptTrapReady) return $"ACTIVATE ARC TRAP  ·  {StationRules.TrapCost} SCRAP";
            return null;
        }
    }

    // Sends the shown station or trap purchase; false when neither is on offer
    private bool InteractWithStationPrompt()
    {
        if (promptStation != null && promptStationReady)
        {
            RPC_BuyMod((byte)coopStations.IndexOf(promptStation));
            return true;
        }
        if (promptTrap != null && promptTrapReady)
        {
            RPC_ActivateTrap((byte)coopTraps.IndexOf(promptTrap));
            return true;
        }
        return false;
    }

    #endregion
}
