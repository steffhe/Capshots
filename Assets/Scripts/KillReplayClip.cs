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
    private const int AnimationOffset = WeaponOffset + (WindowTicks + 3) / 3;
    private const int TimelineOffset = AnimationOffset + WindowTicks + 1;
    // One weapon-mount sample per killer tick. Pose flags share the action sample's spare bits.
    private const int HandlingOffset = TimelineOffset + 2;
    public const int DataLength = HandlingOffset + WindowTicks + 1;
    internal int KillerStart => (int)Frames[TimelineOffset].x;
    internal int VictimStart => (int)Frames[TimelineOffset].y;
    internal float StartTime => KillerStart * (LeadIn / WindowTicks);
    internal float FinalStart
    {
        get
        {
            if (StartTime <= SlowMotionStart) return StartTime;
            float low = SlowMotionStart, high = FinalDuration;
            for (int i = 0; i < 22; i++)
            {
                float mid = (low + high) * 0.5f;
                if (FinalPlaybackTime(mid) < StartTime) low = mid;
                else high = mid;
            }
            return high;
        }
    }

    internal void SetStickInterval(int start, int end, float fuse)
        => Frames[TimelineOffset + 1] = new Vector3(start, end, fuse);
    internal Vector3 StickInterval => Frames[TimelineOffset + 1];
    // Each trigger adds its eye, authoritative muzzle and angles/key, once for all its pellets.
    public const int MaxFrameData = DataLength + 3 * MaxShots;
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
    public int VictimBody;
    public Vector3[] GrenadePath = System.Array.Empty<Vector3>();

    public struct Pose
    {
        public Vector3 Eye, Position;
        public float Pitch, Yaw;
        public bool Crouched, Sliding;
        public int GunForm, Animation;
        public GunHandling.Motion Handling;
    }

    internal static int PackAnimation(float energy, float reload, float morph, int previousForm)
    {
        int cell = Mathf.RoundToInt(Mathf.Clamp01(energy) * 127f);
        int swap = reload < 0f ? 0 : 1 + Mathf.RoundToInt(Mathf.Clamp01(reload) * 126f);
        int change = morph < 0f ? 0 : 1 + Mathf.RoundToInt(Mathf.Clamp01(morph) * 126f);
        return cell | (swap << 7) | (change << 14) | (((previousForm + 1) & 7) << 21);
    }

    internal int AnimationAt(int tick, bool victim) => (int)Frames[AnimationOffset + tick][victim ? 1 : 0];
    internal static float Phase(int packed, int shift) => (((packed >> shift) & 127) - 1) / 126f;

    internal int ActionsAt(int tick, bool victim)
        => ((int)Frames[AnimationOffset + tick].z >> (victim ? 9 : 0)) & 511;

    internal GunHandling.Motion HandlingAt(int tick)
    {
        int flags = (int)Frames[AnimationOffset + tick].z >> 18;
        return new GunHandling.Motion
        {
            velocity = Frames[HandlingOffset + tick],
            grounded = (flags & 1) != 0,
            sprinting = (flags & 2) != 0,
            sliding = (flags & 4) != 0,
        };
    }

    public enum ContactKind { Miss, Scenery, Drone, Field }

    internal struct FirePose
    {
        public Vector3 Eye, Muzzle, Angles;
        public bool AimedShot;
        public int Tick;
    }

    public sealed class History
    {
        private const int Capacity = (FrameCount - 1) * SampleTicks + 1;
        private readonly Pose[] poses = new Pose[Capacity];
        private readonly int[] ticks = new int[Capacity];
        private int next, count;
        public int FirstTick(int fallback) => count == 0 ? fallback : ticks[(next - count + Capacity) % Capacity];

        // Written after Weapon simulates input, independently of Player simulation order.
        private readonly int[] actionTicks = new int[Capacity + 1];
        private readonly int[] actions = new int[Capacity + 1];
        public void RecordActions(int tick, bool aim, float cook, float release)
        {
            int index = (int)((uint)tick % (uint)actions.Length);
            int hand = cook >= 0f ? 1 + Mathf.RoundToInt(Mathf.Clamp01(cook) * 126f) :
                release >= 0f ? 128 + Mathf.RoundToInt(Mathf.Clamp01(release) * 126f) : 0;
            actions[index] = hand | (aim ? 256 : 0);
            actionTicks[index] = tick;
        }

        public int ActionsAt(int tick)
        {
            int index = (int)((uint)tick % (uint)actions.Length);
            return actionTicks[index] == tick ? actions[index] : 0;
        }
        private readonly Queue<Shot> shots = new Queue<Shot>();

        private readonly Queue<FirePose> triggers = new Queue<FirePose>();

        public void RecordTrigger(int tick, Vector3 eye, Vector3 muzzle, float pitch, float yaw, bool aiming)
        {
            while (triggers.Count > 0 && tick - triggers.Peek().Tick > WindowTicks) triggers.Dequeue();
            triggers.Enqueue(new FirePose { Tick = tick, AimedShot = aiming, Eye = eye, Muzzle = muzzle, Angles = new Vector3(pitch, yaw, 0f) });
        }

        public void CopyTriggers(List<Vector3> frames, int killTick, bool victim)
        {
            foreach (FirePose pose in triggers)
            {
                int tick = pose.Tick - killTick + WindowTicks;
                if (tick < 0 || tick > WindowTicks) continue;
                // A cell swap can start after the trigger on the same tick.
                int aimBit = victim ? 1 << 17 : 1 << 8;
                Vector3 state = frames[AnimationOffset + tick];
                state.z = pose.AimedShot ? (int)state.z | aimBit : (int)state.z & ~aimBit;
                frames[AnimationOffset + tick] = state;
                frames.Add(pose.Eye);
                frames.Add(pose.Muzzle);
                frames.Add(new Vector3(pose.Angles.x, pose.Angles.y, tick * 2 + (victim ? 1 : 0)));
            }
        }

        private struct Shot
        {
            public int Tick, Form, Contact;
            public bool ExtraPellet;
            public Vector3 Impact;
        }

        public void RecordShot(int tick, int form, Vector3 impact, ShotEffects.Surface surface, Vector3 normal, ContactKind kind, bool extraPellet = false)
        {
            while (shots.Count > 0 && tick - shots.Peek().Tick > WindowTicks) shots.Dequeue();
            shots.Enqueue(new Shot { Tick = tick, Form = form, Impact = impact, ExtraPellet = extraPellet, Contact = PackContact(surface, normal, kind) });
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
            int last = (next - 1 + Capacity) % Capacity;
            if (count > 0 && ticks[last] == tick)
            {
                poses[last] = pose;
                return;
            }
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
    // the contact type, surface and quantized normal, exactly representable in a float.
    private const int ContactStride = 1024;
    private const int ExtraPelletFlag = 1 << 23;
    public static bool ExtraPellet(Vector4 shot) => ((int)shot.w & ExtraPelletFlag) != 0;
    private static int Contact(Vector4 shot) => ((int)shot.w & (ExtraPelletFlag - 1)) / ContactStride;
    private static int PackContact(ShotEffects.Surface surface, Vector3 normal, ContactKind kind)
    {
        if (kind == ContactKind.Miss) return 0;
        int material = kind == ContactKind.Drone ? 5 : kind == ContactKind.Field ? 6 : 1 + (int)surface;
        // Octahedral encoding preserves sloped surfaces in ten bits.
        normal /= Mathf.Max(0.00001f, Mathf.Abs(normal.x) + Mathf.Abs(normal.y) + Mathf.Abs(normal.z));
        Vector2 uv = new Vector2(normal.x, normal.y);
        if (normal.z < 0f)
            uv = new Vector2((1f - Mathf.Abs(normal.y)) * Mathf.Sign(normal.x),
                (1f - Mathf.Abs(normal.x)) * Mathf.Sign(normal.y));
        int x = Mathf.RoundToInt((uv.x + 1f) * 15.5f);
        int y = Mathf.RoundToInt((uv.y + 1f) * 15.5f);
        return material | (x << 3) | (y << 8);
    }

    public static ContactKind Kind(Vector4 shot)
    {
        int material = Contact(shot) & 7;
        return material == 0 ? ContactKind.Miss : material == 5 ? ContactKind.Drone :
            material == 6 ? ContactKind.Field : ContactKind.Scenery;
    }

    public static ShotEffects.Surface ShotSurface(Vector4 shot) =>
        Kind(shot) == ContactKind.Scenery ? (ShotEffects.Surface)((Contact(shot) & 7) - 1) : ShotEffects.Surface.Default;

    public static Vector3 ShotNormal(Vector4 shot)
    {
        int packed = Contact(shot);
        float x = ((packed >> 3) & 31) / 15.5f - 1f;
        float y = ((packed >> 8) & 31) / 15.5f - 1f;
        float z = 1f - Mathf.Abs(x) - Mathf.Abs(y);
        if (z < 0f)
            return new Vector3((1f - Mathf.Abs(y)) * Mathf.Sign(x), (1f - Mathf.Abs(x)) * Mathf.Sign(y), z).normalized;
        return new Vector3(x, y, z).normalized;
    }

    public static int ShotTick(Vector4 shot) => ((int)shot.w % ContactStride) / 2 % (WindowTicks + 1);
    public static int ShotForm(Vector4 shot) => ((int)shot.w % ContactStride) / 2 / (WindowTicks + 1);
    public static bool VictimShot(Vector4 shot) => ((int)shot.w & 1) != 0;

    public static KillReplayClip Capture(int killerActor, History history, Pose killerNow, Player victim, int tick, Vector3 impact, Vector3? shotAngles, Vector3? shotOrigin, bool grenade, bool headshot, Pose? shotVictim)
    {
        var clip = new KillReplayClip
        {
            Frames = new Vector3[DataLength],
            Impact = impact,
            Killer = killerActor,
            Victim = victim.ActorId,
            VictimBody = (int)victim.Object.Id.Raw,
            GunForm = killerNow.GunForm,
            VictimGunForm = victim.ReplayGunForm,
            DeathFlags = headshot ? 1 : 0,
            Grenade = grenade
        };

        int windowStart = tick - WindowTicks;
        clip.Frames[TimelineOffset] = new Vector3(
            Mathf.Clamp(history.FirstTick(tick) - windowStart, 0, WindowTicks),
            Mathf.Clamp(victim.ReplayHistory.FirstTick(tick) - windowStart, 0, WindowTicks), 0f);
        Pose victimNow = victim.ReplayPose;
        for (int i = 0; i < FrameCount; i++)
        {
            bool last = i == FrameCount - 1;
            int sampleTick = tick - (FrameCount - 1 - i) * SampleTicks;
            Pose view = last ? killerNow : history.At(sampleTick, killerNow);
            Pose target = last ? (shotVictim ?? victimNow) : victim.ReplayHistory.At(sampleTick, victimNow);
            int offset = i * 3;
            clip.Frames[offset] = last && shotOrigin.HasValue ? shotOrigin.Value : view.Eye;
            clip.Frames[offset + 1] = target.Position;
            float pitch = last && shotAngles.HasValue ? shotAngles.Value.x : view.Pitch;
            float yaw = last && shotAngles.HasValue ? shotAngles.Value.y : view.Yaw;
            clip.Frames[offset + 2] = new Vector3(pitch, yaw, target.Yaw);
        }
        for (int i = 0; i <= WindowTicks; i++)
        {
            int sample = tick - WindowTicks + i;
            Pose attacker = i == WindowTicks ? killerNow : history.At(sample, killerNow);
            Pose defender = i == WindowTicks ? victimNow : victim.ReplayHistory.At(sample, victimNow);
            GunHandling.Motion motion = attacker.Handling;
            int handlingFlags = (motion.grounded ? 1 : 0) | (motion.sprinting ? 2 : 0) | (motion.sliding ? 4 : 0);
            clip.Frames[AnimationOffset + i] = new Vector3(attacker.Animation, defender.Animation, handlingFlags << 18);
            clip.Frames[HandlingOffset + i] = motion.velocity;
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
        for (int i = 0; i <= WindowTicks; i++)
        {
            int sample = tick - WindowTicks + i;
            int flags = (int)Frames[AnimationOffset + i].z & ~((1 << 18) - 1);
            Frames[AnimationOffset + i].z = flags | killer.ActionsAt(sample) | (victim.ActionsAt(sample) << 9);
        }
        var frames = new List<Vector3>(Frames);
        killer.CopyTriggers(frames, tick, false);
        victim.CopyTriggers(frames, tick, true);
        Frames = frames.ToArray();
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
