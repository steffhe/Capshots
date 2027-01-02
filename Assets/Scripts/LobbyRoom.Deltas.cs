using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

// Each delta is relative to the last full snapshot, not the previous delta. Reliable streams may
// complete out of order; a missing baseline never corrupts the roster, and a periodic full
// snapshot restores synchronization. Membership/ordering changes and deployment send full state.
public sealed partial class LobbyRoom
{
    [Serializable]
    private sealed class RosterDelta
    {
        public int baselineRevision;
        public int[] indexes;
        public bool setupChanged, socialChanged, chatChanged, removalsChanged;
        public Roster state;
    }

    private Roster baseline;
    private float nextFull;
    private int sentFull, sentDelta, receivedFull, receivedDelta;
    private long sentPayloadBytes, receivedPayloadBytes, fullEquivalentBytes;
    private int baselineBytes;
    private readonly List<int> changedIndexes = new List<int>(MaxMembers);
    private readonly List<Member> changedMembers = new List<Member>(MaxMembers);

    private static bool SameMember(Member a, Member b) =>
        a.actor == b.actor && a.connection == b.connection && a.name == b.name && a.level == b.level && a.hat == b.hat &&
        a.face == b.face && a.gunFinish == b.gunFinish && a.droneSkin == b.droneSkin && a.handStyle == b.handStyle && a.registered == b.registered && a.ready == b.ready &&
        a.host == b.host && a.poseRevision == b.poseRevision && a.poseAction == b.poseAction &&
        a.jumpRevision == b.jumpRevision && a.fireRevision == b.fireRevision && a.cheerRevision == b.cheerRevision && a.emote == b.emote && a.stanceRevision == b.stanceRevision &&
        a.aimX == b.aimX && a.aimY == b.aimY && a.crouched == b.crouched && a.teamPreference == b.teamPreference && a.team == b.team && a.card == b.card;

    private static bool SameMembership(Roster a, Roster b)
    {
        if (a == null || a.members.Length != b.members.Length) return false;
        for (int i = 0; i < a.members.Length; i++)
            if (a.members[i].actor != b.members[i].actor || a.members[i].connection != b.members[i].connection || a.members[i].registered != b.members[i].registered) return false;
        return true;
    }

    private static bool SameSocial(SocialLine[] a, SocialLine[] b) =>
        a.Length == b.Length && (a.Length == 0 || a[a.Length - 1].id == b[b.Length - 1].id);

    private static bool SameRemovals(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        foreach (int value in a) if (Array.IndexOf(b, value) < 0) return false;
        return true;
    }

    private void SendRoster(float now)
    {
        bool hasPeer = false;
        foreach (PlayerRef peer in members.Keys)
            if (peer != runner.LocalPlayer && runner.IsPlayerCommitted(peer)) { hasPeer = true; break; }
        if (!hasPeer)
        {
            baseline = null;
            nextFull = now + LobbyTrafficRules.FullInterval;
            return;
        }
        bool full = baseline == null || now >= nextFull || roster.deploying || !SameMembership(baseline, roster);
        byte[] bytes = null;
        if (!full)
        {
            changedIndexes.Clear();
            changedMembers.Clear();
            for (int i = 0; i < roster.members.Length; i++)
                if (!SameMember(baseline.members[i], roster.members[i]))
                { changedIndexes.Add(i); changedMembers.Add(roster.members[i]); }

            var patch = new RosterDelta
            {
                baselineRevision = baseline.revision,
                indexes = changedIndexes.ToArray(),
                setupChanged = roster.settings == null ? baseline.settings != null : !roster.settings.Same(baseline.settings),
                socialChanged = !SameSocial(baseline.social, roster.social),
                chatChanged = !SameSocial(baseline.chat, roster.chat),
                removalsChanged = !SameRemovals(baseline.removedHashes, roster.removedHashes),
                state = roster.CopyHeader()
            };
            patch.state.members = changedMembers.ToArray();
            if (!patch.setupChanged) patch.state.settings = null;
            if (!patch.socialChanged) patch.state.social = Array.Empty<SocialLine>();
            if (!patch.chatChanged) patch.state.chat = Array.Empty<SocialLine>();
            if (!patch.removalsChanged) patch.state.removedHashes = Array.Empty<int>();
            bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(patch));
            // Dense updates are cheaper as full state, and establish a fresh baseline.
            full = bytes.Length >= baselineBytes;
        }
        if (full)
        {
            string json = JsonUtility.ToJson(roster);
            bytes = Encoding.UTF8.GetBytes(json);
            if (bytes.Length > MaxSnapshotBytes)
            { Debug.LogWarning("Lobby snapshot exceeds bounded transport size."); nextFull = now + LobbyTrafficRules.FullInterval; return; }
            // The host's roster contains mutable Member references. Freeze a separate baseline.
            baseline = JsonUtility.FromJson<Roster>(json);
            baselineBytes = bytes.Length;
            nextFull = now + LobbyTrafficRules.FullInterval;
        }
        var key = ReliableKey.FromInts(Channel, full ? Snapshot : Delta, ++sequence, generation);
        foreach (PlayerRef peer in members.Keys)
        {
            if (peer == runner.LocalPlayer || !runner.IsPlayerCommitted(peer)) continue;
            runner.SendReliableDataToPlayer(peer, key, bytes);
            sentPayloadBytes += bytes.Length;
            fullEquivalentBytes += baselineBytes; // baseline-sized full snapshot estimate
            if (full) sentFull++; else sentDelta++;
        }
    }

    private Roster ExpandDelta(RosterDelta patch)
    {
        if (baseline == null || patch == null || patch.state == null || patch.indexes == null ||
            patch.state.members == null || patch.indexes.Length != patch.state.members.Length ||
            patch.indexes.Length > MaxMembers ||
            !LobbyTrafficRules.ValidIndexes(patch.indexes, baseline.members.Length, patch.state.members.Length) ||
            !LobbyTrafficRules.CanApplyDelta(baseline.revision, patch.baselineRevision, roster.revision, patch.state.revision))
            return null;
        var next = patch.state;
        var entries = (Member[])baseline.members.Clone();
        for (int i = 0; i < patch.indexes.Length; i++)
        {
            int index = patch.indexes[i];
            Member member = next.members[i];
            if (member == null || member.actor != entries[index].actor ||
                member.connection != entries[index].connection || member.registered != entries[index].registered) return null;
            entries[index] = member;
        }
        next.members = entries;
        if (!patch.setupChanged) next.settings = baseline.settings;
        if (!patch.socialChanged) next.social = baseline.social;
        if (!patch.chatChanged) next.chat = baseline.chat;
        if (!patch.removalsChanged) next.removedHashes = baseline.removedHashes;
        return next;
    }

    private void LogTraffic()
    {
        Debug.Log($"Lobby transport: sent {sentFull} full + {sentDelta} delta / {sentPayloadBytes} bytes " +
            $"(baseline-sized estimate {fullEquivalentBytes}); received {receivedFull} full + {receivedDelta} delta / {receivedPayloadBytes} bytes");
    }
}
