using System.Collections.Generic;
using UnityEngine;

// Turns a player's capsule body and sphere head into a cute, round hover drone, built from primitives so
// no art is needed:
//  - Body: a slim white capsule (crouching makes it shorter, not thinner) with a wide band of the
//    player's colour round its lower part (the "skirt", so who's who reads from a distance), a glowing
//    chest light, a glowing collar under the head and a thruster underneath, over HoverVisuals' glow disc.
//  - Jets: the thruster's flame grows when the drone lifts off, and two jets on its lower back flare
//    when it goes faster than walking (sprinting, sliding), from SetThrust (HoverVisuals).
//  - Damage: soot scorches appear on the shell as health drops (more the lower it is, the last two
//    with a glowing crack) and go again as it heals, from SetHealth.
//  - Head: the same white shell, a dark glossy face screen with two big glowing eyes that blink now and
//    then, a little blush, and round "ear" pods on the sides. The cap still sits on top. Some faces
//    also move all the time (spinning spirals, a sweeping scanner, bouncing bars: FaceIdle), only
//    while the face screen is on screen.
// Accents are the player's colour (the team colour in Team Deathmatch, which also tints the shell a bit).
// Skins (DroneSkins, SetSkin) swap only the shell's and the metal trim's finish, colour and pattern; the
// glowing parts and the coloured skirt always keep the player's or team's colour.
// Only looks change: the capsule and sphere keep their colliders and hitboxes, their renderers are just
// swapped for the drone's parts. None of the parts have colliders. Parts that share a material and a
// colour and never move on their own are merged into one mesh each (Merge), to keep the draw calls down.
// Steady colours (shell, accents, trim, visor, soot) use shared per-colour copies of the part's material
// (PaintSteady) instead of a property block, which would keep the part out of URP's SRP Batcher; parts
// whose colour animates (lights, rings, jets, eyes, the hit flash) keep property blocks.
public class DroneBody : MonoBehaviour
{
    // How far the skin's shell colour is tinted towards the team colour in team modes
    private const float TeamShellTint = 0.45f;
    private static readonly Color VisorColor = new Color(0.04f, 0.05f, 0.08f);
    private static readonly Color BlushColor = new Color(1f, 0.45f, 0.6f);
    // How bright the glowing parts are (above 1 so the bloom picks them up)
    private const float EyeGlow = 2.2f;
    private const float LightGlow = 2.6f;
    // The body capsule's radius, standing and crouching (the head's is about 0.35)
    private const float BodyRadius = 0.3f;

    private Renderer[] shell;   // body shell and head
    private Renderer[] enemyRim;
    private bool enemyRimVisible, foe, outlined = true, rimFriendly;
    private static readonly int LineId = Shader.PropertyToID("_Line");
    private Renderer[] accents; // belt and ear pods: lit, in the accent colour
    private Renderer[] lights;  // chest light, thruster, neck ring and ear dots: glowing accent colour
    private Renderer[] eyes;
    private Renderer[] blush;
    private Renderer thruster;
    private bool dead;
    private Color accent;
    private bool teamTinted, corruptedLook;
    private int skin;
    private Color trimColor = SkinColor(DroneSkins.LookOf(0).TrimRgb);
    private readonly List<Renderer> trimParts = new List<Renderer>();
    private MaterialPropertyBlock block;

    private float nextBlink;
    private float blinkStart = -1f;
    private float flickerSeed;

    private static Material shellMaterial, visorMaterial, glowMaterial, trimMaterial;
    // One per outline colour, so the rims of every drone batch (a property block each would stop that)
    private static readonly Dictionary<(Color, bool), Material> rimMaterials = new Dictionary<(Color, bool), Material>();
    private static readonly int FriendId = Shader.PropertyToID("_Friend");

    // Hit feedback and damage, set by Player from its health on every machine: the shell flashes
    // white for a moment when hit, and below LowHealth the lights and eyes flicker and the collar
    // spits sparks now and then, more as it gets worse
    private const float LowHealth = 0.35f;
    private const float HitFlashTime = 0.15f;
    private float hitFlash;
    private float health = 1f;
    private bool flickering;
    private float nextDamageSpark;
    private Color shellColorNow = SkinColor(DroneSkins.LookOf(0).ShellRgb), eyeColor = Color.white;
    private Transform collar;
    private readonly Renderer[] detachableArmor = new Renderer[2];
    private readonly Renderer[] exposedCore = new Renderer[2];
    private readonly Transform[] stabilizers = new Transform[2];
    private float capPulseAt = -10f;
    private bool capPulsePainted, recoveringFromCritical;
    // Off for the local player's own body, which they don't see (sparks would show in front of their eyes)
    public bool showSparks = true;
    // Where add-ons sit (UpgradeLook): the body's unscaled root (metres from the capsule's centre), the
    // top of the skirt, the shell's radius, and the head with its radius
    internal Transform AnchorRoot { get; private set; }
    internal float BeltY { get; private set; }
    internal float ShellRadius { get; private set; }
    internal Transform Head { get; private set; }
    internal float HeadRadius { get; private set; }

    // Dresses a capsule body and the sphere head on (or above) it. Safe to call twice: the second call
    // only recolours. dead: a ragdoll, with glowing X-es for eyes and its other lights off.
    // face: the face to show (see Faces), or -1 to keep the one it has.
    // skin: the drone skin to wear (see DroneSkins), or -1 to keep the one it has.
    public static DroneBody Dress(Transform body, Transform head, Color accent, bool teamMode = false, bool dead = false, int face = -1, int skin = -1)
    {
        if (body == null) return null;
        DroneBody drone = body.GetComponent<DroneBody>();
        if (drone == null)
        {
            drone = body.gameObject.AddComponent<DroneBody>();
            drone.Build(body, head, dead);
        }
        drone.SetColor(accent, teamMode);
        if (face >= 0) drone.SetFace(face);
        if (skin >= 0) drone.SetSkin(skin);
        return drone;
    }

    // Puts on a skin (DroneSkins): the shell and trim take its material, colour and pattern. Parts drawn
    // see-through for the moment (spawn protection) keep their material; Player ends that first.
    public void SetSkin(int id)
    {
        id = DroneSkins.Valid(id);
        if (id == skin || shell == null) return;
        skin = id;
        DroneSkins.Look look = DroneSkins.LookOf(id);
        trimColor = SkinColor(look.TrimRgb);
        Material shellSource = SkinShellMaterial(id), trimSource = SkinTrimMaterial(id);
        foreach (Renderer r in shell) Swap(r, shellSource);
        foreach (Renderer r in trimParts) Swap(r, trimSource);
        SetColor(accent, teamTinted, corruptedLook);
        foreach (Renderer r in trimParts) PaintSteady(r, trimColor);
    }

    private static void Swap(Renderer r, Material source)
    {
        if (r == null || r.sharedMaterials.Length != 1 || r.sharedMaterial == null || r.sharedMaterial.renderQueue >= 3000) return;
        r.sharedMaterial = source;
    }

    private void PaintTrim(Renderer r)
    {
        if (r == null) return;
        trimParts.Add(r);
        PaintSteady(r, trimColor);
    }

