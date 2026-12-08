using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Objective clips are compact pose-only snapshots of the actual scoring event, not staged kills.
// The existing final kill replay payload is reused for the highest-rated combat play.
public partial class Manager
{
    private enum HighlightKind : byte { None, CapCollection, GoldenHold, HeistCapture, DominationHold }
    private const int HighlightFrames = 11;
    private const float ObjectiveHighlightSeconds = 4.8f;
    private sealed class ObjectiveClip
    {
        public HighlightKind Kind;
        public int Actor, Team, Hat, Face;
        public Vector3 Target;
        public Vector4[] Frames;
    }
    private readonly Dictionary<int, ObjectiveClip> playerHighlights = new Dictionary<int, ObjectiveClip>();
    private readonly ObjectiveClip[] teamHighlights = new ObjectiveClip[2];
    private KillReplayClip bestPlay;
    private int bestPlayScore, bestPlayReason;
    private int lastScoringSnatchActor = -1;
    private bool objectiveReplayActive;

    [Networked] private byte FinalHighlightKind { get; set; }
    [Networked] private int FinalHighlightActor { get; set; }
    [Networked] private int FinalHighlightTeam { get; set; }
    [Networked] private int FinalHighlightHat { get; set; }
    [Networked] private int FinalHighlightFace { get; set; }
    [Networked] private Vector3 FinalHighlightTarget { get; set; }
    [Networked, Capacity(HighlightFrames)] private NetworkArray<Vector4> FinalHighlightFrames => default;
    [Networked] private NetworkBool FinalIsBestPlay { get; set; }
    [Networked] private int FinalBestPlayReason { get; set; }

    private float HighlightDuration => FinalHighlightKind != 0 ? ObjectiveHighlightSeconds : 0f;

    private void ResetHighlights()
    {
        playerHighlights.Clear();
        teamHighlights[0] = teamHighlights[1] = null;
        bestPlay = lastKillReplay = null;
        bestPlayScore = bestPlayReason = 0;
        lastScoringSnatchActor = -1;
        FinalHighlightKind = 0;
        FinalIsBestPlay = false;
    }

