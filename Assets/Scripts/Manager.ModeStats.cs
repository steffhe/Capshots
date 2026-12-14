using System.Collections.Generic;
using Fusion;
using UnityEngine;

// The per-mode scoreboard counts (PlayerStats.Snatches, Denies, Captures, ZoneSeconds), counted by the
// host while the match is played, and the scoreboard columns each mode shows (Manager.Scoreboard.cs):
// free for all and teams: cap shots, kills, deaths, K/D; Cap Grab: cap shots, caps, snatches, denies;
// Gun Game: cap shots, ladder step, kills, deaths; Domination: points captured, time on points,
// kills, deaths; Outbreak: cap shots, kills, revives, scrap earned. Carried like the other stats through rejoining and host migration.
public partial class Manager
{
    private enum ModeStat { Snatches, Denies, Captures, ZoneSeconds }

    // Local, aggregate PvP balance record. No names, player IDs or network traffic.
    // Like the Outbreak pacing log, a migrated host starts a fresh segment.
    private sealed class WeaponBalanceEntry
    {
        public int shots, hits, damage, kills, contacts;
        public float distance;
        public int capshots;
        public readonly int[] contactsByRange = new int[3], damageByRange = new int[3], killsByRange = new int[3];
    }
    private readonly Dictionary<(string gun, bool bot), WeaponBalanceEntry> weaponBalance =
        new Dictionary<(string, bool), WeaponBalanceEntry>();

    internal bool RecordsWeaponBalance => HasStateAuthority && Runner != null && Runner.IsForward &&
        !IsCoop && !InRange && State == GameState.Playing;

    private static readonly Queue<string> balanceReports = new Queue<string>(3);
    internal static string RecentBalanceReports => balanceReports.Count == 0 ? "" : string.Join("\n", balanceReports);

    // One contact is one damaged target, even for a multi-pellet shot. A miss
    // has no known target range and belongs only in the overall trigger total.
    internal void RecordFormContact(string gun, bool bot, float metres, int applied, bool killed, bool capshot)
    {
        if (!RecordsWeaponBalance || applied <= 0) return;
        WeaponBalanceEntry entry = BalanceFor(gun, bot);
        int band = metres < 8f ? 0 : metres < 25f ? 1 : 2;
        entry.contactsByRange[band]++;
        entry.damageByRange[band] += applied;
        if (killed) entry.killsByRange[band]++;
        if (killed && capshot) entry.capshots++;
    }

    private WeaponBalanceEntry BalanceFor(string gun, bool bot)
    {
        var key = (gun, bot);
        if (!weaponBalance.TryGetValue(key, out WeaponBalanceEntry entry))
            weaponBalance[key] = entry = new WeaponBalanceEntry();
        return entry;
    }

    internal void RecordWeaponBalance(string gun, bool bot, int damage, int kills, int contacts, float distance)
    {
        if (!RecordsWeaponBalance) return;
        WeaponBalanceEntry entry = BalanceFor(gun, bot);
        entry.shots++;
        if (contacts > 0) entry.hits++;
        entry.damage += damage;
        entry.kills += kills;
        entry.contacts += contacts;
        entry.distance += distance;
    }

