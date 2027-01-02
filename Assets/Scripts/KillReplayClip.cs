using System.Collections.Generic;
using UnityEngine;

// Short host-side pose history. The killer and victim are reconstructed for playback, plus up to
// nearby combatants with their own recorded movement and weapon actions.
internal sealed class KillReplayClip
{
    public const int FrameCount = 11;
    public const int HighlightFrameCount = 31;
    public const int SampleTicks = 12;
    public const int WindowTicks = (FrameCount - 1) * SampleTicks;
    public const int HighlightWindowTicks = (HighlightFrameCount - 1) * SampleTicks;
    public const int DataLength = FrameCount * 3 + 6 + (WindowTicks + 3) / 3 + WindowTicks + 1 + 2;
    public const int HighlightDataLength = HighlightFrameCount * 3 + 6 + (HighlightWindowTicks + 3) / 3 + HighlightWindowTicks + 1 + 2;

    // The host captures the full nine seconds once. Normal death/final clips are trimmed before
    // transmission; only the selected best play uses the larger layout and reliable-large RPC.
    public bool Extended;
    // Five vectors per pickup: landing, launch, (id/owner/hat), (start/end/flags),
    // (lifetime/flight actor/carrier). Ticks are relative to the clip start and may be negative.
    internal const int PickupStride = 5, MaxPickupTracks = 24, HighlightMaxPickupTracks = 48;
    internal const int MaxPickupData = MaxPickupTracks * PickupStride;
    internal const int HighlightMaxPickupData = HighlightMaxPickupTracks * PickupStride;
    internal const int PickupStationary = 1, PickupCollected = 2, PickupDenied = 4,
        PickupExpired = 8, PickupCarried = 16, PickupAerial = 32, PickupGround = 64;
    internal const int PickupStillPresent = 1000000;
    internal Vector3[] Pickups = System.Array.Empty<Vector3>();
    // Three vectors per event: kind/tick/actor, world position, event-specific values.
    internal const int FxStride = 3, MaxFxData = 64 * FxStride, HighlightMaxFxData = 160 * FxStride;
    internal const int FxGrenade = 1, FxBlast = 2, FxGrenadeGone = 3, FxGrab = 4,
        FxSpawn = 5, FxGlass = 6, FxShield = 7, FxHeistBase = 8, FxDash = 9, FxPierce = 10;
    internal Vector3[] Effects = System.Array.Empty<Vector3>();
    internal static bool ValidFxData(Vector3[] data, bool extended) => data != null &&
        data.Length % FxStride == 0 && data.Length <= (extended ? HighlightMaxFxData : MaxFxData);

    internal static bool ValidPickupData(Vector3[] data, bool extended)
        => data != null && data.Length % PickupStride == 0 &&
            data.Length <= (extended ? HighlightMaxPickupData : MaxPickupData);

