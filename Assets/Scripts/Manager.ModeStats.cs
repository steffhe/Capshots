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
        return new[] { capshots, p.kills.ToString(), p.deaths.ToString(), MatchResults.KillDeathRatio(p.kills, p.deaths) };
    }
}
