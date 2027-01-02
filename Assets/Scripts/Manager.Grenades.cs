using System.Collections.Generic;
using UnityEngine;
using Fusion;

// Plasma grenades. The host flies each one, decides who it sticks to and deals the blast; every client
// shows its own copy (PlasmaGrenade) and the host corrects it when it bounces, sticks or goes off.
// They're not network objects, so nothing needs to be registered as a prefab.
// A grenade is named by the thrower's body (its network id) and how many that body has thrown, so the
// thrower's own early copy and the host's messages about it can be matched up.
public partial class Manager
{
    public const string PlasmaWeaponName = "PLASMA";

    // Host only: one grenade in the air or stuck to someone
    internal class LiveGrenade
    {
        public long key;
        public int body, number, replayId;
        public PlayerRef owner;
        public int ownerActor;
        public Vector3 position, velocity;
        public float fuse;
        public Player stuckTo;
        public InfectedDrone infectedStuckTo;
        public Vector3 stuckOffset;
        public bool wasStuck;
        public KillReplayClip.History shooterHistory;
        public KillReplayClip.Pose releasePose;
        private readonly Vector3[] path = new Vector3[KillReplayClip.HighlightWindowTicks + 1];
        private int firstTick, lastTick;
        private bool recorded;
        public int? stickTick, dropTick;
        public float stickFuse;

        public void CopyStickInterval(KillReplayClip clip, int killTick)
        {
            if (!stickTick.HasValue) return;
            int origin = killTick - KillReplayClip.HighlightWindowTicks;
            clip.SetStickInterval(stickTick.Value - origin, (dropTick ?? (killTick + 1)) - origin, stickFuse);
        }

        public void Record(int tick)
        {
            if (!recorded) firstTick = tick;
            recorded = true;
            lastTick = tick;
            path[(int)((uint)tick % (uint)path.Length)] = position;
        }

        public Vector3[] Flight()
        {
            if (!recorded) return System.Array.Empty<Vector3>();
            int count = Mathf.Min(lastTick - firstTick + 1, path.Length);
            var result = new Vector3[count];
            for (int i = 0; i < count; i++)
                result[i] = path[(int)((uint)(lastTick - count + 1 + i) % (uint)path.Length)];
            return result;
        }
    }

    private readonly List<LiveGrenade> liveGrenades = new List<LiveGrenade>();
    // Every client's copies, by key
    private readonly Dictionary<long, PlasmaGrenade> grenadeVisuals = new Dictionary<long, PlasmaGrenade>();

    #region Host

    // Host only: a player threw a grenade with 'fuse' seconds left (less than the full fuse if they
    // cooked it), or dropped it by dying with it in the hand (no velocity)
    public void ThrowGrenade(PlayerRef owner, int ownerActor, int body, int number, Vector3 origin, Vector3 velocity, float fuse, Player shooter = null)
    {
        if (!HasStateAuthority) return;
        fuse = Mathf.Max(0f, fuse);
        var grenade = new LiveGrenade
        {
            key = PlasmaGrenade.MakeKey(body, number),
            body = body,
            number = number,
            owner = owner,
            ownerActor = ownerActor,
            position = origin,
            velocity = velocity,
            fuse = fuse,
            shooterHistory = !IsCoop && shooter != null ? shooter.ReplayHistory : null,
            releasePose = shooter != null && shooter.Object != null && shooter.Object.IsValid ? shooter.ReplayPose :
                new KillReplayClip.Pose { Eye = origin, Position = origin, GunForm = -1 },
        };
        grenade.replayId = ++nextReplayGrenade;
        grenade.Record(Runner.Tick.Raw);
        RecordReplayGrenade(grenade);
        liveGrenades.Add(grenade);
        RPC_GrenadeThrown(body, number, ownerActor, origin, velocity, fuse);
    }

    private void RecordReplayGrenade(LiveGrenade g)
    {
        if (g.replayId <= 0) return;
        RecordReplayFx(KillReplayClip.FxGrenade, g.ownerActor, g.position,
            new Vector3(g.replayId, g.fuse, g.stickTick.HasValue && !g.wasStuck ? 1f : 0f), Runner.Tick.Raw);
    }

    // Host only: a player held a grenade for its whole fuse. It goes off in their hand, as if stuck
    // to them.
    public void GrenadeOffInHand(Player holder, int body, int number, Vector3 position)
    {
        if (!HasStateAuthority || holder == null) return;
        Detonate(new LiveGrenade
        {
            key = PlasmaGrenade.MakeKey(body, number),
            body = body,
            number = number,
            owner = holder.Owner,
            ownerActor = holder.ActorId,
            position = position,
            stuckTo = holder,
            shooterHistory = !IsCoop ? holder.ReplayHistory : null,
            releasePose = holder.ReplayPose,
        });
    }