    public int EventTick; // host-only selection and duplicate detection
    internal int Samples => Extended ? HighlightFrameCount : FrameCount;
    internal int Ticks => Extended ? HighlightWindowTicks : WindowTicks;
    internal float LeadSeconds => Ticks / 40f;
    internal int BaseLength => Extended ? HighlightDataLength : DataLength;
    private int LaunchOffset => Samples * 3;
    private int WeaponOffset => LaunchOffset + 6;
    private int AnimationOffset => WeaponOffset + (Ticks + 3) / 3;
    private int TimelineOffset => AnimationOffset + Ticks + 1;
    internal int KillerStart => (int)Frames[TimelineOffset].x;
    internal int VictimStart => (int)Frames[TimelineOffset].y;
    internal float StartTime => KillerStart / 40f;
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
    // Extra shots follow the main trigger stream, then fixed-size actor tracks containing death,
    // pose, weapon state and shot count. Both blocks are multiples of three vectors.
    public const int MaxExtras = 4, HighlightMaxExtras = 8;
    public const int ExtraLength = 3 + FrameCount * 3;
    public const int HighlightExtraLength = 3 + HighlightFrameCount * 3;
    private const int MaxExtraShots = 48, HighlightMaxExtraShots = 144;
    public const int MaxFrameData = DataLength + 3 * MaxShots + MaxExtras * ExtraLength + 3 * MaxExtraShots;
    public const int HighlightMaxFrameData = HighlightDataLength + 3 * HighlightMaxShots + HighlightMaxExtras * HighlightExtraLength + 3 * HighlightMaxExtraShots;
    private int ExtraSize => Extended ? HighlightExtraLength : ExtraLength;
    private int ExtraLimit => Extended ? HighlightMaxExtras : MaxExtras;
    internal int ExtraCount => Mathf.Clamp((int)Frames[TimelineOffset].z, 0, Mathf.Min(ExtraLimit, (Frames.Length - BaseLength) / ExtraSize));
    // Where the trigger poses end and the extras begin
    private int TracksStart => Frames.Length - ExtraCount * ExtraSize;
    private int ExtraOffset(int extra) => TracksStart + extra * ExtraSize;
    internal int ExtraShotCount(int extra) => (int)Frames[ExtraOffset(extra) + ExtraSize - 1].z;
    private int TotalExtraShots
    {
        get
        {
            int count = 0;
            for (int e = 0; e < ExtraCount; e++) count += ExtraShotCount(e);
            return count;
        }
    }
    internal int TriggerEnd => TracksStart - TotalExtraShots * 3;
    private int ExtraShotOffset(int extra, int shot)
    {
        int offset = TriggerEnd;
        for (int e = 0; e < extra; e++) offset += ExtraShotCount(e) * 3;
        return offset + shot * 3;
    }
    internal Vector4 ExtraShot(int extra, int shot)
    {
        int offset = ExtraShotOffset(extra, shot);
        Vector3 end = Frames[offset];
        return new Vector4(end.x, end.y, end.z, Frames[offset + 2].x);
    }
    internal Vector3 ExtraMuzzle(int extra, int shot) => Frames[ExtraShotOffset(extra, shot) + 1];
    internal bool ExtraHasMuzzle(int extra, int shot) => Frames[ExtraShotOffset(extra, shot) + 2].y != 0f;
    internal int ExtraActor(int extra) => (int)Frames[ExtraOffset(extra)].x;
    internal int ExtraDeathTick(int extra) => (int)Frames[ExtraOffset(extra)].y;
    internal bool ExtraHeadshot(int extra) => ((int)Frames[ExtraOffset(extra)].z & 1) != 0;
    internal bool ExtraGoldenCap(int extra) => ((int)Frames[ExtraOffset(extra)].z & 2) != 0;
    internal Vector3 ExtraPush(int extra) => Frames[ExtraOffset(extra) + 1];
    internal Vector3 ExtraPosition(int extra, int frame) => Frames[ExtraOffset(extra) + 2 + frame];
    private Vector3 ExtraAngles(int extra, int frame) => Frames[ExtraOffset(extra) + 2 + Samples + frame];
    internal float ExtraYaw(int extra, int frame) => ExtraAngles(extra, frame).x;
    internal float ExtraPitch(int extra, int frame) => ExtraAngles(extra, frame).y;
    internal int ExtraFormAt(int extra, int frame) => ((int)ExtraAngles(extra, frame).z & 15) - 1;
    internal bool ExtraCrouched(int extra, int frame) => ((int)ExtraAngles(extra, frame).z & 16) != 0;
    internal bool ExtraSliding(int extra, int frame) => ((int)ExtraAngles(extra, frame).z & 32) != 0;
    internal int ExtraAnimation(int extra, int frame) => (int)Frames[ExtraOffset(extra) + 2 + Samples * 2 + frame].x;
    internal int ExtraFinish(int extra, int frame) =>
        GunFinishes.Valid((int)Frames[ExtraOffset(extra) + 2 + Samples * 2 + frame].z);
    internal int ExtraActions(int extra, int frame) => (int)Frames[ExtraOffset(extra) + 2 + Samples * 2 + frame].y;
    internal int ExtraStart(int extra) => (int)Frames[ExtraOffset(extra) + ExtraSize - 1].x;
    internal int ExtraGunForm(int extra) => (int)Frames[ExtraOffset(extra) + ExtraSize - 1].y;