    private void ConsiderBestPlay(KillReplayClip clip, int multiKill, int endedStreak, bool headshot, bool snatch)
    {
        if (clip == null || clip.Killer == clip.Victim || clip.Killer < 0) return;
        bool defense = ConsumeObjectiveDefense(clip.Killer, clip.Victim);
        int score = HighlightRules.Score(multiKill, endedStreak, headshot, snatch, defense);
        if (!HighlightRules.Prefer(score, bestPlayScore)) return;
        bestPlay = clip;
        bestPlayScore = score;
        bestPlayReason = HighlightRules.Reason(multiKill, endedStreak, headshot, snatch, defense);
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
            default: return "PLAY OF THE GAME";
        }
    }

    private void RememberObjectiveHighlight(HighlightKind kind, Player actor, Vector3 target, int team)
    {
        if (!HasStateAuthority || State != GameState.Playing || InRange || IsCoop) return;
        if (kind == HighlightKind.CapCollection) lastScoringSnatchActor = -1;
        var clip = new ObjectiveClip { Kind = kind, Actor = actor != null ? actor.ActorId : -1, Team = team,
            Hat = actor != null ? GetPlayerHat(actor.ActorId) : Hats.Cap,
            Face = actor != null ? GetPlayerFace(actor.ActorId) : 0,
            Target = target, Frames = new Vector4[HighlightFrames] };
        int tick = Runner.Tick.Raw;
        for (int i = 0; i < HighlightFrames; i++)
        {
            if (actor == null) { clip.Frames[i] = new Vector4(target.x, target.y, target.z, 0f); continue; }
            int sampleTick = tick - (HighlightFrames - 1 - i) * KillReplayClip.SampleTicks;
            var pose = i == HighlightFrames - 1 ? actor.ReplayPose : actor.ReplayHistory.At(sampleTick, actor.ReplayPose);
            clip.Frames[i] = new Vector4(pose.Position.x, pose.Position.y, pose.Position.z, pose.Yaw);
        }
        if (team >= 0 && team <= 1) teamHighlights[team] = clip;
        if (clip.Actor >= 0) playerHighlights[clip.Actor] = clip;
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

        // On a cap-snatch score-limit finish the real final kill already depicts the decisive play.
        if (IsCapGrab && HasKillLimit && lastKillReplay != null && lastKillReplay.Snatched && lastKillReplay.Killer == lastScoringSnatchActor)
        {
            bool decisive = IsTeamMode ? HostTeamKills(GetTeam(lastKillReplay.Killer)) >= killcount :
                Stats.TryGet(PlayerRef.FromEncoded(lastKillReplay.Killer + 1), out PlayerStats s) && s.Kills >= killcount;
            if (decisive) return;
        }
        if (objective != null)
        {
            FinalHighlightKind = (byte)objective.Kind;
            FinalHighlightActor = objective.Actor;
            FinalHighlightTeam = objective.Team;
            FinalHighlightHat = objective.Hat;
            FinalHighlightFace = objective.Face;
            FinalHighlightTarget = objective.Target;
            for (int i = 0; i < HighlightFrames; i++) FinalHighlightFrames.Set(i, objective.Frames[i]);
        }
        bool objectiveMode = IsObjectiveCapMode || IsDomination || IsCapGrab;
        // Keep decisive combat kills for kill-limit matches; show the best combat play at time
        // limit or after an objective highlight (when there is something worth showing).
        bool timed = HasTimeLimit && MatchTime <= 0;
        if (objectiveMode || timed)
        {
            lastKillReplay = bestPlay;
            FinalIsBestPlay = bestPlay != null;
            FinalBestPlayReason = bestPlayReason;
        }
    }

    private static string ObjectiveHighlightTitle(HighlightKind kind)
    {
        switch (kind)
        {
            case HighlightKind.CapCollection: return "DECISIVE CAP COLLECTION";
            case HighlightKind.GoldenHold: return "GOLDEN CAP HOLD";
            case HighlightKind.HeistCapture: return "DECISIVE CAPTURE";
            case HighlightKind.DominationHold: return "DECISIVE CONTROL POINT";
            default: return "OBJECTIVE HIGHLIGHT";
        }
    }

    private IEnumerator PlayObjectiveHighlight(float duration)
    {
        Camera camera = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (camera == null) { yield return new WaitForSecondsRealtime(duration); yield break; }
        MapCamera director = mapcam.GetComponent<MapCamera>();
        if (director == null) director = camera.GetComponent<MapCamera>();
        bool directed = director != null && director.enabled;
        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        float oldFov = camera.fieldOfView;
        int oldMask = camera.cullingMask;
        var kind = (HighlightKind)FinalHighlightKind;
        int actor = FinalHighlightActor, team = FinalHighlightTeam;
        Color color = team >= 0 && team <= 1 ? TeamColors[team] : UITheme.Capshot;
        objectiveReplayActive = true;
        DeathCam.End();
        GameObject localCamera = Player.Local != null ? Player.Local.cameraParent : null;
        bool localCameraOn = localCamera != null && localCamera.activeSelf;
        if (localCamera != null) localCamera.SetActive(false);
        mapcam.SetActive(true);
        if (director != null) director.enabled = false;
        camera.cullingMask = (oldMask | 1) & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) |
            (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));
        camera.fieldOfView = 66f;
        GameObject root = new GameObject("Objective highlight");
        root.transform.SetParent(transform, false);
        Transform drone = actor >= 0 ? KillReplayView.BuildHighlightDrone(root.transform, "Scoring drone",
            team >= 0 && team <= 1 ? TeamColors[team] : PlayerCap.ColorFor(actor), team >= 0,
            kind == HighlightKind.GoldenHold ? Hats.GoldenCap : FinalHighlightHat, FinalHighlightFace, out _, out _) : null;
        Transform cap = null;
        if (kind == HighlightKind.CapCollection || kind == HighlightKind.HeistCapture)
        {
            var anchor = new GameObject("Objective cap").transform;
            anchor.SetParent(root.transform, false);
            anchor.localScale = Vector3.one * 0.8f;
            PlayerCap.Attach(anchor, kind == HighlightKind.HeistCapture && team >= 0 ? TeamColors[1-team] : UITheme.Capshot, false, Hats.Cap);
            cap = anchor;
        }
        RectTransform overlay = BuildMatchComplete(actor >= 0 ? TextRules.Escape(GetPlayerName(actor)).ToUpperInvariant() : team >= 0 ? TeamNames[team] : "OBJECTIVE",
            title: ObjectiveHighlightTitle(kind), tint: color, lower: true);
        float cameraYaw = FinalHighlightFrames[0].w;
        try
        {
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                float progress = Mathf.Clamp01(elapsed / duration);
                float frame = Mathf.Min(1f, progress / 0.78f) * (HighlightFrames - 1);
                int index = Mathf.Min(HighlightFrames - 2, Mathf.FloorToInt(frame));
                Vector4 a = FinalHighlightFrames[index], b = FinalHighlightFrames[index + 1];
                float blend = frame - index;
                Vector3 at = Vector3.Lerp(new Vector3(a.x,a.y,a.z), new Vector3(b.x,b.y,b.z), blend);
                float yaw = Mathf.LerpAngle(a.w,b.w,blend);
                if (drone != null) drone.SetPositionAndRotation(at, Quaternion.Euler(0f,yaw,0f));
                if (cap != null)
                {
                    cap.position = kind == HighlightKind.HeistCapture && progress < 0.78f ? at + Vector3.up * 1.8f : FinalHighlightTarget + Vector3.up * 0.25f;
                    cap.gameObject.SetActive(kind != HighlightKind.CapCollection || progress < 0.78f);
                }
                cameraYaw = Mathf.LerpAngle(cameraYaw, yaw, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
                Vector3 focus = (drone != null ? at : FinalHighlightTarget) + Vector3.up * 1.05f;
                // A gentle arc, then settle into the scored objective instead of whipping with aim.
                float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 1f, progress));
                Vector3 offset = Quaternion.Euler(0f, cameraYaw + Mathf.Lerp(25f, 45f, settle), 0f)
                    * new Vector3(1.8f, 2.1f, Mathf.Lerp(-4.8f, -3.8f, settle));
                if (Physics.SphereCast(focus, 0.2f, offset.normalized, out RaycastHit hit, offset.magnitude,
                    Player.WorldMask, QueryTriggerInteraction.Ignore))
                    offset = offset.normalized * Mathf.Max(0.08f, hit.distance - 0.12f);
                camera.transform.SetPositionAndRotation(focus + offset, Quaternion.LookRotation(-offset));
                yield return null;
            }
        }
        finally
        {
            if (root != null) Destroy(root);
            if (overlay != null) Destroy(overlay.gameObject);
            if (camera != null)
            {
                camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
                camera.fieldOfView = oldFov;
                camera.cullingMask = oldMask;
            }
            if (director != null) director.enabled = directed;
            if (localCamera != null) localCamera.SetActive(localCameraOn);
            objectiveReplayActive = false;
        }
    }
}
