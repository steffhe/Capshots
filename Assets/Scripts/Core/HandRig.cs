using UnityEngine;

// The drones' floating hands as plain numbers, no scene access: where the joints sit, and a pose (curl, spread,
// thumb, palm) turned into joint rotations. DroneHand puts them on transforms, HandShape builds the meshes round
// them, HandMoves picks the poses. Cosmetic only.
//
// A hand's own space: the origin is the middle of the closed fist, +y out of the back of the hand, +z along the
// straight fingers, the palm faces -y. Written for a right hand, whose thumb is on -x; a left hand mirrors x.
public struct HandPose
{
    // 0 straight to 1 folded into the fist: the three fingers' knuckles and middle joints
    public float knuckle, tip;
    // Added to the finger beside the thumb, and to the outer one
    public float first, outer;
    // 0 side by side to 1 fanned out
    public float spread;
    // The thumb: 0 out to the side to 1 swung across the palm, and its tip's curl
    public float oppose, thumb;
    // Sweeps the thumb from the fingers' side of what it holds (0) back towards the heel of the hand (1)
    public float back;
    // How the visible hand is turned and moved from its tracked point (degrees and metres, in that point's space)
    public Quaternion turn;
    public Vector3 offset;

    public HandPose(float knuckle, float tip, float spread, float oppose, float thumb, float first = 0f, float outer = 0f, float back = 0f)
    {
        this.knuckle = knuckle;
        this.tip = tip;
        this.spread = spread;
        this.oppose = oppose;
        this.thumb = thumb;
        this.first = first;
        this.outer = outer;
        this.back = back;
        turn = Quaternion.identity;
        offset = Vector3.zero;
    }

    public HandPose At(Quaternion turn, Vector3 offset)
    {
        HandPose pose = this;
        pose.turn = turn;
        pose.offset = offset;
        return pose;
    }

    // The same turn and place with other fingers
    public HandPose With(HandPose fingers) => fingers.At(turn, offset);

    public static HandPose Lerp(in HandPose a, in HandPose b, float t)
    {
        t = Mathf.Clamp01(t);
        return new HandPose
        {
            knuckle = Mathf.Lerp(a.knuckle, b.knuckle, t),
            tip = Mathf.Lerp(a.tip, b.tip, t),
            first = Mathf.Lerp(a.first, b.first, t),
            outer = Mathf.Lerp(a.outer, b.outer, t),
            spread = Mathf.Lerp(a.spread, b.spread, t),
            oppose = Mathf.Lerp(a.oppose, b.oppose, t),
            thumb = Mathf.Lerp(a.thumb, b.thumb, t),
            back = Mathf.Lerp(a.back, b.back, t),
            turn = Quaternion.Slerp(a.turn, b.turn, t),
            offset = Vector3.Lerp(a.offset, b.offset, t),
        };
    }
}

public static class HandRig
{
    // The space a hand's props and movements are laid out by, about the unscaled fist's width: the diameter of the floating orb it grew out of
    public const float Size = 0.13f;
    // How much bigger than the measurements here and in HandShape the hand is. What it holds keeps its size.
    public const float Scale = 1.35f;
    public const int Fingers = 3;
    // Palm, then knuckle and tip of each finger from the thumb's side outwards, then the thumb's two
    public const int Palm = 0, ThumbBase = 7, ThumbTip = 8, Bones = 9;

    public static int Knuckle(int finger) => 1 + finger * 2;
    public static int Tip(int finger) => 2 + finger * 2;

    private static readonly Vector3[] knuckles = { new Vector3(-0.033f, 0.008f, 0.034f), new Vector3(0.004f, 0.01f, 0.036f), new Vector3(0.04f, 0.006f, 0.029f) };
    private static readonly float[] knuckleLength = { 0.045f, 0.047f, 0.039f };
    private static readonly float[] tipLength = { 0.041f, 0.043f, 0.036f };
    private static readonly float[] splay = { -17f, 1f, 18f };
    private static readonly Vector3 thumbRoot = new Vector3(-0.045f, -0.012f, -0.014f);
    public const float ThumbBaseLength = 0.044f, ThumbTipLength = 0.041f;
    private const float KnuckleOpen = -6f, KnuckleClosed = 82f, TipOpen = 5f, TipClosed = 102f;
    private const float ThumbOpen = 4f, ThumbClosed = 78f, ThumbSweep = 80f;
    private static readonly Quaternion thumbOut = Quaternion.LookRotation(new Vector3(-0.8f, -0.1f, 0.6f), new Vector3(-0.5f, 0.5f, -0.5f));
    private static readonly Quaternion thumbAcross = Quaternion.LookRotation(new Vector3(0.02f, -0.72f, 0.7f), new Vector3(-1f, -0.1f, -0.1f));

