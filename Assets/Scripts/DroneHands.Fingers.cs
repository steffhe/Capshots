using UnityEngine;

// DroneHands' fingers: picks each hand's pose (HandMoves) from the same winning action as its position, blends
// between actions, swaps in the still mesh far away, and finds the edge a snatched cap is held by. Cosmetic only.
public partial class DroneHands
{
    private enum Act { Rest, Grab, Reload, Cook, Throw, Celebrate, Idle }

    // Seconds to blend from whatever the hand was doing into another action
    private const float ActFade = 0.06f;
    // Metres: one still mesh beyond Far, fingers again within Near, further through a scope
    private const float FarHand = 11f, NearHand = 9f;
    // How far a hand resting on the gun reaches from its palm's middle
    private const float RestReach = 0.085f * HandRig.Scale;

    private readonly HandPose[] readyPoses = new HandPose[2], fadeFrom = new HandPose[2], morphFrom = new HandPose[2];
    private readonly float[] fade = { 1f, 1f };
    // The outer fingers' trailing curl (HandMoves.Trail)
    private readonly float[] trail = new float[2];
    private readonly Act[] acts = new Act[2];
    private bool posed;
    // Seconds since each hand last took hold of the gun (HandMoves.Regrip)
    private readonly float[] gripped = { 10f, 10f };

    // Set by the awards screen from its own clock: 0 to 1 through a gesture (DroneHands.Variants.cs), or -1. Any other action wins.
    internal float CelebrateProgress { get; set; } = -1f;

    // How the hands rest on the gun just fitted. Keeps the old poses, which the change of form blends from.
    private void FitFingers(GameObject gun)
    {
        GunModel model = gun.GetComponent<GunModel>();
        if (model != null) shownForm = model.Form;
        for (int i = 0; i < 2; i++)
        {
            readyPoses[i] = model != null ? HandMoves.Ready(model.Form, i == 1, gunGrips[i]) : HandMoves.Plain(i == 1);
            morphFrom[i] = posed ? drawn[i].Shown : readyPoses[i];
        }
    }

    private void PoseFingers(int i, Act act, float p, float time, float dt, float lastShot)
    {
        gripped[i] = morph != null && morph.Progress < 1f ? 0f : gripped[i] + dt;
        HandPose rest = unarmed ? Fists(i, act, time) : Resting(i, act, time, lastShot), pose;
        switch (act)
        {
            case Act.Grab:
                pose = grabKind == GrabKind.Shove ? HandMoves.Shove(p, rest, shoveVariant)
                    : grabKind == GrabKind.Snatch ? HandMoves.Snatch(p, rest, CapHoldPoint(p), snatchVariant) : HandMoves.Miss(p, rest, missVariant);
                break;
            case Act.Reload: pose = HandMoves.Reload(p, rest, reloadVariant); break;
            case Act.Cook: pose = HandMoves.Cook(p, rest, grenadeVariant); break;
            case Act.Throw: pose = HandMoves.Throw(p, rest); break;
            case Act.Celebrate: pose = HandMoves.Gesture(ShownGesture, i == 1, p, rest, GestureSeed); break;
            case Act.Idle: pose = HandMoves.Idle(idle, p, rest); break;
            default: pose = rest; break;
        }
        // Actions start and end at rest, so this only shows when one is cut short or cuts in
        if (act != acts[i])
        {
            acts[i] = act;
            if (act == Act.Rest) gripped[i] = 0f;
            fadeFrom[i] = drawn[i].Shown;
            fade[i] = posed ? 0f : 1f;
        }
        if (!posed) trail[i] = pose.knuckle;
        pose = HandMoves.Trail(pose, ref trail[i], dt);
        fade[i] = Mathf.Min(1f, fade[i] + dt / ActFade);
        drawn[i].Pose(fade[i] < 1f ? HandPose.Lerp(fadeFrom[i], pose, Mathf.SmoothStep(0f, 1f, fade[i])) : pose);
    }

    // Empty fists clench and loosen, one after the other
    private HandPose Fists(int i, Act act, float time)
    {
        HandPose pose = HandMoves.Bare(i == 1);
        return act == Act.Rest && !GameSettings.ReducedMotion ? HandMoves.Loosen(pose, 0.8f * HandMoves.Flex(time + phase - i * 0.45f)) : pose;
    }