    // Host, after CaptureShots: another drone in the clip, sampled at the clip's frames. deathTick is
    // the tick it died (or -1 if it lived), push its death impulse.
    internal bool AddExtra(int actor, History history, Pose now, int killTick, int deathTick, bool headshot, Vector3 push, bool goldenCap = false, bool includeShots = true, Pose? impactPose = null)
    {
        int count = ExtraCount;
        if (count >= ExtraLimit || history == null) return false;
        int windowStart = killTick - Ticks;
        var data = new Vector3[ExtraSize];
        data[0] = new Vector3(actor, deathTick >= 0 ? Mathf.Clamp(deathTick - windowStart, 0, Ticks) : -1, (headshot ? 1 : 0) | (goldenCap ? 2 : 0));
        data[1] = push;
        for (int i = 0; i < Samples; i++)
        {
            Pose pose = i == Samples - 1 && impactPose.HasValue
                ? impactPose.Value : history.At(windowStart + i * SampleTicks, now);
            data[2 + i] = pose.Position;
            data[2 + Samples + i] = new Vector3(pose.Yaw, pose.Pitch,
                (pose.GunForm + 1) | (pose.Crouched ? 16 : 0) | (pose.Sliding ? 32 : 0));
            data[2 + Samples * 2 + i] = new Vector3(pose.Animation, history.ActionsAt(windowStart + i * SampleTicks), pose.GunFinish);
        }
        int form = history.At(deathTick >= 0 ? deathTick : killTick, now).GunForm;
        var shots = new List<Vector4>();
        if (includeShots) history.CopyShots(shots, killTick, false, Ticks);
        int shotBudget = Mathf.Max(0, (Extended ? HighlightMaxExtraShots : MaxExtraShots) - TotalExtraShots);
        int excess = shots.Count - shotBudget;
        if (excess > 0) shots.RemoveAll(shot => ExtraPellet(shot) && excess-- > 0);
        if (shots.Count > shotBudget) shots.RemoveRange(0, shots.Count - shotBudget);
        data[ExtraSize - 1] = new Vector3(Mathf.Clamp(history.FirstTick(killTick) - windowStart, 0, Ticks), form, shots.Count);
        int tracksStart = TracksStart;
        var frames = new Vector3[Frames.Length + ExtraSize + shots.Count * 3];
        System.Array.Copy(Frames, frames, tracksStart);
        for (int i = 0; i < shots.Count; i++)
        {
            Vector4 shot = shots[i];
            int offset = tracksStart + i * 3;
            frames[offset] = new Vector3(shot.x, shot.y, shot.z);
            bool hasMuzzle = history.TryMuzzle(windowStart + ShotTick(shot), out Vector3 muzzle);
            frames[offset + 1] = muzzle;
            frames[offset + 2] = new Vector3(shot.w, hasMuzzle ? 1f : 0f, 0f);
        }
        System.Array.Copy(Frames, tracksStart, frames, tracksStart + shots.Count * 3, Frames.Length - tracksStart);
        data.CopyTo(frames, frames.Length - ExtraSize);
        frames[TimelineOffset].z = count + 1;
        Frames = frames;
        return true;
    }
    public const float LeadIn = 3f;
    public const float Aftermath = 0.45f;
    public const float Duration = LeadIn + Aftermath;
    public const float SlowMotionStart = LeadIn - 0.65f;
    private const float SlowMotionSpeed = 0.28f;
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
    internal float ClipDuration => LeadSeconds + AftermathLength;
    // How long the final kill cam lasts (from its start at 0), and the clip time it shows after elapsed
    internal float FinalLength => FinalDuration + (ClipDuration - Duration) / FlipPlaybackSpeed;

    internal float FinalPlayback(float elapsed)
    {
        if (elapsed <= FinalDuration || ClipDuration <= Duration) return Mathf.Min(FinalPlaybackTime(elapsed), ClipDuration);
        return Mathf.Min(ClipDuration, Duration + (elapsed - FinalDuration) * FlipPlaybackSpeed);
    }

