using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Rejoining after a dropped connection. Every install has a random player key (PlayerPrefs) that it
// sends when it registers. When a player leaves a match being played, the host keeps their score and
// team under that key; if they come back to the same match (the menu's REJOIN card, NetworkSession.
// PendingRejoin), they get them back. Host only, cleared when a new match starts. Not carried through
// a host migration: the old host held it (a player rejoining after one starts on 0).
public partial class Manager
{
    private const string PlayerKeyPref = "player.key";

    // Host only: the key each connected player registered with, and the scores of those who left
    private readonly Dictionary<PlayerRef, int> playerKeys = new Dictionary<PlayerRef, int>();
    private readonly Dictionary<int, PlayerStats> departedPlayers = new Dictionary<int, PlayerStats>();

    private static int PlayerKey
    {
        get
        {
            int key = PlayerPrefs.GetInt(PlayerKeyPref, 0);
            if (key == 0)
            {
                key = Random.Range(1, int.MaxValue);
                PlayerPrefs.SetInt(PlayerKeyPref, key);
                PlayerPrefs.Save();
            }
            return key;
        }
    }

    // The session ended because the connection dropped (not because the host left or we did)
    public static bool IsConnectionLoss(ShutdownReason reason)
    {
        return reason == ShutdownReason.ConnectionTimeout || reason == ShutdownReason.PhotonCloudTimeout ||
               reason == ShutdownReason.OperationTimeout || reason == ShutdownReason.Error;
    }

    // Host only, as a player leaves
    private void RememberDeparted(PlayerRef player)
    {
        if (!playerKeys.TryGetValue(player, out int key)) return;
        playerKeys.Remove(player);
        if (State == GameState.Playing && Stats.TryGet(player, out PlayerStats stats)) departedPlayers[key] = stats;
    }

    // Host only, as a player registers (not after a host migration, which has its own way back)
    private void RestoreDeparted(PlayerRef player, ref PlayerStats stats, int key)
    {
        if (key == 0) return;
        // Back before the host noticed the old connection was gone: that one is dropped now, and its
        // score comes along (so does a second tab of the same install, which replaces the first)
        bool stale = false;
        PlayerRef stalePlayer = default;
        foreach (KeyValuePair<PlayerRef, int> entry in playerKeys)
        {
            if (entry.Value != key || entry.Key == player) continue;
            stalePlayer = entry.Key;
            stale = true;
        }
        if (stale)
        {
            RememberDeparted(stalePlayer);
            if (Runner.IsPlayerValid(stalePlayer)) Runner.Disconnect(stalePlayer, null);
        }
        playerKeys[player] = key;
        if (!departedPlayers.TryGetValue(key, out PlayerStats old)) return;
        departedPlayers.Remove(key);
        stats.Kills = old.Kills;
        stats.Deaths = old.Deaths;
        stats.Capshots = old.Capshots;
        stats.Snatches = old.Snatches;
        stats.Denies = old.Denies;
        stats.Captures = old.Captures;
        stats.ZoneSeconds = old.ZoneSeconds;
        if (IsTeamMode) stats.Team = old.Team;
        RPC_Rejoined(stats.Username.ToString());
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Rejoined(string username)
    {
        FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(username)} REJOINED");
    }

    // New host after a migration: the room list learns whether it is a browser host now (QuickPlayRules)
    private void MarkHostPlatform()
    {
        if (NetworkSession.IsPractice(Runner)) return;
        Dictionary<string, SessionProperty> properties = new Dictionary<string, SessionProperty>();
        var current = NetworkSession.MatchProperties(Runner);
        if (current != null) foreach (KeyValuePair<string, SessionProperty> entry in current) properties[entry.Key] = entry.Value;
        properties[NetworkSession.BrowserHostProperty] = NetworkSession.BrowserHostValue;
        NetworkSession.UpdateMatchProperties(Runner, properties);
    }
}
