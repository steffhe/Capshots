using System.Collections.Generic;
using Fusion;
using UnityEngine;

// The host sends death replays only to the victim and publishes the last playable kill at match end.
// It also adds participants involved in or near the recorded action (AddReplayExtras).
public partial class Manager
{
    // Host only: drones killed in the last replay window, for a later kill's replay. Cosmetic, so
    // not carried through a host migration.
    private struct ReplayDeath
    {
        public int Actor, Killer, Tick;
        public KillReplayClip.History History;
        public KillReplayClip.Pose Pose;
        public bool Headshot, GoldenCap;
        public Vector3 Push;
    }
    // Host-only pickup incarnations. Objective ids can be reused, so every return/drop/take
    // starts a new interval. Completed intervals are retained only for the replay window.
    private sealed class ReplayPickupTrack
    {
        public int Id, Owner, Hat, Start, End = int.MaxValue, Flags, FlightActor, Carrier = -1;
        public Vector3 Position, From;
        public float Lifetime;
    }
    private readonly List<(Vector3 Header, Vector3 Position, Vector3 Data)> replayFx =
        new List<(Vector3, Vector3, Vector3)>();
    private int nextReplayGrenade;
    private int nextReplayFxPrune = int.MinValue;
    private readonly List<(Vector3 Header, Vector3 Position, Vector3 Data, float Priority, int Order)> replayFxCandidates = new(160);
    private readonly List<(ReplayPickupTrack Track, float Priority)> replayPickupCandidates = new(48);
    internal void RecordReplayFx(int kind, int actor, Vector3 position, Vector3 data, int tick)
    {
        if (!HasStateAuthority || InRange || IsCoop || State != GameState.Playing || !Runner.IsForward) return;
        if (tick >= nextReplayFxPrune)
        {
            int oldest = tick - KillReplayClip.HighlightWindowTicks - 40;
            for (int i = replayFx.Count - 1; i >= 0; i--)
                if (replayFx[i].Header.y < oldest) replayFx.RemoveAt(i);
            nextReplayFxPrune = tick + 20;
        }
        replayFx.Add((new Vector3(kind, tick, actor), position, data));
        if (replayFx.Count > 1024) replayFx.RemoveRange(0, replayFx.Count - 1024);
    }