    // Best play gives the full recorded sequence room to breathe, then holds on its outcome.
    // Unlike the final kill, it has no steep pre-impact speed ramp or detached cap camera.
    private const float BestPlayContextSpeed = 1f;
    private float BestPlayAftermathSpeed => CollateralTier > 0 ? .28f : .45f;
    internal float BestPlaySlowStart => CollateralTier > 0 ? Mathf.Max(StartTime, LeadSeconds - .25f) : LeadSeconds;
    private float ApproachLength => (BestPlaySlowStart - StartTime) / BestPlayContextSpeed;
    private const float BestPlayHold = 0.65f;
    private float BestPlayContextLength => ApproachLength + (LeadSeconds - BestPlaySlowStart) / .35f;

    internal float EndReplayLength(bool bestPlay) => bestPlay
        ? BestPlayContextLength + AftermathLength / BestPlayAftermathSpeed + BestPlayHold
        : FinalLength - FinalStart;

    internal float EndReplayTime(bool bestPlay, float elapsed)
    {
        if (!bestPlay) return FinalPlayback(FinalStart + elapsed);
        if (elapsed <= ApproachLength) return StartTime + elapsed * BestPlayContextSpeed;
        if (elapsed <= BestPlayContextLength)
            return Mathf.Min(LeadSeconds, BestPlaySlowStart + (elapsed - ApproachLength) * .35f);
        return Mathf.Min(ClipDuration, LeadSeconds + (elapsed - BestPlayContextLength) * BestPlayAftermathSpeed);
    }

    private static float RampDistance(float elapsed, float length, float fromSpeed, float toSpeed)
    {
        // Integrate a smoothstep speed curve to get continuous position and speed at each boundary.
        float t = elapsed / length;
        return fromSpeed * elapsed + (toSpeed - fromSpeed) * length * t * t * t * (1f - 0.5f * t);
    }

    // Reserve one trigger per participant per tick, with extra pellets using spare slots.
    public const int MaxShots = (WindowTicks + 1) * 2;
    public const int HighlightMaxShots = (HighlightWindowTicks + 1) * 2;
    public Vector3[] Frames;
    public Vector4[] Shots;
    public int VictimGunForm;
    public int DeathFlags;
    internal int CollateralTier => (DeathFlags >> 6) & 7;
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
    // The match tick the clip starts on, sent in a spare number. Picks the same hand variations as live (HandVariants).
    internal int StartTick => (int)Frames[LaunchOffset + 5].z - Ticks;
    internal void SetEndTick(int tick) => Frames[LaunchOffset + 5].z = tick;

    public void SetLaunchPose(Vector3 position, float yaw, int seed)
    {
        Frames[LaunchOffset + 4] = position;
        Frames[LaunchOffset + 5] = new Vector3(yaw, seed, Frames[LaunchOffset + 5].z);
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
        public int GunForm, Animation, GunFinish;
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

    // Preserve the three original finish bits per player. The two spare bits above
    // the weapon sample's stance flags carry bit 3. Both words stay exact in a float.
    internal int FinishAt(int tick, bool victim)
    {
        int low = ((int)Frames[AnimationOffset + tick].z >> (victim ? 21 : 18)) & 7;
        int high = (WeaponSample(tick) >> (victim ? 23 : 22)) & 1;
        return GunFinishes.Valid(low | (high << 3));
    }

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
        private const int Capacity = HighlightWindowTicks + 1;
        private readonly Pose[] poses = new Pose[Capacity];
        private readonly int[] ticks = new int[Capacity];
        private int next, count;
        public int FirstTick(int fallback) => count == 0 ? fallback : ticks[(next - count + Capacity) % Capacity];

        public void Clear()
        {
            next = count = 0;
            sniperContacts.Clear();
            shots.Clear();
            triggers.Clear();
            System.Array.Clear(actionTicks, 0, actionTicks.Length);
            System.Array.Clear(actions, 0, actions.Length);
        }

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
            while (triggers.Count > 0 && tick - triggers.Peek().Tick > HighlightWindowTicks) triggers.Dequeue();
            triggers.Enqueue(new FirePose { Tick = tick, AimedShot = aiming, Eye = eye, Muzzle = muzzle, Angles = new Vector3(pitch, yaw, 0f) });
        }

