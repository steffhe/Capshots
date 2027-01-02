using UnityEngine;

// A plasma grenade as everyone sees it: a glowing ball of plasma in the thrower's colour (the team
// colour in Team Deathmatch) held in a small dark cage, with a tapered glowing trail while it flies.
// It sticks to players only; walls and floors it bounces off. Once stuck it fizzles, pulses faster and
// faster and swells until it goes off.
// Purely cosmetic: every client flies its own copy along the same arc (Step, the same code the host
// runs), and the host corrects it when it bounces, sticks or goes off (see Manager.Grenades). The
// thrower's own game starts its copy straight away, so the throw never waits for the host.
public class PlasmaGrenade : MonoBehaviour
{
    private void Awake() => ReplayEffectRegistry.Register(this);
    // How long past its fuse a copy waits for the host to say it went off before quietly fading away
    // (a throw the host never saw, or a lost message)
    private const float OrphanTime = 2f;
    private const float CoreGlow = 3.5f;
    private const int TailLength = 5;

    public long Key { get; private set; }
    public int Actor { get; private set; }
    public Vector3 Position => position;

    private Vector3 position, velocity;
    private float stepTime, accumulator, age;
    // The hand it is leaving: drawn from there onto its real path over LeaveTime seconds (looks only)
    private DroneHands hand;
    private const float LeaveTime = 0.12f;
    private Transform followed;
    private Vector3 followOffset;
    private bool stuck, wasStuck;
    private float stuckAge, stuckFuse;
    // Seconds until it goes off, as far as this copy knows (the host decides)
    private float fuseLeft;

    private Color color;
    private Transform visual, core;
    private Renderer coreRenderer;
    private readonly Renderer[] chargeSegments = new Renderer[3];
    private Transform chargeRing;
    private Light glow;
    private Transform[] tail;
    private Renderer[] tailRenderers;
    // Two samples per section at normal length, one with reduced motion.
    private const float TailStep = 1f / 80f;
    private const int HistorySize = TailLength * 2 + 1;
    private readonly Vector3[] trailHistory = new Vector3[HistorySize];
    private Vector3 lastHead;
    private int newest;
    private float sampleRemainder;
    private AudioSource hum;
    private MaterialPropertyBlock block;
    private bool livePooled;
    private static readonly System.Collections.Generic.Stack<PlasmaGrenade> idleGrenades = new();
    private static int poolMisses, poolHits;
    internal static int PoolMisses => poolMisses;
    internal static int PoolHits => poolHits;
    private static int IdleLimit => Application.isMobilePlatform ? 3 : 6;