    // Host only (bots): the live grenade most dangerous to 'body': one stuck to it (onBody), or else
    // the nearest within the blast's reach (plus a margin)
    public bool GrenadeThreat(Player body, out Vector3 position, out bool onBody)
    {
        position = Vector3.zero;
        onBody = false;
        if (body == null) return false;
        float best = PlasmaGrenadeRules.BlastRadius + 1.5f;
        bool found = false;
        Vector3 at = body.transform.position;
        foreach (LiveGrenade g in liveGrenades)
        {
            if (g.stuckTo == body)
            {
                position = g.position;
                onBody = true;
                return true;
            }
            float d = Vector3.Distance(at, g.position);
            if (d >= best) continue;
            best = d;
            position = g.position;
            found = true;
        }
        return found;
    }

    // Host only, every tick: flies, sticks and sets off every grenade
    private void UpdateGrenades()
    {
        if (liveGrenades.Count == 0) return;
        float dt = Runner.DeltaTime;

        for (int i = liveGrenades.Count - 1; i >= 0; i--)
        {
            LiveGrenade g = liveGrenades[i];
            g.fuse -= dt;

            if (g.stickTick.HasValue && !g.wasStuck)
            {
                if (g.infectedStuckTo != null && !g.infectedStuckTo.IsDead)
                {
                    g.position = g.infectedStuckTo.transform.TransformPoint(g.stuckOffset);
                }
                else if (g.stuckTo == null || g.stuckTo.Object == null || !g.stuckTo.Object.IsValid || g.stuckTo.IsDead)
                {
                    // Whoever it was stuck to died first: it drops where it was
                    g.stuckTo = null;
                    g.infectedStuckTo = null;
                    g.wasStuck = true;
                    g.dropTick = Runner.Tick.Raw;
                    g.velocity = Vector3.zero;
                }
                else g.position = g.stuckTo.transform.TransformPoint(g.stuckOffset);
            }
            else
            {
                Vector3 from = g.position;
                float impact = PlasmaGrenade.Step(ref g.position, ref g.velocity, dt);

                if (!g.wasStuck && FindStickTarget(g, from, g.position, out Player target, out Vector3 point))
                {
                    g.stuckTo = target;
                    g.position = point;
                    g.stuckOffset = target.transform.InverseTransformPoint(point);
                    g.velocity = Vector3.zero;
                    g.fuse = PlasmaGrenadeRules.FuseAfterSticking(g.fuse);
                    g.stickTick = Runner.Tick.Raw;
                    g.stickFuse = g.fuse;
                    RecordAwardEvent(g.owner, AwardEvent.Stick);
                    RPC_GrenadeStuck(g.body, g.number, g.ownerActor, target.ActorId, g.stuckOffset, g.fuse);
                }
                else if (!g.wasStuck && IsCoop && FindInfectedStickTarget(from, g.position, out InfectedDrone infected, out Vector3 contact))
                {
                    g.infectedStuckTo = infected;
                    g.position = contact;
                    g.stuckOffset = infected.transform.InverseTransformPoint(contact);
                    g.velocity = Vector3.zero;
                    g.fuse = PlasmaGrenadeRules.FuseAfterSticking(g.fuse);
                    g.stickTick = Runner.Tick.Raw;
                    g.stickFuse = g.fuse;
                    RPC_GrenadeStuckInfected(g.body, g.number, infected.Object.Id, g.stuckOffset, g.fuse);
                }
                // Only real bounces are sent; sliding along the floor plays out the same everywhere
                else if (impact >= PlasmaGrenadeRules.MinBounceSpeed)
                {
                    RPC_GrenadeBounced(g.body, g.number, g.position, g.velocity);
                }

                if (g.position.y < killHeight)
                {
                    RecordReplayFx(KillReplayClip.FxGrenadeGone, g.ownerActor, g.position,
                        new Vector3(g.replayId, 0f, 0f), Runner.Tick.Raw);
                    liveGrenades.RemoveAt(i);
                    RPC_GrenadeGone(g.body, g.number);
                    continue;
                }
            }

            g.Record(Runner.Tick.Raw);
            if (Runner.Tick.Raw % 4 == 0) RecordReplayGrenade(g);
            if (g.fuse <= 0f)
            {
                liveGrenades.RemoveAt(i);
                Detonate(g);
            }
        }
    }

    // The first enemy the grenade touched on its way from 'from' to 'to'. It passes through its
    // thrower, teammates, dead players and anyone still spawn protected.
    private bool FindStickTarget(LiveGrenade g, Vector3 from, Vector3 to, out Player target, out Vector3 point)
    {
        target = null;
        point = to;
        float best = float.MaxValue;
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead || p.IsProtected) continue;
            if (!AreEnemies(g.ownerActor, p.ActorId)) continue;

