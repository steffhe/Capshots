using UnityEngine;

// Short host-side pose history. Only the killer and victim are reconstructed for playback.
internal sealed class KillReplayClip
{
    public const int FrameCount = 9;
    public const int SampleTicks = 10;
    public const int DataLength = FrameCount * 3;
    public const float LeadIn = 2f;
    public const float Aftermath = 0.45f;
    public const float Duration = LeadIn + Aftermath;
    public const float SlowMotionStart = LeadIn - 0.55f;
    public const float SlowMotionSpeed = 0.65f;
    public const float FinalDuration = SlowMotionStart + (Duration - SlowMotionStart) / SlowMotionSpeed;

    public Vector3[] Frames;
    public Vector3 Impact;
    public int Killer;
    public int Victim;
    public int GunForm;
    public bool Grenade;

    public struct Pose
    {
        public Vector3 Eye, Position;
        public float Pitch, Yaw;
        public bool Crouched, Aiming;
    }

    public sealed class History
    {
        private const int Capacity = (FrameCount - 1) * SampleTicks + 1;
        private readonly Pose[] poses = new Pose[Capacity];
        private readonly int[] ticks = new int[Capacity];
        private int next, count;

        public void Record(int tick, Pose pose)
        {
            poses[next] = pose;
            ticks[next] = tick;
            next = (next + 1) % Capacity;
            count = Mathf.Min(count + 1, Capacity);
        }

        public Pose At(int tick, Pose current)
        {
            for (int i = 1; i <= count; i++)
            {
                int index = (next - i + Capacity) % Capacity;
                if (ticks[index] <= tick || i == count) return poses[index];
            }
            return current;
        }
    }

    public static KillReplayClip Capture(Player killer, Player victim, int tick, Vector3 impact, Vector3? shotAngles, Vector3? shotOrigin, bool grenade)
    {
        var clip = new KillReplayClip
        {
            Frames = new Vector3[DataLength],
            Impact = impact,
            Killer = killer.ActorId,
            Victim = victim.ActorId,
            GunForm = killer.ReplayGunForm,
            Grenade = grenade
        };

        Pose killerNow = killer.ReplayPose;
        Pose victimNow = victim.ReplayPose;
        for (int i = 0; i < FrameCount; i++)
        {
            bool last = i == FrameCount - 1;
            int sampleTick = tick - (FrameCount - 1 - i) * SampleTicks;
            Pose view = last ? killerNow : killer.ReplayHistory.At(sampleTick, killerNow);
            Pose target = last ? victimNow : victim.ReplayHistory.At(sampleTick, victimNow);
            int offset = i * 3;
            clip.Frames[offset] = last && shotOrigin.HasValue ? shotOrigin.Value : view.Eye;
            clip.Frames[offset + 1] = target.Position;
            float targetYaw = Mathf.Repeat(target.Yaw, 360f) + (target.Crouched ? 360f : 0f);
            // Add a full turn to carry aim/crouch flags without changing the angles.
            float pitch = last && shotAngles.HasValue ? shotAngles.Value.x : view.Pitch;
            float yaw = last && shotAngles.HasValue ? shotAngles.Value.y : view.Yaw;
            clip.Frames[offset + 2] = new Vector3(pitch + (view.Aiming ? 360f : 0f), yaw, targetYaw);
        }
        return clip;
    }
}
