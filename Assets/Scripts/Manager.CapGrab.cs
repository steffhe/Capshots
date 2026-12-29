using System.Collections.Generic;
using Fusion;
using UnityEngine;

// A lethal capshot knocks the victim's hat into the lane as a pickup; a cap snatched from behind
// (Weapon.Snatch) goes straight to the snatcher and scores at once (PlayerKilled, RPC_KillFeed). Whoever reaches it first
// takes it: an enemy cap scores a point, your
// own cap back denies it to them. Caps vanish after a while. The score is kept in the scoreboard's
// kills (shown as CAPS), so the win checks, sorting and awards work unchanged.
//
// Every client shows its own copy of each cap; the host decides who gets it. The cap that wins the match
// gets a short golden flourish on every client (WinningCapFlourish): a burst, a rising column and a chord.
public partial class Manager
{
    public const float CapLifetime = 15f;
    public int xpPerCap = 50;
    public int xpPerDeny = 25;
    private const int AirCatchXp = 25, CapAssistXp = 25;
    private readonly Dictionary<int, PlayerRef> capShooters = new Dictionary<int, PlayerRef>();
    private readonly Dictionary<int, KillReplayClip> capReplays = new Dictionary<int, KillReplayClip>();
    private readonly Dictionary<int, (float time, int count)> capRuns = new Dictionary<int, (float, int)>();
    // Kill feed weapon names of the grabs (Weapon.Snatch): a cap taken from behind, and a shove that killed
    public const string SnatchWeaponName = "SNATCH";
    public const string ShoveWeaponName = "SHOVE";

    public bool IsCapGrab => mode == MatchMode.CapGrab || mode == MatchMode.TeamCapGrab;
    // What the score counts, for the HUD, scoreboard and results
    public string ScoreWord => IsGoldenCap ? "SECONDS" : IsCapHeist ? "CAPTURES" : IsCapGrab ? "CAPS" : IsDomination ? "POINTS" : "KILLS";
    // What a player's own score counts (Domination scores teams; players still count kills)
    public string PlayerScoreWord => IsDomination ? "KILLS" : ScoreWord;

    // AUTO target of Cap Grab and Team Deathmatch (picked in the create tab or lobby settings): the host settles
    // it from everyone in the match, players and bots (CapObjectiveRules.AutoTargetFor), until play starts; then it stays.
    [Networked] private int SettledTarget { get; set; }
    private bool autoTarget;

    // Host, every tick
    private void SettleTarget()
    {
        if (!autoTarget) return;
        bool locked = (State == GameState.Playing || State == GameState.Ending) && SettledTarget > 0;
        if (!locked)
        {
            int target = CapObjectiveRules.AutoTargetFor((int)mode, Stats.Count);
            if (SettledTarget != target) SettledTarget = target;
        }
        killcount = SettledTarget;
    }

    // Everyone, every frame: the host's settled target
    private void FollowTarget()
    {
        if (autoTarget && Object != null && Object.IsValid && SettledTarget > 0) killcount = SettledTarget;
    }

    private readonly Dictionary<int, CapPickup> caps = new Dictionary<int, CapPickup>();
    // Host only: when each cap vanishes
    private readonly Dictionary<int, float> capExpiry = new Dictionary<int, float>();
    private int capCounter;

    // Host only: whether a player dying here drops their cap (Cap Grab, the match not over, and not
    // fallen off the map, where nobody could reach it)
    public bool CapDrops(Vector3 position, bool headshot, bool lessonCap)
    {
        return HasStateAuthority && headshot && ((lessonCap && NeedsTutorialPickup) ||
            (IsCapGrab && State != GameState.Ending && position.y >= killHeight + 2f));
    }