    // Scenery a grenade bounces off: what shots hit, minus players and their hitboxes, plus glass.
    // Weapon sets it from its canBeShot when it wakes.
    private static int worldMask = Physics.DefaultRaycastLayers & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));
    public static int WorldMask => worldMask;
    public static void SetWorldMask(int canBeShot)
    {
        worldMask = (canBeShot & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox))) | (1 << Layers.Glass);
    }

    public static long MakeKey(int body, int number) => ((long)body << 20) | (uint)(number & 0xFFFFF);

    // The colour a player's grenades glow in: theirs (or their team's), lightened a little
    public static Color GlowColor(int actor) => Color.Lerp(PlayerCap.ColorFor(actor), Color.white, 0.25f);

    #region Flight

    // One step of flight: gravity, then move, bouncing off any scenery on the way. Returns how hard it
    // hit something, in m/s into the surface (0 when it hit nothing).
    public static float Step(ref Vector3 position, ref Vector3 velocity, float dt)
    {
        velocity += Vector3.down * PlasmaGrenadeRules.Gravity * dt;
        Vector3 move = velocity * dt;
        float distance = move.magnitude;
        if (distance < 1e-5f) return 0f;

        Vector3 direction = move / distance;
        if (Physics.SphereCast(position, PlasmaGrenadeRules.Radius, direction, out RaycastHit hit, distance, worldMask, QueryTriggerInteraction.Ignore))
        {
            float impact = Mathf.Max(0f, -Vector3.Dot(velocity, hit.normal));
            position += direction * hit.distance + hit.normal * 0.005f;
            velocity = PlasmaGrenadeRules.Bounce(velocity, hit.normal);
            return Mathf.Max(impact, 0.001f);
        }

        position += move;
        return 0f;
    }

    #endregion

    #region Creating

    public static PlasmaGrenade Create(long key, int actor, Vector3 origin, Vector3 velocity, float stepTime, float fuse)
    {
        PlasmaGrenade grenade = null;
        while (idleGrenades.Count > 0 && grenade == null) grenade = idleGrenades.Pop();
        if (grenade == null) { poolMisses++; grenade = NewLiveVisual(); }
        else poolHits++;
        grenade.Key = key;
        grenade.Actor = actor;
        grenade.position = origin;
        grenade.velocity = velocity;
        grenade.stepTime = Mathf.Max(0.005f, stepTime);
        grenade.fuseLeft = fuse;
        grenade.accumulator = grenade.age = grenade.stuckAge = grenade.stuckFuse = 0f;
        grenade.stuck = grenade.wasStuck = false;
        grenade.followed = null;
        grenade.hand = null;
        grenade.followOffset = Vector3.zero;
        grenade.transform.SetPositionAndRotation(origin,Quaternion.identity);
        grenade.visual.localScale = Vector3.one;
        grenade.visual.localRotation = Quaternion.identity;
        grenade.chargeRing.localRotation = Quaternion.identity;
        grenade.ResetTail(origin);
        grenade.color = GlowColor(actor);
        grenade.Paint(grenade.coreRenderer,grenade.color,grenade.color * CoreGlow);
        foreach (Renderer segment in grenade.chargeSegments) grenade.Paint(segment,grenade.color,grenade.color * CoreGlow);
        for (int i = 0; i < TailLength; i++)
        {
            grenade.tail[i].position = origin;
            grenade.tailRenderers[i].enabled = false;
            grenade.Paint(grenade.tailRenderers[i],grenade.color,grenade.color * (CoreGlow * .8f * (1f-i/(float)TailLength)));
        }
        grenade.glow.color = grenade.color;
        grenade.glow.range = 4f;
        grenade.glow.intensity = 2f;
        grenade.glow.enabled = true;
        grenade.hum.volume = .05f;
        grenade.hum.pitch = 1f;
        grenade.gameObject.SetActive(true);
        grenade.enabled = true;
        grenade.hum.Play();
        GameSfx.PlayAt(PlasmaSounds.Throw,origin,.033f,40f);
        return grenade;
    }

    private static PlasmaGrenade NewLiveVisual()
    {
        var grenade = new GameObject("Plasma Grenade").AddComponent<PlasmaGrenade>();
        grenade.livePooled = true;
        grenade.Build(Color.white,true);
        grenade.gameObject.SetActive(false);
        return grenade;
    }

    internal static System.Collections.IEnumerator PrewarmProjectiles()
    {
        // Stale references from an unloaded map are discarded before counting capacity.
        while (idleGrenades.Count > 0 && idleGrenades.Peek() == null) idleGrenades.Pop();
        int target = Application.isMobilePlatform ? 1 : 3;
        while (idleGrenades.Count < target)
        {
            idleGrenades.Push(NewLiveVisual());
            yield return null;
        }
    }

    // Thrown from this hand: it goes with the swing instead of appearing ahead of it
    internal void LeaveHand(DroneHands from)
    {
        if (from == null || velocity.sqrMagnitude < 1f) return;
        hand = from;
        transform.position = from.GrenadePoint;
        ResetTail(transform.position);
    }

    internal void Release()
    {
        if (!livePooled) { Destroy(gameObject); return; }
        if (!gameObject.activeSelf) return;
        hum.Stop();
        followed = null;
        hand = null;
        gameObject.SetActive(false);
        if (idleGrenades.Count < IdleLimit) idleGrenades.Push(this);
        else Destroy(gameObject);
    }

    internal static PlasmaGrenade CreateReplay(Vector3 origin, Color color)
    {
        var grenade = new GameObject("Replay Plasma Grenade").AddComponent<PlasmaGrenade>();
        grenade.enabled = false;
        grenade.position = origin;
        grenade.transform.position = origin;
        grenade.Build(color, true);
        return grenade;
    }

    internal void SampleReplay(Vector3 shown, Vector3 direction, float remaining, float dt, float attachedAge, float attachedFuse)
    {
        age += dt;
        fuseLeft = remaining;
        stuck = attachedAge >= 0f;
        stuckAge = Mathf.Max(0f, attachedAge);
        stuckFuse = Mathf.Max(0.05f, attachedFuse);
        velocity = direction;
        transform.position = shown;
        if (!stuck && direction.sqrMagnitude > 0.5f) visual.rotation = Quaternion.LookRotation(direction);
        UpdateTail(shown, dt);
        UpdateGlow();
    }

    private void Build(Color c, bool replay = false)
    {
        color = c;
        block = new MaterialPropertyBlock();

        visual = new GameObject("Visual").transform;
        visual.SetParent(transform, false);

        float d = PlasmaGrenadeRules.Radius * 2f;
        // The plasma ball
        core = Part("Core", PrimitiveType.Sphere, DroneBody.GlowMaterial, Vector3.zero, Vector3.one * d * 0.85f, visual);
        coreRenderer = core.GetComponent<Renderer>();
        Paint(coreRenderer, color, color * CoreGlow);

        // A dark cage round it: three curved prongs meeting at the back, like a claw holding the plasma
        Material metal = DroneBody.TrimMaterial;
        for (int i = 0; i < 3; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 0f, i * 120f);
            Transform prong = Part("Prong", PrimitiveType.Cube, metal, around * new Vector3(0f, d * 0.42f, -d * 0.05f), new Vector3(d * 0.16f, d * 0.12f, d * 0.95f), visual);
            prong.localRotation = around;
            Transform tip = Part("Tip", PrimitiveType.Sphere, metal, around * new Vector3(0f, d * 0.36f, d * 0.42f), Vector3.one * d * 0.16f, visual);
            tip.localRotation = around;
        }
        Part("Base", PrimitiveType.Sphere, metal, new Vector3(0f, 0f, -d * 0.48f), new Vector3(d * 0.6f, d * 0.6f, d * 0.25f), visual);

        chargeRing = new GameObject("Charge Ring").transform;
        chargeRing.SetParent(visual, false);
        for (int i = 0; i < chargeSegments.Length; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, 0f, 120f * i + 60f);
            Transform segment = Part("Fuse Segment", PrimitiveType.Cube, DroneBody.GlowMaterial,
                turn * new Vector3(0f, d * 0.46f, 0f), new Vector3(d * 0.28f, d * 0.035f, d * 0.12f), chargeRing);
            segment.localRotation = turn;
            chargeSegments[i] = segment.GetComponent<Renderer>();
            Paint(chargeSegments[i], color, color * CoreGlow);
        }

        // Tapered sections joined along the flight path
        tail = new Transform[TailLength];
        tailRenderers = new Renderer[TailLength];
        ResetTail(position);
        for (int i = 0; i < TailLength; i++)
        {
            float scale = d * Mathf.Lerp(0.6f, 0.15f, i / (float)(TailLength - 1));
            tail[i] = Part("Tail", PrimitiveType.Sphere, DroneBody.GlowMaterial, Vector3.zero, Vector3.one * scale, transform);
            tail[i].position = position;
            tailRenderers[i] = tail[i].GetComponent<Renderer>();
            float fade = 1f - i / (float)TailLength;
            Paint(tailRenderers[i], color, color * (CoreGlow * 0.8f * fade));
        }

        glow = gameObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = color;
        glow.range = 4f;
        glow.intensity = 2f;
        glow.shadows = LightShadows.None;

        hum = gameObject.AddComponent<AudioSource>();
        hum.playOnAwake = false;
        hum.clip = PlasmaSounds.Hum;
        hum.loop = true;
        hum.spatialBlend = 1f;
        hum.rolloffMode = AudioRolloffMode.Linear;
        hum.minDistance = 1.5f;
        hum.maxDistance = 30f;
        hum.dopplerLevel = 0.6f;
        hum.volume = 0.05f;
        if (!replay)
        {
            hum.Play();
            GameSfx.PlayAt(PlasmaSounds.Throw, position, 0.033f, 40f);
        }
    }

    private static Transform Part(string name, PrimitiveType type, Material material, Vector3 localPosition, Vector3 scale, Transform parent)
    {
        GameObject part = SetDressing.Primitive(name, type);
        if (parent != null) part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        Renderer r = part.GetComponent<Renderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return part.transform;
    }

    private void Paint(Renderer r, Color baseColor, Color emission)
    {
        if (r == null) return;
        r.GetPropertyBlock(block);
        block.SetColor("_BaseColor", baseColor); // URP
        block.SetColor("_Color", baseColor);     // built-in shaders
        block.SetColor("_EmissionColor", emission);
        r.SetPropertyBlock(block);
    }

    #endregion

    #region Corrections from the host

    // It bounced on the host: take the host's position and velocity from here
    public void Correct(Vector3 hostPosition, Vector3 hostVelocity)
    {
        if (stuck) return;
        position = hostPosition;
        ResetTail(position);
        velocity = hostVelocity;
        accumulator = 0f;
    }

    // It stuck to this player (null if they're no longer here), at offset in their local space, and
    // goes off in 'fuse' seconds
    public void StickTo(Transform target, Vector3 offset, float fuse)
    {
        if (stuck) return;
        stuck = true;
        stuckAge = 0f;
        stuckFuse = Mathf.Max(0.05f, fuse);
        fuseLeft = fuse;
        followed = target;
        followOffset = offset;
        velocity = Vector3.zero;
        if (target != null) position = target.TransformPoint(offset);
        hum.volume = 0.09f;
        GameSfx.PlayAt(PlasmaSounds.Stick, position, 0.22f, 45f);
    }

    // It went off: the blast, and this copy goes away
    public void Explode(Vector3 at)
    {
        PlasmaBlast.Spawn(at, color);
        ShotEffects.Blast(at, color);
        Release();
    }

    #endregion

    #region Every frame

    private void Update()
    {
        float dt = Time.deltaTime;
        age += dt;
        fuseLeft -= dt;
        if (fuseLeft < -OrphanTime)
        {
            if (Manager.Instance != null) Manager.Instance.ForgetGrenadeVisual(Key,this);
            Release();
            return;
        }

        if (stuck)
        {
            stuckAge += dt;
            if (followed != null) position = followed.TransformPoint(followOffset);
            else if (!wasStuck)
            {
                // Whoever it was stuck to is gone (killed by someone else first): it drops
                wasStuck = true;
                stuck = false;
            }
        }
        else
        {
            // The same fixed steps as the host, so the arcs match
            accumulator += dt;
            int steps = 0;
            while (accumulator >= stepTime && steps < 8)
            {
                Step(ref position, ref velocity, stepTime);
                accumulator -= stepTime;
                steps++;
            }
        }

        // Between steps, carry on along the velocity, so it moves smoothly at any frame rate
        Vector3 shown = stuck ? position : position + velocity * accumulator;
        if (hand != null && (stuck || age >= LeaveTime || !hand.isActiveAndEnabled)) hand = null;
        if (hand != null) shown = Vector3.Lerp(hand.GrenadePoint, shown, Mathf.SmoothStep(0f, 1f, age / LeaveTime));
        transform.position = shown;
        if (!stuck && velocity.sqrMagnitude > 0.5f) visual.rotation = Quaternion.LookRotation(velocity);
        else if (stuck && followed != null) visual.rotation = Quaternion.LookRotation((shown - followed.position).sqrMagnitude > 1e-4f ? shown - followed.position : Vector3.forward);

        UpdateTail(shown, dt);
        UpdateGlow();
    }

    private void ResetTail(Vector3 head)
    {
        lastHead = head;
        newest = 0;
        sampleRemainder = 0f;
        for (int i = 0; i < HistorySize; i++) trailHistory[i] = head;
    }

    private void UpdateTail(Vector3 head, float dt)
    {
        if (stuck || velocity.sqrMagnitude <= 4f)
        {
            ResetTail(head);
            return;
        }

        // Resample the displayed path in seconds, including clip time during replay.
        // Discard discontinuities instead of drawing across a seek or a long stall.
        if (dt >= HistorySize * TailStep || (head - lastHead).sqrMagnitude > 16f)
            ResetTail(head);
        else if (dt > 0f)
        {
            sampleRemainder += dt;
            while (sampleRemainder >= TailStep)
            {
                sampleRemainder -= TailStep;
                newest = (newest + 1) % HistorySize;
                trailHistory[newest] = Vector3.Lerp(lastHead, head, 1f - sampleRemainder / dt);
            }
        }
        lastHead = head;

        bool reduced = GameSettings.ReducedMotion;
        float limit = reduced ? .16f : .38f;
        Vector3 previous = head;
        for (int i = 0; i < TailLength; i++)
        {
            int lag = (i + 1) * (reduced ? 1 : 2);
            int older = (newest + HistorySize - lag) % HistorySize;
            Vector3 sample = Vector3.Lerp(trailHistory[older], trailHistory[(older + 1) % HistorySize],
                sampleRemainder / TailStep);
            Vector3 offset = Vector3.ClampMagnitude(sample - previous, limit);
            Transform part = tail[i];
            part.position = previous + offset * .5f;
            float width = PlasmaGrenadeRules.Radius * Mathf.Lerp(1.2f, .3f, i / (float)(TailLength - 1));
            float length = offset.magnitude;
            if (length > .001f) part.rotation = Quaternion.LookRotation(offset);
            part.localScale = new Vector3(width, width, length + width);
            previous += offset;
        }
    }

    private void UpdateGlow()
    {
        float pulse, swell = 1f, intensity;
        if (stuck)
        {
            // Pulses faster and faster, and swells, until it goes off
            float t = Mathf.Clamp01(stuckAge / stuckFuse);
            float frequency = Mathf.Lerp(5f, 22f, t * t);
            pulse = 0.5f + 0.5f * Mathf.Sin(stuckAge * frequency * Mathf.PI * 2f * (0.5f + 0.5f * t));
            swell = 1f + 0.35f * t + 0.15f * pulse;
            intensity = Mathf.Lerp(2.5f, 5f, t) * (0.6f + 0.6f * pulse);
            hum.pitch = Mathf.Lerp(1f, 1.8f, t);
        }
        else
        {
            // Pulses faster as the fuse runs down, so a cooked grenade looks it
            float t = PlasmaGrenadeRules.FuseProgress(fuseLeft);
            float frequency = Mathf.Lerp(4f, 16f, t * t);
            pulse = 0.5f + 0.5f * Mathf.Sin(age * frequency * Mathf.PI * 2f);
            swell = 1f + 0.2f * t * t;
            intensity = (1.8f + 0.5f * pulse) * (1f + t);
            hum.pitch = Mathf.Lerp(1f, 1.5f, t);
        }

        // Keep the fuse and charge segments readable without strobing in reduced motion.
        bool reduced = GameSettings.ReducedMotion;
        if (reduced)
        {
            pulse = stuck ? Mathf.Clamp01(stuckAge / stuckFuse) : PlasmaGrenadeRules.FuseProgress(fuseLeft);
            swell = 1f + .15f * pulse;
            intensity = 1.5f + pulse;
        }
        float flicker = !reduced && Random.value < 0.08f ? 0.6f : 1f;
        visual.localScale = Vector3.one * swell;
        glow.intensity = intensity * flicker;
        glow.range = 3.5f + swell * 1.5f;
        Paint(coreRenderer, color, color * (CoreGlow * (0.75f + 0.5f * pulse) * flicker * swell));

        float charge = stuck ? Mathf.Clamp01(stuckAge / stuckFuse) : PlasmaGrenadeRules.FuseProgress(fuseLeft);
        if (chargeRing != null)
        {
            chargeRing.localRotation = Quaternion.Euler(0f, 0f, reduced ? 0f : age * 100f);
            for (int i = 0; i < chargeSegments.Length; i++)
            {
                float fill = Mathf.Clamp01(charge * chargeSegments.Length - i);
                Paint(chargeSegments[i], Color.Lerp(color * 0.25f, color, fill), color * (0.25f + 3f * fill));
            }
        }

        // The tail only shows in flight
        bool flying = !stuck && velocity.sqrMagnitude > 4f;
        for (int i = 0; i < TailLength; i++) if (tailRenderers[i] != null) tailRenderers[i].enabled = flying;
    }

    private void OnDestroy()
    {
        ReplayEffectRegistry.Unregister(this);
        if (tail == null) return;
        foreach (Transform t in tail) if (t != null) Destroy(t.gameObject);
    }

    #endregion
}

