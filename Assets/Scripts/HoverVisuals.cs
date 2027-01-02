using UnityEngine;

// Makes the players look like they hover instead of walk. Added by Player at runtime, so no prefab changes
// are needed. Runs on every client from how the player moves on this machine (measured in LateUpdate,
// after Fusion has placed the body for the frame), so it needs no network traffic.
//  - The body floats a few centimetres up and bobs gently (less while moving, as if the thrusters hold
//    it steady). It leans into the direction it moves on a spring, so it tips into a start, and rocks
//    back a little when it brakes, like a drone.
//  - Hits rock it on the same spring (Jolt, from Player when its health drops).
//  - Downed in Outbreak (Player.IsDowned): it drops out of its hover, slumps over onto its side and
//    lies there wobbling, now and then sputtering up a few centimetres as if trying to take off, its
//    jets dead and its glow flickering. It rights itself when revived.
//  - A hover cushion: the body sinks on landing and dips as it lifts off, then springs back
//    (Suspension; Player also lets the local player's gun ride it).
//  - The drone's jets, from how fast it rises and moves (DroneBody.SetThrust), an air dash's rocket
//    exhaust, and dust blown off the ground by landings, jumps and slides (ShotEffects).
//  - A soft glow on the ground under the body (brightest in the middle, fading to nothing at its edge, so
//    it reads as light rather than a solid disc), in the player's colour (the team colour in Team
//    Deathmatch). It pulses with the bob and brightens while moving. It stays on the ground during a
//    jump, fading and spreading with height, so it shows where a player in the air is over. A small
//    real-time light tints the ground too, but only on the MaxLitDrones drones nearest the camera
//    (chosen once a frame, SelectLitDrones): a light on every drone made each mesh near one pay for
//    extra per-pixel lights, a cost that grew with every bot on every machine.
//  - A contact shadow under the glow (Resources/ContactShadow.shader): a soft dark pool, one extra draw per
//    drone, that grows larger and fainter as the drone rises and is gone at glowFadeHeight (beyond 30 m
//    when particles are below High).
//  - Turning: the body lags the head a little (the head and cap keep facing the look), and each shot
//    (Weapon.LastShotTime) kicks the body back.
// Only the body model moves: the hitboxes stay put, so the lean and cushion are kept small to keep them lined up.
public class HoverVisuals : MonoBehaviour
{
    // Degrees of lean per m/s, and the most it leans (walking is about 10 m/s, sprinting about 15)
    public float leanPerSpeed = 0.5f;
    public float maxLean = 8f;
    // How high the body floats above where it used to stand, and how far it bobs up and down
    public float lift = 0.05f;
    public float bobHeight = 0.03f;
    public float bobSpeed = 0.7f; // bobs per second
    // Share of the bob left at full speed
    [Range(0f, 1f)] public float movingBob = 0.4f;
    // The lean's spring: how quickly it follows (radians per second) and how much it rocks past (1 = not at all)
    public float leanFrequency = 12f;
    public float leanDamping = 0.5f;
    // The hover cushion: how far the body sinks for a sudden change in vertical speed (about 0.6 x this
    // per m/s of change: 3.5 cm landing from a full jump), the most it moves down or up, and its spring
    public float cushionPerSpeed = 0.006f;
    public float cushionDown = 0.07f, cushionUp = 0.04f;
    public float cushionFrequency = 16f;
    public float cushionDamping = 0.45f;
    // Above this height the glow on the ground has faded out
    public float glowFadeHeight = 4f;

    private Player player;
    private Transform body;
    private Vector3 bodyPosition;
    private Quaternion bodyRotation;

    private Vector3 lastPosition;
    private Vector3 velocity;
    private float lastVerticalSpeed, fallSpeed, airborneTime, airbornePeak;
    internal float LandingPulse { get; private set; }
    private float phase;
    private float moving;
    // Spring states: lean in degrees (pitch, roll) and the cushion in metres, each with its speed
    private Vector2 lean, leanSpeed;
    // Turning: the body lags the head by twist degrees (the head keeps facing where the player looks)
    private float twist, twistSpeed, lastYaw = float.NaN;
    private Transform head;
    private Quaternion headRest;
    // The last shot this drone's body kicked back from
    private float keptShot = -1f;
    private float cushion, cushionSpeed;
    private float feet;

    private Transform glow;
    private TrailRenderer[] movementTrails;
    private bool trailSliding;
    // How much of an air dash's rocket burn is on (0 to 1), for the ribbons; and whether they were stretched for it
    private float dashStreak;
    private bool trailDashing;
    private Renderer glowRenderer, shadowRenderer;
    private Light glowLight;
    private Color droneTint;
    // Set by ContainmentAtmosphere, 0 to 1: on emergency power the glow light reaches further, brighter
    // and fully coloured, so each drone lights the room in its own hue
    public static float DarkLightBoost;
    private MaterialPropertyBlock block;
    private Color color;
    private int colorVersion = -1;
    // Wider than the old solid disc (0.9), as the glow fades out well before its edge
    private const float GlowSize = 1.3f;
    private static Texture2D glowTexture;

