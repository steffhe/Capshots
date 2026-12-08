using System.Collections.Generic;
using UnityEngine;

// Short host-side pose history. The killer and victim are reconstructed for playback, plus up to
// MaxExtras other drones the killer hit or killed in the window (AddExtra), shown as bodies that pop when they die.
internal sealed class KillReplayClip
{
    public const int FrameCount = 11;
    public const int SampleTicks = 12;
    private const int LaunchOffset = FrameCount * 3;
    private const int WeaponOffset = LaunchOffset + 6;
    // Three tick samples per Vector3. Each integer fits exactly in a float.
    private const int AnimationOffset = WeaponOffset + (WindowTicks + 3) / 3;
    private const int TimelineOffset = AnimationOffset + WindowTicks + 1;
    public const int DataLength = TimelineOffset + 2;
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
    // Other drones, appended after the trigger poses; their count is in the timeline's spare slot. Each:
    // (actor, death tick in the clip or -1, headshot), the death push, the position at each frame, the
    // yaws three to a slot, then (first tick in the clip, gun form). A multiple of 3, like trigger poses.
    public const int MaxExtras = 2;
    public const int ExtraLength = 2 + FrameCount + (FrameCount + 2) / 3 + 1;
    public const int MaxFrameData = DataLength + 3 * MaxShots + MaxExtras * ExtraLength;
    internal int ExtraCount => Mathf.Clamp((int)Frames[TimelineOffset].z, 0, Mathf.Min(MaxExtras, (Frames.Length - DataLength) / ExtraLength));
    // Where the trigger poses end and the extras begin
    internal int TriggerEnd => Frames.Length - ExtraCount * ExtraLength;
    private int ExtraOffset(int extra) => TriggerEnd + extra * ExtraLength;
    internal int ExtraActor(int extra) => (int)Frames[ExtraOffset(extra)].x;
    internal int ExtraDeathTick(int extra) => (int)Frames[ExtraOffset(extra)].y;
    internal bool ExtraHeadshot(int extra) => ((int)Frames[ExtraOffset(extra)].z & 1) != 0;
    internal bool ExtraGoldenCap(int extra) => ((int)Frames[ExtraOffset(extra)].z & 2) != 0;
    internal Vector3 ExtraPush(int extra) => Frames[ExtraOffset(extra) + 1];
    internal Vector3 ExtraPosition(int extra, int frame) => Frames[ExtraOffset(extra) + 2 + frame];
    internal float ExtraYaw(int extra, int frame) => Frames[ExtraOffset(extra) + 2 + FrameCount + frame / 3][frame % 3];
    internal int ExtraStart(int extra) => (int)Frames[ExtraOffset(extra) + ExtraLength - 1].x;
    internal int ExtraGunForm(int extra) => (int)Frames[ExtraOffset(extra) + ExtraLength - 1].y;

    // Host, after CaptureShots: another drone in the clip, sampled at the clip's frames. deathTick is
    // the tick it died (or -1 if it lived), push its death impulse.
    internal bool AddExtra(int actor, History history, Pose now, int killTick, int deathTick, bool headshot, Vector3 push, bool goldenCap = false)
    {
        int count = ExtraCount;
        if (count >= MaxExtras || history == null) return false;
        int windowStart = killTick - WindowTicks;
        var data = new Vector3[ExtraLength];
        data[0] = new Vector3(actor, deathTick >= 0 ? Mathf.Clamp(deathTick - windowStart, 0, WindowTicks) : -1, (headshot ? 1 : 0) | (goldenCap ? 2 : 0));
        data[1] = push;
        for (int i = 0; i < FrameCount; i++)
        {
            Pose pose = history.At(windowStart + i * SampleTicks, now);
            data[2 + i] = pose.Position;
            data[2 + FrameCount + i / 3][i % 3] = pose.Yaw;
        }
        int form = history.At(deathTick >= 0 ? deathTick : killTick, now).GunForm;
        data[ExtraLength - 1] = new Vector3(Mathf.Clamp(history.FirstTick(killTick) - windowStart, 0, WindowTicks), form, 0f);
        var frames = new Vector3[Frames.Length + ExtraLength];
        Frames.CopyTo(frames, 0);
        data.CopyTo(frames, Frames.Length);
        frames[TimelineOffset].z = count + 1;
        Frames = frames;
        return true;
    }
    public const float LeadIn = 3f;
    public const float Aftermath = 0.45f;
    public const float Duration = LeadIn + Aftermath;
    public const float SlowMotionStart = LeadIn - 0.65f;
    private const float SlowMotionSpeed = 0.15f;
    private const float RampIn = 0.55f;
    private const float RampSpeed = (1f + SlowMotionSpeed) * 0.5f;
    private const float HoldStart = SlowMotionStart + RampIn * RampSpeed;
    public const float FinalDuration = SlowMotionStart + RampIn + (Duration - HoldStart) / SlowMotionSpeed;

