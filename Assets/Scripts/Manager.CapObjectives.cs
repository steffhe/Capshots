using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// PvP only. The host owns the objective state and scores. Views derive from replicated state,
// so joining in progress never requires replaying an RPC history.
public partial class Manager
{
    public bool IsGoldenCap => mode == MatchMode.GoldenCap;
    public bool IsCapHeist => mode == MatchMode.CapHeist;
    public bool IsObjectiveCapMode => IsGoldenCap || IsCapHeist;
    [Networked] private NetworkBool CapObjectivesReady { get; set; }
    [Networked, Capacity(2)] private NetworkArray<Vector3> ObjectiveHomes => default;
    [Networked, Capacity(2)] private NetworkArray<Vector3> ObjectivePositions => default;
    [Networked, Capacity(2)] private NetworkArray<int> ObjectiveCarriers => default;
    [Networked, Capacity(2)] private NetworkArray<int> ObjectiveReturnTicks => default;
    [Networked, Capacity(2)] private NetworkArray<int> HeistScores => default;
    private TickTimer goldenPointTimer;
    private TickTimer nextObjectiveSetup;
    private const byte TakenObjective = 0, DroppedObjective = 1, ReturnedObjective = 2, CapturedObjective = 3;
    private const int HeistCaptureXp = 100, HeistReturnXp = 25;
    private int objectiveDefenseKiller = -1, objectiveDefenseVictim = -1;
    private readonly CapPickup[] objectivePickups = new CapPickup[2];
    private readonly PlayerCap[] objectiveCarriedViews = new PlayerCap[2];
    private readonly Text[] objectiveMarkers = new Text[3];
    private readonly Vector3[] objectiveViewPositions = new Vector3[2];
    private readonly Color[] objectiveViewColors = new Color[2];
    private int ObjectiveCount => IsGoldenCap ? 1 : 2;

    private int HeistScore(int team) => Object != null && Object.IsValid && team >= 0 && team < 2 ? HeistScores[team] : 0;
    public bool IsGoldenCarrier(int actor) => IsGoldenCap && actor >= 0 && Object != null && Object.IsValid &&
        CapObjectivesReady && ObjectiveCarriers[0] == actor + 1;

    public bool IsCapObjectiveCarrier(int actor)
    {
        if (!IsObjectiveCapMode || actor < 0 || Object == null || !Object.IsValid || !CapObjectivesReady) return false;
        for (int i = 0; i < ObjectiveCount; i++) if (ObjectiveCarriers[i] == actor + 1) return true;
        return false;
    }

    private Player ObjectivePlayer(int encoded)
    {
        if (encoded <= 0) return null;
        foreach (Player p in Player.All)
            if (p != null && p.ActorId + 1 == encoded && !p.IsDead && !p.IsDowned) return p;
        return null;
    }

    private bool ObjectiveHome(int i) => ObjectiveCarriers[i] == 0 && ObjectiveReturnTicks[i] == 0;
    private Vector3 ObjectiveAt(int i)
    {
        Player carrier = ObjectivePlayer(ObjectiveCarriers[i]);
        return carrier != null ? carrier.transform.position : ObjectivePositions[i];
    }

    private bool TryObjectiveFloor(Vector3 near, out Vector3 floor)
    {
        if (FindPointFloor(near, out floor) && floor.y > killHeight + 2f)
        {
            floor += Vector3.up * 0.4f;
            return true;
        }
        if (Physics.Raycast(near + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 8f, Player.WorldMask, QueryTriggerInteraction.Ignore)
            && hit.normal.y > 0.85f && hit.point.y > killHeight + 2f)
        {
            floor = hit.point + Vector3.up * 0.4f;
            return true;
        }
        return false;
    }

