using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Objective clips capture the actual scoring event and bounded nearby combat context.
// A bounded host-side candidate pool selects a separate, exceptional Play of the Game.
public partial class Manager
{
    private enum HighlightKind : byte { None, CapCollection, GoldenHold, HeistCapture, DominationHold }
    private const int HighlightFrames = 11;
    private const float ObjectiveHighlightSeconds = 4.8f;
    private sealed class ObjectiveClip
    {
        public HighlightKind Kind;
        public int Actor, Team, Hat, Face, Tick, StartSample;
        public Vector3 Target;
        public Vector4[] Frames;
        public KillReplayClip Context;
    }
    private readonly Dictionary<int, ObjectiveClip> playerHighlights = new Dictionary<int, ObjectiveClip>();
    private readonly ObjectiveClip[] teamHighlights = new ObjectiveClip[2];
    private sealed class HighlightCandidate
    {
        public KillReplayClip Combat;
        public ObjectiveClip Objective;
        public int Score, Reason, Actor, Tick;
        public string Name;
        public int Hat, Face, Team, Form;
    }
    private readonly List<HighlightCandidate> highlightCandidates = new List<HighlightCandidate>();
    private const int MaxHighlightCandidates = 8;
    private KillReplayClip localBestPlay, finalObjectiveContext, bestObjectiveContext;
    private int lastScoringSnatchActor = -1;
    private bool objectiveReplayActive;

    [Networked] private byte FinalHighlightKind { get; set; }
    [Networked] private int FinalHighlightActor { get; set; }
    [Networked] private int FinalHighlightTeam { get; set; }
    [Networked] private int FinalHighlightHat { get; set; }
    [Networked] private int FinalHighlightFace { get; set; }
    [Networked] private Vector3 FinalHighlightTarget { get; set; }
    [Networked, Capacity(HighlightFrames)] private NetworkArray<Vector4> FinalHighlightFrames => default;
    [Networked] private int FinalHighlightStart { get; set; }
    [Networked] private float BestPlaySeconds { get; set; }
    [Networked] private int FinalBestPlayReason { get; set; }
    [Networked] private NetworkString<_64> BestPlayName { get; set; }
    [Networked] private int BestPlayActor { get; set; }
    [Networked] private int BestPlayHat { get; set; }
    [Networked] private int BestPlayFace { get; set; }
    [Networked] private int BestPlayTeam { get; set; }
    [Networked] private int BestPlayForm { get; set; }
    private const float BestPlayIntroSeconds = 6f;
    private float BestPlayIntroDuration => BestPlaySeconds > 0f ? BestPlayIntroSeconds : 0f;
    [Networked] private byte BestObjectiveKind { get; set; }
    [Networked] private int BestObjectiveActor { get; set; }
    [Networked] private int BestObjectiveTeam { get; set; }
    [Networked] private int BestObjectiveHat { get; set; }
    [Networked] private int BestObjectiveFace { get; set; }
    [Networked] private int BestObjectiveStart { get; set; }
    [Networked] private Vector3 BestObjectiveTarget { get; set; }
    [Networked, Capacity(KillReplayClip.HighlightFrameCount)] private NetworkArray<Vector4> BestObjectiveFrames => default;

    private float HighlightDuration => FinalHighlightKind != 0 ? ObjectiveHighlightSeconds : 0f;

    private void ResetHighlights()
    {
        playerHighlights.Clear();
        teamHighlights[0] = teamHighlights[1] = null;
        highlightCandidates.Clear();
        replayDeaths.Clear();
        ResetReplayPickups();
        foreach (Player p in Player.All)
            if (p != null && p.Object != null && p.Object.IsValid) p.ReplayHistory.Clear();
        localBestPlay = lastKillReplay = null;
        finalObjectiveContext = bestObjectiveContext = null;
        BestPlaySeconds = 0f;
        BestObjectiveKind = 0;
        FinalBestPlayReason = 0;
        BestPlayActor = -1;
        BestPlayName = default;
        BestPlayHat = Hats.Cap;
        BestPlayFace = 0;
        BestPlayTeam = -1;
        BestPlayForm = -1;
        HasFinalReplay = false;
        lastScoringSnatchActor = -1;
        FinalHighlightKind = 0;
        FinalHighlightStart = 0;
    }