    public static float FinalPlaybackTime(float elapsed)
    {
        if (elapsed <= SlowMotionStart) return elapsed;
        elapsed -= SlowMotionStart;
        if (elapsed < RampIn) return SlowMotionStart + RampDistance(elapsed, RampIn, 1f, SlowMotionSpeed);
        return Mathf.Min(Duration, HoldStart + (elapsed - RampIn) * SlowMotionSpeed);
    }

    // A cap snatch plays on until the snatched cap has been tossed and flipped in the killer's hand
    // (DroneHands: the grab starts KillReplayView.GrabLead before the kill and lasts SnatchTime)
    public const float SnatchAftermath = 0.7f;
    // The final kill cam plays that extra part at this speed after its slow-motion hold
    private const float FlipPlaybackSpeed = 0.45f;

    internal float AftermathLength => Snatched ? SnatchAftermath : Aftermath;
    internal float ClipDuration => LeadIn + AftermathLength;
    // How long the final kill cam lasts (from its start at 0), and the clip time it shows after elapsed
    internal float FinalLength => FinalDuration + (ClipDuration - Duration) / FlipPlaybackSpeed;

    internal float FinalPlayback(float elapsed)
    {
        if (elapsed <= FinalDuration || ClipDuration <= Duration) return Mathf.Min(FinalPlaybackTime(elapsed), ClipDuration);
        return Mathf.Min(ClipDuration, Duration + (elapsed - FinalDuration) * FlipPlaybackSpeed);
    }

    // Best play gives the full recorded sequence room to breathe, then holds on its outcome.
    // Unlike the final kill, it has no steep pre-impact speed ramp or detached cap camera.
    private const float BestPlayContextSpeed = 0.6f;
    private const float BestPlayAftermathSpeed = 0.15f;
    private const float BestPlayHold = 1.2f;
    private float BestPlayContextLength => (LeadIn - StartTime) / BestPlayContextSpeed;

    internal float EndReplayLength(bool bestPlay) => bestPlay
        ? BestPlayContextLength + AftermathLength / BestPlayAftermathSpeed + BestPlayHold
        : FinalLength - FinalStart;

    internal float EndReplayTime(bool bestPlay, float elapsed)
    {
        if (!bestPlay) return FinalPlayback(FinalStart + elapsed);
        if (elapsed <= BestPlayContextLength)
            return Mathf.Min(LeadIn, StartTime + elapsed * BestPlayContextSpeed);
        return Mathf.Min(ClipDuration, LeadIn + (elapsed - BestPlayContextLength) * BestPlayAftermathSpeed);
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
    // A grab kill (Weapon.Snatch): no shot, the free hand takes the cap (snatch) or shoves. Unarmed: the
    // killer was on Gun Game's gunless last step, so the replay hides the gun.
    public const int SnatchFlag = 4, ShoveFlag = 8, UnarmedFlag = 16, GoldenVictimFlag = 32;
    public bool GoldenVictim => (DeathFlags & GoldenVictimFlag) != 0;
    public bool Snatched => (DeathFlags & SnatchFlag) != 0;
    public bool Shoved => (DeathFlags & ShoveFlag) != 0;
    public bool Grabbed => (DeathFlags & (SnatchFlag | ShoveFlag)) != 0;
    public bool Unarmed => (DeathFlags & UnarmedFlag) != 0;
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

        // Shots that hit a drone in the window: the impact, and the tick in w (AddExtra's candidates)
        public void DroneHits(List<Vector4> into, int killTick)
        {
            foreach (Shot shot in shots)
            {
                int frameTick = shot.Tick - killTick + WindowTicks;
                if (frameTick < 0 || frameTick > WindowTicks || (shot.Contact & 7) != 5) continue;
                into.Add(new Vector4(shot.Impact.x, shot.Impact.y, shot.Impact.z, shot.Tick));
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
        int material = kind == ContactKind.Drone ? 5 : kind == ContactKind.Field ? 6 : surface == ShotEffects.Surface.Glass ? 7 : 1 + (int)surface;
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
        Kind(shot) == ContactKind.Scenery ? ((Contact(shot) & 7) == 7 ? ShotEffects.Surface.Glass : (ShotEffects.Surface)((Contact(shot) & 7) - 1)) : ShotEffects.Surface.Default;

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
            clip.Frames[AnimationOffset + i] = new Vector3(attacker.Animation, defender.Animation, 0f);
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
            Frames[AnimationOffset + i].z = killer.ActionsAt(sample) | (victim.ActionsAt(sample) << 9);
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
