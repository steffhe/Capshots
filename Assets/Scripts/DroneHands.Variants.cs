using UnityEngine;

// DroneHands' variations (HandVariants): notes which one each action plays as it begins, lets a hand with nothing
// to do fidget until the player does something, plays the lobby's and the awards' gestures, and lights the sparks
// round a snatched golden cap. Cosmetic only, and nothing here changes how long an action takes.
public partial class DroneHands
{
    private HandVariants.Reload reloadVariant;
    private HandVariants.Snatch snatchVariant;
    private HandVariants.Shove shoveVariant;
    private HandVariants.Miss missVariant;
    private HandVariants.Grenade grenadeVariant;
    private HandVariants.Switch switchVariant;
    // Last frame's progress of the reload, the grenade and the change of form: lower again means a new one
    private float lastReload = -1f, lastCook = -1f, lastSwitch = -1f;

    private int Actor => player != null ? player.ActorId : ReplayClock != null ? ReplayClock.Actor : -1;
    private GunSatelliteLayout.Form shownForm;

    // The tick an action ends on, from how far it has come (a replay), unless the weapon knows it exactly
    private int EndTick(int exact, float progress, float seconds)
    {
        if (exact != 0) return exact;
        float now = ReplayClock != null ? ReplayClock.FirstTick + ReplayClock.Time * 40f : Time.time * 40f;
        return Mathf.RoundToInt(now + (1f - progress) * seconds * 40f);
    }

    private int Variant(HandVariants.Kind kind, int tick) =>
        GameSettings.ReducedMotion ? 0 : HandVariants.For(kind, shownForm, Actor, tick, ReplayClock == null);

    private void PickVariants(float reload, float cooking)
    {
        if (reload >= 0f && (lastReload < 0f || reload < lastReload - 0.05f))
            reloadVariant = (HandVariants.Reload)Variant(HandVariants.Kind.Reload, EndTick(weapon != null ? weapon.ReloadEndTick : 0, reload,
                weapon != null ? weapon.CellSwapTime : ReplayClock != null ? ReplayClock.CellSwapTime : 1.5f));
        lastReload = reload;
        if (cooking >= 0f && (lastCook < 0f || cooking < lastCook - 0.05f))
            grenadeVariant = (HandVariants.Grenade)Variant(HandVariants.Kind.Grenade, EndTick(weapon != null ? weapon.CookEndTick : 0, cooking, PlasmaGrenadeRules.FreeFuse));
        lastCook = cooking;
        float change = morph != null ? morph.Progress : -1f;
        if (change >= 0f && (lastSwitch < 0f || change < lastSwitch - 0.05f))
            switchVariant = (HandVariants.Switch)Variant(HandVariants.Kind.Switch, EndTick(weapon != null ? weapon.MorphEndTick : 0, change, 0.35f));
        lastSwitch = change;
    }

    private void PickGrab(GrabKind kind, int hat, int tick)
    {
        if (kind == GrabKind.Snatch)
            snatchVariant = GameSettings.ReducedMotion ? HandVariants.Snatch.Flip : hat == Hats.GoldenCap ? HandVariants.Snatch.Golden
                : (HandVariants.Snatch)Variant(HandVariants.Kind.Snatch, tick);
        else if (kind == GrabKind.Shove) shoveVariant = (HandVariants.Shove)Variant(HandVariants.Kind.Shove, tick);
        else missVariant = (HandVariants.Miss)Variant(HandVariants.Kind.Miss, tick);
    }

    #region Idle

    private HandVariants.Idle idle;
    private float still, idleAt, nextIdle = 5f;

    // How far through an idle move the free hand is, or -1. Anything the player does ends it on the same frame.
    private float IdleProgress(bool busy, float time, float dt, float lastShot)
    {
        bool quiet = !busy && weapon != null && player != null && !unarmed && morph == null && !GameSettings.ReducedMotion && !AimingNow() &&
            (lastShot < 0f || time - lastShot > 2f) && player.IsGrounded && player.MoveSpeedRatio < 0.05f && !drawn[1].Simple;
        if (!quiet)
        {
            idle = HandVariants.Idle.None;
            still = 0f;
            return -1f;
        }
        if (still <= 0f) nextIdle = Random.Range(4f, 7f);
        still += dt;
        if (idle == HandVariants.Idle.None)
        {
            if (still < nextIdle) return -1f;
            idle = (HandVariants.Idle)(1 + ((int)lastIdle + Random.Range(0, HandVariants.Idles - 2)) % (HandVariants.Idles - 1));
            lastIdle = idle;
            idleAt = still;
        }
        float p = (still - idleAt) / HandMoves.IdleSeconds(idle);
        if (p < 1f) return p;
        idle = HandVariants.Idle.None;
        nextIdle = still + Random.Range(6f, 11f);
        return -1f;
    }

    private HandVariants.Idle lastIdle = HandVariants.Idle.Drum;

    // The near side of the gun's energy core
    private Vector3 CoreSide => slot + new Vector3(-GunDesign.CoreDiameter * 0.5f - 0.05f, GunDesign.CoreLength * 0.5f, 0f);