// The blast of a plasma grenade going off: a short flash and a bubble of plasma in the thrower's
// colour that bursts outward and fades, a big spray of glowing sparks (white-hot and in the thrower's
// colour) that arc out, skip off the floor and burn out, and a deep electric boom. Purely cosmetic.
public class PlasmaBlast : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private const float Duration = 0.55f;
    private const float FlashIntensity = 10f;
    private const int SparkCount = 90;
    private const float SparkGravity = 12f;
    private const float SparkGlow = 4f;
    private int ringCount;
    private float flashPeak;

    private static Material bubbleMaterial;
    private Transform bubble;
    private Renderer bubbleRenderer;
    private Light flash;
    private Color color;
    private float age;
    private MaterialPropertyBlock block;

    private Transform[] sparks;
    private Renderer[] sparkRenderers;
    private Vector3[] sparkVelocities, sparkScales;
    private float[] sparkLifetimes;
    // Where the floor is under the blast, for the sparks to skip off (-infinity: no floor nearby)
    private float floorY = float.NegativeInfinity;

    private static readonly System.Collections.Generic.Stack<PlasmaBlast> idle = new System.Collections.Generic.Stack<PlasmaBlast>();
    private const int MaxIdle = 6;
    private bool reusable;

    private static PlasmaBlast Create()
    {
        PlasmaBlast blast = new GameObject("Plasma Blast").AddComponent<PlasmaBlast>();
        blast.gameObject.SetActive(false);
        blast.reusable = true;
        blast.EnsureParts();
        return blast;
    }

    internal static System.Collections.IEnumerator PrewarmPool()
    {
        while (idle.Count > 0 && idle.Peek() == null) idle.Pop();
        int target = Application.isMobilePlatform ? 1 : 4;
        for (int i = 0; i < target && idle.Count < target; i++)
        {
            idle.Push(Create());
            yield return null;
        }
    }

    public static void Spawn(Vector3 position, Color color)
    {
        PlasmaBlast blast = null;
        while (blast == null && idle.Count > 0) blast = idle.Pop();
        if (blast == null) blast = Create();
        blast.transform.position = position;
        blast.gameObject.SetActive(true);
        blast.Build(color, false);
    }

    internal static PlasmaBlast SpawnReplay(Vector3 position, Color color)
    {
        var blast = new GameObject("Replay Plasma Blast").AddComponent<PlasmaBlast>();
        blast.transform.position = position;
        blast.enabled = false;
        blast.Build(color, true);
        return blast;
    }

    private void Build(Color c, bool replay)
    {
        color = c;
        age = 0f;
        floorY = float.NegativeInfinity;
        EnsureParts();
        bubble.gameObject.SetActive(true);
        bubble.localScale = Vector3.one * 0.3f;
        bubbleRenderer.enabled = bubbleMaterial != null;
        bubbleRenderer.SetPropertyBlock(null);
        flash.color = Color.Lerp(color, Color.white, 0.3f);
        flashPeak = GameSettings.ReducedMotion ? FlashIntensity * .35f : FlashIntensity;
        flash.intensity = flashPeak;
        flash.enabled = true;

        if (Physics.Raycast(transform.position + Vector3.up * 0.2f, Vector3.down, out RaycastHit floor, 6f, PlasmaGrenade.WorldMask, QueryTriggerInteraction.Ignore))
            floorY = floor.point.y + 0.02f;
        BuildSparks();
        UpdateBubble();

        if (replay) return;
        // Levels measured against the sniper shot: boom +1 dB, its crackle -7, stick -11, throw -15
        GameSfx.PlayAt(PlasmaSounds.Boom, transform.position, 0.5f, 110f);
        // The electric crackle of the kill sparks under the boom
        GameSfx.PlayAt(KillSpark.ZapClip(), transform.position, 0.104f, 60f);

        // The local player's view shakes, harder the closer they are
        Player local = Player.Local;
        if (local != null)
        {
            float distance = Vector3.Distance(local.transform.position, transform.position);
            float strength = Mathf.Clamp01(1f - distance / (PlasmaGrenadeRules.BlastRadius * 4f)) * 3f;
            Look look = local.GetComponent<Look>();
            if (!GameSettings.ReducedMotion && look != null && strength > 0.1f) look.Punch(strength);
            if (strength > 0.1f) Rumble.Pulse(Mathf.Clamp01(strength / 3f), Mathf.Clamp01(strength / 5f), 0.45f);
        }
    }

    // Glowing streaks sprayed out all round, a little more upward than down. A few big slow embers,
    // the rest fast thin streaks. Every third one is in the thrower's colour, the rest white-hot.
    private void EnsureParts()
    {
        if (bubble != null) return;
        block = new MaterialPropertyBlock();
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        DestroyImmediate(sphere.GetComponent<Collider>());
        sphere.name = "Bubble";
        bubble = sphere.transform;
        bubble.SetParent(transform, false);
        bubbleRenderer = sphere.GetComponent<Renderer>();
        if (bubbleMaterial == null)
        {
            Shader shader = Resources.Load<Shader>("PlasmaBubble");
            if (shader != null) bubbleMaterial = new Material(shader) { name = "Plasma Bubble" };
        }
        bubbleRenderer.sharedMaterial = bubbleMaterial;
        bubbleRenderer.receiveShadows = false;
        bubbleRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bubble.gameObject.SetActive(false);
        flash = gameObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.range = PlasmaGrenadeRules.BlastRadius * 3f;
        flash.shadows = LightShadows.None;
        flash.enabled = false;
        sparks = new Transform[SparkCount];
        sparkRenderers = new Renderer[SparkCount];
        sparkVelocities = new Vector3[SparkCount];
        sparkScales = new Vector3[SparkCount];
        sparkLifetimes = new float[SparkCount];
        for (int i = 0; i < SparkCount; i++)
        {
            Renderer r = KillSpark.NewSparkCube();
            r.sharedMaterial = DroneBody.GlowMaterial;
            r.transform.SetParent(transform, false);
            sparks[i] = r.transform;
            sparkRenderers[i] = r;
            r.gameObject.SetActive(false);
        }
    }

    private void BuildSparks()
    {
        Color hot = new Color(1f, 0.95f, 0.85f);
        Color bright = Color.Lerp(color, Color.white, 0.2f);

        // Reserve part of the existing budget for a brief broken ring around the hot core.
        bool reduced = GameSettings.ReducedMotion;
        int count = GameSettings.CosmeticCount(reduced ? SparkCount / 3 : SparkCount);
        ringCount = reduced || count < 24 ? 0 : Mathf.Min(16, count / 3);
        for (int i = 0; i < SparkCount; i++)
        {
            GameObject spark = sparks[i].gameObject;
            if (i >= count) { spark.SetActive(false); continue; }
            spark.SetActive(true);
            spark.transform.localPosition = Random.insideUnitSphere * 0.2f;

            Renderer r = sparkRenderers[i];
            r.sharedMaterial = DroneBody.GlowMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Color c = i < ringCount || i % 3 == 0 ? bright : hot;
            block.SetColor(DroneBody.BaseColorId, c);
            block.SetColor(DroneBody.ColorId, c);
            block.SetColor(DroneBody.EmissionColorId, c * (reduced ? SparkGlow * .4f : SparkGlow));
            r.SetPropertyBlock(block);

            if (i < ringCount)
            {
                float angle = i * (2f * Mathf.PI / ringCount);
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                sparkVelocities[i] = radial;
                sparkLifetimes[i] = .28f;
                spark.transform.localPosition = radial * .15f;
                spark.transform.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, radial));
                spark.transform.localScale = Vector3.one * .04f;
                continue;
            }

            bool ember = i % 9 == 0;
            Vector3 direction = (Random.onUnitSphere + Vector3.up * 0.35f).normalized;
            float speed = ember ? Random.Range(3f, 6f) : Random.Range(6f, 17f);
            sparkVelocities[i] = direction * (reduced ? speed * .45f : speed);
            float size = ember ? Random.Range(0.05f, 0.08f) : Random.Range(0.02f, 0.04f);
            sparkScales[i] = ember ? Vector3.one * size : new Vector3(size, size, size * 4f);
            sparkLifetimes[i] = ember ? Random.Range(1f, 1.6f) : Random.Range(0.35f, 0.9f);
            spark.transform.localScale = sparkScales[i];
            spark.transform.rotation = Quaternion.LookRotation(direction);
        }
    }

    private void Update() => StepVisual(Time.deltaTime);

    internal void StepVisual(float dt)
    {
        age += dt;

        bool bubbleDone = UpdateBubble();
        bool sparksDone = UpdateSparks(dt);
        if (bubbleDone && sparksDone)
        {
            if (reusable && idle.Count < MaxIdle)
            {
                gameObject.SetActive(false);
                idle.Push(this);
            }
            else Destroy(gameObject);
        }
    }

    private bool UpdateBubble()
    {
        if (bubble == null || !bubble.gameObject.activeSelf) return true;
        float t = Mathf.Clamp01(age / Duration);

        // Bursts out fast, then slows as it fades
        float grow = 1f - Mathf.Pow(1f - t, 3f);
        float collapse = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f, 0.75f, t));
        bubble.localScale = Vector3.one * (Mathf.Lerp(0.3f, PlasmaGrenadeRules.BlastRadius * 0.9f, grow) * collapse);
        float fade = 1f - t;
        bubbleRenderer.GetPropertyBlock(block);
        Color body = Color.Lerp(Color.white, color, Mathf.SmoothStep(0f, 1f, t * 3f));
        float brightness = GameSettings.ReducedMotion ? .4f : 1f;
        body.a = fade * fade * brightness;
        block.SetColor("_Color", body);
        bubbleRenderer.SetPropertyBlock(block);
        // Gone near the end rather than hanging there as a dark ball
        bubbleRenderer.enabled = bubbleMaterial != null && collapse > 0.01f;

        if (flash != null) flash.intensity = flashPeak * fade * fade;

        if (age < Duration) return false;
        bubble.gameObject.SetActive(false);
        if (flash != null) flash.enabled = false;
        return true;
    }

    private bool UpdateSparks(float dt)
    {
        bool anyLeft = false;
        for (int i = 0; i < sparks.Length; i++)
        {
            Transform spark = sparks[i];
            if (spark == null || !spark.gameObject.activeSelf) continue;

            float left = sparkLifetimes[i] - age;
            if (left <= 0f) { spark.gameObject.SetActive(false); continue; }
            anyLeft = true;

            if (i < ringCount)
            {
                float remaining = left / sparkLifetimes[i];
                float radius = Mathf.Lerp(.15f, PlasmaGrenadeRules.BlastRadius * .62f, 1f - remaining * remaining);
                spark.localPosition = sparkVelocities[i] * radius + Vector3.up * .08f;
                spark.localScale = new Vector3(.045f, .035f, radius * 4f / ringCount) * remaining;
                continue;
            }

            Vector3 v = sparkVelocities[i];
            v += Vector3.down * SparkGravity * dt;
            // A little air drag, so the fast ones slow into an arc
            v *= 1f - Mathf.Min(1f, 1.2f * dt);
            Vector3 p = spark.position + v * dt;
            // Skip off the floor, losing most of the speed
            if (p.y < floorY && v.y < 0f)
            {
                p.y = floorY;
                v = new Vector3(v.x * 0.6f, -v.y * 0.35f, v.z * 0.6f);
            }
            spark.position = p;
            sparkVelocities[i] = v;
            if (v.sqrMagnitude > 0.01f) spark.rotation = Quaternion.LookRotation(v);
            // Shrink as they burn out
            spark.localScale = sparkScales[i] * Mathf.Clamp01(left / 0.25f);
        }
        return !anyLeft;
    }
}

