using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Keeping a public room pleasant. Everyone can mute another player's chat (local only, by name, for
// the rest of this run of the game). The host can remove a player: they're told why, disconnected a
// second later (with the idle kicks, Manager.Idle.cs) and a bot takes their place as for anyone who
// leaves. Removal is by player key (Manager.Rejoin.cs), so the same install can't rejoin the room;
// every peer keeps the key's hash, so a host migration doesn't forget it. The list belongs to one
// room and is dropped when another is joined. Opened from the pause menu's PLAYERS button.
public partial class Manager
{
    // Every peer: hashes of the player keys removed from this room, and the room they belong to
    private static readonly HashSet<int> removedKeys = new HashSet<int>();
    private static string removedRoom;
    // Local: names whose chat is hidden
    private static readonly HashSet<string> mutedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // Everyone: this player was removed by the host (read when the session ends, ShowDisconnected)
    public static bool RemovedByHost { get; private set; }

    public static bool IsMuted(string username) => !string.IsNullOrEmpty(username) && mutedNames.Contains(username);
    public static void ToggleLobbyMute(string username)
    {
        if (string.IsNullOrEmpty(username)) return;
        if (!mutedNames.Remove(username)) mutedNames.Add(username);
    }
    internal static bool LobbyKeyRemoved(NetworkRunner runner, int key) =>
        key > 0 && RemovedKeys(runner).Contains(KeyHash(key));
    internal static bool BanLobbyKey(NetworkRunner runner, int key)
    {
        if (runner == null || !runner.IsServer || key <= 0) return false;
        var keys = RemovedKeys(runner);
        int hash = KeyHash(key);
        if (keys.Contains(hash)) return true;
        if (keys.Count >= LobbySocialRules.MaxRemovedHashes) return false;
        keys.Add(hash);
        return true;
    }
    internal static int[] LobbyRemovedHashes(NetworkRunner runner)
    {
        var keys = RemovedKeys(runner);
        var hashes = new int[Math.Min(keys.Count, LobbySocialRules.MaxRemovedHashes)];
        int i = 0;
        foreach (int hash in keys) { if (i == hashes.Length) break; hashes[i++] = hash; }
        return hashes;
    }
    internal static void MergeLobbyRemovedHashes(NetworkRunner runner, int[] hashes)
    {
        var keys = RemovedKeys(runner);
        if (hashes == null) return;
        foreach (int hash in hashes)
            if (hash > 0 && keys.Count < LobbySocialRules.MaxRemovedHashes) keys.Add(hash);
    }
    internal static void MarkLobbyRemoved() { RemovedByHost = true; }
    internal static void ResetLobbyRemoved() { RemovedByHost = false; }

    // Online only, with at least one other person in the room
    public bool CanOpenPlayers
    {
        get
        {
            if (Runner == null || !Runner.IsRunning || Runner.IsSinglePlayer || Object == null || !Object.IsValid) return false;
            foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
                if (entry.Key.IsRealPlayer && entry.Key != Runner.LocalPlayer && !IsBot(entry.Key)) return true;
            return false;
        }
    }

    private static HashSet<int> RemovedKeys(NetworkRunner runner)
    {
        string room = runner != null && runner.SessionInfo.IsValid ? runner.SessionInfo.Name : null;
        if (room != removedRoom)
        {
            removedKeys.Clear();
            removedRoom = room;
        }
        return removedKeys;
    }

    public void OpenPlayers()
    {
        if (!CanOpenPlayers || MenuDialog.IsOpen) return;
        bool host = HasStateAuthority;
        var dialog = MenuDialog.Open("PLAYERS", host ? "Mute someone's chat, or remove them from your room." : "Mute someone's chat. Only you stop seeing it.",
            null, UITheme.ButtonStyle.Primary, null, "CLOSE", null, 680f);
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerRef player = entry.Key;
            if (!player.IsRealPlayer || player == Runner.LocalPlayer || IsBot(player)) continue;
            string name = entry.Value.Username.ToString();
            string shown = TextRules.Escape(name);
            // One row per player: MUTE, and for the host REMOVE beside it
            RectTransform row = UITheme.NewRect(name, dialog.Content);
            UITheme.Columns(row.gameObject, UITheme.Space3);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
            UITheme.NewButton(row, (IsMuted(name) ? "UNMUTE " : "MUTE ") + shown, UITheme.ButtonStyle.Secondary, () =>
            {
                if (!mutedNames.Remove(name)) mutedNames.Add(name);
                dialog.Close();
                ShowMessage((IsMuted(name) ? "MUTED " : "UNMUTED ") + shown, PopupQueue.Kind.Info);
            }, UITheme.MenuBodySize, 48f);
            if (host)
            {
                UITheme.NewButton(row, "REMOVE", UITheme.ButtonStyle.Ghost, () =>
                {
                    dialog.Close();
                    MenuDialog.Open("REMOVE PLAYER?", shown + " will be disconnected and can't rejoin this room.", "REMOVE",
                        UITheme.ButtonStyle.Danger, () => RemovePlayer(player));
                }, UITheme.MenuBodySize, 48f);
            }
        }
    }

    // Host only
    private void RemovePlayer(PlayerRef player)
    {
        if (!HasStateAuthority || Runner == null || !player.IsRealPlayer || player == Runner.LocalPlayer || IsBot(player)) return;
        if (!Runner.IsPlayerValid(player) || idleKicks.Contains(player)) return;
        if (playerKeys.TryGetValue(player, out int key) && key != 0) RPC_KeyRemoved(KeyHash(key));
        string name = Stats.TryGet(player, out PlayerStats stats) ? stats.Username.ToString() : "A PLAYER";
        RPC_RemovedByHost(player);
        idleKicks.Add(player);
        RPC_PlayerRemovedNote(name);
    }

    // Host only, as a player registers: someone removed from this room is sent away again
    private bool RejectRemoved(PlayerRef player, int key)
    {
        if (key == 0 || player == Runner.LocalPlayer || !RemovedKeys(Runner).Contains(KeyHash(key))) return false;
        RPC_RemovedByHost(player);
        if (!idleKicks.Contains(player)) idleKicks.Add(player);
        return true;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_KeyRemoved(int keyHash)
    {
        RemovedKeys(Runner).Add(keyHash);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_RemovedByHost([RpcTarget] PlayerRef target)
    {
        RemovedByHost = true;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PlayerRemovedNote(string username)
    {
        FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(username)} WAS REMOVED BY THE HOST");
    }
}
