using UnityEngine;

// What the floating hands do with their fingers: the pose for each moment of the actions DroneHands plays, from
// the same progress numbers that move the hands. No clocks of its own, no scene access. Cosmetic only.
// Poses are in the tracked hand point's space, which is turned like the gun: +z out of the muzzle, +y up.
// The grip hand is a right hand, the support (free) hand a left one.
public static class HandMoves
{
    // The reload, as fractions of the reload time. The spent cell comes out with the first sound (0),
    // the fresh one goes in with the second (0.55), and the hand taps the gun with the ready chirp (0.9).
    public const float ReachSlot = 0.16f, PulledOut = 0.36f, Flick = 0.42f, Fetched = 0.48f,
        Inserted = 0.58f, Back = 0.78f, Tap = 0.9f;
    // The snatch, as fractions of its time: at the cap, cap held out, the flip, and back to the gun
    public const float SnatchOut = 0.09f, SnatchHold = 0.25f, FlipStart = 0.32f, FlipEnd = 0.72f, SnatchBack = 0.8f;
    // A shove or a miss, as fractions of its time: the arm's furthest point
    public const float ShoveOut = 0.2f, MissOut = 0.3f;

    public static float Ease(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    #region Fingers

    public static readonly HandPose Fist = HandShape.Fist;
    public static readonly HandPose Open = new HandPose(0.08f, 0.1f, 0.75f, 0.1f, 0.1f);
    public static readonly HandPose Flat = new HandPose(0.02f, 0f, 0.35f, 0.15f, 0f);
    public static readonly HandPose Fan = new HandPose(-0.05f, -0.05f, 1.15f, -0.1f, 0f);
    public static readonly HandPose Loose = new HandPose(0.4f, 0.35f, 0.3f, 0.45f, 0.25f, 0f, 0.08f);
    public static readonly HandPose Pinched = new HandPose(0.6f, 0.34f, 0f, 0.86f, 0.24f, 0f, 0.1f);
    // Round the gun's handle or foregrip, and along the underside of a long gun
    private static readonly HandPose wrapped = new HandPose(0.5f, 0.6f, 0.05f, 1f, 0.08f, 0f, 0.06f, 1.04f);
    private static readonly HandPose under = new HandPose(0.36f, 0.42f, 0.2f, 0.25f, 0.85f, 0f, 0.06f);
    private static readonly HandPose cellWide = new HandPose(0.3f, 0.42f, 0.25f, 0.45f, 0.35f);
    private static readonly HandPose cellHeld = new HandPose(0.55f, 0.5f, 0.1f, 0.78f, 0.35f, 0f, 0.05f);
    private static readonly HandPose cradle = new HandPose(0.18f, 0.36f, 0.75f, 0.32f, 0.3f, 0f, 0.04f);
    private static readonly HandPose cupped = new HandPose(0.22f, 0.24f, 0.9f, 0.15f, 0.2f, 0f, 0.04f);

    #endregion

    // A turn from where the palm faces and the fingers point
    public static Quaternion Facing(Vector3 palm, Vector3 fingers) => Quaternion.LookRotation(fingers, -palm);

    #region On the gun

    // How far behind the side of a handle the palm sits (degrees): fingers wrap the front, the thumb the back
    private const float WrapBehind = 36f;

    // Resting on the gun: where GunDesign has the handle, foregrip or underside of this form. tracked is the
    // hand's point in the gun's design space.
    public static HandPose Ready(GunSatelliteLayout.Form form, bool support, Vector3 tracked)
    {
        if (!support) return Wrap(GunDesign.Find(form, "Grip"), 0.038f, false, tracked);
        switch (form)
        {
            case GunSatelliteLayout.Form.Orbit:
                return Wrap(GunDesign.Find(form, "Foregrip"), -0.012f, true, tracked);
            case GunSatelliteLayout.Form.Fan:
            {
                GunDesign.Part pump = GunDesign.Find(form, "Foregrip");
                return Under(pump.position.y - pump.size.y * 0.5f, pump.position.z - 0.06f, tracked);
            }
            case GunSatelliteLayout.Form.Rail:
            {
                GunDesign.Part receiver = GunDesign.Find(form, "Receiver Front");
                return Under(receiver.position.y - receiver.size.y * 0.5f, tracked.z, tracked);
            }
            default:
                return Cup(GunDesign.Find(form, "Grip"), tracked);
        }
    }

    // For a gun without this design: a relaxed hold where the orb used to be
    public static HandPose Plain(bool support) => support
        ? Loose.At(Facing(Vector3.up, new Vector3(0.6f, 0f, 1f)), Vector3.zero)
        : wrapped.At(Facing(Vector3.left, Vector3.forward), Vector3.zero);

    private static HandPose Wrap(GunDesign.Part handle, float up, bool left, Vector3 tracked)
    {
        float side = left ? -1f : 1f, a = WrapBehind * Mathf.Deg2Rad;
        Quaternion rake = Quaternion.Euler(handle.rotation);
        Vector3 palm = new Vector3(-side * Mathf.Cos(a), 0f, Mathf.Sin(a)), fingers = new Vector3(side * Mathf.Sin(a), 0f, Mathf.Cos(a));
        float reach = handle.size.x * 0.5f + 0.014f * HandRig.Scale;
        Vector3 at = handle.position + rake * (Vector3.up * up - palm * reach - fingers * ((left ? 0.014f : 0.034f) * HandRig.Scale));
        HandPose pose = wrapped.At(rake * Facing(palm, fingers), at - tracked);
        // The trigger finger lies straighter, along the guard
        if (!left) pose.first = -0.16f;
        return pose;
    }

    // The pistol's free hand: over the grip hand's fingers from the left, low on the handle
    private static HandPose Cup(GunDesign.Part handle, Vector3 tracked)
    {
        Quaternion rake = Quaternion.Euler(handle.rotation);
        Vector3 palm = new Vector3(0.94f, 0.3f, 0.1f).normalized, fingers = new Vector3(-0.1f, 0.15f, 1f);
        Vector3 at = handle.position + rake * new Vector3(-handle.size.x * 0.5f - 0.014f * HandRig.Scale, 0.0f, 0.03f);
        HandPose pose = new HandPose(0.48f, 0.5f, 0.1f, 0.2f, 0.3f, 0f, 0.05f);
        return pose.At(rake * Facing(palm, fingers), at - tracked);
    }

    // Palm up under a long gun, fingers up its far side and the thumb up the near one
    private static HandPose Under(float bottom, float z, Vector3 tracked)
    {
        Vector3 at = new Vector3(GunDesign.X - 0.022f * HandRig.Scale, bottom - 0.018f * HandRig.Scale, z);
        return under.At(Facing(new Vector3(0.18f, 1f, 0f), new Vector3(0.55f, -0.1f, 0.85f)), at - tracked);
    }

    // A relaxed hand flexes now and then: 0 most of the time
    public static float Flex(float time)
    {
        const float every = 7f, takes = 1.1f;
        float t = Mathf.Repeat(time, every);
        return t < takes ? Mathf.Sin(Mathf.PI * t / takes) * Mathf.Sin(Mathf.PI * t / takes) : 0f;
    }

    // Loosened by this much (0 to 1), still in place
    public static HandPose Loosen(HandPose pose, float amount)
    {
        pose.knuckle -= 0.3f * amount;
        pose.tip -= 0.22f * amount;
        pose.spread += 0.35f * amount;
        pose.oppose -= 0.25f * amount;
        return pose;
    }

    // Empty fists, backs up, knuckles towards the target and a little inwards
    public static HandPose Bare(bool left) =>
        Fist.At(Facing(new Vector3(left ? 0.45f : -0.45f, -1f, 0f), new Vector3(left ? 0.12f : -0.12f, 0f, 1f)), Vector3.zero);

    #endregion

    #region Reload

    // Under the cell, fingers reaching round its right side
    private static readonly Quaternion underCell = Facing(Vector3.up, new Vector3(1f, 0f, 0.25f));

    // The free hand through a cell swap. It carries the cell standing on its palm (DroneHands.UpdateCell).
    public static HandPose Reload(float p, in HandPose ready)
    {
        HandPose open = Open.At(underCell, Vector3.zero), wide = cellWide.At(underCell, Vector3.zero), held = cellHeld.At(underCell, Vector3.zero);
        // Turned over to the left as it lets the spent cell go
        HandPose flung = Fan.At(Facing(new Vector3(-0.6f, 1f, 0.1f), new Vector3(1f, 0.6f, 0.25f)), Vector3.zero);
        HandPose push = Flat.At(underCell, Vector3.zero);
        // Palm down on top of the gun
        HandPose tap = Flat.At(Facing(Vector3.down, new Vector3(0.5f, 0f, 1f)), Vector3.down * (HandRig.Size * 0.5f + 0.004f));

        if (p < ReachSlot * 0.7f) return HandPose.Lerp(ready, open, Ease(0f, ReachSlot * 0.6f, p));
        if (p < PulledOut) return p < ReachSlot ? HandPose.Lerp(open, wide, Ease(ReachSlot * 0.7f, ReachSlot, p))
            : HandPose.Lerp(wide, held, Ease(ReachSlot, ReachSlot + 0.07f, p));
        if (p < Flick) return held;
        const float away = Flick + 0.02f;
        if (p < away) return HandPose.Lerp(held, flung, Ease(Flick, away, p));
        if (p < Fetched) return HandPose.Lerp(flung, open, Ease(away, Fetched, p));
        if (p < Inserted - 0.045f) return HandPose.Lerp(open, held, Ease(Fetched, Fetched + 0.025f, p));
        if (p < Inserted) return HandPose.Lerp(held, wide, Ease(Inserted - 0.045f, Inserted - 0.015f, p));
        if (p < Inserted + 0.04f) return HandPose.Lerp(wide, push, Ease(Inserted, Inserted + 0.03f, p));
        if (p < Back) return HandPose.Lerp(push, ready, Ease(Inserted + 0.04f, Back, p));
        if (p < Tap) return HandPose.Lerp(ready, tap, Ease(Back, Tap - 0.02f, p));
        return HandPose.Lerp(tap, ready, Ease(Tap + 0.01f, 1f, p));
    }

    // Whether the fingers are round a cell
    public static bool HoldsCell(float p) => (p >= ReachSlot && p < Flick) || (p >= Fetched + 0.025f && p < Inserted);

    #endregion

    #region Grenade

    // The held grenade (DroneHands.Build) hangs up and forward of the hand
    public static readonly Vector3 GrenadeAt = new Vector3(0f, HandRig.Size * 0.45f, HandRig.Size * 0.45f);

    // Palm under and behind it, fingers round its lower half, so its middle stays in view
    private static HandPose Cradle
    {
        get
        {
            Vector3 palm = new Vector3(0.12f, 0.9f, 0.42f).normalized;
            float gap = PlasmaGrenadeRules.Radius * 0.8f + 0.013f * HandRig.Scale;
            return cradle.At(Facing(palm, new Vector3(0.5f, -0.4f, 0.86f)), GrenadeAt - palm * gap);
        }
    }

    // Comes up open, so no finger passes through the grenade, then closes round it
    public static HandPose Cook(float p, in HandPose ready) => p < 0.035f
        ? HandPose.Lerp(ready, Cradle.With(Open), Ease(0f, 0.035f, p))
        : HandPose.Lerp(Cradle.With(Open), Cradle, Ease(0.035f, 0.06f, p));

    // The grenade leaves the hand as the throw starts: open at once, follow through, back to the gun
    public static HandPose Throw(float p, in HandPose ready)
    {
        HandPose let = Fan.At(Facing(new Vector3(0.15f, -0.25f, 1f), new Vector3(0.1f, 1f, 0.35f)), Vector3.zero);
        if (p < 0.35f) return HandPose.Lerp(Cradle.With(Open), let, Ease(0f, 0.16f, p));
        return HandPose.Lerp(let, ready, Ease(0.35f, 0.9f, p));
    }

    #endregion

    #region Grab

    public static HandPose Miss(float p, in HandPose ready)
    {
        Quaternion ahead = Facing(new Vector3(0.35f, -1f, 0f), Vector3.forward);
        HandPose open = Open.At(ahead, Vector3.zero), shut = Fist.At(ahead, Vector3.zero);
        if (p < MissOut) return HandPose.Lerp(ready, open, Ease(0f, MissOut * 0.6f, p));
        if (p < 0.55f) return HandPose.Lerp(open, shut, Ease(MissOut, MissOut + 0.14f, p));
        return HandPose.Lerp(shut, ready, Ease(0.55f, 1f, p));
    }

    // A flat palm towards the target, fingers up, fanned out as it lands
    public static HandPose Shove(float p, in HandPose ready)
    {
        Quaternion stop = Facing(new Vector3(0.1f, 0.05f, 1f), new Vector3(0.12f, 1f, 0f));
        HandPose palm = Flat.At(stop, Vector3.zero), hit = Fan.At(stop, Vector3.zero);
        if (p < ShoveOut) return HandPose.Lerp(ready, palm, Ease(0f, ShoveOut * 0.7f, p));
        if (p < 0.4f) return HandPose.Lerp(palm, hit, Ease(ShoveOut, ShoveOut + 0.06f, p));
        return HandPose.Lerp(hit, ready, Ease(0.4f, 0.95f, p));
    }

    // Which way the held part of the snatched cap points, in degrees round the hand: towards the player at the
    // contact, turned to the side as it is pulled back, and on to its old end point with the flip
    public static float CapYaw(float p) => p < FlipStart
        ? Mathf.Lerp(180f, 100f, Ease(SnatchOut, SnatchHold, p))
        : Mathf.Lerp(100f, 60f, Ease(FlipStart, FlipEnd, p));

    // How far the cap has moved from hanging at the fingers (0) to its place over the hand (1). The fingers
    // stay on it all the way: what the cap doesn't do, the hand does.
    public static float CapSettled(float p) => Ease(SnatchOut, SnatchHold, p);

    // The snatch. hold: the edge the fingers hold, from the tracked point with the cap in its usual place over
    // the hand and turned by CapYaw.
    public static HandPose Snatch(float p, in HandPose ready, Vector3 hold)
    {
        HandPose lead = Open.At(Facing(new Vector3(0.1f, -1f, 0f), new Vector3(0f, -0.05f, 1f)), Vector3.zero);
        HandPose cup = cupped.At(Facing(Vector3.up, new Vector3(-0.4f, 0f, 1f)), new Vector3(0.11f, 0f, -0.2f));
        if (p < SnatchOut * 0.5f) return HandPose.Lerp(ready, lead, Ease(0f, SnatchOut * 0.45f, p));

        Quaternion turn = Quaternion.Euler(0f, CapYaw(p) - 180f, 0f) * Facing(Vector3.down, Vector3.forward);
        HandPose pinch = HandRig.PinchAt(Pinched, turn, hold * CapSettled(p), true);
        if (p < SnatchOut) return HandPose.Lerp(lead, pinch, Ease(SnatchOut * 0.5f, SnatchOut, p));
        if (p < FlipStart) return pinch;
        // Let go sideways out of the cap's way, then under its near edge to catch it
        HandPose let = Open.At(pinch.turn, pinch.offset + new Vector3(0.05f, -0.05f, 0f));
        const float clear = FlipStart + 0.06f;
        if (p < clear) return HandPose.Lerp(pinch, let, Ease(FlipStart, clear, p));
        HandPose wait = cup.With(Open);
        if (p < FlipEnd - 0.06f) return HandPose.Lerp(let, wait, Ease(clear, FlipEnd - 0.1f, p));
        if (p < SnatchBack) return HandPose.Lerp(wait, cup, Ease(FlipEnd - 0.06f, FlipEnd + 0.02f, p));
        return HandPose.Lerp(cup, ready, Ease(SnatchBack, 1f, p));
    }

    #endregion

    #region Celebration

    // Seconds, and where the free hand goes from its rest on the gun
    public const float CelebrateTime = 2.2f;
    public static readonly Vector3 CelebrateAt = new Vector3(-0.2f, 0.06f, -0.02f);

    public static float CelebrateRaise(float p) => Ease(0f, 0.18f, p) * (1f - Ease(0.78f, 1f, p));

    // A fist with the thumb up
    public static HandPose ThumbsUp(float p, in HandPose ready)
    {
        HandPose up = new HandPose(1f, 1f, 0f, -0.35f, -0.05f).At(
            Quaternion.Euler(-38f, 0f, 0f) * Facing(Vector3.right, Vector3.forward), Vector3.zero);
        return HandPose.Lerp(ready, up, CelebrateRaise(p));
    }

    #endregion
}
