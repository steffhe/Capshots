// Outbreak run progression (Core/CoopRules). Host: scrap for eliminations (Capshot Chains, multi-kills,
// elites, Patient Zero), validating each player's upgrade pick from their seeded three-card offer,
// boss free picks, paid card rerolls, Chain Reaction lightning and the Epic cards' effects (Arc Capshot, Overkill,
// Revive Pulse, Siphon Core, Reactive Plating), upgrade effects on damage against infected and the one solo
// self-revive (drone modifications and the Weapon Overcharger: Manager.CoopStations.cs). Everyone: the upgrade picker (Ready key or the pause menu during preparation; at a
// Workshop terminal on maps that have one, Manager.CoopMap.cs, where it is the Workshop menu: the
// upgrade cards between waves and the six drone modifications at any time), scrap and
// chain feedback, and saved Outbreak records and challenges. Scrap and upgrades live in PlayerStats, so
// they follow rejoining and host migration; chain and multi-kill windows are host-local and restart.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    public const string ChainReactionWeaponName = "CHAIN REACTION";
    public const string OverloaderWeaponName = "OVERLOADER BLAST";
    public const string ArcCapshotWeaponName = "ARC CAPSHOT";
    public const string RevivePulseWeaponName = "REVIVE PULSE";
    public const string PlatingWeaponName = "REACTIVE PLATING";
    // Host only: when each player's Reactive Plating can fire again (host-local, restarts after migration)
    private readonly Dictionary<PlayerRef, int> platingReadyTick = new Dictionary<PlayerRef, int>();
    public const string OverkillWeaponName = "OVERKILL";
    private struct MomentumState
    {
        public int hits;
        public int lastTick;
    }
    // Host only: each player's machine gun hits in a row for Momentum (host-local, restarts after migration)
    private readonly Dictionary<PlayerRef, MomentumState> momentum = new Dictionary<PlayerRef, MomentumState>();

    // Solo only: the one emergency self-revive of the run has been used
    [Networked] public NetworkBool SoloReviveUsed { get; set; }

    private struct CoopStreak
    {
        public int chain;
        public int multi;
        public int lastTick;
    }

    // Host only: each player's current Capshot Chain and multi-kill
    private readonly Dictionary<PlayerRef, CoopStreak> coopStreaks = new Dictionary<PlayerRef, CoopStreak>();
    private MenuDialog upgradeDialog;
    // The Workshop is open or a purchase is on its way: the simulation must run (Pause.CanHoldMatch)
    internal bool WorkshopBusy => upgradeDialog != null || pickPending || rerollPending;
    private bool upgradeDialogCards, upgradeDialogMods;
    private int upgradeHintWave = -1;
    private int availableWave = -1, availableScrap;
    private long availableUpgrades;
    private short availableRerolls;
    private bool availableFree, availablePowered, availableResult;
    private int recordedCoopWave = -1;
    private bool recordedCoopRun;

    private static void ResetCoopProgress(ref PlayerStats stats)
    {
        stats.Scrap = 0;
        stats.Upgrades = 0;
        stats.UpgradeWave = 0;
        stats.FreePicks = 0;
        stats.Rerolls = 0;
        stats.Revives = 0;
        stats.Downs = 0;
        stats.ScrapEarned = 0;
        stats.DamageDealt = stats.ScrapSpent = stats.DoorScrap = 0;
        stats.Mods = 0;
        stats.CoopReady = false;
    }

    // The run upgrades of a player (0 outside Outbreak). Read by Player and Weapon in prediction too:
    // Stats is networked, so every machine reads the same value.
    public long CoopUpgradesOf(PlayerRef player)
    {
        if (!IsCoop || Object == null || !Object.IsValid) return 0;
        return Stats.TryGet(player, out PlayerStats stats) ? stats.Upgrades : 0;
    }

    // The station modifications of a player (StationRules; 0 outside Outbreak), read the same way
    public int CoopModsOf(PlayerRef player)
    {
        if (!IsCoop || Object == null || !Object.IsValid) return 0;
        return Stats.TryGet(player, out PlayerStats stats) ? stats.Mods : 0;
    }

    public bool CanSelfRevive => IsCoop && Object != null && Object.IsValid && Stats.Count == 1 && !SoloReviveUsed;

    internal void UseSoloRevive()
    {
        if (HasStateAuthority) SoloReviveUsed = true;
    }

    // Whether this player may pick now: during preparation, once per preparation for scrap (at a
    // Workshop terminal, on maps with one, within slack metres more), or with a boss's free pick anywhere
    private bool CanPickUpgrade(PlayerRef player, PlayerStats stats, out bool free, float slack, bool checkWorkshop = true)
    {
        free = stats.FreePicks > 0;
        if (!IsCoop || CoopMigrationPaused || State != GameState.Playing || OutbreakPhase != CoopPhase.Preparing) return false;
        if (free) return true;
        return stats.UpgradeWave != OutbreakWave + 1 && (!checkWorkshop || AtWorkshop(player, slack));
    }

    private List<CoopUpgrade> OfferFor(PlayerStats stats) =>
        CoopRules.Offer(OutbreakWave, stats.Upgrades,
            CoopRules.RerollSeed(CoopRules.NameSeed(stats.Username.ToString()), CoopRules.RerollsThisWave(stats.Rerolls, OutbreakWave)), OutbreakRunSeed, HasWorkshop,
            Stats.Count == 1);

    private int LocalRerolls => Object != null && Object.IsValid && Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats)
        ? CoopRules.RerollsThisWave(stats.Rerolls, OutbreakWave) : 0;

    // Local: an upgrade can be picked and afforded right now (shows the hint and the pause menu button)
    public bool LocalUpgradeAvailable => LocalUpgradeReady(true);

    private bool LocalUpgradeReady(bool checkWorkshop)
    {
        if (Object == null || !Object.IsValid || !Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats)) return false;
        if (!CanPickUpgrade(Runner.LocalPlayer, stats, out bool free, TouchReachBonus, checkWorkshop)) return false;
        bool powered = PowerRestored;
        // Asked every frame during preparation: the offer only changes with these
        if (availableWave == OutbreakWave && availableUpgrades == stats.Upgrades && availableScrap == stats.Scrap
            && availableFree == free && availablePowered == powered && availableRerolls == stats.Rerolls)
            return availableResult;
        availableRerolls = stats.Rerolls;
        availableWave = OutbreakWave;
        availableUpgrades = stats.Upgrades;
        availableScrap = stats.Scrap;
        availableFree = free;
        availablePowered = powered;
        availableResult = false;
        foreach (CoopUpgrade upgrade in OfferFor(stats))
        {
            if (free || stats.Scrap >= UpgradeCost(upgrade)) availableResult = true;
        }
        return availableResult;
    }

    public int LocalFreePicks => Object != null && Object.IsValid && Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) ? stats.FreePicks : 0;

    public int LocalScrap => Object != null && Object.IsValid && Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) ? stats.Scrap : 0;

    private int LocalScrapEarned => Object != null && Object.IsValid && Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) ? stats.ScrapEarned : 0;

    #region Host

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_ChooseUpgrade(byte upgrade, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!player.IsRealPlayer || IsBotActor(player.PlayerId) || CoopMigrationPaused || OutbreakPhase != CoopPhase.Preparing) return;
        pendingCoopUpgradePicks[player] = upgrade;
    }

    private readonly Dictionary<PlayerRef, byte> pendingCoopUpgradePicks = new Dictionary<PlayerRef, byte>();
    private readonly HashSet<PlayerRef> pendingCoopRerolls = new HashSet<PlayerRef>();

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RerollUpgrades(int wave, RpcInfo info = default)
    {
        PlayerRef player = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (!player.IsRealPlayer || IsBotActor(player.PlayerId) || CoopMigrationPaused || OutbreakPhase != CoopPhase.Preparing || wave != OutbreakWave) return;
        pendingCoopRerolls.Add(player);
    }

    private void ApplyCoopUpgradeRequests()
    {
        foreach (PlayerRef player in pendingCoopRerolls) RerollCoopUpgrades(player);
        pendingCoopRerolls.Clear();
        foreach (var request in pendingCoopUpgradePicks) ChooseCoopUpgrade(request.Key, request.Value);
        pendingCoopUpgradePicks.Clear();
    }

    // Host: a paid reroll draws a new seeded offer for this preparation (not for a boss's free pick)
    private void RerollCoopUpgrades(PlayerRef player)
    {
        if (!HasStateAuthority || !Runner.IsForward || CoopMigrationPaused || !Stats.TryGet(player, out PlayerStats stats)) return;
        Player survivor = Player.FindPlayer(player);
        if (survivor == null || survivor.IsDead || survivor.IsDowned) return;
        if (!CanPickUpgrade(player, stats, out bool free, CoopRules.ReachSlack) || free) return;
        int rerolls = CoopRules.RerollsThisWave(stats.Rerolls, OutbreakWave);
        int cost = CoopRules.RerollCost(rerolls);
        if (rerolls >= CoopRules.MaxRerolls || stats.Scrap < cost) return;
        stats.Scrap -= cost;
        stats.ScrapSpent += cost;
        stats.Rerolls = CoopRules.AddReroll(stats.Rerolls, OutbreakWave);
        Stats.Set(player, stats);
        LedgerSpend(player, ScrapSink.Card, cost);
    }

    // Local: a reroll was asked for; the picker reopens once the networked count has changed (so it
    // shows the new offer), or gives up after a few seconds if the host refused it
    private bool rerollPending;
    private short rerollFrom;
    private float rerollAskedAt;
    // Local: a free pick was taken with another pick still to come; the picker reopens with it
    private bool pickPending;
    private long pickFrom;
    private float pickAskedAt;

    private void ChooseCoopUpgrade(PlayerRef player, byte upgrade)
    {
        if (!HasStateAuthority || !Runner.IsForward || CoopMigrationPaused || !CoopRules.IsValid(upgrade) || !Stats.TryGet(player, out PlayerStats stats)) return;
        Player survivor = Player.FindPlayer(player);
        if (survivor == null || survivor.IsDead || survivor.IsDowned) return;
        if (!CanPickUpgrade(player, stats, out bool free, CoopRules.ReachSlack)) return;
        CoopUpgrade choice = (CoopUpgrade)upgrade;
        if (!OfferFor(stats).Contains(choice)) return;
        int cost = free ? 0 : UpgradeCost(choice);
        if (stats.Scrap < cost) return;
        stats.Scrap -= cost;
        stats.ScrapSpent += cost;
        LedgerSpend(player, ScrapSink.Card, cost);
        if (free) stats.FreePicks--;
        else stats.UpgradeWave = (short)(OutbreakWave + 1);
        stats.Upgrades = CoopRules.AddLevel(stats.Upgrades, choice);
        Stats.Set(player, stats);
        // Preparation: a new maximum health is filled straight away
        Player body = Player.FindPlayer(player);
        if (body != null) body.FillHealth();
        RPC_UpgradeTaken(player, upgrade, (byte)CoopRules.Level(stats.Upgrades, choice));
    }

    // AI uses the same validated offer and price as humans. Keep some scrap for team doors.
    internal bool TryBotWorkshop(Player bot, UnityEngine.AI.NavMeshPath scratch, out Vector3 position)
    {
        position = default;
        if (bot == null || !bot.IsBot || !HasWorkshop || !Stats.TryGet(bot.Owner, out PlayerStats stats)) return false;
        bool lockedRoutes = HasLockedRoutes;
        int reserve = FacilityBalanceEnabled ? FacilityBalance.BotReserve(PowerRestored, lockedRoutes) : hasScrapDoors ? 200 : 0;
        bool card = CanPickUpgrade(bot.Owner, stats, out bool free, CoopRules.ReachSlack, false) && !free
            && OfferFor(stats).Exists(choice => stats.Scrap - UpgradeCost(choice) >= reserve);
        if (!card && !BotModToBuy(stats, lockedRoutes).HasValue) return false;
        float best = float.MaxValue;
        foreach (Vector3 terminal in coopWorkshops)
        {
            if (!BotNavigation.FindPath(bot.transform.position, terminal, scratch, out bool complete) || !complete) continue;
            Vector3[] route = scratch.corners;
            float length = 0f;
            for (int i = 1; i < route.Length; i++) length += Vector3.Distance(route[i - 1], route[i]);
            if (length >= best) continue;
            best = length; position = terminal;
        }
        return best < float.MaxValue;
    }

    private void TickBotUpgrades()
    {
        bool lockedRoutes = HasLockedRoutes;
        int reserve = FacilityBalanceEnabled ? FacilityBalance.BotReserve(PowerRestored, lockedRoutes) : hasScrapDoors ? 200 : 0;
        foreach (Player bot in Player.All)
        {
            if (bot == null || !bot.IsBot || bot.IsDead || bot.IsDowned || !Stats.TryGet(bot.Owner, out PlayerStats stats)) continue;
            bool bought = false;
            if (CanPickUpgrade(bot.Owner, stats, out bool free, CoopRules.ReachSlack))
            {
                foreach (CoopUpgrade choice in OfferFor(stats))
                {
                    if (!free && stats.Scrap - UpgradeCost(choice) < reserve) continue;
                    ChooseCoopUpgrade(bot.Owner, (byte)choice);
                    bought = true;
                    break;
                }
            }
            // Every route open: spare Scrap goes on Workshop modifications, one per visit
            if (bought || !HasWorkshop || !AtWorkshop(bot.Owner, CoopRules.ReachSlack)) continue;
            if (BotModToBuy(stats, lockedRoutes) is CoopMod mod) InstallMod(bot.Owner, mod, bot.transform.position);
        }
    }

    // Kills that follow on from a hit by themselves (station arcs, card lightning, arcs and pulses, Reactive
    // Plating, a blast the player set off, a trap or console the player bought) neither add to nor break
    // the killer's Capshot Chain, and don't feed Siphon Core
    private static bool KeepsChain(string weapon) =>
        weapon == OverchargeWeaponName || weapon == ArcCapshotWeaponName || weapon == RevivePulseWeaponName || weapon == OverkillWeaponName
        || weapon == PlatingWeaponName || weapon == OverloaderWeaponName || weapon == ChainReactionWeaponName
        || weapon == TrapWeaponName || FacilityRules.IsUtilityWeapon(weapon);

    // Scrap for one elimination, with the attacker's chain and multi-kill brought up to date.
    // noScrap: an infected a boss called up pays nothing (it still counts for the chain and the multi-kill).
    private int AwardCoopKill(PlayerRef attacker, InfectedKind kind, bool capshot, bool snatched, bool keepChain, out int chain, int bonus = 0, bool noScrap = false)
    {
        chain = 0;
        if (!Stats.TryGet(attacker, out PlayerStats stats)) return 0;
        coopStreaks.TryGetValue(attacker, out CoopStreak streak);
        float since = streak.lastTick == 0 ? float.MaxValue : (Runner.Tick.Raw - streak.lastTick) * Runner.DeltaTime;
        if (!keepChain)
            streak.chain = CoopRules.NextChain(streak.chain, since, capshot,
                CoopRules.ChainWindow + StationRules.ChainWindowBonus(stats.Mods));
        streak.multi = CoopRules.NextMultiKill(streak.multi, since);
        streak.lastTick = Runner.Tick.Raw;
        coopStreaks[attacker] = streak;
        chain = streak.chain;
        int scrap = CoopRules.KillScrap(kind, capshot, snatched, streak.chain, streak.multi, stats.Upgrades) + bonus;
        // Scrap Surge waves pay half as much again; alarms in a row pay less
        scrap = noScrap ? 0 : Mathf.CeilToInt(scrap * InfectedRules.ModifierScrap(OutbreakModifier) * AlarmScrapScale);
        stats.Scrap += scrap;
        stats.ScrapEarned += scrap;
        Stats.Set(attacker, stats);
        LedgerEarn(attacker, ScrapSource.Kill, scrap);
        return scrap;
    }

    // Patient Zero is down: everyone in the run gets a free upgrade pick
    private void BossDefeated(BossVariant variant)
    {
        foreach (PlayerRef player in StatsKeys())
        {
            PlayerStats stats = Stats[player];
            stats.FreePicks = (byte)Mathf.Min(255, stats.FreePicks + 1);
            Stats.Set(player, stats);
        }
        RPC_BossDefeated((byte)variant);
    }

    internal void EmergencyRepaired(PlayerRef player)
    {
        if (HasStateAuthority) RPC_EmergencyRepaired(player);
    }

    // Chain Reaction: lightning leaps from a capshot elimination to the nearest infected, then on from
    // each one struck to the nearest not yet struck, within reach of the last
    private void ChainReaction(PlayerRef attacker, Vector3 position)
    {
        float reach = CoopRules.ChainReactionRadius + StationRules.BurstRadiusBonus(CoopModsOf(attacker));
        List<InfectedDrone> struck = new List<InfectedDrone>();
        Vector3 from = position + Vector3.up;
        for (int jump = 0; jump < CoopRules.ChainReactionJumps; jump++)
        {
            InfectedDrone next = null;
            float best = reach * reach;
            foreach (InfectedDrone enemy in InfectedDrone.All)
            {
                if (enemy == null || enemy.IsDead || struck.Contains(enemy)) continue;
                float distance = (enemy.transform.position + Vector3.up - from).sqrMagnitude;
                if (distance > best) continue;
                best = distance;
                next = enemy;
            }
            if (next == null) break;
            struck.Add(next);
            Vector3 to = next.transform.position + Vector3.up;
            RPC_LightningFx(from, to, (byte)LightningKind.Chain);
            next.TakeDamage(CoopRules.ChainReactionDamage, attacker, ChainReactionWeaponName, false, (to - from).normalized);
            from = to;
        }
    }

    // Host, Arc Capshot: a capshot elimination arcs on to the nearest infected in range
    internal void ArcCapshot(PlayerRef attacker, Vector3 position)
    {
        List<InfectedDrone> targets = new List<InfectedDrone>();
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead || (enemy.transform.position - position).sqrMagnitude > CoopRules.ArcRange * CoopRules.ArcRange) continue;
            targets.Add(enemy);
        }
        targets.Sort((a, b) => (a.transform.position - position).sqrMagnitude.CompareTo((b.transform.position - position).sqrMagnitude));
        for (int i = 0; i < targets.Count && i < CoopRules.ArcTargets; i++)
        {
            InfectedDrone enemy = targets[i];
            Vector3 to = enemy.transform.position + Vector3.up;
            RPC_LightningFx(position + Vector3.up, to, (byte)LightningKind.Arc);
            enemy.TakeDamage(CoopRules.ArcDamage, attacker, ArcCapshotWeaponName, false, (to - position).normalized);
        }
    }

    private enum LightningKind : byte { Chain, Arc, Overkill }

    // Cosmetic: a jagged lightning bolt between two points (Chain Reaction, Arc Capshot, Overkill)
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_LightningFx(Vector3 from, Vector3 to, byte kind)
    {
        Color color = kind == (byte)LightningKind.Arc ? UITheme.Capshot : kind == (byte)LightningKind.Overkill ? new Color(0.75f, 0.4f, 1f) : new Color(0.6f, 0.85f, 1f);
        LightningBolt.Spawn(from, to, color);
        KillSpark.SpawnSmall(to, (to - from).normalized, color, 4);
        GameSfx.PlayAt(GameSfx.ArcZap, to, 0.12f, 40f, Random.Range(0.9f, 1.15f));
    }

    // Host, Siphon Core: the attacker's own elimination (not a follow-on kill, KeepsChain) restores a share of their health
    private void SiphonHeal(PlayerRef attacker)
    {
        if (CoopRules.Level(CoopUpgradesOf(attacker), CoopUpgrade.SiphonCore) <= 0) return;
        Player body = Player.FindPlayer(attacker);
        if (body != null) body.HealBy(Mathf.CeilToInt(body.MaxHealthNow * CoopRules.SiphonHeal));
    }

    // Host, Revive Pulse: finishing a revive blasts infected round the pair
    private void RevivePulse(PlayerRef reviver, Vector3 position)
    {
        if (CoopRules.Level(CoopUpgradesOf(reviver), CoopUpgrade.RevivePulse) <= 0) return;
        AreaPulse(reviver, position, CoopRules.RevivePulseRadius, CoopRules.RevivePulseDamage, RevivePulseWeaponName);
    }

    // Host, Reactive Plating: a close-range hit on the survivor throws out a shockwave (with a cooldown)
    internal void ReactivePlating(Player survivor)
    {
        if (!HasStateAuthority || survivor == null || !CoopCombatActive) return;
        PlayerRef owner = survivor.Owner;
        if (CoopRules.Level(CoopUpgradesOf(owner), CoopUpgrade.ReactivePlating) <= 0) return;
        if (platingReadyTick.TryGetValue(owner, out int ready) && Runner.Tick.Raw < ready) return;
        platingReadyTick[owner] = Runner.Tick.Raw + Mathf.CeilToInt(CoopRules.PlatingCooldown / Runner.DeltaTime);
        AreaPulse(owner, survivor.transform.position, CoopRules.PlatingRadius, CoopRules.PlatingDamage, PlatingWeaponName);
    }

    private void AreaPulse(PlayerRef credit, Vector3 position, float radius, int damage, string weapon)
    {
        RPC_ChainBurst(position);
        foreach (InfectedDrone enemy in InfectedDrone.All.ToArray())
        {
            if (enemy == null || enemy.IsDead) continue;
            Vector3 offset = enemy.transform.position - position;
            if (offset.sqrMagnitude > radius * radius) continue;
            Vector3 away = Vector3.ProjectOnPlane(offset, Vector3.up).normalized;
            if (!enemy.TakeDamage(damage, credit, weapon, false, away)) enemy.Push(away * 7f + Vector3.up * 2f);
        }
    }

    // Host: damage against infected after the attacker's upgrades and stations (Cap Amplifier on gun
    // capshots, the Overcharger's sustained machine gun fire). Guns start weak (CoopRules.GunStartScale).
    internal int CoopOutgoingDamage(PlayerRef attacker, string weapon, int damage, bool headshot, InfectedDrone target)
    {
        if (weapon == TrapWeaponName || FacilityRules.IsUtilityWeapon(weapon)) return damage;
        damage = StationOutgoingDamage(attacker, weapon, damage, headshot);
        long packed = CoopUpgradesOf(attacker);
        CoopUpgrade? form = null;
        switch (weapon)
        {
            case "Shotgun": form = CoopUpgrade.HeavyPellets; break;
            case "Machine Gun": form = CoopUpgrade.SustainedFire; break;
            case "Sniper Rifle": form = CoopUpgrade.PiercingFocus; break;
            case "Pistol": form = CoopUpgrade.QuickDraw; break;
        }
        if (packed == 0 && !form.HasValue) return damage;
        bool teammateDowned = false;
        Player body = null;
        foreach (Player player in Player.All)
        {
            if (player == null) continue;
            if (player.Owner == attacker) body = player;
            else if (player.IsDowned) teammateDowned = true;
        }
        CoopRules.HitContext hit = new CoopRules.HitContext { Headshot = headshot, Distance = float.MaxValue };
        if (target != null)
        {
            int max = target.CombatMaxHealth;
            hit.ToughTarget = target.Kind == InfectedKind.PatientZero || target.Elite != EliteAffix.None || CoopRules.IsElite(target.Kind)
                || target.Kind == InfectedKind.Latcher || target.Kind == InfectedKind.Bloater;
            hit.TargetUnhurt = target.Health >= max;
            hit.TargetWeakened = target.Health * 2 < max;
            if (body != null) hit.Distance = Vector3.Distance(body.transform.position, target.transform.position);
        }
        if (body != null && body.MaxHealthNow > 0) hit.LowHealth = body.Health < body.MaxHealthNow * CoopRules.BerserkerHealth;
        if (form == CoopUpgrade.SustainedFire && CoopRules.Level(packed, CoopUpgrade.Momentum) > 0)
        {
            momentum.TryGetValue(attacker, out MomentumState state);
            bool inRow = state.lastTick != 0 && (Runner.Tick.Raw - state.lastTick) * Runner.DeltaTime <= CoopRules.MomentumWindow;
            hit.MomentumHits = inRow ? state.hits : 0;
            momentum[attacker] = new MomentumState { hits = Mathf.Min(CoopRules.MomentumMaxHits, hit.MomentumHits + 1), lastTick = Runner.Tick.Raw };
        }
        int upgraded = CoopRules.Damage(damage, packed, form, weapon == PlasmaWeaponName, teammateDowned, hit);
        if (headshot && form.HasValue && CoopRules.Level(packed, CoopUpgrade.ChainReaction) > 0
            && StationRules.Level(CoopModsOf(attacker), CoopMod.CapAmplifier) > 0)
            upgraded = Mathf.RoundToInt(upgraded * 1.05f);
        return upgraded;
    }

    // Host, Overkill: damage past a gun elimination jumps to the nearest infected in range (its own
    // hits use OverkillWeaponName, so they never jump again)
    internal void Overkill(PlayerRef attacker, string weapon, int leftover, Vector3 position)
    {
        if (!HasStateAuthority || leftover <= 0 || CoopRules.Level(CoopUpgradesOf(attacker), CoopUpgrade.Overkill) <= 0) return;
        if (!IsGunWeapon(weapon)) return;
        InfectedDrone next = null;
        float best = CoopRules.OverkillRange * CoopRules.OverkillRange;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            float distance = (enemy.transform.position - position).sqrMagnitude;
            if (distance > best) continue;
            best = distance;
            next = enemy;
        }
        if (next == null) return;
        Vector3 to = next.transform.position + Vector3.up;
        RPC_LightningFx(position + Vector3.up, to, (byte)LightningKind.Overkill);
        next.TakeDamage(leftover, attacker, OverkillWeaponName, false, (to - position).normalized);
    }

    #endregion

    #region Everyone

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_UpgradeTaken(PlayerRef player, byte upgrade, byte level)
    {
        if (!CoopRules.IsValid(upgrade)) return;
        UpgradeDefinition definition = CoopRules.Definition((CoopUpgrade)upgrade);
        string name = definition.Name;
        Player buyer = Player.FindPlayer(player);
        if (buyer != null) PulseWorkshop(buyer.transform.position, null);
        if (player == Runner.LocalPlayer) FeedbackUI.Callout($"{name} {level}/{definition.MaxLevel}", definition.Description, 1, false, icon: UITheme.EquipmentIcon(upgrade, false), priority: HudAttention.Priority.Low);
        else FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(player.PlayerId))} INSTALLED {name}");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_EmergencyRepaired([RpcTarget] PlayerRef target)
    {
        ShowMessage("EMERGENCY REPAIR  /  SAVED FROM A LETHAL HIT", PopupQueue.Kind.Urgent);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_BossDefeated(byte variant)
    {
        // A callout, not the popup: on Containment the cleared objective's popup follows at once
        FeedbackUI.Callout($"{InfectedRules.BossName((BossVariant)variant)} DESTROYED", "FREE UPGRADE FOR EVERYONE", 3, true, false, priority: HudAttention.Priority.High);
        if (!FacilityBalanceEnabled && !InRange && Stats.ContainsKey(Runner.LocalPlayer))
        {
            Profile.outbreak.bossesDefeated++;
            Data.SaveProfile(Launcher.myProfile);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ChainBurst(Vector3 position)
    {
        WarpFlash.Spawn(position, UITheme.Capshot, false);
        KillSpark.Spawn(position + Vector3.up, Vector3.up * 2f, UITheme.Capshot);
    }

    // Local, every frame in Outbreak: the upgrade hint, the Ready key, closing the picker when the
    // preparation ends, and saving records as waves are cleared
    private void UpdateCoopUpgrades()
    {
        // Cards close when the wave starts; the Workshop's modifications stay open while standing there
        if (upgradeDialog != null && ((upgradeDialogCards && OutbreakPhase != CoopPhase.Preparing) || (upgradeDialogMods && !LocalAtModWorkshop)))
            CloseUpgradePicker();
        if (OutbreakPhase != CoopPhase.Preparing || State != GameState.Playing) { rerollPending = pickPending = false; return; }
        if (pickPending && Stats.TryGet(Runner.LocalPlayer, out PlayerStats picked))
        {
            if (picked.Upgrades != pickFrom && upgradeDialog == null && !MenuDialog.IsOpen)
            {
                pickPending = false;
                if (LocalUpgradeAvailable) OpenUpgradePicker();
                else upgradeHintWave = -1; // the next pick is at a Workshop: say so again
            }
            else if (Time.unscaledTime - pickAskedAt > 3f) pickPending = false;
        }
        if (rerollPending && Stats.TryGet(Runner.LocalPlayer, out PlayerStats rerolled))
        {
            if (rerolled.Rerolls != rerollFrom && upgradeDialog == null && !MenuDialog.IsOpen)
            {
                rerollPending = false;
                GameSfx.Play2D(GameSfx.ReadyOn, 0.05f);
                OpenUpgradePicker();
            }
            else if (Time.unscaledTime - rerollAskedAt > 3f) rerollPending = false;
        }
        bool available = LocalUpgradeAvailable;
        if (upgradeHintWave != OutbreakWave && (available || (HasWorkshop && LocalUpgradeReady(false))))
        {
            upgradeHintWave = OutbreakWave;
            string key = TouchControls.UsingTouch ? "TAP UPGRADE"
                : "PRESS " + KeyFor(GameInput.Ready);
            string ready = LocalFreePicks > 0 ? "FREE UPGRADE READY" : "UPGRADE READY";
            // The operation countdown and the SHOP prompt already show the paid pick.
            if (!IsOperation || LocalFreePicks > 0)
                ShowMessage(available ? $"{ready}  /  {key} TO CHOOSE" : $"{ready}  /  VISIT THE WORKSHOP");
        }
        if (available && !Pause.paused && !CoopMigrationPaused && !OutbreakPromptShown && upgradeDialog == null && !MenuDialog.IsOpen && GameInput.Pressed(GameInput.Ready)) OpenUpgradePicker();
    }

    // Local: standing at a Workshop terminal, which sells the drone modifications at any time
    private bool LocalAtModWorkshop => HasWorkshop && Object != null && Object.IsValid && AtWorkshop(Runner.LocalPlayer, TouchReachBonus);

    // The picker owns the screen whether opened directly or from Pause.
    public void OpenUpgradePicker()
    {
        if (upgradeDialog != null || Object == null || !Object.IsValid) return;
        if (!Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats)) return;
        bool pick = CanPickUpgrade(Runner.LocalPlayer, stats, out bool free, TouchReachBonus);
        List<CoopUpgrade> offer = pick ? OfferFor(stats) : new List<CoopUpgrade>();
        bool mods = LocalAtModWorkshop;
        if (offer.Count == 0 && !mods) return;
        bool paidPickLeft = stats.UpgradeWave != OutbreakWave + 1;
        string message = $"{stats.Scrap} SCRAP";
        if (offer.Count == 0)
            message += "  /  " + (IsOperation ? (OutbreakPhase == CoopPhase.Preparing ? "UPGRADE TAKEN. " : "") + "UPGRADE CARDS RETURN AFTER THE NEXT CLEARED OBJECTIVE."
                : OutbreakPhase == CoopPhase.Preparing ? "UPGRADE TAKEN THIS PREPARATION." : "UPGRADE CARDS RETURN BETWEEN WAVES.");
        else if (free)
            message += $"  /  BOSS REWARD: THIS PICK COSTS NOTHING"
                + (stats.FreePicks > 1 ? $" ({stats.FreePicks} FREE PICKS SAVED)" : "")
                + (paidPickLeft ? (HasWorkshop ? ". YOUR PAID PICK STILL WAITS AT ANY WORKSHOP." : ". YOUR PAID PICK COMES RIGHT AFTER IT.") : ".");
        else
            message += IsOperation ? "  /  ONE CARD PER OBJECTIVE  ·  PRICES RISE DURING THE RUN."
                : "  /  BUY ONE CARD EACH PREPARATION. PRICES RISE AS THE RUN GOES ON.";
        string title = mods ? "WORKSHOP" : IsOperation ? $"OBJECTIVE {OutbreakWave}/{OperationRules.ObjectiveCount} / CHOOSE YOUR UPGRADE" : $"WAVE {OutbreakWave} / CHOOSE YOUR UPGRADE";
        upgradeDialogCards = offer.Count > 0;
        upgradeDialogMods = mods;
        upgradeDialog = MenuDialog.Open(title, message, null,
            UITheme.ButtonStyle.Secondary, null, mods ? "CLOSE" : "LATER", () => upgradeDialog = null, 760f);
        Pause pause = FindAnyObjectByType<Pause>();
        if (pause != null) pause.HoldForDialog(upgradeDialog);
        Button first = null;
        if (offer.Count > 0)
        {
            string section = free ? $"<color={UITheme.Hex(UITheme.Success)}>FREE PICK</color>  ·  BOSS REWARD  ·  CHOOSE ONE"
                : "UPGRADE CARDS  ·  CHOOSE ONE  ·  LASTS THE WHOLE RUN";
            Text cardsHeading = UITheme.NewLabel(upgradeDialog.Content, section, UITheme.MenuBodySize - 6, UITheme.MutedText, TextAnchor.MiddleLeft, 30f);
            cardsHeading.supportRichText = true;
            UITheme.SetFont(cardsHeading, UITheme.FontRole.Data);
        }
        foreach (CoopUpgrade upgrade in offer)
        {
            UpgradeDefinition definition = CoopRules.Definition(upgrade);
            int level = CoopRules.Level(stats.Upgrades, upgrade);
            int cost = free ? 0 : UpgradeCost(upgrade);
            bool affordable = stats.Scrap >= cost;
            Color rarityColor = definition.Rarity == UpgradeRarity.Epic ? UITheme.Reward : definition.Rarity == UpgradeRarity.Rare ? UITheme.AccentText : UITheme.MutedText;
            string price = free ? $"<color={UITheme.Hex(UITheme.Success)}>FREE</color>"
                : affordable ? $"{cost} SCRAP" : $"<color={UITheme.Hex(UITheme.Opponent)}>{cost} SCRAP  ·  NEED {cost - stats.Scrap} MORE</color>";
            string progress = definition.MaxLevel == 1 ? "NEW" : level == 0 ? $"NEW  ·  UP TO {definition.MaxLevel} LEVELS" : $"LEVEL {level} → {level + 1} OF {definition.MaxLevel}";
            string label = $"{definition.Name}  ·  {price}\n"
                + $"<size={UITheme.MenuBodySize - 2}><color={UITheme.Hex(rarityColor)}>{definition.Rarity.ToString().ToUpperInvariant()}</color>  ·  {progress}</size>\n{definition.Description}";
            CoopUpgrade choice = upgrade;
            bool freeChoice = free;
            Button button = UITheme.NewButton(upgradeDialog.Content, label, UITheme.ButtonStyle.Secondary, () =>
            {
                CloseUpgradePicker();
                // Another pick follows this one (more saved free picks, or the paid pick after a free
                // one): the picker reopens once the host has taken this one
                if (freeChoice && (stats.FreePicks > 1 || paidPickLeft))
                {
                    pickPending = true;
                    pickFrom = stats.Upgrades;
                    pickAskedAt = Time.unscaledTime;
                }
                RPC_ChooseUpgrade((byte)choice);
            }, UITheme.MenuBodySize, 98f);
            HighlightWorkshopFocus(button);
            Text text = button.GetComponentInChildren<Text>(true);
            Image icon = UITheme.NewImage("Equipment icon", button.transform, rarityColor, 0f);
            icon.sprite = UITheme.EquipmentIcon((int)upgrade, false); icon.type = Image.Type.Simple; icon.raycastTarget = false;
            UITheme.Place(icon.rectTransform, new Vector2(0f,.5f), new Vector2(16f,0f), new Vector2(36f,36f));
            if (text != null)
            {
                text.rectTransform.offsetMin += new Vector2(60f, 0f);
                text.alignment = TextAnchor.MiddleLeft;
                text.supportRichText = true;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Overflow;
            }
            button.interactable = affordable;
            if (first == null && button.interactable) first = button;
        }
        foreach (CoopUpgrade upgrade in offer)
        {
            if (CoopRules.Definition(upgrade).Rarity != UpgradeRarity.Epic) continue;
            GameSfx.Play2D(GameSfx.EpicOffer, 0.05f);
            break;
        }
        if (offer.Count > 0 && free)
        {
            Text note = UITheme.NewLabel(upgradeDialog.Content, "REROLLS ARE FOR PAID PICKS", UITheme.MenuBodySize - 6, UITheme.MutedText, TextAnchor.MiddleCenter, 26f);
            UITheme.SetFont(note, UITheme.FontRole.Data);
        }
        if (offer.Count > 0 && !free)
        {
            int rerolls = CoopRules.RerollsThisWave(stats.Rerolls, OutbreakWave);
            int rerollCost = CoopRules.RerollCost(rerolls);
            bool canReroll = rerolls < CoopRules.MaxRerolls && stats.Scrap >= rerollCost;
            string rerollLabel = rerolls >= CoopRules.MaxRerolls ? "NO REROLLS LEFT THIS PREPARATION"
                : $"REROLL THE CARDS  ·  {rerollCost} SCRAP  ·  {CoopRules.MaxRerolls - rerolls} LEFT";
            Button reroll = UITheme.NewButton(upgradeDialog.Content, rerollLabel, UITheme.ButtonStyle.Secondary, () =>
            {
                CloseUpgradePicker();
                rerollPending = true;
                rerollFrom = stats.Rerolls;
                rerollAskedAt = Time.unscaledTime;
                RPC_RerollUpgrades(OutbreakWave);
            }, UITheme.MenuBodySize - 2, 52f);
            HighlightWorkshopFocus(reroll);
            reroll.interactable = canReroll;
            if (first == null && canReroll) first = reroll;
        }
        if (mods) AddWorkshopMods(stats, ref first);
        if (first != null) MenuNavigation.Focus(first);
    }

    // Keep rarity in the icon and label. Only the focused action gets a blue fill.
    private static void HighlightWorkshopFocus(Button button)
    {
        ColorBlock colors = button.colors;
        colors.selectedColor = new Color(.09f, .28f, .44f, 1f);
        colors.highlightedColor = colors.selectedColor;
        button.colors = colors;
    }

    // Personal modifications last for the run and are arranged two per row.
    private void AddWorkshopMods(PlayerStats stats, ref Button first)
    {
        Text heading = UITheme.NewLabel(upgradeDialog.Content, "DRONE MODIFICATIONS  ·  ANY TIME  ·  PERMANENT FOR THIS RUN",
            UITheme.MenuBodySize - 6, UITheme.MutedText, TextAnchor.MiddleLeft, 30f);
        UITheme.SetFont(heading, UITheme.FontRole.Data);
        GameObject grid = new GameObject("Modifications", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
        grid.transform.SetParent(upgradeDialog.Content, false);
        GridLayoutGroup layout = grid.GetComponent<GridLayoutGroup>();
        layout.cellSize = new Vector2(334f, 72f);
        layout.spacing = new Vector2(12f, 10f);
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = 2;
        int count = 0;
        for (int i = 0; i < StationRules.ModCount; i++)
        {
            CoopMod kind = (CoopMod)i;
            if (!WorkshopSellsMod(kind)) continue;
            count++;
            ModDefinition definition = StationRules.Definition(kind);
            int level = StationRules.Level(stats.Mods, kind);
            int cost = StationRules.Cost(stats.Mods, kind);
            string state = level >= definition.MaxLevel ? "FULLY INSTALLED"
                : definition.NeedsPower && !PowerRestored ? "NEEDS REACTOR POWER"
                : $"{cost} SCRAP  ·  {level} → {level + 1}/{definition.MaxLevel}";
            string label = $"{definition.Name}\n<size={UITheme.MenuBodySize - 3}>{state}</size>";
            CoopMod choice = kind;
            Button button = UITheme.NewButton(grid.transform, label, UITheme.ButtonStyle.Secondary, () =>
            {
                CloseUpgradePicker();
                RPC_BuyWorkshopMod((byte)choice);
            }, UITheme.MenuBodySize - 2, 72f);
            Text text = button.GetComponentInChildren<Text>(true);
            Image icon = UITheme.NewImage("Modification icon", button.transform, StationColor(kind), 0f);
            icon.sprite = UITheme.EquipmentIcon(i, true); icon.type = Image.Type.Simple; icon.raycastTarget = false;
            UITheme.Place(icon.rectTransform, new Vector2(0f, .5f), new Vector2(12f, 0f), new Vector2(30f, 30f));
            if (text != null)
            {
                text.rectTransform.offsetMin += new Vector2(48f, 0f);
                text.supportRichText = true;
                text.alignment = TextAnchor.MiddleLeft;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Overflow;
            }
            HighlightWorkshopFocus(button);
            button.interactable = StationRules.CanBuy(stats.Mods, kind, stats.Scrap, PowerRestored);
            if (first == null && button.interactable) first = button;
        }
        grid.GetComponent<LayoutElement>().preferredHeight = Mathf.CeilToInt(count / 2f) * 82f - 10f;
    }

    private void CloseUpgradePicker()
    {
        if (upgradeDialog == null) return;
        MenuDialog dialog = upgradeDialog;
        upgradeDialog = null;
        dialog.Close();
    }

    // Local records and challenges: each cleared wave, and the run's end
    private void RecordCoopWave(int wave)
    {
        if (FacilityBalanceEnabled || InRange || wave <= 0 || wave == recordedCoopWave || !Stats.ContainsKey(Runner.LocalPlayer)) return;
        recordedCoopWave = wave;
        bool best = Profile.outbreak.ClearWave(OutbreakDifficulty, OutbreakEndless, wave);
        if (FacilityBalanceEnabled) Profile.outbreak.RecordContainmentWave(OutbreakDifficulty, OutbreakEndless, wave);
        TrackChallenge(ChallengeStat.OutbreakWaves, 1, false);
        Data.SaveProfile(Launcher.myProfile);
        if (best && wave > 1) FeedbackUI.Callout("NEW OUTBREAK RECORD", $"WAVE {wave}", 2, priority: HudAttention.Priority.Low);
    }

    private float nextContainmentReconcile;
    private void ReconcileContainmentRewards(bool force)
    {
        if (!FacilityBalanceEnabled || InRange || ContainmentRunId == 0 || !Stats.ContainsKey(Runner.LocalPlayer)) return;
        if (!force && Time.unscaledTime < nextContainmentReconcile) return;
        nextContainmentReconcile = Time.unscaledTime + 0.25f;
        var records = Profile.outbreak;
        var receipt = records.Receipt(ContainmentRunId);
        bool archive = records.ArchiveCapEarned, crown = records.PatientZeroCrownEarned;
        bool hard = records.EvacuationCapEarned, nightmare = records.NightmareCapEarned;
        bool infectedFace = records.InfectedFaceEarned;
        bool changed = false;
        if (!receipt.journalMetadata && !receipt.finished)
        {
            receipt.journalMetadata = true;
            receipt.journalDifficulty = OutbreakDifficulty;
            receipt.journalEndless = OutbreakEndless;
            changed = true;
        }
        for (int i = 0; i < SecretRules.ArchiveCount; i++)
            if ((SecretArchives & (1 << i)) != 0) changed |= records.CollectArchive(i);
        int waves = receipt.TakeWaves(ContainmentClearedWave);
        if (waves > 0)
        {
            if (IsOperation)
            {
                // Objectives, not waves: kept apart from the survival maps' wave records
                bool record = ContainmentClearedWave > records.ContainmentBest(OutbreakDifficulty, false);
                records.wavesCleared += waves;
                records.RecordContainmentWave(OutbreakDifficulty, false, ContainmentClearedWave);
                TrackChallenge(ChallengeStat.OutbreakWaves, waves, false);
                if (record && ContainmentClearedWave > 1) FeedbackUI.Callout("NEW OPERATION RECORD", $"{ContainmentClearedWave}/{OperationRules.ObjectiveCount} OBJECTIVES", 2, priority: HudAttention.Priority.Low);
            }
            else
            {
                records.wavesCleared += waves - 1;
                records.RecordContainmentWave(OutbreakDifficulty, OutbreakEndless, ContainmentClearedWave);
                // ClearWave accounts for the final wave of the newly observed delta.
                bool best = records.ClearWave(OutbreakDifficulty, OutbreakEndless, ContainmentClearedWave);
                TrackChallenge(ChallengeStat.OutbreakWaves, waves, false);
                if (best && ContainmentClearedWave > 1) FeedbackUI.Callout("NEW OUTBREAK RECORD", $"WAVE {ContainmentClearedWave}", 2, priority: HudAttention.Priority.Low);
            }
            changed = true;
        }
        int bosses = receipt.TakeBosses(ContainmentBossCount);
        if (bosses > 0) { records.bossesDefeated += bosses; changed = true; }
        int contracts = receipt.TakeContracts(FacilityContractsDone);
        if (contracts > 0) { records.containmentContracts += contracts; TrackChallenge(ChallengeStat.OutbreakContracts, contracts, false); changed = true; }
        if (SecretPuzzleComplete && !receipt.puzzle) { receipt.puzzle = true; records.containmentPuzzleCompletions++; changed = true; }
        if (QuestComplete && !receipt.operation) { receipt.operation = true; records.patientZeroOperations++; changed = true; }
        if (CoopExtracted && !receipt.extraction)
        {
            receipt.extraction = true;
            records.RecordExtraction(OutbreakDifficulty, Mathf.CeilToInt(SecretRunTicks * Runner.DeltaTime));
            TrackChallenge(ChallengeStat.ContainmentExtractions, 1, false); changed = true;
        }
        if ((OutbreakPhase == CoopPhase.Victory || OutbreakPhase == CoopPhase.Defeat) && !receipt.finished)
        {
            receipt.finished = true;
            receipt.journalVictory = OutbreakPhase == CoopPhase.Victory;
            receipt.journalSeconds = Mathf.CeilToInt(SecretRunTicks * Runner.DeltaTime);
            records.FinishRun(OutbreakPhase == CoopPhase.Victory, LocalScrapEarned); changed = true;
        }
        if (!changed) return;
        Data.SaveProfile(Launcher.myProfile);
        if (!archive && records.ArchiveCapEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.ArchiveCap), 3);
        if (!crown && records.PatientZeroCrownEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.PatientZeroCrown), 3);
        if (!hard && records.EvacuationCapEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.EvacuationCap), 3);
        if (!nightmare && records.NightmareCapEarned) FeedbackUI.Callout("EXCLUSIVE CAP UNLOCKED", Hats.Name(Hats.NightmareCap), 3);
        AnnounceInfectedFace(infectedFace);
    }

    // Your first Outbreak victory unlocks the Infected face
    private void AnnounceInfectedFace(bool earnedBefore)
    {
        if (!earnedBefore && Profile.outbreak.InfectedFaceEarned)
            FeedbackUI.Callout("EXCLUSIVE FACE UNLOCKED", Faces.Name(Faces.Infected), 3);
    }

    private void RecordCoopRun()
    {
        if (!IsCoop || InRange || recordedCoopRun || !Stats.ContainsKey(Runner.LocalPlayer)) return;
        recordedCoopRun = true;
        if (FacilityBalanceEnabled) { ReconcileContainmentRewards(true); return; }
        bool victory = OutbreakPhase == CoopPhase.Victory;
        bool infectedFace = Profile.outbreak.InfectedFaceEarned;
        // The last survival wave is already clear even if the squad falls during evacuation.
        if (victory || ExtractionStarted) RecordCoopWave(ContainmentClearedWave);
        Profile.outbreak.FinishRun(victory, LocalScrapEarned);

        Data.SaveProfile(Launcher.myProfile);
        AnnounceInfectedFace(infectedFace);
    }

    #endregion
}