    private void ConsiderBestPlay(KillReplayClip clip, int multiKill, int endedStreak, bool headshot, bool snatch)
    {
        if (clip == null || clip.Killer == clip.Victim || clip.Killer < 0) return;
        bool defense = ConsumeObjectiveDefense(clip.Killer, clip.Victim);
        if (!HighlightRules.Qualifies(multiKill, endedStreak, snatch, defense)) return;
        AddHighlightCandidate(new HighlightCandidate
        {
            Combat = clip, Actor = clip.Killer, Tick = clip.EventTick,
            Score = HighlightRules.Score(multiKill, endedStreak, headshot, snatch, defense),
            Reason = HighlightRules.Reason(multiKill, endedStreak, headshot, snatch, defense)
        });
    }

    private void AddHighlightCandidate(HighlightCandidate candidate)
    {
        // Keep the strongest representative of one overlapping sequence. Keep other plays as
        // fallbacks if the highest-rated sequence also turns out to decide the match.
        for (int i = highlightCandidates.Count - 1; i >= 0; i--)
        {
            var previous = highlightCandidates[i];
            if (!HighlightRules.Overlaps(candidate.Actor, candidate.Tick, previous.Actor, previous.Tick,
                KillReplayClip.HighlightWindowTicks)) continue;
            if (!HighlightRules.Prefer(candidate.Score, previous.Score)) return;
        }
        highlightCandidates.RemoveAll(previous => HighlightRules.Overlaps(candidate.Actor, candidate.Tick,
            previous.Actor, previous.Tick, KillReplayClip.HighlightWindowTicks));
        // Freeze the actual featured player's identity at the event, even if they leave before results.
        candidate.Name = GetPlayerName(candidate.Actor);
        candidate.Team = GetTeam(candidate.Actor);
        candidate.Hat = IsGoldenCarrier(candidate.Actor) ? Hats.GoldenCap : GetPlayerHat(candidate.Actor);
        candidate.Face = GetPlayerFace(candidate.Actor);
        candidate.Form = candidate.Combat != null ? candidate.Combat.GunForm : -1;
        if (candidate.Combat != null && candidate.Combat.Unarmed) candidate.Form = -2;
        if (candidate.Objective != null)
        {
            if (candidate.Objective.Kind == HighlightKind.GoldenHold) candidate.Hat = Hats.GoldenCap;
            foreach (Player p in Player.All)
                if (p != null && p.ActorId == candidate.Actor)
                {
                    candidate.Form = GunGameUnarmed(candidate.Actor) ? -2 : p.ReplayPose.GunForm;
                    break;
                }
        }
        int insert = highlightCandidates.FindIndex(previous => HighlightRules.Prefer(candidate.Score, previous.Score));
        if (insert < 0) highlightCandidates.Add(candidate);
        else highlightCandidates.Insert(insert, candidate);
        if (highlightCandidates.Count > MaxHighlightCandidates) highlightCandidates.RemoveAt(MaxHighlightCandidates);
    }

    private static string BestPlayLabel(int reason)
    {
        switch (reason)
        {
            case 1: return "PLAY OF THE GAME  /  MULTIKILL";
            case 2: return "PLAY OF THE GAME  /  SNATCH";
            case 3: return "PLAY OF THE GAME  /  SHUTDOWN";
            case 4: return "PLAY OF THE GAME  /  CAPSHOT";
            case 5: return "PLAY OF THE GAME  /  OBJECTIVE DEFENSE";
            case 6: return "PLAY OF THE GAME  /  CAP STREAK";
            case 7: return "PLAY OF THE GAME  /  GOLDEN HOLD";
            case 8: return "PLAY OF THE GAME  /  CAP HEIST";
            case 9: return "PLAY OF THE GAME  /  CONTROL POINT";
            default: return "PLAY OF THE GAME";
        }
    }