    private void FinishWeaponBalanceRecord()
    {
        if (!HasStateAuthority || weaponBalance.Count == 0) return;
        var report = new System.Text.StringBuilder();
        report.AppendLine($"Weapon balance | {Application.version} | {mode} | {CurrentMapName()} | {System.DateTime.Now:yyyy-MM-dd HH:mm}{(resumed ? " | post-migration segment" : "")}");
        foreach (var pair in weaponBalance)
        {
            WeaponBalanceEntry e = pair.Value;
            float accuracy = 100f * e.hits / Mathf.Max(1, e.shots);
            float range = e.contacts > 0 ? e.distance / e.contacts : 0f;
            report.AppendLine($"  {pair.Key.gun} ({(pair.Key.bot ? "bots" : "humans")}): {e.shots} shots, {e.hits} damaging shots, {accuracy:F1}% accuracy, {e.damage} damage, {e.kills} kills, {range:F1} m mean hit distance");
            report.AppendLine($"    {e.capshots} lethal capshots, {e.damage / (float)Mathf.Max(1, e.shots):F1} effective damage per trigger");
            for (int i = 0; i < 3; i++)
            {
                string rangeName = i == 0 ? "<8m" : i == 1 ? "8–<25m" : "25m+";
                report.AppendLine($"    {rangeName} | {e.contactsByRange[i]} contacts, {e.damageByRange[i]} effective damage, {e.killsByRange[i]} kills");
            }
        }
        if (balanceReports.Count >= 3) balanceReports.Dequeue();
        balanceReports.Enqueue(report.ToString());
        Debug.Log(report.ToString());
#if !UNITY_WEBGL || UNITY_EDITOR
        try { System.IO.File.AppendAllText(System.IO.Path.Combine(Application.persistentDataPath, "weapon-balance.txt"), report.ToString() + "\n"); }
        catch (System.Exception e) { Debug.LogWarning("Couldn't save weapon balance: " + e.Message); }
#endif
        weaponBalance.Clear();
    }

    // Host-only recent effective damage, cleared on death, full heal or departure.
    private readonly Dictionary<PlayerRef, Dictionary<PlayerRef, (int damage, float time)>> assistDamage =
        new Dictionary<PlayerRef, Dictionary<PlayerRef, (int, float)>>();
    private const float AssistWindow = 8f;
    private const int AssistXp = 50;

    internal void RecordPvPDamage(PlayerRef victim, PlayerRef attacker, int damage)
    {
        if (!HasStateAuthority || !IsTeamMode || IsCoop || InRange || State != GameState.Playing ||
            !attacker.IsRealPlayer || !victim.IsRealPlayer || attacker == victim || damage <= 0 ||
            !AreEnemies(attacker.PlayerId, victim.PlayerId) || !Stats.TryGet(attacker, out _) || !Stats.TryGet(victim, out _)) return;
        if (!assistDamage.TryGetValue(victim, out var hits))
            assistDamage[victim] = hits = new Dictionary<PlayerRef, (int, float)>();
        float now = Runner.SimulationTime;
        hits.TryGetValue(attacker, out var previous);
        int amount = now - previous.time <= AssistWindow ? previous.damage + damage : damage;
        hits[attacker] = (amount, now);
    }

    internal void ClearPvPDamage(PlayerRef victim) => assistDamage.Remove(victim);

    private void RemovePvPDamage(PlayerRef player)
    {
        assistDamage.Remove(player);
        foreach (var hits in assistDamage.Values) hits.Remove(player);
    }

