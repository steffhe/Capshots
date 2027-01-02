using UnityEngine;

// What the floating hands do with their fingers: the pose for each moment of the actions DroneHands plays, from
// the same progress numbers that move the hands. No clocks of its own, no scene access. Cosmetic only.
// Poses are in the tracked hand point's space, which is turned like the gun: +z out of the muzzle, +y up.
// The grip hand is a right hand, the support (free) hand a left one. The variations are in HandMoves.Tricks.cs.
public static partial class HandMoves
{
    // The reload, as fractions of the reload time. The spent cell comes out with the first sound (0),
    // the fresh one goes in with the second (0.55), and the hand taps the gun with the ready chirp (0.9).
    public const float ReachSlot = 0.16f, PulledOut = 0.3f, Flick = 0.35f, Fetched = 0.43f,
        Inserted = 0.58f, Back = 0.78f, Tap = 0.9f;
    // The snatch, as fractions of its time: at the cap, cap held out, lowest before the
    // throw, the cap in the air (FlipStart to FlipEnd), and back to the gun
    public const float SnatchOut = 0.081f, SnatchHold = 0.2f, SnatchDip = 0.26f, FlipStart = 0.33f, FlipEnd = 0.68f, SnatchBack = 0.82f;
    // A shove or a miss, as fractions of its time: the arm's furthest point
    public const float ShoveOut = 0.15f, ShoveHold = 0.34f, ShoveBack = 0.85f, MissOut = 0.19f;

