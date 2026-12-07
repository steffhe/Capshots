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
