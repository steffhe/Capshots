using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Keeping a public room pleasant. Everyone can mute another player's chat locally by actor
// for the lifetime of that connection on the current runner. The host can remove a player: they're told why, disconnected a
// second later (with the idle kicks, Manager.Idle.cs) and a bot takes their place as for anyone who
// leaves. Removal is by player key (Manager.Rejoin.cs), so the same install can't rejoin the room;
// every peer keeps the key's hash, so a host migration doesn't forget it. The list belongs to one
// room and is dropped when another is joined. Opened from the pause menu's PLAYERS button, where CARD
// opens a player's card (Manager.PlayerCards).
public partial class Manager
{
    // Every peer: hashes of the player keys removed from this room, and the room they belong to
    private static readonly HashSet<int> removedKeys = new HashSet<int>();
    private static string removedRoom;
    private static readonly HashSet<int> mutedActors = new HashSet<int>();
    private static NetworkRunner muteRunner;

    // Everyone: this player was removed by the host (read when the session ends, ShowDisconnected)
    public static bool RemovedByHost { get; private set; }

    private static void ScopeMute(NetworkRunner source)
    {
        if (muteRunner == source) return;
        mutedActors.Clear();
        muteRunner = source;
    }
    internal static void ResetActorMutes() { mutedActors.Clear(); muteRunner = null; }
    // Bots are muted by callsign, not actor: a bot's slot (and actor) is reused by the next bot to join.
    // Kept for this match only, so a later bot given the same callsign isn't silently muted.
    private readonly HashSet<string> mutedBotNames = new HashSet<string>();
    private bool IsChatMuted(int actor, string name) => IsBotActor(actor) ? mutedBotNames.Contains(name) : IsActorMuted(Runner, actor);
    internal static void ForgetActorMute(NetworkRunner source, int actor)
    {
        if (source == muteRunner) mutedActors.Remove(actor);
    }
    internal static bool IsActorMuted(NetworkRunner source, int actor) =>
        source != null && source == muteRunner && mutedActors.Contains(actor);
    internal static void ToggleActorMute(NetworkRunner source, int actor)
    {
        if (source == null || actor < 0 || actor == source.LocalPlayer.PlayerId) return;
        ScopeMute(source);
        if (!mutedActors.Remove(actor)) mutedActors.Add(actor);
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

    // Online with at least one other person in the room, or with bots that chat (Manager.BotChat;
    // offline practice included)
    public bool CanOpenPlayers
    {
        get
        {
            if (Runner == null || !Runner.IsRunning || Object == null || !Object.IsValid) return false;
            // Bots chat too (Manager.BotChat), so they can be muted, practice included
            foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
                if (entry.Key.IsRealPlayer && entry.Key != Runner.LocalPlayer && (IsBot(entry.Key) ? BotsChat : !Runner.IsSinglePlayer)) return true;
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
        bool host = HasStateAuthority && !Runner.IsSinglePlayer;
        var dialog = MenuDialog.Open("PLAYERS", host ? "Mute someone's chat, or remove them from your match." : "Mute someone's chat. Only you stop seeing it.",
            null, UITheme.ButtonStyle.Primary, null, "CLOSE", null, 680f);
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerRef player = entry.Key;
            bool bot = IsBot(player);
            if (!player.IsRealPlayer || player == Runner.LocalPlayer || (bot && !BotsChat)) continue;
            string name = entry.Value.Username.ToString();
            string shown = TextRules.Escape(name);
            // One row per player: MUTE, and for the host REMOVE beside it
            RectTransform row = UITheme.NewRect(name, dialog.Content);
            UITheme.Columns(row.gameObject, UITheme.Space3);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
            UITheme.NewButton(row, (IsChatMuted(player.PlayerId, name) ? "UNMUTE " : "MUTE ") + shown, UITheme.ButtonStyle.Secondary, () =>
            {
                if (Runner == null || (bot ? !Stats.ContainsKey(player) : !Runner.IsPlayerCommitted(player))) { dialog.Close(); return; }
                if (bot) { if (!mutedBotNames.Remove(name)) mutedBotNames.Add(name); }
                else ToggleActorMute(Runner, player.PlayerId);
                dialog.Close();
                ShowMessage((IsChatMuted(player.PlayerId, name) ? "MUTED " : "UNMUTED ") + shown, PopupQueue.Kind.Info);
            }, UITheme.MenuBodySize, 48f);
            if (!bot)
            {
                UITheme.NewButton(row, "CARD", UITheme.ButtonStyle.Secondary, () =>
                {
                    dialog.Close();
                    OpenPlayerCard(player);
                }, UITheme.MenuBodySize, 48f);
            }
            if (host && !bot)
            {
                UITheme.NewButton(row, "REMOVE", UITheme.ButtonStyle.Ghost, () =>
                {
                    dialog.Close();
                    MenuDialog.Open("REMOVE PLAYER?", shown + " will be disconnected and can't rejoin this lobby.", "REMOVE",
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
