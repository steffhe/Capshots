using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

// Social state is scene-local, with the room's mute/removal policy shared by Manager.
// All sender identities and system notices are constructed on the host.
public sealed partial class LobbyRoom
{
    [Serializable]
    private sealed class Registration
    {
        public Member profile;
        public int key;
    }

    [Serializable]
    public sealed class SocialLine
    {
        public int id, actor, connection, kind;
        public string name, message;
    }

    private readonly List<SocialLine> social = new List<SocialLine>(LobbySocialRules.HistoryLimit);
    private readonly List<SocialLine> wireChat = new List<SocialLine>(LobbySocialRules.WireChatLimit);
    private readonly List<SocialLine> localChat = new List<SocialLine>(LobbySocialRules.LocalChatLimit);
    private readonly List<SocialLine> localActivity = new List<SocialLine>(LobbySocialRules.LocalActivityLimit);
    private readonly HashSet<int> mutedConnections = new HashSet<int>();
    private int connectionSerial, lastSeenChat, unreadChat;
    private bool chatReading;
    public int UnreadChat => unreadChat;
    public IReadOnlyList<SocialLine> History(bool messages) => messages ? localChat : localActivity;
    public void SetChatReading(bool value)
    {
        chatReading = value;
        if (value && unreadChat != 0)
        {
            unreadChat = 0;
            if (ui != null) ui.Refresh();
        }
    }
    public bool IsMuted(Member member) => member != null && Manager.IsActorMuted(runner, member.actor);
    public void ToggleMute(Member member)
    {
        if (member == null || member.actor == LocalActor || !member.registered) return;
        bool current=false;
        foreach (Member entry in roster.members)
            if (entry.registered && LobbySocialRules.SameConnection(entry.actor,entry.connection,member.actor,member.connection)) { current=true; break; }
        if (!current) return;
        Manager.ToggleActorMute(runner, member.actor);
        if (Manager.IsActorMuted(runner, member.actor)) mutedConnections.Add(member.connection);
        else mutedConnections.Remove(member.connection);
        if (ui != null) ui.Refresh();
    }
    private readonly Dictionary<PlayerRef, int> lobbyKeys = new Dictionary<PlayerRef, int>();
    private readonly Dictionary<PlayerRef, Vector2> chatAllowance = new Dictionary<PlayerRef, Vector2>();
    private readonly Dictionary<PlayerRef, float> pendingRemovals = new Dictionary<PlayerRef, float>();
    private readonly List<PlayerRef> removalScratch = new List<PlayerRef>();
    private int socialId, lastSeenSocial, lastSoundCountdown = -1;
    private bool seenSocial;
    private float localSpent, localLast, nextCue;

    private void RegisterMember(PlayerRef player, Registration registration)
    {
        if (!IsHost || registration == null || registration.profile == null || registration.key <= 0 ||
            !IsLobbyPlayer(player) || pendingRemovals.ContainsKey(player)) return;
        // A registered connection cannot swap its installation key.
        if (lobbyKeys.TryGetValue(player, out int old) && old != registration.key) return;
        if (player != runner.LocalPlayer && Manager.LobbyKeyRemoved(runner, registration.key))
        {
            ScheduleRemoval(player);
            return;
        }
        lobbyKeys[player] = registration.key;
        ApplyRegistration(player, registration.profile);
    }