    #endregion

    #region Gestures

    // Set with CelebrateProgress: what is played, and which way it points or what it throws
    internal HandVariants.Gesture Gesture { get; set; }
    internal int GestureSeed { get; set; }
    // The drone's head, for a salute or a hand on the cap. Without one those are thumbs-ups.
    internal Transform GestureHead { get; set; }
    private float gestureStart = -1f;

    // In a match: nothing else for the hands to do. Anything else drops a gesture on the same frame.
    internal bool FreeToGesture => !unarmed && morph == null && !AimingNow() && GrabProgress() < 0f && player != null && !player.IsDead && !player.IsDowned
        && weapon != null && !weapon.Unarmed && weapon.ReloadProgress < 0f && weapon.CookProgress < 0f && weapon.ThrowProgress < 0f;
    private float gestureShot;
    private int gestureHealth;
    private bool OwnView => player != null && player.IsLocal;
    // In your own view, from the eye: low left, clear of the crosshair
    private static readonly Vector3 OwnGestureAt = new Vector3(-0.27f, -0.17f, 0.62f);

    // Plays one by itself, on the menus' clock
    internal void Perform(HandVariants.Gesture gesture, int seed, Transform head)
    {
        if (GameSettings.ReducedMotion || (player != null && !FreeToGesture)) return;
        gestureShot = weapon != null ? weapon.LastShotTime : -1f;
        gestureHealth = player != null ? player.Health : 0;
        Gesture = gesture;
        GestureSeed = seed;
        GestureHead = head;
        gestureStart = Time.unscaledTime;
    }

    internal bool Performing => gestureStart >= 0f;

    internal void StopGesture()
    {
        if (gestureStart < 0f) return;
        gestureStart = -1f;
        CelebrateProgress = -1f;
    }

    private void RunGesture()
    {
        if (gestureStart < 0f) return;
        if (player != null)
        {
            if (!FreeToGesture || weapon.LastShotTime != gestureShot || player.Health < gestureHealth)
            {
                StopGesture();
                return;
            }
            gestureHealth = player.Health;
        }
        float p = (Time.unscaledTime - gestureStart) / HandMoves.CelebrateTime;
        if (p < 1f) CelebrateProgress = p;
        else StopGesture();
    }

    private HandVariants.Gesture ShownGesture => GestureHead == null && !OwnView && (Gesture == HandVariants.Gesture.Salute || Gesture == HandVariants.Gesture.AdjustCap) ? HandVariants.Gesture.ThumbsUp : Gesture;

    private Vector3 GesturePlace(int i, float p)
    {
        // The gripping hand never leaves the gun
        if (i == 0) return localGrips[0];
        if (OwnView)
        {
            Transform mount = shownGun != null && shownGun.transform.parent != null ? shownGun.transform.parent : gunDesign;
            Vector3 show = gunDesign.InverseTransformPoint(mount.TransformPoint(EyeFromMount() + OwnGestureAt));
            return HandMoves.OwnGesturePlace(ShownGesture, p, localGrips[1], localGrips[0], show);
        }
        Vector3 head = Vector3.zero;
        float size = 0f;
        if (GestureHead != null)
        {
            head = gunDesign.InverseTransformPoint(GestureHead.position);
            size = GestureHead.lossyScale.x / Mathf.Max(0.0001f, Mathf.Abs(gunDesign.lossyScale.x));
        }
        return HandMoves.GesturePlace(ShownGesture, p, localGrips[1], localGrips[0], head, size);
    }

    #endregion

    #region The golden cap's sparks

    private const int Sparks = 7;
    private static readonly Color Gold = new Color(1f, 0.78f, 0.25f);
    private readonly Transform[] sparks = new Transform[Sparks];

    // Children of the cap in the hand, so they go when it goes
    private void LightSparks()
    {
        for (int i = 0; i < Sparks; i++)
        {
            Renderer spark = Part(heldCap, "Golden Spark", PrimitiveType.Cube, DroneBody.GlowMaterial, Vector3.zero, false);
            Paint(spark, Gold, Gold * 3.5f);
            sparks[i] = spark.transform;
        }
    }

    // Twinkling as they circle the cap and rise, each in its own time
    private void UpdateSparks(float p)
    {
        if (snatchVariant != HandVariants.Snatch.Golden || sparks[0] == null) return;
        for (int i = 0; i < Sparks; i++)
        {
            float t = p * 3.2f + i * 0.37f, life = Mathf.Repeat(t, 1f), angle = (i * 137.5f + t * 90f) * Mathf.Deg2Rad;
            sparks[i].localPosition = new Vector3(Mathf.Cos(angle) * (0.75f + 0.25f * life), life * 1.1f - 0.35f, Mathf.Sin(angle) * (0.75f + 0.25f * life));
            sparks[i].localRotation = Quaternion.Euler(45f, t * 220f, 45f);
            sparks[i].localScale = Vector3.one * (0.085f * Mathf.Sin(Mathf.PI * life) * HandMoves.Ease(HandMoves.SnatchHold, HandMoves.FlipStart, p));
        }
    }

    #endregion
}