    private void RememberObjectiveHighlight(HighlightKind kind, Player actor, Vector3 target, int team, int score = 0, int earliestTick = int.MinValue, int preferredPickup = int.MinValue)
    {
        if (!HasStateAuthority || State != GameState.Playing || InRange || IsCoop) return;
        if (kind == HighlightKind.CapCollection) lastScoringSnatchActor = -1;
        int tick = Runner.Tick.Raw;
        int count = score > 0 && actor != null ? KillReplayClip.HighlightFrameCount : HighlightFrames;
        int first = tick - (count - 1) * KillReplayClip.SampleTicks;
        var clip = new ObjectiveClip { Kind = kind, Actor = actor != null ? actor.ActorId : -1, Team = team,
            Hat = actor != null ? GetPlayerHat(actor.ActorId) : Hats.Cap,
            Face = actor != null ? GetPlayerFace(actor.ActorId) : 0, Tick = tick,
            Target = target, Frames = new Vector4[count] };
        if (actor != null)
            clip.StartSample = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(actor.ReplayHistory.FirstTick(tick), earliestTick) - first) /
                (float)KillReplayClip.SampleTicks), 0, count - 1);
        for (int i = 0; i < count; i++)
        {
            if (actor == null) { clip.Frames[i] = new Vector4(target.x, target.y, target.z, 0f); continue; }
            int sampleTick = first + i * KillReplayClip.SampleTicks;
            var pose = i == count - 1 ? actor.ReplayPose : actor.ReplayHistory.At(sampleTick, actor.ReplayPose);
            clip.Frames[i] = new Vector4(pose.Position.x, pose.Position.y, pose.Position.z, pose.Yaw);
        }
        // Capture the scorer as a real replay actor, plus other drones near the scoring path or point.
        // Only selected contexts are transmitted; the small networked camera track remains a fallback.
        var context = new KillReplayClip
        {
            Extended = count == KillReplayClip.HighlightFrameCount,
            EventTick = tick,
            Killer = clip.Actor, Victim = -1,
            Shots = System.Array.Empty<Vector4>()
        };
        context.Frames = new Vector3[context.BaseLength];
        context.Frames[context.BaseLength - 2] = new Vector3(clip.StartSample * KillReplayClip.SampleTicks, 0f, 0f);
        for (int i = 0; i < count; i++)
        {
            Vector4 pose = clip.Frames[i];
            context.Frames[i * 3] = context.Frames[i * 3 + 1] = new Vector3(pose.x, pose.y, pose.z);
        }
        replayExtras.Clear();
        if (actor != null)
        {
            context.AddExtra(actor.ActorId, actor.ReplayHistory, actor.ReplayPose, tick, -1, false, Vector3.zero,
                kind == HighlightKind.GoldenHold || IsGoldenCarrier(actor.ActorId));
            replayExtras.Add(actor.ActorId);
        }
        AddNearbyReplayExtras(context, tick, target);
        AddPriorReplayLives(context, tick);
        CaptureReplayPickups(context, tick, preferredPickup);
        if (context.ExtraCount > 0 || context.Pickups.Length > 0) clip.Context = context;
        if (team >= 0 && team <= 1) teamHighlights[team] = clip;
        if (clip.Actor >= 0) playerHighlights[clip.Actor] = clip;
        if (score > 0 && clip.Actor >= 0)
            AddHighlightCandidate(new HighlightCandidate { Objective = clip, Actor = clip.Actor, Tick = tick,
                Score = score, Reason = 5 + (int)kind });
    }

    private void SelectMatchHighlights()
    {
        if (IsCoop) return;
        ObjectiveClip objective = null;
        if (IsTeamMode)
        {
            int a = HostTeamKills(0), b = HostTeamKills(1);
            if (a != b) objective = teamHighlights[a > b ? 0 : 1];
        }
        else
        {
            int high = -1, leader = -1;
            foreach (var entry in Stats)
            {
                int score = entry.Value.Kills;
                if (score > high) { high = score; leader = entry.Key.PlayerId; }
                else if (score == high) leader = -1;
            }
            if (leader >= 0) playerHighlights.TryGetValue(leader, out objective);
        }

        bool timed = HasTimeLimit && MatchTime <= 0;
        bool objectiveMode = IsObjectiveCapMode || IsDomination || IsCapGrab;
        bool decisiveSnatch = !timed && IsCapGrab && HasKillLimit && lastKillReplay != null
            && lastKillReplay.Snatched && lastKillReplay.Killer == lastScoringSnatchActor;
        if (decisiveSnatch)
            decisiveSnatch = IsTeamMode ? HostTeamKills(GetTeam(lastKillReplay.Killer)) >= killcount :
                Stats.TryGet(PlayerRef.FromEncoded(lastKillReplay.Killer + 1), out PlayerStats s) && s.Kills >= killcount;
        if (decisiveSnatch) objective = null;
        else if (objectiveMode || timed) lastKillReplay = null;

        if (objective != null)
        {
            FinalHighlightKind = (byte)objective.Kind;
            FinalHighlightActor = objective.Actor;
            FinalHighlightTeam = objective.Team;
            FinalHighlightHat = objective.Hat;
            FinalHighlightFace = objective.Face;
            FinalHighlightTarget = objective.Target;
            int cut = objective.Frames.Length - HighlightFrames;
            FinalHighlightStart = Mathf.Max(0, objective.StartSample - cut);
            for (int i = 0; i < HighlightFrames; i++) FinalHighlightFrames.Set(i, objective.Frames[i + cut]);
            if (objective.Context != null) PublishObjectiveContext(objective.Context.Shortened(), false);
        }

        // Very short matches go straight from the final moment to the awards
        if (MatchPacingRules.IsShortMatch(ActiveMatchSeconds)) return;
        foreach (var candidate in highlightCandidates)
        {
            if (lastKillReplay != null && (candidate.Combat == lastKillReplay ||
                HighlightRules.Overlaps(candidate.Actor, candidate.Tick, lastKillReplay.Killer,
                    lastKillReplay.EventTick, KillReplayClip.HighlightWindowTicks))) continue;
            if (objective != null && (candidate.Objective == objective ||
                HighlightRules.Overlaps(candidate.Actor, candidate.Tick, objective.Actor,
                    objective.Tick, KillReplayClip.HighlightWindowTicks))) continue;
            FinalBestPlayReason = candidate.Reason;
            BestPlayName = candidate.Name ?? "Unknown";
            BestPlayActor = candidate.Actor;
            BestPlayHat = candidate.Hat;
            BestPlayFace = candidate.Face;
            BestPlayTeam = candidate.Team;
            BestPlayForm = candidate.Form;
            if (candidate.Combat != null)
            {
                BestPlaySeconds = candidate.Combat.EndReplayLength(true);
                PublishBestPlay(candidate.Combat);
            }
            else
            {
                ObjectiveClip best = candidate.Objective;
                BestObjectiveKind = (byte)best.Kind;
                BestObjectiveActor = best.Actor;
                BestObjectiveTeam = best.Team;
                BestObjectiveHat = best.Hat;
                BestObjectiveFace = best.Face;
                BestObjectiveTarget = best.Target;
                BestObjectiveStart = best.StartSample;
                for (int i = 0; i < best.Frames.Length; i++) BestObjectiveFrames.Set(i, best.Frames[i]);
                if (best.Context != null) PublishObjectiveContext(best.Context, true);
                BestPlaySeconds = Mathf.Max(3f, (best.Frames.Length - 1 - best.StartSample)
                    * KillReplayClip.SampleTicks / 40f + 1f);
            }
            break;
        }
    }

    private void PublishObjectiveContext(KillReplayClip context, bool best)
    {
        if (best) bestObjectiveContext = context;
        else finalObjectiveContext = context;
        RPC_ObjectiveReplayContext(best, context.Extended, context.Frames, context.Pickups, context.Effects);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.ReliableLargeData, TickAligned = false)]
    private void RPC_ObjectiveReplayContext(NetworkBool best, NetworkBool extended, Vector3[] frames, Vector3[] pickups, Vector3[] effects)
    {
        int length = extended ? KillReplayClip.HighlightDataLength : KillReplayClip.DataLength;
        int max = extended ? KillReplayClip.HighlightMaxFrameData : KillReplayClip.MaxFrameData;
        if (frames == null || frames.Length < length || frames.Length > max || (frames.Length - length) % 3 != 0 || !KillReplayClip.ValidPickupData(pickups, extended) || !KillReplayClip.ValidFxData(effects, extended)) return;
        var context = new KillReplayClip { Extended = extended, Frames = frames, Shots = System.Array.Empty<Vector4>(), Pickups = pickups, Effects = effects };
        if ((context.ExtraCount == 0 && pickups.Length == 0) || context.TriggerEnd < length) return;
        if (best) bestObjectiveContext = context;
        else finalObjectiveContext = context;
    }

    private string ObjectiveHighlightTitle(HighlightKind kind)
    {
        switch (kind)
        {
            case HighlightKind.CapCollection: return HasTimeLimit && MatchTime <= 0 ? "LAST SCORING CAP" : "DECISIVE CAP COLLECTION";
            case HighlightKind.GoldenHold: return "GOLDEN CAP HOLD";
            case HighlightKind.HeistCapture: return HasTimeLimit && MatchTime <= 0 ? "LAST TEAM CAPTURE" : "DECISIVE CAPTURE";
            case HighlightKind.DominationHold: return HasTimeLimit && MatchTime <= 0 ? "WINNING CONTROL POINT" : "DECISIVE CONTROL POINT";
            default: return "OBJECTIVE HIGHLIGHT";
        }
    }

    private IEnumerator PlayObjectiveHighlight(float duration, bool best = false)
    {
        Camera camera = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (camera == null) { yield return new WaitForSecondsRealtime(duration); yield break; }
        float slotEnd = Time.unscaledTime + duration;
        float dataDeadline = Mathf.Min(slotEnd - 0.6f, Time.unscaledTime + 0.35f);
        while ((best ? bestObjectiveContext : finalObjectiveContext) == null && Time.unscaledTime < dataDeadline)
            yield return null;
        duration = Mathf.Max(0f, slotEnd - Time.unscaledTime);
        if (duration <= 0f) yield break;
        MapCamera director = mapcam.GetComponent<MapCamera>();
        if (director == null) director = camera.GetComponent<MapCamera>();
        bool directed = director != null && director.enabled;
        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        float oldFov = camera.fieldOfView;
        int oldMask = camera.cullingMask;
        var kind = (HighlightKind)(best ? BestObjectiveKind : FinalHighlightKind);
        int actor = best ? BestObjectiveActor : FinalHighlightActor;
        int team = best ? BestObjectiveTeam : FinalHighlightTeam;
        int hat = best ? BestObjectiveHat : FinalHighlightHat;
        int face = best ? BestObjectiveFace : FinalHighlightFace;
        int start = best ? BestObjectiveStart : FinalHighlightStart;
        int count = best ? KillReplayClip.HighlightFrameCount : HighlightFrames;
        Vector3 target = best ? BestObjectiveTarget : FinalHighlightTarget;
        NetworkArray<Vector4> frames = best ? BestObjectiveFrames : FinalHighlightFrames;
        Color color = best ? UITheme.Reward : UITheme.HudAccent;
        objectiveReplayActive = true;
        DeathCam.End();
        GameObject localCamera = Player.Local != null ? Player.Local.cameraParent : null;
        bool localCameraOn = localCamera != null && localCamera.activeSelf;
        if (localCamera != null) localCamera.SetActive(false);
        mapcam.SetActive(true);
        if (director != null) director.enabled = false;
        // Heard from the map camera while the local one (and its listener) is off
        AudioListener mapListener = MenuAudio.EnsureListener(mapcam);
        camera.cullingMask = (oldMask | 1) & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) |
            (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));
        camera.fieldOfView = kind == HighlightKind.DominationHold ? 72f : kind == HighlightKind.GoldenHold ? 60f : 66f;
        GameObject root = new GameObject("Objective highlight");
        root.transform.SetParent(transform, false);
        KillReplayClip context = best ? bestObjectiveContext : finalObjectiveContext;
        if (context != null) context.Killer = actor;
        KillReplayView contextView = context != null && context.Samples == count
            ? KillReplayView.CreateContext(root.transform, camera, context, playerPrefab) : null;
        Transform drone = contextView == null && actor >= 0 ? KillReplayView.BuildHighlightDrone(root.transform, "Scoring drone",
            team >= 0 && team <= 1 ? TeamColors[team] : PlayerCap.ColorFor(actor), team >= 0,
            kind == HighlightKind.GoldenHold ? Hats.GoldenCap : hat, face, out _, out _) : null;
        Transform cap = null;
        // Only a carried Heist cap is needed as a fallback. Ground pickups use their recorded
        // incarnation and actual CapPickup renderer, never an invented generic hat at the score point.
        if ((contextView == null || context.Pickups.Length == 0) && kind == HighlightKind.HeistCapture)
        {
            var anchor = new GameObject("Objective cap").transform;
            anchor.SetParent(root.transform, false);
            anchor.localScale = Vector3.one;
            PlayerCap carried = PlayerCap.Attach(anchor, team >= 0 ? TeamColors[1-team] : UITheme.Capshot, false, Hats.Cap);
            cap = carried.transform;
        }
        RectTransform overlay = BuildMatchComplete(actor >= 0 ? TextRules.Escape(best && !string.IsNullOrEmpty(BestPlayName.ToString()) ? BestPlayName.ToString() : GetPlayerName(actor)).ToUpperInvariant() : team >= 0 ? TeamNames[team] : "OBJECTIVE",
            title: best ? BestPlayLabel(FinalBestPlayReason) : ObjectiveHighlightTitle(kind), tint: color, lower: true);
        float cameraYaw = frames[Mathf.Min(start, count - 1)].w;
        float easedDistance = -1f;
        try
        {
            for (float elapsed = 0f; elapsed < duration && !SkipRequested; elapsed += Time.unscaledDeltaTime)
            {
                float progress = Mathf.Clamp01(elapsed / duration);
                float playFraction = best ? Mathf.Clamp01(elapsed / Mathf.Max(0.1f, duration - 1f)) :
                    Mathf.Min(1f, progress / 0.78f);
                float frame = Mathf.Lerp(start, count - 1, playFraction);
                int index = Mathf.Min(count - 2, Mathf.FloorToInt(frame));
                Vector4 a = frames[index], b = frames[index + 1];
                float blend = frame - index;
                Vector3 at = Vector3.Lerp(new Vector3(a.x,a.y,a.z), new Vector3(b.x,b.y,b.z), blend);
                float yaw = Mathf.LerpAngle(a.w,b.w,blend);
                if (drone != null) drone.SetPositionAndRotation(at, Quaternion.Euler(0f,yaw,0f));
                if (contextView != null) contextView.DrawContext(frame * KillReplayClip.SampleTicks,
                    frame * KillReplayClip.SampleTicks / 40f + Mathf.Max(0f, elapsed - (best ? duration - 1f : duration * 0.78f)));
                if (cap != null)
                {
                    cap.SetPositionAndRotation(at + Vector3.up * 2f, Quaternion.Euler(0f, yaw, 0f));
                    cap.gameObject.SetActive(playFraction < 1f);
                }
                cameraYaw = Mathf.LerpAngle(cameraYaw, yaw, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
                float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 1f, progress));
                Vector3 focus = (actor >= 0 ? at : target) + Vector3.up * 0.9f;
                Vector3 framing;
                switch (kind)
                {
                    case HighlightKind.GoldenHold:
                        framing = new Vector3(2.6f, 1.45f, -3.6f);
                        focus += Vector3.up * 0.45f;
                        break;
                    case HighlightKind.HeistCapture:
                        framing = new Vector3(2.6f, 2.6f, -5.1f);
                        focus = Vector3.Lerp(focus, target + Vector3.up * 0.8f, settle * 0.55f);
                        break;
                    case HighlightKind.DominationHold:
                        framing = new Vector3(3.4f, 3.8f, -5.6f);
                        focus = Vector3.Lerp(focus, target + Vector3.up * 0.6f, settle * 0.75f);
                        break;
                    default:
                        framing = new Vector3(1.6f, 1.75f, -4.0f);
                        focus = Vector3.Lerp(focus, target + Vector3.up * 0.7f, settle * 0.25f);
                        break;
                }
                float arc = kind == HighlightKind.GoldenHold ? 70f : 30f;
                if (!HudFeedback.DecorativeMotion) arc = 0f;
                Vector3 offset = Quaternion.Euler(0f, cameraYaw + 25f + arc * settle, 0f) * framing;
                float safeDistance = offset.magnitude;
                if (Physics.SphereCast(focus, 0.2f, offset.normalized, out RaycastHit hit, safeDistance,
                    Player.WorldMask, QueryTriggerInteraction.Ignore))
                    safeDistance = Mathf.Max(0.08f, hit.distance - 0.12f);
                // Contract immediately at a wall; recover smoothly after the obstruction clears.
                easedDistance = easedDistance < 0f ? safeDistance : Mathf.Min(safeDistance,
                    Mathf.Lerp(easedDistance, safeDistance, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime)));
                camera.transform.SetPositionAndRotation(focus + offset.normalized * easedDistance, Quaternion.LookRotation(-offset));
                yield return null;
            }
        }
        finally
        {
            if (contextView != null) contextView.Close();
            if (root != null) Destroy(root);
            if (overlay != null) Destroy(overlay.gameObject);
            if (camera != null)
            {
                camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
                camera.fieldOfView = oldFov;
                camera.cullingMask = oldMask;
            }
            if (director != null) director.enabled = directed;
            if (mapListener != null) mapListener.enabled = false;
            if (localCamera != null) localCamera.SetActive(localCameraOn);
            objectiveReplayActive = false;
        }
    }
}