            p.BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius);
            if (!PlasmaGrenadeRules.TouchesCapsule(from, to, bottom, top, radius, out Vector3 stick)) continue;

            float distance = (stick - from).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            target = p;
            point = stick;
        }
        return target != null;
    }

    // Host only: the blast. Whoever it's stuck to dies; everyone else nearby, in the open, takes
    // damage by distance. Teammates are safe, the thrower isn't.
    private void Detonate(LiveGrenade g)
    {
        Vector3 center = g.position;
        if (g.replayId <= 0) g.replayId = ++nextReplayGrenade;
        RecordReplayFx(KillReplayClip.FxBlast, g.ownerActor, center, new Vector3(g.replayId, 0f, 0f), Runner.Tick.Raw);
        RPC_GrenadeExploded(g.body, g.number, g.ownerActor, center);
        OfficeGlass.Blast(center, PlasmaGrenadeRules.BlastRadius * 0.6f);

        Player thrower = Player.FindPlayer(g.owner);
        // Bodies are removed as they die, so go through a copy
        blastTargets.Clear();
        blastTargets.AddRange(Player.All);
        foreach (Player p in blastTargets)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            bool stuck = p == g.stuckTo;
            if (!stuck && p.ActorId != g.ownerActor && !AreEnemies(g.ownerActor, p.ActorId)) continue;

            p.BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius);
            PlasmaGrenadeRules.SegmentDistance(center, center, bottom, top, out _, out Vector3 nearest);
            float distance = Mathf.Max(0f, Vector3.Distance(center, nearest) - radius);

            int damage = stuck ? PlasmaGrenadeRules.StuckDamage : PlasmaGrenadeRules.BlastDamage(distance);
            if (damage <= 0) continue;
            // Walls shield you (glass doesn't: it shatters)
            if (!stuck && Physics.Linecast(center, nearest, PlasmaGrenade.WorldMask & ~(1 << Layers.Glass), QueryTriggerInteraction.Ignore)) continue;

            // Thrown up and away from the blast
            Vector3 away = nearest - center;
            away.y = Mathf.Max(away.y, 0f);
            Vector3 direction = (away.normalized + Vector3.up * 0.6f).normalized;
            Vector3 hitOffset = stuck ? center - p.transform.position : default;

            bool wasProtected = p.IsProtected;
            // The victim's damage marker points at the blast, not the thrower (and shows for your own grenade)
            bool killed = p.TakeDamageReported(damage, g.owner, PlasmaWeaponName, false, direction, hitOffset,
                center, null, null, null, out int applied, out _, g);
            if (applied > 0 && !wasProtected && thrower != null && thrower != p && !thrower.IsBot)
            {
                Weapon weapon = thrower.GetComponent<Weapon>();
                if (weapon != null) weapon.ConfirmHit(killed);
            }
        }
        blastTargets.Clear();
        if (IsCoop) BlastInfected(g, thrower);
    }
    private static readonly List<Player> blastTargets = new List<Player>();

    private bool FindInfectedStickTarget(Vector3 from, Vector3 to, out InfectedDrone target, out Vector3 point)
    {
        target = null;
        point = to;
        float nearest = float.MaxValue;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            Vector3 bottom = enemy.transform.position + Vector3.up * 0.4f;
            Vector3 top = enemy.transform.position + Vector3.up * 1.6f;
            if (!PlasmaGrenadeRules.TouchesCapsule(from, to, bottom, top, 0.4f, out Vector3 contact)) continue;
            float distance = (contact - from).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            target = enemy;
            point = contact;
        }
        return target != null;
    }

    private void BlastInfected(LiveGrenade grenade, Player thrower)
    {
        // TakeDamage despawns killed enemies and removes them from the live collection.
        var enemies = new List<InfectedDrone>(InfectedDrone.All);
        foreach (InfectedDrone enemy in enemies)
        {
            if (enemy == null || enemy.IsDead) continue;
            Vector3 center = enemy.transform.position + Vector3.up;
            float distance = Mathf.Max(0f, Vector3.Distance(grenade.position, center) - 0.6f);
            bool stuck = enemy == grenade.infectedStuckTo;
            int damage = stuck ? PlasmaGrenadeRules.StuckDamage : PlasmaGrenadeRules.BlastDamage(distance);
            if (damage <= 0 || (!stuck && Physics.Linecast(grenade.position, center, PlasmaGrenade.WorldMask & ~(1 << Layers.Glass), QueryTriggerInteraction.Ignore))) continue;
            IDamageTarget target = enemy;
            bool killed = target.TakeDamage(damage, grenade.owner, PlasmaWeaponName, false,
                (center - grenade.position).normalized, Vector3.up, grenade.position);
            if (thrower != null) thrower.GetComponent<Weapon>().ConfirmHit(killed);
        }
    }

    #endregion

    #region Everyone

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeStuckInfected(int body, int number, NetworkId enemy, Vector3 offset, float fuse)
    {
        PlasmaGrenade visual = GrenadeVisual(body, number);
        if (visual == null) return;
        Runner.TryFindObject(enemy, out NetworkObject target);
        visual.StickTo(target != null ? target.transform : null, offset, fuse);
    }

    private static DroneHands ThrowingHand(int body)
    {
        foreach (Player p in Player.All)
            if (p != null && p.Object != null && p.Object.IsValid && (int)p.Object.Id.Raw == body) return p.IsDead ? null : p.Hands;
        return null;
    }

    // The thrower's own game: shows the grenade straight away instead of waiting for the host
    public void PredictGrenade(int body, int number, int ownerActor, Vector3 origin, Vector3 velocity, float fuse)
    {
        if (Runner == null) return;
        long key = PlasmaGrenade.MakeKey(body, number);
        if (grenadeVisuals.TryGetValue(key,out PlasmaGrenade existing) && existing != null && existing.Key == key && existing.gameObject.activeSelf) return;
        grenadeVisuals[key] = PlasmaGrenade.Create(key, ownerActor, origin, velocity, Runner.DeltaTime, fuse);
        grenadeVisuals[key].LeaveHand(ThrowingHand(body));
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeThrown(int body, int number, int ownerActor, Vector3 origin, Vector3 velocity, float fuse)
    {
        long key = PlasmaGrenade.MakeKey(body, number);
        // The thrower already has its own copy, a little ahead of the host's: leave it be
        if (grenadeVisuals.TryGetValue(key, out PlasmaGrenade existing) && existing != null && existing.Key == key && existing.gameObject.activeSelf) return;
        grenadeVisuals[key] = PlasmaGrenade.Create(key, ownerActor, origin, velocity, Runner.DeltaTime, fuse);
        grenadeVisuals[key].LeaveHand(ThrowingHand(body));
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeBounced(int body, int number, Vector3 position, Vector3 velocity)
    {
        PlasmaGrenade grenade = GrenadeVisual(body, number);
        if (grenade != null) grenade.Correct(position, velocity);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeStuck(int body, int number, int ownerActor, int victimActor, Vector3 offset, float fuse)
    {
        Player victim = null;
        foreach (Player p in Player.All)
        {
            if (p != null && p.ActorId == victimActor) { victim = p; break; }
        }

        PlasmaGrenade grenade = GrenadeVisual(body, number);
        if (grenade != null) grenade.StickTo(victim != null ? victim.transform : null, offset, fuse);

        int me = LocalActor;
        if (victimActor == me)
        {
            if (Player.Local == null || fuse <= 0f) return;
            stuckUntil = Time.time + fuse;
            ShowMessage(StuckWarning);
        }
        else if (ownerActor == me) ShowMessage("STUCK!");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeExploded(int body, int number, int ownerActor, Vector3 position)
    {
        long key = PlasmaGrenade.MakeKey(body, number);
        PlasmaGrenade grenade = GrenadeVisual(body, number);
        grenadeVisuals.Remove(key);
        if (grenade != null) grenade.Explode(position);
        // Never thrown (it went off in the hand), or never seen flying (joined just now, or a lost
        // message): still see and hear the blast
        else
        {
            PlasmaBlast.Spawn(position, PlasmaGrenade.GlowColor(ownerActor));
            ShotEffects.Blast(position, PlasmaGrenade.GlowColor(ownerActor));
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_GrenadeGone(int body, int number)
    {
        long key = PlasmaGrenade.MakeKey(body, number);
        PlasmaGrenade grenade = GrenadeVisual(body, number);
        grenadeVisuals.Remove(key);
        if (grenade != null) grenade.Release();
    }

    internal void ForgetGrenadeVisual(long key, PlasmaGrenade visual)
    {
        if (grenadeVisuals.TryGetValue(key,out PlasmaGrenade existing) && existing == visual)
            grenadeVisuals.Remove(key);
    }

    private PlasmaGrenade GrenadeVisual(int body, int number)
    {
        long key = PlasmaGrenade.MakeKey(body, number);
        if (grenadeVisuals.TryGetValue(key, out PlasmaGrenade grenade) && grenade != null && grenade.Key == key && grenade.gameObject.activeSelf) return grenade;
        grenadeVisuals.Remove(key);
        return null;
    }

    #endregion
}