    private HandPose Resting(int i, Act act, float time, float lastShot)
    {
        HandPose pose = readyPoses[i];
        if (morph != null)
        {
            // Lets go a little while the gun changes under it, and settles on the new hold
            float change = morph.Progress;
            pose = HandPose.Lerp(morphFrom[i], pose, HandMoves.Ease(0.2f, 0.85f, change));
            return i == 1 ? HandMoves.Switch(change, pose, switchVariant) : HandMoves.Loosen(pose, Mathf.Sin(Mathf.PI * change) * 0.2f);
        }
        float shot = lastShot >= 0f ? time - lastShot : 100f;
        // The trigger finger pulls; the rest of the grip stays planted
        if (i == 0) pose.first += 0.2f * Mathf.Exp(-Mathf.Max(0f, shot) * 18f);
        if (GameSettings.ReducedMotion || act != Act.Rest) return pose;
        if (shot > 0.3f) pose = HandMoves.Lifted(pose, 0.3f * HandMoves.Regrip(gripped[i], 0), 0.3f * HandMoves.Regrip(gripped[i], 1), 0.3f * HandMoves.Regrip(gripped[i], 2));
        if (shot < 1.5f || AimingNow()) return pose;
        // Never quite still: each finger eases off and back in its own time
        float t = time + phase + i * 2f;
        pose = HandMoves.Lifted(pose, 0.05f * Mathf.Max(0f, Mathf.Sin(t * 1.7f)), 0.04f * Mathf.Max(0f, Mathf.Sin(t * 1.1f + 1f)), 0.06f * Mathf.Max(0f, Mathf.Sin(t * 1.4f + 2f)));
        // The trigger finger stretches now and then
        if (i == 0) pose.first -= 0.25f * HandMoves.Flex(time + phase + 3f);
        else
        {
            // A ripple: the finger by the thumb follows the others
            float flex = HandMoves.Flex(time + phase);
            pose = HandMoves.Loosen(pose, 0.5f * flex);
            pose.first += 0.2f * (flex - HandMoves.Flex(time + phase - 0.16f));
            pose = HandMoves.Lifted(pose, 0.3f * HandMoves.Drum(time + phase, 0), 0.3f * HandMoves.Drum(time + phase, 1), 0.3f * HandMoves.Drum(time + phase, 2));
        }
        return pose;
    }

    private bool AimingNow() => ReplayClock != null ? ReplayClock.Aiming : weapon != null && weapon.isAiming;

    // Full fingers for your own hands, menus and replays, and for any hand that's doing something
    private void RefreshDetail(bool busy)
    {
        bool simple = false;
        if (player != null && !player.IsLocal && !busy)
        {
            Camera view = Manager.ViewCamera;
            if (view != null)
            {
                float zoom = Mathf.Max(1f, Mathf.Tan(GameSettings.DefaultFov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad));
                float limit = (drawn[0].Simple ? NearHand : FarHand) * zoom;
                simple = (player.transform.position - view.transform.position).sqrMagnitude > limit * limit;
            }
        }
        foreach (DroneHand hand in drawn) hand.SetSimple(simple);
    }

    #region The snatched cap's edge

    // Where the fingers hold the cap, in its head's units (radius 0.5) with that side turned to +z, and which way
    // that side faces on the cap (degrees)
    private Vector3 capHold;
    private float capHoldAngle;
    // The top of its crown, which stands on a raised finger
    private float capTop;

    // The tip of a cap's visor, else the edge of a hat's brim, else the lower rim of whatever it is
    private void MeasureCapHold()
    {
        capHoldAngle = 0f;
        capHold = new Vector3(0f, 0.06f, 0.5f);
        capTop = 0.5f;
        foreach (Renderer r in heldCap.GetComponentsInChildren<Renderer>(true))
        {
            Bounds b = r.localBounds;
            for (int i = 0; i < 8; i++)
                capTop = Mathf.Max(capTop, heldCap.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)))).y);
        }
        capTop = Mathf.Min(capTop, 1.1f);
        foreach (Renderer r in heldCap.GetComponentsInChildren<Renderer>(true))
        {
            if (r.name != "Brim" && r.name != "Peak") continue;
            Bounds local = r.localBounds;
            Bounds bounds = new Bounds(heldCap.InverseTransformPoint(r.transform.TransformPoint(local.center)), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                bounds.Encapsulate(heldCap.InverseTransformPoint(r.transform.TransformPoint(corner)));
            }
            Vector3 middle = bounds.center;
            if (new Vector2(middle.x, middle.z).magnitude > 0.2f) capHoldAngle = Mathf.Atan2(middle.x, middle.z) * Mathf.Rad2Deg;
            float reach = Mathf.Abs(Mathf.Cos(capHoldAngle * Mathf.Deg2Rad)) > 0.7f
                ? Mathf.Abs(middle.z) + bounds.extents.z : Mathf.Abs(middle.x) + bounds.extents.x;
            capHold = new Vector3(0f, Mathf.Lerp(bounds.min.y, middle.y, 0.7f), Mathf.Clamp(reach - 0.06f, 0.45f, 1f));
            return;
        }
    }

    private float HeldScale => unarmed ? UnarmedCapScale : HeldCapScale;
    private static readonly Vector3 CapRest = new Vector3(0f, Size * 0.55f, 0f);

    // That edge from the hand's tracked point, with the cap full size in its place over the hand
    private Vector3 CapHoldPoint(float p) => CapRest + Quaternion.Euler(0f, HandMoves.CapYaw(p, snatchVariant), 0f) * (capHold * HeldScale);

    #endregion
}