    // Called for deaths that passed CapDrops, after spawning the hatless ragdoll.
    public Vector3 DropCap(Vector3 position, int ownerActor, Vector3 head, Vector3 shotDirection, bool lessonCap, PlayerRef shooter, out int id, int replayDeathTick = int.MinValue)
    {
        id = 0;
        if (!HasStateAuthority) return position;
        position = CapLanding(position, shotDirection, head - Vector3.up * Player.HeadHeight);
        id = ++capCounter;
        if (!lessonCap && State == GameState.Playing && shooter.IsRealPlayer) capShooters[id] = shooter;
        // The time on the ground starts when the cap lands; aerial catches are allowed after CatchDelay.
        capExpiry[id] = lessonCap ? float.PositiveInfinity : Runner.SimulationTime + CapLifetime + CapPickup.FlightTime;
        RecordReplayPickup(id, ownerActor, GetPlayerHat(ownerActor), position, head,
            lessonCap ? float.PositiveInfinity : CapLifetime, false, ownerActor, replayDeathTick == int.MinValue ? Runner.Tick.Raw : replayDeathTick);
        RPC_SpawnCap(id, position, ownerActor, (byte)GetPlayerHat(ownerActor), head);
        return position;
    }

    internal void RememberCapReplay(int id, KillReplayClip replay)
    {
        if (id > 0 && replay != null && capExpiry.ContainsKey(id) && State == GameState.Playing) capReplays[id] = replay;
    }

    private int NextCapRun(int actor)
    {
        float now = Runner.SimulationTime;
        capRuns.TryGetValue(actor, out var previous);
        int count = CapFlight.NextRun(previous.count, now - previous.time);
        capRuns[actor] = (now, count);
        return count;
    }

    private void ClearCapRewards()
    {
        capShooters.Clear();
        balanceDrops.Clear();
        capReplays.Clear();
        capRuns.Clear();
    }

