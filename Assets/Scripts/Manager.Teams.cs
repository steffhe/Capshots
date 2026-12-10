using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Team modes (Team Deathmatch, Team Cap Grab, Domination): teams, team score and team colours. The team score on
// the HUD is part of the score strip (Manager.ScoreStrip.cs).
public partial class Manager
{
    public MatchMode mode = MatchMode.FreeForAll;
    public bool IsTeamMode => LobbySetupRules.IsTeamMode((int)mode);

    // Blue against red, or against orange with the colour blind setting (GameSettings.Colourblind)
    private static readonly string[] StandardTeamNames = { "BLUE", "RED" };
    private static readonly string[] ColourblindTeamNames = { "BLUE", "ORANGE" };
    private static readonly Color[] StandardTeamColors = { new Color(0.3f, 0.6f, 1f), new Color(1f, 0.35f, 0.3f) };
    private static readonly Color[] ColourblindTeamColors = { new Color(0.2f, 0.55f, 1f), new Color(1f, 0.62f, 0.1f) };
    public static string[] TeamNames => GameSettings.Colourblind ? ColourblindTeamNames : StandardTeamNames;
    public static Color[] TeamColors => GameSettings.Colourblind ? ColourblindTeamColors : StandardTeamColors;
    public static string TeamHex(int team) => GameSettings.Colourblind ? (team == 0 ? "#338cff" : "#ff9e1a") : (team == 0 ? "#4d99ff" : "#ff594d");

    // The colour setting changed mid-match: everyone's body, hands, gun pieces and hat refresh as
    // they do when the teams change
    private void OnColoursChanged()
    {
        TeamsVersion++;
        RefreshScoreStrip();
    }

    // Goes up whenever the player list changes, so players know to refresh their team colours
    public static int TeamsVersion { get; private set; }

    private int announcedTeam = -1;

    // Score kept by a team when one of its players was moved to the other to even the teams
    // (TeamBalance, Manager.Spawning.cs): their kills stay where they were earned. Remembered here so
    // the results still add it up once the session has closed.
    [Networked, Capacity(2)] private NetworkArray<int> TeamScoreAdjust => default;
    private readonly int[] knownTeamScoreAdjust = new int[2];
    private int TeamScoreCarried(int team)
    {
        if (team < 0 || team > 1) return 0;
        if (Object != null && Object.IsValid) knownTeamScoreAdjust[team] = TeamScoreAdjust[team];
        return knownTeamScoreAdjust[team];
    }

    // Host only: moves a player to the other team, leaving their score with the team they leave
    private void MoveToOtherTeam(Fusion.PlayerRef player, PlayerStats stats)
    {
        int from = stats.Team, to = 1 - stats.Team;
        TeamScoreAdjust.Set(from, TeamScoreAdjust[from] + stats.Kills);
        TeamScoreAdjust.Set(to, TeamScoreAdjust[to] - stats.Kills);
        stats.Team = (byte)to;
        Stats.Set(player, stats);
    }

    // Host only, as someone respawns in a team match: moves them if their team is too big (TeamBalance)
    private void BalanceTeamsOnRespawn(Fusion.PlayerRef player)
    {
        if (!IsTeamMode || State != GameState.Playing || InRange || !Stats.TryGet(player, out PlayerStats stats)) return;
        int own = 0, other = 0, botsOwn = 0;
        foreach (KeyValuePair<Fusion.PlayerRef, PlayerStats> entry in Stats)
        {
            if (entry.Value.Team != stats.Team) { other++; continue; }
            own++;
            if (IsBot(entry.Key)) botsOwn++;
        }
        if (TeamBalance.ShouldMove(own, other, IsBot(player), botsOwn)) MoveToOtherTeam(player, stats);
    }

    // The player's team in team mode, or -1 in free for all or if they aren't known yet
    public int GetTeam(int actor)
    {
        if (!IsTeamMode) return -1;
        // Damage runs on the host; a cached UI roster can lag a respawn/team change by a tick.
        if (actor >= 0 && Object != null && Object.IsValid && HasStateAuthority &&
            Stats.TryGet(PlayerRef.FromEncoded(actor + 1), out PlayerStats live)) return live.Team;
        int index = FindPlayerIndex(actor);
        return index >= 0 ? playerInfo[index].team : -1;
    }

