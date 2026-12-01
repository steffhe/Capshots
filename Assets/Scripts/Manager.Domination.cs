using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// Domination (team mode): three capture points, A, B and C. Standing on a point with nobody from the
// other team on it captures it (DominationRules: 5 s from neutral, 10 s to flip, faster with more
// drones); each owned point earns its team a point a second. First team to DominationRules.ScoreToWin,
// or the most when the time runs out, wins. Kills still count on the scoreboard but don't score.
//
// The points come from the map's ObjectiveMarkers (Test Site 07 places A, B and C), or are picked
// from its spawn points. The host runs the capture once a second (TimerStep) into networked arrays;
// every client draws its own rings (DominationPoint) and the A/B/C chips under the score strip.
public partial class Manager
{
    public int xpPerPointCapture = 75;

    public bool IsDomination => mode == MatchMode.Domination;

    // Owner + 1 (0 = neutral, so a fresh array starts with every point neutral)
    [Networked, Capacity(DominationRules.MaxPoints)] private NetworkArray<int> PointOwners => default;
    // -FullCapture (team 1) .. +FullCapture (team 0)
    [Networked, Capacity(DominationRules.MaxPoints)] private NetworkArray<int> PointProgress => default;
    [Networked, Capacity(2)] private NetworkArray<int> TeamScores => default;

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
    private readonly int[] shownChip = { int.MinValue, int.MinValue, int.MinValue };

    public int PointOwner(int point) => Object != null && Object.IsValid && point < DominationRules.MaxPoints ? PointOwners[point] - 1 : DominationRules.Neutral;
    private int DominationScore(int team) => Object != null && Object.IsValid && team >= 0 && team < 2 ? TeamScores[team] : 0;

    // Everyone, in Spawned: the points, the same on every machine (markers sorted by letter, or the
    // spawn points in the scene's order)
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
            foreach (int index in DominationRules.PickFromSpawns(spawns))
            {
                // On the floor under the spawn point
                Vector3 at = spawns[index];
                if (Physics.Raycast(at + Vector3.up, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers & ~(1 << Layers.Hitbox), QueryTriggerInteraction.Ignore)) at = hit.point;
                points.Add(new ControlPoint { position = at, radius = DominationRules.DefaultRadius });
            }
        }

        for (int i = 0; i < points.Count; i++)
        {
            ControlPoint p = points[i];
            p.view = DominationPoint.Create(DominationRules.Letter(i), p.position, p.radius);
            points[i] = p;
        }
        CreatePointChips();
    }

    private void DestroyDominationPoints()
    {
        foreach (ControlPoint p in points) if (p.view != null) Destroy(p.view.gameObject);
        points.Clear();
    }

    // Host only: a new match starts with every point neutral and no score
    private void ResetDomination()
    {
        for (int i = 0; i < DominationRules.MaxPoints; i++)
        {
            PointOwners.Set(i, 0);
            PointProgress.Set(i, 0);
        }
        TeamScores.Set(0, 0);
        TeamScores.Set(1, 0);
    }

    // Host only, once a second while the match is played: capture progress, then the score
    private void DominationStep()
    {
        if (!IsDomination || points.Count == 0) return;

        for (int i = 0; i < points.Count; i++)
        {
            CountOnPoint(i, out int blue, out int red);
            int previous = PointOwner(i);
            int progress = DominationRules.Step(PointProgress[i], blue, red);
            int owner = DominationRules.Owner(previous, progress);
            PointProgress.Set(i, progress);
            if (owner == previous) continue;
            PointOwners.Set(i, owner + 1);
            RPC_PointChanged(i, owner, previous);
        }

        int[] owners = new int[points.Count];
        for (int i = 0; i < owners.Length; i++) owners[i] = PointOwner(i);
        for (int team = 0; team < 2; team++)
        {
            int add = DominationRules.ScorePerSecond(owners, team);
            if (add > 0) TeamScores.Set(team, TeamScores[team] + add);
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
        if (owner >= 0)
        {
            FeedbackUI.AddKillFeedNote($"<color={TeamHex(owner)}>{TeamNames[owner]}</color> CAPTURED {letter}");
            Player me = Player.Local;
            bool mine = me != null && !me.IsDead && GetTeam(LocalActor) == owner && OnPoint(point, me.transform.position);
            if (mine && counts)
            {
                AwardXp(xpPerPointCapture, "POINT CAPTURED", showAwardPopup: false);
                FeedbackUI.Pickup();
                FeedbackUI.Objective($"POINT {letter} CAPTURED", letter, $"+{xpPerPointCapture} XP", TeamColors[owner]);
                TrackChallenge(ChallengeStat.PointsCaptured);
            }
        }
        else if (previous >= 0)
        {
            int enemy = 1 - previous;
            FeedbackUI.AddKillFeedNote($"<color={TeamHex(enemy)}>{TeamNames[enemy]}</color> NEUTRALISED {letter}");
        }
    }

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

    // Everyone, every frame: chips and rings follow the networked owners and progress (only redrawn on a change)
    private void UpdateDomination()
    {
        if (points.Count == 0 || Object == null || !Object.IsValid) return;
        Player me = Player.Local;
        bool showChips = state != GameState.Waiting;
        if (pointChips != null && pointChips.gameObject.activeSelf != showChips) pointChips.gameObject.SetActive(showChips);

        for (int i = 0; i < points.Count; i++)
        {
            int owner = PointOwner(i);
            int progress = PointProgress[i];
            bool here = me != null && !me.IsDead && OnPoint(i, me.transform.position);
            int key = (owner + 1) * 1000 + (progress + 500) + (here ? 100000 : 0) + (GameSettings.Colourblind ? 1000000 : 0);
            if (points[i].view != null) points[i].view.Show(owner, progress, Time.deltaTime);
            if (chipBacks == null || i >= chipBacks.Length || shownChip[i] == key) continue;
            shownChip[i] = key;

            Color ownerColor = owner >= 0 ? TeamColors[owner] : UITheme.HudTrack;
            chipBacks[i].color = owner >= 0 ? new Color(ownerColor.r, ownerColor.g, ownerColor.b, 0.85f) : UITheme.HudTrack;
            chipLetters[i].color = here ? UITheme.HudAccent : UITheme.HudText;
            // The bar shows the side progress leans to, from the middle
            float fraction = Mathf.Abs(progress) / (float)DominationRules.FullCapture;
            chipFills[i].color = progress >= 0 ? TeamColors[0] : TeamColors[1];
            chipFills[i].rectTransform.localScale = new Vector3(owner >= 0 && fraction >= 1f ? 0f : fraction, 1f, 1f);
        }
    }

    // Host only (bots): where a bot on this team should go for the objective. Points it doesn't own
    // come first (nearest), then, now and then, one of its own to hold.
    public bool DominationGoal(int team, Vector3 from, out Vector3 goal, out float radius)
    {
        goal = from;
        radius = 0f;
        if (!IsDomination || points.Count == 0 || team < 0) return false;
        float best = float.MaxValue;
        int pick = -1;
        for (int i = 0; i < points.Count; i++)
        {
            if (PointOwner(i) == team) continue;
            float d = Vector3.Distance(from, points[i].position);
            if (d < best) { best = d; pick = i; }
        }
        if (pick < 0) pick = Random.Range(0, points.Count);
        goal = points[pick].position;
        radius = points[pick].radius;
        return true;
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
