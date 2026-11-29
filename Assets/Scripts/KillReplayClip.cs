using System.Collections.Generic;
using UnityEngine;

// Short host-side pose history. Only the killer and victim are reconstructed for playback.
internal sealed class KillReplayClip
{
    public const int FrameCount = 11;
    public const int SampleTicks = 12;
    private const int LaunchOffset = FrameCount * 3;
    private const int WeaponOffset = LaunchOffset + 6;
    // Three tick samples per Vector3. Each integer fits exactly in a float.
    public const int DataLength = WeaponOffset + (WindowTicks + 3) / 3;
    public const float LeadIn = 3f;
    public const float Aftermath = 0.45f;
    public const float Duration = LeadIn + Aftermath;
    public const float SlowMotionStart = LeadIn - 1f;
    private const float SlowMotionSpeed = 0.25f;
    private const float RampIn = 0.8f;
    private const float RampOut = 0.4f;
    private const float RampSpeed = (1f + SlowMotionSpeed) * 0.5f;
    private const float HoldStart = SlowMotionStart + RampIn * RampSpeed;
    private const float HoldEnd = Duration - RampOut * RampSpeed;
    private const float HoldTime = (HoldEnd - HoldStart) / SlowMotionSpeed;
    public const float FinalDuration = SlowMotionStart + RampIn + HoldTime + RampOut;

    public static float FinalPlaybackTime(float elapsed)
    {
        if (elapsed <= SlowMotionStart) return elapsed;
        elapsed -= SlowMotionStart;
        if (elapsed < RampIn) return SlowMotionStart + RampDistance(elapsed, RampIn, 1f, SlowMotionSpeed);
        elapsed -= RampIn;
        if (elapsed < HoldTime) return HoldStart + elapsed * SlowMotionSpeed;
        elapsed = Mathf.Min(elapsed - HoldTime, RampOut);
        return HoldEnd + RampDistance(elapsed, RampOut, SlowMotionSpeed, 1f);
    }

    private static float RampDistance(float elapsed, float length, float fromSpeed, float toSpeed)
    {
        // Integrate a smoothstep speed curve to get continuous position and speed at each boundary.
        float t = elapsed / length;
        return fromSpeed * elapsed + (toSpeed - fromSpeed) * length * t * t * t * (1f - 0.5f * t);
    }

    public const int WindowTicks = (FrameCount - 1) * SampleTicks;
    // Reserve room for one trigger pull per participant per tick. Spare slots carry extra pellets.
    public const int MaxShots = (WindowTicks + 1) * 2;
    public Vector3[] Frames;
    public Vector4[] Shots;
    public int VictimGunForm;
    public int DeathFlags;
    public bool Headshot => (DeathFlags & 1) != 0;
    public bool CapDrops => (DeathFlags & 2) != 0;
    public Vector3 CapLanding => Frames[LaunchOffset + 3];

    public void SetCapLanding(Vector3 landing)
    {
        DeathFlags |= 2;
        Frames[LaunchOffset + 3] = landing;
    }
    public Vector3 LaunchPosition => Frames[LaunchOffset + 4];
    public float LaunchYaw => Frames[LaunchOffset + 5].x;
    public int LaunchSeed => (int)Frames[LaunchOffset + 5].y;

    public void SetLaunchPose(Vector3 position, float yaw, int seed)
    {
        Frames[LaunchOffset + 4] = position;
        Frames[LaunchOffset + 5] = new Vector3(yaw, seed, 0f);
    }

    public Vector3 Impact;
    public Vector3 DeathVelocity => Frames[LaunchOffset];
    public Vector3 DeathImpulse => Frames[LaunchOffset + 1];
    public Vector3 DeathHitOffset => Frames[LaunchOffset + 2];

    public void SetDeathLaunch(Vector3 velocity, Vector3 direction, Vector3 hitOffset, float knockback)
    {
        Frames[LaunchOffset] = velocity;
        Frames[LaunchOffset + 1] = direction.normalized * knockback;
        Frames[LaunchOffset + 2] = hitOffset;
    }
    public int Killer;
    public int Victim;
    public int GunForm;
    public bool Grenade;

