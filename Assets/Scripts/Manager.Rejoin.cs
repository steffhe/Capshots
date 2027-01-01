using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Rejoining after a dropped connection. Every install has a random player key (PlayerPrefs) that it
// sends when it registers. When a player leaves a match being played, the host keeps their score and
// team under that key; if they come back to the same match (the menu's REJOIN card, NetworkSession.
// PendingRejoin), they get them back. Cleared when a new match starts. The host also sends every peer
// a copy (under a hash of the key, so peers never learn the key itself), and the copies are carried
// through a host migration (MigrationCarry.departed), so a player rejoining after one keeps their score.
// A host that leaves can't send its own copy, so its key's hash is replicated (HostKeyHash) and every peer
// adds the host's last known score to what it carries.
public partial class Manager
{
    private const string PlayerKeyPref = "player.key";

    // Host only: the key each connected player registered with
    private readonly Dictionary<PlayerRef, int> playerKeys = new Dictionary<PlayerRef, int>();
    // Every peer: the scores of those who left this match, by KeyHash of their key
    private readonly Dictionary<int, PlayerStats> departedPlayers = new Dictionary<int, PlayerStats>();
    // KeyHash of the host's own key
    [Networked] private int HostKeyHash { get; set; }

    // A one-way stand-in for a player key (FNV-1a with a salt), so the copies peers hold can't be
    // used to claim someone else's score
    private static int KeyHash(int key)
    {
        unchecked
        {
            uint h = 2166136261u;
            uint value = (uint)key ^ 0x5CA9C0DEu;
            for (int i = 0; i < 4; i++)
            {
                h ^= (value >> (i * 8)) & 0xFF;
                h *= 16777619u;
            }
            return (int)(h & 0x7FFFFFFF) | 1; // never 0, which RPC_DepartedGone takes as "all"
        }
    }

    internal static int PlayerKey
    {
        get
        {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
            if (SessionProbe.Enabled) return SessionProbe.Key;
#endif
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
        FlushAwardShots(player);
        if (!playerKeys.TryGetValue(player, out int key)) return;
        playerKeys.Remove(player);
        if (State == GameState.Playing && Stats.TryGet(player, out PlayerStats stats))
        {
            departedPlayers[KeyHash(key)] = stats;
            RPC_Departed(KeyHash(key), stats);
        }
    }

    // Every peer keeps a copy of a departed player's score, in case it becomes the host
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Departed(int keyHash, PlayerStats stats)
    {
        departedPlayers[keyHash] = stats;
    }

    // They came back (or a new match started: keyHash 0 clears them all)
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_DepartedGone(int keyHash)
    {
        if (keyHash == 0) departedPlayers.Clear();
        else departedPlayers.Remove(keyHash);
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
        int keyHash = KeyHash(key);
        if (!departedPlayers.TryGetValue(keyHash, out PlayerStats old)) return;
        departedPlayers.Remove(keyHash);
        RPC_DepartedGone(keyHash);
        stats.Kills = old.Kills;
        stats.Deaths = old.Deaths;
        stats.Capshots = old.Capshots;
        stats.Assists = old.Assists;
        stats.Snatches = old.Snatches;
        stats.Denies = old.Denies;
        stats.Captures = old.Captures;
        stats.ZoneSeconds = old.ZoneSeconds;
        stats.Scrap = old.Scrap;
        stats.Upgrades = old.Upgrades;
        stats.UpgradeWave = old.UpgradeWave;
        stats.FreePicks = old.FreePicks;
        stats.Rerolls = old.Rerolls;
        stats.Revives = old.Revives;
        stats.Downs = old.Downs;
        stats.ScrapEarned = old.ScrapEarned;
        stats.Mods = old.Mods;
        stats.DamageDealt = old.DamageDealt; stats.ScrapSpent = old.ScrapSpent; stats.DoorScrap = old.DoorScrap;
        stats.AwardTelemetry = old.AwardTelemetry;
        if (IsTeamMode) stats.Team = old.Team;
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled && stats.Username.ToString() == "PROBE3") SessionProbe.RejoinRestored = true;
#endif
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