        internal bool TryMuzzle(int tick, out Vector3 muzzle)
        {
            foreach (FirePose pose in triggers)
                if (pose.Tick == tick) { muzzle = pose.Muzzle; return true; }
            muzzle = Vector3.zero;
            return false;
        }

        public void CopyTriggers(KillReplayClip clip, List<Vector3> frames, int killTick, bool victim)
        {
            foreach (FirePose pose in triggers)
            {
                int tick = pose.Tick - killTick + clip.Ticks;
                if (tick < 0 || tick > clip.Ticks) continue;
                // A cell swap can start after the trigger on the same tick.
                int aimBit = victim ? 1 << 17 : 1 << 8;
                Vector3 state = frames[clip.AnimationOffset + tick];
                state.z = pose.AimedShot ? (int)state.z | aimBit : (int)state.z & ~aimBit;
                frames[clip.AnimationOffset + tick] = state;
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
            while (shots.Count > 0 && tick - shots.Peek().Tick > HighlightWindowTicks) shots.Dequeue();
            shots.Enqueue(new Shot { Tick = tick, Form = form, Impact = impact, ExtraPellet = extraPellet, Contact = PackContact(surface, normal, kind) });
        }

        public void CopyShots(List<Vector4> destination, int killTick, bool victim, int windowTicks)
        {
            foreach (Shot shot in shots)
            {
                int frameTick = shot.Tick - killTick + windowTicks;
                if (frameTick < 0 || frameTick > windowTicks) continue;

                Vector3 end = shot.Impact;
                // Low bit identifies the shooter, then the clip tick, then the gun form.
                int packed = (shot.Form * (HighlightWindowTicks + 1) + frameTick) * 2 + (victim ? 1 : 0);
                packed += shot.Contact * ContactStride;
                if (shot.ExtraPellet) packed |= ExtraPelletFlag;
                destination.Add(new Vector4(end.x, end.y, end.z, packed));
            }
        }

        // Host-only selection data. Keep one beam in Shots and use the existing
        // final sample of each extra track for the shooter's rewound hit pose.
        private readonly Queue<(int Tick, int Actor, Vector3 Point, Pose Pose)> sniperContacts = new();

        internal void RecordSniperContact(int tick, int actor, Vector3 point, Pose pose)
        {
            while (sniperContacts.Count > 0 && tick - sniperContacts.Peek().Tick > HighlightWindowTicks)
                sniperContacts.Dequeue();
            sniperContacts.Enqueue((tick, actor, point, pose));
        }

        internal bool TrySniperPose(int tick, int actor, out Pose pose)
        {
            foreach (var hit in sniperContacts)
            {
                if (hit.Tick != tick || hit.Actor != actor) continue;
                pose = hit.Pose;
                return true;
            }
            pose = default;
            return false;
        }

        // Shots that hit a drone in the window: the impact, and the tick in w (AddExtra's candidates)
        public void DroneHits(List<Vector4> into, int killTick)
        {
            foreach (var hit in sniperContacts)
                if (hit.Tick >= killTick - HighlightWindowTicks && hit.Tick <= killTick)
                    into.Add(new Vector4(hit.Point.x, hit.Point.y, hit.Point.z, hit.Tick));
            foreach (Shot shot in shots)
            {
                int frameTick = shot.Tick - killTick + HighlightWindowTicks;
                if (frameTick < 0 || frameTick > HighlightWindowTicks || (shot.Contact & 7) != 5) continue;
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
            if (count == 0) return current;
            // Ring entries are chronological on state authority. Binary search keeps the longer
            // clip cheap to sample even when many bots die together.
            int first = (next - count + Capacity) % Capacity;
            int lo = 0, hi = count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (ticks[(first + mid) % Capacity] <= tick) lo = mid;
                else hi = mid - 1;
            }
            return poses[(first + lo) % Capacity];
        }
    }