    public struct Pose
    {
        public Vector3 Eye, Position;
        public float Pitch, Yaw;
        public bool Crouched, Sliding, Aiming;
        public int GunForm;
    }

    public sealed class History
    {
        private const int Capacity = (FrameCount - 1) * SampleTicks + 1;
        private readonly Pose[] poses = new Pose[Capacity];
        private readonly int[] ticks = new int[Capacity];
        private int next, count;
        private readonly Queue<Shot> shots = new Queue<Shot>();

        private struct Shot
        {
            public int Tick, Form, Contact;
            public bool ExtraPellet;
            public Vector3 Impact;
        }

        public void RecordShot(int tick, int form, Vector3 impact, ShotEffects.Surface surface, Vector3 normal, bool extraPellet = false)
        {
            while (shots.Count > 0 && tick - shots.Peek().Tick > WindowTicks) shots.Dequeue();
            shots.Enqueue(new Shot { Tick = tick, Form = form, Impact = impact, ExtraPellet = extraPellet, Contact = PackContact(surface, normal) });
        }

        public void CopyShots(List<Vector4> destination, int killTick, bool victim)
        {
            foreach (Shot shot in shots)
            {
                int frameTick = shot.Tick - killTick + WindowTicks;
                if (frameTick < 0 || frameTick > WindowTicks) continue;

                Vector3 end = shot.Impact;
                // Low bit identifies the shooter, then the clip tick, then the gun form.
                int packed = (shot.Form * (WindowTicks + 1) + frameTick) * 2 + (victim ? 1 : 0);
                packed += shot.Contact * ContactStride;
                if (shot.ExtraPellet) packed |= ExtraPelletFlag;
                destination.Add(new Vector4(end.x, end.y, end.z, packed));
            }
        }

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

    // Four forms x 121 ticks x two shooters fit below 1024. The upper bits store
    // the small surface effect and its dominant normal, exactly representable in a float.
    private const int ContactStride = 1024;
    private const int ExtraPelletFlag = 1 << 16;
    public static bool ExtraPellet(Vector4 shot) => ((int)shot.w & ExtraPelletFlag) != 0;
    private static int Contact(Vector4 shot) => ((int)shot.w & (ExtraPelletFlag - 1)) / ContactStride;
    private static int PackContact(ShotEffects.Surface surface, Vector3 normal)
    {
        if (surface == ShotEffects.Surface.Default) return 0;
        int axis = Mathf.Abs(normal.x) > Mathf.Abs(normal.y) ? 0 : 1;
        if (Mathf.Abs(normal.z) > Mathf.Abs(normal[axis])) axis = 2;
        return (int)surface * 6 + axis * 2 + (normal[axis] < 0f ? 1 : 0);
    }

    public static ShotEffects.Surface ShotSurface(Vector4 shot) => (ShotEffects.Surface)(Contact(shot) / 6);
    public static Vector3 ShotNormal(Vector4 shot)
    {
        int face = Contact(shot) % 6;
        Vector3 normal = Vector3.zero;
        normal[face / 2] = face % 2 == 0 ? 1f : -1f;
        return normal;
    }

    public static int ShotTick(Vector4 shot) => ((int)shot.w % ContactStride) / 2 % (WindowTicks + 1);
    public static int ShotForm(Vector4 shot) => ((int)shot.w % ContactStride) / 2 / (WindowTicks + 1);
    public static bool VictimShot(Vector4 shot) => ((int)shot.w & 1) != 0;

