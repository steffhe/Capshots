// Outbreak squad bots pitching in (host only). Between waves a bot puts its own Scrap into the next
// scrap door: the door a person last pinged, otherwise the locked door nearest the squad's person.
// It never opens a door on its own unless a person pinged that door: unpinged, it stops one Scrap
// short so a person decides when a route opens (one Ready press). It never touches the Facility Fund
// or anyone else's Scrap. Once every route is open it spends on Workshop modifications instead; in a
// wave it fires an arc trap it is standing at when a crowd of infected is in it. Bots also ping
// dangerous infected (Brute, Sentinel, Overloader, Corruptor) and the door they're funding, rate
// limited so the squad's screens stay readable. BotBrain.Outbreak.cs walks bots to doors and Workshops;
// purchases happen here in the host tick (TickBotSupport) with the same reach, power and price
// rules as a person's. Nothing here is networked state: targets rebuild after host migration.
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public partial class Manager
{
    // A person's door ping steers bots for this long
    private const float BotDoorPinSeconds = 45f;
    // Not worth the walk for less
    private const int BotDoorMinimum = 50;
    // Infected inside a trap (plus this margin) before a bot pays for it
    private const int BotTrapCrowd = 4;
    private const float BotTrapMargin = 2.5f;
    // One bot ping every BotSquadPingGap seconds at most, and each bot every BotPingGap
    private const float BotPingGap = 12f, BotSquadPingGap = 4f;

    private readonly Dictionary<PlayerRef, int> botDoorTargets = new Dictionary<PlayerRef, int>();
    private readonly Dictionary<PlayerRef, float> botPingAt = new Dictionary<PlayerRef, float>();
    private float squadBotPingAt = -100f;
    private int pinnedDoor;
    private float pinnedDoorAt = -100f;

    private static readonly CoopMod[] BotModOrder =
        { CoopMod.ShieldPlus, CoopMod.Reboot, CoopMod.AmmoForge, CoopMod.Overdrive, CoopMod.QuickCharge, CoopMod.CapAmplifier };

    private bool HasLockedRoutes => coopDoors.Exists(door => door.ForSale && door.effect != CoopMapDoor.VaultEffect && !CoopRules.IsDoorOpen(OpenDoors, door.id));

    // Host, from BotBrain between fights in a preparation: the spot to stand at to fund the next door
    internal bool TryBotDoor(Player bot, UnityEngine.AI.NavMeshPath scratch, out Vector3 stand)
    {
        stand = default;
        if (!HasStateAuthority || bot == null || !bot.IsBot || !hasScrapDoors || CoopMigrationPaused
            || OutbreakPhase != CoopPhase.Preparing || State != GameState.Playing || !Stats.TryGet(bot.Owner, out PlayerStats stats)
            || BotDoorScrap(bot, stats) < BotDoorMinimum)
        {
            if (bot != null) botDoorTargets.Remove(bot.Owner);
            return false;
        }
        RefreshPinnedDoor();
        CoopMapDoor door = pinnedDoor != 0 ? DoorWithId(pinnedDoor) : null;
        if (door == null || !BotCanFundDoor(door, true)) door = DoorNearestPerson();
        if (door == null || !BotCanFundDoor(door, door.id == pinnedDoor) || !BotDoorStand(door, bot.transform.position, scratch, out stand))
        {
            botDoorTargets.Remove(bot.Owner);
            return false;
        }
        if (!botDoorTargets.TryGetValue(bot.Owner, out int previous) || previous != door.id)
            BotPing(bot, door.bounds.center, default, PingCategory.Door);
        botDoorTargets[bot.Owner] = door.id;
        return true;
    }

    // The newest door ping from a person (not a bot) marks the door bots should fund
    private void RefreshPinnedDoor()
    {
        foreach (Ping ping in pings)
        {
            if (ping.category != PingCategory.Door || IsBotActor(ping.from.PlayerId) || ping.shownAt <= pinnedDoorAt) continue;
            CoopMapDoor best = null;
            float bestDistance = 16f;
            foreach (CoopMapDoor door in coopDoors)
            {
                float d = door.bounds.SqrDistance(ping.point);
                if (d < bestDistance) { bestDistance = d; best = door; }
            }
            if (best == null) continue;
            pinnedDoor = best.id;
            pinnedDoorAt = ping.shownAt;
        }
        if (pinnedDoor != 0 && (Time.unscaledTime - pinnedDoorAt > BotDoorPinSeconds || CoopRules.IsDoorOpen(OpenDoors, pinnedDoor))) pinnedDoor = 0;
    }

    // Scrap a bot puts into doors: all of it, less the cheapest card on offer while it still has
    // this preparation's pick to buy, so it saves up for upgrades too
    private int BotDoorScrap(Player bot, PlayerStats stats)
    {
        int keep = 0;
        if (HasWorkshop && CanPickUpgrade(bot.Owner, stats, out bool free, CoopRules.ReachSlack, false) && !free)
        {
            keep = int.MaxValue;
            foreach (CoopUpgrade choice in OfferFor(stats)) keep = Mathf.Min(keep, UpgradeCost(choice));
            if (keep == int.MaxValue) keep = 0;
        }
        return Mathf.Max(0, stats.Scrap - keep);
    }

    // A locked route door a bot may ever pay into (not the Vault, boss or legacy power doors)
    private bool BotDoorEligible(CoopMapDoor door) =>
        door.ForSale && door.effect != CoopMapDoor.VaultEffect && door.effect != CoopMapDoor.PowerEffect
        && (door.effect != CoopMapDoor.PoweredEffect || PowerRestored)
        && door.id >= 1 && door.id <= CoopRules.MaxDoorId && !CoopRules.IsDoorOpen(OpenDoors, door.id);

    // Eligible, with room for bot Scrap (unpinned: up to one short of the price)
    private bool BotCanFundDoor(CoopMapDoor door, bool pinned) =>
        BotDoorEligible(door) && DoorContribution(door) < door.cost - (pinned ? 0 : 1);

    // The eligible door nearest a person who's up (within 40 m), the way the squad is likely heading. One
    // already filled as far as bots may goes nowhere else: bots don't spread Scrap over other doors.
    private CoopMapDoor DoorNearestPerson()
    {
        CoopMapDoor best = null;
        float bestDistance = 40f * 40f;
        foreach (Player person in Player.All)
        {
            if (person == null || person.IsBot || person.IsDead || person.IsDowned || person.Object == null || !person.Object.IsValid) continue;
            foreach (CoopMapDoor door in coopDoors)
            {
                if (!BotDoorEligible(door)) continue;
                float d = door.bounds.SqrDistance(person.transform.position);
                if (d < bestDistance) { bestDistance = d; best = door; }
            }
        }
        return best;
    }

    // A walkable spot just in front of any part of the door, on the bot's side (shortest path)
    private bool BotDoorStand(CoopMapDoor target, Vector3 from, UnityEngine.AI.NavMeshPath scratch, out Vector3 stand)
    {
        stand = default;
        float best = float.MaxValue;
        foreach (CoopMapDoor door in coopDoors)
        {
            if (door.id != target.id) continue;
            Vector3 extents = door.bounds.extents;
            Vector3 axis = extents.x < extents.z ? Vector3.right : Vector3.forward;
            float offset = Mathf.Min(extents.x, extents.z) + 1.2f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 probe = door.bounds.center + axis * (side * offset);
                probe.y = door.bounds.min.y + 0.3f;
                if (!BotNavigation.Snap(probe, 2f, out Vector3 ground) || !NearDoor(door, ground, 0f)) continue;
                if (!BotNavigation.FindPath(from, ground, scratch, out bool complete) || !complete) continue;
                Vector3[] route = scratch.corners;
                float length = 0f;
                for (int i = 1; i < route.Length; i++) length += Vector3.Distance(route[i - 1], route[i]);
                if (length >= best) continue;
                best = length;
                stand = ground;
            }
        }
        return best < float.MaxValue;
    }

    // Host tick (TickCoopPower): bots at their door pay in; in a wave, bots at a trap fire it on a crowd
    private void TickBotSupport()
    {
        if (Runner.Tick.Raw % 20 != 0 || State != GameState.Playing) return;
        bool preparing = OutbreakPhase == CoopPhase.Preparing;
        bool wave = OutbreakPhase == CoopPhase.WaveActive;
        if (!preparing && !wave) return;
        bool locked = HasLockedRoutes;
        foreach (Player bot in Player.All)
        {
            if (bot == null || !bot.IsBot || bot.IsDead || bot.IsDowned || !Stats.TryGet(bot.Owner, out PlayerStats stats)) continue;
            if (preparing && botDoorTargets.TryGetValue(bot.Owner, out int id)) BotFundDoor(bot, stats, id);
            else if (wave && PowerRestored) BotFireTrap(bot, stats, locked);
        }
    }

    private void BotFundDoor(Player bot, PlayerStats stats, int id)
    {
        CoopMapDoor door = DoorWithId(id);
        if (door == null) return;
        bool pinned = id == pinnedDoor;
        if (!BotCanFundDoor(door, pinned)) { botDoorTargets.Remove(bot.Owner); return; }
        bool near = false;
        foreach (CoopMapDoor part in coopDoors)
        {
            if (part.id == id && NearDoor(part, bot.transform.position, 0f)) { near = true; break; }
        }
        if (!near) return;
        int contributed = DoorContribution(door);
        int share = Mathf.Min(BotDoorScrap(bot, stats), door.cost - (pinned ? 0 : 1) - contributed);
        botDoorTargets.Remove(bot.Owner);
        if (share <= 0) return;
        stats.Scrap -= share;
        stats.ScrapSpent += share; stats.DoorScrap += share;
        LedgerSpend(bot.Owner, ScrapSink.Door, share);
        Stats.Set(bot.Owner, stats);
        contributed += share;
        DoorContributions.Set(door.id, contributed);
        if (contributed >= door.cost)
        {
            OpenDoors = CoopRules.OpenDoor(OpenDoors, door.id);
            ApplyCoopDoors();
            RPC_DoorOpened((byte)door.id, bot.Owner);
        }
        else RPC_DoorContribution((byte)door.id, bot.Owner, share, contributed);
    }

    // Only Scrap beyond what bots keep for doors, and only on a crowd inside the trap
    private void BotFireTrap(Player bot, PlayerStats stats, bool locked)
    {
        int reserve = locked ? FacilityBalance.BotReserve(PowerRestored, true) : 0;
        if (stats.Scrap - StationRules.TrapCost < reserve) return;
        float reach = StationRules.TrapReach;
        int count = Mathf.Min(coopTraps.Count, MaxCoopTraps);
        for (int i = 0; i < count; i++)
        {
            Bounds bounds = coopTraps[i].bounds;
            if (bounds.SqrDistance(bot.transform.position) > reach * reach || TrapBoostTicks[i] > 0 || TrapCooldownTicks[i] > 0) continue;
            bounds.Expand(BotTrapMargin * 2f);
            int crowd = 0;
            foreach (InfectedDrone infected in InfectedDrone.All)
                if (infected != null && !infected.IsDead && bounds.Contains(infected.transform.position)) crowd++;
            if (crowd < BotTrapCrowd) continue;
            ActivateTrap(bot.Owner, (byte)i);
            return;
        }
    }

    // The first modification a bot can afford, once every route is open (Scrap goes to doors first)
    private CoopMod? BotModToBuy(PlayerStats stats, bool locked)
    {
        if (locked || OutbreakPhase != CoopPhase.Preparing) return null;
        foreach (CoopMod kind in BotModOrder)
            if (WorkshopSellsMod(kind) && StationRules.CanBuy(stats.Mods, kind, stats.Scrap, PowerRestored)) return kind;
        return null;
    }

    // Host, from BotBrain on a new target: pings a dangerous infected for the squad
    internal void BotSpotted(Player bot, InfectedDrone infected)
    {
        if (infected == null || infected.IsDead || infected.Object == null) return;
        InfectedKind kind = infected.Kind;
        if (kind != InfectedKind.Brute && kind != InfectedKind.Sentinel && kind != InfectedKind.Overloader && kind != InfectedKind.Corruptor) return;
        foreach (Ping ping in pings)
            if (ping.enemy && ping.target == infected.Object.Id) return;
        BotPing(bot, infected.transform.position, infected.Object.Id, PingCategory.Enemy);
    }

    private void BotPing(Player bot, Vector3 point, NetworkId target, PingCategory category)
    {
        if (!HasStateAuthority || !IsCoop || CoopMigrationPaused || State != GameState.Playing || bot == null) return;
        float now = Time.unscaledTime;
        if (now - squadBotPingAt < BotSquadPingGap || (botPingAt.TryGetValue(bot.Owner, out float at) && now - at < BotPingGap)) return;
        squadBotPingAt = now;
        botPingAt[bot.Owner] = now;
        RPC_ShowPing(bot.Owner, point, target, (byte)category);
    }
}