    // Four forms x 361 ticks x two shooters fit below 4096. The upper 11 bits
    // store the material and an octahedral normal (4 bits per axis); bit 23 is the
    // pellet flag. The entire packed integer stays exactly representable in a float.
    private const int ContactStride = 4096;
    private const int ExtraPelletFlag = 1 << 23;
    public static bool ExtraPellet(Vector4 shot) => ((int)shot.w & ExtraPelletFlag) != 0;
    private static int Contact(Vector4 shot) => ((int)shot.w & (ExtraPelletFlag - 1)) / ContactStride;
    private static int PackContact(ShotEffects.Surface surface, Vector3 normal, ContactKind kind)
    {
        if (kind == ContactKind.Miss) return 0;
        int material = kind == ContactKind.Drone ? 5 : kind == ContactKind.Field ? 6 : surface == ShotEffects.Surface.Glass ? 7 : 1 + (int)surface;
        // Octahedral encoding preserves sloped surfaces in eight bits.
        normal /= Mathf.Max(0.00001f, Mathf.Abs(normal.x) + Mathf.Abs(normal.y) + Mathf.Abs(normal.z));
        Vector2 uv = new Vector2(normal.x, normal.y);
        if (normal.z < 0f)
            uv = new Vector2((1f - Mathf.Abs(normal.y)) * Mathf.Sign(normal.x),
                (1f - Mathf.Abs(normal.x)) * Mathf.Sign(normal.y));
        int x = Mathf.RoundToInt((uv.x + 1f) * 7.5f);
        int y = Mathf.RoundToInt((uv.y + 1f) * 7.5f);
        return material | (x << 3) | (y << 7);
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
        float x = ((packed >> 3) & 15) / 7.5f - 1f;
        float y = ((packed >> 7) & 15) / 7.5f - 1f;
        float z = 1f - Mathf.Abs(x) - Mathf.Abs(y);
        if (z < 0f)
            return new Vector3((1f - Mathf.Abs(y)) * Mathf.Sign(x), (1f - Mathf.Abs(x)) * Mathf.Sign(y), z).normalized;
        return new Vector3(x, y, z).normalized;
    }

    public static int ShotTick(Vector4 shot) => ((int)shot.w % ContactStride) / 2 % (HighlightWindowTicks + 1);
    public static int ShotForm(Vector4 shot) => ((int)shot.w % ContactStride) / 2 / (HighlightWindowTicks + 1);
    public static bool VictimShot(Vector4 shot) => ((int)shot.w & 1) != 0;

    public static KillReplayClip Capture(int killerActor, History history, Pose killerNow, Player victim, int tick, Vector3 impact, Vector3? shotAngles, Vector3? shotOrigin, bool grenade, bool headshot, Pose? shotVictim)
    {
        var clip = new KillReplayClip
        {
            Extended = true,
            EventTick = tick,
            Frames = new Vector3[HighlightDataLength],
            Impact = impact,
            Killer = killerActor,
            Victim = victim.ActorId,
            VictimBody = (int)victim.Object.Id.Raw,
            GunForm = killerNow.GunForm,
            VictimGunForm = victim.ReplayGunForm,
            DeathFlags = headshot ? 1 : 0,
            Grenade = grenade
        };

        clip.SetEndTick(tick);
        int windowStart = tick - clip.Ticks;
        clip.Frames[clip.TimelineOffset] = new Vector3(
            Mathf.Clamp(history.FirstTick(tick) - windowStart, 0, clip.Ticks),
            Mathf.Clamp(victim.ReplayHistory.FirstTick(tick) - windowStart, 0, clip.Ticks), 0f);
        Pose victimNow = victim.ReplayPose;
        for (int i = 0; i < clip.Samples; i++)
        {
            bool last = i == clip.Samples - 1;
            int sampleTick = tick - (clip.Samples - 1 - i) * SampleTicks;
            Pose view = last ? killerNow : history.At(sampleTick, killerNow);
            Pose target = last ? (shotVictim ?? victimNow) : victim.ReplayHistory.At(sampleTick, victimNow);
            int offset = i * 3;
            clip.Frames[offset] = last && shotOrigin.HasValue ? shotOrigin.Value : view.Eye;
            clip.Frames[offset + 1] = target.Position;
            float pitch = last && shotAngles.HasValue ? shotAngles.Value.x : view.Pitch;
            float yaw = last && shotAngles.HasValue ? shotAngles.Value.y : view.Yaw;
            clip.Frames[offset + 2] = new Vector3(pitch, yaw, target.Yaw);
        }
        for (int i = 0; i <= clip.Ticks; i++)
        {
            int sample = tick - clip.Ticks + i;
            Pose attacker = i == clip.Ticks ? killerNow : history.At(sample, killerNow);
            Pose defender = i == clip.Ticks ? victimNow : victim.ReplayHistory.At(sample, victimNow);
            int aFinish = GunFinishes.Valid(attacker.GunFinish), dFinish = GunFinishes.Valid(defender.GunFinish);
            clip.Frames[clip.AnimationOffset + i] = new Vector3(attacker.Animation, defender.Animation,
                ((aFinish & 7) << 18) | ((dFinish & 7) << 21));
            clip.SetWeaponSample(i, attacker.GunForm, defender.GunForm, defender.Pitch, defender.Crouched, defender.Sliding);
            clip.Frames[clip.WeaponOffset + i / 3][i % 3] = clip.WeaponSample(i) | ((aFinish >> 3) << 22) | ((dFinish >> 3) << 23);
        }
        return clip;
    }