    private void CaptureReplayFx(KillReplayClip clip, int tick)
    {
        int first = tick - clip.Ticks;
        int budget = (clip.Extended ? KillReplayClip.HighlightMaxFxData : KillReplayClip.MaxFxData) / KillReplayClip.FxStride;
        var selected = replayFxCandidates;
        selected.Clear();
        for (int order = 0; order < replayFx.Count; order++)
        {
            var e = replayFx[order];
            if (e.Header.y < first - ((int)e.Header.x == KillReplayClip.FxHeistBase ? 40 : 8) || e.Header.y > tick) continue;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < clip.Samples; i++)
                distance = Mathf.Min(distance, Mathf.Min((e.Position - clip.Frames[i * 3]).sqrMagnitude,
                    (e.Position - clip.Frames[i * 3 + 1]).sqrMagnitude));
            bool pierce = (int)e.Header.x == KillReplayClip.FxPierce && (int)e.Header.z == clip.Killer && e.Header.y == tick;
            if (!pierce && (int)e.Header.x != KillReplayClip.FxHeistBase && distance > 45f * 45f) continue;
            // Important discrete events outrank interpolated grenade samples. Air dashes are frequent:
            // the killer's and victim's rank just below the other events, bystanders' below grenades.
            int kind = (int)e.Header.x, actor = (int)e.Header.z;
            float priority = pierce ? -2f : kind == KillReplayClip.FxHeistBase ? -1f :
                kind == KillReplayClip.FxGrenade ? distance + 2500f :
                kind == KillReplayClip.FxDash ? distance + (actor == clip.Killer || actor == clip.Victim ? 2025f : 5000f) : distance;
            selected.Add((e.Header, e.Position, e.Data, priority, order));
        }
        selected.Sort((a,b) => { int order = a.Priority.CompareTo(b.Priority); return order != 0 ? order : b.Header.y.CompareTo(a.Header.y); });
        if (selected.Count > budget) selected.RemoveRange(budget, selected.Count - budget);
        selected.Sort((a,b) => { int order = a.Header.y.CompareTo(b.Header.y); return order != 0 ? order : a.Order.CompareTo(b.Order); });
        var data = new Vector3[selected.Count * KillReplayClip.FxStride];
        int write = 0;
        foreach (var e in selected)
        {
            Vector3 header = e.Header;
            header.y -= first;
            data[write++] = header; data[write++] = e.Position; data[write++] = e.Data;
        }
        clip.Effects = data;
    }

    private readonly List<ReplayPickupTrack> replayPickupTracks = new List<ReplayPickupTrack>();
    private readonly Dictionary<int, ReplayPickupTrack> activeReplayPickups = new Dictionary<int, ReplayPickupTrack>();

    private void ResetReplayPickups()
    {
        replayPickupTracks.Clear();
        activeReplayPickups.Clear();
        replayFx.Clear();
        nextReplayGrenade = 0;
        nextReplayFxPrune = int.MinValue;
        replayFxCandidates.Clear();
        replayPickupCandidates.Clear();
    }

    private void RecordReplayPickup(int id, int owner, int hat, Vector3 position, Vector3 from,
        float lifetime, bool stationary, int flightActor, int tick, int carrier = -1)
    {
        if (!HasStateAuthority || InRange || IsCoop || State != GameState.Playing) return;
        if (activeReplayPickups.TryGetValue(id, out ReplayPickupTrack current) && current.Start == tick &&
            current.Position == position && current.Carrier == carrier && current.Hat == hat && current.From == from) return;
        FinishReplayPickup(id, tick, 0);
        replayPickupTracks.RemoveAll(p => p.End != int.MaxValue && p.End < tick - KillReplayClip.HighlightWindowTicks - 12);
        var track = new ReplayPickupTrack { Id = id, Owner = owner, Hat = hat, Position = position, From = from,
            Lifetime = float.IsInfinity(lifetime) ? -1f : lifetime, Start = tick, FlightActor = flightActor, Carrier = carrier,
            Flags = (stationary ? KillReplayClip.PickupStationary : 0) | (carrier >= 0 ? KillReplayClip.PickupCarried : 0) };
        replayPickupTracks.Add(track);
        activeReplayPickups[id] = track;
    }

    private void FinishReplayPickup(int id, int tick, int flags)
    {
        if (!activeReplayPickups.TryGetValue(id, out ReplayPickupTrack track)) return;
        track.End = Mathf.Max(track.Start, tick);
        track.Flags |= flags;
        activeReplayPickups.Remove(id);
    }

    internal void CaptureReplayPickups(KillReplayClip clip, int tick, int preferredPickup = int.MinValue)
    {
        if (clip == null) return;
        int first = tick - clip.Ticks;
        var candidates = replayPickupCandidates;
        candidates.Clear();
        foreach (ReplayPickupTrack track in replayPickupTracks)
        {
            if (track.Start > tick || track.End < first - 12) continue;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < clip.Samples; i++)
            {
                Vector3 a = clip.Frames[i * 3], b = clip.Frames[i * 3 + 1];
                distance = Mathf.Min(distance, Mathf.Min(
                    Mathf.Min((track.Position-a).sqrMagnitude,(track.Position-b).sqrMagnitude),
                    Mathf.Min((track.From-a).sqrMagnitude,(track.From-b).sqrMagnitude)));
            }
            // Always keep the decisive pickup, caps dropped by the primary victim and both objective caps.
            if (track.Id == preferredPickup) distance = -3f;
            else if (track.Owner == clip.Victim && Mathf.Abs(track.Start - tick) <= 2) distance = -2f;
            else if (track.Id < 0) distance = -1f;
            if (distance <= 45f * 45f) candidates.Add((track, distance));
        }
        candidates.Sort((a, b) =>
        {
            int order = a.Priority.CompareTo(b.Priority);
            return order != 0 ? order : b.Track.Start.CompareTo(a.Track.Start);
        });
        int budget = clip.Extended ? KillReplayClip.HighlightMaxPickupTracks : KillReplayClip.MaxPickupTracks;
        var data = new Vector3[Mathf.Min(budget,candidates.Count) * KillReplayClip.PickupStride];
        int write = 0;
        for (int i = 0; i < candidates.Count && i < budget; i++)
        {
            ReplayPickupTrack track = candidates[i].Track;
            data[write++] = track.Position; data[write++] = track.From;
            data[write++] = new Vector3(track.Id, track.Owner, track.Hat);
            data[write++] = new Vector3(track.Start - first,
                track.End > tick ? KillReplayClip.PickupStillPresent : track.End - first,
                track.End > tick ? track.Flags & (KillReplayClip.PickupStationary | KillReplayClip.PickupCarried) : track.Flags);
            data[write++] = new Vector3(track.Lifetime, track.FlightActor, track.Carrier);
        }
        clip.Pickups = data;
        CaptureReplayFx(clip, tick);
    }

    private readonly List<ReplayDeath> replayDeaths = new List<ReplayDeath>();
    private readonly List<Vector4> replayHits = new List<Vector4>();
    private readonly List<int> replayExtras = new List<int>();
    // How far from a drone's position a hit still counts as on it
    private const float ReplayHitRadius = 1.6f;

    internal void RememberReplayDeath(int actor, int killer, int tick, KillReplayClip.History history, KillReplayClip.Pose pose, bool headshot, Vector3 push, bool goldenCap = false)
    {
        replayDeaths.RemoveAll(d => d.Tick < tick - KillReplayClip.HighlightWindowTicks || d.History == history);
        if (killer < 0 || killer == actor) return;
        replayDeaths.Add(new ReplayDeath { Actor = actor, Killer = killer, Tick = tick, History = history, Pose = pose, Headshot = headshot, GoldenCap = goldenCap, Push = push });
    }

    // Host only: up to KillReplayClip.MaxExtras other drones in the clip: those the same killer killed
    // in the window (gone already, or dying this tick), then those its shots hit
    internal void AddReplayExtras(KillReplayClip clip, KillReplayClip.History killerHistory, int tick)
    {
        replayExtras.Clear();
        replayExtras.Add(clip.Victim);
        replayExtras.Add(clip.Killer);
        if (killerHistory != null)
        {
            KillReplayClip.Pose pose = killerHistory.At(tick, default);
            // A plasma thrower can die while the grenade flies: its track dies at that tick
            int killerDeath = -1;
            bool killerHeadshot = false;
            Vector3 killerPush = Vector3.zero;
            if (clip.Grenade && KillerDeath(killerHistory, tick, out ReplayDeath dead))
            {
                killerDeath = dead.Tick;
                killerHeadshot = dead.Headshot;
                killerPush = dead.Push;
            }
            clip.AddExtra(clip.Killer, killerHistory, pose, tick, killerDeath, killerHeadshot, killerPush,
                IsGoldenCarrier(clip.Killer), includeShots: false);
        }
        // A three-target shot needs at most two more tracks besides the victim
        // and shooter. Reserve them before older deaths, even for a single kill.
        if (killerHistory != null && !clip.Grenade && killerHistory.TrySniperPose(tick, clip.Victim, out _))
        {
            for (int i = replayDeaths.Count - 1; i >= 0; i--)
            {
                ReplayDeath d = replayDeaths[i];
                if (d.Tick != tick || replayExtras.Contains(d.Actor) ||
                    !killerHistory.TrySniperPose(tick, d.Actor, out var pose)) continue;
                if (!clip.AddExtra(d.Actor, d.History, d.Pose, tick, tick, d.Headshot, d.Push,
                    d.GoldenCap, impactPose: pose)) return;
                replayExtras.Add(d.Actor);
            }
            foreach (Player p in Player.All)
            {
                if (p == null || p.Object == null || !p.Object.IsValid || p.Runner != Runner ||
                    replayExtras.Contains(p.ActorId) || !killerHistory.TrySniperPose(tick, p.ActorId, out var pose)) continue;
                bool died = p.IsDead && p.ReplayDeathTick == tick;
                if (!clip.AddExtra(p.ActorId, p.ReplayHistory, p.ReplayPose, tick, died ? tick : -1,
                    died && p.ReplayDeathHeadshot, died ? p.ReplayDeathPush : Vector3.zero,
                    IsGoldenCarrier(p.ActorId), impactPose: pose)) return;
                replayExtras.Add(p.ActorId);
            }
        }
        // Recent deaths first so shortening the clip still retains the relevant opponents.
        for (int i = replayDeaths.Count - 1; i >= 0; i--)
        {
            ReplayDeath d = replayDeaths[i];
            if (d.Killer != clip.Killer || d.Tick < tick - KillReplayClip.HighlightWindowTicks || d.Tick > tick || replayExtras.Contains(d.Actor)) continue;
            if (!clip.AddExtra(d.Actor, d.History, d.Pose, tick, d.Tick, d.Headshot, d.Push, d.GoldenCap)) return;
            replayExtras.Add(d.Actor);
        }

        replayHits.Clear();
        if (killerHistory != null) killerHistory.DroneHits(replayHits, tick);
        foreach (bool killedOnly in new[] { true, false })
        {
            foreach (Player p in Player.All)
            {
                if (p == null || p.Object == null || !p.Object.IsValid || replayExtras.Contains(p.ActorId)) continue;
                bool killed = p.IsDead && p.ReplayKillerActor == clip.Killer;
                if (killedOnly ? !killed : !killed && !HitInReplay(p)) continue;
                int death = p.IsDead ? p.ReplayDeathTick : -1;
                if (!clip.AddExtra(p.ActorId, p.ReplayHistory, p.ReplayPose, tick, death, p.IsDead && p.ReplayDeathHeadshot, p.IsDead ? p.ReplayDeathPush : Vector3.zero, IsGoldenCarrier(p.ActorId))) return;
                replayExtras.Add(p.ActorId);
            }
        }

        // Include nearby players and other recent deaths even when the highlighted actor did
        // not hit them. Distance is measured along the recorded sequence, not the live map.
        AddNearbyReplayExtras(clip, tick);
        AddPriorReplayLives(clip, tick);
    }

    // The death of the body that recorded this history, if it died in the window (dead or already removed)
    private bool KillerDeath(KillReplayClip.History history, int tick, out ReplayDeath death)
    {
        foreach (Player p in Player.All)
        {
            if (p == null || p.Runner != Runner || p.ReplayHistory != history || !p.IsDead) continue;
            death = new ReplayDeath { Tick = p.ReplayDeathTick, Headshot = p.ReplayDeathHeadshot, Push = p.ReplayDeathPush };
            return death.Tick >= tick - KillReplayClip.HighlightWindowTicks && death.Tick <= tick;
        }
        foreach (ReplayDeath d in replayDeaths)
        {
            if (d.History != history || d.Tick < tick - KillReplayClip.HighlightWindowTicks || d.Tick > tick) continue;
            death = d;
            return true;
        }
        death = default;
        return false;
    }

    private void AddNearbyReplayExtras(KillReplayClip clip, int tick, Vector3? objective = null)
    {
        var nearby = new List<(int Actor, KillReplayClip.History History, KillReplayClip.Pose Pose,
            int Death, bool Headshot, Vector3 Push, bool Golden, float Distance)>();
        float Distance(KillReplayClip.History history, KillReplayClip.Pose pose, int death)
        {
            float distance = float.PositiveInfinity;
            for (int i = 0; i < clip.Samples; i++)
            {
                int at = tick - clip.Ticks + i * KillReplayClip.SampleTicks;
                if (at < history.FirstTick(tick) || (death >= 0 && at > death)) continue;
                Vector3 position = history.At(at, pose).Position;
                distance = Mathf.Min(distance, (position - clip.Frames[i * 3]).sqrMagnitude,
                    (position - clip.Frames[i * 3 + 1]).sqrMagnitude);
                if (objective.HasValue) distance = Mathf.Min(distance, (position - objective.Value).sqrMagnitude);
            }
            return distance;
        }
        foreach (ReplayDeath d in replayDeaths)
        {
            if (d.Tick < tick - clip.Ticks || d.Tick > tick || replayExtras.Contains(d.Actor) || d.History == null) continue;
            float distance = Distance(d.History, d.Pose, d.Tick);
            if (distance <= 30f * 30f) nearby.Add((d.Actor, d.History, d.Pose, d.Tick, d.Headshot, d.Push, d.GoldenCap, distance));
        }
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || replayExtras.Contains(p.ActorId)) continue;
            int death = p.IsDead ? p.ReplayDeathTick : -1;
            float distance = Distance(p.ReplayHistory, p.ReplayPose, death);
            if (distance <= 30f * 30f) nearby.Add((p.ActorId, p.ReplayHistory, p.ReplayPose, death,
                p.IsDead && p.ReplayDeathHeadshot, p.IsDead ? p.ReplayDeathPush : Vector3.zero, IsGoldenCarrier(p.ActorId), distance));
        }
        nearby.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var item in nearby)
        {
            if (replayExtras.Contains(item.Actor)) continue;
            if (!clip.AddExtra(item.Actor, item.History, item.Pose, tick, item.Death, item.Headshot, item.Push, item.Golden)) break;
            replayExtras.Add(item.Actor);
        }
    }

    // Keep an earlier body as a separate track when the same actor respawned.
    // Only add it when its lifetime does not overlap an existing track for that actor.
    private void AddPriorReplayLives(KillReplayClip clip, int tick)
    {
        int first = tick - clip.Ticks;
        for (int i = replayDeaths.Count - 1; i >= 0; i--)
        {
            ReplayDeath death = replayDeaths[i];
            if (death.Tick < first || death.Tick > tick || death.History == null) continue;
            bool represented = false, laterLife = false;
            for (int e = 0; e < clip.ExtraCount; e++)
            {
                if (clip.ExtraActor(e) != death.Actor) continue;
                if (clip.ExtraDeathTick(e) == death.Tick - first) { represented = true; break; }
                if (clip.ExtraStart(e) > death.Tick - first) laterLife = true;
            }
            if (death.Actor == clip.Victim && clip.VictimStart > death.Tick - first) laterLife = true;
            if (death.Actor == clip.Killer && clip.KillerStart > death.Tick - first) laterLife = true;
            if (!represented && laterLife &&
                !clip.AddExtra(death.Actor, death.History, death.Pose, tick, death.Tick, death.Headshot, death.Push, death.GoldenCap))
                break;
        }
    }

    private bool HitInReplay(Player p)
    {
        foreach (Vector4 hit in replayHits)
        {
            Vector3 at = p.ReplayHistory.At((int)hit.w, p.ReplayPose).Position;
            if ((new Vector3(hit.x, hit.y, hit.z) - at).sqrMagnitude <= ReplayHitRadius * ReplayHitRadius) return true;
        }
        return false;
    }

    // How a player looks in a replay: team or own colour, hat and face
    internal bool IsFriendlyReplayPickup(int actor) => actor == LocalActor || SameTeam(actor, LocalActor);

    internal void ReplayLook(int actor, out Color color, out bool teams, out int hat, out int face)
    {
        int team = GetTeam(actor);
        teams = team >= 0;
        color = teams ? TeamColors[team] : PlayerCap.ColorFor(actor);
        hat = GetPlayerHat(actor);
        face = GetPlayerFace(actor);
    }

    [Networked, Capacity(KillReplayClip.MaxFrameData)] private NetworkArray<Vector3> FinalReplayFrames => default;
    [Networked, Capacity(KillReplayClip.MaxShots)] private NetworkArray<Vector4> FinalReplayShots => default;
    [Networked, Capacity(KillReplayClip.MaxPickupData)] private NetworkArray<Vector3> FinalReplayPickups => default;
    [Networked] private int FinalReplayPickupCount { get; set; }
    [Networked, Capacity(KillReplayClip.MaxFxData)] private NetworkArray<Vector3> FinalReplayEffects => default;
    [Networked] private int FinalReplayEffectCount { get; set; }
    [Networked] private int FinalReplayFrameCount { get; set; }
    [Networked] private int FinalReplayShotCount { get; set; }
    [Networked] private int FinalReplayVictimGun { get; set; }
    [Networked] private int FinalReplayDeathFlags { get; set; }
    [Networked] private NetworkBool HasFinalReplay { get; set; }
    [Networked] private Vector3 FinalReplayImpact { get; set; }
    [Networked] private int FinalReplayKiller { get; set; }
    [Networked] private int FinalReplayVictim { get; set; }
    [Networked] private int FinalReplayGun { get; set; }
    [Networked] private NetworkBool FinalReplayGrenade { get; set; }

    private KillReplayClip lastKillReplay;
    private KillReplayClip pendingDeathReplay;
    [Networked, Capacity(KillReplayClip.WindowTicks + 1)] private NetworkArray<Vector3> FinalGrenadePath => default;
    [Networked] private int FinalGrenadePathCount { get; set; }
    private int? localReplayBody;
    private int deathReplayTick;

    internal void LocalReplayBodySpawned(int body)
    {
        if (localReplayBody != body) deathReplayRespawn = default;
        localReplayBody = body;
        if (pendingDeathReplay != null && pendingDeathReplay.VictimBody != body) pendingDeathReplay = null;
        if (!Ending && !MatchOver && replayView != null)
        {
            StopReplay();
            // A surviving DeathCam supplies its own respawn fade.
            if (!DeathCam.Active) StartCoroutine(RevealAfterDeathReplay(0f));
        }
    }
    private TickTimer deathReplayRespawn;
    private float estimatedRespawnAt;
    private float DeathRespawnDuration => InRange ? .75f : respawnTime;
    private KillReplayView replayView;
    internal bool IsReplaying => replayView != null;
    internal bool HasPendingDeathReplay => pendingDeathReplay != null;

    private void PublishFinalReplay()
    {
        if (lastKillReplay == null) return;
        lastKillReplay = lastKillReplay.Shortened();
        FinalReplayFrameCount = lastKillReplay.Frames.Length;
        for (int i = 0; i < FinalReplayFrameCount; i++)
            FinalReplayFrames.Set(i, lastKillReplay.Frames[i]);
        FinalGrenadePathCount = lastKillReplay.GrenadePath.Length;
        for (int i = 0; i < FinalGrenadePathCount; i++) FinalGrenadePath.Set(i, lastKillReplay.GrenadePath[i]);
        FinalReplayImpact = lastKillReplay.Impact;
        FinalReplayKiller = lastKillReplay.Killer;
        FinalReplayVictim = lastKillReplay.Victim;
        FinalReplayGun = lastKillReplay.GunForm;
        FinalReplayGrenade = lastKillReplay.Grenade;
        FinalReplayVictimGun = lastKillReplay.VictimGunForm;
        FinalReplayDeathFlags = lastKillReplay.DeathFlags;
        FinalReplayShotCount = lastKillReplay.Shots.Length;
        for (int i = 0; i < FinalReplayShotCount; i++)
            FinalReplayShots.Set(i, lastKillReplay.Shots[i]);
        FinalReplayPickupCount = lastKillReplay.Pickups.Length;
        for (int i = 0; i < FinalReplayPickupCount; i++) FinalReplayPickups.Set(i, lastKillReplay.Pickups[i]);
        FinalReplayEffectCount = lastKillReplay.Effects.Length;
        for (int i = 0; i < FinalReplayEffectCount; i++) FinalReplayEffects.Set(i, lastKillReplay.Effects[i]);
        HasFinalReplay = true;
    }

    private KillReplayClip ReadFinalReplay()
    {
        var frames = new Vector3[FinalReplayFrameCount];
        for (int i = 0; i < frames.Length; i++) frames[i] = FinalReplayFrames[i];
        var shots = new Vector4[FinalReplayShotCount];
        for (int i = 0; i < shots.Length; i++) shots[i] = FinalReplayShots[i];
        var path = new Vector3[FinalGrenadePathCount];
        for (int i = 0; i < path.Length; i++) path[i] = FinalGrenadePath[i];
        var pickups = new Vector3[FinalReplayPickupCount];
        for (int i = 0; i < pickups.Length; i++) pickups[i] = FinalReplayPickups[i];
        var effects = new Vector3[FinalReplayEffectCount];
        for (int i = 0; i < effects.Length; i++) effects[i] = FinalReplayEffects[i];
        return new KillReplayClip
        {
            Effects = effects, Pickups = pickups,
            Frames = frames,
            Impact = FinalReplayImpact,
            Killer = FinalReplayKiller,
            Victim = FinalReplayVictim,
            GunForm = FinalReplayGun,
            VictimGunForm = FinalReplayVictimGun,
            DeathFlags = FinalReplayDeathFlags,
            Shots = shots,
            GrenadePath = path,
            Grenade = FinalReplayGrenade
        };
    }

    private void PublishBestPlay(KillReplayClip clip)
    {
        // Unlike the compact final kill snapshot, this long clip is sent once at match end.
        // The authoritative duration is networked so late/missing cosmetic data cannot delay voting.
        localBestPlay = clip;
        RPC_BestPlayReplay(clip.Killer, clip.Victim, clip.GunForm, clip.VictimGunForm,
            clip.Grenade, clip.DeathFlags, clip.Impact, clip.Frames, clip.Shots, clip.GrenadePath, clip.Pickups, clip.Effects);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.ReliableLargeData, TickAligned = false)]
    private void RPC_BestPlayReplay(int killer, int victim, int form, int victimForm, NetworkBool grenade,
        int deathFlags, Vector3 impact, Vector3[] frames, Vector4[] shots, Vector3[] grenadePath, Vector3[] pickups, Vector3[] effects)
    {
        if (frames == null || frames.Length < KillReplayClip.HighlightDataLength ||
            frames.Length > KillReplayClip.HighlightMaxFrameData ||
            (frames.Length - KillReplayClip.HighlightDataLength) % 3 != 0 ||
            shots == null || shots.Length > KillReplayClip.HighlightMaxShots ||
            grenadePath == null || grenadePath.Length > KillReplayClip.HighlightWindowTicks + 1 || !KillReplayClip.ValidPickupData(pickups, true) || !KillReplayClip.ValidFxData(effects, true)) return;
        localBestPlay = new KillReplayClip
        {
            Extended = true, Killer = killer, Victim = victim, GunForm = form, VictimGunForm = victimForm,
            Grenade = grenade, DeathFlags = deathFlags, Impact = impact, Frames = frames,
            Shots = shots, GrenadePath = grenadePath, Pickups = pickups, Effects = effects
        };
    }

    private void SendDeathReplay(PlayerRef victim, KillReplayClip clip)
    {
        clip = clip.Shortened();
        int tick = Runner.Tick.Raw;

        pendingSpawns.TryGetValue(victim, out TickTimer respawn);

        RPC_DeathReplay(
            victim,
            tick,
            clip.Killer,
            clip.Victim,
            clip.GunForm,
            clip.VictimGunForm,
            clip.Grenade,
            clip.DeathFlags,
            clip.Impact,
            clip.Frames,
            clip.Shots,
            clip.VictimBody,
            clip.GrenadePath,
            clip.Pickups,
            clip.Effects,
            respawn
        );
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All,
        Channel = RpcChannel.ReliableLargeData,
        TickAligned = false)]
    private void RPC_DeathReplay(
        [RpcTarget] PlayerRef target,
        int tick,
        int killer,
        int victim,
        int form,
        int victimForm,
        NetworkBool grenade,
        int deathFlags,
        Vector3 impact,
        Vector3[] frames,
        Vector4[] shots,
        int victimBody,
        Vector3[] grenadePath,
        Vector3[] pickups,
        Vector3[] effects,
        TickTimer respawn)
    {
        if (Ending || MatchOver)
            return;

        if (frames == null ||
            frames.Length < KillReplayClip.DataLength || frames.Length > KillReplayClip.MaxFrameData ||
            (frames.Length - KillReplayClip.DataLength) % 3 != 0)
            return;

        if (grenadePath == null || grenadePath.Length > KillReplayClip.WindowTicks + 1 || !KillReplayClip.ValidPickupData(pickups, false) || !KillReplayClip.ValidFxData(effects, false)) return;
        if (shots == null ||
            shots.Length > KillReplayClip.MaxShots)
            return;

        // A newer local body supersedes the clip, even after that body has itself despawned.
        if (localReplayBody.HasValue && localReplayBody.Value != victimBody)
            return;

        // Ignore older or duplicate replays.
        if (tick <= deathReplayTick)
            return;

        deathReplayTick = tick;
        deathReplayRespawn = respawn;

        pendingDeathReplay = new KillReplayClip
        {
            Frames = frames,
            Shots = shots,
            Impact = impact,
            Killer = killer,
            Victim = victim,
            VictimBody = victimBody,
            Pickups = pickups,
            Effects = effects,
            GrenadePath = grenadePath,
            GunForm = form,
            VictimGunForm = victimForm,
            DeathFlags = deathFlags,
            Grenade = grenade
        };
    }

    private void UpdateDeathReplay()
    {
        if (Ending || MatchOver)
        {
            pendingDeathReplay = null;
            return;
        }

        if (Player.Local != null)
        {
            StopReplay();

            if (pendingDeathReplay != null && Player.Local.Object != null &&
                (int)Player.Local.Object.Id.Raw != pendingDeathReplay.VictimBody)
            {
                pendingDeathReplay = null;
            }

            return;
        }

        // Release the replay before Manager chooses this frame's map or spectator camera.
        if (replayView != null && replayView.ExitRequested)
        {
            StopReplay();
            if (!DeathCam.Active) StartCoroutine(RevealAfterDeathReplay(DeathReplayRespawnSeconds()));
        }
        if (pendingDeathReplay == null)
            return;

        if (!DeathCam.ReadyForReplay)
            return;

        StartReplay(pendingDeathReplay, false);
        pendingDeathReplay = null;
    }

    private Color EliminationColor(int actor)
    {
        int team = GetTeam(actor);
        return team >= 0 ? TeamColors[team] : PlayerCap.ColorFor(actor);
    }

    private void StartReplay(KillReplayClip clip, bool final, string highlightLabel = null)
    {
        EndWinnerShot();
        StopReplay();
        Camera template = mapcam.GetComponentInChildren<Camera>(true);
        int team = GetTeam(clip.Victim);
        Color color = team >= 0 ? TeamColors[team] : PlayerCap.ColorFor(clip.Victim);
        Color killerColor = EliminationColor(clip.Killer);
        replayView = KillReplayView.Create(transform, MatchCanvas, template, clip, final, GetPlayerName(clip.Killer),
            killerColor, color, team >= 0, clip.GoldenVictim ? Hats.GoldenCap : IsGoldenCap && GetPlayerHat(clip.Victim) == Hats.GoldenCap ? Hats.Cap : GetPlayerHat(clip.Victim), GetPlayerFace(clip.Victim), playerPrefab,
            final ? null : (System.Func<float>)DeathReplayRespawnSeconds, DeathRespawnDuration,
            highlightLabel);
    }

    // Feed and clip may arrive in either order. Keep the host timer through a replay
    // skip and discard it only when the local player gets a new body.
    private float DeathReplayRespawnSeconds()
    {
        if (this != null && Object != null && Object.IsValid && deathReplayRespawn.IsRunning)
            return Mathf.Max(0f, deathReplayRespawn.RemainingTime(Runner) ?? 0f);
        return Mathf.Max(0f, estimatedRespawnAt - Time.time);
    }

    private void StopReplay()
    {
        if (replayView != null) replayView.Close();
        replayView = null;
    }
}