    private void AwardEliminationAssists(PlayerRef victim, PlayerRef killer)
    {
        if (!assistDamage.TryGetValue(victim, out var hits)) return;
        assistDamage.Remove(victim);
        if (!IsTeamMode || IsCoop || InRange || !killer.IsRealPlayer || killer == victim ||
            !AreEnemies(killer.PlayerId, victim.PlayerId)) return;
        int team = GetTeam(killer.PlayerId);
        if (team < 0) return;
        Player body = Player.FindPlayer(victim);
        int maxHealth = body != null ? body.MaxHealthNow : 1000;
        float now = Runner.SimulationTime;
        foreach (var entry in hits)
        {
            PlayerRef helper = entry.Key;
            if (helper == killer || GetTeam(helper.PlayerId) != team ||
                !AreEnemies(helper.PlayerId, victim.PlayerId) ||
                !AssistRules.Qualifies(entry.Value.damage, maxHealth, now - entry.Value.time) ||
                !Stats.TryGet(helper, out PlayerStats stats)) continue;
            stats.Assists++;
            Stats.Set(helper, stats);
            RPC_EliminationAssist(helper.PlayerId);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_EliminationAssist(int actor)
    {
        if (actor != LocalActor) return;
        Summary.assists++;
        Profile.stats.assists++;
        AwardXp(AssistXp, "ELIMINATION ASSIST");
    }

    // Host only: capture steps each player has spent on a point, towards their next whole second
    private readonly Dictionary<PlayerRef, int> zoneSteps = new Dictionary<PlayerRef, int>();

    private void CountModeStat(PlayerRef player, ModeStat stat, int amount = 1)
    {
        if (!Stats.TryGet(player, out PlayerStats stats)) return;
        switch (stat)
        {
            case ModeStat.Snatches: stats.Snatches += (short)amount; break;
            case ModeStat.Denies: stats.Denies += (short)amount; break;
            case ModeStat.Captures: stats.Captures += (short)amount; break;
            case ModeStat.ZoneSeconds: stats.ZoneSeconds += (short)amount; break;
        }
        Stats.Set(player, stats);
    }

    // Host only, each capture step while the match is played: every living drone on a point gets the
    // step; each CaptureStepsPerSecond of them is a second on the scoreboard
    private void CountZoneTime()
    {
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            bool on = false;
            for (int i = 0; i < points.Count && !on; i++) on = OnPoint(i, p.transform.position);
            if (!on) continue;
            zoneSteps.TryGetValue(p.Owner, out int steps);
            steps++;
            if (steps >= DominationRules.CaptureStepsPerSecond)
            {
                steps = 0;
                CountModeStat(p.Owner, ModeStat.ZoneSeconds);
            }
            zoneSteps[p.Owner] = steps;
        }
    }

    // Host only: a point was captured; each living drone of that team standing on it gets the capture
    private void CountCapture(int point, int team)
    {
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            if (GetTeam(p.ActorId) != team || !OnPoint(point, p.transform.position)) continue;
            CountModeStat(p.Owner, ModeStat.Captures);
        }
    }

    // The scoreboard's four stat column headings for this mode (after # and PLAYER)
    private string[] BoardHeadings()
    {
        if (IsCoop) return new[] { "CAPSHOTS", "KILLS", "REVIVES", "SCRAP" };
        if (IsDomination) return new[] { "CAPTURES", "ZONE TIME", "KILLS", "DEATHS" };
        if (IsObjectiveCapMode) return new[] { "CAPSHOTS", ScoreWord, "DEATHS", "SNATCHES" };
        if (IsCapGrab) return new[] { "CAPSHOTS", "CAPS", "SNATCHES", "DENIES" };
        if (IsGunGame) return new[] { "CAPSHOTS", "STEP", "KILLS", "DEATHS" };
        if (mode == MatchMode.TeamDeathmatch) return new[] { "CAPSHOTS", "KILLS", "DEATHS", "ASSISTS" };
        return new[] { "CAPSHOTS", "KILLS", "DEATHS", "K/D" };
    }

    // The first stat column is cap shots (with the gold sparkle over it) in every mode but Domination
    private bool BoardShowsCapshots => !IsDomination;

    // A player's four stat cells for this mode
    private string[] BoardValues(PlayerInfo p)
    {
        string capshots = $"<color={UITheme.Hex(UITheme.Capshot)}>{p.capshots}</color>";
        if (IsCoop) return new[] { capshots, p.kills.ToString(), p.revives.ToString(), p.scrapEarned.ToString() };
        if (IsDomination) return new[] { p.captures.ToString(), HudRules.ClockText(p.zoneSeconds), p.kills.ToString(), p.deaths.ToString() };
        if (IsObjectiveCapMode) return new[] { capshots, p.kills.ToString(), p.deaths.ToString(), p.snatches.ToString() };
        if (IsCapGrab) return new[] { capshots, p.kills.ToString(), p.snatches.ToString(), p.denies.ToString() };
        if (IsGunGame)
        {
            string step = GunGameRules.Unarmed(p.kills) ? "SNATCH" : $"{HudRules.GunGameForm(p.kills)}/{GunGameRules.Steps}";
            return new[] { capshots, step, p.kills.ToString(), p.deaths.ToString() };
        }
        if (mode == MatchMode.TeamDeathmatch) return new[] { capshots, p.kills.ToString(), p.deaths.ToString(), p.assists.ToString() };
        return new[] { capshots, p.kills.ToString(), p.deaths.ToString(), MatchResults.KillDeathRatio(p.kills, p.deaths) };
    }
}
