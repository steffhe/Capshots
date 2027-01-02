using UnityEngine;
using V = HandVariants;

// HandMoves' variations (HandVariants picks them), what a resting hand does when nothing happens for a while, and
// the gestures of the lobby and the awards. All on the same progress numbers as the plain versions.
public static partial class HandMoves
{
    private static readonly HandPose pointing = new HandPose(1f, 1f, 0f, 1f, 0.9f, -1.05f);
    private static readonly HandPose twoFingers = new HandPose(0f, 0f, 0.8f, 1f, 0.9f, 0f, 1.05f);
    private static readonly HandPose claw = new HandPose(0.3f, 0.75f, 0.9f, 0.3f, 0.6f);

    // Up and down again between two moments, flat in the middle
    private static float Window(float from, float full, float leave, float to, float t) => Ease(from, full, t) * (1f - Ease(leave, to, t));

    // The end of the finger beside the thumb, from the tracked point
    private static Vector3 Fingertip(in HandPose pose, bool left)
    {
        HandRig.Place(HandRig.Tip(0), pose, left, out Vector3 at, out Quaternion turn);
        return at + turn * (Vector3.forward * (HandRig.TipLength(0) * HandRig.Scale));
    }

    private static HandPose Mirrored(HandPose pose, bool mirror)
    {
        pose.turn = HandRig.Mirror(pose.turn, mirror);
        pose.offset = HandRig.Mirror(pose.offset, mirror);
        return pose;
    }

    #region Reload tricks

    // The tricks with the fresh cell take their time from a quicker extraction: between these two it is held below
    // the gun, and from Inserted - 0.045 on every reload is the same again
    public const float TrickFrom = 0.375f, TrickTo = 0.52f;
    private const float Poised = Fetched + 0.025f;

    // Where in the plain reload the hand and the cell are
    public static float SwapTime(float p, V.Reload variant)
    {
        const float aligned = Inserted - 0.045f;
        if (variant < V.Reload.Spin || p <= ReachSlot || p >= aligned) return p;
        if (p < TrickFrom) return Mathf.Lerp(ReachSlot, Poised, Mathf.InverseLerp(ReachSlot, TrickFrom, p));
        return p < TrickTo ? Poised : Mathf.Lerp(Poised, aligned, Mathf.InverseLerp(TrickTo, aligned, p));
    }

    private static float Trick(float p) => Mathf.InverseLerp(TrickFrom, TrickTo, p);

    // The fresh cell while it isn't simply standing in the hand: how far from there, and turned how
    public static void CellTrick(float p, V.Reload variant, out Vector3 offset, out Quaternion turn)
    {
        float q = Trick(p);
        offset = Vector3.zero;
        turn = Quaternion.identity;
        if (q <= 0f || q >= 1f) return;
        if (variant == V.Reload.Spin)
        {
            offset = new Vector3(0f, 0.035f * Mathf.Sin(Mathf.PI * q), 0f);
            turn = Quaternion.Euler(0f, 0f, 720f * Ease(0f, 1f, q));
        }
        else if (variant == V.Reload.Toss)
        {
            float air = Mathf.InverseLerp(0.14f, 0.86f, q);
            offset = new Vector3(-0.05f, 0.3f, 0f) * (4f * air * (1f - air));
            turn = Quaternion.Euler(0f, 0f, 720f * air);
        }
    }

