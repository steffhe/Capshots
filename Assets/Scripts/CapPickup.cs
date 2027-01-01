using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// A cap lying where a player died in Cap Grab (Manager.CapGrab.cs): their own hat, in their colour,
// hovering low and turning slowly over a pool of light on the floor. The ring round it on the floor
// marks where to step to take it and drains like a clock as its time runs out; a see-through, glowing
// column of light (BeaconPillar) rises from it so it can be found from across the map. It blinks (and ticks) for its last few seconds, then vanishes.
// It chimes as it lands, when it's taken and as it vanishes (GameSfx, in the world). Every
// client makes its own copy when the host says a cap dropped; the host decides who takes it.
// On a cap shot it doesn't just appear: it's knocked off the head, flies up tumbling and drifts
// down to where it rests (the same path on every machine, Core/CapFlight). It can be taken in the
// air too, by flying into it, a moment after it leaves the head. Under a low ceiling (Office) the
// arc is cut down so the cap, and the death camera watching it, stay in the room.
public class CapPickup : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    public const float PickupRadius = 1.4f;
    // The cap's resting point (BasePosition, what the host measures pickups from) is this far above
    // the floor (Player.GroundPosition, Manager.CapLanding); the floor marks sit that far below it
    private const float GroundOffset = 0.4f;
    // How high the hat hovers above its resting point
    private const float FloatHeight = 0.3f;
    // The floor ring, about where a drone's body comes within PickupRadius
    private const float RingRadius = 1.2f;
    private const int RingSegments = 64;
    private const float BeamHeight = 4.5f;
    private const float BeamRadius = 0.16f;
    private const float BlinkTime = 3f;
    private const float CollectTime = 0.3f;
    // A cap shot off a head: how long it flies, how high above the head it goes, and how long the
    // ring and column of light take to come up once it lands
    public const float FlightTime = 1.35f;
    private const float FlightHeight = 2.2f;
    // How far below a ceiling the top of the arc stays (the tumbling hat, scaled up as it pops off)
    private const float CeilingGap = 0.45f;
    // How long after leaving the head it can be caught in the air (so the knock-off is seen first)
    public const float CatchDelay = 0.15f;
    private const float AppearTime = 0.3f;

    public int Id { get; private set; }
    public int OwnerActor { get; private set; }
    // Where it rests on the ground, without its bobbing
    public Vector3 BasePosition { get; private set; }
    // The hat itself, e.g. for the death camera to watch it fly
    public Transform Pivot => pivot;
    // Seconds until it vanishes (infinite in the shooting range); it blinks for the last BlinkTime
    public float SecondsLeft => float.IsInfinity(expiresAt) ? float.PositiveInfinity : expiresAt - Time.time;
    public bool Expiring => SecondsLeft <= BlinkTime;
    // Down where it can be taken (always, unless it was shot off a head and is still flying)
    public bool Landed => Time.time >= landsAt;
    // Can be taken: landed, or flying for at least CatchDelay
    public bool Catchable => Time.time >= launchedAt + CatchDelay;
    // Where a player has to reach to take it: its resting point once landed, the flying hat before
    public Vector3 PickupPoint => Landed || pivot == null ? BasePosition : pivot.position;
    internal float VisualFlightElapsed => Time.time - launchedAt;
    internal Vector3 PickupPointAt(float elapsed) => elapsed >= FlightTime ? BasePosition :
        CapFlight.Position(flightFrom, BasePosition + Vector3.up * FloatHeight, tumbleAxis, flightHeight, elapsed / FlightTime);

    private Transform pivot;
    private Renderer[] renderers;
    private LineRenderer ring;
    private Renderer padTicks;
    private static Mesh padTickMesh;
    private bool golden;
    private SpriteRenderer[] sparkles;
    private float sparkleScale = 1f;
    private const float SparkleWorldSize = 0.24f;
    internal const float ObjectiveCapSparkleSizeFactor = 0.85f;
    private Renderer goldenPedestal;
    private BeaconPillar beam;
    private Renderer pool;
    // How much of the ring is drawn (the time left), so it's only rebuilt when that changes
    private int ringShown = -1;
    private float lifetime;
    // The last whole second ticked in the blinking countdown
    private int tickedSecond = -1;
    private static Material markerMaterial;
    private float markerSize;
    private Light glow;
    private Color color;
    private float expiresAt;
    private float collectedAt = -1f;
    private Vector3 collectFrom;
    private MaterialPropertyBlock block;
    // A flight off a head: where from, when it lands, and which way it tumbles
    private bool flying;
    private Vector3 flightFrom;
    private float flightHeight = FlightHeight;
    private float launchedAt, landsAt = -1f;
    private Vector3 tumbleAxis = Vector3.right;
    private float glowIntensity;
    private TrailRenderer flightTrail;
    private bool replayStationary;
    private float replayCollectAge = -1f;
    private Quaternion collectRotation;
    private Vector3 collectScale;
    private bool deniedPickup, caughtInFlight;
    private readonly Vector3[] starHomes = new Vector3[4];
    private static readonly Color StarGold = new Color(1f, .94f, .76f, .96f);
    private bool? lastVisible;
    private int pooledHat;
    internal int Hat => pooledHat;
    private bool pooledObjective, reusable, inPool;
    private PlayerCap hatView;
    private static readonly System.Collections.Generic.List<CapPickup> idlePickups = new();
    private static int poolHits, poolMisses;
    internal static int PoolHits => poolHits;
    internal static int PoolMisses => poolMisses;
    private static int IdleLimit => Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer ? 6 : 12;
    private static readonly System.Collections.Generic.List<CapPickup> active = new();
    private static readonly CapPickup[] lit = new CapPickup[4];
    private static readonly float[] lightDistance = new float[4];
    private static int lightFrame = -1;
    private static Camera frameCamera;
    private static int cameraFrame = -1;
    internal static int ActiveCount => active.Count;

    private static readonly List<Renderer> hiddenNearEye = new();
    private static Camera drawingCamera;

    private void OnEnable()
    {
        if (active.Contains(this)) return;
        active.Add(this);
        if (active.Count != 1) return;
        RenderPipelineManager.beginCameraRendering += BeginView;
        RenderPipelineManager.endCameraRendering += EndView;
    }

    private void OnDisable()
    {
        lightFrame = -1;
        if (!active.Remove(this) || active.Count != 0) return;
        RenderPipelineManager.beginCameraRendering -= BeginView;
        RenderPipelineManager.endCameraRendering -= EndView;
        RestoreView();
    }

    private static void BeginView(ScriptableRenderContext context, Camera camera)
    {
        if (Player.Local == null || camera != Player.Local.normalCam) return;
        RestoreView();
        drawingCamera = camera;
        Vector3 eye = camera.transform.position;
        foreach (CapPickup pickup in active)
            pickup.HideNearEye(eye, hiddenNearEye);
    }

    private static void EndView(ScriptableRenderContext context, Camera camera)
    {
        if (camera == drawingCamera) RestoreView();
    }

    private static void RestoreView()
    {
        foreach (Renderer r in hiddenNearEye)
            if (r != null) r.forceRenderingOff = false;
        hiddenNearEye.Clear();
        drawingCamera = null;
    }

    // Also called by the replay camera for manually sampled (disabled) pickup scripts.
    // Follow the moving hat through flight and collection. Keep the ground marker readable
    // and leave renderer.enabled alone so blinking, landing and pooling retain their state.
    internal void HideNearEye(Vector3 eye, List<Renderer> hidden)
    {
        if (pivot == null || renderers == null) return;
        const float clearance = 1.25f;
        if ((pivot.position - eye).sqrMagnitude > clearance * clearance) return;
        foreach (Renderer r in renderers)
        {
            if (r == ring || r == pool || r == padTicks || r == goldenPedestal) continue;
            HideForView(r, hidden);
        }
        // The ribbon can be created after the renderer cache.
        HideForView(flightTrail, hidden);
    }

    private static void HideForView(Renderer r, List<Renderer> hidden)
    {
        if (r == null || r.forceRenderingOff) return;
        r.forceRenderingOff = true;
        hidden.Add(r);
    }

    private static Camera VisualCamera()
    {
        if (cameraFrame != Time.frameCount) { cameraFrame = Time.frameCount; frameCamera = Manager.ViewCamera; }
        return frameCamera;
    }

    private bool HasLightBudget()
    {
        int limit = GameSettings.LowDetail ? 1 : Application.isMobilePlatform || Application.platform == RuntimePlatform.WebGLPlayer ? 2 : 4;
        if (lightFrame != Time.frameCount)
        {
            lightFrame = Time.frameCount;
            Camera camera = VisualCamera();
            Vector3 eye = camera != null ? camera.transform.position : Vector3.zero;
            for (int i = 0; i < lit.Length; i++) { lit[i] = null; lightDistance[i] = float.PositiveInfinity; }
            foreach (CapPickup cap in active)
            {
                if (cap == null || cap.glow == null || cap.flying) continue;
                float distance = (cap.transform.position-eye).sqrMagnitude;
                if (distance >= lightDistance[limit-1]) continue;
                int at = limit-1;
                while (at > 0 && lightDistance[at-1] > distance)
                { lit[at] = lit[at-1]; lightDistance[at] = lightDistance[at-1]; at--; }
                lit[at] = cap; lightDistance[at] = distance;
            }
        }
        for (int i = 0; i < limit; i++) if (lit[i] == this) return true;
        return false;
    }

    // mine: the local player's own cap, whose column of light is white, so it's easy to tell apart
    // flyFrom: knocked off a head there by a cap shot, so it flies to position first (and its time on
    // the ground starts when it lands)
    public static CapPickup Create(int id, Vector3 position, int ownerActor, int hat, Color color, float lifetime, bool mine, Vector3 flyFrom, bool stationary = false, Color? flightTint = null)
    {
        return Acquire(id,position,ownerActor,hat,color,lifetime,mine,flyFrom,stationary,flightTint,false);
    }

    // Only the live manager may opt into reuse. Replay and death-camera targets retain independent lifetimes.
    internal static CapPickup Acquire(int id, Vector3 position, int ownerActor, int hat, Color color, float lifetime,
        bool mine, Vector3 flyFrom, bool stationary = false, Color? flightTint = null, bool allowPool = true)
    {
        CapPickup pickup = null;
        if (allowPool)
        {
            for (int i = idlePickups.Count-1; i >= 0; i--)
            {
                CapPickup candidate = idlePickups[i];
                if (candidate == null) { idlePickups.RemoveAt(i); continue; }
                if (candidate.pooledHat != hat || candidate.pooledObjective != (id < 0)) continue;
                pickup = candidate; idlePickups.RemoveAt(i); break;
            }
            if (pickup == null) poolMisses++; else poolHits++;
        }
        if (pickup == null)
        {
            GameObject root = new GameObject("Cap Pickup " + id);
            root.transform.position = position;
            pickup = root.AddComponent<CapPickup>();
            pickup.Id = id;
            pickup.color = color;
            pickup.pooledHat = hat;
            pickup.pooledObjective = id < 0;
            pickup.Build(hat,mine);
        }
        pickup.reusable = allowPool;
        pickup.inPool = false;
        pickup.Id = id;
        pickup.OwnerActor = ownerActor;
        pickup.BasePosition = position;
        pickup.transform.SetParent(null,true);
        pickup.transform.SetPositionAndRotation(position,Quaternion.identity);
        pickup.transform.localScale = Vector3.one;
        pickup.ResetVisual(color,mine);
        pickup.replayStationary = stationary;
        if (stationary) pickup.PlaceOnGround(lifetime);
        else pickup.Launch(flyFrom, lifetime, flightTint ?? color);
        pickup.gameObject.SetActive(true);
        return pickup;
    }

    private void ResetVisual(Color tint, bool mine)
    {
        color = tint;
        collectedAt = -1f; replayCollectAge = -1f; tickedSecond = -1; lastVisible = null;
        markerSize = 0f; ringShown = -1; flying = false;
        foreach (Renderer renderer in renderers) if (renderer != null) renderer.enabled = true;
        if (flightTrail != null) { flightTrail.emitting = false; flightTrail.Clear(); }
        if (hatView != null) hatView.SetColor(tint);
        RestoreStars();
        block.Clear();
        block.SetTexture("_BaseMap",Texture2D.whiteTexture);
        block.SetTexture("_MainTex",Texture2D.whiteTexture);
        block.SetColor("_BaseColor",tint); block.SetColor("_Color",tint);
        block.SetColor("_EmissionColor",tint*1.5f);
        ring.SetPropertyBlock(block); padTicks.SetPropertyBlock(block);
        Color soft = new Color(tint.r,tint.g,tint.b,.35f);
        block.SetTexture("_BaseMap",HoverVisuals.GlowTexture()); block.SetTexture("_MainTex",HoverVisuals.GlowTexture());
        block.SetColor("_BaseColor",soft); block.SetColor("_Color",soft); block.SetColor("_EmissionColor",Color.black);
        pool.SetPropertyBlock(block);
        Color beacon = mine ? Color.white : tint;
        beam.SetColor(new Color(beacon.r,beacon.g,beacon.b,.42f),.72f);
        beam.SetRise(0f);
        ring.transform.localScale = Vector3.zero;
        pool.transform.localScale = Vector3.zero;
        DrawRing(1f);
        glow.color = tint; glow.intensity = 0f; glow.enabled = false;
        pivot.localPosition = Vector3.up*FloatHeight;
        pivot.localRotation = Quaternion.identity;
        pivot.localScale = Vector3.one*.7f;
        UpdateSparkles(0f);
    }

    internal void Release()
    {
        if (inPool) return;
        if (!reusable) { Destroy(gameObject); return; }
        inPool = true;
        if (flightTrail != null) { flightTrail.emitting = false; flightTrail.Clear(); }
        gameObject.SetActive(false);
        transform.SetParent(null,true);
        for (int i = idlePickups.Count-1; i >= 0; i--) if (idlePickups[i] == null) idlePickups.RemoveAt(i);
        if (idlePickups.Count < IdleLimit) idlePickups.Add(this);
        else Destroy(gameObject);
    }

    internal static System.Collections.IEnumerator PrewarmPool()
    {
        // Prime both normal and objective geometry, with no pickup audio or game registration.
        for (int kind = 0; kind < 3; kind++)
        {
            int id = kind == 0 ? 1 : -100;
            int hat = kind == 2 ? Hats.GoldenCap : Hats.Cap;
            bool exists = false;
            foreach (CapPickup candidate in idlePickups)
                if (candidate != null && candidate.pooledHat == hat && candidate.pooledObjective == (id < 0)) { exists = true; break; }
            if (exists) continue;
            CapPickup sample = Acquire(id,Vector3.up*10000f,-1,hat,Color.white,float.PositiveInfinity,false,Vector3.up*10000f,true);
            // This is a planned allocation, not a miss during gameplay.
            poolMisses--;
            sample.flightTrail = HoverVisuals.CapFlightTrail(sample.pivot,Color.white);
            sample.Release();
            yield return null;
        }
    }

    private void Build(int hat, bool mine)
    {
        block = new MaterialPropertyBlock();

        // The hat sits on an invisible head the size of a player's
        pivot = new GameObject("Head").transform;
        pivot.SetParent(transform, false);
        pivot.localPosition = Vector3.up * FloatHeight;
        pivot.localScale = Vector3.one * 0.7f;
        hatView = PlayerCap.AttachPickup(pivot, color, hat);

        Color beamColor = mine ? Color.white : color;
        // On the floor: the ring to step into, a soft pool of light inside it
        ring = MarkerLine("Pickup ring", color, Texture2D.whiteTexture);
        ring.alignment = LineAlignment.TransformZ;
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localPosition = Vector3.up * (0.03f - GroundOffset);
        ring.startWidth = ring.endWidth = 0.06f;
        DrawRing(1f);
        bool objectiveCap = Id < 0;
        golden = objectiveCap && hat == Hats.GoldenCap;
        // All eight brackets share one mesh and renderer instead of eight line renderers.
        var brackets = new GameObject("Pickup pad brackets", typeof(MeshFilter), typeof(MeshRenderer));
        brackets.transform.SetParent(ring.transform, false);
        brackets.GetComponent<MeshFilter>().sharedMesh = PadTickMesh();
        padTicks = brackets.GetComponent<MeshRenderer>();
        padTicks.sharedMaterial = markerMaterial;
        padTicks.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        padTicks.receiveShadows = false;
        block.Clear();
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * 1.5f);
        block.SetTexture("_BaseMap", Texture2D.whiteTexture);
        block.SetTexture("_MainTex", Texture2D.whiteTexture);
        padTicks.SetPropertyBlock(block);

        pool = FloorPool(color);
        // Brand-shaped glints, not more point lights. They become visible on landing.
        float sparkleDiameter = objectiveCap || hat == Hats.GoldenCap ? SparkleWorldSize * ObjectiveCapSparkleSizeFactor : SparkleWorldSize;
        sparkles = CreateSparkles(transform, sparkleDiameter, 0.64f, FloatHeight + 0.34f, out sparkleScale);
        for (int i = 0; i < sparkles.Length; i++) starHomes[i] = sparkles[i].transform.localPosition;
        if (golden)
        {
            var disk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disk.name = "Golden cap presentation pad";
            disk.transform.SetParent(transform, false);
            disk.transform.localPosition = Vector3.up * (0.008f - GroundOffset);
            disk.transform.localScale = new Vector3(1.65f, 0.012f, 1.65f);
            Collider col = disk.GetComponent<Collider>();
            col.enabled = false;
            Destroy(col);
            goldenPedestal = disk.GetComponent<Renderer>();
            goldenPedestal.sharedMaterial = DroneBody.ShellMaterial;
            goldenPedestal.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            block.Clear();
            block.SetColor("_BaseColor", new Color(0.16f, 0.13f, 0.09f));
            goldenPedestal.SetPropertyBlock(block);
        }
        UpdateSparkles(0f);

        // A soft column of light rising from the floor through the hat keeps it findable from across the map
        beam = BeaconPillar.Create(transform, Vector3.up * (0.02f - GroundOffset), BeamHeight, BeamRadius, new Color(beamColor.r, beamColor.g, beamColor.b, 0.42f), 0.72f);

        glow = gameObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = color;
        glow.range = 2.6f;
        glow.intensity = glowIntensity = 1.05f;
        glow.shadows = LightShadows.None;

        renderers = GetComponentsInChildren<Renderer>(true);
    }

    // The ring on the floor, drawn round 'share' of the way (1: a full circle), from the top clockwise
    private void DrawRing(float share)
    {
        int segments = Mathf.Clamp(Mathf.CeilToInt(share * RingSegments), 0, RingSegments);
        if (segments == ringShown) return;
        ringShown = segments;
        bool full = segments >= RingSegments;
        ring.loop = full;
        ring.positionCount = full ? RingSegments : segments + 1;
        for (int i = 0; i < ring.positionCount; i++)
        {
            float angle = Mathf.PI / 2f - i * (2f * Mathf.PI / RingSegments);
            ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * RingRadius);
        }
    }

    // A flat quad on the floor painted with a round falloff (HoverVisuals.GlowTexture): a pool of light
    private Renderer FloorPool(Color tint)
    {
        GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Quad);
        disc.name = "Pickup pool";
        // No collider: nothing should trip over it or be stopped by it
        DestroyImmediate(disc.GetComponent<Collider>());
        disc.transform.SetParent(transform, false);
        disc.transform.localPosition = Vector3.up * (0.02f - GroundOffset);
        disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        disc.transform.localScale = new Vector3(RingRadius * 2.2f, RingRadius * 2.2f, 1f);
        Renderer r = disc.GetComponent<Renderer>();
        r.sharedMaterial = HoverVisuals.PoolMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        Color soft = new Color(tint.r, tint.g, tint.b, 0.35f);
        block.SetTexture("_BaseMap", HoverVisuals.GlowTexture());
        block.SetTexture("_MainTex", HoverVisuals.GlowTexture());
        block.SetColor("_BaseColor", soft);
        block.SetColor("_Color", soft);
        block.SetColor("_EmissionColor", Color.black);
        r.SetPropertyBlock(block);
        return r;
    }

    private void PlaceOnGround(float lifetime)
    {
        this.lifetime = lifetime;
        flying = false;
        launchedAt = Time.time - FlightTime;
        landsAt = Time.time;
        expiresAt = landsAt + lifetime;
        pivot.localPosition = Vector3.up * FloatHeight;
        pivot.localRotation = Quaternion.identity;
        pivot.localScale = Vector3.one * 0.7f;
        ring.enabled = pool.enabled = true;
        ring.transform.localScale = Vector3.one;
        pool.transform.localScale = new Vector3(RingRadius*2.2f,RingRadius*2.2f,1f);
        beam.SetVisible(true);
        beam.SetRise(1f);
    }

    private void Launch(Vector3 from, float lifetime, Color flightTint)
    {
        this.lifetime = lifetime;
        flying = true;
        flightFrom = from;
        flightHeight = ClearFlightHeight(from, BasePosition + Vector3.up * FloatHeight);
        launchedAt = Time.time;
        landsAt = launchedAt + FlightTime;
        expiresAt = landsAt + lifetime;
        // End over end along the way it flies (or any way, flying straight up)
        Vector3 travel = BasePosition - from;
        travel.y = 0f;
        Vector3 axis = Vector3.Cross(Vector3.up, travel);
        tumbleAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Quaternion.Euler(0f, OwnerActor * 137.5f, 0f) * Vector3.right;
        // The ground marks come up once it lands
        ring.enabled = pool.enabled = false;
        padTicks.enabled = false;
        foreach (SpriteRenderer star in sparkles) star.enabled = false;
        if (goldenPedestal != null) goldenPedestal.enabled = false;
        beam.SetVisible(false);
        glow.intensity = 0f;
        Fly(launchedAt);
        flightTrail = HoverVisuals.CapFlightTrail(pivot, flightTint);
    }

    // FlightHeight, or less where a ceiling over the path is closer. Static map geometry only, so
    // every machine (and the host's pickup checks, PickupPointAt) gets the same arc.
    private static float ClearFlightHeight(Vector3 from, Vector3 rest)
    {
        float top = Mathf.Max(from.y, rest.y);
        float height = FlightHeight;
        int world = Physics.DefaultRaycastLayers & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));
        for (int i = 0; i <= 4; i++)
        {
            Vector3 at = Vector3.Lerp(from, rest, i / 4f);
            at.y = top;
            if (Physics.Raycast(at, Vector3.up, out RaycastHit hit, FlightHeight + CeilingGap, world, QueryTriggerInteraction.Ignore))
            {
                height = Mathf.Min(height, hit.distance - CeilingGap);
            }
        }
        return Mathf.Max(0f, height);
    }

    // The cap tumbles along the shot direction and settles upright.
    internal void ReplayFlight(float elapsed)
    {
        ReplaySample(elapsed, true);
    }

    // The same visual state machine as live play, driven by recorded age rather than Time.time.
    // A pickup already present at the first frame is sampled silently, including its expiry ring.
    internal void ReplaySample(float elapsed, bool audio)
    {
        elapsed = Mathf.Max(0f, elapsed);
        float origin = replayStationary ? landsAt : launchedAt;
        if (beam != null) beam.enabled = false;
        SampleVisual(origin + elapsed, audio, true);
        if (beam != null) beam.Sample(elapsed);
        SampleReplayRibbon(elapsed);
    }

    private void SampleReplayRibbon(float elapsed)
    {
        if (flightTrail == null) return;
        flightTrail.emitting = false;
        flightTrail.Clear();
        if (!HudFeedback.DecorativeMotion) return;
        float end = Mathf.Min(elapsed, FlightTime);
        if (replayCollectAge >= 0f) end = Mathf.Min(end, replayCollectAge);
        float start = Mathf.Max(0f, elapsed - flightTrail.time);
        if (end <= start) return;
        // Rebuild only the short visible tail from the same flight curve. The Unity trail's
        // automatic wall-clock aging would otherwise change its length during slow motion.
        Vector3 rest = transform.position + Vector3.up * FloatHeight;
        int steps = Mathf.Clamp(Mathf.CeilToInt((end - start) * 60f), 1, 16);
        for (int i = 0; i <= steps; i++)
        {
            float age = Mathf.Lerp(start, end, i / (float)steps);
            flightTrail.AddPosition(CapFlight.Position(flightFrom, rest, tumbleAxis, flightHeight, age / FlightTime));
        }
    }

    internal void ReplayCollect(float elapsed, bool denied, bool audio, bool? aerial = null)
    {
        if (replayCollectAge >= 0f) return;
        ReplaySample(elapsed, false);
        replayCollectAge = elapsed;
        BeginCollection((replayStationary ? landsAt : launchedAt) + elapsed, denied, audio, aerial);
    }

    private void UpdateFlightRibbon(bool inFlight)
    {
        if (flightTrail == null) return;
        bool decorative = HudFeedback.DecorativeMotion;
        flightTrail.emitting = inFlight && decorative;
        if (!decorative && flightTrail.positionCount > 0) flightTrail.Clear();
    }

    private void Fly(float time)
    {
        float s = Mathf.Clamp01((time - launchedAt) / FlightTime);
        Vector3 rest = transform.position + Vector3.up * FloatHeight;
        pivot.position = CapFlight.Position(flightFrom, rest, tumbleAxis, flightHeight, s);
        pivot.rotation = HudFeedback.DecorativeMotion ? Quaternion.AngleAxis(CapFlight.Tumble(s), tumbleAxis) : Quaternion.identity;
        // Keep the catch point on the shared simulation curve. Only the artwork pops.
        float launch = HudFeedback.DecorativeMotion ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(s / .22f)) : 0f;
        pivot.localScale = Vector3.one * (Mathf.Lerp(.6f, .7f, s) + .16f * launch);
        // Carry the gold stamp into the flight. The glints open when the catch window starts.
        float catchGlow = Mathf.Clamp01((time - launchedAt - CatchDelay) / .34f);
        ShowStars(Mathf.Sin(Mathf.PI * catchGlow), .23f + .42f * catchGlow, StarGold);
    }

    private LineRenderer MarkerLine(string label, Color tint, Texture texture)
    {
        GameObject part = new GameObject(label);
        part.transform.SetParent(transform, false);
        LineRenderer line = part.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        if (markerMaterial == null)
        {
            markerMaterial = new Material(HoverVisuals.GlowMaterial()) { name = "Cap pickup light" };
            markerMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            markerMaterial.EnableKeyword("_EMISSION");
        }
        line.sharedMaterial = markerMaterial;
        line.generateLightingData = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        block.SetTexture("_BaseMap", texture);
        block.SetTexture("_MainTex", texture);
        block.SetColor("_BaseColor", tint);
        block.SetColor("_Color", tint);
        block.SetColor("_EmissionColor", tint * 1.5f);
        line.SetPropertyBlock(block);
        return line;
    }

    private void RestoreStars()
    {
        for (int i = 0; i < sparkles.Length; i++)
        {
            sparkles[i].transform.localPosition = starHomes[i];
            sparkles[i].color = StarGold;
        }
    }

    // Reuse the four pad glints. Position from sampled time so slow-motion replay follows live play.
    private void ShowStars(float strength, float radius, Color tint)
    {
        bool visible = strength > .001f && HudFeedback.DecorativeMotion;
        Camera camera = visible ? VisualCamera() : null;
        for (int i = 0; i < sparkles.Length; i++)
        {
            SpriteRenderer star = sparkles[i];
            if (star.enabled != visible) star.enabled = visible;
            if (!visible) continue;
            Vector3 offset = starHomes[i] - Vector3.up * (FloatHeight + .34f);
            star.transform.localPosition = pivot.localPosition + Vector3.up * .24f + offset * (radius / .64f);
            if (camera != null) star.transform.rotation = camera.transform.rotation;
            star.transform.localScale = Vector3.one * (sparkleScale * strength);
            star.color = tint;
        }
    }

    public void Collected(bool denied) => Collected(denied, flying && Time.time < landsAt);

    internal void Collected(bool denied, bool aerial)
    {
        if (collectedAt >= 0f) return;
        BeginCollection(Time.time, denied, true, aerial);
        if (!reusable) Destroy(gameObject, CollectTime);
    }

    private void BeginCollection(float time, bool denied, bool audio, bool? aerial = null)
    {
        collectedAt = time;
        deniedPickup = denied;
        caughtInFlight = aerial ?? (flying && time < landsAt);
        collectScale = pivot.localScale;
        // A last-second catch can arrive during the invisible part of the expiry blink.
        if (lastVisible == false)
            foreach (Renderer r in renderers) if (r != null && r != flightTrail) r.enabled = true;
        if (flightTrail != null) flightTrail.emitting = false;
        collectFrom = pivot.localPosition;
        collectRotation = pivot.rotation;
        foreach (SpriteRenderer star in sparkles) star.enabled = false;
        if (goldenPedestal != null) goldenPedestal.enabled = false;
        if (beam != null) beam.SetVisible(false);
        ring.enabled = padTicks.enabled = pool.enabled = markerSize > 0f;
        DrawRing(1f);
        if (glow != null) glow.color = denied ? Color.white : color;
        if (audio) GameSfx.PlayAt(GameSfx.CapCollected, pivot.position,
            .034f, 35f, denied ? .82f : caughtInFlight ? 1.16f : 1f);
    }

    private void Update() => SampleVisual(Time.time, true, false);

    private void SampleVisual(float time, bool audio, bool replay)
    {
        if (collectedAt >= 0f)
        {
            float t = Mathf.Clamp01((time - collectedAt) / CollectTime);
            // The ring snaps in round the cap, the pool goes with it
            float k = markerSize * (1f - t) * (1f - t);
            ring.transform.localScale = Vector3.one * k;
            pool.transform.localScale = new Vector3(RingRadius * 2.2f * k, RingRadius * 2.2f * k, 1f);
            bool motion = HudFeedback.DecorativeMotion;
            float ease = t * (2f - t);
            float pop = motion ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / .42f)) : 0f;
            float lift = deniedPickup ? .38f : caughtInFlight ? .65f : 1.05f;
            pivot.localPosition = collectFrom + Vector3.up * (motion ? lift * ease : 0f);
            pivot.localScale = collectScale * (1f + .18f * pop) * (1f - t * t);
            float turn = deniedPickup ? -100f : caughtInFlight ? 235f : 165f;
            pivot.rotation = Quaternion.AngleAxis(motion ? turn * ease : 0f, Vector3.up) * collectRotation;
            float radius = deniedPickup ? Mathf.Lerp(.76f, .06f, ease) : Mathf.Lerp(.16f, caughtInFlight ? .96f : .78f, ease);
            ShowStars(Mathf.Sin(Mathf.PI * t), radius, deniedPickup ? UITheme.Shield : StarGold);
            if (glow != null) { glow.enabled = !flying && HasLightBudget(); glow.intensity = (motion ? 3f : 1f) * (1f - t); }
            if (t >= 1f && reusable && !replay) Release();
            return;
        }

        if (flying)
        {
            if (time < landsAt)
            {
                Fly(time);
                UpdateFlightRibbon(true);
                return;
            }
            // Landed: the ring, column of light and glow come up
            flying = false;
            if (flightTrail != null) flightTrail.emitting = false;
            Fly(landsAt);
            RestoreStars();
            pivot.localRotation = Quaternion.identity;
            pivot.localScale = Vector3.one * 0.7f;
            ring.enabled = pool.enabled = true;
            padTicks.enabled = true;
            foreach (SpriteRenderer star in sparkles) star.enabled = true;
            beam.SetVisible(true);
            if (goldenPedestal != null) goldenPedestal.enabled = true;
            if (audio) GameSfx.PlayAt(GameSfx.CapLand, transform.position, 0.037f, 40f);
        }
        float landedFor = time - landsAt;
        // Landing: the ring springs out a little past its size and settles, with a flash of light
        float s = Mathf.Clamp01(landedFor / AppearTime);
        float rise = s >= 1f ? 1f : 1f - Mathf.Pow(1f - s, 3f) + Mathf.Sin(s * Mathf.PI) * 0.12f;
        float pulse = Mathf.Sin(landedFor * 3f);
        markerSize = rise;
        ring.transform.localScale = Vector3.one * markerSize;
        float poolSize = RingRadius * 2.2f * rise * (1f + 0.04f * pulse);
        pool.transform.localScale = new Vector3(poolSize, poolSize, 1f);
        beam.SetRise(Mathf.Min(1f, rise) * (1f + 0.06f * pulse));
        float flash = Mathf.Max(0f, 1f - landedFor / 0.5f);
        glow.intensity = glowIntensity * (1f + 0.12f * pulse + 2f * flash);

        // The ring drains like a clock as its time on the ground runs out (a full circle when it never does)
        if (!float.IsInfinity(expiresAt) && lifetime > 0f) DrawRing(Mathf.Clamp01((expiresAt - time) / lifetime));

        if (time >= expiresAt)
        {
            if (audio) GameSfx.PlayAt(GameSfx.CapVanish, pivot.position, 0.025f, 40f);
            if (!replay)
            {
                if (reusable && Manager.Instance != null) Manager.Instance.ForgetCapVisual(Id,this);
                Release();
            }
            else gameObject.SetActive(false);
            return;
        }

        // Turn and bob, like a hat on a hovering drone
        pivot.localPosition = Vector3.up * (FloatHeight + Mathf.Sin(landedFor * 2.2f) * 0.05f);
        pivot.rotation = Quaternion.Euler(0f, 70f * landedFor, 0f);

        UpdateSparkles(landedFor);

        // Blink faster and faster in its last seconds
        float left = expiresAt - time;
        // A tick each second while it blinks
        if (left <= BlinkTime)
        {
            int second = Mathf.CeilToInt(left);
            if (second != tickedSecond) { tickedSecond = second; if (audio) GameSfx.PlayAt(GameSfx.CapTick, pivot.position, 0.03f, 30f, 1f + 0.1f * (BlinkTime - second)); }
        }
        bool visible = left > BlinkTime || Mathf.Repeat(time * Mathf.Lerp(8f, 3f, left / BlinkTime), 1f) > 0.35f;
        if (lastVisible != visible)
        {
            lastVisible = visible;
            foreach (Renderer r in renderers) if (r != null) r.enabled = visible;
        }
        if (glow != null) glow.enabled = visible && HasLightBudget();
    }

    private static Mesh PadTickMesh()
    {
        if (padTickMesh != null) return padTickMesh;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var triangles = new System.Collections.Generic.List<int>();
        var uv = new System.Collections.Generic.List<Vector2>();
        void Strip(Vector3 a, Vector3 b)
        {
            Vector3 side = Vector3.Cross(Vector3.forward, (b - a).normalized) * 0.0225f;
            int k = vertices.Count;
            vertices.Add(a - side); vertices.Add(a + side); vertices.Add(b + side); vertices.Add(b - side);
            uv.Add(Vector2.zero); uv.Add(Vector2.up); uv.Add(Vector2.one); uv.Add(Vector2.right);
            triangles.Add(k); triangles.Add(k + 1); triangles.Add(k + 2);
            triangles.Add(k); triangles.Add(k + 2); triangles.Add(k + 3);
        }
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Vector3 tangent = new Vector3(-radial.y, radial.x, 0f);
            Vector3 tip = radial * (RingRadius - 0.05f);
            Strip(radial * (RingRadius - 0.15f) - tangent * 0.10f, tip);
            Strip(tip, radial * (RingRadius - 0.15f) + tangent * 0.10f);
        }
        padTickMesh = new Mesh { name = "Shared cap pickup brackets" };
        padTickMesh.SetVertices(vertices); padTickMesh.SetUVs(0, uv); padTickMesh.SetTriangles(triangles, 0);
        padTickMesh.RecalculateNormals(); padTickMesh.RecalculateBounds(); padTickMesh.UploadMeshData(true);
        return padTickMesh;
    }

    private void UpdateSparkles(float time) =>
        TwinkleSparkles(sparkles, sparkleScale, time);

    // Shared with the worn Golden Cap. The sprite is UI artwork, so normalize its
    // imported dimensions to a world-space diameter instead of trusting its PPU.
    internal static SpriteRenderer[] CreateSparkles(Transform parent, float diameter, float radius, float height, out float scale)
    {
        var stars = new SpriteRenderer[4];
        Sprite sparkle = UITheme.Sparkle;
        Vector3 size = sparkle != null ? sparkle.bounds.size : Vector3.one;
        scale = diameter / Mathf.Max(0.001f, Mathf.Max(size.x, size.y));
        for (int i = 0; i < stars.Length; i++)
        {
            var star = new GameObject("Capshot sparkle", typeof(SpriteRenderer));
            star.layer = parent.gameObject.layer;
            star.transform.SetParent(parent, false);
            float angle = (i + 0.5f) * 2f * Mathf.PI / stars.Length;
            star.transform.localPosition = new Vector3(Mathf.Cos(angle) * radius,
                height + (i % 2 == 0 ? 0.1f : -0.1f) * radius, Mathf.Sin(angle) * radius);
            star.transform.localRotation = Quaternion.Euler(0f, 90f - angle * Mathf.Rad2Deg, 0f);
            var sprite = star.GetComponent<SpriteRenderer>();
            sprite.sprite = sparkle;
            sprite.color = StarGold;
            sprite.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            sprite.receiveShadows = false;
            stars[i] = sprite;
        }
        return stars;
    }

    internal static void TwinkleSparkles(SpriteRenderer[] stars, float scale, float time)
    {
        Camera cam = VisualCamera();
        bool motion = HudFeedback.DecorativeMotion && !GameSettings.ReducedMotion;
        for (int i = 0; i < stars.Length; i++)
        {
            SpriteRenderer sprite = stars[i];
            if (cam != null) sprite.transform.rotation = cam.transform.rotation;

            // Different phases and tempos keep the glints from chasing each other around the cap.
            float glint = 1f;
            if (motion)
            {
                float wave = 0.5f + 0.5f * Mathf.Cos(time * (3.4f + 0.43f * i) + i * 2.4f);
                glint = wave * wave;
            }
            sprite.transform.localScale = Vector3.one * (scale * Mathf.Lerp(0.55f, 1f, glint));
            Color tint = sprite.color;
            tint.a = Mathf.Lerp(0.24f, 0.96f, glint);
            sprite.color = tint;
        }
    }
}
