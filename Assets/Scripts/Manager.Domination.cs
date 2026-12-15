using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Domination (team mode): three capture points, A, B and C. Standing on a point with nobody from the
// other team on it captures it (DominationRules: 5 s from neutral, 10 s to flip, faster with more
// drones); each owned point earns its team a point a second. First team to DominationRules.ScoreToWin,
// or the most when the time runs out, wins. Kills still count on the scoreboard but don't score.
//
// The points come from the map's ObjectiveMarkers (Test Site 07 places A, B and C; Office.txt and Prototype.txt list theirs; Manager.Orbit.cs adds Orbit's), or, on other
// maps, are laid along the line between the two spawns farthest apart, each on clear, flat floor
// near its stop (FindPointFloor; a spawn point when none is found). The host moves the capture ten
// times a second (FixedUpdateNetwork) into networked arrays, in warmup and the countdown too (so the
// points can be tried out, with no kill-feed notes or XP; they reset when the match starts), and
// scores once a second while the match is played. Every client draws its own rings
// (DominationPoint), the A/B/C chips under the score strip and the HUD markers and capture status
// (Manager.DominationHud.cs). Bots pick points with DominationGoal.
public partial class Manager
{
    public int xpPerPointCapture = 75;

    public bool IsDomination => mode == MatchMode.Domination;

    // Owner + 1 (0 = neutral, so a fresh array starts with every point neutral)
    [Networked, Capacity(DominationRules.MaxPoints)] private NetworkArray<int> PointOwners => default;
    // -FullCapture (team 1) .. +FullCapture (team 0)
    [Networked, Capacity(DominationRules.MaxPoints)] private NetworkArray<int> PointProgress => default;
    [Networked, Capacity(2)] private NetworkArray<int> TeamScores => default;
    // Who is on each point, DominationRules.Presence + 1 (0 = nobody), for the contested/capturing HUD
    [Networked, Capacity(DominationRules.MaxPoints)] private NetworkArray<int> PointPresence => default;

    private struct ControlPoint
    {
        public Vector3 position;
        public float radius;
        public DominationPoint view;
    }

    private readonly List<ControlPoint> points = new List<ControlPoint>();
    public int PointCount => points.Count;

    private RectTransform pointChips;
    private Image[] chipFills;
    private Image[] chipBacks;
    private Text[] chipLetters;

    public int PointOwner(int point) => Object != null && Object.IsValid && point < DominationRules.MaxPoints ? PointOwners[point] - 1 : DominationRules.Neutral;
    public int PointPresenceOf(int point) => Object != null && Object.IsValid && point < DominationRules.MaxPoints ? PointPresence[point] - 1 : DominationRules.Neutral;
    private int DominationScore(int team) => Object != null && Object.IsValid && team >= 0 && team < 2 ? TeamScores[team] : 0;

    // Everyone, in Spawned: the points, the same on every machine (markers sorted by letter, or laid
    // out from the spawn points in the scene's order)
    private void BuildDominationPoints()
    {
        points.Clear();
        if (!IsDomination || InRange) return;

        ObjectiveMarker[] markers = FindObjectsByType<ObjectiveMarker>(FindObjectsSortMode.None);
        System.Array.Sort(markers, (a, b) => string.CompareOrdinal(a.label, b.label));
        foreach (ObjectiveMarker marker in markers)
        {
            if (points.Count >= DominationRules.MaxPoints) break;
            points.Add(new ControlPoint { position = marker.transform.position, radius = marker.radius });
        }

        if (points.Count == 0 && spawnPoints != null)
        {
            List<Vector3> spawns = new List<Vector3>();
            foreach (Transform t in spawnPoints) if (t != null) spawns.Add(t.position);
            int[] fallback = DominationRules.PickFromSpawns(spawns);
            bool line = DominationRules.FarthestPair(spawns, out int end0, out int end1);
            for (int i = 0; i < fallback.Length; i++)
            {
                // Clear floor near its stop on the line between the far spawns, or on the floor under a spawn point
                Vector3 at = spawns[fallback[i]];
                if (!(line && fallback.Length == DominationRules.MaxPoints && FindPointFloor(Vector3.Lerp(spawns[end0], spawns[end1], DominationRules.LineStops[i]), out at)))
                {
                    at = spawns[fallback[i]];
                    if (Physics.Raycast(at + Vector3.up, Vector3.down, out RaycastHit hit, 6f, PointFloorMask, QueryTriggerInteraction.Ignore)) at = hit.point;
                }
                points.Add(new ControlPoint { position = at, radius = DominationRules.DefaultRadius });
            }
        }
        if (points.Count < DominationRules.MaxPoints) Debug.LogWarning($"Domination: only {points.Count} capture point(s) on this map");

        for (int i = 0; i < points.Count; i++)
        {
            ControlPoint p = points[i];
            p.view = DominationPoint.Create(DominationRules.Letter(i), p.position, p.radius);
            points[i] = p;
        }
        CreatePointChips();
    }