    public bool AreEnemies(int actorA, int actorB)
    {
        return LobbySetupRules.AreEnemies((int)mode, actorA, actorB,
            IsTeamMode ? GetTeam(actorA) : -1, IsTeamMode ? GetTeam(actorB) : -1);
    }

    // Independent per-shooter budgets keep later failures visible even after an early burst.
    private readonly Dictionary<int, int> combatTraceNormal = new Dictionary<int, int>();
    private readonly Dictionary<int, float> combatTraceNextFailure = new Dictionary<int, float>();
    private int combatTraceFailureBudget = 96, combatTraceMissBudget = 32;
    private readonly Dictionary<int, float> combatTraceNextMiss = new Dictionary<int, float>();
    internal bool TryTraceLobbyMiss(int actor)
    {
        if (Object == null || !Object.IsValid || !HasStateAuthority || mode != MatchMode.FreeForAll ||
            !fromDedicatedLobby || State != GameState.Playing || combatTraceMissBudget <= 0 ||
            (combatTraceNextMiss.TryGetValue(actor, out float next) && Time.realtimeSinceStartup < next)) return false;
        combatTraceNextMiss[actor] = Time.realtimeSinceStartup + 5f;
        combatTraceMissBudget--;
        return true;
    }
    internal bool TryTraceLobbyCombat(int actor, bool unexpected)
    {
        if (Object == null || !Object.IsValid || !HasStateAuthority || mode != MatchMode.FreeForAll || !fromDedicatedLobby ||
            State != GameState.Playing) return false;
        if (unexpected)
        {
            if (combatTraceFailureBudget <= 0 || (combatTraceNextFailure.TryGetValue(actor, out float next) &&
                Time.realtimeSinceStartup < next)) return false;
            combatTraceNextFailure[actor] = Time.realtimeSinceStartup + 2f;
            combatTraceFailureBudget--;
            return true;
        }
        combatTraceNormal.TryGetValue(actor, out int count);
        if (count >= 12) return false;
        combatTraceNormal[actor] = count + 1;
        return true;
    }

    // The team's score: its kills (caps in Team Cap Grab), or the points it has earned in Domination
    public int TeamKills(int team)
    {
        if (IsDomination) return DominationScore(team);
        if (IsCapHeist) return HeistScore(team);
        int kills = TeamScoreCarried(team);
        foreach (PlayerInfo p in playerInfo)
        {
            if (p.team == team) kills += p.kills;
        }
        return kills;
    }

    // 0 or 1, or -1 for a draw
    private int WinningTeam()
    {
        int blue = TeamKills(0);
        int red = TeamKills(1);
        if (blue == red) return -1;
        return blue > red ? 0 : 1;
    }

    // Host only: put new players on the smaller team, or the one that's behind
    private byte ChooseTeamForNewPlayer()
    {
        // Counted from the networked stats, which are always up to date on the host
        int blueCount = 0, redCount = 0;
        foreach (KeyValuePair<Fusion.PlayerRef, PlayerStats> entry in Stats)
        {
            if (entry.Value.Team == 0) blueCount++; else redCount++;
        }

        if (blueCount != redCount) return (byte)(blueCount < redCount ? 0 : 1);
        return (byte)(HostTeamKills(0) <= HostTeamKills(1) ? 0 : 1);
    }

    private string TeamHeader()
    {
        string score = $"<color={TeamHex(0)}>{TeamNames[0]} {TeamKills(0)}</color>  -  <color={TeamHex(1)}>{TeamKills(1)} {TeamNames[1]}</color>";
        if (state != GameState.Ending) return LoadingScreen.ModeName((int)mode) + "   " + score;

        int winner = WinningTeam();
        string result = winner < 0 ? "DRAW" : $"<color={TeamHex(winner)}>{TeamNames[winner]} TEAM WINS</color>";
        return result + "   " + score;
    }

    private void AnnounceTeam()
    {
        if (!IsTeamMode) return;

        int myTeam = GetTeam(LocalActor);
        if (myTeam < 0 || myTeam == announcedTeam) return;

        bool moved = announcedTeam >= 0;
        announcedTeam = myTeam;
        ShowMessage(moved ? $"TEAMS EVENED  ·  YOU'RE NOW ON <color={TeamHex(myTeam)}>{TeamNames[myTeam]}</color> TEAM"
            : $"YOU ARE ON <color={TeamHex(myTeam)}>{TeamNames[myTeam]}</color> TEAM");
    }
}