    private bool InitializeCapObjectives()
    {
        var spawns = new List<Vector3>();
        if (spawnPoints != null)
            foreach (Transform spawn in spawnPoints)
                if (spawn != null && TryObjectiveFloor(spawn.position, out Vector3 floor)) spawns.Add(floor);
        if (spawns.Count == 0) return false;
        if (!DominationRules.FarthestPair(spawns, out int first, out int second))
        {
            if (IsCapHeist) return false;
            first = second = 0;
        }
        Vector3 a = spawns[first], b = spawns[second], middle = (a + b) * 0.5f;
        // Prefer authored A/B/C objective locations; otherwise use the existing map's spawn layout.
        foreach (ObjectiveMarker marker in FindObjectsByType<ObjectiveMarker>(FindObjectsSortMode.None))
        {
            if (!TryObjectiveFloor(marker.transform.position, out Vector3 floor)) continue;
            if (marker.label == "A") a = floor;
            else if (marker.label == "B") middle = floor;
            else if (marker.label == "C") b = floor;
        }
        if (IsGoldenCap)
        {
            if (!TryObjectiveFloor(middle, out Vector3 centre))
            {
                centre = a;
                foreach (Vector3 spawn in spawns)
                    if ((spawn - middle).sqrMagnitude < (centre - middle).sqrMagnitude) centre = spawn;
            }
            ObjectiveHomes.Set(0, centre);
        }
        else
        {
            ObjectiveHomes.Set(0, a);
            ObjectiveHomes.Set(1, b);
        }
        for (int i = 0; i < ObjectiveCount; i++) ReturnObjective(i);
        CapObjectivesReady = true;
        return true;
    }

    private void ReturnObjective(int i)
    {
        ObjectiveCarriers.Set(i, 0);
        ObjectivePositions.Set(i, ObjectiveHomes[i]);
        ObjectiveReturnTicks.Set(i, 0);
        if (IsGoldenCap) goldenPointTimer = TickTimer.None;
    }

    private void TakeObjective(int i, Player player)
    {
        ObjectiveCarriers.Set(i, player.ActorId + 1);
        ObjectivePositions.Set(i, player.transform.position);
        ObjectiveReturnTicks.Set(i, 0);
        if (IsGoldenCap) goldenPointTimer = TickTimer.CreateFromSeconds(Runner, 1f);
        RPC_ObjectiveEvent(i, TakenObjective, player.ActorId);
    }

    internal void ObjectiveCarrierKilled(PlayerRef victim, PlayerRef killer, string weapon, Vector3 ground)
    {
        if (!IsObjectiveCapMode || !HasStateAuthority || !CapObjectivesReady || State != GameState.Playing) return;
        for (int i = 0; i < ObjectiveCount; i++)
        {
            if (ObjectiveCarriers[i] != victim.PlayerId + 1) continue;
            if (killer.IsRealPlayer && killer != victim && AreEnemies(killer.PlayerId, victim.PlayerId))
            {
                objectiveDefenseKiller = killer.PlayerId;
                objectiveDefenseVictim = victim.PlayerId;
            }
            Player snatcher = IsGoldenCap && weapon == SnatchWeaponName && killer.IsRealPlayer && killer != victim
                ? ObjectivePlayer(killer.PlayerId + 1) : null;
            if (snatcher != null && !snatcher.IsProtected)
            {
                TakeObjective(i, snatcher);
                continue;
            }
            if (ground.y <= killHeight + 2f ||
                !Physics.Raycast(ground + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 2f, Player.WorldMask, QueryTriggerInteraction.Ignore))
            {
                ReturnObjective(i);
                continue;
            }
            ObjectiveCarriers.Set(i, 0);
            ObjectivePositions.Set(i, hit.point + Vector3.up * 0.4f);
            ObjectiveReturnTicks.Set(i, Runner.Tick.Raw + Mathf.CeilToInt(CapObjectiveRules.ReturnSeconds / Runner.DeltaTime));
            goldenPointTimer = TickTimer.None;
            RPC_ObjectiveEvent(i, DroppedObjective, victim.PlayerId);
        }
    }