    public static float KnuckleLength(int finger) => knuckleLength[finger];
    public static float TipLength(int finger) => tipLength[finger];

    public static Vector3 Mirror(Vector3 v, bool left) => left ? new Vector3(-v.x, v.y, v.z) : v;
    public static Quaternion Mirror(Quaternion q, bool left) => left ? new Quaternion(q.x, -q.y, -q.z, q.w) : q;

    public static int Parent(int bone) => bone == Palm ? -1 : bone == ThumbBase ? Palm : bone == ThumbTip ? ThumbBase : bone % 2 == 1 ? Palm : bone - 1;

    // Where a joint sits on its parent. Never changes with the pose.
    public static Vector3 JointPosition(int bone, bool left)
    {
        if (bone == Palm) return Vector3.zero;
        if (bone == ThumbBase) return Mirror(thumbRoot * Scale, left);
        if (bone == ThumbTip) return new Vector3(0f, 0f, ThumbBaseLength * Scale);
        int finger = (bone - 1) / 2;
        return bone % 2 == 1 ? Mirror(knuckles[finger] * Scale, left) : new Vector3(0f, 0f, knuckleLength[finger] * Scale);
    }

    // A joint's turn on its parent in this pose (the palm's own turn is the pose's, in either hand)
    public static Quaternion JointRotation(int bone, in HandPose pose, bool left)
    {
        if (bone == Palm) return pose.turn;
        if (bone == ThumbBase) return Mirror(Quaternion.Euler(ThumbSweep * pose.back, 0f, 0f) * Quaternion.SlerpUnclamped(thumbOut, thumbAcross, pose.oppose), left);
        if (bone == ThumbTip) return Quaternion.Euler(Mathf.Lerp(ThumbOpen, ThumbClosed, pose.thumb), 0f, 0f);
        int finger = (bone - 1) / 2;
        float extra = finger == 0 ? pose.first : finger == Fingers - 1 ? pose.outer : 0f;
        if (bone % 2 == 0) return Quaternion.Euler(Mathf.LerpUnclamped(TipOpen, TipClosed, Mathf.Clamp(pose.tip + extra, -0.1f, 1.1f)), 0f, 0f);
        float yaw = splay[finger] * pose.spread;
        return Mirror(Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(Mathf.LerpUnclamped(KnuckleOpen, KnuckleClosed, Mathf.Clamp(pose.knuckle + extra, -0.1f, 1.1f)), 0f, 0f), left);
    }

    // A bone's place in the tracked point's space, its parents' turns included
    public static void Place(int bone, in HandPose pose, bool left, out Vector3 position, out Quaternion rotation)
    {
        if (bone == Palm) { position = pose.offset; rotation = pose.turn; return; }
        Place(Parent(bone), pose, left, out Vector3 at, out Quaternion turn);
        position = at + turn * JointPosition(bone, left);
        rotation = turn * JointRotation(bone, pose, left);
    }

    // The middle of a fingertip's or the thumb tip's pad, in the tracked point's space
    public static Vector3 Pad(int tipBone, in HandPose pose, bool left)
    {
        Place(tipBone, pose, left, out Vector3 at, out Quaternion turn);
        float length = tipBone == ThumbTip ? ThumbTipLength : tipLength[(tipBone - 1) / 2];
        return at + turn * (new Vector3(0f, -HandShape.DigitHeight, length - 0.008f) * Scale);
    }

    // Between the thumb's pad and the nearer two fingers': what the hand pinches
    public static Vector3 Pinch(in HandPose pose, bool left) =>
        (Pad(ThumbTip, pose, left) + (Pad(Tip(0), pose, left) + Pad(Tip(1), pose, left)) * 0.5f) * 0.5f;

    // The offset that puts what the hand pinches on this point, for this turn
    public static HandPose PinchAt(in HandPose fingers, Quaternion turn, Vector3 point, bool left)
    {
        HandPose pose = fingers.At(turn, Vector3.zero);
        pose.offset = point - Pinch(pose, left);
        return pose;
    }
}