    // Scenery only: no players, guns or hitboxes
    private static int PointFloorMask => Physics.DefaultRaycastLayers & ~((1 << Layers.Hitbox) | (1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun));
    private static readonly Collider[] pointOverlaps = new Collider[16];

    // A spot near 'near' with flat, open floor the size of a capture point and room to stand on it.
    // Only fixed scenery counts (not glass that can be shot out, bodies or anything that moves), so
    // every machine, including one joining mid-match, finds the same spot.
    // sameDeck: only floor at near's deck (near is a drone centre, the floor a metre lower), as on the Office
    private static bool FindPointFloor(Vector3 near, out Vector3 floor, bool sameDeck = false)
    {
        // Office's ceiling and roof slabs are wide enough to pass the flatness test.
        // Search from the spawn deck inside the building, below those slabs.
        bool office = sameDeck || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Office";
        float radius = DominationRules.DefaultRadius;
        foreach (Vector3 offset in DominationRules.SearchOffsets(3f, 5))
        {
            floor = near + offset;
            Vector3 from = floor + Vector3.up * (office ? 0.5f : 2.5f);
            if (Blocked(Physics.OverlapSphereNonAlloc(from, 0.3f, pointOverlaps, PointFloorMask, QueryTriggerInteraction.Ignore))) continue;
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 10f, PointFloorMask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.85f) continue;
            if (office && !CapObjectiveRules.SameDeck(near.y - 1f, hit.point.y)) continue;
            floor = hit.point;
            // Room for a drone over the middle, and floor at about the same height round the ring
            if (Blocked(Physics.OverlapCapsuleNonAlloc(floor + Vector3.up * 0.6f, floor + Vector3.up * 2f, 0.5f, pointOverlaps, PointFloorMask, QueryTriggerInteraction.Ignore))) continue;
            bool flat = true;
            for (int k = 0; k < 6 && flat; k++)
            {
                float angle = k * Mathf.PI / 3f;
                Vector3 edge = floor + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (radius * 0.75f);
                flat = !Blocked(Physics.OverlapSphereNonAlloc(edge + Vector3.up * 1.2f, 0.4f, pointOverlaps, PointFloorMask, QueryTriggerInteraction.Ignore))
                    && Physics.Raycast(edge + Vector3.up * 1.2f, Vector3.down, out RaycastHit under, 2f, PointFloorMask, QueryTriggerInteraction.Ignore)
                    && Mathf.Abs(under.point.y - floor.y) < 0.5f;
            }
            if (flat) return true;
        }
        floor = near;
        return false;
    }

    private static bool Blocked(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Collider hit = pointOverlaps[i];
            if (hit == null || hit.attachedRigidbody != null || hit.GetComponentInParent<OfficeGlass>() != null || hit.GetComponentInParent<Player>() != null) continue;
            return true;
        }
        return false;
    }

    private void DestroyDominationPoints()
    {
        foreach (ControlPoint p in points) if (p.view != null) Destroy(p.view.gameObject);
        points.Clear();
        DestroyDominationHud();
    }

    // Host only: a new match starts with every point neutral and no score
    private void ResetDomination()
    {
        for (int i = 0; i < DominationRules.MaxPoints; i++)
        {
            PointOwners.Set(i, 0);
            PointProgress.Set(i, 0);
            PointPresence.Set(i, 0);
        }
        TeamScores.Set(0, 0);
        TeamScores.Set(1, 0);
    }

    // Host only, from FixedUpdateNetwork: the capture moves CaptureStepsPerSecond times a second in
    // warmup, the countdown and the match (warmup captures are reset when the match starts)
    private TickTimer captureTimer;

    private void DominationCapture()
    {
        if (!IsDomination || points.Count == 0) return;
        if (State != GameState.Waiting && State != GameState.Starting && State != GameState.Playing) return;
        if (!captureTimer.ExpiredOrNotRunning(Runner)) return;
        captureTimer = TickTimer.CreateFromSeconds(Runner, 1f / DominationRules.CaptureStepsPerSecond);

        for (int i = 0; i < points.Count; i++)
        {
            CountOnPoint(i, out int blue, out int red);
            PointPresence.Set(i, DominationRules.Presence(blue, red) + 1);
            int previous = PointOwner(i);
            int progress = DominationRules.Step(PointProgress[i], blue, red, DominationRules.CaptureStepsPerSecond);
            int owner = DominationRules.Owner(previous, progress);
            PointProgress.Set(i, progress);
            if (owner == previous) continue;
            PointOwners.Set(i, owner + 1);
            if (owner >= 0 && State == GameState.Playing) CountCapture(i, owner);
            RPC_PointChanged(i, owner, previous);
        }
        if (State == GameState.Playing) CountZoneTime();
    }

    // Host only, once a second while the match is played: each owned point scores for its team
    private void ScoreDominationPoints()
    {
        if (!IsDomination || points.Count == 0) return;
        int[] owners = new int[points.Count];
        for (int i = 0; i < owners.Length; i++) owners[i] = PointOwner(i);
        for (int team = 0; team < 2; team++)
        {
            int add = DominationRules.ScorePerSecond(owners, team);
            if (add > 0)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    if (owners[i] != team) continue;
                    Player defender = null;
                    foreach (Player p in Player.All)
                        if (p != null && !p.IsDead && GetTeam(p.ActorId) == team && OnPoint(i, p.transform.position))
                        { defender = p; break; }
                    RememberObjectiveHighlight(HighlightKind.DominationHold, defender, points[i].position, team,
                        defender != null && add >= 2 && (HostTeamKills(team) + add) % 10 == 0 ? 42 : 0);
                    break;
                }
                TeamScores.Set(team, TeamScores[team] + add);
            }
        }
        ScoreCheck();
    }

    // Living drones of each team standing on a point
    private void CountOnPoint(int point, out int blue, out int red)
    {
        blue = red = 0;
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            if (!OnPoint(point, p.transform.position)) continue;
            int team = GetTeam(p.ActorId);
            if (team == 0) blue++;
            else if (team == 1) red++;
        }
    }

    // Host only (bots): whether 'position' is on a point this team should stay on while it fights: one
    // it doesn't fully hold yet, or one of its own with an enemy on it. centre: the point's middle.
    public bool PointToHold(int team, Vector3 position, out Vector3 centre, out float radius)
    {
        centre = position;
        radius = 0f;
        if (!IsDomination || team < 0) return false;
        for (int i = 0; i < points.Count; i++)
        {
            if (!OnPoint(i, position)) continue;
            int owner = PointOwner(i);
            int presence = PointPresenceOf(i);
            bool settled = owner == team && Mathf.Abs(PointProgress[i]) >= DominationRules.FullCapture;
            if (settled && (presence < 0 || presence == team)) return false;
            centre = points[i].position;
            radius = points[i].radius;
            return true;
        }
        return false;
    }

    public bool OnPoint(int point, Vector3 position)
    {
        if (point < 0 || point >= points.Count) return false;
        ControlPoint p = points[point];
        Vector3 d = position - p.position;
        if (d.y < -1.5f || d.y > 4f) return false;
        d.y = 0f;
        return d.sqrMagnitude <= p.radius * p.radius;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PointChanged(int point, int owner, int previous)
    {
        if (point < 0 || point >= points.Count) return;
        string letter = DominationRules.Letter(point);
        bool counts = state == GameState.Playing && !matchEnded;
        // Warmup captures are practice: no notes in the kill feed, no XP
        if (!counts) return;
        if (owner >= 0)
        {
            FeedbackUI.AddKillFeedNote($"<color={TeamHex(owner)}>{TeamNames[owner]}</color> CAPTURED {letter}");
            Player me = Player.Local;
            bool mine = me != null && !me.IsDead && GetTeam(LocalActor) == owner && OnPoint(point, me.transform.position);
            if (mine)
            {
                int xp = AwardXp(xpPerPointCapture, "POINT CAPTURED", showAwardPopup: false);
                GameSfx.Play2D(GameSfx.PointCaptured, 0.064f);
                FeedbackUI.Objective($"POINT {letter} CAPTURED", letter, $"+{xp} XP", TeamColors[owner]);
                TrackChallenge(ChallengeStat.PointsCaptured);
            }
            else if (owner == GetTeam(LocalActor)) GameSfx.Play2D(GameSfx.TeamCapture, 0.037f);
        }
        else if (previous >= 0)
        {
            int enemy = 1 - previous;
            FeedbackUI.AddKillFeedNote($"<color={TeamHex(enemy)}>{TeamNames[enemy]}</color> NEUTRALISED {letter}");
        }

        // My team lost one of its points: neutralised or taken straight over
        if (previous >= 0 && previous != owner && previous == GetTeam(LocalActor))
        {
            int enemy = 1 - previous;
            FeedbackUI.Objective($"POINT {letter} LOST", letter, owner >= 0 ? $"CAPTURED BY {TeamNames[enemy]}" : $"NEUTRALISED BY {TeamNames[enemy]}", TeamColors[enemy]);
            GameSfx.Play2D(GameSfx.PointLost, 0.076f);
        }
    }

    // When each point last warned that it's under attack, and whether it was then (local presentation)
    private float[] attackCueAt;
    private bool[] underAttack;
    private const float AttackCueInterval = 8f;

    // One of my team's points has an enemy on it (alone or contested): an alarm and a kill-feed note,
    // at most every AttackCueInterval seconds per point
    private void PointAttackCue(int point, int owner, int presence)
    {
        if (attackCueAt == null || attackCueAt.Length != points.Count)
        {
            attackCueAt = new float[points.Count];
            underAttack = new bool[points.Count];
            for (int i = 0; i < attackCueAt.Length; i++) attackCueAt[i] = -AttackCueInterval;
        }
        int myTeam = GetTeam(LocalActor);
        bool attacked = myTeam >= 0 && owner == myTeam && presence >= 0 && presence != myTeam;
        if (attacked && !underAttack[point] && state == GameState.Playing && !matchEnded && Time.time - attackCueAt[point] >= AttackCueInterval)
        {
            attackCueAt[point] = Time.time;
            GameSfx.Play2D(GameSfx.PointAttack, 0.032f);
            FeedbackUI.AddKillFeedNote($"POINT {DominationRules.Letter(point)} UNDER ATTACK");
        }
        underAttack[point] = attacked;
    }

    // Room the chips take under the score strip: FeedbackUI hangs the callouts, the countdown and the
    // XP popup below them instead of over them
    // (and Outbreak's boss panel and facility PA: CoopTopClearance)
    public static float TopHudClearance => Instance == null ? 0f
        : (Instance.pointChips != null ? Instance.pointChips.sizeDelta.y + 12f : 0f) + Instance.CoopTopClearance;

    // The A/B/C chips under the goal line
    private void CreatePointChips()
    {
        if (timer == null || points.Count == 0 || pointChips != null) return;
        Transform parent = timer.transform.parent;
        pointChips = UITheme.NewRect("Control Points", parent);
        const float chip = 40f, gap = 8f;
        float width = points.Count * chip + (points.Count - 1) * gap;
        UITheme.Place(pointChips, new Vector2(0.5f, 1f), new Vector2(0f, -(UITheme.ScoreStripHeight + 34f)), new Vector2(width, chip));
        chipFills = new Image[points.Count];
        chipBacks = new Image[points.Count];
        chipLetters = new Text[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            Image back = UITheme.NewImage(DominationRules.Letter(i), pointChips, UITheme.HudTrack, 4f);
            UITheme.Place(back.rectTransform, new Vector2(0f, 0.5f), new Vector2(chip / 2f + i * (chip + gap), 0f), new Vector2(chip, chip));
            Image fill = UITheme.NewImage("Progress", back.transform, Color.white, 2f);
            RectTransform f = fill.rectTransform;
            f.anchorMin = Vector2.zero;
            f.anchorMax = new Vector2(1f, 0f);
            f.pivot = new Vector2(0.5f, 0f);
            f.anchoredPosition = Vector2.zero;
            f.sizeDelta = new Vector2(0f, 5f);
            f.localScale = new Vector3(0f, 1f, 1f);
            Text letter = UITheme.CreateHudLabel(back.transform, "Letter", DominationRules.Letter(i), UITheme.HudCaptionSize + 6, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(letter, UITheme.FontRole.Data);
            UITheme.Place(letter.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 2f), new Vector2(chip, chip));
            chipBacks[i] = back;
            chipFills[i] = fill;
            chipLetters[i] = letter;
        }
    }

    // Everyone, every frame: rings, chips and HUD markers follow the networked owners, progress and
    // presence (progress eased between the host's steps by the rings)
    private void UpdateDomination()
    {
        if (points.Count == 0 || Object == null || !Object.IsValid) return;
        Player me = Player.Local;

        for (int i = 0; i < points.Count; i++)
        {
            int owner = PointOwner(i);
            DominationPoint view = points[i].view;
            int presence = PointPresenceOf(i);
            if (view != null) view.Show(owner, PointProgress[i], presence, Time.deltaTime);
            PointAttackCue(i, owner, presence);
            if (chipBacks == null || i >= chipBacks.Length) continue;

            bool here = me != null && !me.IsDead && OnPoint(i, me.transform.position);
            float shown = view != null ? view.DisplayedProgress : PointProgress[i];
            Color ownerColor = owner >= 0 ? TeamColors[owner] : UITheme.HudTrack;
            chipBacks[i].color = owner >= 0 ? new Color(ownerColor.r, ownerColor.g, ownerColor.b, 0.85f) : UITheme.HudTrack;
            chipLetters[i].color = here ? UITheme.HudAccent : UITheme.HudText;
            // The bar shows the side progress leans to, from the middle
            float fraction = Mathf.Clamp01(Mathf.Abs(shown) / DominationRules.FullCapture);
            chipFills[i].color = shown >= 0f ? TeamColors[0] : TeamColors[1];
            chipFills[i].rectTransform.localScale = new Vector3(owner >= 0 && fraction >= 0.999f ? 0f : fraction, 1f, 1f);
        }
        UpdateDominationHud();
    }

    // Host only (bots): where a bot on this team should go for the objective. Each point costs its
    // distance, less for one of the team's own points under attack, more for a point the team holds
    // safely or already has teammates at, and a little less for the point this bot leans to (by its
    // id), so the team spreads out over the points instead of all running at the nearest.
    public bool DominationGoal(int team, int actor, Vector3 from, out Vector3 goal, out float radius)
    {
        goal = from;
        radius = 0f;
        if (!IsDomination || points.Count == 0 || team < 0) return false;
        float best = float.MaxValue;
        int pick = 0;
        int leaning = Mathf.Abs(actor) % points.Count;
        for (int i = 0; i < points.Count; i++)
        {
            int owner = PointOwner(i);
            int presence = PointPresenceOf(i);
            bool attacked = owner == team && presence >= 0 && presence != team;
            float cost = Vector3.Distance(from, points[i].position);
            if (attacked) cost -= 30f;
            else if (owner == team) cost += 60f;
            cost += 20f * TeammatesNear(i, team, actor);
            if (i == leaning) cost -= 12f;
            if (cost < best) { best = cost; pick = i; }
        }
        goal = points[pick].position;
        radius = points[pick].radius;
        return true;
    }

    // Living teammates (not this bot) on or close to a point
    private int TeammatesNear(int point, int team, int actor)
    {
        int count = 0;
        float reach = points[point].radius * 2.5f;
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead || p.ActorId == actor) continue;
            if (GetTeam(p.ActorId) != team) continue;
            Vector3 d = p.transform.position - points[point].position;
            d.y = 0f;
            if (d.sqrMagnitude <= reach * reach) count++;
        }
        return count;
    }

    // Kept across a host migration (the carry is filled from what this client last saw)
    private int[] SaveDomination()
    {
        if (!IsDomination || Object == null || !Object.IsValid) return null;
        int[] saved = new int[DominationRules.MaxPoints * 2 + 2];
        for (int i = 0; i < DominationRules.MaxPoints; i++)
        {
            saved[i] = PointOwners[i];
            saved[DominationRules.MaxPoints + i] = PointProgress[i];
        }
        saved[DominationRules.MaxPoints * 2] = TeamScores[0];
        saved[DominationRules.MaxPoints * 2 + 1] = TeamScores[1];
        return saved;
    }

    private void RestoreDomination(int[] saved)
    {
        if (saved == null || saved.Length < DominationRules.MaxPoints * 2 + 2) return;
        for (int i = 0; i < DominationRules.MaxPoints; i++)
        {
            PointOwners.Set(i, saved[i]);
            PointProgress.Set(i, saved[DominationRules.MaxPoints + i]);
        }
        TeamScores.Set(0, saved[DominationRules.MaxPoints * 2]);
        TeamScores.Set(1, saved[DominationRules.MaxPoints * 2 + 1]);
    }
}