    private bool ObjectiveReach(Player p, Vector3 at, float radius)
    {
        return (p.transform.position - at).sqrMagnitude <= radius * radius &&
            !Physics.Linecast(p.transform.position, at, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private void TickCapObjectives()
    {
        if (!IsObjectiveCapMode || InRange || State != GameState.Playing || !Runner.IsForward) return;
        if (!CapObjectivesReady)
        {
            if (!nextObjectiveSetup.ExpiredOrNotRunning(Runner)) return;
            nextObjectiveSetup = TickTimer.CreateFromSeconds(Runner, 1f);
            if (!InitializeCapObjectives()) return;
        }
        for (int i = 0; i < ObjectiveCount && State == GameState.Playing; i++)
        {
            int encoded = ObjectiveCarriers[i];
            if (encoded != 0)
            {
                Player carrier = ObjectivePlayer(encoded);
                // A dead body still present is processed by FinishDeath on the following tick.
                if (carrier == null)
                {
                    bool dying = false;
                    foreach (Player p in Player.All) if (p != null && p.ActorId + 1 == encoded && p.IsDead) { dying = true; break; }
                    if (!dying) ReturnObjective(i);
                    continue;
                }
                if (IsGoldenCap)
                {
                    if (goldenPointTimer.Expired(Runner))
                    {
                        RememberObjectiveHighlight(HighlightKind.GoldenHold, carrier, carrier.transform.position, -1);
                        ChangeStats(carrier.Owner, 1, 0);
                        goldenPointTimer = TickTimer.CreateFromSeconds(Runner, 1f);
                        ScoreCheck();
                    }
                }
                else
                {
                    int team = GetTeam(carrier.ActorId);
                    if (team < 0 || team == i) { ReturnObjective(i); continue; }
                    if (CapObjectiveRules.CanCapture(team, i, ObjectiveHome(team), ObjectiveReach(carrier, ObjectiveHomes[team], CapObjectiveRules.CaptureRadius)))
                    {
                        RememberObjectiveHighlight(HighlightKind.HeistCapture, carrier, ObjectiveHomes[team], team);
                        ChangeStats(carrier.Owner, 1, 0);
                        HeistScores.Set(team, HeistScores[team] + 1);
                        RPC_ObjectiveEvent(i, CapturedObjective, carrier.ActorId);
                        ReturnObjective(i);
                        ScoreCheck();
                    }
                }
                continue;
            }
            int deadline = ObjectiveReturnTicks[i];
            if (deadline != 0 && Runner.Tick.Raw >= deadline)
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, -1);
                continue;
            }
            Player best = null;
            float distance = float.MaxValue;
            foreach (Player p in Player.All)
            {
                if (p == null || p.IsDead || p.IsDowned || p.IsProtected || p.ActorId < 0) continue;
                int team = GetTeam(p.ActorId);
                if (!CapObjectiveRules.CanTake(i, team, IsGoldenCap, ObjectiveHome(i)) &&
                    !CapObjectiveRules.CanReturn(i, team, ObjectiveHome(i))) continue;
                if (!ObjectiveReach(p, ObjectivePositions[i], CapObjectiveRules.PickupRadius)) continue;
                float d = (p.transform.position - ObjectivePositions[i]).sqrMagnitude;
                if (d < distance || (d == distance && best != null && p.ActorId < best.ActorId))
                {
                    best = p;
                    distance = d;
                }
            }
            if (best == null) continue;
            if (IsCapHeist && GetTeam(best.ActorId) == i)
            {
                ReturnObjective(i);
                RPC_ObjectiveEvent(i, ReturnedObjective, best.ActorId);
            }
            else TakeObjective(i, best);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ObjectiveEvent(int index, byte action, int actor)
    {
        string name = actor >= 0 ? ChatUI.Escape(GetPlayerName(actor)) : "";
        string objective = ObjectiveName(index);
        string message = action == TakenObjective ? $"{name} TOOK THE {objective}"
            : action == DroppedObjective ? $"{objective} DROPPED"
            : action == CapturedObjective ? $"{name} CAPTURED THE {objective}"
            : actor >= 0 ? $"{name} RETURNED THE {objective}" : $"{objective} RETURNED HOME";
        FeedbackUI.AddKillFeedNote(message);
        if (actor != LocalActor) return;
        if (action == TakenObjective)
        {
            FeedbackUI.Pickup();
            FeedbackUI.Objective(IsGoldenCap ? "GOLDEN CAP ACQUIRED" : "ENEMY CAP STOLEN", "", IsGoldenCap ? "STAY ALIVE TO SCORE" : "RETURN TO YOUR BASE", ObjectiveColor(index));
        }
        else if (IsCapHeist && action == ReturnedObjective)
        {
            AwardXp(HeistReturnXp, "CAP RECOVERED", showAwardPopup: false);
            FeedbackUI.Objective("CAP RECOVERED", $"+{HeistReturnXp} XP", "YOUR CAP IS HOME", UITheme.HudAccent);
        }
        else if (action == CapturedObjective)
        {
            AwardXp(HeistCaptureXp, "CAP CAPTURED", showAwardPopup: false);
            FeedbackUI.Objective("CAP CAPTURED", "+1", $"TEAM SCORE  ·  +{HeistCaptureXp} XP", UITheme.HudAccent);
        }
    }

    private bool ConsumeObjectiveDefense(int killer, int victim)
    {
        bool stoppedCarrier = objectiveDefenseKiller == killer && objectiveDefenseVictim == victim;
        if (stoppedCarrier) objectiveDefenseKiller = objectiveDefenseVictim = -1;
        if (!IsDomination) return stoppedCarrier;
        int team = GetTeam(killer);
        if (team < 0) return stoppedCarrier;
        foreach (Player p in Player.All)
            if (p != null && p.ActorId == killer && !p.IsDead)
                for (int i = 0; i < points.Count; i++)
                    if (PointOwner(i) == team && OnPoint(i, p.transform.position)) return true;
        return stoppedCarrier;
    }

    // Bots use the same objectives as players, rather than a separate scoring system.
    public bool TryCapObjectiveGoal(Player player, out Vector3 goal)
    {
        goal = Vector3.zero;
        if (!IsObjectiveCapMode || !CapObjectivesReady || player == null || State != GameState.Playing) return false;
        if (IsGoldenCap)
        {
            if (IsGoldenCarrier(player.ActorId))
            {
                Player nearest = null;
                float distance = float.MaxValue;
                foreach (Player enemy in Player.All)
                {
                    if (enemy == null || enemy == player || enemy.IsDead) continue;
                    float d = (enemy.transform.position - player.transform.position).sqrMagnitude;
                    if (d < distance) { nearest = enemy; distance = d; }
                }
                if (nearest == null || spawnPoints == null) return false;
                float best = float.MinValue;
                foreach (Transform spawn in spawnPoints)
                {
                    if (spawn == null) continue;
                    float score = (spawn.position - nearest.transform.position).sqrMagnitude - 0.4f * (spawn.position - player.transform.position).sqrMagnitude;
                    if (score > best) { best = score; goal = spawn.position; }
                }
                return best > float.MinValue;
            }
            goal = ObjectiveAt(0);
            return true;
        }
        int team = GetTeam(player.ActorId);
        if (team < 0 || team > 1) return false;
        if (ObjectiveCarriers[1 - team] == player.ActorId + 1)
            goal = ObjectiveHome(team) ? ObjectiveHomes[team] : ObjectiveAt(team);
        else if (!ObjectiveHome(team)) goal = ObjectiveAt(team);
        else if (ObjectiveCarriers[1 - team] != 0)
        {
            Player carrier = ObjectivePlayer(ObjectiveCarriers[1 - team]);
            goal = carrier != null ? Vector3.Lerp(carrier.transform.position, ObjectiveHomes[team], 0.35f) : ObjectiveAt(1 - team);
        }
        else goal = ObjectiveAt(1 - team);
        return true;
    }

    private Color ObjectiveColor(int i) => IsGoldenCap ? new Color(1f, 0.76f, 0.24f) : TeamColors[i];
    private string ObjectiveName(int i) => IsGoldenCap ? "GOLDEN CAP" : TeamNames[i] + " CAP";

    private void UpdateCapObjectiveView()
    {
        if (!IsObjectiveCapMode || Object == null || !Object.IsValid || !CapObjectivesReady) return;
        for (int i = 0; i < ObjectiveCount; i++)
        {
            if (objectiveReplayActive)
            {
                if (objectivePickups[i] != null) objectivePickups[i].gameObject.SetActive(false);
                if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                continue;
            }
            if (objectivePickups[i] != null) objectivePickups[i].gameObject.SetActive(true);
            bool carried = ObjectiveCarriers[i] != 0;
            Color color = ObjectiveColor(i);
            if (carried)
            {
                if (objectivePickups[i] != null) Destroy(objectivePickups[i].gameObject);
                if (!IsCapHeist) continue; // the Golden Cap is worn on the carrier's actual head
                Player carrier = ObjectivePlayer(ObjectiveCarriers[i]);
                if (carrier == null || carrier == Player.Local)
                {
                    if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                    continue;
                }
                if (objectiveCarriedViews[i] == null)
                {
                    GameObject anchor = new GameObject("Carried team cap");
                    anchor.transform.SetParent(transform, false);
                    objectiveCarriedViews[i] = PlayerCap.Attach(anchor.transform, color, false, Hats.Cap);
                }
                PlayerCap view = objectiveCarriedViews[i];
                view.gameObject.SetActive(true);
                if (objectiveViewColors[i] != color)
                {
                    view.SetColor(color);
                    objectiveViewColors[i] = color;
                }
                view.transform.position = carrier.transform.position + Vector3.up * 2f;
                view.transform.rotation = Quaternion.Euler(0f, carrier.transform.eulerAngles.y, 0f);
            }
            else
            {
                if (objectiveCarriedViews[i] != null) objectiveCarriedViews[i].gameObject.SetActive(false);
                Vector3 at = ObjectivePositions[i];
                if (objectivePickups[i] == null || objectiveViewPositions[i] != at || objectiveViewColors[i] != color)
                {
                    if (objectivePickups[i] != null) Destroy(objectivePickups[i].gameObject);
                    objectivePickups[i] = CapPickup.Create(-100 - i, at, -1, IsGoldenCap ? Hats.GoldenCap : Hats.Cap, color, float.PositiveInfinity, false, at, stationary: true);
                    objectivePickups[i].transform.SetParent(transform, true);
                    objectiveViewPositions[i] = at;
                    objectiveViewColors[i] = color;
                }
            }
        }
        UpdateCapObjectiveMarkers();
    }

    private void UpdateCapObjectiveMarkers()
    {
        if (Hud == null || !Hud.activeInHierarchy) return;
        Player local = Player.Local;
        if (local == null || local.normalCam == null) return;
        RectTransform hud = (RectTransform)Hud.transform;
        int team = GetTeam(local.ActorId);
        bool returning = IsCapHeist && team >= 0 && team <= 1 && ObjectiveCarriers[1 - team] == local.ActorId + 1;
        for (int i = 0; i < ObjectiveCount + (IsCapHeist ? 1 : 0); i++)
        {
            if (objectiveMarkers[i] == null)
            {
                Text marker = UITheme.NewText("Cap objective", hud, 18, Color.white, TextAnchor.MiddleCenter);
                marker.raycastTarget = false;
                marker.rectTransform.anchorMin = marker.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                marker.rectTransform.sizeDelta = new Vector2(200f, 48f);
                Shadow shadow = marker.gameObject.AddComponent<Shadow>();
                shadow.effectColor = Color.black;
                shadow.effectDistance = new Vector2(1.5f, -1.5f);
                objectiveMarkers[i] = marker;
            }
            Text text = objectiveMarkers[i];
            bool baseMarker = i == ObjectiveCount;
            bool held = !baseMarker && ObjectiveCarriers[i] == local.ActorId + 1;
            text.gameObject.SetActive(!baseMarker || returning);
            if (baseMarker && !returning) continue;
            Vector3 at = baseMarker ? ObjectiveHomes[team] : ObjectiveAt(i);
            text.color = ObjectiveColor(baseMarker ? team : i);
            if (held)
            {
                text.text = IsGoldenCap ? "YOU HAVE THE GOLDEN CAP" : team >= 0 && team <= 1 && ObjectiveHome(team) ? "CAP STOLEN — RETURN TO BASE" : "CAP STOLEN — RECOVER YOUR CAP";
                text.rectTransform.anchoredPosition = new Vector2(0f, hud.rect.height * 0.25f);
                continue;
            }
            Vector3 v = local.normalCam.WorldToViewportPoint(at + Vector3.up * 1.8f);
            Vector2 dir = new Vector2(v.x - 0.5f, v.y - 0.5f);
            if (v.z <= 0f) dir = -dir;
            if (v.z <= 0f && dir.sqrMagnitude < 0.0001f) dir = Vector2.down;
            Vector2 half = new Vector2(Mathf.Max(20f, hud.rect.width * 0.5f - 105f), Mathf.Max(20f, hud.rect.height * 0.5f - 42f));
            Vector2 pos = new Vector2(dir.x * hud.rect.width, dir.y * hud.rect.height);
            if (v.z <= 0f || Mathf.Abs(pos.x) > half.x || Mathf.Abs(pos.y) > half.y)
                pos *= Mathf.Min(half.x / Mathf.Max(0.001f, Mathf.Abs(pos.x)), half.y / Mathf.Max(0.001f, Mathf.Abs(pos.y)));
            text.rectTransform.anchoredPosition = pos;
            string label = baseMarker ? "RETURN TO BASE" : ObjectiveName(i) + (ObjectiveCarriers[i] != 0 ? " · CARRIED" : ObjectiveHome(i) ? "" : " · DROPPED " + Mathf.Max(0, Mathf.CeilToInt((ObjectiveReturnTicks[i] - Runner.Tick.Raw) * Runner.DeltaTime)) + "s");
            text.text = label + "\n" + Mathf.RoundToInt(Vector3.Distance(local.transform.position, at)) + " m";
        }
    }
}