    public static KillReplayClip Capture(Player killer, Player victim, int tick, Vector3 impact, Vector3? shotAngles, Vector3? shotOrigin, bool grenade, bool headshot, Pose? shotVictim)
    {
        var clip = new KillReplayClip
        {
            Frames = new Vector3[DataLength],
            Impact = impact,
            Killer = killer.ActorId,
            Victim = victim.ActorId,
            GunForm = killer.ReplayGunForm,
            VictimGunForm = victim.ReplayGunForm,
            DeathFlags = headshot ? 1 : 0,
            Grenade = grenade
        };

        Pose killerNow = killer.ReplayPose;
        Pose victimNow = victim.ReplayPose;
        for (int i = 0; i < FrameCount; i++)
        {
            bool last = i == FrameCount - 1;
            int sampleTick = tick - (FrameCount - 1 - i) * SampleTicks;
            Pose view = last ? killerNow : killer.ReplayHistory.At(sampleTick, killerNow);
            Pose target = last ? (shotVictim ?? victimNow) : victim.ReplayHistory.At(sampleTick, victimNow);
            int offset = i * 3;
            clip.Frames[offset] = last && shotOrigin.HasValue ? shotOrigin.Value : view.Eye;
            clip.Frames[offset + 1] = target.Position;
            float targetYaw = Mathf.Repeat(target.Yaw, 360f) + (target.Crouched ? 360f : 0f);
            // Add a full turn to carry aim/crouch flags without changing the angles.
            float pitch = last && shotAngles.HasValue ? shotAngles.Value.x : view.Pitch;
            float yaw = last && shotAngles.HasValue ? shotAngles.Value.y : view.Yaw;
            clip.Frames[offset + 2] = new Vector3(pitch + (view.Aiming ? 360f : 0f), yaw, targetYaw);
        }
        for (int i = 0; i <= WindowTicks; i++)
        {
            int sample = tick - WindowTicks + i;
            Pose attacker = i == WindowTicks ? killerNow : killer.ReplayHistory.At(sample, killerNow);
            Pose defender = i == WindowTicks ? victimNow : victim.ReplayHistory.At(sample, victimNow);
            clip.SetWeaponSample(i, attacker.GunForm, defender.GunForm, defender.Pitch, defender.Crouched, defender.Sliding);
        }
        return clip;
    }

    internal void SetWeaponSample(int tick, int killerForm, int victimForm, float victimPitch, bool crouched, bool sliding)
    {
        int pitch = Mathf.RoundToInt((Mathf.Clamp(Mathf.DeltaAngle(0f, victimPitch), -90f, 90f) + 90f) * 16f);
        int packed = (sliding ? 1 << 21 : 0) | (crouched ? 1 << 20 : 0) | (pitch << 8) | ((victimForm + 1) << 4) | (killerForm + 1);
        Frames[WeaponOffset + tick / 3][tick % 3] = packed;
    }

    private int WeaponSample(int tick) => (int)Frames[WeaponOffset + tick / 3][tick % 3];

    internal int FormAt(int tick, bool victim)
    {
        int packed = WeaponSample(tick);
        return ((victim ? packed >> 4 : packed) & 15) - 1;
    }

    internal float VictimPitchAt(int tick) => ((WeaponSample(tick) >> 8) & 4095) / 16f - 90f;
    internal bool VictimCrouchedAt(int tick) => (WeaponSample(tick) & (1 << 20)) != 0;
    internal bool VictimSlidingAt(int tick) => (WeaponSample(tick) & (1 << 21)) != 0;

    public void CaptureShots(History killer, History victim, int tick)
    {
        var shots = new List<Vector4>();
        killer.CopyShots(shots, tick, false);
        victim.CopyShots(shots, tick, true);
        shots.Sort((a, b) => ShotTick(a).CompareTo(ShotTick(b)));
        // Keep every trigger pull and the most recent extra pellets if the clip is full.
        int excess = shots.Count - MaxShots;
        if (excess > 0)
            shots.RemoveAll(shot => ExtraPellet(shot) && excess-- > 0);
        Shots = shots.ToArray();
        // Weapon and player simulation can record in different orders within one tick.
        // The fired form is authoritative for the shooter on that tick.
        foreach (Vector4 shot in Shots)
        {
            int sampleTick = ShotTick(shot);
            int shift = VictimShot(shot) ? 4 : 0;
            int packed = WeaponSample(sampleTick);
            Frames[WeaponOffset + sampleTick / 3][sampleTick % 3] = (packed & ~(15 << shift)) | ((ShotForm(shot) + 1) << shift);
        }
    }
}