    // Dresses every player model in the scene that isn't dressed yet, e.g. the main menu's player model
    public static void DressSceneModels(Color accent, int face = -1)
    {
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!t.CompareTag("Head") || t.GetComponent<MeshFilter>() == null) continue;
            Transform body = t.parent;
            if (body == null || body.GetComponent<MeshFilter>() == null || body.GetComponent<DroneBody>() != null) continue;
            Dress(body, t, accent, false, false, face);
        }
    }

    // visible: a living opponent's rim. outline: may be drawn with an outline in its own colour while the
    // cel shading is on (ToonLook.Inked), friend or foe; off for a drone that's hidden or see-through.
    public void ShowEnemyRim(bool visible, bool outline = true)
    {
        foe = visible;
        outlined = outline;
        RefreshRim();
    }

    // Reuse the shell meshes so the rim follows the drone's stance and shares its depth.
    private void RefreshRim()
    {
        bool visible = foe || (outlined && ToonLook.Outlined);
        if (dead || shell == null) return;
        // A friend's band is its own colour at any strength; only an opponent's starts in the enemy orange
        if (enemyRim != null && rimFriendly == foe)
        {
            rimFriendly = !foe;
            PaintRim();
        }
        if (visible == enemyRimVisible) return;
        if (enemyRim == null)
        {
            rimFriendly = !foe;
            Material material = RimMaterial(accent, rimFriendly);
            if (material == null) return;

            enemyRim = new Renderer[shell.Length];
            for (int i = 0; i < shell.Length; i++)
            {
                Renderer surface = shell[i];
                MeshFilter mesh = surface.GetComponent<MeshFilter>();
                if (mesh == null) continue;
                GameObject rim = new GameObject("Enemy Rim", typeof(MeshFilter), typeof(MeshRenderer));
                rim.layer = surface.gameObject.layer;
                rim.transform.SetParent(surface.transform, false);
                rim.GetComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                MeshRenderer renderer = rim.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                enemyRim[i] = renderer;
            }
        }

        enemyRimVisible = visible;
        foreach (Renderer rim in enemyRim) if (rim != null) rim.enabled = visible;
    }

    // The cel shading's line is the drone's own colour, player or infected
    private void PaintRim()
    {
        if (enemyRim == null) return;
        Material material = RimMaterial(accent, rimFriendly);
        foreach (Renderer rim in enemyRim) if (rim != null) rim.sharedMaterial = material;
    }

    private static Material RimMaterial(Color color, bool friendly)
    {
        color.a = 1f;
        if (rimMaterials.TryGetValue((color, friendly), out Material material) && material != null) return material;
        Shader shader = Resources.Load<Shader>("EnemyRim");
        if (shader == null) return null;
        material = new Material(shader) { name = "Enemy Rim" };
        material.SetColor(LineId, color);
        material.SetFloat(FriendId, friendly ? 1f : 0f);
        ToonLook.FollowInk(material);
        return rimMaterials[(color, friendly)] = material;
    }

    public void SetColor(Color color, bool teamMode, bool corrupted = false)
    {
        accent = color;
        teamTinted = teamMode;
        corruptedLook = corrupted;
        PaintRim();
        if (block == null) block = new MaterialPropertyBlock();

        Color shellPaint = corrupted
            ? Color.Lerp(new Color(0.10f, 0.11f, 0.14f), color, 0.3f)
            : ShellPaint(skin, color, teamMode);
        shellColorNow = shellPaint;
        PaintSteady(shell, shellPaint);
        PaintSteady(accents, Color.Lerp(color, Color.black, 0.1f));
        Paint(lights, color, dead ? Color.black : color * LightGlow);
        // Recolour without reviving disabled rings or losing the cinematic deployment load.
        Paint(thruster, color, dead ? Color.black : color * liftRingEmission);
        foreach (Renderer ring in rearRings) Paint(ring, color, dead ? Color.black : color * rearRingEmission);
        Paint(simpleRearRing, color, dead ? Color.black : color * rearRingEmission);
        foreach (Renderer core in exposedCore) if (core != null) Paint(core, color, dead ? Color.black : color * 1.4f);
        Color eye = Color.Lerp(color, Color.white, 0.65f);
        eyeColor = eye;
        // A ragdoll's X-eyes glow just like living eyes
        PaintFaceInk();
    }

    // What the hand-orbs (DroneHands) need to look like part of this drone
    internal int Skin => skin;
    // Their style (HandStyles) on a display model; a player's hands ask the player
    internal int HandStyle { get; set; }
    internal bool TeamTinted => teamTinted;
    internal Color ShellColor => shellColorNow;
    internal static Mesh OrbMesh => CapsuleMesh(.5f, 1f, HeadPatternStart);

    // A skin's shell colour, in the team's colour a little in team modes
    internal static Color ShellPaint(int skin, Color color, bool teamMode)
    {
        return ShellPaint(SkinColor(DroneSkins.LookOf(DroneSkins.Valid(skin)).ShellRgb), color, teamMode);
    }

    internal static Color ShellPaint(Color shell, Color color, bool teamMode) => teamMode ? Color.Lerp(shell, color, TeamShellTint) : shell;

    internal static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    internal static readonly int ColorId = Shader.PropertyToID("_Color");
    internal static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private static readonly Dictionary<(Material, Color), Material> steadyMaterials = new Dictionary<(Material, Color), Material>();
    private static readonly Dictionary<Material, Material> steadySources = new Dictionary<Material, Material>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSteady()
    {
        steadyMaterials.Clear();
        steadySources.Clear();
    }

    // A shared steady-colour copy made by PaintSteady (never edited or destroyed by its users)
    internal static bool IsSteadyMaterial(Material material) => material != null && steadySources.ContainsKey(material);

    private void PaintSteady(Renderer[] renderers, Color color)
    {
        if (renderers == null) return;
        foreach (Renderer r in renderers) PaintSteady(r, color);
    }

    // Colour without glow from a material shared by every part of that material and colour. A ghosted
    // (transparent) or multi-material part keeps the property block, so nothing it depends on changes.
    private void PaintSteady(Renderer r, Color color)
    {
        if (r == null) return;
        Material current = r.sharedMaterial;
        if (current == null || current.renderQueue >= 3000 || r.sharedMaterials.Length != 1)
        {
            Paint(r, color, Color.black);
            return;
        }
        Material steady = Steady(current, color);
        if (current != steady) r.sharedMaterial = steady;
        if (r.HasPropertyBlock()) r.SetPropertyBlock(null);
    }

    // The shared copy of this material in this colour, without glow
    internal static Material Steady(Material material, Color color)
    {
        if (!steadySources.TryGetValue(material, out Material source)) source = material;
        if (!steadyMaterials.TryGetValue((source, color), out Material steady) || steady == null)
        {
            steady = new Material(source) { name = source.name + " (steady)" };
            steady.SetColor(BaseColorId, color); // URP
            steady.SetColor(ColorId, color);     // built-in shaders
            steady.SetColor(EmissionColorId, Color.black);
            steadyMaterials[(source, color)] = steady;
            steadySources[steady] = source;
            ToonLook.FollowLike(steady, source);
        }
        return steady;
    }

    private void Paint(Renderer[] renderers, Color color, Color emission)
    {
        if (renderers == null) return;
        foreach (Renderer r in renderers) Paint(r, color, emission);
    }

    private void Paint(Renderer r, Color color, Color emission)
    {
        if (r == null) return;
        r.GetPropertyBlock(block);
        block.SetColor(BaseColorId, color); // URP
        block.SetColor(ColorId, color);     // built-in shaders
        block.SetColor(EmissionColorId, emission);
        r.SetPropertyBlock(block);
    }

    // Taking a hit: a quick white flash of the shell
    public void Hit()
    {
        if (dead) return;
        hitFlash = 1f;
        // Hit out of the blue (health is still the old value here): startled rather than wincing
        if (health >= 0.999f) React(FaceMood.Surprised, SurpriseTime);
        else Wince();
    }

    // Health from 0 to 1. Below LowHealth the drone flickers and sparks.
    public void SetHealth(float fraction)
    {
        float next = Mathf.Clamp01(fraction);
        if (next > 0f && next < 0.22f) recoveringFromCritical = true;
        if (next <= 0f) recoveringFromCritical = false;
        if (recoveringFromCritical && next >= 0.52f)
        {
            recoveringFromCritical = false;
            if (Time.time >= reactionUntil) React(FaceMood.Happy, 0.85f);
        }
        health = next;
        UpdateArmorDamage();
    }

    private void Update()
    {
        if (dead) return;
        float time = Time.time;
        RefreshRim();
        UpdateDamage(time);
        UpdateScorches();
        UpdateCapPulse(time);
        if (!replayJets && !gameplayJets) UpdateJets(time, Time.deltaTime);

        UpdateFace(time);

        // Propulsion rings are driven with the exhaust, not by a second independent clock.
    }

    private float damageFlicker = 1f;

    // A locked face being looked at in Customize (SetFace): shown as a dim grey hologram of itself that
    // pulses slowly, like a locked hat's grey ghost, so it never looks equipped
    private bool lockedPreview;
    private static readonly Color PreviewInk = new Color(0.62f, 0.64f, 0.68f);
    private const float PreviewGlow = 0.35f;

    // The face's glowing ink (eyes and other lit shapes) and blush, at strength (a damage flicker)
    private void PaintFaceInk(float strength = 1f)
    {
        if (block == null) return;
        if (lockedPreview)
        {
            float pulse = GameSettings.ReducedMotion ? 1f : 0.75f + 0.25f * Mathf.Sin(Time.time * 2.4f);
            Paint(eyes, PreviewInk, PreviewInk * (EyeGlow * PreviewGlow * pulse));
            Paint(blush, PreviewInk * 0.7f, Color.black);
            return;
        }
        Paint(eyes, eyeColor, eyeColor * (EyeGlow * strength));
        Paint(blush, BlushColor, dead ? Color.black : BlushColor * 0.6f);
    }

    private void UpdateDamage(float time)
    {
        if (block == null) return;
        if (lockedPreview) PaintFaceInk();

        if (hitFlash > 0f)
        {
            hitFlash = Mathf.Max(0f, hitFlash - Time.deltaTime / HitFlashTime);
            if (hitFlash > 0f) Paint(shell, shellColorNow, Color.white * (1.6f * hitFlash));
            else PaintSteady(shell, shellColorNow);
        }

        bool low = health > 0f && health < LowHealth;
        if (low)
        {
            // How bad it is: 0 at the threshold, 1 at no health left
            float hurt = 1f - health / LowHealth;
            // Lights mostly on, cutting out for a frame or two more often the worse it gets
            damageFlicker = Random.value < 0.05f + 0.2f * hurt ? Random.Range(0.05f, 0.3f) : 1f;
            Paint(lights, accent, accent * (LightGlow * damageFlicker));
            PaintFaceInk(Mathf.Max(0.25f, damageFlicker));
            flickering = true;

            if (showSparks && collar != null && collar.gameObject.activeInHierarchy && time >= nextDamageSpark)
            {
                KillSpark.SpawnSmall(collar.position + Random.insideUnitSphere * 0.08f, Random.onUnitSphere + Vector3.up, Color.Lerp(accent, Color.white, 0.4f), Random.Range(2, 4));
                nextDamageSpark = time + Random.Range(0.5f, 1.4f) * Mathf.Lerp(1.2f, 0.4f, hurt);
            }
        }
        else if (flickering)
        {
            // Healed back up: steady lights again
            flickering = false;
            damageFlicker = 1f;
            Paint(lights, accent, accent * LightGlow);
            PaintFaceInk();
        }
    }

    #region Building

    private void Build(Transform body, Transform head, bool isDead)
    {
        dead = isDead;
        block = new MaterialPropertyBlock();
        flickerSeed = Random.value * 100f;
        nextBlink = Time.time + Random.Range(1f, 4f);

        // The original capsule stays (colliders, hitbox positions), only hidden
        Renderer capsule = body.GetComponent<Renderer>();
        Mesh capsuleMesh = body.GetComponent<MeshFilter>() != null ? body.GetComponent<MeshFilter>().sharedMesh : null;
        if (capsule != null) capsule.enabled = false;

        // A child that cancels the capsule's (and its parents') scale, so parts can be placed in metres
        // from the capsule's centre
        Transform root = Root("Drone Body", body);
        float halfHeight = (capsuleMesh != null ? capsuleMesh.bounds.extents.y : 1f) * body.lossyScale.y;
        float radius = (capsuleMesh != null ? capsuleMesh.bounds.extents.x : 0.5f) * Mathf.Max(body.lossyScale.x, body.lossyScale.z);
        float bottom = -halfHeight;

        // A capsule like the original body, but slimmer than the head, and with the same radius standing
        // and crouching: crouching only makes it shorter. Its top tucks up into the head, as before.
        float headRadius = head != null ? 0.5f * Mathf.Max(head.lossyScale.x, head.lossyScale.z) : 0.35f;
        float headY = head != null ? root.InverseTransformPoint(head.position).y : halfHeight + headRadius;
        float headBottom = headY - headRadius;
        const float thrusterSpace = 0.12f;
        float R = Mathf.Min(BodyRadius, radius);
        float shellBottom = bottom + thrusterSpace;
        float shellTop = Mathf.Min(halfHeight, headY);
        float height = Mathf.Max(2f * R, shellTop - shellBottom);
        shellTop = shellBottom + height;
        float cylinderTop = shellTop - R;

        Renderer egg = Part(root, "Shell", PrimitiveType.Capsule, ShellMaterial, new Vector3(0f, shellBottom + height * 0.5f, 0f), Vector3.one);
        egg.GetComponent<MeshFilter>().sharedMesh = CapsuleMesh(R, height);

        // Skirt: a wide band of the player's colour round the lower straight part, with a dark edge
        // along its top, so a drone's colour reads from across the map, not just its small lights
        float straight = Mathf.Max(0f, height - 2f * R);
        float skirtBottom = shellBottom + R;
        float skirtHeight = Mathf.Clamp(straight * 0.45f, 0.06f, 0.22f);
        float beltY = skirtBottom + skirtHeight;
        float beltWidth = 2f * R + 0.02f;
        // No shadow of its own, as for the armour below: it sits a centimetre off the shell, which casts the same one
        Renderer skirt = Part(root, "Skirt", PrimitiveType.Cylinder, TrimMaterial, new Vector3(0f, skirtBottom + skirtHeight * 0.5f, 0f), new Vector3(beltWidth, skirtHeight * 0.5f, beltWidth), false);
        AnchorRoot = root;
        BeltY = beltY;
        ShellRadius = R;
        Head = head;
        HeadRadius = headRadius;
        Piece skirtEdge = Shape(PrimitiveType.Cylinder, new Vector3(0f, beltY, 0f), new Vector3(beltWidth + 0.008f, 0.008f, beltWidth + 0.008f));

        // Chest light: a flat round lamp on the front, between the skirt and the head
        float chestY = beltY + Mathf.Min(0.16f, (headBottom - beltY) * 0.5f);
        float chestZ = BodyRadiusAt(chestY, R, cylinderTop, shellBottom + R);
        Piece chest = Shape(PrimitiveType.Sphere, new Vector3(0f, chestY, chestZ - 0.01f), new Vector3(0.12f, 0.12f, 0.05f));

        // Thruster: a dark cap under the shell with a glowing nozzle and the flame below it
        Piece housing = Shape(PrimitiveType.Cylinder,
            new Vector3(0f, shellBottom + 0.025f, 0f), new Vector3(0.31f, 0.04f, 0.31f));
        thruster = MeshPart(root, "Lift ion ring", NozzleRing(), GlowMaterial,
            new Vector3(0f, shellBottom - 0.045f, 0f), Quaternion.identity, new Vector3(0.20f, 0.019f, 0.20f), false);

        // A glowing collar where the body meets the head, merged with the chest light (an empty marker
        // keeps its place for sparks)
        float collarY = headBottom + 0.02f;
        float collarWidth = 2f * BodyRadiusAt(collarY, R, cylinderTop, shellBottom + R) + 0.03f;
        Piece neck = Shape(PrimitiveType.Cylinder, new Vector3(0f, collarY, 0f), new Vector3(collarWidth, 0.01f, collarWidth));
        collar = new GameObject("Collar Point").transform;
        collar.SetParent(root, false);
        collar.localPosition = new Vector3(0f, collarY, 0f);

        var shellList = new List<Renderer> { egg };
        var accentList = new List<Renderer> { skirt };
        var lightList = new List<Renderer>();
        var trim = new List<Piece> { housing, skirtEdge };
        // Mechanical details are merged with the existing trim, keeping the drone silhouette intact.
        trim.Add(Shape(PrimitiveType.Sphere,
            new Vector3(0f, chestY, chestZ - 0.023f), new Vector3(0.155f, 0.155f, 0.055f)));
        // Layered annular engine bell: an armoured lip, recessed ion ring and dark throat.
        trim.Add(new Piece(NozzleRing(),
            new Vector3(0f, shellBottom - 0.025f, 0f), Quaternion.identity, new Vector3(0.31f, 0.075f, 0.31f)));
        trim.Add(new Piece(NozzleRing(),
            new Vector3(0f, shellBottom - 0.060f, 0f), Quaternion.identity, new Vector3(0.255f, 0.024f, 0.255f)));
        trim.Add(Shape(PrimitiveType.Cylinder,
            new Vector3(0f, shellBottom - 0.018f, 0f), new Vector3(0.15f, 0.013f, 0.15f)));
        for (int i = 0; i < 6; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, i * 60f + 30f, 0f);
            Vector3 radial = turn * Vector3.forward;
            trim.Add(Shape(PrimitiveType.Cube,
                radial * 0.142f + Vector3.up * (shellBottom + 0.028f), new Vector3(0.04f, 0.07f, 0.055f), turn.eulerAngles));
            if (straight > 0.14f)
            {
                float seamY = Mathf.Min(cylinderTop - 0.035f, beltY + 0.05f);
                trim.Add(Shape(PrimitiveType.Cube,
                    radial * (R - 0.001f) + Vector3.up * seamY, new Vector3(0.012f, 0.065f, 0.008f), turn.eulerAngles));
            }
        }

        BuildArmor(root, R, shellBottom, shellTop, cylinderTop, beltY, headBottom, shellList, trim);
        BuildStabilizers(root, R, shellBottom, trim);

        // Twin gimballed-looking ion drives with a ceramic shroud, metal bevel and recessed
        // coloured exhaust ring. Keep the same hardware on ragdolls, but not the live exhaust.
        float podY = shellBottom + R * 0.8f;
        float podZ = -BodyRadiusAt(podY, R, cylinderTop, shellBottom + R) - 0.01f;
        Quaternion rear = Quaternion.Euler(90f, 0f, 0f);
        // One rotating carriage for both levels of detail, including the mounts and trail anchors.
        drive = new GameObject("Directional drive").transform;
        drive.gameObject.layer = root.gameObject.layer;
        drive.SetParent(root, false);
        var rearShrouds = new List<Piece>();
        var simpleBells = new List<Piece>();
        var simpleRings = new List<Piece>();
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Vector3 at = new Vector3(side * RearSpread, podY, podZ);
            rearShrouds.Add(new Piece(GunParts.MeshOf(GunDesign.Shape.Chamfer),
                at + Vector3.forward * 0.018f, Quaternion.identity, new Vector3(0.15f, 0.15f, 0.13f)));
            rearShrouds.Add(Shape(PrimitiveType.Cylinder,
                at + Vector3.back * 0.028f, new Vector3(0.142f, 0.045f, 0.142f), rear.eulerAngles));
            // Each bell can also tilt independently within its shroud.
            Transform pivot = new GameObject("Vector drive").transform;
            pivot.gameObject.layer = root.gameObject.layer;
            pivot.SetParent(drive, false);
            pivot.localPosition = at + Vector3.back * .068f;
            pivot.localRotation = rear;
            rearPivots[i] = pivot;
            var bell = new List<Piece>
            {
                new Piece(NozzleRing(), Vector3.zero,
                    Quaternion.identity, new Vector3(.15f, .060f, .15f)),
                Shape(PrimitiveType.Cylinder,
                    Vector3.up * .020f, new Vector3(.085f, .012f, .085f))
            };
            rearBells[i] = Merge(pivot, "Vector bell", TrimMaterial, bell, true);
            PaintTrim(rearBells[i]);
            rearRings[i] = MeshPart(pivot, "Drive ion ring", NozzleRing(), GlowMaterial,
                Vector3.down * .018f, Quaternion.identity, new Vector3(.105f, .018f, .105f), false);
            // Build the fixed pair from the very same meshes and neutral pose.
            simpleBells.Add(new Piece(rearBells[i].GetComponent<MeshFilter>().sharedMesh,
                pivot.localPosition, rear, Vector3.one));
            simpleRings.Add(new Piece(NozzleRing(),
                at + Vector3.back * .086f, rear, new Vector3(.105f, .018f, .105f)));
            if (!dead) rearJets[i] = BuildJet(pivot, "Rear exhaust", Vector3.down * .030f, .062f, false);
        }
        simpleRearBell = Merge(drive, "Fixed rear bells", TrimMaterial, simpleBells, true);
        PaintTrim(simpleRearBell);
        simpleRearRing = Merge(drive, "Fixed rear rings", GlowMaterial, simpleRings, false);
        shellList.Add(Merge(drive, "Rear drive shrouds", ShellMaterial, rearShrouds, true));
        if (!dead)
        {
            simpleRearHolder = new GameObject("Fixed rear exhaust").transform;
            simpleRearHolder.gameObject.layer = root.gameObject.layer;
            simpleRearHolder.SetParent(drive, false);
            simpleRearHolder.localPosition = new Vector3(0f, podY, podZ - .098f);
            simpleRearHolder.localRotation = rear;
            var plumes = new List<Piece>();
            for (int i = 0; i < 2; i++)
                plumes.Add(Shape(PrimitiveType.Sphere,
                    new Vector3(i == 0 ? -RearSpread : RearSpread, -.51f, 0f), new Vector3(.072f, .98f, .072f)));
            simpleRearPlume = Merge(simpleRearHolder, "Fixed rear flames", GlowMaterial, plumes, false);
            simpleRearPlume.enabled = false;
            liftJet = BuildJet(root, "Lift exhaust", new Vector3(0f, shellBottom - .067f, 0f), .11f, true);
            BuildScorches(root, R, skirtBottom + skirtHeight + 0.03f, cylinderTop, head);
        }

        lightList.Add(Merge(root, "Body Lights", GlowMaterial, new List<Piece> { chest, neck }, false));
        if (head != null) BuildHead(head, shellList, accentList, lightList);

        shell = shellList.ToArray();
        accents = accentList.ToArray();
        lights = lightList.ToArray();
        Renderer trimMerged = Merge(root, "Trim", TrimMaterial, trim, true);
        PaintTrim(trimMerged);
        // Default to the merged neutral hardware until a visible detailed pose is needed.
        SetRearDetail(false);
        // Ragdolls retain the rings and nozzle hardware, with emission disabled in SetColor.
    }

    // Raised, curved ceramic panels fitted to the capsule, with visible graphite joints.
    // Meshes are shared across drones of the same standing/crouching shape.
    private static readonly Dictionary<ulong, Mesh> armorArcs = new Dictionary<ulong, Mesh>();

    // The heights of an armour piece's rows: a few up the straight part, then short steps round the shoulder.
    // Longer ones cut under the curve, and the shell covers the dark joints there.
    private static List<float> ArmorRows(float r, float topCentre, float low, float high)
    {
        const int straightRows = 3;
        const float step = 0.03f;
        var heights = new List<float> { low };
        if (low < topCentre)
        {
            float end = Mathf.Min(high, topCentre);
            for (int i = 1; i <= straightRows; i++) heights.Add(Mathf.Lerp(low, end, i / (float)straightRows));
        }
        if (high > topCentre)
        {
            float from = Mathf.Asin(Mathf.Clamp01((low - topCentre) / r)), to = Mathf.Asin(Mathf.Clamp01((high - topCentre) / r));
            int count = Mathf.Max(1, Mathf.CeilToInt((to - from) * r / step));
            for (int i = 1; i <= count; i++) heights.Add(topCentre + r * Mathf.Sin(Mathf.Lerp(from, to, i / (float)count)));
        }
        return heights;
    }

    private static Mesh ArmorArc(float r, float bottom, float topCentre, float low, float high,
        float angle, float span, float rise)
    {
        ulong key = Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(HashStart, r), bottom), topCentre), low), high), angle), span), rise);
        if (armorArcs.TryGetValue(key, out Mesh existing) && existing != null) return existing;
        const int cols = 8;
        List<float> heights = ArmorRows(r, topCentre, low, high);
        int rows = heights.Count - 1;
        var vertices = new List<Vector3>((rows + 1) * (cols + 1));
        var uv = new List<Vector2>(vertices.Capacity);
        var tris = new List<int>(rows * cols * 6);
        for (int row = 0; row <= rows; row++)
        for (int col = 0; col <= cols; col++)
        {
            float y = heights[row], v = Mathf.InverseLerp(low, high, y), u = col / (float)cols;
            float a = (angle + (u - 0.5f) * span) * Mathf.Deg2Rad;
            // Shallow bevel along the perimeter, with a convex centre. Keep everything within
            // about a centimetre of the original shell and leave the head/cap untouched.
            float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v)) * 7f);
            float radial = BodyRadiusAt(y, r, topCentre, bottom + r) + rise * Mathf.Lerp(0.68f, 1f, edge);
            vertices.Add(new Vector3(Mathf.Sin(a) * radial, y, Mathf.Cos(a) * radial));
            uv.Add(new Vector2(a / (2f * Mathf.PI), PatternHeight(y, r, topCentre, bottom + r)));
        }
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            int a = row * (cols + 1) + col, b = a + cols + 1;
            tris.Add(a); tris.Add(a + 1); tris.Add(b);
            tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
        }
        var mesh = new Mesh { name = "Drone Armor" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        armorArcs[key] = mesh;
        return mesh;
    }

    private static Renderer MeshPart(Transform parent, string name, Mesh mesh, Material material,
        Vector3 position, Quaternion rotation, Vector3 size, bool shadows = true)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        go.transform.localScale = size;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    private void BuildArmor(Transform root, float r, float bottom, float top, float topCentre, float belt,
        float headBottom, List<Renderer> shells, List<Piece> trim)
    {
        float low = belt + 0.016f, high = Mathf.Min(top - 0.07f, headBottom + 0.035f);
        if (high - low < 0.095f) return; // the short crouched form must not intersect its head
        var ceramic = new List<Piece>();
        for (int i = 1; i <= 5; i++)
        {
            float angle = i * 60f;
            // The front remains uninterrupted around the chest light; the flanks and back are
            // separate curved plates, not little flat boxes stuck into the silhouette.
            trim.Add(new Piece(ArmorArc(r, bottom, topCentre, low, high, angle, 59f, 0.004f),
                Vector3.zero, Quaternion.identity, Vector3.one));
            bool removable = !dead && (i == 2 || i == 4);
            Mesh plate = ArmorArc(r, bottom, topCentre, low + 0.009f, high - 0.009f, angle, 49f, 0.011f);
            if (!removable) ceramic.Add(new Piece(plate, Vector3.zero, Quaternion.identity, Vector3.one));
            else
            {
                Renderer panel = MeshPart(root, "Ceramic panel", plate, ShellMaterial, Vector3.zero, Quaternion.identity, Vector3.one, false);
                int slot = i == 2 ? 0 : 1;
                detachableArmor[slot] = panel;
                shells.Add(panel);
                // Reveal a lower, ribbed energy substrate at critical health. Everything is
                // constructed once; changing health only toggles the two existing renderers.
                float mid = (low + high) * 0.5f;
                var ribs = new List<Piece>();
                for (int row = -1; row <= 1; row++)
                {
                    float y = mid + row * (high - low) * 0.24f;
                    float half = Mathf.Min(0.009f, (high - low) * 0.06f);
                    ribs.Add(new Piece(ArmorArc(r, bottom, topCentre, y - half, y + half,
                        angle, 35f, 0.007f), Vector3.zero, Quaternion.identity, Vector3.one));
                }
                exposedCore[slot] = Merge(root, "Exposed power bus " + slot, GlowMaterial, ribs, false);
                exposedCore[slot].enabled = false;
            }
        }
        // Small hardware on the plates that never come off: bolts in the corners, slats on the front flanks, a spine at the back
        foreach (int i in new[] { 1, 3, 5 })
        {
            float angle = i * 60f, upper = Mathf.Min(topCentre - 0.02f, high - 0.04f);
            for (int corner = 0; corner < 4; corner++)
            {
                Quaternion turn = Quaternion.Euler(0f, angle + (corner % 2 == 0 ? -19f : 19f), 0f);
                trim.Add(new Piece(SetDressing.PrimitiveMesh(PrimitiveType.Cylinder), turn * Vector3.forward * (r + 0.011f) + Vector3.up * (corner < 2 ? low + 0.035f : upper),
                    turn * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.018f, 0.003f, 0.018f)));
            }
            float middle = (low + upper) * 0.5f;
            if (i == 3) trim.Add(new Piece(ArmorArc(r, bottom, topCentre, low + 0.03f, high - 0.03f, angle, 9f, 0.02f), Vector3.zero, Quaternion.identity, Vector3.one));
            else
                for (int slat = -1; slat <= 1; slat++)
                    trim.Add(new Piece(ArmorArc(r, bottom, topCentre, middle + slat * 0.03f - 0.007f, middle + slat * 0.03f + 0.007f, angle, 20f, 0.0145f),
                        Vector3.zero, Quaternion.identity, Vector3.one));
        }
        // Clamps in the gaps between the plates, holding the collar
        for (int i = 0; i < 6; i++)
        {
            Quaternion turn = Quaternion.Euler(0f, i * 60f + 30f, 0f);
            float y = headBottom - 0.012f;
            trim.Add(new Piece(GunParts.MeshOf(GunDesign.Shape.Chamfer), turn * Vector3.forward * (BodyRadiusAt(y, r, topCentre, bottom + r) + 0.006f) + Vector3.up * y,
                turn * Quaternion.Euler(-48f, 0f, 0f), new Vector3(0.034f, 0.07f, 0.024f)));
        }
        if (ceramic.Count > 0) shells.Add(Merge(root, "Curved ceramic armor", ShellMaterial, ceramic, false));
    }

    private void UpdateArmorDamage()
    {
        for (int i = 0; i < detachableArmor.Length; i++)
        {
            if (detachableArmor[i] == null || exposedCore[i] == null) continue;
            bool exposed = health < (i == 0 ? 0.42f : 0.20f);
            // Disable the panel's children (including the enemy outline) with the panel itself.
            if (detachableArmor[i].gameObject.activeSelf != !exposed)
                detachableArmor[i].gameObject.SetActive(!exposed);
            if (exposedCore[i].enabled != exposed)
            {
                exposedCore[i].enabled = exposed;
                if (exposed) Paint(exposedCore[i], accent, accent * 1.4f);
            }
        }
    }

    private void BuildStabilizers(Transform root, float r, float bottom, List<Piece> trim)
    {
        // Compact hinged stabilizers live on the lower aft flanks, below the head. The same
        // static assemblies are present on the ragdoll; neither assembly has collision.
        Mesh chamfer = GunParts.MeshOf(GunDesign.Shape.Chamfer);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Vector3 mount = new Vector3(side * r * 0.79f, bottom + r * 0.88f, -r * 0.31f);
            trim.Add(new Piece(chamfer, mount,
                Quaternion.Euler(0f, side * 25f, 0f), new Vector3(0.105f, 0.075f, 0.15f)));
            var pivot = new GameObject("Vector stabilizer").transform;
            pivot.gameObject.layer = root.gameObject.layer;
            pivot.SetParent(root, false);
            pivot.localPosition = mount;
            pivot.localRotation = Quaternion.Euler(0f, side * 12f, -side * 10f);
            var fin = MeshPart(pivot, "Steering vane", chamfer, TrimMaterial,
                new Vector3(side * 0.038f, 0f, -0.075f), Quaternion.Euler(0f, side * 10f, 0f),
                new Vector3(0.08f, 0.041f, 0.20f));
            PaintTrim(fin);
            stabilizers[i] = pivot;
        }
    }

    private void UpdateCapPulse(float now)
    {
        float t = Mathf.Clamp01((now - capPulseAt) / 0.8f);
        bool active = t < 1f;
        if (!active && !capPulsePainted) return;
        capPulsePainted = active;
        float pulse = active ? Mathf.Sin(t * Mathf.PI) * (GameSettings.ReducedMotion ? 0.2f : 1f) : 0f;
        Paint(lights, accent, accent * LightGlow * (damageFlicker + 0.65f * pulse));
    }

    #region Jets

    private const float RearSpread = 0.115f;
    private static Mesh nozzleRing;
    // One shared, bevelled annular mesh for all engine bells and illuminated ion rings.
    private static Mesh NozzleRing()
    {
        if (nozzleRing != null) return nozzleRing;
        const int segments = 20;
        Vector2[] profile = { new Vector2(.43f,-.5f), new Vector2(.5f,-.25f),
            new Vector2(.5f,.25f), new Vector2(.43f,.5f), new Vector2(.33f,.5f),
            new Vector2(.30f,.22f), new Vector2(.30f,-.22f), new Vector2(.33f,-.5f) };
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        for (int row = 0; row < profile.Length; row++)
        {
            for (int i = 0; i < segments; i++)
            {
                float angle = 2f * Mathf.PI * i / segments;
                vertices.Add(new Vector3(Mathf.Sin(angle) * profile[row].x, profile[row].y,
                    Mathf.Cos(angle) * profile[row].x));
                int first = row * segments + i;
                int next = row * segments + (i + 1) % segments;
                int upper = ((row + 1) % profile.Length) * segments;
                triangles.Add(first); triangles.Add(next); triangles.Add(upper + i);
                triangles.Add(next); triangles.Add(upper + (i + 1) % segments); triangles.Add(upper + i);
            }
        }
        nozzleRing = new Mesh { name = "Bevelled ion nozzle" };
        nozzleRing.SetVertices(vertices);
        nozzleRing.SetTriangles(triangles, 0);
        nozzleRing.RecalculateNormals();
        nozzleRing.RecalculateBounds();
        return nozzleRing;
    }

    // Each nozzle owns one compact effect; identical meshes are shared through Merge.
    private sealed class Jet
    {
        public Transform Holder;
        public Renderer Plume, Core, Motes;
        public MeshFilter MoteFilter;
        public Mesh[] MoteFrames;
        public bool Contains(Renderer r) => r == Plume || r == Core || r == Motes;
    }

    private Jet liftJet;
    private readonly Jet[] rearJets = new Jet[2];
    private readonly Transform[] rearPivots = new Transform[2];
    private readonly Renderer[] rearRings = new Renderer[2];
    private readonly Renderer[] rearBells = new Renderer[2];
    private Renderer simpleRearBell, simpleRearRing, simpleRearPlume;
    private Transform simpleRearHolder, drive;
    private float driveYaw;
    private bool rearDetailed = true;
    private float liftRingEmission = LightGlow * .65f, rearRingEmission = LightGlow * .45f;
    private float liftWanted, pushWanted, liftNow, pushNow, ignition, liftIgnition, rocketWanted, rocketNow;
    private float slideWanted, slideNow, replayClock = -1f;
    private bool gameplayJets, detailedJets, replayJets, jetsOff;
    private static int jetSettingsFrame = -1;
    private static int jetQuality;
    private static bool jetReduced, jetMotes;
    private static Camera jetCamera;

    private static void RefreshJetSettings()
    {
        if (jetSettingsFrame == Time.frameCount) return;
        jetSettingsFrame = Time.frameCount;
        jetQuality = GameSettings.Quality;
        jetReduced = GameSettings.ReducedMotion;
        jetMotes = jetQuality >= 2 && GameSettings.CosmeticDensity >= .75f && !jetReduced;
        jetCamera = Manager.ViewCamera;
    }

    internal static float RearThrust(float speed, float walk, float sprint, float sliding)
    {
        float fast = .86f * Mathf.InverseLerp(walk * 1.02f, Mathf.Max(walk * 1.07f, sprint * .96f), speed);
        fast += .14f * Mathf.InverseLerp(sprint * 1.02f, sprint * 1.17f, speed);
        float slide = Mathf.Clamp01(sliding) * Mathf.InverseLerp(walk * .25f, Mathf.Max(walk * .3f, sprint), speed);
        return Mathf.Max(fast, slide);
    }

    internal static float LiftThrust(float verticalSpeed, bool grounded)
    {
        if (grounded) return 0f;
        // Spool up on the way down before the hover cushion catches the body.
        float rise = Mathf.InverseLerp(1.5f, 7f, verticalSpeed);
        float arrest = Mathf.InverseLerp(4f, 12f, -verticalSpeed);
        return Mathf.Max(rise, Mathf.Lerp(.12f, .56f, arrest));
    }

    internal float RenderedRearThrust => jetsOff ? 0f : pushNow;
    internal Vector3 LiftNozzle => liftJet != null ? liftJet.Holder.position : transform.position;
    internal Vector3 RearNozzle(int side)
    {
        Jet jet = rearJets[side < 0 ? 0 : 1];
        return jet != null ? jet.Holder.position : transform.position;
    }

    internal bool IsJetEffect(Renderer renderer)
        => (simpleRearPlume != null && renderer == simpleRearPlume)
            || (liftJet != null && liftJet.Contains(renderer))
            || (rearJets[0] != null && rearJets[0].Contains(renderer))
            || (rearJets[1] != null && rearJets[1].Contains(renderer));

    private Vector2 steerWanted, steerNow;
    private float brakeWanted, brakeNow;
    private const float IdleLift = .05f, MaxLiftFlame = .46f, MaxPushFlame = .46f;

    private Jet BuildJet(Transform root, string name, Vector3 at, float width, bool idle)
    {
        Transform holder = new GameObject(name).transform;
        holder.gameObject.layer = root.gameObject.layer;
        holder.SetParent(root, false);
        holder.localPosition = at;
        Renderer plume = Part(holder, "Flame plume", PrimitiveType.Sphere, GlowMaterial,
            Vector3.down * .51f, new Vector3(width, .98f, width), false);
        Renderer core = Part(holder, "Flame core", PrimitiveType.Sphere, GlowMaterial,
            Vector3.down * .17f, new Vector3(width * 1.02f, .36f, width * 1.02f), false);
        Mesh[] frames = MoteFrames(width, idle);
        Renderer sparks = MeshPart(holder, "Flame motes", frames[0], GlowMaterial,
            Vector3.zero, Quaternion.identity, Vector3.one, false);
        plume.enabled = idle;
        core.enabled = sparks.enabled = false;
        holder.localScale = new Vector3(1f, .001f, 1f);
        return new Jet { Holder = holder, Plume = plume, Core = core, Motes = sparks,
            MoteFilter = sparks.GetComponent<MeshFilter>(), MoteFrames = frames };
    }

    // One shared, precomputed low-poly animation per nozzle size. Each of the three
    // motes has its own phase and shrinks to a point at the wrap. No mesh mutation,
    // per-frame allocations or separate draw calls, even with many drones.
    private const int MoteFrameCount = 24;
    private static Mesh[] liftMoteFrames, rearMoteFrames;
    private static Mesh[] MoteFrames(float width, bool lift)
    {
        Mesh[] frames = lift ? liftMoteFrames : rearMoteFrames;
        if (frames != null && frames[0] != null) return frames;
        frames = new Mesh[MoteFrameCount];
        Vector3[] directions = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
        int[] triangles = new int[3 * 24];
        for (int mote = 0; mote < 3; mote++)
        {
            int v = mote * 6;
            for (int side = 0; side < 4; side++)
            {
                int a = v + 2 + side, b = v + 2 + (side + 1) % 4;
                int t = mote * 24 + side * 6;
                triangles[t] = v; triangles[t + 1] = b; triangles[t + 2] = a;
                triangles[t + 3] = v + 1; triangles[t + 4] = a; triangles[t + 5] = b;
            }
        }
        for (int frame = 0; frame < frames.Length; frame++)
        {
            var vertices = new Vector3[18];
            for (int mote = 0; mote < 3; mote++)
            {
                float phase = Mathf.Repeat(frame / (float)frames.Length + mote / 3f, 1f);
                float size = Mathf.Max(.005f, Mathf.Sin(phase * Mathf.PI));
                Vector3 center = new Vector3((mote - 1) * width * (.35f + .25f * phase),
                    -1.02f - .75f * phase, (mote % 2 == 0 ? 1f : -1f) * width * .38f);
                int v = mote * 6;
                vertices[v] = center + Vector3.up * (.05f * size);
                vertices[v + 1] = center + Vector3.down * (.05f * size);
                for (int side = 0; side < 4; side++)
                    vertices[v + 2 + side] = center + directions[side] * (width * .09f * size);
            }
            var mesh = new Mesh { name = (lift ? "Lift" : "Rear") + " mote frame " + frame };
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            frames[frame] = mesh;
        }
        if (lift) liftMoteFrames = frames;
        else rearMoteFrames = frames;
        return frames;
    }

    private void SetRearDetail(bool detailed)
    {
        if (rearDetailed == detailed || simpleRearBell == null) return;
        rearDetailed = detailed;
        simpleRearBell.enabled = simpleRearRing.enabled = !detailed;
        if (simpleRearPlume != null) simpleRearPlume.enabled = false;
        for (int i = 0; i < 2; i++)
        {
            if (rearBells[i] != null) rearBells[i].enabled = detailed;
            if (rearRings[i] != null) rearRings[i].enabled = detailed;
            ResetJet(rearJets[i], false);
            if (rearPivots[i] != null) rearPivots[i].localRotation = Quaternion.Euler(90f, 0f, 0f);
        }
    }

    private void ResetJet(Jet jet, bool idle)
    {
        if (jet == null) return;
        jet.Plume.enabled = idle;
        jet.Core.enabled = jet.Motes.enabled = false;
        jet.Holder.localScale = new Vector3(1f, .025f, 1f);
        jet.Holder.localRotation = Quaternion.identity;
        jet.MoteFilter.sharedMesh = jet.MoteFrames[0];
    }

    private void ResetPropulsion(bool off)
    {
        liftNow = pushNow = ignition = liftIgnition = slideNow = rocketNow = 0f;
        steerNow = Vector2.zero;
        driveYaw = 0f;
        if (drive != null) drive.localRotation = Quaternion.identity;
        brakeNow = 0f;
        ResetJet(liftJet, !off);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            ResetJet(rearJets[i], false);
            if (rearPivots[i] != null) rearPivots[i].localRotation = Quaternion.Euler(90f, 0f, 0f);
            if (stabilizers[i] != null) stabilizers[i].localRotation = Quaternion.Euler(0f, side * 12f, -side * 10f);
        }
        if (simpleRearPlume != null) simpleRearPlume.enabled = false;
        if (off) SetRearDetail(false);
        PaintPropulsionRings(0f, 0f, 1f, off);
    }

    public void SetThrust(float lift, float push, Vector2 steering = default, float braking = 0f,
        bool reset = false, bool gameplay = false, bool detail = false, bool off = false, float sliding = 0f, float rocket = 0f)
    {
        gameplayJets = gameplay;
        detailedJets = detail;
        bool wasOff = jetsOff;
        jetsOff = off;
        if (reset || off)
        {
            if (!off || !wasOff) ResetPropulsion(off);
            lift = push = sliding = braking = rocket = 0f;
            steering = Vector2.zero;
        }
        else
        {
            if ((push > .48f && pushWanted <= .48f) || (push > .96f && pushWanted <= .96f) ||
                (push > .75f && Vector2.Dot(steerWanted, steering) < .25f && steerWanted.sqrMagnitude > .5f))
                ignition = 1f;
            if (lift > .45f && liftWanted <= .45f) liftIgnition = 1f;
            if (sliding > .5f && slideWanted <= .5f && push > .25f) ignition = 1f;
        }
        liftWanted = Mathf.Clamp01(lift);
        pushWanted = Mathf.Clamp01(push);
        slideWanted = Mathf.Clamp01(sliding);
        // An air dash: the rear exhaust becomes a long rocket flame
        rocketWanted = Mathf.Clamp01(rocket);
        steerWanted = Vector2.ClampMagnitude(steering, 1f);
        brakeWanted = Mathf.Clamp01(braking);
    }

    // The deployment's large cinematic exhaust remains separate, but the physical ring
    // should respond to its intensity even when the little gameplay plume is suppressed.
    internal void SetDeploymentThrust(float thrust)
        => PaintPropulsionRings(Mathf.Clamp01(thrust), 0f, 1f, false);

    internal void AdvanceGameplayThrust(float dt)
    {
        if (isActiveAndEnabled) UpdateJets(Time.time, dt);
    }

    // Smooth on the recorded clock (not render delta), with a snap on entry or discontinuity.
    internal float SampleReplayThrust(float lift, float push, Vector2 steering, float clock, bool sliding,
        bool reset = false, float rocket = 0f)
    {
        float delta = clock - replayClock;
        bool discontinuity = reset || replayClock < 0f || delta < 0f || delta > .35f;
        replayJets = true;
        SetThrust(lift, push, steering, detail: true, sliding: sliding ? 1f : 0f, reset: reset, rocket: rocket);
        if (discontinuity)
        {
            liftNow = liftWanted;
            pushNow = pushWanted;
            steerNow = steerWanted;
            driveYaw = 0f;
            slideNow = slideWanted;
            rocketNow = rocketWanted;
            ignition = liftIgnition = 0f;
        }
        replayClock = clock;
        UpdateJets(clock, discontinuity ? 0f : delta);
        return RenderedRearThrust;
    }

    private void PaintRing(Renderer ring, float intensity)
    {
        if (ring == null || block == null) return;
        // Preserve the base colour/alpha used by spawn protection; only emission changes.
        ring.GetPropertyBlock(block);
        block.SetColor(EmissionColorId, accent * intensity);
        ring.SetPropertyBlock(block);
    }

    private void PaintPropulsionRings(float lift, float push, float flicker, bool off)
    {
        liftRingEmission = off ? 0f : LightGlow * (.65f + 1.8f * lift) * flicker;
        rearRingEmission = off ? 0f : LightGlow * (.45f + 2f * push) * flicker;
        PaintRing(thruster, liftRingEmission);
        if (rearDetailed)
            foreach (Renderer ring in rearRings) PaintRing(ring, rearRingEmission);
        else PaintRing(simpleRearRing, rearRingEmission);
    }

    private void UpdateJets(float time, float dt)
    {
        if (liftJet == null || jetsOff) return;
        RefreshJetSettings();
        liftNow = Mathf.MoveTowards(liftNow, liftWanted, dt * (liftWanted > liftNow ? 15f : 4.5f));
        pushNow = Mathf.MoveTowards(pushNow, pushWanted, dt * (pushWanted > pushNow ? 10f : 4f));
        slideNow = Mathf.MoveTowards(slideNow, slideWanted, dt * 8f);
        rocketNow = Mathf.MoveTowards(rocketNow, rocketWanted, dt * (rocketWanted > rocketNow ? 25f : 6f));
        ignition = Mathf.MoveTowards(ignition, 0f, dt * 5f);
        liftIgnition = Mathf.MoveTowards(liftIgnition, 0f, dt * 5f);
        steerNow = Vector2.Lerp(steerNow, steerWanted, 1f - Mathf.Exp(-dt * 9f));
        brakeNow = Mathf.MoveTowards(brakeNow, brakeWanted, dt * 6f);
        float distance = gameplayJets && jetCamera != null ? (transform.position - jetCamera.transform.position).sqrMagnitude : 0f;
        // Hysteresis avoids toggling the two representations around the distance boundary.
        float detailRange = rearDetailed ? 24f : 22f;
        SetRearDetail(jetQuality > 0 && !jetReduced && distance < detailRange * detailRange);
        float motion = jetReduced ? .35f : 1f;
        bool travel = gameplayJets || replayJets;
        if (drive != null && travel)
        {
            // Local -Z is the outlet. Rotate it opposite travel, including reverse and side dashes.
            // Hold the heading through flame decay and only park once both outlets go dark.
            if (pushWanted > .055f && steerWanted.sqrMagnitude > .001f)
            {
                float targetYaw = Mathf.Atan2(steerWanted.x, steerWanted.y) * Mathf.Rad2Deg;
                // Start a burst on its new heading immediately. Ease small corrections between snapshots.
                driveYaw = dt <= 0f || pushNow < .2f || Mathf.Abs(Mathf.DeltaAngle(driveYaw, targetYaw)) > 35f
                    ? targetYaw : Mathf.LerpAngle(driveYaw, targetYaw, 1f - Mathf.Exp(-32f * dt));
            }
            else if (pushNow <= .055f) driveYaw = Mathf.MoveTowardsAngle(driveYaw, 0f, dt * 720f);
            drive.localRotation = Quaternion.AngleAxis(driveYaw, Vector3.up);
        }
        // The lift plume points down and slightly away from travel.
        liftJet.Holder.localRotation = Quaternion.Euler(steerNow.y * 10f * motion, 0f, -steerNow.x * 15f * motion);
        float flourish = replayJets ? 0f : Mathf.Sin(Mathf.Clamp01((time - capPulseAt) / .8f) * Mathf.PI) * motion;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            // Pivot about each bell's own centre; shrouds remain stationary. The outlet,
            // plume and ribbon anchor all follow the same transform.
            // The outlet faces -Z, so negative X pitch directs the plume down.
            float pitch = (brakeNow * 9f - liftNow * 5f) * motion;
            float yaw = ((travel ? 0f : -steerNow.x * 10f) + side * slideNow * 5f) * pushNow * motion;
            if (rearDetailed && rearPivots[i] != null)
                rearPivots[i].localRotation = Quaternion.Euler(pitch, yaw, 0f) * Quaternion.Euler(90f, 0f, 0f);
            Transform pivot = stabilizers[i];
            if (pivot == null) continue;
            float spread = 10f + 14f * pushNow + 17f * brakeNow + 12f * flourish;
            pivot.localRotation = Quaternion.Euler((liftNow * 12f - brakeNow * 19f) * motion,
                side * 12f + steerNow.x * 13f * motion, -side * spread * motion);
        }
        float flicker = jetReduced ? 1f : .85f + .15f * Mathf.PerlinNoise(flickerSeed + 3f, time * 14f);
        if (flickering) flicker *= damageFlicker;
        bool coreDetail = jetQuality > 0 && !jetReduced && distance < 24f * 24f;
        bool moteDetail = jetMotes && detailedJets && distance < 14f * 14f;
        float power = travel && !jetReduced ? 1f : 0f;
        PaintPropulsionRings(liftNow * (1f + power * .24f * liftIgnition),
            pushNow * (1f + power * .2f * ignition), flicker, false);
        // Extend the exhaust briefly at ignition before settling into sustained thrust.
        float liftLength = MaxLiftFlame * (1f + power * (.25f + .46f * liftIgnition));
        float driveLength = MaxPushFlame * (1f + power * (.28f + .38f * ignition + .28f * slideNow + 1.7f * rocketNow));
        DrawJet(liftJet, Mathf.Max(IdleLift, liftNow), liftLength, flicker, true, coreDetail, moteDetail,
            liftIgnition, 1f + .38f * liftNow, time, 0f);
        if (rearDetailed)
        {
            for (int i = 0; i < 2; i++)
            {
                // Vector the pair together, biasing the opposite bell into a strafe.
                float side = i == 0 ? -1f : 1f;
                float throttle = Mathf.Clamp01(pushNow * (1f - side * steerNow.x * .24f * motion));
                DrawJet(rearJets[i], throttle, driveLength, flicker, false, coreDetail, moteDetail,
                    ignition, 1f + (.13f + power * .17f) * throttle + .23f * slideNow + power * .55f * rocketNow, time, .5f * i);
            }
        }
        else if (simpleRearPlume != null)
        {
            bool active = pushNow > .055f;
            if (simpleRearPlume.enabled != active) simpleRearPlume.enabled = active;
            if (active)
            {
                float boost = jetReduced ? 0f : ignition * .18f;
                float length = Mathf.Lerp(.024f, driveLength, Mathf.Clamp01(pushNow * pushNow + boost))
                    * flicker * (jetReduced ? .72f : 1f);
                // Scale only along the exhaust axis: both fixed outlets stay registered.
                simpleRearHolder.localScale = new Vector3(1f, Mathf.Max(.001f, length), 1f);
                Color hot = Color.Lerp(accent, Color.white, .28f);
                Paint(simpleRearPlume, hot, hot * ((1.4f + 2.5f * pushNow + boost) * flicker));
            }
        }
    }

    private void DrawJet(Jet jet, float thrust, float maxLength, float flicker, bool idle,
        bool coreDetail, bool moteDetail, float pulse, float width, float time, float phaseOffset)
    {
        if (jet == null) return;
        bool active = idle || thrust > .055f;
        bool hotCore = active && thrust > .22f && coreDetail;
        bool sparks = active && thrust > .62f && moteDetail;
        if (jet.Plume.enabled != active) jet.Plume.enabled = active;
        if (jet.Core.enabled != hotCore) jet.Core.enabled = hotCore;
        if (jet.Motes.enabled != sparks) jet.Motes.enabled = sparks;
        if (!active) return;

        float boost = jetReduced ? 0f : pulse * .18f;
        float length = Mathf.Lerp(.024f, maxLength, Mathf.Clamp01(thrust * thrust + boost)) * flicker * (jetReduced ? .72f : 1f);
        // Each holder is centred on one nozzle, so widening does not shift either outlet.
        jet.Holder.localScale = new Vector3(width, Mathf.Max(.001f, length), width);
        Color hot = Color.Lerp(accent, Color.white, .28f);
        Paint(jet.Plume, hot, hot * ((1.4f + 2.5f * thrust + boost) * flicker));
        if (hotCore)
        {
            Color whiteHot = Color.Lerp(accent, Color.white, .88f);
            Paint(jet.Core, whiteHot, whiteHot * ((2.5f + 2f * thrust) * flicker));
        }
        if (sparks)
        {
            float phase = Mathf.Repeat(time * 3.2f + flickerSeed + phaseOffset, 1f);
            Mesh frame = jet.MoteFrames[Mathf.Min(MoteFrameCount - 1, (int)(phase * MoteFrameCount))];
            if (jet.MoteFilter.sharedMesh != frame) jet.MoteFilter.sharedMesh = frame;
            Paint(jet.Motes, hot, hot * (2.2f * flicker));
        }
    }

    #endregion

    #region Damage scorches

    // Soot marks on the shell, shown one by one as health drops past each threshold (the last two with
    // a glowing crack in them) and hidden again as it heals. Placed at random on each drone: round the
    // body above the skirt, and on the sides and back of the head (never over the face screen).
    private const int ScorchCount = 7;
    private static readonly Color Soot = new Color(0.1f, 0.095f, 0.09f);
    private static readonly Color Ember = new Color(1f, 0.45f, 0.15f);
    private readonly List<GameObject> scorches = new List<GameObject>();
    private int scorchesShown = -1;

    private static float ScorchThreshold(int i) => 0.85f - i * 0.1f;

    private void BuildScorches(Transform root, float radius, float lowY, float highY, Transform head)
    {
        System.Random random = new System.Random(Mathf.FloorToInt(flickerSeed * 1000f));
        float Next(float a, float b) => a + (float)random.NextDouble() * (b - a);
        Transform headRoot = head != null ? Root("Drone Scorches", head) : null;
        float headRadius = head != null ? 0.5f * Mathf.Max(head.lossyScale.x, head.lossyScale.z) : 0f;
        for (int i = 0; i < ScorchCount; i++)
        {
            bool onHead = headRoot != null && (i == 2 || i == 5);
            Transform parent = onHead ? headRoot : root;
            Vector3 normal, at;
            if (onHead)
            {
                // The sides and back (the face screen is on the front, the cap on top)
                float yaw = Next(100f, 260f) * Mathf.Deg2Rad, pitch = Next(-25f, 20f) * Mathf.Deg2Rad;
                normal = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
                at = normal * (headRadius + 0.003f);
            }
            else
            {
                float around = Next(0f, Mathf.PI * 2f);
                normal = new Vector3(Mathf.Sin(around), 0f, Mathf.Cos(around));
                at = normal * (radius + 0.003f) + Vector3.up * Next(lowY, Mathf.Max(lowY, highY - 0.02f));
            }
            GameObject mark = new GameObject("Scorch");
            mark.layer = parent.gameObject.layer;
            mark.transform.SetParent(parent, false);
            mark.transform.localPosition = at;
            mark.transform.localRotation = Quaternion.LookRotation(normal) * Quaternion.Euler(0f, 0f, Next(0f, 180f));
            float size = Next(0.07f, 0.11f);
            Renderer soot = Part(mark.transform, "Soot", PrimitiveType.Sphere, ShellMaterial, Vector3.zero, new Vector3(size, size * Next(0.55f, 0.8f), 0.01f), false);
            PaintSteady(soot, Soot);
            if (i >= ScorchCount - 2)
            {
                Renderer crack = Part(mark.transform, "Crack", PrimitiveType.Cube, GlowMaterial, new Vector3(0f, 0f, 0.004f), new Vector3(size * 0.8f, 0.006f, 0.004f), false, new Vector3(0f, 0f, Next(-30f, 30f)));
                Paint(crack, Ember, Ember * 1.6f);
                Renderer branch = Part(mark.transform, "Fracture branch", PrimitiveType.Cube, GlowMaterial,
                    new Vector3(size * 0.16f, -size * 0.12f, 0.0045f), new Vector3(size * 0.45f, 0.004f, 0.004f), false,
                    new Vector3(0f, 0f, Next(35f, 70f)));
                Paint(branch, Ember, Ember * 1.2f);
            }
            mark.SetActive(false);
            scorches.Add(mark);
        }
    }

    // As many scorches as thresholds the health is below
    private void UpdateScorches()
    {
        if (scorches.Count == 0) return;
        int count = 0;
        for (int i = 0; i < scorches.Count; i++) if (health < ScorchThreshold(i)) count = i + 1;
        if (count == scorchesShown) return;
        scorchesShown = count;
        for (int i = 0; i < scorches.Count; i++) if (scorches[i] != null) scorches[i].SetActive(i < count);
    }

    #endregion

    #region Merging

    // Merged meshes, shared by every drone with the same parts in the same places
    private static readonly Dictionary<ulong, Mesh> mergedMeshes = new Dictionary<ulong, Mesh>();

    // A part that only exists inside a merged mesh: its shape and where it goes under the merge's
    // parent. Never an object of its own, because a drone is built every time somebody respawns.
    private readonly struct Piece
    {
        public readonly Mesh Mesh;
        public readonly Vector3 Position, Scale;
        public readonly Quaternion Rotation;

        public Piece(Mesh mesh, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Mesh = mesh;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }
    }

    private static Piece Shape(PrimitiveType type, Vector3 position, Vector3 scale, Vector3 euler = default) =>
        new Piece(SetDressing.PrimitiveMesh(type), position, Quaternion.Euler(euler), scale);

    // FNV-1a over values rounded to a tenth of a millimetre, so the same part always finds the same mesh
    private const ulong HashStart = 14695981039346656037UL;
    private static ulong Mix(ulong hash, int value) => unchecked((hash ^ (uint)value) * 1099511628211UL);
    private static ulong Mix(ulong hash, float value) => Mix(hash, Mathf.RoundToInt(value * 10000f));
    private static ulong Mix(ulong hash, Vector3 value) => Mix(Mix(Mix(hash, value.x), value.y), value.z);

    // Parts that share a material and a colour (and never move on their own) as one mesh under parent:
    // one draw call instead of several. Their meshes must be readable.
    private static Renderer Merge(Transform parent, string name, Material material, List<Piece> parts, bool shadows)
    {
        ulong key = HashStart;
        foreach (Piece part in parts)
        {
            key = Mix(Mix(Mix(key, part.Mesh.GetHashCode()), part.Position), part.Scale);
            key = Mix(Mix(key, new Vector3(part.Rotation.x, part.Rotation.y, part.Rotation.z)), part.Rotation.w);
        }
        if (!mergedMeshes.TryGetValue(key, out Mesh merged) || merged == null)
        {
            var combine = new CombineInstance[parts.Count];
            for (int i = 0; i < parts.Count; i++)
                combine[i] = new CombineInstance { mesh = parts[i].Mesh, transform = Matrix4x4.TRS(parts[i].Position, parts[i].Rotation, parts[i].Scale) };
            merged = new Mesh { name = name };
            merged.CombineMeshes(combine, true, true);
            merged.RecalculateBounds();
            mergedMeshes[key] = merged;
        }
        return MeshPart(parent, name, merged, material, Vector3.zero, Quaternion.identity, Vector3.one, shadows);
    }

    #endregion

    // The face screen alone, in its renderer's space: its mesh also holds the joints round the back of the head
    internal static Bounds ScreenBounds(Transform face)
    {
        float r = 0.5f / face.parent.localScale.x;
        return new Bounds(FaceDesigns.ScreenCentre * r, FaceDesigns.ScreenRadii * (2f * r));
    }

    private static Mesh headMesh, headJoints;

    private static Mesh MeshOf(DroneDetail.Surface surface, string name)
    {
        // Kept between scenes, like the other shared meshes
        var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.SetVertices(surface.vertices);
        mesh.SetNormals(surface.normals);
        mesh.SetUVs(0, surface.uvs);
        mesh.SetTriangles(surface.triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // The head's sphere with its raised plates and the lip round the face screen (DroneDetail)
    private static Mesh HeadMesh
    {
        get
        {
            if (headMesh != null) return headMesh;
            Matrix4x4 half = Matrix4x4.Scale(Vector3.one * 0.5f);
            headMesh = new Mesh { name = "Drone Head", hideFlags = HideFlags.DontUnloadUnusedAsset };
            headMesh.CombineMeshes(new[]
            {
                new CombineInstance { mesh = OrbMesh, transform = Matrix4x4.identity },
                new CombineInstance { mesh = MeshOf(DroneDetail.Plates(HeadPatternStart), "Head Plates"), transform = half },
                new CombineInstance { mesh = MeshOf(DroneDetail.VisorLip(FaceDesigns.ScreenCentre, FaceDesigns.ScreenRadii, HeadPatternStart), "Visor Lip"), transform = half },
            }, true, true);
            headMesh.RecalculateBounds();
            return headMesh;
        }
    }

    private static Mesh HeadJoints => headJoints != null ? headJoints : (headJoints = MeshOf(DroneDetail.Joints(), "Head Joints"));

    private void BuildHead(Transform head, List<Renderer> shellList,
        List<Renderer> accentList, List<Renderer> lightList)
    {
        // The head sphere itself becomes part of the shell
        Renderer headRenderer = head.GetComponent<Renderer>();
        if (headRenderer != null)
        {
            headRenderer.sharedMaterial = ShellMaterial;
            // The same sphere, with the skin patterns laid out as on the body
            if (head.TryGetComponent(out MeshFilter headMesh)) headMesh.sharedMesh = HeadMesh;
            shellList.Add(headRenderer);
        }

        Transform root = Root("Drone Face", head);
        float r = 0.5f * Mathf.Max(head.lossyScale.x, head.lossyScale.z);

        // Face screen: a dark glossy bulge on the front, a little below the middle (the cap's brim is above it)
        Vector3 visorCentre = FaceDesigns.ScreenCentre * r;
        Vector3 visorRadii = FaceDesigns.ScreenRadii * r;
        Renderer visor = Merge(root, "Face", VisorMaterial, new List<Piece>
        {
            Shape(PrimitiveType.Sphere, visorCentre, visorRadii * 2f),
            new Piece(HeadJoints, Vector3.zero, Quaternion.identity, Vector3.one * r),
        }, true);
        PaintSteady(visor, VisorColor);
        faceScreen = visor;
        idleClockOffset = Random.Range(0f, 100f);

        // The face: eyes (and cheeks, for some faces) on the screen's surface. Built by BuildFace, so
        // a different face can be put on later (SetFace). The eyes start off looking straight ahead.
        faceRoot = root;
        faceCentre = visorCentre;
        faceRadii = visorRadii;
        faceSize = r;
        BuildFace(Faces.Classic);

        var ears = new List<Piece>();
        var earLights = new List<Piece>();
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            // Ear pods: round discs on the sides of the head, with a glowing dot in the middle
            Vector3 earPosition = new Vector3(side * 0.97f * r, -0.02f * r, 0f);
            ears.Add(Shape(PrimitiveType.Cylinder, earPosition, new Vector3(0.45f * r, 0.1f * r, 0.45f * r), new Vector3(0f, 0f, 90f)));
            ears.Add(Shape(PrimitiveType.Cylinder, earPosition + Vector3.right * (side * 0.055f * r), new Vector3(0.32f * r, 0.065f * r, 0.32f * r), new Vector3(0f, 0f, 90f)));
            earLights.Add(Shape(PrimitiveType.Cylinder, earPosition + Vector3.right * (side * 0.09f * r), new Vector3(0.2f * r, 0.11f * r, 0.2f * r), new Vector3(0f, 0f, 90f)));
        }
        accentList.Add(Merge(root, "Ears", TrimMaterial, ears, true));
        lightList.Add(Merge(root, "Ear Lights", GlowMaterial, earLights, false));
    }

    #region Face

    // The face is drawn on the face screen itself (see FaceDesigns): every eye, brow, mouth and cheek
    // is a flat shape whose mesh follows the screen's curve a hair in front of it. The meshes are
    // made once for each face, mood and head size and shared by every drone; a drone only moves its
    // shapes about: squashing them shut to blink, sliding them along the screen to look round,
    // playing their idle motions (FaceDesigns.IdleMotion), and switching to another mood's shapes in
    // the middle of a blink.
    // Longest edge between two points of a shape's mesh, in head radii, so it hugs the curve
    private const float FaceMeshStep = 0.025f;
    // How long a reaction shows (seconds)
    private const float HurtTime = 0.5f, HappyTime = 1.6f, SurpriseTime = 0.7f, CapLostTime = 2f;
    // How far away the eyes notice other drones (and the camera), and how far round to the side
    private const float LookRange = 14f, LookCone = 0.35f;

    // Where the face goes: the head's part root, the face screen's centre and radii, and the head's radius
    private Transform faceRoot;
    private Vector3 faceCentre, faceRadii;
    private float faceSize;
    // The face showing (see Faces), and the object its parts are under (rebuilt on a change)
    private int currentFace = -1;
    private Transform faceParts;
    // Shapes drawn in the face screen's own dark colour (pupils, cuts), over the glowing ones
    private Renderer[] darkParts;
    private readonly List<Renderer> glowList = new List<Renderer>(), darkList = new List<Renderer>(), blushList = new List<Renderer>();

    // One shape of a face, shared by every drone showing it: its mesh, measured from where its
    // anchor (the middle of its eye, brow or mouth) lands on the screen, lifted, facing out of it
    private sealed class FaceTemplate
    {
        public Mesh mesh;
        public FaceInk ink;
        public Vector2 anchor; // metres across the screen
        public float lift;     // metres off the screen
        public bool blinks;
        public float look;
        public FaceIdle idle;
        public float idleAmount, idlePhase;
        public Vector3 pivot;  // metres from the anchor, across the shape's mesh
    }
    private static readonly Dictionary<(int, int, bool, int), FaceTemplate[]> faceTemplates = new Dictionary<(int, int, bool, int), FaceTemplate[]>();

    // One mood's shapes on this drone
    private sealed class MoodParts
    {
        public GameObject root;
        public FaceTemplate[] shapes;
        public Transform[] parts;
        // Whether any shape has an idle motion, so has to be placed every frame
        public bool animated;
    }
    private readonly Dictionary<FaceMood, MoodParts> moodParts = new Dictionary<FaceMood, MoodParts>();
    private MoodParts shown;
    private FaceMood shownMood = FaceMood.Normal;
    // A reaction to something (Hurt, Surprised, Happy, Win or CapLost) and when it ends
    private FaceMood reaction = FaceMood.Normal;
    private float reactionUntil;
    // A capshot's wide-eyed moment is followed by a happy one
    private bool happyAfter;
    // This blink is switching moods
    private bool switchingMood;

    // Where the eyes are looking (metres across the screen, now and where they're going), what at,
    // and the idle glances when there's nothing to look at
    private Vector2 lookNow, lookAim;
    private Transform lookTarget;
    private float nextLookPick, nextGlance;
    private Vector2 glance;
    private float placedSquash = -1f;
    private Vector2 placedLook;
    // The face screen, whose visibility gates the idle motions, and this drone's own offset into
    // their clock, so drones side by side don't move in step
    private Renderer faceScreen;
    private float idleClockOffset;
    private static readonly List<DroneBody> living = new List<DroneBody>();

    private void OnEnable()
    {
        if (!living.Contains(this)) living.Add(this);
    }

    private void OnDisable()
    {
        living.Remove(this);
        // The primary replay attacker may be hidden until a third-person camera cut.
        // Retain its sampled clock through that visibility change.
        if (liftJet != null && !replayJets) SetThrust(0f, 0f, reset: true);
    }

    // Shows a different face (see Faces). A dead drone keeps its X-es. lockedPreview: a locked face
    // being looked at in Customize, drawn as a dim grey hologram (PaintFaceInk).
    public void SetFace(int face, bool lockedPreview = false)
    {
        if (!Faces.IsValid(face)) face = Faces.Classic;
        bool lockChanged = lockedPreview != this.lockedPreview;
        this.lockedPreview = lockedPreview;
        if (faceRoot == null) return;
        if (face != currentFace) BuildFace(face);
        else if (lockChanged) PaintFaceInk();
    }

    // A wince, after a hit
    private void Wince() => React(FaceMood.Hurt, HurtTime);

    // A happy face for a moment (after a kill), or for as long as seconds
    public void Celebrate(float seconds = HappyTime) => React(FaceMood.Happy, seconds);

    // After landing a capshot: wide-eyed for a beat, then happy
    public void CapshotCheer()
    {
        if (dead || (reaction == FaceMood.Win && float.IsPositiveInfinity(reactionUntil))) return;
        React(FaceMood.Surprised, 0.4f);
        happyAfter = true;
    }
    internal void ResetDisplayReaction() => PreviewReaction(FaceMood.Normal);

    public void CapAcquired(bool major)
    {
        if (dead || (reaction == FaceMood.Win && float.IsPositiveInfinity(reactionUntil))) return;
        capPulseAt = Time.time;
        React(major ? FaceMood.Win : FaceMood.Happy, major ? 1.8f : 1.1f);
    }

    // A triumphant face for the match's winners, for as long as seconds
    public void Triumph(float seconds) => React(FaceMood.Win, seconds);

    // A crestfallen face for a moment: someone grabbed this drone's dropped cap
    public void LoseCap() => React(FaceMood.CapLost, CapLostTime);

    // Customize's reaction preview: holds a mood on the menu model until another (Normal: none)
    public void PreviewReaction(FaceMood mood)
    {
        reaction = mood;
        reactionUntil = mood == FaceMood.Normal ? 0f : float.PositiveInfinity;
    }

    private void React(FaceMood mood, float seconds)
    {
        if (dead) return;
        happyAfter = false;
        float until = Time.time + seconds;
        reactionUntil = reaction == mood ? Mathf.Max(reactionUntil, until) : until;
        reaction = mood;
    }

    // The mood the face should be showing now
    private FaceMood WantedMood(float time)
    {
        if (dead) return FaceMood.Normal;
        if (happyAfter && time >= reactionUntil)
        {
            happyAfter = false;
            reaction = FaceMood.Happy;
            reactionUntil = time + HappyTime;
        }
        if (time < reactionUntil) return reaction;
        if (health > 0f && health < LowHealth) return FaceMood.Tired;
        return pushNow > 0.58f || (shownMood == FaceMood.Focused && pushNow > 0.32f) ? FaceMood.Focused : FaceMood.Normal;
    }

    private void BuildFace(int face)
    {
        currentFace = face;
        if (faceParts != null)
        {
            if (Application.isPlaying) Destroy(faceParts.gameObject);
            else DestroyImmediate(faceParts.gameObject);
        }
        moodParts.Clear();
        glowList.Clear();
        darkList.Clear();
        blushList.Clear();
        shown = null;
        faceParts = new GameObject("Face Parts").transform;
        faceParts.gameObject.layer = faceRoot.gameObject.layer;
        faceParts.SetParent(faceRoot, false);
        // Every mood's shapes up front (hidden till shown), so a reaction never stalls a frame, and
        // anything looking for the drone's parts (a spawn-protected player's see-through look) finds
        // them all
        if (!dead)
        {
            foreach (FaceMood mood in new[] { FaceMood.Normal, FaceMood.Hurt, FaceMood.Happy, FaceMood.Tired, FaceMood.Surprised, FaceMood.Win, FaceMood.CapLost, FaceMood.Focused }) moodParts[mood] = BuildMood(mood);
        }
        ShowMood(WantedMood(Time.time));
    }

    // Shows a mood's shapes (building them if they aren't yet) and hides the others
    private void ShowMood(FaceMood mood)
    {
        if (!moodParts.TryGetValue(mood, out MoodParts parts))
        {
            parts = BuildMood(mood);
            moodParts[mood] = parts;
        }
        foreach (MoodParts other in moodParts.Values) other.root.SetActive(other == parts);
        shown = parts;
        shownMood = mood;
        placedSquash = -1f;
        PlaceFace(1f);
    }

    private MoodParts BuildMood(FaceMood mood)
    {
        FaceTemplate[] shapes = Templates(currentFace, mood);
        var parts = new MoodParts { root = new GameObject(mood.ToString()), shapes = shapes, parts = new Transform[shapes.Length] };
        parts.root.layer = faceParts.gameObject.layer;
        parts.root.transform.SetParent(faceParts, false);
        for (int i = 0; i < shapes.Length; i++)
        {
            FaceTemplate shape = shapes[i];
            GameObject part = new GameObject(shape.ink == FaceInk.Dark ? "Face Dark" : shape.ink == FaceInk.Blush ? "Blush" : "Face Glow",
                typeof(MeshFilter), typeof(MeshRenderer));
            part.layer = parts.root.layer;
            part.transform.SetParent(parts.root.transform, false);
            part.GetComponent<MeshFilter>().sharedMesh = shape.mesh;
            MeshRenderer renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = shape.ink == FaceInk.Dark ? VisorMaterial : GlowMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            (shape.ink == FaceInk.Dark ? darkList : shape.ink == FaceInk.Blush ? blushList : glowList).Add(renderer);
            parts.parts[i] = part.transform;
            if (shape.idle != FaceIdle.None) parts.animated = true;
        }

        eyes = glowList.ToArray();
        darkParts = darkList.ToArray();
        blush = blushList.ToArray();
        if (block == null) block = new MaterialPropertyBlock();
        PaintSteady(darkParts, VisorColor);
        PaintFaceInk();
        return parts;
    }

    // A face's shapes in a mood for a head of this drone's size, made once and shared
    private FaceTemplate[] Templates(int face, FaceMood mood)
    {
        var key = (face, (int)mood, dead, Mathf.RoundToInt(faceSize * 1000f));
        if (faceTemplates.TryGetValue(key, out FaceTemplate[] cached) && cached.Length > 0 && cached[0].mesh != null) return cached;

        List<FaceShape> design = FaceDesigns.Design(face, mood, dead);
        float r = faceSize;
        var templates = new FaceTemplate[design.Count];
        for (int i = 0; i < design.Count; i++)
        {
            FaceShape shape = design[i];
            var outline = new List<Vector2>(shape.outline.Count);
            foreach (Vector2 p in shape.outline) outline.Add(p * r);
            SurfacePrint.Fill(outline, FaceMeshStep * r, out Vector2[] points, out int[] triangles);

            Vector2 anchor = shape.anchor * r;
            float lift = (FaceDesigns.Lift + shape.layer * FaceDesigns.LayerStep) * r;
            Vector3 anchorAt = OnScreen(anchor, out Vector3 anchorNormal) + anchorNormal * lift;
            Quaternion toAnchor = Quaternion.Inverse(Quaternion.LookRotation(anchorNormal, Vector3.up));
            var vertices = new Vector3[points.Length];
            var normals = new Vector3[points.Length];
            for (int k = 0; k < points.Length; k++)
            {
                Vector3 at = OnScreen(points[k], out Vector3 normal);
                vertices[k] = toAnchor * (at + normal * lift - anchorAt);
                normals[k] = toAnchor * normal;
            }
            // Outlines go anticlockwise across the screen, which (x across, y up, z out of it) faces
            // the triangles out of it
            var mesh = new Mesh { name = "Face Shape" };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            // Kept between scenes: it's shared, and made again only if it's gone
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            templates[i] = new FaceTemplate
            {
                mesh = mesh, ink = shape.ink, anchor = anchor, lift = lift, blinks = shape.blinks, look = shape.look,
                idle = shape.idle, idleAmount = shape.idleAmount, idlePhase = shape.idlePhase, pivot = shape.pivot * r,
            };
        }
        faceTemplates[key] = templates;
        return templates;
    }

    // Blinks, reactions and looking round, every frame
    private void UpdateFace(float time)
    {
        if (shown == null) return;

        // A different mood is wanted: blink, and switch in the middle of it
        FaceMood wanted = WantedMood(time);
        if (wanted != shownMood && blinkStart < 0f)
        {
            // Locomotion changes often; use a direct expression switch rather than repeated blinks.
            bool locomotion = (wanted == FaceMood.Focused || wanted == FaceMood.Normal)
                && (shownMood == FaceMood.Focused || shownMood == FaceMood.Normal);
            if (locomotion) ShowMood(wanted);
            else
            {
                blinkStart = time;
                switchingMood = true;
            }
        }
        // Blink every few seconds: the eyes squash shut and open again over about a tenth of a second
        if (blinkStart < 0f && time >= nextBlink) blinkStart = time;
        float squash = 1f;
        if (blinkStart >= 0f)
        {
            float t = (time - blinkStart) / 0.14f;
            if (switchingMood && t >= 0.5f)
            {
                switchingMood = false;
                ShowMood(WantedMood(time));
            }
            if (t >= 1f)
            {
                blinkStart = -1f;
                // Now and then a quick double blink
                nextBlink = time + (Random.value < 0.2f ? 0.18f : Random.Range(2f, 5.5f));
            }
            else squash = Mathf.Lerp(1f, 0.1f, 1f - Mathf.Abs(t * 2f - 1f));
        }

        if (shownMood == FaceMood.Focused) lookNow = Vector2.Lerp(lookNow, Vector2.zero, 1f - Mathf.Exp(-Time.deltaTime * 18f));
        else UpdateLook(time);
        PlaceFace(squash);
    }

    // Picks what to look at now and then: the nearest drone (or the camera: whoever's watching) in
    // front of the face, or, with nothing there, a glance round now and then. The eyes dart there.
    private void UpdateLook(float time)
    {
        if (attended != null && Time.unscaledTime < attendUntil) lookTarget = attended;
        else if (time >= nextLookPick)
        {
            nextLookPick = time + Random.Range(0.3f, 0.5f);
            lookTarget = FindLookTarget();
        }
        if (lookTarget != null && lookTarget.gameObject.activeInHierarchy) lookAim = AimAt(lookTarget.position);
        else
        {
            if (time >= nextGlance)
            {
                nextGlance = time + Random.Range(1.2f, 3.5f);
                glance = Random.value < 0.4f ? Vector2.zero : Random.insideUnitCircle * 0.8f;
            }
            lookAim = Vector2.Scale(glance, FaceDesigns.LookReach) * faceSize;
        }
        lookNow = Vector2.Lerp(lookNow, lookAim, 1f - Mathf.Exp(-Time.deltaTime * 14f));
    }

    // Looks at this until then (on the unscaled clock), whatever else is near
    internal void Attend(Transform target, float until)
    {
        attended = target;
        attendUntil = until;
    }

    private Transform attended;
    private float attendUntil;
    internal Vector3 FaceForward => faceRoot != null ? faceRoot.forward : transform.forward;

    private Transform FindLookTarget()
    {
        Vector3 from = faceRoot.position;
        Vector3 forward = faceRoot.forward;
        Transform best = null;
        float bestScore = float.MaxValue;
        void Consider(Transform t)
        {
            Vector3 to = t.position - from;
            float distance = to.magnitude;
            // Not its own camera or its other body, nor anything behind or off to the side
            if (distance < 0.6f || distance > LookRange || Vector3.Dot(to, forward) < LookCone * distance) return;
            // Keeps looking at what it was looking at unless something is clearly nearer
            float score = t == lookTarget ? distance * 0.8f : distance;
            if (score < bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        Camera main = Manager.ViewCamera;
        if (main != null) Consider(main.transform);
        foreach (DroneBody other in living)
        {
            if (other != this && other != null && !other.dead && other.faceRoot != null) Consider(other.faceRoot);
        }
        return best;
    }

    // Where on the screen to put the eyes to look at a point (metres across the screen)
    private Vector2 AimAt(Vector3 point)
    {
        Vector3 local = faceRoot.InverseTransformPoint(point) - faceCentre;
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
        Vector2 aim = new Vector2(Mathf.Clamp(yaw / 50f, -1f, 1f), Mathf.Clamp(pitch / 35f, -1f, 1f));
        return Vector2.Scale(aim, FaceDesigns.LookReach) * faceSize;
    }

    // Puts the showing shapes on the screen: each slid along it as far as it looks round, facing
    // out of it there, and squashed up and down if it blinks (and flattened as much again into the
    // screen's curve, so a squashed shape still lies on it rather than sinking into it). Shapes with
    // an idle motion are also slid, turned and scaled round their pivot by it, every frame the face
    // screen is seen; the rest only when the blink or look changes.
    private void PlaceFace(float squash)
    {
        if (shown == null) return;
        bool moved = squash != placedSquash || (lookNow - placedLook).sqrMagnitude >= 1e-10f;
        bool animate = shown.animated && (faceScreen == null || faceScreen.isVisible);
        if (!moved && !animate) return;
        placedSquash = squash;
        placedLook = lookNow;
        float idleTime = Time.time + idleClockOffset;
        Vector3 squashed = new Vector3(1f, squash, squash * squash);
        for (int i = 0; i < shown.parts.Length; i++)
        {
            FaceTemplate shape = shown.shapes[i];
            if (!moved && shape.idle == FaceIdle.None) continue;
            Transform part = shown.parts[i];
            Vector3 squashing = shape.blinks ? squashed : Vector3.one;
            if (shape.idle == FaceIdle.None)
            {
                Vector3 at = OnScreen(shape.anchor + lookNow * shape.look, out Vector3 normal);
                part.localPosition = at + normal * shape.lift;
                part.localRotation = Quaternion.LookRotation(normal, Vector3.up);
                part.localScale = squashing;
            }
            else
            {
                FaceDesigns.IdleMotion(shape.idle, shape.idleAmount, shape.idlePhase, idleTime, out Vector2 slide, out float roll, out Vector2 grow);
                Vector3 at = OnScreen(shape.anchor + lookNow * shape.look + slide * faceSize, out Vector3 normal);
                Quaternion facing = Quaternion.LookRotation(normal, Vector3.up);
                Quaternion turn = Quaternion.Euler(0f, 0f, roll);
                Vector3 scale = new Vector3(grow.x, grow.y, 1f);
                // Keeps the pivot where it was while the shape turns and scales round it
                Vector3 pivotShift = Vector3.Scale(squashing, shape.pivot - turn * Vector3.Scale(scale, shape.pivot));
                part.localPosition = at + normal * shape.lift + facing * pivotShift;
                part.localRotation = facing * turn;
                part.localScale = Vector3.Scale(squashing, scale);
            }
        }
    }

    // The point on the front of the face screen (an ellipsoid) at x and y, and the way out of it there
    private Vector3 OnScreen(Vector2 xy, out Vector3 normal)
    {
        Vector3 c = faceCentre, radii = faceRadii;
        float dx = (xy.x - c.x) / radii.x, dy = (xy.y - c.y) / radii.y;
        float dz = Mathf.Sqrt(Mathf.Max(0f, 1f - dx * dx - dy * dy));
        Vector3 at = new Vector3(xy.x, xy.y, c.z + radii.z * dz);
        normal = new Vector3(dx / radii.x, dy / radii.y, dz / radii.z).normalized;
        return at;
    }

    #endregion

    // Half the width of the body capsule at height y (bottomCentre/topCentre: the centres of its round ends)
    private static float BodyRadiusAt(float y, float radius, float topCentre, float bottomCentre)
    {
        float d = y > topCentre ? y - topCentre : (y < bottomCentre ? bottomCentre - y : 0f);
        return Mathf.Sqrt(Mathf.Max(0f, radius * radius - d * d));
    }

    private static readonly Dictionary<Vector3, Mesh> capsules = new Dictionary<Vector3, Mesh>();

    // How far up the shell y is, along its surface from the bottom pole, in turns round it. Skin patterns
    // are laid out in this, so they keep their shape and run on from the shell to the armour over it.
    private static float PatternHeight(float y, float radius, float topCentre, float bottomCentre)
    {
        float straight = Mathf.Clamp(y, bottomCentre, topCentre);
        float cap = Mathf.Asin(Mathf.Clamp((y - straight) / radius, -1f, 1f));
        return .25f + ((straight - bottomCentre) / radius + cap) / (2f * Mathf.PI);
    }

    // Where the head's own pattern starts, so what climbs the body (flames) also just reaches the head
    private const float HeadPatternStart = .3f;

    // A capsule of the given radius and total height, centred on the origin. Unity's capsule can only be
    // scaled, which squashes its round ends when it's made shorter than it is wide.
    private static Mesh CapsuleMesh(float radius, float height, float patternStart = 0f)
    {
        Vector3 key = new Vector3(Mathf.Round(radius * 1000f), Mathf.Round(height * 1000f), patternStart);
        if (capsules.TryGetValue(key, out Mesh cached) && cached != null) return cached;

        const int segments = 32, capRings = 10;
        float half = Mathf.Max(0f, height * 0.5f - radius);
        // Rings from the bottom pole to the top pole; the two at the middle of the run are the straight part
        int rings = capRings * 2 + 1;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        for (int i = 0; i <= rings; i++)
        {
            float angle; // from -90 (bottom pole) to 90 (top pole) degrees
            float offset;
            if (i <= capRings) { angle = -90f + 90f * i / capRings; offset = -half; }
            else { angle = 90f * (i - capRings - 1) / capRings; offset = half; }
            float a = angle * Mathf.Deg2Rad;
            float ringRadius = Mathf.Cos(a), y = Mathf.Sin(a);
            for (int j = 0; j <= segments; j++)
            {
                float around = 2f * Mathf.PI * j / segments;
                Vector3 n = new Vector3(Mathf.Sin(around) * ringRadius, y, Mathf.Cos(around) * ringRadius);
                vertices.Add(n * radius + Vector3.up * offset);
                normals.Add(n);
                uvs.Add(new Vector2((float)j / segments, patternStart + PatternHeight(y * radius + offset, radius, half, -half)));
            }
        }
        var triangles = new List<int>();
        for (int i = 0; i < rings; i++)
        {
            for (int j = 0; j < segments; j++)
            {
                int a0 = i * (segments + 1) + j, a1 = a0 + 1, b0 = a0 + segments + 1, b1 = b0 + 1;
                // Wound so the outside faces outwards
                triangles.Add(a0); triangles.Add(a1); triangles.Add(b0);
                triangles.Add(a1); triangles.Add(b1); triangles.Add(b0);
            }
        }

        Mesh mesh = new Mesh { name = "Drone Capsule" };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        capsules[key] = mesh;
        return mesh;
    }

    // A child that cancels the parent's (and its parents') scale, on the parent's layer
    internal static Transform Root(string name, Transform parent)
    {
        Transform root = new GameObject(name).transform;
        root.gameObject.layer = parent.gameObject.layer;
        root.SetParent(parent, false);
        Vector3 lossy = parent.lossyScale;
        root.localScale = new Vector3(1f / lossy.x, 1f / lossy.y, 1f / lossy.z);
        return root;
    }

    internal static Renderer Part(Transform parent, string name, PrimitiveType type, Material material, Vector3 position, Vector3 scale, bool shadows = true, Vector3 euler = default)
    {
        // No collider: the drone's parts must never block bullets, movement or the ragdoll
        GameObject part = SetDressing.Primitive(name, type);
        part.layer = parent.gameObject.layer;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localRotation = Quaternion.Euler(euler);
        part.transform.localScale = scale;

        Renderer renderer = part.GetComponent<Renderer>();
        if (material != null) renderer.sharedMaterial = material;
        if (!shadows) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    // Glazed ceramic: tight, mirror-like highlights over a non-metal base
    internal static Material ShellMaterial => shellMaterial != null ? shellMaterial : (shellMaterial = Lit("Drone Shell", 0.9f));
    // Polished metal, for the trim (belt, ear pods, thruster housing), in its own colours
    internal static Material TrimMaterial => trimMaterial != null ? trimMaterial : (trimMaterial = Lit("Drone Trim", 0.72f, 0.95f));
    internal static Material VisorMaterial => visorMaterial != null ? visorMaterial : (visorMaterial = Lit("Drone Visor", 0.92f, 0f, false));

    // Glowing parts use a material asset with emission switched on, so builds keep the shader variant
    // that glows (a material made in code can't ask for one that was left out)
    internal static Material GlowMaterial
    {
        get
        {
            if (glowMaterial != null) return glowMaterial;
            Material asset = Resources.Load<Material>("DroneGlow");
            glowMaterial = asset != null ? asset : Lit("Drone Glow", 0.5f);
            return glowMaterial;
        }
    }

    internal static Color SkinColor(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

    private static readonly Dictionary<int, Material> skinShells = new Dictionary<int, Material>(), skinTrims = new Dictionary<int, Material>();
    private static readonly Dictionary<int, Texture2D> skinPatterns = new Dictionary<int, Texture2D>();

    // Ceramic (0) is the shared ShellMaterial / TrimMaterial, so default drones batch with everything
    // else that uses them; other skins get one shared material each
    internal static Material SkinShellMaterial(int id)
    {
        id = DroneSkins.Valid(id);
        if (id == 0) return ShellMaterial;
        if (skinShells.TryGetValue(id, out Material material) && material != null) return material;
        DroneSkins.Look look = DroneSkins.LookOf(id);
        string label = "Drone Shell " + DroneSkins.Name(id);
        if (id >= DroneSkins.Supernova && id <= DroneSkins.Kintsugi)
        {
            material = GunParts.StudioMaterial(label, look.ShellMetallic, look.ShellSmoothness, true);
            if (material != null)
            {
                material.SetFloat("_Coating", id - DroneSkins.Supernova + 1);
                material.SetFloat("_Recess", 0f);
            }
        }
        if (material == null) material = SkinSurface(label, look.ShellSmoothness, look.ShellMetallic, look.Pattern);
        Texture2D pattern = SkinPattern(id);
        if (pattern != null && material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", pattern);
            material.SetTextureScale("_BaseMap", PatternScale(look));
        }
        return skinShells[id] = material;
    }

    internal static Material SkinTrimMaterial(int id)
    {
        id = DroneSkins.Valid(id);
        if (id == 0) return TrimMaterial;
        if (skinTrims.TryGetValue(id, out Material material) && material != null) return material;
        DroneSkins.Look look = DroneSkins.LookOf(id);
        return skinTrims[id] = SkinSurface("Drone Trim " + DroneSkins.Name(id), look.TrimSmoothness, look.TrimMetallic, DroneSkins.Pattern.None);
    }

    // Metal on URP Lit reflects only the scene's environment, which is dark on most maps: chrome turned
    // near black and sparkled. Plain metal skins use the guns' studio shader instead, which reflects a
    // baked soft box lit by the scene's lights; patterned and non-metal surfaces stay on Lit.
    private static Material SkinSurface(string name, float smoothness, float metallic, DroneSkins.Pattern pattern)
    {
        Material material = metallic >= 0.5f && pattern == DroneSkins.Pattern.None ? GunParts.StudioMaterial(name, metallic, smoothness, true) : null;
        if (material == null) return Lit(name, smoothness, metallic);
        material.SetFloat("_Recess", 0f);
        return material;
    }

    private const float Sqrt3 = 1.7320508f;

    internal static Vector2 PatternScale(in DroneSkins.Look look) =>
        new Vector2(look.Tiling, look.TilingUp > 0f ? look.TilingUp : look.Tiling);

    // Patterns drawn in code in the skin's inks, multiplied by its shell colour (and the team tint).
    // Each ink is stored as its share of the shell colour (in linear light), so the untinted shell
    // shows the ink exactly and a team tint still colours the whole drone. Shapes are big and flat with
    // antialiased edges, so they read at a distance and under the cel shading. u runs once round the
    // drone from its front; v is the height up its surface in the same unit (PatternHeight).
    internal static Texture2D SkinPattern(int id)
    {
        id = DroneSkins.Valid(id);
        DroneSkins.Look look = DroneSkins.LookOf(id);
        if (look.Pattern == DroneSkins.Pattern.None) return null;
        if (skinPatterns.TryGetValue(id, out Texture2D texture) && texture != null) return texture;
        // Patterns that go once round the shell need more pixels than the repeating ones
        int size = look.Tiling > 1f ? 256 : 512;
        float px = 1f / size;
        texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "Drone Skin " + DroneSkins.Name(id), wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4
        };
        Color shell = SkinColor(look.ShellRgb).linear;
        Color ink = InkShare(look.InkRgb, shell, 0.45f), ink2 = InkShare(look.Ink2Rgb, shell, 0.72f);
        Splinter[] splinters = look.Pattern == DroneSkins.Pattern.Camo ? Splinters(look.Seed) : null;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) * px, v = (y + .5f) * px;
            // How much of each ink covers this pixel (ink over ink2 over the plain shell)
            float a = 0f, b = 0f;
            switch (look.Pattern)
            {
                case DroneSkins.Pattern.Carbon:
                {
                    // 2x2 twill: each tow passes over two crossings and the weave steps one each row,
                    // giving the diagonal ribs of real carbon. The two directions are two flat tones,
                    // as one of them catches the light, a little darker towards a tow's sides.
                    const int cells = 8;
                    float gx = u * cells, gy = v * cells;
                    int cx = Mathf.FloorToInt(gx), cy = Mathf.FloorToInt(gy);
                    bool warp = ((cx - cy) & 3) < 2;
                    float across = warp ? gx - cx : gy - cy, side = Mathf.Abs(across - .5f) * 2f;
                    a = (warp ? .25f : .78f) + .12f * side * side;
                    // A hairline gap between tows
                    a = Mathf.Max(a, 1f - Mathf.SmoothStep(0f, 1f, Mathf.Min(across, 1f - across) / (px * cells * 1.6f)));
                    break;
                }
                case DroneSkins.Pattern.Camo:
                    SplinterCamo(splinters, u, v, px, out a, out b);
                    break;
                case DroneSkins.Pattern.Hex:
                {
                    // Engraved lines where the nearest two centres of a triangular grid are equally far
                    // (the hex cells' edges); four cells across and two double rows down, so it tiles.
                    // Some plates are a flat tone darker, picked by their place in the tile.
                    Vector2 q = new Vector2(u * 4f, v * 2f * Sqrt3);
                    float nearest = float.MaxValue, second = float.MaxValue;
                    int plate = 0;
                    for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                    for (int k = 0; k < 2; k++)
                    {
                        int column = Mathf.FloorToInt(q.x) + i, row = Mathf.FloorToInt(q.y / Sqrt3) + j;
                        float d = (q - new Vector2(column + .5f * k, (row + .5f * k) * Sqrt3)).sqrMagnitude;
                        if (d < nearest)
                        {
                            second = nearest;
                            nearest = d;
                            plate = (column & 3) * 4 + (row & 1) * 2 + k;
                        }
                        else if (d < second) second = d;
                    }
                    float gap = Mathf.Sqrt(second) - Mathf.Sqrt(nearest);
                    a = 1f - Mathf.SmoothStep(0f, 1f, (gap - .075f) / (px * 10f) + .5f);
                    float tone = Chance(plate, 0, 1);
                    b = tone > .72f ? 1f : tone > .45f ? .35f : 0f;
                    break;
                }
                case DroneSkins.Pattern.Stripes:
                {
                    // Twin racing stripes with a pinstripe outside each, down the middle of the front and back
                    float from = Mathf.Abs(Mathf.Repeat(u * 2f + .5f, 1f) - .5f) * .5f, w = px * 1.5f;
                    a = Band(from, .013f, .047f, w);
                    b = Band(from, .056f, .064f, w);
                    break;
                }
                case DroneSkins.Pattern.Flames:
                {
                    // Seven licks of flame round the shell, each swaying and with its own height, over a
                    // dipped lower half; ink2 is the edge of the flame
                    float at = u * 7f + .1f * Mathf.Sin(v * 8f * Mathf.PI);
                    int lick = Mathf.FloorToInt(at);
                    float tall = .135f + .15f * Chance(((lick % 7) + 7) % 7, 1, 1);
                    float top = .2f + tall * 1.25f * Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Abs(at - lick - .5f) * 2f), .8f), w = px * 3f;
                    a = Mathf.SmoothStep(0f, 1f, (top - v) / w + .5f);
                    b = Mathf.SmoothStep(0f, 1f, (top + .035f - v) / w + .5f);
                    break;
                }
            }
            Color c = Color.Lerp(Color.Lerp(Color.white, ink2, Mathf.Clamp01(b)), ink, Mathf.Clamp01(a)).gamma;
            pixels[y * size + x] = new Color32((byte)Mathf.RoundToInt(c.r * 255f), (byte)Mathf.RoundToInt(c.g * 255f), (byte)Mathf.RoundToInt(c.b * 255f), 255);
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return skinPatterns[id] = texture;
    }

    // One splinter of the camo: its middle within its cell, and which of the three colours it has
    private struct Splinter
    {
        public Vector2 middle;
        public int tone;
    }

    private const int SplinterCells = 9;

    private static Splinter[] Splinters(int seed)
    {
        var splinters = new Splinter[SplinterCells * SplinterCells];
        for (int y = 0; y < SplinterCells; y++)
        for (int x = 0; x < SplinterCells; x++)
        {
            float tone = Chance(x, y, seed + 3);
            splinters[y * SplinterCells + x] = new Splinter
            {
                middle = new Vector2(.1f + .8f * Chance(x, y, seed), .1f + .8f * Chance(x, y, seed + 7)),
                tone = tone < .42f ? 0 : tone < .72f ? 1 : 2,
            };
        }
        return splinters;
    }

    // Straight-edged splinters: the cells of a slanted grid of scattered points, each in one flat colour.
    // Whole cells round the shell, so it wraps without a seam.
    private static void SplinterCamo(Splinter[] splinters, float u, float v, float px, out float ink, out float ink2)
    {
        Vector2 p = new Vector2(u, u + v) * SplinterCells;
        int cx = Mathf.FloorToInt(p.x), cy = Mathf.FloorToInt(p.y);
        float nearest = float.MaxValue, second = float.MaxValue;
        Vector2 middle = default, middle2 = default;
        int tone = 0, tone2 = 0;
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        {
            int x = cx + i, y = cy + j;
            Splinter s = splinters[(y + SplinterCells) % SplinterCells * SplinterCells + (x + SplinterCells) % SplinterCells];
            Vector2 at = new Vector2(x, y) + s.middle;
            float d = (p - at).sqrMagnitude;
            if (d < nearest)
            {
                second = nearest; middle2 = middle; tone2 = tone;
                nearest = d; middle = at; tone = s.tone;
            }
            else if (d < second) { second = d; middle2 = at; tone2 = s.tone; }
        }
        // How far it is to the edge between the two, for antialiasing
        float edge = (second - nearest) / (2f * Mathf.Max(1e-4f, Vector2.Distance(middle, middle2)));
        float share = .5f + .5f * Mathf.SmoothStep(0f, 1f, edge / (px * SplinterCells * 1.2f));
        ink = (tone == 2 ? share : 0f) + (tone2 == 2 ? 1f - share : 0f);
        float mid = (tone == 1 ? share : 0f) + (tone2 == 1 ? 1f - share : 0f);
        ink2 = ink < 1f ? Mathf.Min(1f, mid / Mathf.Max(1e-4f, 1f - ink)) : 0f;
    }

    // 0 to 1, always the same for the same numbers
    private static float Chance(int x, int y, int seed)
    {
        unchecked
        {
            uint n = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2147483647u;
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xffffu) / 65535f;
        }
    }

    // An ink as its share of the shell colour, in linear light; 0 is a plain darker shade of the shell
    private static Color InkShare(int rgb, Color shellLinear, float shade)
    {
        if (rgb == 0) return new Color(shade, shade, shade);
        Color ink = SkinColor(rgb).linear;
        return new Color(Mathf.Clamp01(ink.r / Mathf.Max(shellLinear.r, .001f)), Mathf.Clamp01(ink.g / Mathf.Max(shellLinear.g, .001f)), Mathf.Clamp01(ink.b / Mathf.Max(shellLinear.b, .001f)));
    }

    // 1 between from and to, with antialiased edges w wide
    private static float Band(float x, float from, float to, float w) =>
        Mathf.SmoothStep(0f, 1f, (x - from) / w + .5f) * (1f - Mathf.SmoothStep(0f, 1f, (x - to) / w + .5f));

    // ink: outlined by the cel shading
    private static Material Lit(string name, float smoothness, float metallic = 0f, bool ink = true)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        // The same shader the cap and the original body use, which every build includes
        Material material = lit != null ? new Material(lit) : new Material(PlayerCap.SharedMaterial(null));
        material.name = name;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", null);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        return ToonLook.Follow(material, ink, true);
    }

    #endregion
}
