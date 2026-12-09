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
        public int id, actor, kind;
        public string name, message;
    }

    private readonly List<SocialLine> social = new List<SocialLine>(LobbySocialRules.HistoryLimit);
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
            !runner.IsPlayerCommitted(player) || pendingRemovals.ContainsKey(player)) return;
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
        if (!IsHost || deploying || countdownUntil >= 0 || !runner.IsPlayerCommitted(player) ||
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
        if (social.Count >= LobbySocialRules.HistoryLimit) social.RemoveAt(0);
        social.Add(new SocialLine { id = ++socialId, actor = actor, name = name, message = message, kind = kind });
        dirty = true;
    }

    public bool VisibleSocial(SocialLine line) => line != null &&
        (line.kind != LobbySocialRules.Message || line.actor == LocalActor || !Manager.IsMuted(line.name));

    public string LatestSocial()
    {
        if (roster.social != null)
            for (int i = roster.social.Length - 1; i >= 0; i--)
                if (VisibleSocial(roster.social[i]))
                    return TextRules.Truncate(FormatSocial(roster.social[i]), 95);
        return "SQUAD COMMS / SAY HELLO";
    }

    public static string FormatSocial(SocialLine line) => line.name + (line.kind == LobbySocialRules.Message ? ": " : "  /  ") + line.message;

    private void ObserveSocial()
    {
        // Do not replay history on joining, or play a sound for every entry in one batch.
        SocialLine newest = null;
        foreach (SocialLine line in roster.social)
        {
            if (line.id > lastSeenSocial && VisibleSocial(line)) newest = line;
            lastSeenSocial = Mathf.Max(lastSeenSocial, line.id);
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

    public bool RemoveMember(int actor, string expectedName)
    {
        if (!CanManage || actor == LocalActor) return false;
        foreach (var pair in members)
        {
            if (pair.Value.actor != actor || pair.Value.name != expectedName || !runner.IsPlayerValid(pair.Key) ||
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