// The plasma grenade's sounds, synthesized once on first use so no audio files are needed
public static class PlasmaSounds
{
    private const int Rate = 44100;
    private static AudioClip hum, stick, boom, throwClip;

    // A bright, wavering electric hum, looped while it's live
    public static AudioClip Hum => hum != null ? hum : (hum = Make("Plasma Hum", 1f, true, (t, rng) =>
    {
        float wobble = 1f + 0.03f * Mathf.Sin(2f * Mathf.PI * 6f * t);
        float tone = Mathf.Sin(2f * Mathf.PI * 330f * wobble * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * 660f * wobble * t) * 0.25f;
        float fizz = ((float)rng.NextDouble() * 2f - 1f) * 0.25f;
        return tone + fizz;
    }));

    // A wet thunk and a crackle as it latches on
    public static AudioClip Stick => stick != null ? stick : (stick = Make("Plasma Stick", 0.35f, false, (t, rng) =>
    {
        float thunk = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(220f, 70f, t / 0.12f) * t) * Mathf.Exp(-t * 30f);
        float crackle = ((float)rng.NextDouble() * 2f - 1f) * (rng.NextDouble() < 0.3 ? 1f : 0.2f) * Mathf.Exp(-t * 9f) * 0.6f;
        return thunk + crackle;
    }));

    // A soft rising whoosh as it leaves the hand
    public static AudioClip Throw => throwClip != null ? throwClip : (throwClip = Make("Plasma Throw", 0.3f, false, (t, rng) =>
    {
        float envelope = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.3f));
        float noise = (float)rng.NextDouble() * 2f - 1f;
        float tone = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(300f, 900f, t / 0.3f) * t) * 0.3f;
        return (noise * 0.5f + tone) * envelope;
    }));

    // A deep electric boom: a low thump that sweeps down, under a burst of crackling noise
    public static AudioClip Boom => boom != null ? boom : (boom = Make("Plasma Boom", 1.4f, false, (t, rng) =>
    {
        float thump = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(110f, 35f, Mathf.Sqrt(Mathf.Clamp01(t / 0.6f))) * t) * Mathf.Exp(-t * 3.5f);
        float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 5f);
        float zap = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(700f, 90f, Mathf.Clamp01(t / 0.4f)) * t)) * Mathf.Exp(-t * 9f) * 0.35f;
        return thump * 1.1f + noise * 0.6f + zap;
    }));

    private static AudioClip Make(string name, float length, bool loop, System.Func<float, System.Random, float> sample)
    {
        AudioClip baked = ProceduralAssets.Audio(name);
        if (baked != null) return baked;
        int samples = Mathf.CeilToInt(length * Rate);
        float[] data = new float[samples];
        System.Random rng = new System.Random(name.Length * 7919);
        float peak = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / Rate;
            float v = sample(t, rng);
            // Short fades at the ends so it never clicks (a loop fades less, to keep it seamless)
            float edge = loop ? 1f : Mathf.Clamp01(i / 64f) * Mathf.Clamp01((samples - i) / 1024f);
            data[i] = v * edge;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        if (peak > 0f) for (int i = 0; i < samples; i++) data[i] *= 0.9f / peak;

        AudioClip clip = AudioClip.Create(name, samples, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