    // Host physics only. A narrow capsule covers both endpoints and pane edges in one query.
    // Live glass colliders stay solid until shattered. Replay panes have no physical presence.
    private static bool ClearCapPath(Vector3 from, Vector3 to)
    {
        return !Physics.CheckCapsule(from, to, 0.06f, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    private static Vector3 CapLanding(Vector3 ground, Vector3 shotDirection, Vector3 origin)
    {
        // GroundPosition prefers ground layers and can look through a solid desk or ledge.
        if (!ClearCapPath(origin, ground))
        {
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit support, 50f, Player.WorldMask, QueryTriggerInteraction.Ignore))
                return origin;
            ground = support.point + Vector3.up * 0.4f;
            if (!ClearCapPath(origin, ground)) return origin;
        }

        Vector3 flat = new Vector3(shotDirection.x, 0f, shotDirection.z);
        if (flat.sqrMagnitude < 0.001f) return ground;
        flat.Normalize();
        const float distance = 1.6f;
        Vector3 from = ground + Vector3.up;
        if (Physics.SphereCast(from, 0.2f, flat, out _, distance, Player.WorldMask, QueryTriggerInteraction.Ignore)) return ground;
        Vector3 above = from + flat * distance;
        if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 3f, Player.WorldMask, QueryTriggerInteraction.Ignore)) return ground;
        Vector3 landing = hit.point + Vector3.up * 0.4f;
        // The high sweep alone can clear a low divider or end inside a shelf.
        if (hit.normal.y < 0.7f || Mathf.Abs(landing.y - ground.y) > 0.5f ||
            !ClearCapPath(ground, landing) || !ClearCapPath(above, landing)) return ground;
        return landing;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_SpawnCap(int id, Vector3 position, int ownerActor, byte hat, Vector3 from)
    {
        if (caps.ContainsKey(id)) return;
        // Yours (or, in teams, a teammate's): one to get back before the other side does
        bool ours = ownerActor == LocalActor || SameTeam(ownerActor, LocalActor);
        CapPickup cap = CapPickup.Acquire(id, position, ownerActor, hat, PlayerCap.ColorFor(ownerActor), InRange ? float.PositiveInfinity : CapLifetime, ours, from, allowPool: ownerActor != LocalActor);
        caps[id] = cap;
        // Your own cap shot off: the death camera watches the cap fly instead of the head
        if (ownerActor == LocalActor) DeathCam.Follow(cap.Pivot);
    }

    // Host only, every tick: the first living player on a cap takes it, on the ground or in the air
    private void CheckCaps()
    {
        if (capExpiry.Count == 0 || !Runner.IsForward || State == GameState.Ending) return;
        float now = Runner.SimulationTime;
        List<int> done = null;

        foreach (KeyValuePair<int, float> entry in capExpiry)
        {
            int id = entry.Key;
            if (now >= entry.Value || !caps.TryGetValue(id, out CapPickup cap) || cap == null)
            {
                FinishReplayPickup(id, Runner.Tick.Raw, KillReplayClip.PickupExpired);
                if (done == null) done = new List<int>();
                done.Add(id);
                continue;
            }
            // Use host simulation time, rather than a rendered transform or frame clock.
            float elapsed = now - (entry.Value - CapLifetime - CapPickup.FlightTime);
            if (float.IsInfinity(entry.Value)) elapsed = cap.VisualFlightElapsed;
            if (elapsed < CapPickup.CatchDelay) continue;
            bool aerial = elapsed < CapPickup.FlightTime;
            Vector3 at = cap.PickupPointAt(elapsed);
            Player taker = null;
            float best = float.PositiveInfinity;
            foreach (Player p in Player.All)
            {
                if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
                float distance = (p.transform.position - at).sqrMagnitude;
                if (distance > CapPickup.PickupRadius * CapPickup.PickupRadius) continue;
                if (!CapFlight.PreferCollector(distance, p.ActorId, best, taker != null ? taker.ActorId : int.MaxValue)) continue;
                if (!ClearCapPath(p.transform.position, at)) continue;
                taker = p;
                best = distance;
            }
            if (taker == null) continue;
            bool denied = taker.ActorId == cap.OwnerActor || SameTeam(taker.ActorId, cap.OwnerActor);
            FinishReplayPickup(id, Runner.Tick.Raw, KillReplayClip.PickupCollected |
                (aerial ? KillReplayClip.PickupAerial : KillReplayClip.PickupGround) | (denied ? KillReplayClip.PickupDenied : 0));
            bool counts = State == GameState.Playing && !InRange;
            int assist = -1, run = 0;
            if (counts && !denied)
            {
                run = NextCapRun(taker.ActorId);
                RememberObjectiveHighlight(HighlightKind.CapCollection, taker, at, IsTeamMode ? GetTeam(taker.ActorId) : -1,
                    run >= 2 ? 38 + Mathf.Min(run, 5) * 10 : aerial ? 35 : 0, preferredPickup: id);
                ChangeStats(taker.Owner, 1, 0);
                if (capShooters.TryGetValue(id, out PlayerRef shooter) && Stats.TryGet(shooter, out _) &&
                    CapFlight.AssistEligible(shooter.PlayerId, taker.ActorId, cap.OwnerActor, !IsTeamMode || SameTeam(shooter.PlayerId, taker.ActorId)))
                    assist = shooter.PlayerId;
            }
            if (counts && RecordsWeaponBalance && balanceDrops.TryGetValue(id, out var balance))
            {
                if (denied) balance.denied++;
                else
                {
                    balance.scored++;
                    if (capShooters.TryGetValue(id, out var source) && source == taker.Owner) balance.own++;
                }
            }
            if (counts && denied) CountModeStat(taker.Owner, ModeStat.Denies);
            if (done == null) done = new List<int>();
            done.Add(id);
            bool winning = counts && !denied && HasKillLimit && (IsTeamMode ? HostTeamKills(GetTeam(taker.ActorId)) >= killcount :
                Stats.TryGet(taker.Owner, out PlayerStats score) && score.Kills >= killcount);
            RPC_CapTaken(id, taker.ActorId, cap.OwnerActor, denied, counts, aerial, assist, run, winning, at);
            if (InRange && !freeRange && rangeStep == RangeStep.CollectCap && !denied && taker.IsLocal) RangeCapCollected();
            if (counts && !denied)
            {
                // A winning pickup should replay the shot which actually created that cap, not an unrelated later kill.
                if (winning && capReplays.TryGetValue(id, out KillReplayClip decisive)) lastKillReplay = decisive;
                ScoreCheck();
                if (State == GameState.Ending) break;
            }
        }

        if (done != null) foreach (int id in done)
        {
            capExpiry.Remove(id);
            capShooters.Remove(id);
            balanceDrops.Remove(id);
            capReplays.Remove(id);
            RemoveCap(id);
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_CapTaken(int id, int takerActor, int ownerActor, NetworkBool denied, NetworkBool counts, NetworkBool aerial, int assist, int run,
        NetworkBool winning, Vector3 at)
    {
        if (caps.TryGetValue(id, out CapPickup cap) && cap != null) cap.Collected(denied, aerial);
        caps.Remove(id);
        if (winning) WinningCapFlourish(at);

        int me = LocalActor;
        // The host supplies the scoring flag so the match-winning pickup still pays its XP.
        // The cap's owner looks crestfallen (now if they're back in play, else when they respawn);
        // whoever grabbed it is pleased
        if (!denied && takerActor != ownerActor)
        {
            bool shown = false;
            foreach (Player p in Player.All)
            {
                if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
                if (p.ActorId == ownerActor)
                {
                    p.LoseCap();
                    shown = true;
                }
                else if (p.ActorId == takerActor) p.CapAcquired(aerial);
            }
            if (!shown && !matchEnded) capLostPending.Add(ownerActor);
        }
        if (denied)
            foreach (Player p in Player.All)
                if (p != null && p.Object != null && p.Object.IsValid && !p.IsDead && p.ActorId == takerActor)
                    p.CapAcquired(false);
        if (takerActor == me)
        {
            // In FFA a credited assistant is another competitor. In teams this is a handoff.
            bool steal = counts && !IsTeamMode && assist >= 0;
            FeedbackUI.CapPickupSound(denied, aerial, run, steal);
            if (!counts) ShowMessage(denied ? "CAP BACK" : "CAP GRABBED", PopupQueue.Kind.Minor);
            else if (denied)
            {
                int xp = AwardXp(xpPerDeny, "DENIED", showAwardPopup: false);
                FeedbackUI.Objective(aerial ? "AIR DENIAL" : "CAP DENIED", $"+{xp} XP",
                    ownerActor == me ? "YOUR CAP SAVED" : "TEAM CAP SAVED", UITheme.Shield, UITheme.ShieldIcon);
            }
            else
            {
                int xp = xpPerCap + (aerial ? AirCatchXp : 0);
                xp = AwardXp(xp, "CAP GRABBED", showAwardPopup: false);
                FeedbackUI.CapScore(IsTeamMode, aerial, steal, run, xp);
                TrackChallenge(ChallengeStat.CapsGrabbed);
            }
        }
        else if (counts && assist == me)
        {
            FeedbackUI.Assist("CAP ASSIST", AwardXp(CapAssistXp, "CAP ASSIST", showAwardPopup: false));
        }
        else if (ownerActor == me && !denied && counts)
        {
            FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(takerActor))} GRABBED YOUR CAP");
            GameSfx.Play2D(GameSfx.CapLost, 0.058f);
        }
        else if (denied && counts && takerActor != ownerActor && ownerActor == me)
        {
            FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(takerActor))} SAVED YOUR CAP");
            GameSfx.Play2D(GameSfx.CapSaved, 0.038f);
        }
    }

    // Everyone: the match-winning cap's flourish where it was taken. Local visuals only.
    private void WinningCapFlourish(Vector3 at)
    {
        CapshotBurst.Spawn(at, Vector3.up * 3f, UITheme.Capshot);
        GameSfx.Play2D(GameSfx.WinningCap, 0.06f);
        StartCoroutine(WinningCapColumn(at));
    }

    // A golden column shooting up from the pickup and fading over about a second
    private System.Collections.IEnumerator WinningCapColumn(Vector3 at)
    {
        const float Rise = 0.25f, Hold = 1.1f;
        BeaconPillar column = BeaconPillar.Create(null, at + Vector3.down * 0.6f, 14f, 0.35f, new Color(1f, 0.82f, 0.31f, 0.9f), 1.6f);
        float start = Time.unscaledTime;
        while (column != null)
        {
            float t = Time.unscaledTime - start;
            if (t >= Hold) break;
            column.SetRise(Mathf.Clamp01(t / Rise));
            column.SetColor(new Color(1f, 0.82f, 0.31f, 0.9f), 1.6f * (1f - Mathf.InverseLerp(Rise, Hold, t)));
            yield return null;
        }
        if (column != null) Destroy(column.gameObject);
    }

    // Players whose cap was grabbed while they were down: they look crestfallen when they respawn
    private readonly HashSet<int> capLostPending = new HashSet<int>();

    // A new body: whether it should start crestfallen (its cap was grabbed while it was down)
    public bool TakeCapLost(int actor) => capLostPending.Remove(actor);

    // Everyone's own game, from the kill feed: a cap snatched from behind (scores at once in Cap Grab)
    private void CapSnatched(int killer, int victim, bool counts)
    {
        int me = LocalActor;
        bool scores = counts && IsCapGrab;
        if (killer == me)
        {
            if (!scores) { FeedbackUI.Pickup(); return; }
            FeedbackUI.CapPickupSound(false, false, 0, steal: true);
            int xp = AwardXp(xpPerCap, "CAP SNATCHED", showAwardPopup: false);
            FeedbackUI.Objective("CAP SNATCHED", "+1", $"{(IsTeamMode ? "TEAM SCORE" : "SCORE")}  ·  +{xp} XP", UITheme.HudAccent, UITheme.ObjectiveCapIcon);
            TrackChallenge(ChallengeStat.CapsGrabbed);
        }
        else if (victim == me && scores)
        {
            FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(killer))} SNATCHED YOUR CAP");
            GameSfx.Play2D(GameSfx.CapLost, 0.058f);
        }
    }

    // In a team mode, whether both are known to be on the same team
    private bool SameTeam(int actorA, int actorB)
    {
        if (!IsTeamMode) return false;
        int a = GetTeam(actorA), b = GetTeam(actorB);
        return a >= 0 && a == b;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ClearWarmupCaps()
    {
        foreach (CapPickup cap in caps.Values)
            if (cap != null) cap.Release();
        caps.Clear();
    }

    internal void ForgetCapVisual(int id, CapPickup cap)
    {
        if (caps.TryGetValue(id,out CapPickup current) && current == cap) caps.Remove(id);
    }

    private void RemoveCap(int id)
    {
        if (caps.TryGetValue(id, out CapPickup cap) && cap != null) cap.Release();
        caps.Remove(id);
    }

    // Host only (bots): the nearest cap on the ground within reach, theirs or anyone's
    public bool NearestCap(Vector3 from, float maxDistance, out Vector3 position, int actor = -1)
    {
        position = from;
        float best = maxDistance;
        bool found = false;
        foreach (KeyValuePair<int, CapPickup> entry in caps)
        {
            if (entry.Value == null) continue;
            float d = Vector3.Distance(from, entry.Value.BasePosition);
            if (d >= maxDistance) continue;
            // Enemy caps score; nearby friendly caps can still be worth recovering.
            bool friendly = actor == entry.Value.OwnerActor || SameTeam(actor, entry.Value.OwnerActor);
            float priority = d + (friendly ? 3f : 0f);
            if (found && priority >= best) continue;
            best = priority;
            position = entry.Value.BasePosition;
            found = true;
        }
        return found;
    }
}