    // How far the hand strays from the plain reload's path
    public static Vector3 ReloadShift(float p, V.Reload variant)
    {
        float q = Trick(p), bump = Mathf.Sin(Mathf.PI * q);
        switch (variant)
        {
            case V.Reload.Flick: return new Vector3(-0.07f, 0.02f, 0f) * Bump(PulledOut, Fetched, p);
            case V.Reload.Spin: return new Vector3(-0.06f, 0.02f, 0f) * (bump * bump);
            // Out to the side, clear of the gun, dipping before the throw and under the catch
            case V.Reload.Toss: return new Vector3(-0.17f, 0.01f, 0f) * (bump * bump) + Vector3.down * (0.04f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * q)) * bump);
            // Drops away for a run-up, then drives the cell home
            case V.Reload.Slam: return Vector3.down * (0.15f * Mathf.Sin(Mathf.PI * q * q));
            default: return Vector3.zero;
        }
    }

    // How hard the gun takes the cell: a shotgun is handled roughly, a sniper carefully
    public static float SeatForce(V.Reload variant, GunSatelliteLayout.Form form) => (variant == V.Reload.Slam ? 2.3f : 1f) *
        (form == GunSatelliteLayout.Form.Fan ? 1.4f : form == GunSatelliteLayout.Form.Rail ? 0.55f : 1f);

    public static HandPose Reload(float p, in HandPose ready, V.Reload variant)
    {
        HandPose pose = Reload(SwapTime(p, variant), ready);
        float q = Trick(p);
        switch (variant)
        {
            case V.Reload.Flick:
                // Wound up further and snapped over, the finger by the thumb last
                pose = Tipped(pose, 0f, 0f, -26f * Bump(PulledOut, Flick, p) + 30f * Settle(Flick, Fetched + 0.02f, p));
                pose.first += 0.7f * Bump(Flick - 0.03f, Flick + 0.02f, p);
                break;
            case V.Reload.Spin:
            {
                // The fingers walk round it
                float loose = Mathf.Sin(Mathf.PI * q);
                pose = Lifted(pose, 0.35f * loose * Wave(q, 0f), 0.35f * loose * Wave(q, 0.33f), 0.35f * loose * Wave(q, 0.66f));
                pose.oppose -= 0.25f * loose;
                break;
            }
            case V.Reload.Toss:
                pose = HandPose.Lerp(pose, pose.With(Open), Window(0.06f, 0.2f, 0.78f, 0.98f, q));
                break;
            case V.Reload.Slam:
                // The cell stands on a flat palm for the strike
                pose = HandPose.Lerp(pose, pose.With(Flat), Ease(0.35f, 0.8f, q) * (1f - Ease(Inserted, Inserted + 0.04f, p)));
                break;
        }
        return pose;
    }

    private static float Wave(float q, float lag) => 0.5f - 0.5f * Mathf.Cos((q * 3f - lag) * 2f * Mathf.PI);

    #endregion

    #region Snatch tricks

    // The cap ends up upside down on a fingertip instead of on the palm
    private static bool Perched(V.Snatch variant) => variant == V.Snatch.FingerSpin || variant == V.Snatch.Balance || variant == V.Snatch.Golden;

    // When the thrown cap comes down
    public static float Landed(V.Snatch variant) => variant == V.Snatch.Golden ? 0.5f : Perched(variant) ? 0.45f : FlipEnd;

    // When it has shrunk away: still on the finger or in the fingers, or as the open hand goes back to the gun
    public static float CapGone(float p, V.Snatch variant) => Perched(variant) || variant == V.Snatch.Inspect ? Ease(0.71f, SnatchBack, p) : Ease(SnatchBack, 0.97f, p);

    // How high it is thrown, of the plain flip
    private static float TossHeight(V.Snatch variant)
    {
        switch (variant)
        {
            case V.Snatch.DoubleFlip: return 1.3f;
            case V.Snatch.Golden: return 1.2f;
            case V.Snatch.BrimFlick: case V.Snatch.Balance: return 0.85f;
            case V.Snatch.FingerSpin: return 0.5f;
            default: return 1f;
        }
    }

    // How the cap is turned: its tip-up and heading, then round its own axis
    public static Quaternion CapTurn(float p, V.Snatch variant, float holdAngle)
    {
        Quaternion turn = Quaternion.Euler(CapPitch(p, variant), CapYaw(p, variant), 0f);
        if (Perched(variant))
        {
            // Never quite level on the finger
            float much = Ease(Landed(variant), Landed(variant) + 0.04f, p) * (variant == V.Snatch.Balance ? 13f : 5f);
            turn = Quaternion.Euler(much * Mathf.Sin(p * 34f), 0f, much * Mathf.Cos(p * 27f)) * turn;
        }
        float held = variant == V.Snatch.Inspect ? 1f : 1f - Ease(FlipStart, FlipEnd, p), spin = Mathf.Max(0f, p - FlipStart);
        if (variant == V.Snatch.BrimFlick) spin = 720f * Mathf.InverseLerp(FlipStart, FlipEnd, p);
        else spin *= variant == V.Snatch.FingerSpin ? 2600f : variant == V.Snatch.Golden ? 2900f : 0f;
        return turn * Quaternion.Euler(0f, spin - holdAngle * held, 0f);
    }

    // One finger up, under the cap, following its balance
    private static HandPose Perch(float p, V.Snatch variant)
    {
        float sway = variant == V.Snatch.Balance ? 9f : 4f, t = p * 30f;
        return pointing.At(Quaternion.Euler(sway * Mathf.Sin(t), 0f, sway * Mathf.Cos(t * 0.8f)) * Facing(new Vector3(0.35f, 0f, 1f), Vector3.up), new Vector3(0f, -0.06f, 0f));
    }

    #endregion

    #region Grab and grenade variations

    public static HandPose Shove(float p, in HandPose ready, V.Shove variant)
    {
        if (variant == V.Shove.Palm) return Shove(p, ready);
        // Knuckles first, or the edge of a stiff hand swung in from the side
        HandPose hit = variant == V.Shove.Fist ? Fist.At(Facing(new Vector3(0.35f, -1f, 0f), Vector3.forward), Vector3.zero)
            : Flat.At(Facing(new Vector3(0.25f, -1f, 0f), new Vector3(0.75f, 0f, 1f)), Vector3.zero);
        if (p < ShoveOut) return HandPose.Lerp(ready, hit, Ease(0f, ShoveOut * 0.8f, p));
        return Tipped(HandPose.Lerp(hit, ready, Ease(ShoveHold, ShoveBack, p)), 14f * Settle(ShoveOut, 0.75f, p), 0f, variant == V.Shove.Edge ? 30f * Settle(ShoveOut, 0.75f, p) : 0f);
    }

    // How far a shove strays from straight ahead. Lands in the same place.
    public static Vector3 ShoveShift(float p, V.Shove variant) => variant == V.Shove.Edge ? Vector3.left * (0.3f * Bump(0f, ShoveOut, p)) : Vector3.zero;

    public static HandPose Miss(float p, in HandPose ready, V.Miss variant)
    {
        const float shut = MissOut + 0.1f;
        if (variant == V.Miss.Shut || p < shut) return Miss(p, ready);
        // Turned over, looked at, and clenched: nothing
        HandPose fist = Fist.At(Facing(new Vector3(0.35f, -1f, 0f), Vector3.forward), Vector3.zero);
        HandPose grr = claw.At(Facing(new Vector3(0.3f, 1f, -0.3f), new Vector3(0.45f, 0.3f, 1f)), Vector3.zero);
        HandPose pose = HandPose.Lerp(fist, grr, Ease(shut, 0.48f, p));
        pose = HandPose.Lerp(pose, pose.With(Fist), Ease(0.56f, 0.66f, p));
        return Tipped(HandPose.Lerp(pose, ready, Ease(0.68f, 1f, p)), 0f, 0f, 14f * Window(0.42f, 0.5f, 0.6f, 0.72f, p) * Mathf.Sin(p * 70f));
    }

    public static HandPose Cook(float p, in HandPose ready, V.Grenade variant)
    {
        HandPose pose = Cook(p, ready);
        float settled = Ease(0.08f, 0.14f, p);
        if (variant == V.Grenade.Roll)
        {
            // Turns round the grenade, so the fingers stay on it
            Quaternion roll = Quaternion.Euler(0f, 16f * settled * Mathf.Sin(p * 13f), 11f * settled * Mathf.Sin(p * 9f));
            pose.offset = GrenadeAt + roll * (pose.offset - GrenadeAt);
            pose.turn = roll * pose.turn;
        }
        else if (variant == V.Grenade.Adjust)
        {
            float beat = Mathf.Repeat(p * 3f, 0.8f);
            pose = Lifted(pose, 0.35f * settled * Regrip(beat, 0), 0.35f * settled * Regrip(beat, 1), 0.35f * settled * Regrip(beat, 2));
        }
        return pose;
    }

    // The free hand while the gun changes form under it
    public static HandPose Switch(float p, HandPose pose, V.Switch variant)
    {
        float away = Mathf.Sin(Mathf.PI * Mathf.Clamp01(p));
        if (variant == V.Switch.Regrip) return Loosen(pose, 0.9f * away);
        if (variant == V.Switch.Flourish)
            return Lifted(Loosen(pose, 0.5f * away), 0.8f * Bump(0.1f, 0.6f, p), 0.8f * Bump(0.22f, 0.72f, p), 0.8f * Bump(0.34f, 0.84f, p));
        // Drops away open, and the new shape lands in it
        HandPose open = HandPose.Lerp(pose, pose.With(Open), Window(0f, 0.3f, 0.6f, 0.95f, p));
        open.offset += new Vector3(-0.03f, -0.08f, 0f) * away;
        return open;
    }

    #endregion

    #region Idle

    public static float IdleSeconds(V.Idle idle) => idle == V.Idle.InspectHand ? 2.6f : idle == V.Idle.Stretch ? 2f : idle == V.Idle.Adjust ? 1.1f : 1.5f;

    // Where the free hand goes: rest is its place on the gun, core the near side of the gun's energy core
    public static Vector3 IdlePlace(V.Idle idle, float p, Vector3 rest, Vector3 core)
    {
        switch (idle)
        {
            case V.Idle.Adjust: return rest + new Vector3(-0.02f, -0.05f, -0.02f) * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * p));
            case V.Idle.Stretch: return rest + new Vector3(-0.16f, -0.1f, -0.06f) * Window(0f, 0.2f, 0.78f, 1f, p);
            case V.Idle.InspectHand: return rest + new Vector3(-0.5f, -0.14f, -0.12f) * Window(0f, 0.2f, 0.8f, 1f, p);
            case V.Idle.TapCore:
            {
                // Two taps
                float off = 0.05f * (1f - Mathf.Abs(Mathf.Sin(2f * Mathf.PI * Mathf.InverseLerp(0.28f, 0.72f, p))));
                return Vector3.Lerp(rest, core + Vector3.left * off, Window(0f, 0.28f, 0.72f, 1f, p));
            }
            default: return rest;
        }
    }

    public static HandPose Idle(V.Idle idle, float p, in HandPose ready)
    {
        switch (idle)
        {
            case V.Idle.Drum:
            {
                float much = 0.4f * Window(0f, 0.1f, 0.9f, 1f, p);
                return Lifted(ready, much * Wave(p * 1.4f, 0.5f), much * Wave(p * 1.4f, 0.25f), much * Wave(p * 1.4f, 0f));
            }
            case V.Idle.Adjust: return HandPose.Lerp(ready, ready.With(Open), 0.8f * Mathf.Abs(Mathf.Sin(2f * Mathf.PI * p)));
            case V.Idle.Stretch:
            {
                // Wide, shut, wide
                HandPose wide = Fan.At(Facing(new Vector3(0.5f, -0.6f, 0.6f), new Vector3(0.2f, 0.6f, 1f)), Vector3.zero);
                return HandPose.Lerp(ready, HandPose.Lerp(wide, wide.With(Fist), Window(0.34f, 0.48f, 0.54f, 0.68f, p)), Window(0f, 0.22f, 0.78f, 1f, p));
            }
            case V.Idle.TapCore:
            {
                HandPose tap = pointing.At(Facing(new Vector3(0f, -1f, 0.2f), new Vector3(1f, 0f, 0.1f)), Vector3.zero);
                tap.offset = -Fingertip(tap, true);
                return HandPose.Lerp(ready, tap, Window(0f, 0.28f, 0.72f, 1f, p));
            }
            case V.Idle.InspectHand:
            {
                // Its back to the eye, turned this way and that with the fingers rippling
                float look = Window(0f, 0.2f, 0.8f, 1f, p), ripple = 0.3f * look;
                HandPose back = Open.At(Quaternion.Euler(0f, 28f * Mathf.Sin(2f * Mathf.PI * Mathf.InverseLerp(0.2f, 0.8f, p)), 0f) * Facing(new Vector3(0.2f, 0f, 1f), new Vector3(0.25f, 1f, 0f)), Vector3.zero);
                return HandPose.Lerp(ready, Lifted(back, -ripple * Wave(p, 0f), -ripple * Wave(p, 0.15f), -ripple * Wave(p, 0.3f)), look);
            }
            default: return ready;
        }
    }

    #endregion

    #region Gestures

    public static bool TwoHanded(V.Gesture gesture) => gesture == V.Gesture.DoubleThumbs || gesture == V.Gesture.SlowClap;

    private static float Claps(float p) => Mathf.Abs(Mathf.Sin(3f * Mathf.PI * Mathf.InverseLerp(0.2f, 0.78f, p)));

    // Where the hand goes. rest: its own place on the gun; free: the free hand's; head: the middle of the drone's head, all in the gun's space.
    // headSize: across.
    public static Vector3 GesturePlace(V.Gesture gesture, bool left, float p, Vector3 rest, Vector3 free, Vector3 head, float headSize)
    {
        float raise = CelebrateRaise(p);
        Vector3 to = free + CelebrateAt;
        switch (gesture)
        {
            case V.Gesture.DoubleThumbs: if (!left) to = rest + new Vector3(0.3f, 0.2f, 0.1f); break;
            case V.Gesture.SlowClap:
                // In front of the chest, between head and gun
                to = new Vector3(head.x, free.y, free.z - 0.1f) + Vector3.right * ((left ? -1f : 1f) * (0.055f + 0.16f * (1f - Claps(p))));
                break;
            case V.Gesture.FistBump: to += Vector3.forward * (0.35f * Settle(0.3f, 0.8f, p) - 0.1f * Bump(0.15f, 0.34f, p)); break;
            case V.Gesture.Wave: to += new Vector3(0.05f * Mathf.Sin(p * 26f), 0.16f, 0f); break;
            case V.Gesture.Salute:
                to = head + new Vector3(-0.56f, 0.16f, 0.3f) * headSize + new Vector3(-0.2f, 0.06f, 0.25f) * Settle(0.62f, 0.9f, p);
                break;
            case V.Gesture.AdjustCap:
                to = head + new Vector3(-0.3f, 0.2f, 0.72f) * headSize + new Vector3(0.02f, 0.012f, 0f) * Mathf.Sin(p * 30f) * Window(0.25f, 0.32f, 0.6f, 0.7f, p);
                break;
            case V.Gesture.RockPaperScissors: to += Vector3.up * (0.12f * Shakes(p)); break;
        }
        return Vector3.Lerp(rest, to, raise);
    }

    private const float Shown = 0.5f;
    private static float Shakes(float p) => p < Shown ? Mathf.Abs(Mathf.Sin(3f * Mathf.PI * Mathf.InverseLerp(0.14f, Shown, p))) : 0f;

    // seed: which way it points, and what it throws
    public static HandPose Gesture(V.Gesture gesture, bool left, float p, in HandPose ready, int seed)
    {
        if (gesture == V.Gesture.ThumbsUp) return ThumbsUp(p, ready);
        if (gesture == V.Gesture.DoubleThumbs) return left ? ThumbsUp(p, ready) : Mirrored(ThumbsUp(p, Mirrored(ready, true)), true);
        HandPose shown;
        switch (gesture)
        {
            case V.Gesture.Peace:
                shown = twoFingers.At(Quaternion.Euler(0f, 0f, 10f * Mathf.Sin(p * 16f)) * Facing(Vector3.forward, Vector3.up), Vector3.zero);
                break;
            case V.Gesture.FingerGun:
            {
                // Two shots
                float kick = Settle(0.28f, 0.55f, p) + Settle(0.5f, 0.8f, p);
                shown = new HandPose(1f, 1f, 0f, -0.35f + 0.5f * Mathf.Max(0f, kick), 0f, -1.05f).At(Quaternion.Euler(-34f * kick, 24f, 0f) * Facing(Vector3.right, Vector3.forward), Vector3.zero);
                break;
            }
            case V.Gesture.Wave:
                shown = Open.At(Quaternion.Euler(0f, 0f, 24f * Mathf.Sin(p * 26f)) * Facing(Vector3.forward, Vector3.up), Vector3.zero);
                break;
            case V.Gesture.SlowClap:
                shown = Mirrored(Flat.At(Facing(Vector3.right, new Vector3(0f, 0.8f, 0.6f)), Vector3.zero), !left);
                break;
            case V.Gesture.FistBump: shown = Fist.At(Facing(new Vector3(0.2f, -1f, 0f), Vector3.forward), Vector3.zero); break;
            case V.Gesture.Salute:
                shown = Flat.At(Quaternion.Euler(0f, 0f, 24f * Settle(0.62f, 0.9f, p)) * Facing(new Vector3(0.2f, -0.6f, 0.5f), new Vector3(0.8f, 0.5f, 0f)), Vector3.zero);
                break;
            case V.Gesture.AdjustCap:
                shown = Pinched.At(Facing(new Vector3(0.3f, -0.3f, -1f), new Vector3(0.8f, 0.5f, 0f)), Vector3.zero);
                break;
            case V.Gesture.Point:
                shown = pointing.At(Quaternion.Euler(-10f * Settle(0.18f, 0.6f, p), (seed & 1) == 0 ? 38f : -38f, 0f) * Facing(Vector3.down, Vector3.forward), Vector3.zero);
                break;
            default:
            {
                HandPose fist = Fist.At(Facing(Vector3.right, Vector3.forward), Vector3.zero);
                int thrown = (seed & 0x7fffffff) % 3;
                shown = HandPose.Lerp(fist, fist.With(thrown == 0 ? Fist : thrown == 1 ? Flat : twoFingers), Ease(Shown - 0.03f, Shown + 0.03f, p));
                // Shaken on its side, then held up palm out
                shown.turn = Quaternion.Slerp(Quaternion.Euler(-22f * Shakes(p), 0f, 0f) * fist.turn, Facing(Vector3.forward, Vector3.up), Ease(Shown - 0.04f, Shown + 0.04f, p));
                break;
            }
        }
        return HandPose.Lerp(ready, shown, CelebrateRaise(p));
    }

    #endregion
}