    public static float Ease(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    // A swing past the end and back that dies out: 0 at both ends, its peak early on
    public static float Settle(float from, float to, float t)
    {
        float s = Mathf.InverseLerp(from, to, t);
        return Mathf.Sin(s * 2.5f * Mathf.PI) * Mathf.Exp(-3f * s) * (1f - s) * 1.6f;
    }

    private static float Bump(float from, float to, float t) => Mathf.Sin(Mathf.PI * Mathf.InverseLerp(from, to, t));

    // The outer finger trails the others as a hand opens or closes. lag is the curl it is still at, kept by the
    // hand; the two fingers that meet the thumb stay exactly where the pose has them.
    public static HandPose Trail(HandPose pose, ref float lag, float dt)
    {
        lag = Mathf.Lerp(pose.knuckle, lag, Mathf.Exp(-dt * 22f));
        pose.outer += Mathf.Clamp((lag - pose.knuckle) * 0.6f, -0.3f, 0.3f);
        return pose;
    }

    // The pose with its palm tipped a little further, in its own space
    private static HandPose Tipped(HandPose pose, float pitch, float yaw = 0f, float roll = 0f)
    {
        pose.turn *= Quaternion.Euler(pitch, yaw, roll);
        return pose;
    }

    #region Fingers

    public static readonly HandPose Fist = HandShape.Fist;
    public static readonly HandPose Open = new HandPose(0.08f, 0.1f, 0.75f, 0.1f, 0.1f);
    public static readonly HandPose Flat = new HandPose(0.02f, 0f, 0.35f, 0.15f, 0f);
    public static readonly HandPose Fan = new HandPose(-0.05f, -0.05f, 1.15f, -0.1f, 0f);
    public static readonly HandPose Loose = new HandPose(0.4f, 0.35f, 0.3f, 0.45f, 0.25f, 0f, 0.08f);
    public static readonly HandPose Pinched = new HandPose(0.715f, 0.308f, 0.1f, 1.013f, 0f, -0.079f, 0.109f, 0.004f);
    // Round the gun's handle or foregrip, and along the underside of a long gun
    // These holds and the two below are fitted to their parts' measurements: every pad touches, nothing sinks in
    private static readonly HandPose grip = new HandPose(0.59f, 0f, 0.621f, 0.877f, 1f, -0.025f, -0.059f, 1.094f);
    private static readonly HandPose foregrip = new HandPose(0.627f, 0.042f, 0f, 1.1f, 1f, -0.025f, 0.052f, 1.061f);
    private static readonly HandPose cup = new HandPose(0.794f, 0.287f, 1.159f, 0f, 0f, -0.068f, -0.028f, -0.1f);
    private static readonly HandPose pumpHold = new HandPose(0.248f, 0.737f, 0f, 0f, 0f, -0.096f, -0.115f, -0.1f);
    private static readonly HandPose barrelHold = new HandPose(0.505f, 0.627f, 0f, 0.363f, 0.697f, 0.058f, -0.268f, -0.1f);
    private static readonly HandPose cellWide = new HandPose(0.25f, 0.2f, 0.4f, 0.5f, 0.05f);
    private static readonly HandPose cellHeld = new HandPose(0.626f, 0.426f, 0f, 0.92f, 0.14f, 0.07f, 0.163f, -0.025f);
    private static readonly HandPose cradle = new HandPose(0.637f, 0f, 0.55f, 0.459f, 0.491f, 0.046f, 0.031f, -0.08f);
    private static readonly HandPose cupped = new HandPose(0.22f, 0.24f, 0.9f, 0.15f, 0.2f, 0f, 0.04f);

    #endregion

    // A turn from where the palm faces and the fingers point
    public static Quaternion Facing(Vector3 palm, Vector3 fingers) => Quaternion.LookRotation(fingers, -palm);

    #region On the gun

    // Resting on the gun: where GunDesign has the handle, foregrip or underside of this form. tracked is the
    // hand's point in the gun's design space.
    public static HandPose Ready(GunSatelliteLayout.Form form, bool support, Vector3 tracked)
    {
        if (!support) return Wrap(GunDesign.Find(form, "Grip"), grip, 41.6f, 0f, 0.084f, 0.033f, false, tracked);
        switch (form)
        {
            case GunSatelliteLayout.Form.Orbit:
                return Wrap(GunDesign.Find(form, "Foregrip"), foregrip, 44.9f, -0.039f, 0.072f, 0.031f, true, tracked);
            case GunSatelliteLayout.Form.Fan:
            {
                GunDesign.Part pump = GunDesign.Find(form, "Foregrip");
                return Under(pump.position.y - pump.size.y * 0.5f, pump.position.z - 0.06f, pumpHold,
                    new Vector3(3.9f, 9.6f, 8.1f), new Vector2(-0.013f, -0.033f), tracked);
            }
            case GunSatelliteLayout.Form.Rail:
            {
                GunDesign.Part receiver = GunDesign.Find(form, "Receiver Front");
                return Under(receiver.position.y - receiver.size.y * 0.5f, tracked.z, barrelHold,
                    new Vector3(4f, 35f, -6.9f), new Vector2(-0.003f, -0.021f), tracked);
            }
            default:
                return Cup(GunDesign.Find(form, "Grip"), tracked);
        }
    }

    // For a gun without this design: a relaxed hold where the orb used to be
    public static HandPose Plain(bool support) => support
        ? Loose.At(Facing(Vector3.up, new Vector3(0.6f, 0f, 1f)), Vector3.zero)
        : grip.At(Facing(Vector3.left, Vector3.forward), Vector3.zero);

    // behind: how far round the back of the handle the palm sits (degrees from its side). up, reach and along: from the
    // handle's middle to the palm's, along the handle, out of the palm and back from the fingers.
    private static HandPose Wrap(GunDesign.Part handle, in HandPose fingers, float behind, float up, float reach, float along, bool left, Vector3 tracked)
    {
        float side = left ? -1f : 1f, a = behind * Mathf.Deg2Rad;
        Quaternion rake = Quaternion.Euler(handle.rotation);
        Vector3 palm = new Vector3(-side * Mathf.Cos(a), 0f, Mathf.Sin(a)), ahead = new Vector3(side * Mathf.Sin(a), 0f, Mathf.Cos(a));
        return fingers.At(rake * Facing(palm, ahead), handle.position + rake * (Vector3.up * up - palm * reach - ahead * along) - tracked);
    }

    // The pistol's free hand: round the grip hand's fingers from the left, low on the handle
    private static HandPose Cup(GunDesign.Part handle, Vector3 tracked)
    {
        Quaternion rake = Quaternion.Euler(handle.rotation);
        return cup.At(rake * Quaternion.Euler(-2.7f, 15.7f, -1.4f) * Facing(new Vector3(1f, 0.15f, 0.1f), new Vector3(-0.1f, 0.1f, 1f)),
            handle.position + rake * new Vector3(-0.082f, -0.09f, 0.021f) - tracked);
    }

    // Palm up under a long gun, fingers up its far side and the thumb up the near one. at: from the middle of its underside.
    private static HandPose Under(float bottom, float z, in HandPose fingers, Vector3 turn, Vector2 at, Vector3 tracked) =>
        fingers.At(Quaternion.Euler(turn) * Facing(Vector3.up, new Vector3(1f, 0f, 0.35f)), new Vector3(GunDesign.X + at.x, bottom + at.y, z) - tracked);

    // A relaxed hand flexes now and then: 0 most of the time
    public static float Flex(float time)
    {
        const float every = 7f, takes = 1.1f;
        float t = Mathf.Repeat(time, every);
        return t < takes ? Mathf.Sin(Mathf.PI * t / takes) * Mathf.Sin(Mathf.PI * t / takes) : 0f;
    }

    // Now and then a resting hand drums its fingers on the gun instead: how far each is lifted, 0 most of the time
    public static float Drum(float time, int finger)
    {
        const float every = 17f, beat = 0.34f;
        float t = Mathf.Repeat(time - 4f, every) - (HandRig.Fingers - 1 - finger) * 0.07f;
        return t > 0f && t < beat * 3f ? Mathf.Sin(Mathf.PI * Mathf.Repeat(t, beat) / beat) : 0f;
    }

    // A hand that has just taken hold again, or whose gun has just changed, settles its fingers one by one: how far
    // each is lifted, since that many seconds
    public static float Regrip(float since, int finger)
    {
        float t = since - 0.05f - finger * 0.075f;
        return t > 0f && t < 0.2f ? Mathf.Sin(Mathf.PI * t / 0.2f) : 0f;
    }

    // Each finger lifted from its hold by this much
    public static HandPose Lifted(HandPose pose, float first, float middle, float outer)
    {
        pose.knuckle -= middle;
        pose.first += middle - first;
        pose.outer += middle - outer;
        return pose;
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
    private static readonly Quaternion underCell = Quaternion.Euler(0f, 20f, 0f) * Facing(Vector3.up, new Vector3(1f, 0f, 0.25f));

    // The free hand through a cell swap. It carries the cell standing on its palm (DroneHands.UpdateCell).
    public static HandPose Reload(float p, in HandPose ready)
    {
        // A tug at the spent cell, the fresh one's weight landing in the hand, and the shove that seats it
        float tug = Settle(ReachSlot + 0.03f, PulledOut, p), weight = Settle(Fetched, Inserted, p), seat = Settle(Inserted, Back, p);
        HandPose pose = Tipped(SwapCell(p, ready), 9f * weight - 14f * seat, 0f, 11f * tug);
        // The fingers bite as the cell comes free, and as the fresh one is lined up
        float bite = Mathf.Max(Bump(ReachSlot + 0.05f, PulledOut, p), Bump(Fetched + 0.02f, Inserted - 0.03f, p));
        pose.knuckle += 0.02f * bite;
        pose.tip += 0.03f * bite;
        pose.thumb += 0.05f * bite;
        return pose;
    }

    private static HandPose SwapCell(float p, in HandPose ready)
    {
        Vector3 under = new Vector3(-0.029f, 0.009f, 0f);
        HandPose open = Open.At(underCell, Vector3.zero), wide = cellWide.At(underCell, under), held = cellHeld.At(underCell, under);
        // Turned over to the left as it lets the spent cell go
        HandPose flung = Fan.At(Facing(new Vector3(-0.6f, 1f, 0.1f), new Vector3(1f, 0.6f, 0.25f)), Vector3.zero);
        HandPose push = Flat.At(underCell, Vector3.zero);
        // Wound up the other way just before the flick
        HandPose wound = Tipped(held, 0f, 0f, -14f);
        // Palm down on top of the gun
        HandPose tap = Flat.At(Facing(Vector3.down, new Vector3(0.5f, 0f, 1f)), Vector3.down * (HandRig.Size * 0.5f - 0.004f));

        if (p < ReachSlot * 0.7f) return HandPose.Lerp(ready, open, Ease(0f, ReachSlot * 0.6f, p));
        if (p < PulledOut) return p < ReachSlot ? HandPose.Lerp(open, wide, Ease(ReachSlot * 0.7f, ReachSlot, p))
            : HandPose.Lerp(wide, held, Ease(ReachSlot, ReachSlot + 0.07f, p));
        if (p < Flick) return HandPose.Lerp(held, wound, Ease(Flick - 0.05f, Flick, p));
        const float away = Flick + 0.02f;
        if (p < away) return HandPose.Lerp(wound, flung, Ease(Flick, away, p));
        if (p < Fetched) return HandPose.Lerp(flung, open, Ease(away, Fetched, p));
        if (p < Inserted - 0.045f) return HandPose.Lerp(open, held, Ease(Fetched, Fetched + 0.025f, p));
        if (p < Inserted) return HandPose.Lerp(held, wide, Ease(Inserted - 0.045f, Inserted - 0.015f, p));
        if (p < Inserted + 0.04f) return HandPose.Lerp(wide, push, Ease(Inserted, Inserted + 0.03f, p));
        if (p < Back) return HandPose.Lerp(push, ready, Ease(Inserted + 0.04f, Back, p));
        // Comes over the gun with the fingers raised, then slaps them down on it
        HandPose raised = Tipped(tap.With(Fan), -26f);
        raised.offset += Vector3.up * 0.02f;
        return Finish(p, ready, raised, tap);
    }

    // The last contact, with the ready chirp: cocked, down on the gun, and back to its hold
    private static HandPose Finish(float p, in HandPose ready, in HandPose cocked, in HandPose down)
    {
        const float strike = Tap - 0.035f;
        if (p < strike) return HandPose.Lerp(ready, cocked, Ease(Back, strike, p));
        if (p < Tap) return HandPose.Lerp(cocked, down, Ease(strike, Tap, p));
        return HandPose.Lerp(down, ready, Ease(Tap + 0.01f, 1f, p));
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
            float gap = 0.123f;
            return cradle.At(Facing(palm, new Vector3(0.5f, -0.4f, 0.86f)), GrenadeAt - palm * gap);
        }
    }

    // Comes up open, so no finger passes through the grenade, then closes round it
    public static HandPose Cook(float p, in HandPose ready) => p < 0.035f
        ? HandPose.Lerp(ready, Cradle.With(Open), Ease(0f, 0.035f, p))
        : Fidget(HandPose.Lerp(Cradle.With(Open), Cradle, Ease(0.035f, 0.06f, p)), p);

    // The outer fingers drum on the grenade, faster and harder as the fuse runs down
    private static HandPose Fidget(HandPose pose, float p)
    {
        float much = Ease(0.1f, 0.3f, p) * (0.06f + 0.12f * p), beat = 50f * p + 45f * p * p;
        pose.first -= much * Mathf.Max(0f, Mathf.Sin(beat));
        pose.outer -= much * Mathf.Max(0f, Mathf.Sin(beat - 1.3f));
        return pose;
    }

    // The grenade leaves during the swing forward (PlasmaGrenade.LeaveHand), then follow through and back to the gun
    public static HandPose Throw(float p, in HandPose ready)
    {
        HandPose let = Fan.At(Facing(new Vector3(0.15f, -0.25f, 1f), new Vector3(0.1f, 1f, 0.35f)), Vector3.zero);
        // Cradled as the arm starts forward, flung open as the grenade goes
        if (p < 0.35f)
        {
            HandPose arm = HandPose.Lerp(Cradle, let, Ease(0.03f, 0.3f, p));
            return arm.With(HandPose.Lerp(Cradle, Fan, Ease(0.04f, 0.16f, p)));
        }
        return Tipped(HandPose.Lerp(let, ready, Ease(0.35f, 0.9f, p)), 24f * Settle(0.35f, 0.9f, p));
    }

    #endregion

    #region Grab

    public static HandPose Miss(float p, in HandPose ready)
    {
        Quaternion ahead = Facing(new Vector3(0.35f, -1f, 0f), Vector3.forward);
        HandPose open = Open.At(ahead, Vector3.zero), shut = Fist.At(ahead, Vector3.zero);
        // The fingers are open before the hand has turned
        if (p < MissOut) return HandPose.Lerp(ready, shut, Ease(0f, MissOut, p)).With(HandPose.Lerp(ready, open, Ease(0f, MissOut * 0.6f, p)));
        const float shuts = MissOut + 0.1f;
        if (p < shuts) return HandPose.Lerp(open, shut, Ease(MissOut, shuts, p));
        // Nothing in it: the fist drops and shakes it off on the way back
        return Tipped(HandPose.Lerp(shut, ready, Ease(0.55f, 1f, p)), 22f * Settle(shuts, 0.8f, p), 0f, 30f * Settle(shuts + 0.05f, 1f, p));
    }

    // A flat palm towards the target, fingers up, splayed by the blow
    public static HandPose Shove(float p, in HandPose ready)
    {
        Quaternion stop = Facing(new Vector3(0.1f, 0.05f, 1f), new Vector3(0.12f, 1f, 0f));
        HandPose palm = Flat.At(stop, Vector3.zero), hit = Fan.At(stop, Vector3.zero);
        if (p < ShoveOut) return HandPose.Lerp(ready, palm, Ease(0f, ShoveOut, p));
        HandPose pose = p < ShoveHold ? HandPose.Lerp(palm, hit, Ease(ShoveOut, ShoveOut + 0.08f, p)) : HandPose.Lerp(hit, ready, Ease(ShoveHold, ShoveBack, p));
        // The palm gives as it lands and springs back
        return Tipped(pose, -26f * Settle(ShoveOut, 0.75f, p));
    }

    // Which way the held part of the snatched cap points, in degrees round the hand: towards the player at the
    // contact, turned to the side as it is pulled back, and on to its old end point with the flip
    // (held up for a look: one side, then the other)
    public static float CapYaw(float p, HandVariants.Snatch variant = HandVariants.Snatch.Flip) =>
        variant == HandVariants.Snatch.Inspect && p >= SnatchHold ? 100f - 45f * Smooth(0.22f, 0.48f, p) + 28f * Smooth(0.46f, 0.72f, p)
        : p < FlipStart ? Mathf.Lerp(180f, 100f, Ease(SnatchOut, SnatchHold, p))
        : Mathf.Lerp(100f, 60f, Ease(FlipStart, FlipEnd, p));

    private static float Smooth(float from, float to, float t) { float b = Bump(from, to, t); return b * b; }

    // How far the cap has moved from hanging at the fingers (0) to its place over the hand (1). The fingers
    // stay on it all the way: what the cap doesn't do, the hand does.
    public static float CapSettled(float p) => Ease(SnatchOut, SnatchHold, p);

    // How far the throw carries the hand up from where it shows the cap (metres): down to wind up, up with the cap,
    // back down while the cap is in the air, and a dip as it lands
    public static float SnatchLift(float p, HandVariants.Snatch variant = HandVariants.Snatch.Flip)
    {
        const float dip = -0.12f, high = 0.16f;
        if (p < SnatchHold) return 0f;
        if (variant == HandVariants.Snatch.Inspect) return 0.08f * Window(SnatchHold, 0.32f, 0.62f, SnatchBack, p);
        if (p < SnatchDip) return dip * Ease(SnatchHold, SnatchDip, p);
        if (p < FlipStart)
        {
            // Still speeding up as it lets go
            float t = Mathf.InverseLerp(SnatchDip, FlipStart, p);
            return Mathf.Lerp(dip, high, t * (0.3f + 0.7f * t));
        }
        float down = high * (1f - Ease(FlipStart + 0.03f, FlipStart + 0.2f, p));
        if (Perched(variant)) return p < Landed(variant) ? down : down - 0.12f * Settle(Landed(variant), 0.8f, p);
        if (p < FlipEnd) return down;
        return -0.21f * Settle(FlipEnd, 1f, p);
    }

    // How far the thrown cap's tip-up has got (degrees): cocked back with the hand, flicked up, once right round in the air
    public static float CapPitch(float p, HandVariants.Snatch variant = HandVariants.Snatch.Flip)
    {
        const float cocked = 16f, flicked = -34f;
        if (variant == HandVariants.Snatch.Inspect) return -38f * Smooth(0.22f, 0.5f, p) + 24f * Smooth(0.46f, 0.72f, p);
        if (p < SnatchDip) return cocked * Ease(SnatchHold, SnatchDip, p);
        if (p < FlipStart) { float t = Mathf.InverseLerp(SnatchDip, FlipStart, p); return Mathf.Lerp(cocked, flicked, t * t); }
        float over = variant == HandVariants.Snatch.DoubleFlip ? -720f : variant == HandVariants.Snatch.BrimFlick ? 0f
            : variant == HandVariants.Snatch.FingerSpin ? -180f : Perched(variant) ? -540f : -360f;
        return Mathf.Lerp(flicked, over, Mathf.InverseLerp(FlipStart, Landed(variant), p));
    }

    // Where the snatched cap is from the hand's tracked point. rest: its place over the hand; edge: from its middle to
    // the edge the fingers hold, full size and facing +z; size: how much of that size it has; toss: how high it flies;
    // lift: how much of SnatchLift the hand does. In the air it follows its own arc, whatever the hand does.
    // top: from its middle to the top of its crown, full size, which is what stands on a raised finger.
    public static Vector3 CapAt(float p, Vector3 rest, Vector3 edge, float size, float toss, float lift, HandVariants.Snatch variant = HandVariants.Snatch.Flip, float top = 0f)
    {
        Quaternion yaw = Quaternion.Euler(0f, CapYaw(p, variant), 0f);
        if (p < FlipStart || variant == HandVariants.Snatch.Inspect)
            return (rest + yaw * edge) * CapSettled(p) - yaw * Quaternion.Euler(CapPitch(p, variant), 0f, 0f) * (edge * size);
        float end = Landed(variant), air = Mathf.InverseLerp(FlipStart, end, p);
        Vector3 from = rest + yaw * (edge - Quaternion.Euler(CapPitch(FlipStart), 0f, 0f) * edge);
        Vector3 to = Perched(variant) ? Fingertip(Perch(p, variant), true) - CapTurn(p, variant, 0f) * Vector3.up * (top * size) : rest;
        float own = p < end ? Mathf.Lerp(SnatchLift(FlipStart, variant), SnatchLift(end, variant), air) - SnatchLift(p, variant) : 0f;
        return Vector3.Lerp(from, to, air) + Vector3.up * (toss * TossHeight(variant) * 4f * air * (1f - air) + lift * own);
    }

    // The snatch. hold: the edge the fingers hold, from the tracked point with the cap in its usual place over
    // the hand and turned by CapYaw.
    public static HandPose Snatch(float p, in HandPose ready, Vector3 hold, HandVariants.Snatch variant = HandVariants.Snatch.Flip)
    {
        HandPose cup = cupped.At(Facing(Vector3.up, new Vector3(-0.4f, 0f, 1f)), new Vector3(0.11f, 0f, -0.2f));
        // Turns with the cap it holds
        bool kept = variant == HandVariants.Snatch.Inspect;
        Quaternion turn = Quaternion.Euler(0f, CapYaw(p, variant), 0f) * Quaternion.Euler(CapPitch(kept ? p : Mathf.Min(p, FlipStart), variant), 180f, 0f) * Facing(Vector3.down, Vector3.forward);
        HandPose pinch = HandRig.PinchAt(Pinched, turn, hold * CapSettled(p), true);
        // Turns once on the way out with the fingers open, and shuts them on the edge
        if (p < SnatchOut)
        {
            const float shuts = SnatchOut * 0.65f;
            HandPose fingers = p < shuts ? HandPose.Lerp(ready, Open, Ease(0f, shuts, p)) : HandPose.Lerp(Open, Pinched, Ease(shuts, SnatchOut, p));
            return HandPose.Lerp(ready, pinch, Ease(0f, SnatchOut, p)).With(fingers);
        }
        if (kept && p >= FlipStart) return HandPose.Lerp(pinch, ready, Ease(SnatchBack, 1f, p));
        if (p < FlipStart)
        {
            // Clamps down hard on the edge, then eases to a firm hold
            float clamp = Settle(SnatchOut, SnatchHold, p);
            HandPose firm = Pinched;
            firm.knuckle += 0.05f * clamp;
            firm.outer += 0.25f * clamp;
            return HandRig.PinchAt(firm, turn, hold * CapSettled(p), true);
        }
        // Every finger flung open after the cap, then palm up under it, waiting
        // (or flicked off two of them)
        HandPose let = Tipped((variant == HandVariants.Snatch.BrimFlick ? twoFingers : Fan).At(pinch.turn, pinch.offset + new Vector3(0.05f, -0.06f, 0f)), -40f);
        const float clear = FlipStart + 0.05f;
        if (p < clear) return HandPose.Lerp(pinch, let, Ease(FlipStart, clear, p));
        if (Perched(variant)) return p < SnatchBack ? HandPose.Lerp(let, Perch(p, variant), Ease(clear, Landed(variant) - 0.01f, p))
            : HandPose.Lerp(Perch(p, variant), ready, Ease(SnatchBack, 1f, p));
        // Waits well under the turning cap and comes up to meet it
        HandPose wait = cup.With(Open);
        wait.offset += Vector3.down * 0.15f;
        if (p < FlipEnd - 0.1f) return HandPose.Lerp(let, wait, Ease(clear, FlipStart + 0.19f, p));
        HandPose pose = p < SnatchBack ? HandPose.Lerp(wait, cup, Ease(FlipEnd - 0.1f, FlipEnd + 0.01f, p)) : HandPose.Lerp(cup, ready, Ease(SnatchBack, 1f, p));
        // The fingers give under it and close up again
        float squeeze = Settle(FlipEnd, 0.95f, p);
        pose.knuckle -= 0.25f * squeeze;
        pose.spread += 0.3f * squeeze;
        return pose;
    }

    #endregion

    #region Celebration

    // Seconds, and where the free hand goes from its rest on the gun
    public const float CelebrateTime = 2.2f;
    // (out past the drone's other side: clear of both the gun and its face)
    public static readonly Vector3 CelebrateAt = new Vector3(-0.95f, 0.12f, -0.6f);

    public static float CelebrateRaise(float p) => Ease(0f, 0.18f, p) * (1f - Ease(0.78f, 1f, p));

    // A fist with the thumb up
    public static HandPose ThumbsUp(float p, in HandPose ready)
    {
        HandPose up = new HandPose(1f, 1f, 0f, -0.35f, -0.05f).At(
            Quaternion.Euler(-38f - 26f * (Settle(0.14f, 0.5f, p) + 0.7f * Settle(0.42f, 0.78f, p)), 0f, 0f) * Facing(Vector3.right, Vector3.forward), Vector3.zero);
        // Turned so that whoever stands in front sees the whole fist side on, thumb on top
        up.turn = Quaternion.Euler(0f, 65f, 0f) * up.turn;
        HandPose pose = HandPose.Lerp(ready, up, CelebrateRaise(p));
        // The fist first, then the thumb pops up
        if (p < 0.5f) pose.oppose = Mathf.Lerp(Mathf.Lerp(ready.oppose, Fist.oppose, Ease(0f, 0.1f, p)), up.oppose, Ease(0.12f, 0.2f, p));
        return pose;
    }

    #endregion
}