    public bool SendChat(string text, out string feedback)
    {
        feedback = "";
        if (!Active || !LocalRegistered || State.deploying || State.countdown >= 0) return false;
        text = LobbySocialRules.Clean(text);
        if (text.Length == 0) return false;
        if (!ChatRules.Allow(ref localSpent, ref localLast, Time.unscaledTime))
        { feedback = "SLOW DOWN / TOO MANY MESSAGES"; return false; }
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxRequestBytes) return false;
        if (IsHost) ApplyChat(runner.LocalPlayer, text);
        else SendToHost(Chat, bytes);
        return true;
    }

    private void ApplyChat(PlayerRef player, string text)
    {
        if (!IsHost || deploying || countdownUntil >= 0 || !IsLobbyPlayer(player) ||
            !members.TryGetValue(player, out Member member) || !member.registered || pendingRemovals.ContainsKey(player)) return;
        text = LobbySocialRules.Clean(text);
        if (text.Length == 0) return;
        chatAllowance.TryGetValue(player, out Vector2 allowance);
        float spent = allowance.x, last = allowance.y;
        bool allowed = ChatRules.Allow(ref spent, ref last, Time.unscaledTime);
        chatAllowance[player] = new Vector2(spent, last);
        if (allowed) AddSocial(member.actor, member.name, text, LobbySocialRules.Message);
    }

    private void AddSocial(int actor, string name, string message, int kind)
    {
        if (!IsHost) return;
        int connection = 0;
        foreach (Member member in members.Values) if (member.actor == actor) { connection = member.connection; break; }
        var target = LobbySocialRules.IsChat(kind) ? wireChat : social;
        int limit = LobbySocialRules.IsChat(kind) ? LobbySocialRules.WireChatLimit : LobbySocialRules.HistoryLimit;
        if (target.Count >= limit) target.RemoveAt(0);
        target.Add(new SocialLine { id = ++socialId, actor = actor, connection = connection, name = name, message = message, kind = kind });
        dirty = true;
    }

    public bool VisibleSocial(SocialLine line)
    {
        if (line == null) return false;
        if (!LobbySocialRules.IsChat(line.kind) || line.actor == LocalActor) return true;
        // The actor number may be recycled after leaving. Match the host-issued connection
        // stamp before applying a current connection's mute to historical chat.
        foreach (Member member in roster.members)
            if (LobbySocialRules.SameConnection(member.actor, member.connection, line.actor, line.connection))
            {
                bool muted = Manager.IsActorMuted(runner, line.actor);
                if (muted) mutedConnections.Add(member.connection);
                return !muted;
            }
        return !mutedConnections.Contains(line.connection);
    }

    private static bool ValidSocial(SocialLine[] entries, int max, bool chat)
    {
        if (entries == null || entries.Length > max) return false;
        int last = 0;
        foreach (SocialLine line in entries)
        {
            if (line == null || !LobbySocialRules.NewEntry(last, line.id) || !LobbySocialRules.ValidKind(line.kind) ||
                LobbySocialRules.IsChat(line.kind) != chat || line.name == null || line.message == null ||
                line.message.Length > LobbySocialRules.MaxLength || (chat && line.connection <= 0)) return false;
            last = line.id;
        }
        return true;
    }

    private void ResetSocialHistory()
    {
        localChat.Clear(); localActivity.Clear(); mutedConnections.Clear();
        lastSeenSocial = lastSeenChat = unreadChat = 0;
        seenSocial = false;
    }

    public string LatestSocial()
    {
        SocialLine newest = localActivity.Count > 0 ? localActivity[localActivity.Count - 1] : null;
        for (int i = localChat.Count - 1; i >= 0; i--)
        {
            if (!VisibleSocial(localChat[i])) continue;
            if (newest == null || localChat[i].id > newest.id) newest = localChat[i];
            break;
        }
        return newest == null ? "SQUAD COMMS / SAY HELLO" : TextRules.Truncate(FormatSocial(newest), 95);
    }

    public static string FormatSocial(SocialLine line) => line.name + (line.kind == LobbySocialRules.Message ? ": " : "  /  ") + line.message;

    private void ObserveSocial()
    {
        // Do not replay history on joining, or play a sound for every entry in one batch.
        SocialLine newest = null;
        foreach (SocialLine line in roster.social)
        {
            if (!LobbySocialRules.NewEntry(lastSeenSocial, line.id)) continue;
            lastSeenSocial = line.id;
            if (localActivity.Count >= LobbySocialRules.LocalActivityLimit) localActivity.RemoveAt(0);
            localActivity.Add(line);
            newest = line;
        }
        foreach (SocialLine line in roster.chat)
        {
            if (!LobbySocialRules.NewEntry(lastSeenChat, line.id)) continue;
            lastSeenChat = line.id;
            if (localChat.Count >= LobbySocialRules.LocalChatLimit) localChat.RemoveAt(0);
            localChat.Add(line);
            if (VisibleSocial(line) && line.actor != LocalActor)
            {
                if (seenSocial && !chatReading) unreadChat = Mathf.Min(99, unreadChat + 1);
                // Chat cue takes precedence over routine readiness events.
                newest = line;
            }
        }
        float now = Time.unscaledTime;
        if (seenSocial && now >= nextCue)
        {
            AudioClip clip = null;
            if (roster.countdown >= 0 && roster.countdown != lastSoundCountdown)
                clip = GameSfx.ReadyOn;
            else if (newest != null)
                switch (newest.kind)
                {
                    case LobbySocialRules.Arrival: clip = GameSfx.Join; break;
                    case LobbySocialRules.Departure: clip = GameSfx.Leave; break;
                    case LobbySocialRules.ReadyOn: clip = GameSfx.ReadyOn; break;
                    case LobbySocialRules.ReadyOff: clip = GameSfx.ReadyOff; break;
                    case LobbySocialRules.Message: if (newest.actor != LocalActor) clip = GameSfx.Chat; break;
                }
            if (clip != null) { GameSfx.Play2D(clip, .035f); nextCue = now + .25f; }
        }
        lastSoundCountdown = roster.countdown;
        seenSocial = true;
    }

    public bool RemoveMember(int actor, int connection)
    {
        if (!CanManage || actor == LocalActor) return false;
        foreach (var pair in members)
        {
            if (!LobbySocialRules.SameConnection(pair.Value.actor, pair.Value.connection, actor, connection) || !runner.IsPlayerValid(pair.Key) ||
                pendingRemovals.ContainsKey(pair.Key)) continue;
            // A connecting player can be disconnected without a ban; no install key yet.
            if (pair.Value.registered && (!lobbyKeys.TryGetValue(pair.Key, out int key) || !Manager.BanLobbyKey(runner, key))) return false;
            AddSocial(actor, pair.Value.name, "REMOVED BY HOST", LobbySocialRules.System);
            ScheduleRemoval(pair.Key);
            Publish();
            return true;
        }
        return false;
    }

    private void ScheduleRemoval(PlayerRef player)
    {
        if (!IsHost || player == runner.LocalPlayer || pendingRemovals.ContainsKey(player)) return;
        pendingRemovals[player] = Time.realtimeSinceStartup + .8f;
        CancelCountdown();
        runner.SendReliableDataToPlayer(player, ReliableKey.FromInts(Channel, Removed, ++sequence, generation), new byte[] { 1 });
        dirty = true;
    }

    private void ProcessRemovals(float now)
    {
        removalScratch.Clear();
        foreach (var pair in pendingRemovals)
            if (now >= pair.Value || !runner.IsPlayerCommitted(pair.Key)) removalScratch.Add(pair.Key);
        foreach (PlayerRef player in removalScratch)
        {
            if (!runner.IsPlayerCommitted(player) || !runner.IsPlayerValid(player))
            {
                // A rejected registration may never have entered the roster. Do not leave
                // a stale pending kick blocking deployment forever.
                pendingRemovals.Remove(player);
                if (members.ContainsKey(player)) members[player].registered = false;
                dirty = true;
                continue;
            }
            runner.Disconnect(player, null);
            if (pendingRemovals.ContainsKey(player)) pendingRemovals[player] = now + 1f;
        }
    }
}