    // Keep the normal death and final replay payload the same size as before. Rebase every
    // tick-bearing field, including trigger poses, shots, other drones and grenade stick timing.
    internal KillReplayClip Shortened()
    {
        if (!Extended) return this;
        int cut = HighlightWindowTicks - WindowTicks;
        int frameCut = cut / SampleTicks;
        var shortClip = new KillReplayClip
        {
            EventTick = EventTick, Killer = Killer, Victim = Victim, VictimBody = VictimBody,
            GunForm = GunForm, VictimGunForm = VictimGunForm, DeathFlags = DeathFlags,
            Grenade = Grenade, Impact = Impact, Frames = new Vector3[DataLength]
        };
        System.Array.Copy(Frames, frameCut * 3, shortClip.Frames, 0, FrameCount * 3);
        System.Array.Copy(Frames, LaunchOffset, shortClip.Frames, shortClip.LaunchOffset, 6);
        for (int i = 0; i <= WindowTicks; i++)
        {
            shortClip.Frames[shortClip.WeaponOffset + i / 3][i % 3] = WeaponSample(i + cut);
            shortClip.Frames[shortClip.AnimationOffset + i] = Frames[AnimationOffset + i + cut];
        }
        shortClip.Frames[shortClip.TimelineOffset] = new Vector3(
            Mathf.Max(0, KillerStart - cut), Mathf.Max(0, VictimStart - cut), 0f);
        Vector3 stick = StickInterval;
        shortClip.SetStickInterval((int)stick.x - cut, (int)stick.y - cut, stick.z);
        var frames = new List<Vector3>(shortClip.Frames);
        for (int i = BaseLength; i + 2 < TriggerEnd; i += 3)
        {
            Vector3 angles = Frames[i + 2];
            int key = (int)angles.z;
            if (key / 2 < cut) continue;
            angles.z = key - cut * 2;
            frames.Add(Frames[i]); frames.Add(Frames[i + 1]); frames.Add(angles);
        }
        int extras = 0, extraShots = 0;
        var tracks = new List<Vector3>();
        for (int e = 0; e < ExtraCount && extras < MaxExtras; e++)
        {
            int death = ExtraDeathTick(e);
            if (death >= 0 && death < cut) continue;
            var data = new Vector3[ExtraLength];
            data[0] = Frames[ExtraOffset(e)];
            data[0].y = death < 0 ? -1 : death - cut;
            data[1] = ExtraPush(e);
            for (int i = 0; i < FrameCount; i++)
            {
                data[2 + i] = ExtraPosition(e, i + frameCut);
                data[2 + FrameCount + i] = ExtraAngles(e, i + frameCut);
                data[2 + FrameCount * 2 + i] = Frames[ExtraOffset(e) + 2 + Samples * 2 + i + frameCut];
            }
            int count = 0;
            for (int i = 0; i < ExtraShotCount(e) && extraShots < MaxExtraShots; i++)
            {
                Vector4 shot = ExtraShot(e, i);
                if (ShotTick(shot) < cut) continue;
                int offset = ExtraShotOffset(e, i);
                Vector3 info = Frames[offset + 2];
                info.x -= cut * 2;
                frames.Add(Frames[offset]);
                frames.Add(Frames[offset + 1]);
                frames.Add(info);
                count++;
                extraShots++;
            }
            data[ExtraLength - 1] = new Vector3(Mathf.Max(0, ExtraStart(e) - cut), ExtraGunForm(e), count);
            tracks.AddRange(data);
            extras++;
        }
        frames.AddRange(tracks);
        Vector3 timeline = frames[shortClip.TimelineOffset];
        timeline.z = extras;
        frames[shortClip.TimelineOffset] = timeline;
        shortClip.Frames = frames.ToArray();
        var shots = new List<Vector4>();
        foreach (Vector4 shot in Shots)
        {
            if (ShotTick(shot) < cut) continue;
            Vector4 rebased = shot;
            rebased.w -= cut * 2;
            shots.Add(rebased);
        }
        int excess = shots.Count - MaxShots;
        if (excess > 0) shots.RemoveAll(shot => ExtraPellet(shot) && excess-- > 0);
        shortClip.Shots = shots.ToArray();
        int pathCount = Mathf.Min(GrenadePath.Length, WindowTicks + 1);
        shortClip.GrenadePath = new Vector3[pathCount];
        System.Array.Copy(GrenadePath, GrenadePath.Length - pathCount, shortClip.GrenadePath, 0, pathCount);
        var pickups = new List<Vector3>();
        for (int i = 0; i < Pickups.Length && pickups.Count < MaxPickupData; i += PickupStride)
        {
            Vector3 timing = Pickups[i + 3];
            // A collection can still be animating when the shortened window starts.
            int tail = ((int)timing.z & PickupCollected) != 0 ? 12 : 0;
            if (timing.y != PickupStillPresent && timing.y + tail < cut) continue;
            timing.x -= cut;
            if (timing.y != PickupStillPresent) timing.y -= cut;
            pickups.Add(Pickups[i]); pickups.Add(Pickups[i + 1]); pickups.Add(Pickups[i + 2]);
            pickups.Add(timing); pickups.Add(Pickups[i + 4]);
        }
        shortClip.Pickups = pickups.ToArray();
        var effects = new List<Vector3>();
        for (int i = 0; i < Effects.Length; i += FxStride)
        {
            Vector3 header = Effects[i];
            // Keep one sample before the cut for interpolation and initial base state.
            if (header.y < cut - 8 && (int)header.x != FxHeistBase) continue;
            header.y -= cut;
            effects.Add(header); effects.Add(Effects[i + 1]); effects.Add(Effects[i + 2]);
        }
        if (effects.Count > MaxFxData) effects.RemoveRange(0, effects.Count - MaxFxData);
        shortClip.Effects = effects.ToArray();
        return shortClip;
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
        for (int i = 0; i <= Ticks; i++)
        {
            int sample = tick - Ticks + i;
            int finishes = (int)Frames[AnimationOffset + i].z & 0xfc0000;
            Frames[AnimationOffset + i].z = finishes | killer.ActionsAt(sample) | (victim.ActionsAt(sample) << 9);
        }
        var frames = new List<Vector3>(Frames);
        killer.CopyTriggers(this, frames, tick, false);
        victim.CopyTriggers(this, frames, tick, true);
        Frames = frames.ToArray();
        var shots = new List<Vector4>();
        killer.CopyShots(shots, tick, false, Ticks);
        victim.CopyShots(shots, tick, true, Ticks);
        shots.Sort((a, b) => ShotTick(a).CompareTo(ShotTick(b)));
        // Keep every trigger pull and the most recent extra pellets if the clip is full.
        int excess = shots.Count - (Extended ? HighlightMaxShots : MaxShots);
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