    // The ground lights' budget: only the drones nearest the camera have theirs on (see the header)
    private const int MaxLitDrones = 4;
    private static readonly System.Collections.Generic.List<HoverVisuals> all = new System.Collections.Generic.List<HoverVisuals>();
    private static readonly HoverVisuals[] lit = new HoverVisuals[MaxLitDrones];
    private static readonly float[] litDistance = new float[MaxLitDrones];
    private static int litFrame = -1;

    private void OnEnable() => all.Add(this);
    private void OnDisable()
    {
        all.Remove(this);
        if (drones != null)
            foreach (DroneBody drone in drones)
                if (drone != null) drone.SetThrust(0f, 0f, reset: true, gameplay: true, off: true);
        if (movementTrails == null) return;
        foreach (TrailRenderer trail in movementTrails)
            if (trail != null) { trail.emitting = false; trail.Clear(); }
    }

    private bool IsLit()
    {
        if (litFrame != Time.frameCount) SelectLitDrones();
        for (int i = 0; i < MaxLitDrones; i++) if (lit[i] == this) return true;
        return false;
    }

    // Once a frame: the MaxLitDrones drones closest to the camera (insertion into a short sorted list)
    private static void SelectLitDrones()
    {
        litFrame = Time.frameCount;
        for (int i = 0; i < MaxLitDrones; i++) { lit[i] = null; litDistance[i] = float.MaxValue; }
        int budget = GameSettings.LowDetail ? 1 : GameSettings.CosmeticCount(MaxLitDrones);
        Camera cam = Manager.ViewCamera;
        Vector3 eye = cam != null ? cam.transform.position : Player.Local != null ? Player.Local.transform.position : Vector3.zero;
        foreach (HoverVisuals visuals in all)
        {
            if (visuals == null || visuals.glowLight == null) continue;
            float distance = (visuals.glow.position - eye).sqrMagnitude;
            if (distance >= litDistance[budget - 1]) continue;
            int at = budget - 1;
            while (at > 0 && litDistance[at - 1] > distance)
            {
                lit[at] = lit[at - 1];
                litDistance[at] = litDistance[at - 1];
                at--;
            }
            lit[at] = visuals;
            litDistance[at] = distance;
        }
    }
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), ColorId = Shader.PropertyToID("_Color");

    private static Material glowMaterial;
    private static bool glowMaterialLooked;
    private static Material shadowMaterial;

    // How far into the downed slump it is (0 up, 1 lying on its side), how far it drops, how far it
    // tips over (degrees), and which way (by player, so not every downed drone falls the same way)
    private float downed;
    private const float DownedDrop = 0.32f, DownedTilt = 62f;
    private float DownedSide => (player.ActorId & 1) == 0 ? 1f : -1f;

    // body: the model to float and lean. feetHeight: where the bottom of the body is, relative to the player.
    // layer: the body's layer, so the glow is hidden from the player's own camera like the rest of the body.
    public static HoverVisuals Attach(Player owner, Transform body, float feetHeight, int layer)
    {
        HoverVisuals visuals = owner.gameObject.AddComponent<HoverVisuals>();
        visuals.Setup(owner, body, feetHeight, layer);
        return visuals;
    }

    private void Setup(Player owner, Transform model, float feetHeight, int layer)
    {
        player = owner;
        body = model;
        if (body != null)
        {
            bodyPosition = body.localPosition;
            bodyRotation = body.localRotation;
        }
        lastPosition = transform.position;
        feet = feetHeight;
        // Each player bobs at its own point in the cycle
        phase = Mathf.Repeat(player.ActorId * 0.618034f, 1f) * Mathf.PI * 2f;
        block = new MaterialPropertyBlock();

        CreateGlow(feetHeight, layer);
        if (!player.HasInputAuthority) BuildMovementTrails(layer);
    }

    // Two short ribbons behind the remote drone, reused for all sprint and slide bursts, and stretched into
    // long streaks during an air dash. Not on your own drone, so nothing crosses your view.
    private void BuildMovementTrails(int layer)
    {
        movementTrails = new TrailRenderer[2];
        for (int i = 0; i < movementTrails.Length; i++)
        {
            var go = new GameObject("Thrust Ribbon");
            go.layer = layer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(i == 0 ? -0.17f : 0.17f, feet + 0.38f, -0.25f);
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = RibbonMaterial();
            trail.time = 0.15f;
            trail.minVertexDistance = 0.12f;
            trail.widthMultiplier = 0.12f;
            trail.widthCurve = MovementRibbonWidth;
            trail.colorGradient = MovementRibbonGradient;
            trail.textureMode = LineTextureMode.Stretch;
            trail.alignment = LineAlignment.View;
            trail.numCornerVertices = trail.numCapVertices = 0;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.emitting = false;
            movementTrails[i] = trail;
        }
        RefreshTrailColor();
    }

    // The streak behind a drone coming down from the sky at deployment (Player.BeginSkyArrival): the
    // movement ribbon, longer and wider, in the player's colour
    internal static TrailRenderer CreateArrivalStreak(Transform parent, Vector3 localPosition, Color tint)
    {
        var go = new GameObject("Arrival Streak");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        var trail = go.AddComponent<TrailRenderer>();
        trail.sharedMaterial = RibbonMaterial();
        trail.time = 0.55f;
        trail.minVertexDistance = 0.3f;
        trail.widthMultiplier = 0.55f;
        trail.widthCurve = MovementRibbonWidth;
        trail.colorGradient = MovementRibbonGradient;
        trail.textureMode = LineTextureMode.Stretch;
        trail.alignment = LineAlignment.View;
        trail.numCornerVertices = trail.numCapVertices = 0;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        TintRibbon(trail, Color.Lerp(tint, Color.white, 0.25f));
        return trail;
    }

    private void RefreshTrailColor()
    {
        if (movementTrails == null) return;
        Color tint = PlayerCap.ColorFor(player.ActorId);
        foreach (TrailRenderer trail in movementTrails) TintRibbon(trail, tint);
    }

    private void UpdateMovementTrails(bool snapped, float thrust)
    {
        if (movementTrails == null) return;
        bool clear = snapped || player.IsDead || player.IsDowned || GameSettings.ReducedMotion;
        // Sliding gets a slightly broader, more deliberate streak. Change renderer settings
        // only on a state transition, not on every frame of every remote player.
        bool sliding = !clear && player.RenderedSlideAmount > (trailSliding ? 0.25f : 0.4f);
        bool styleChanged = sliding != trailSliding;
        trailSliding = sliding;
        // Hysteresis prevents the ribbons from flickering at the shared smoothed threshold.
        float dash = clear ? 0f : dashStreak;
        bool emit = !clear && (thrust > (movementTrails[0].emitting ? .25f : .30f) || dash > .05f);
        // An air dash stretches them into long tapered streaks while its rocket burns
        bool dashing = dash > .01f;
        styleChanged |= dashing || trailDashing;
        trailDashing = dashing;
        DroneBody visible = null;
        if (drones != null)
            foreach (DroneBody drone in drones)
                if (drone != null && drone.isActiveAndEnabled) { visible = drone; break; }
        for (int i = 0; i < movementTrails.Length; i++)
        {
            TrailRenderer trail = movementTrails[i];
            if (visible != null) trail.transform.position = visible.RearNozzle(i == 0 ? -1 : 1);
            if (styleChanged)
            {
                trail.widthMultiplier = Mathf.Lerp(sliding ? 0.19f : 0.12f, 0.24f, dash);
                trail.time = Mathf.Lerp(sliding ? 0.26f : 0.15f, 0.4f, dash);
            }
            trail.emitting = emit && visible != null;
            if ((clear || visible == null) && trail.positionCount > 0) trail.Clear();
        }
    }

    // True for the glow's renderer and the contact shadow, which keep their own colour instead of the body's team tint
    public bool IsGlow(Renderer r) => r != null && (r == glowRenderer || r == shadowRenderer);

    public const string ContactShadowName = "Contact Shadow";

    private void CreateGlow(float feetHeight, int layer)
    {
        Material material = GlowMaterial();

        glow = new GameObject("Hover Glow").transform;
        glow.SetParent(transform, false);
        glow.localPosition = new Vector3(0f, feetHeight + 0.03f, 0f);
        glow.gameObject.layer = layer;

        if (material != null)
        {
            // A flat quad facing up, painted with a round falloff: a pool of light, not a solid disc
            // No collider: one under the player would trip its own movement
            GameObject disc = SetDressing.Primitive("Disc", PrimitiveType.Quad);
            disc.layer = layer;
            disc.transform.SetParent(glow, false);
            disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            disc.transform.localScale = new Vector3(GlowSize, GlowSize, 1f);
            glowRenderer = disc.GetComponent<Renderer>();
            glowRenderer.sharedMaterial = material;
            glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowRenderer.receiveShadows = false;
            glowRenderer.GetPropertyBlock(block);
            block.SetTexture("_BaseMap", GlowTexture()); // URP
            block.SetTexture("_MainTex", GlowTexture()); // built-in shaders
            glowRenderer.SetPropertyBlock(block);
        }

        if (ShadowMaterial() != null)
        {
            // The contact shadow: a soft dark pool under the glow, larger and fainter the higher the drone is
            GameObject pool = SetDressing.Primitive(ContactShadowName, PrimitiveType.Quad);
            pool.layer = layer;
            pool.transform.SetParent(glow, false);
            pool.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shadowRenderer = pool.GetComponent<Renderer>();
            shadowRenderer.sharedMaterial = shadowMaterial;
            shadowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shadowRenderer.receiveShadows = false;
        }

        GameObject lightObject = new GameObject("Light");
        lightObject.transform.SetParent(glow, false);
        lightObject.transform.localPosition = Vector3.up * 0.25f;
        glowLight = lightObject.AddComponent<Light>();
        glowLight.type = LightType.Point;
        glowLight.range = 2.5f;
        glowLight.shadows = LightShadows.None;

        RefreshColor();
    }

    // White, its alpha falling off from the middle: full at the centre, a soft shoulder, nothing at the rim
    internal static Texture2D GlowTexture()
    {
        if (glowTexture != null) return glowTexture;
        const int size = 64;
        glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Hover Glow Falloff",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * (0.6f + 0.4f * a);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        glowTexture.SetPixels32(pixels);
        glowTexture.Apply();
        return glowTexture;
    }

    // A see-through copy of the guns' beam material, which is in every build
    // The glow material for a faint round pool of light on the floor (cap pickups, Domination points):
    // see-through both ways and without the emission keyword, which would light the whole quad, not
    // just the round falloff in its texture (GlowTexture)
    // Unlike the floor/beam template, this shader explicitly multiplies vertex colour and alpha.
    // One shared transparent material for all world-space ribbons, including pooled shot beams.
    private static Material ribbonMaterial;
    private static MaterialPropertyBlock ribbonTint;
    // All gradients and curves are cached; the shader supplies the transverse core and edge.
    private static readonly AnimationCurve MovementRibbonWidth = new AnimationCurve(
        new Keyframe(0f, 0.72f), new Keyframe(0.2f, 1f), new Keyframe(0.65f, 0.48f), new Keyframe(1f, 0f));
    private static readonly AnimationCurve CapRibbonWidth = new AnimationCurve(
        new Keyframe(0f, 0.82f), new Keyframe(0.18f, 1f), new Keyframe(0.65f, 0.42f), new Keyframe(1f, 0f));
    private static readonly Gradient MovementRibbonGradient = RibbonGradient(0.88f, 0.58f);
    private static readonly Gradient CapRibbonGradient = RibbonGradient(0.96f, 0.72f);

    private static Gradient RibbonGradient(float head, float shoulder)
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(head, 0f), new GradientAlphaKey(shoulder, 0.35f),
                new GradientAlphaKey(0.16f, 0.75f), new GradientAlphaKey(0f, 1f) });
        return gradient;
    }

    private static void TintRibbon(Renderer renderer, Color tint)
    {
        if (ribbonTint == null) ribbonTint = new MaterialPropertyBlock();
        ribbonTint.Clear();
        tint.a = 1f;
        ribbonTint.SetColor(ColorId, tint);
        ribbonTint.SetColor(BaseColorId, tint);
        renderer.SetPropertyBlock(ribbonTint);
    }

    internal static Material RibbonMaterial()
    {
        if (ribbonMaterial != null) return ribbonMaterial;
        Shader shader = Resources.Load<Shader>("WorldRibbon");
        if (shader == null) return GlowMaterial();
        ribbonMaterial = new Material(shader) { name = "World Ribbon" };
        return ribbonMaterial;
    }

    private const float DashFlame = .36f;
    internal static float DashBoost(float age) => age >= 0f ? Mathf.InverseLerp(DashFlame, .2f, age) : 0f;

    internal static TrailRenderer ReplayMovementTrail(Transform parent, Color tint, int side)
    {
        var go = new GameObject("Replay Thrust Ribbon");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(side * .17f, -.59f, -.25f);
        var trail = go.AddComponent<TrailRenderer>();
        trail.sharedMaterial = RibbonMaterial();
        trail.time = .15f;
        trail.minVertexDistance = .12f;
        trail.widthMultiplier = .12f;
        trail.widthCurve = MovementRibbonWidth;
        trail.colorGradient = MovementRibbonGradient;
        trail.textureMode = LineTextureMode.Stretch;
        trail.alignment = LineAlignment.View;
        trail.numCornerVertices = trail.numCapVertices = 0;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;
        TintRibbon(trail, tint);
        return trail;
    }

    internal static TrailRenderer CapFlightTrail(Transform target, Color tint)
    {
        TrailRenderer trail = target.GetComponent<TrailRenderer>();
        if (trail == null) trail = target.gameObject.AddComponent<TrailRenderer>();
        trail.emitting = false;
        trail.Clear();
        trail.sharedMaterial = RibbonMaterial();
        trail.time = 0.23f;
        trail.minVertexDistance = 0.09f;
        trail.widthMultiplier = 0.15f;
        trail.widthCurve = CapRibbonWidth;
        trail.colorGradient = CapRibbonGradient;
        trail.textureMode = LineTextureMode.Stretch;
        trail.alignment = LineAlignment.View;
        trail.numCornerVertices = trail.numCapVertices = 0;
        TintRibbon(trail, tint);
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = HudFeedback.DecorativeMotion;
        return trail;
    }

    private static Material poolMaterial;
    internal static Material PoolMaterial()
    {
        if (poolMaterial != null || GlowMaterial() == null) return poolMaterial;
        poolMaterial = new Material(GlowMaterial()) { name = "Floor pool light" };
        poolMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        poolMaterial.DisableKeyword("_EMISSION");
        poolMaterial.SetColor("_EmissionColor", Color.black);
        return poolMaterial;
    }

    internal static Material ShadowMaterial()
    {
        if (shadowMaterial != null) return shadowMaterial;
        Shader shader = Resources.Load<Shader>("ContactShadow");
        if (shader == null || !shader.isSupported) return null;
        return shadowMaterial = new Material(shader) { name = "Contact Shadow" };
    }

    internal static Material GlowMaterial()
    {
        if (glowMaterialLooked) return glowMaterial;
        glowMaterialLooked = true;

        GameObject gun = Resources.Load<GameObject>("Pistol");
        LineRenderer line = gun != null ? gun.GetComponentInChildren<LineRenderer>(true) : null;
        if (line == null || line.sharedMaterial == null) return null;

        glowMaterial = new Material(line.sharedMaterial) { name = "Hover Glow" };
        return glowMaterial;
    }

    // See-through and glowing on its own, seen from both sides. A saved material, as builds drop the
    // shader variant with both when only code turns it on.
    internal static Material BrightLineMaterial(string name)
    {
        Material saved = Resources.Load<Material>("GlowLine");
        return saved != null ? new Material(saved) { name = name } : null;
    }

    private void RefreshColor()
    {
        colorVersion = Manager.TeamsVersion;
        droneTint = PlayerCap.ColorFor(player.ActorId);
        color = Color.Lerp(droneTint, Color.white, 0.25f);
        if (glowLight != null) glowLight.color = color;
        RefreshTrailColor();
    }

    // The drone's jets (DroneBody.SetThrust): the lift flame for rising (a jump) and a little while in
    // the air, the back jets for going faster than walking (sprinting, sliding)
    private DroneBody[] drones;

    private float DriveJets(Vector3 acceleration, bool snapped, float dt, Vector3 motion, bool grounded, bool sliding)
    {
        dashStreak = 0f;
        if (drones == null || drones.Length == 0 || drones[0] == null) drones = player.GetComponentsInChildren<DroneBody>(true);
        if (drones.Length == 0) return 0f;
        // The first-person camera excludes the local shell; skip its jet rendering work.
        // If another view takes over, resume normally.
        bool hidden = player.IsLocal && player.FirstPersonView
            && (player.normalCam.cullingMask & (1 << Layers.LocalPlayer)) == 0;
        bool off = player.IsDead || player.IsDowned || hidden;
        if (snapped || off)
        {
            foreach (DroneBody drone in drones)
                if (drone != null) drone.SetThrust(0f, 0f, reset: true, gameplay: true, off: off);
            return 0f;
        }

        float lift = Mathf.Max(DroneBody.LiftThrust(motion.y, grounded), LandingPulse * .92f);
        motion.y = 0f;
        float speedScale = player.ThrusterSpeedScale;
        float walk = player.WalkSpeed * speedScale;
        float sprint = player.SprintSpeed * speedScale;
        float slide = sliding ? 1f : player.RenderedSlideAmount;
        float push = DroneBody.RearThrust(motion.magnitude, walk, sprint, slide);
        // Short lateral corrections use the lift nozzle, leaving long ribbons for boosts.
        Vector3 localAccel = transform.InverseTransformDirection(acceleration);
        float correction = Mathf.Abs(localAccel.x) / 30f;
        lift = Mathf.Max(lift, .28f * correction);
        lift *= 1f - downed;
        push *= 1f - downed;
        Vector3 local = transform.InverseTransformDirection(motion);
        float speed = Mathf.Max(1f, sprint);
        // Snapshot travel is shared with the replay path. Differenced acceleration can point
        // the wrong way during a brake or a network correction.
        Vector2 steer = Vector2.ClampMagnitude(new Vector2(local.x, local.z) / speed, 1f) * (1f - downed);
        int dashTick = player.AirDashTick;
        float rocket = 0f;
        if (!grounded && dashTick != 0 && motion.sqrMagnitude > 1f)
        {
            float age = (player.Runner.Tick.Raw - dashTick) * player.Runner.DeltaTime;
            if (age >= 0f && age < DashFlame)
            {
                rocket = DashBoost(age) * (1f - downed);
                push = Mathf.Max(push, rocket);
            }
        }
        dashStreak = rocket;
        float brake = velocity.sqrMagnitude > 0.5f
            ? Mathf.Clamp01(-Vector3.Dot(acceleration, velocity.normalized) / 25f) * (1f - downed) : 0f;
        // Reuse the existing nearest-drone budget for optional energy motes.
        bool detail = !player.IsLocal && IsLit();
        float rendered = 0f;
        foreach (DroneBody drone in drones)
        {
            if (drone == null || !drone.isActiveAndEnabled) continue;
            drone.SetThrust(lift, push, steer, brake, gameplay: true, detail: detail, sliding: slide, rocket: rocket);
            drone.AdvanceGameplayThrust(dt);
            rendered = Mathf.Max(rendered, drone.RenderedRearThrust);
        }
        return rendered;
    }

    // The air dash's ignition, and the wash off the ground when it lands, jumps or slides (ShotEffects):
    // once each, for drones near the camera
    private const float WashRange = 35f;
    private int rocketTick;
    private bool washGrounded = true;
    private float nextSlideWash;

    private void EmitWash(Vector3 motion, bool grounded, bool sliding, bool reset)
    {
        bool lifted = washGrounded && !grounded && motion.y > 5f;
        bool landed = !washGrounded && grounded && LandingPulse > .1f;
        washGrounded = grounded;
        int dash = player.AirDashTick;
        if (reset || dash == 0)
        {
            rocketTick = dash;
            if (reset) return;
        }
        bool ownView = player.IsLocal && player.FirstPersonView;
        if (dash != rocketTick)
        {
            // Another drone's dash is known a moment before its body is drawn dashing
            float age = (player.Runner.Tick.Raw - dash) * player.Runner.DeltaTime;
            Vector3 flat = new Vector3(motion.x, 0f, motion.z);
            if (age > .3f) rocketTick = dash;
            else if (flat.magnitude > player.SprintSpeed * player.ThrusterSpeedScale * 1.25f)
            {
                rocketTick = dash;
                ShotEffects.Rocket(transform.position, flat, color, ownView);
                if (ownView) player.DashKick();
            }
        }
        bool slide = sliding && grounded && Time.time >= nextSlideWash && motion.sqrMagnitude > 49f;
        if (!lifted && !landed && !slide) return;
        Camera cam = Manager.ViewCamera;
        Vector3 ground = transform.position + Vector3.up * feet;
        if (cam == null || (cam.transform.position - ground).sqrMagnitude > WashRange * WashRange) return;
        if (slide)
        {
            nextSlideWash = Time.time + .055f;
            ShotEffects.Wash(ground, new Vector3(motion.x, 0f, motion.z).normalized, 1f);
        }
        else ShotEffects.Wash(ground, Vector3.zero, landed ? LandingPulse : .35f);
    }

    // How far the body is pushed down (negative) or up by the hover cushion right now, in metres
    public float Suspension => cushion;

    // Knocked sideways by a hit: metres in the body's frame (x right, y forward), and how fast. A few centimetres at
    // most, because the hitboxes stay where they are.
    private Vector2 shove, shoveSpeed;
    private const float ShoveMost = 0.04f, ShoveFrequency = 22f;

    // A hit rocks the body: a kick to the lean's spring, away from 'direction' (where it came from: x right, y forward, in
    // the body's frame), up to about 6 degrees at full strength, and a small shove the same way, then it settles as usual
    public void Jolt(Vector2 direction, float strength)
    {
        if (GameSettings.ReducedMotion) strength *= 0.5f;
        float kick = 140f * Mathf.Clamp01(0.3f + strength);
        leanSpeed.x -= direction.y * kick;
        leanSpeed.y += direction.x * kick;
        shoveSpeed -= direction * (1.5f * Mathf.Clamp01(0.3f + strength) * (GameSettings.ReducedMotion ? 0.5f : 1f));
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || player == null || player.Object == null || !player.Object.IsValid) return;
        if (colorVersion != Manager.TeamsVersion) RefreshColor();

        // Velocity from how this player moved here, evened out a little; the springs below smooth the rest
        Vector3 delta = transform.position - lastPosition;
        lastPosition = transform.position;
        // Big jumps are respawns or network snaps, not movement
        bool snapped = delta.sqrMagnitude > 25f;
        Vector3 measured = snapped ? Vector3.zero : delta / dt;
        player.RenderedPropulsion(out Vector3 motion, out bool grounded, out bool sliding);
        float verticalSpeed = grounded ? 0f : motion.y;
        // Use snapshot velocity rather than differencing step heights. Ignore stairs and
        // discontinuities, and only catch the descent once as support returns.
        LandingPulse = Mathf.MoveTowards(LandingPulse, 0f, dt * 5f);
        bool reset = snapped || player.IsDowned || player.IsDead;
        if (reset)
        {
            airborneTime = fallSpeed = LandingPulse = 0f;
            cushion = cushionSpeed = 0f;
            lean = leanSpeed = shove = shoveSpeed = Vector2.zero;
            verticalSpeed = 0f;
        }
        else if (!grounded)
        {
            if (airborneTime <= 0f) airbornePeak = transform.position.y - delta.y;
            airbornePeak = Mathf.Max(airbornePeak, transform.position.y);
            airborneTime += dt;
            fallSpeed = Mathf.Max(fallSpeed, -verticalSpeed);
        }
        else
        {
            if (PlayerSounds.IsLanding(airborneTime, airbornePeak - transform.position.y, fallSpeed))
                LandingPulse = Mathf.InverseLerp(3f, 12f, fallSpeed);
            airborneTime = fallSpeed = 0f;
        }
        EmitWash(motion, grounded, sliding, reset);
        measured.y = 0f;
        Vector3 beforeVelocity = velocity;
        velocity = snapped ? Vector3.zero : Vector3.Lerp(velocity, measured, 1f - Mathf.Exp(-dt / 0.05f));
        Vector3 acceleration = snapped ? Vector3.zero : Vector3.ClampMagnitude((velocity - beforeVelocity) / dt, 30f);
        moving = Mathf.Clamp01(velocity.magnitude / 10f);
        float thrust = DriveJets(acceleration, snapped, dt, motion, grounded, sliding);

        // A sudden change in vertical speed (landing, lifting off, a step) pushes the cushion the other
        // way: the body keeps going for a moment and the hover field catches it
        float change = reset ? 0f : Mathf.Clamp(verticalSpeed - lastVerticalSpeed, -30f, 30f);
        lastVerticalSpeed = verticalSpeed;
        cushionSpeed -= change * cushionPerSpeed * cushionFrequency;
        Spring(ref cushion, ref cushionSpeed, 0f, cushionFrequency, cushionDamping, dt);
        if (cushion < -cushionDown) { cushion = -cushionDown; cushionSpeed = Mathf.Max(0f, cushionSpeed); }
        if (cushion > cushionUp) { cushion = cushionUp; cushionSpeed = Mathf.Min(0f, cushionSpeed); }

        phase += dt * bobSpeed * Mathf.PI * 2f;
        float bob = Mathf.Sin(phase);
        // Drops quickly when downed, gets back up a little more slowly when revived
        downed = Mathf.MoveTowards(downed, player.IsDowned ? 1f : 0f, dt * (player.IsDowned ? 2.2f : 1.4f));
        float slump = Mathf.SmoothStep(0f, 1f, downed);

        if (body != null)
        {
            Vector3 local = transform.InverseTransformDirection(velocity);
            // Positive pitch tips the top forward; negative roll tips it to the right
            Vector3 localAcceleration = transform.InverseTransformDirection(acceleration);
            bool reduced = GameSettings.ReducedMotion;
            float inertia = reduced ? 0.07f : 0.16f;
            float slidePitch = player.RenderedSlideAmount * moving * 2f;
            float bank = leanPerSpeed * (sliding ? 1.45f : 1.24f);
            float catchPitch = 2f * LandingPulse - Mathf.Clamp(verticalSpeed * .16f, -2f, 2f);
            Vector2 target = new Vector2(Mathf.Clamp(local.z * leanPerSpeed + localAcceleration.z * inertia + slidePitch + catchPitch, -maxLean, maxLean),
                Mathf.Clamp(-local.x * bank - localAcceleration.x * inertia, -maxLean, maxLean));
            if (reduced) target *= .55f;

            // A shot kicks the body back, less for each shot of a fast stream
            Weapon gun = player.OwnWeapon;
            float shotAt = gun != null ? gun.LastShotTime : -1f;
            if (shotAt > keptShot)
            {
                float gap = keptShot >= 0f ? shotAt - keptShot : 1f;
                keptShot = shotAt;
                if (!reset) leanSpeed.x -= Mathf.Lerp(22f, 80f, Mathf.InverseLerp(0.08f, 0.8f, gap)) * (reduced ? 0.5f : 1f);
            }

            // Looking round: the head turns first and the body follows
            float yaw = transform.eulerAngles.y;
            float yawRate = float.IsNaN(lastYaw) || reset ? 0f : Mathf.DeltaAngle(lastYaw, yaw) / dt;
            lastYaw = yaw;
            if (Mathf.Abs(yawRate) > 3000f) yawRate = 0f; // a snap, not a turn
            Spring(ref twist, ref twistSpeed, Mathf.Clamp(-yawRate * 0.03f, -14f, 14f) * (reduced ? 0.5f : 1f), leanFrequency * 0.8f, 0.7f, dt);
            if (reset) twist = twistSpeed = 0f;

            Spring(ref lean.x, ref leanSpeed.x, target.x, leanFrequency, leanDamping, dt);
            Spring(ref lean.y, ref leanSpeed.y, target.y, leanFrequency, leanDamping, dt);
            Spring(ref shove.x, ref shoveSpeed.x, 0f, ShoveFrequency, 0.55f, dt);
            Spring(ref shove.y, ref shoveSpeed.y, 0f, ShoveFrequency, 0.55f, dt);
            shove = Vector2.ClampMagnitude(shove, ShoveMost);
            lean.x = Mathf.Clamp(lean.x, -maxLean * 1.25f, maxLean * 1.25f);
            lean.y = Mathf.Clamp(lean.y, -maxLean * 1.25f, maxLean * 1.25f);
            Quaternion upright = Quaternion.Euler(lean.x, 0f, lean.y);
            float bobAmount = bobHeight * Mathf.Lerp(1f, movingBob, moving);
            Vector3 hover = Vector3.up * (lift + bob * bobAmount + cushion);
            if (slump > 0f)
            {
                // Lying on its side, rocking a little, and every couple of seconds a weak sputter up
                float time = Time.time + phase;
                float rockScale = reduced ? 0f : 1f;
                float rock = Mathf.Sin(time * 2.3f) * 4f * rockScale;
                float sputter = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(time * 2.9f)), 12f) * 0.045f * rockScale;
                Quaternion lying = Quaternion.Euler(14f + rock * 0.5f, 0f, DownedSide * (DownedTilt + rock));
                upright = Quaternion.Slerp(upright, lying, slump);
                hover = Vector3.Lerp(hover, Vector3.up * (sputter - DownedDrop), slump);
            }
            body.localRotation = bodyRotation * Quaternion.Euler(0f, twist, 0f) * upright;
            body.localPosition = bodyPosition + hover + new Vector3(shove.x, 0f, shove.y);

            // The head (and its cap) keeps facing the look direction
            if (head == null && drones != null && drones.Length > 0 && drones[0] != null && drones[0].Head != null)
            {
                head = drones[0].Head;
                headRest = head.localRotation;
            }
            if (head != null && head.parent != null)
                head.localRotation = Quaternion.AngleAxis(-twist * (1f - slump), head.parent.InverseTransformDirection(transform.up)) * headRest;
        }

        // Anchor ribbons to the actual nozzles after the body pose has been applied.
        UpdateMovementTrails(snapped, thrust);

        // Brighter while moving, and a little smaller and fainter at the top of each bob
        float strength = Mathf.Lerp(0.55f, 1f, moving) * (1f - 0.15f * bob);
        // A downed drone's glow sputters
        if (slump > 0f) strength *= Mathf.Lerp(1f, 0.35f + 0.25f * Mathf.PerlinNoise(Time.time * 7f, phase), slump);
        float spread = 1f, shade = 0f, rise = 0f;
        bool animate = !GameSettings.ReducedMotion && !reset;
        float stretch = player.RenderedSlideAmount * moving;
        float touchdown = animate ? LandingPulse : 0f;
        float launch = animate && !grounded ? Mathf.InverseLerp(4f, 9f, verticalSpeed) : 0f;
        strength += .48f * touchdown + .32f * launch;
        if (glow != null)
        {
            // On the ground below, however high the body is: fainter and wider the higher it is
            Vector3 from = transform.position + Vector3.up * (feet + 0.3f);
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, glowFadeHeight + 0.3f, Player.WorldMask, QueryTriggerInteraction.Ignore))
            {
                float height = Mathf.Max(0f, hit.distance - 0.3f);
                glow.position = hit.point + hit.normal * 0.03f;
                Vector3 alongGround = Vector3.ProjectOnPlane(velocity, hit.normal);
                if (alongGround.sqrMagnitude > 0.001f)
                {
                    alongGround.Normalize();
                    glow.rotation = Quaternion.LookRotation(alongGround, hit.normal);
                    glow.position -= alongGround * (0.2f * stretch);
                }
                else glow.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal);
                strength *= 1f - Mathf.InverseLerp(0.3f, glowFadeHeight, height);
                rise = Mathf.Clamp01(height / glowFadeHeight);
                shade = (1f - rise) * (1f - rise) * (1f - 0.7f * slump);
                spread = 1f + .36f * touchdown + .2f * launch + 0.35f * Mathf.Clamp01(height / glowFadeHeight);
            }
            else
            {
                strength = 0f;
            }
        }

        if (shadowRenderer != null)
        {
            // Below full particle settings, far drones skip the extra draw (the shadow is a few pixels there)
            Camera view = GameSettings.CosmeticDensity < 1f ? Manager.ViewCamera : null;
            bool far = view != null && (view.transform.position - transform.position).sqrMagnitude > 30f * 30f;
            shadowRenderer.enabled = shade > 0.02f && !far;
            shadowRenderer.transform.localScale = new Vector3(GlowSize * 1.35f, GlowSize * 1.35f * (1f + 0.35f * stretch), 1f) * (1f + 0.9f * rise);
            shadowRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, new Color(0.05f, 0.06f, 0.13f, 0.42f * shade));
            shadowRenderer.SetPropertyBlock(block);
        }

        Color lightTint = Color.Lerp(color, droneTint, DarkLightBoost);
        if (glowRenderer != null)
        {
            glowRenderer.enabled = strength > 0.01f;
            glowRenderer.transform.localScale = new Vector3(GlowSize, GlowSize * (1f + 0.35f * stretch), 1f) * (1f - 0.08f * bob) * spread;
            glowRenderer.GetPropertyBlock(block);
            Color c = new Color(lightTint.r, lightTint.g, lightTint.b, 0.75f * strength);
            block.SetColor(BaseColorId, c); // URP
            block.SetColor(ColorId, c);     // built-in shaders
            glowRenderer.SetPropertyBlock(block);
        }
        if (glowLight != null)
        {
            glowLight.enabled = strength > 0.01f && IsLit();
            glowLight.intensity = 1.6f * strength * Mathf.Lerp(1f, AtmosphereRules.EmergencyDroneLightBoost, DarkLightBoost);
            glowLight.range = Mathf.Lerp(2.5f, AtmosphereRules.EmergencyDroneLightRange, DarkLightBoost);
            glowLight.color = lightTint;
        }
    }

    // A damped spring pulling x towards target, stepped in small pieces so it stays steady at low frame rates
    private static void Spring(ref float x, ref float speed, float target, float frequency, float damping, float dt)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 120f));
        float h = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            speed += (-frequency * frequency * (x - target) - 2f * damping * frequency * speed) * h;
            x += speed * h;
        }
    }
}
