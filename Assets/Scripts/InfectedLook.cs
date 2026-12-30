using System.Collections.Generic;
using UnityEngine;

// Makes Outbreak's infected look broken and wrong. Added by InfectedDrone.Spawned on every peer, on top
// of the corrupted DroneBody: torn holes in the shell with the core glowing through, peeled metal shards
// round them, mismatched scrap plates, corruption veins crawling out of the wounds, jagged shards
// jutting from the back, a cracked visor with one eye blacked out, cables dangling underneath, and a
// broken silhouette for each kind (the Rusher's raked blades, the Brute's spines, the Sentinel's bent
// antenna, the Overloader's ruptured cells, the Corruptor's tendrils, Patient Zero's crown).
// It moves: the head twitches and snaps to cocked angles (in fits, more when hurt), turns to stare at
// the camera with its head tilted, hangs for a dropped frame now and then, rears back and trembles as an
// attack winds up and lunges or slams as it lands, flinches from hits; the body wobbles on a broken gyro
// in each kind's gait (the Brute stomps, the Rusher scuttles low, the Sentinel floats), leans and banks
// as it moves, crouches to tell a glitch dash and smears along it, and the whole drone stutters now
// and then like a dropped frame; the cables and (on some) a torn-out eye swing, the corruption
// flickers and flares, sparks spit from the wounds and its voice chip chatters. No two are quite
// alike (build, a crooked neck). Reduced Motion tones the movement down.
// Local and cosmetic: nothing is networked, and only the Body and Head visuals move (hitboxes and the
// CharacterController are separate objects). The parts' meshes are made once per kind and shared.
public class InfectedLook : MonoBehaviour
{
    private const float GlowStrength = 2.6f;
    // Set by ContainmentAtmosphere: brighter on emergency power so the infected stand out in the dark
    public static float DarkGlowBoost = 1f;
    private const float SparkRange = 35f;

    private sealed class Meshes
    {
        public Mesh metal, scrap, glow, headMetal, headGlow, dangleMetal, dangleGlow;
        public Vector3[] sparks;
    }

    private static int built;
    private static readonly Dictionary<InfectedKind, Meshes> cache = new Dictionary<InfectedKind, Meshes>();
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private Transform frame, head, dangle;
    private Vector3 frameRest, headRest;
    private Quaternion headRestRotation;
    private readonly List<Renderer> glows = new List<Renderer>();
    private MaterialPropertyBlock block;
    private Vector3[] sparkPoints;
    private Color accent = InfectedDrone.CorruptionColor;
    private bool telegraph;
    private float health = 1f;
    private float windUp;
    private InfectedMove move;
    private InfectedKind kind;
    private Gait gait;

    private float seed;
    private Quaternion twitch = Quaternion.identity, twitchTarget = Quaternion.identity;
    private float twitchSpeed = 20f, nextTwitch;
    private int burst;
    private float glitchUntil, nextGlitch, nextSpark, blackoutUntil, nextBlackout;
    private Vector3 glitchOffset;
    private Vector3 lastPosition;
    private float swing, swingSpeed;
    // Per drone: a crooked neck it never straightens, and (on some) an eye hanging out on its wire
    private Quaternion neck = Quaternion.identity;
    private Transform eyestalk;
    private float eyeSwing, eyeSwingSpeed;
    // Staring at the camera (re-aimed every frame until then), a dropped-frame freeze of the head,
    // a flinch from a hit, a strike when an attack lands, leaning into turns
    private float stareUntil, freezeUntil, nextFreeze, flinchAt = -10f, strikeAt = -10f, nextChatter;
    private Quaternion flinch = Quaternion.identity;
    private float lastHealth = 1f, lastYaw, lean, bank;
    private static float lastChatterAt;

    // How each kind carries itself: its hover bob (metres and per second), how much the broken gyro
    // rolls it, how far it leans per m/s, how high it floats, how often it stares, how hard it twitches,
    // and what an attack landing looks like (lunge forward, or slam down)
    private struct Gait
    {
        public float bob, bobRate, wobble, leanPerSpeed, lift, stare, twitch, strikeForward, strikeSlam;
        public bool stomp;
    }

    private static Gait GaitOf(InfectedKind kind)
    {
        switch (kind)
        {
            case InfectedKind.Rusher: return new Gait { bob = 0.03f, bobRate = 5.5f, wobble = 1.2f, leanPerSpeed = 4f, lift = -0.06f, stare = 0.3f, twitch = 1.3f, strikeForward = 0.25f };
            case InfectedKind.Brute: return new Gait { bob = 0.07f, bobRate = 1.3f, wobble = 0.6f, leanPerSpeed = 1.5f, stare = 0.35f, twitch = 0.7f, strikeSlam = 0.3f, stomp = true };
            case InfectedKind.Sentinel: return new Gait { bob = 0.05f, bobRate = 0.9f, wobble = 0.35f, leanPerSpeed = 1f, lift = 0.12f, stare = 0.65f, twitch = 0.6f, strikeForward = -0.2f };
            case InfectedKind.PatientZero: return new Gait { bob = 0.05f, bobRate = 1.1f, wobble = 0.5f, leanPerSpeed = 1f, stare = 0.5f, twitch = 0.8f, strikeForward = 0.3f, strikeSlam = 0.25f, stomp = true };
            case InfectedKind.Overloader: return new Gait { bob = 0.025f, bobRate = 3f, wobble = 1.4f, leanPerSpeed = 3f, stare = 0.25f, twitch = 1.2f };
            case InfectedKind.Corruptor: return new Gait { bob = 0.04f, bobRate = 0.8f, wobble = 0.8f, leanPerSpeed = 1f, lift = 0.08f, stare = 0.45f, twitch = 0.9f };
            case InfectedKind.Spitter: return new Gait { bob = 0.045f, bobRate = 1.4f, wobble = 0.7f, leanPerSpeed = 1.2f, lift = 0.06f, stare = 0.6f, twitch = 1.1f, strikeForward = -0.3f };
            case InfectedKind.Bloater: return new Gait { bob = 0.08f, bobRate = 1.1f, wobble = 1.3f, leanPerSpeed = 0.8f, lift = -0.04f, stare = 0.3f, twitch = 0.6f, stomp = true };
            default: return new Gait { bob = 0.035f, bobRate = 2.1f, wobble = 1f, leanPerSpeed = 2.2f, stare = 0.4f, twitch = 1f, strikeForward = 0.45f };
        }
    }

    // Builds the look on an infected drone. shell and head are its Body and Head visuals; bodyParts are
    // other visuals that belong with the body (armour, boss plates), moved onto the wobbling frame.
    public static InfectedLook Build(Transform root, Transform shell, Transform head, InfectedKind kind, IEnumerable<Transform> bodyParts)
    {
        if (root == null || shell == null || head == null) return null;
        InfectedLook look = root.GetComponent<InfectedLook>();
        if (look != null) return look;
        look = root.gameObject.AddComponent<InfectedLook>();
        look.Setup(shell, head, kind, bodyParts);
        return look;
    }

    // From InfectedDrone.Render: the kind's colour, whether it's winding up an attack and how far
    // through (0-1), its health (0-1) and its glitch dash
    public void SetState(Color color, bool warning, float healthFraction, float telegraphProgress = 0f, InfectedMove dash = InfectedMove.None)
    {
        accent = color;
        // An attack wound up and let go: the strike
        if (telegraph && !warning) strikeAt = Time.time;
        telegraph = warning;
        windUp = warning ? Mathf.Clamp01(telegraphProgress) : 0f;
        move = dash;
        health = Mathf.Clamp01(healthFraction);
    }

    private void Setup(Transform shell, Transform headVisual, InfectedKind infectedKind, IEnumerable<Transform> bodyParts)
    {
        InfectedKind kind = infectedKind;
        this.kind = kind;
        gait = GaitOf(kind);
        int layer = gameObject.layer;
        // Each one out of step with the others
        int number = ++built;
        seed = (number * 37 & 1023) * 0.731f;
        float offset = (number * 0.618034f) % 1f;
        nextTwitch = Time.time + 0.2f + offset;
        nextGlitch = Time.time + 1f + 3f * offset;
        nextSpark = Time.time + 0.5f + 1.5f * offset;
        nextBlackout = Time.time + 2f + 4f * offset;
        nextFreeze = Time.time + 3f + 5f * offset;
        nextChatter = Time.time + 2f + 6f * offset;
        var rng = new System.Random(number * 7919 + 17);
        float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        neck = Quaternion.Euler(Rand(-8f, 12f), Rand(-12f, 12f), Rand(-20f, 20f));

        // The body's frame: the shell and everything worn on it wobble together
        frame = new GameObject("Infected Frame") { layer = layer }.transform;
        frame.SetParent(transform, false);
        frame.localPosition = shell.localPosition;
        frameRest = frame.localPosition;
        shell.SetParent(frame, true);
        if (bodyParts != null)
        {
            foreach (Transform part in bodyParts)
            {
                if (part != null) part.SetParent(frame, true);
            }
        }

        head = headVisual;
        headRest = head.localPosition;
        headRestRotation = head.localRotation;
        float headRadius = 0.5f * head.localScale.x;
        Vector3 shellScale = shell.localScale;

        if (!cache.TryGetValue(kind, out Meshes meshes) || meshes.metal == null)
        {
            meshes = Make(kind, shellScale, headRadius);
            cache[kind] = meshes;
        }
        sparkPoints = meshes.sparks;

        Material dark = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        Material rubber = GunParts.MaterialOf(GunDesign.Finish.Rubber);
        Material scrap = GunParts.MaterialOf(GunDesign.Finish.Steel);
        Material glow = DroneBody.GlowMaterial;

        Part(frame, "Wounds", meshes.metal, dark, true);
        Part(frame, "Scrap Plates", meshes.scrap, scrap, true);
        glows.Add(Part(frame, "Corruption", meshes.glow, glow, false));

        // Head parts in metres, under a child that undoes the head's scale
        var headParts = new GameObject("Infected Face") { layer = layer }.transform;
        headParts.SetParent(head, false);
        Vector3 hs = head.localScale;
        headParts.localScale = new Vector3(1f / hs.x, 1f / hs.y, 1f / hs.z);
        Part(headParts, "Visor Damage", meshes.headMetal, dark, true);
        glows.Add(Part(headParts, "Visor Cracks", meshes.headGlow, glow, false));

        dangle = new GameObject("Dangling") { layer = layer }.transform;
        dangle.SetParent(frame, false);
        dangle.localPosition = new Vector3(0f, -shellScale.y * 0.85f, 0f);
        Part(dangle, "Cables", meshes.dangleMetal, rubber, false);
        glows.Add(Part(dangle, "Cable Ends", meshes.dangleGlow, glow, false));

        // No two alike: a slightly different build, and on about a third an eye torn out of the
        // visor, hanging on its wire under the blacked-out socket
        if (kind != InfectedKind.PatientZero)
        {
            frame.localScale = Vector3.one * Rand(0.93f, 1.08f);
            if (rng.NextDouble() < 0.35)
            {
                eyestalk = new GameObject("Hanging Eye") { layer = layer }.transform;
                eyestalk.SetParent(headParts, false);
                eyestalk.localPosition = new Vector3(-0.3f * headRadius, (FaceDesigns.ScreenCentre.y - 0.2f) * headRadius, (FaceDesigns.ScreenCentre.z + FaceDesigns.ScreenRadii.z * 0.8f) * headRadius);
                float length = Rand(0.12f, 0.24f);
                Transform wire = Part(eyestalk, "Optic Wire", GunParts.MeshOf(GunDesign.Shape.Cylinder), rubber, false).transform;
                wire.localPosition = new Vector3(0f, -length * 0.5f, 0f);
                wire.localRotation = Quaternion.Euler(90f, 0f, 0f);
                wire.localScale = new Vector3(0.012f, 0.012f, length);
                Transform lens = Part(eyestalk, "Optic", GunParts.MeshOf(GunDesign.Shape.Chamfer), dark, false).transform;
                lens.localPosition = new Vector3(0f, -length - 0.03f, 0f);
                lens.localScale = new Vector3(0.07f, 0.07f, 0.05f);
                Renderer pupil = Part(eyestalk, "Optic Glow", GunParts.MeshOf(GunDesign.Shape.Box), glow, false);
                pupil.transform.localPosition = new Vector3(0f, -length - 0.03f, 0.028f);
                pupil.transform.localScale = new Vector3(0.035f, 0.035f, 0.01f);
                glows.Add(pupil);
            }
        }

        block = new MaterialPropertyBlock();
        lastPosition = transform.position;
    }

    private Renderer Part(Transform parent, string name, Mesh mesh, Material material, bool shadows)
    {
        if (mesh == null) return null;
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = gameObject.layer };
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    private void Update()
    {
        if (frame == null || head == null) return;
        float time = Time.time, dt = Time.deltaTime;
        bool calm = GameSettings.ReducedMotion;
        float hurt = 1f - health;
        float amount = calm ? 0.35f : 1f;
        Camera view = Manager.ViewCamera;
        Vector3 eye = view != null ? view.transform.position : transform.position + transform.forward * 50f;
        float viewDistance = (eye - transform.position).magnitude;
        bool tell = move == InfectedMove.Tell, dashing = move == InfectedMove.Dash;

        // Hit: the head snaps away and the corruption cuts out for a moment, harder for a bigger hit
        if (health < lastHealth - 0.002f)
        {
            float size = Mathf.Clamp01((lastHealth - health) * 10f + 0.25f);
            flinch = Quaternion.Euler(Random.Range(-28f, -10f) * size * amount, Random.Range(-30f, 30f) * size * amount, Random.Range(-35f, 35f) * size * amount);
            flinchAt = time;
            if (!calm)
            {
                blackoutUntil = time + 0.05f;
                glitchUntil = time + 0.06f;
                glitchOffset = Random.insideUnitSphere * 0.07f * size;
            }
        }
        lastHealth = health;
        float flinchWeight = Mathf.Exp(-(time - flinchAt) * 9f);

        // The head: holds a cocked angle, then snaps to another; sometimes a fit of quick jerks; and
        // sometimes it turns to stare at you, head tilted, following you until it loses interest
        float stareRoll = (Mathf.PerlinNoise(seed + 21f, 0.5f) - 0.5f) * 56f * amount;
        if (time < stareUntil && !telegraph && !tell)
        {
            twitchTarget = StareAt(eye, stareRoll) * Quaternion.Euler((Mathf.PerlinNoise(seed, time * 3f) - 0.5f) * 4f, (Mathf.PerlinNoise(seed + 1f, time * 3f) - 0.5f) * 4f, 0f);
        }
        else if (time >= nextTwitch)
        {
            stareUntil = 0f;
            float jerk = gait.twitch * amount;
            if (burst > 0)
            {
                burst--;
                twitchTarget = twitchTarget * Quaternion.Euler(Random.Range(-9f, 9f) * jerk, Random.Range(-14f, 14f) * jerk, Random.Range(-16f, 16f) * jerk);
                twitchSpeed = 45f;
                nextTwitch = time + Random.Range(0.04f, 0.1f);
            }
            else if (viewDistance < 30f && Random.value < gait.stare * (viewDistance < 14f ? 1.4f : 1f))
            {
                stareUntil = time + Random.Range(0.8f, 2.4f);
                twitchSpeed = 38f;
                nextTwitch = stareUntil + Random.Range(0.05f, 0.3f);
            }
            else
            {
                if (!calm && Random.value < 0.22f + 0.35f * hurt) burst = Random.Range(3, 7);
                twitchTarget = Quaternion.Euler(Random.Range(-16f, 20f) * jerk, Random.Range(-28f, 28f) * jerk, Random.Range(-34f, 34f) * jerk);
                twitchSpeed = Random.Range(12f, 30f);
                nextTwitch = time + Random.Range(0.45f, 2.6f) * Mathf.Lerp(1f, 0.5f, hurt);
            }
        }
        // Telling a dash: snapping between extremes
        if (tell && time >= nextTwitch)
        {
            twitchTarget = Quaternion.Euler(Random.Range(-25f, 25f) * amount, Random.Range(-40f, 40f) * amount, Random.Range(-45f, 45f) * amount);
            twitchSpeed = 60f;
            nextTwitch = time + Random.Range(0.04f, 0.08f);
        }
        twitch = Quaternion.Slerp(twitch, twitchTarget, 1f - Mathf.Exp(-twitchSpeed * dt));

        // A stutter now and then: everything jumps a few centimetres for a couple of frames, more often
        // while dashing (it smears across the air)
        if (!calm && (time >= nextGlitch || dashing && time >= glitchUntil))
        {
            glitchUntil = time + Random.Range(0.05f, 0.11f);
            glitchOffset = dashing ? new Vector3(Random.Range(-0.12f, 0.12f), Random.Range(-0.04f, 0.04f), 0f) : Random.insideUnitSphere * Random.Range(0.03f, 0.08f);
            if (!dashing) nextGlitch = time + Random.Range(1.2f, 4.5f) * Mathf.Lerp(1f, 0.45f, hurt);
        }
        Vector3 jolt = time < glitchUntil ? glitchOffset : Vector3.zero;

        // Winding up an attack (or a dash): it rears back and trembles, harder as the moment comes;
        // the Sentinel steadies itself to aim instead
        float steady = kind == InfectedKind.Sentinel ? 0.35f : 1f;
        float shake = Mathf.Max(windUp, tell ? 0.8f : 0f) * steady * amount;
        Quaternion rear = Quaternion.Euler(-24f * windUp * steady * amount, 0f, 0f);
        Quaternion tremor = shake > 0f
            ? Quaternion.Euler((Mathf.PerlinNoise(seed, time * 38f) - 0.5f) * 28f * shake, (Mathf.PerlinNoise(seed + 2f, time * 41f) - 0.5f) * 36f * shake,
                (Mathf.PerlinNoise(seed + 4f, time * 35f) - 0.5f) * 40f * shake)
            : Quaternion.identity;

        // An attack landing: a lunge forward and back (or the heavy ones slam down), the head nodding into it
        float k = (time - strikeAt) / 0.3f;
        float strike = k >= 0f && k < 1f ? Mathf.Sin(k * Mathf.PI) * (1f - 0.3f * k) * (calm ? 0.5f : 1f) : 0f;

        // Leaning into the way it goes and banking round turns
        Vector3 velocity = dt > 0f ? (transform.position - lastPosition) / dt : Vector3.zero;
        lastPosition = transform.position;
        float forward = Vector3.Dot(velocity, transform.forward);
        float yaw = transform.eulerAngles.y;
        float yawRate = dt > 0f ? Mathf.DeltaAngle(lastYaw, yaw) / dt : 0f;
        lastYaw = yaw;
        float smooth = 1f - Mathf.Exp(-8f * dt);
        lean = Mathf.Lerp(lean, Mathf.Clamp(forward * gait.leanPerSpeed, -12f, 28f) * amount, smooth);
        bank = Mathf.Lerp(bank, Mathf.Clamp(-yawRate * 0.06f, -20f, 20f) * amount, smooth);

        if (!calm && time >= nextFreeze)
        {
            // A dropped frame: the head hangs where it is, then catches up all at once
            freezeUntil = time + Random.Range(0.12f, 0.26f);
            nextFreeze = time + Random.Range(4f, 9f) * Mathf.Lerp(1f, 0.6f, hurt);
        }
        float bob = gait.stomp
            ? (0.5f - Mathf.Abs(Mathf.Sin(time * gait.bobRate * Mathf.PI + seed))) * gait.bob * 2f
            : Mathf.Sin(time * gait.bobRate + seed) * gait.bob;
        if (kind == InfectedKind.Rusher) bob += (Mathf.PerlinNoise(seed + 5f, time * 14f) - 0.5f) * 0.04f * amount;
        if (time >= freezeUntil)
        {
            head.localRotation = headRestRotation * neck * twitch * rear * tremor
                * Quaternion.Slerp(Quaternion.identity, flinch, flinchWeight) * Quaternion.Euler(18f * strike, 0f, 0f);
            head.localPosition = headRest + jolt * 1.4f + Vector3.up * (bob * 0.6f + Mathf.Sin(time * 2.3f + seed + 1.1f) * 0.025f)
                + Vector3.forward * (gait.strikeForward * strike * 0.8f - (dashing ? 0.1f : 0f));
        }

        // The body: a broken gyro, rolling and pitching off level, with an uneven hover; it crouches
        // to tell a dash and stretches out along one
        float pitch = (Mathf.PerlinNoise(seed, time * 0.8f) - 0.5f) * 16f * amount * gait.wobble;
        float roll = (Mathf.PerlinNoise(seed + 7.3f, time * 1.05f) - 0.5f) * 22f * amount * gait.wobble;
        float crouch = tell ? 1f : windUp * steady;
        frame.localRotation = Quaternion.Euler(pitch + 6f * amount + lean - 12f * windUp * steady + 22f * gait.strikeSlam / 0.3f * strike, 0f, roll + bank);
        frame.localPosition = frameRest + jolt + Vector3.up * (gait.lift + bob - 0.08f * crouch - gait.strikeSlam * strike)
            + Vector3.forward * (gait.strikeForward * strike - 0.06f * crouch);
        Vector3 stretch = dashing ? new Vector3(0.88f, 0.85f, 1.4f) : Vector3.one;
        frame.localScale = Vector3.Lerp(frame.localScale, Vector3.Scale(BaseScale, stretch), 1f - Mathf.Exp(-25f * dt));

        // The cables swing behind the way it moves
        float target = Mathf.Clamp(-forward * 6f, -40f, 40f) + (Mathf.PerlinNoise(seed + 3f, time * 1.7f) - 0.5f) * 18f * amount;
        swingSpeed += ((target - swing) * 40f - swingSpeed * 6f) * dt;
        swing += swingSpeed * dt;
        dangle.localRotation = Quaternion.Euler(swing, 0f, (Mathf.PerlinNoise(seed + 9f, time * 1.3f) - 0.5f) * 20f * amount);
        if (eyestalk != null)
        {
            // The hanging eye swings on its wire, kicked by the head's jerks
            float eyeTarget = Mathf.Clamp(-forward * 8f, -50f, 50f) + (Mathf.PerlinNoise(seed + 13f, time * 2.2f) - 0.5f) * 40f * amount;
            eyeSwingSpeed += ((eyeTarget - eyeSwing) * 30f - eyeSwingSpeed * 3f) * dt;
            eyeSwing += eyeSwingSpeed * dt;
            eyestalk.rotation = Quaternion.LookRotation(transform.forward, Vector3.up) * Quaternion.Euler(eyeSwing, 0f, (Mathf.PerlinNoise(seed + 15f, time * 1.6f) - 0.5f) * 50f * amount);
        }

        // The corruption: flickering, with short blackouts and surges (never a strobe); it flares as
        // an attack or a dash winds up
        float flicker = 0.7f + 0.45f * Mathf.PerlinNoise(seed + 11f, time * 5f);
        if (!calm && time >= nextBlackout)
        {
            blackoutUntil = time + Random.Range(0.06f, 0.2f);
            nextBlackout = time + Random.Range(1.5f, 5f) * Mathf.Lerp(1f, 0.5f, hurt);
        }
        if (time < blackoutUntil) flicker = 0.12f;
        bool surge = telegraph || tell;
        Color color = surge ? Color.Lerp(accent, Color.white, 0.6f) : accent;
        float strength = (dashing ? GlowStrength * 2.2f : surge ? GlowStrength * (1.3f + 0.6f * windUp) : GlowStrength) * flicker * DarkGlowBoost;
        block.SetColor(BaseColorId, color);
        block.SetColor(ColorId, color);
        block.SetColor(EmissionColorId, color * strength);
        foreach (Renderer r in glows)
        {
            if (r != null) r.SetPropertyBlock(block);
        }

        // Sparks from the wounds, more as it breaks, only near the camera
        if (time >= nextSpark && sparkPoints != null && sparkPoints.Length > 0)
        {
            nextSpark = time + Random.Range(1.4f, 3.8f) * Mathf.Lerp(1f, 0.4f, hurt);
            if (viewDistance < SparkRange)
            {
                Vector3 point = frame.TransformPoint(sparkPoints[Random.Range(0, sparkPoints.Length)]);
                KillSpark.SpawnSmall(point, (point - frame.position).normalized + Vector3.up * 0.5f, Color.Lerp(accent, Color.white, 0.5f), Random.Range(2, 4));
            }
        }

        // Its broken voice chip, now and then, when you're close enough to hear it
        if (time >= nextChatter)
        {
            nextChatter = time + Random.Range(4f, 10f);
            if (viewDistance < 18f && time - lastChatterAt > 0.7f)
            {
                lastChatterAt = time;
                GameSfx.PlayAt(GameSfx.InfectedChatter, head.position, 0.035f, 22f, VoicePitch(kind) * Random.Range(0.9f, 1.1f));
            }
        }
    }

    private Vector3 baseScale;
    private Vector3 BaseScale => baseScale == Vector3.zero ? baseScale = frame.localScale : baseScale;

    public static float VoicePitch(InfectedKind kind)
    {
        switch (kind)
        {
            case InfectedKind.Brute: return 0.75f;
            case InfectedKind.Rusher: return 1.3f;
            case InfectedKind.Sentinel: return 1.1f;
            case InfectedKind.Overloader: return 1.4f;
            case InfectedKind.Corruptor: return 0.9f;
            case InfectedKind.PatientZero: return 0.6f;
            case InfectedKind.Spitter: return 1.5f;
            case InfectedKind.Bloater: return 0.55f;
            default: return 1f;
        }
    }

    // The head turned (in the drone's frame) to look at a point, within what a neck could do, tilted
    private Quaternion StareAt(Vector3 point, float roll)
    {
        Vector3 local = transform.InverseTransformDirection(point - head.position);
        float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -75f, 75f);
        float pitch = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -35f, 30f);
        return Quaternion.Inverse(neck) * Quaternion.Euler(pitch, yaw, roll);
    }
    #region Meshes

    private sealed class Pieces
    {
        public readonly List<CombineInstance> list = new List<CombineInstance>();

        public void Box(Vector3 position, Quaternion rotation, Vector3 size) => Add(GunDesign.Shape.Box, position, rotation, size);

        public void Add(GunDesign.Shape shape, Vector3 position, Quaternion rotation, Vector3 size)
        {
            list.Add(new CombineInstance { mesh = GunParts.MeshOf(shape), transform = Matrix4x4.TRS(position, rotation, size) });
        }

        public Mesh Build(string name)
        {
            if (list.Count == 0) return null;
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(list.ToArray(), true, true);
            return mesh;
        }
    }

    // Every part for one kind, from a seeded generator so each kind is broken the same way everywhere
    internal static void Prewarm(InfectedKind kind, Vector3 shellScale, float headRadius)
    {
        if (!cache.TryGetValue(kind, out Meshes meshes) || meshes.metal == null)
            cache[kind] = Make(kind, shellScale, headRadius);
    }

    private static Meshes Make(InfectedKind kind, Vector3 shellScale, float headRadius)
    {
        var rng = new System.Random(4099 + (int)kind * 7919);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        var metal = new Pieces();
        var scrap = new Pieces();
        var glow = new Pieces();
        var headMetal = new Pieces();
        var headGlow = new Pieces();
        var dangleMetal = new Pieces();
        var dangleGlow = new Pieces();
        var sparks = new List<Vector3>();

        // The shell is a capsule (radius 0.5 x scale.x, half-height scale.y) round the frame's origin
        float rx = 0.5f * shellScale.x, rz = 0.5f * shellScale.z, hy = shellScale.y;
        float side = Mathf.Max(0.05f, hy - Mathf.Min(rx, rz) * 0.7f);
        float s = (rx + rz) / 0.6f;
        bool boss = kind == InfectedKind.PatientZero;

        Vector3 Surface(float angle, float y) => new Vector3(Mathf.Sin(angle) * rx, y, Mathf.Cos(angle) * rz);
        Vector3 Normal(float angle) => new Vector3(Mathf.Sin(angle) / rx, 0f, Mathf.Cos(angle) / rz).normalized;

        int wounds = kind == InfectedKind.Brute ? 4 : boss ? 7 : kind == InfectedKind.Rusher ? 2 : 3;
        int veinsPer = kind == InfectedKind.Corruptor || kind == InfectedKind.Overloader ? 5 : 3;
        for (int i = 0; i < wounds; i++)
        {
            // Round the sides and back: the chest light at the front stays clear
            float angle = Mathf.Deg2Rad * (R(50f, 310f));
            float y = R(-side, side);
            Vector3 p = Surface(angle, y);
            Vector3 n = Normal(angle);
            Quaternion q = Quaternion.LookRotation(n) * Quaternion.Euler(0f, 0f, R(-30f, 30f));
            float w = R(0.1f, 0.18f) * s, h = R(0.08f, 0.15f) * s;
            metal.Box(p + n * 0.004f, q, new Vector3(w, h, 0.035f));
            glow.Box(p + n * 0.014f, q * Quaternion.Euler(0f, 0f, R(-40f, 40f)), new Vector3(w * 0.45f, h * 0.3f, 0.02f));
            sparks.Add(p + n * 0.03f);
            // Metal peeled back round the hole
            int shards = 3 + rng.Next(2);
            for (int k = 0; k < shards; k++)
            {
                float a = 360f * k / shards + R(-25f, 25f);
                float ar = a * Mathf.Deg2Rad;
                Vector3 edge = p + q * new Vector3(Mathf.Cos(ar) * w * 0.5f, Mathf.Sin(ar) * h * 0.5f, 0f);
                Quaternion r = q * Quaternion.Euler(0f, 0f, a - 90f) * Quaternion.Euler(R(25f, 70f), 0f, 0f);
                float length = R(0.05f, 0.11f) * s;
                metal.Box(edge + r * new Vector3(0f, length * 0.5f, 0f), r, new Vector3(0.02f * s, length, 0.012f));
            }
            // Veins crawling out of it over the shell
            for (int v = 0; v < veinsPer; v++)
            {
                float va = angle, vy = y;
                float heading = R(0f, Mathf.PI * 2f);
                int segments = 2 + rng.Next(3);
                for (int k = 0; k < segments; k++)
                {
                    float step = R(0.05f, 0.09f) * s;
                    heading += R(-0.9f, 0.9f);
                    float na = va + Mathf.Cos(heading) * step / Mathf.Max(0.1f, (rx + rz) * 0.5f);
                    float ny = Mathf.Clamp(vy + Mathf.Sin(heading) * step, -hy * 0.95f, hy * 0.95f);
                    Vector3 a0 = Surface(va, vy), a1 = Surface(na, ny);
                    Vector3 mid = (a0 + a1) * 0.5f;
                    Vector3 mn = Normal((va + na) * 0.5f);
                    Vector3 along = a1 - a0;
                    if (along.sqrMagnitude > 1e-6f)
                        glow.Box(mid + mn * 0.006f, Quaternion.LookRotation(mn, along), new Vector3(0.011f * s * (1f - k * 0.2f), along.magnitude + 0.008f, 0.008f));
                    va = na;
                    vy = ny;
                }
            }
        }

        // Mismatched scrap plates bolted on crooked
        int plates = boss ? 4 : kind == InfectedKind.Brute ? 3 : 1 + rng.Next(2);
        for (int i = 0; i < plates; i++)
        {
            float angle = Mathf.Deg2Rad * R(40f, 320f);
            float y = R(-side, side);
            Vector3 p = Surface(angle, y);
            Vector3 n = Normal(angle);
            Quaternion q = Quaternion.LookRotation(n) * Quaternion.Euler(R(-12f, 12f), R(-12f, 12f), R(-28f, 28f));
            Vector3 size = new Vector3(R(0.14f, 0.22f), R(0.09f, 0.15f), 0.025f) * s;
            scrap.Box(p + n * 0.02f, q, size);
            for (int b = -1; b <= 1; b += 2)
                metal.Box(p + n * 0.035f + q * new Vector3(b * size.x * 0.35f, size.y * 0.3f, 0f), q, Vector3.one * 0.018f * s);
        }

        // Shards jutting from the back and shoulders: a broken, wrong silhouette
        int spikes = boss ? 9 : kind == InfectedKind.Brute ? 5 : kind == InfectedKind.Rusher ? 4 : 2;
        for (int i = 0; i < spikes; i++)
        {
            bool crown = boss && i >= 4;
            float angle = Mathf.Deg2Rad * (crown ? 360f * i / 5f + R(-15f, 15f) : 180f + R(-80f, 80f));
            float y = crown ? hy * 0.75f : R(side * 0.2f, hy * 0.8f);
            Vector3 p = Surface(angle, y) * (crown ? 0.55f : 1f) + (crown ? Vector3.up * hy * 0.15f : Vector3.zero);
            Vector3 n = Normal(angle);
            Vector3 dir = (n + Vector3.up * R(0.4f, 1.3f) + (kind == InfectedKind.Rusher ? Vector3.back * 0.8f : Vector3.zero)).normalized;
            Quaternion r = Quaternion.FromToRotation(Vector3.up, dir) * Quaternion.Euler(0f, R(0f, 360f), 0f);
            float length = R(0.16f, 0.32f) * s * (boss ? 1.3f : 1f);
            metal.Box(p + dir * length * 0.3f, r, new Vector3(0.05f * s, length * 0.6f, 0.03f * s));
            metal.Box(p + dir * length * 0.75f, r * Quaternion.Euler(R(-12f, 12f), 0f, R(-12f, 12f)), new Vector3(0.025f * s, length * 0.5f, 0.018f * s));
            if (crown || rng.NextDouble() < 0.4) glow.Box(p + dir * length * 0.12f, r, new Vector3(0.06f * s, 0.02f, 0.035f * s));
        }

        // Each kind's own damage
        switch (kind)
        {
            case InfectedKind.Brute:
                // Heavy broken shoulder armor: wider blocky silhouette, with inset exposed conduits.
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 p = new Vector3(sign * rx * 0.93f, side * 0.50f, -rz * 0.10f);
                    Quaternion q = Quaternion.Euler(0f, sign * 82f, sign * -12f);
                    scrap.Add(GunDesign.Shape.Chamfer, p, q, new Vector3(0.25f, 0.31f, 0.15f) * s);
                    metal.Add(GunDesign.Shape.Chamfer, p + q * Vector3.forward * 0.08f * s, q,
                        new Vector3(0.19f, 0.23f, 0.045f) * s);
                    glow.Box(p + q * new Vector3(0f, -0.045f, 0.11f) * s, q, new Vector3(0.15f, 0.026f, 0.014f) * s);
                }
                break;
            case InfectedKind.Rusher:
                // Blades raked back along its flanks
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    Vector3 p = Surface(sideSign * 1.1f, side * 0.4f);
                    Quaternion r = Quaternion.Euler(-65f, sideSign * 20f, sideSign * 10f);
                    metal.Add(GunDesign.Shape.Chamfer, p + r * new Vector3(0f, 0.14f * s, 0f), r, new Vector3(0.035f * s, 0.3f * s, 0.09f * s));
                    glow.Box(p + r * new Vector3(0f, 0.14f * s, 0.037f * s), r, new Vector3(0.008f, 0.26f * s, 0.006f));
                }
                break;
            case InfectedKind.Sentinel:
            {
                // Tall sensor stalk and a rear-facing dish-like receiver distinguish the ranged unit.
                Quaternion sensor = Quaternion.Euler(-24f, 145f, 12f);
                Vector3 receiver = new Vector3(0f, side * 0.72f, -rz * 0.94f);
                metal.Add(GunDesign.Shape.Cylinder, receiver, sensor, new Vector3(0.18f, 0.18f, 0.045f) * s);
                glow.Add(GunDesign.Shape.Ring, receiver + sensor * Vector3.forward * 0.029f * s, sensor, new Vector3(0.14f, 0.14f, 0.022f) * s);
                // A bent, snapped antenna with its tip still lit
                Vector3 top = new Vector3(0.04f, hy * 0.95f, -0.05f);
                Quaternion lean = Quaternion.Euler(-8f, 0f, 10f);
                metal.Add(GunDesign.Shape.Cylinder, top + lean * new Vector3(0f, 0.16f, 0f), lean * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.025f, 0.025f, 0.32f));
                Vector3 knee = top + lean * new Vector3(0f, 0.32f, 0f);
                Quaternion bent = Quaternion.Euler(-20f, 0f, -75f);
                metal.Add(GunDesign.Shape.Cylinder, knee + bent * new Vector3(0f, 0.09f, 0f), bent * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.018f, 0.018f, 0.18f));
                glow.Box(knee + bent * new Vector3(0f, 0.19f, 0f), bent, Vector3.one * 0.035f);
                sparks.Add(knee);
                break;
            }
            case InfectedKind.Overloader:
                // Ruptured cells bulging out of its sides
                for (int i = 0; i < 4; i++)
                {
                    float angle = Mathf.Deg2Rad * (45f + 90f * i + R(-15f, 15f));
                    Vector3 p = Surface(angle, R(-side, 0f));
                    Vector3 n = Normal(angle);
                    Quaternion q = Quaternion.LookRotation(n) * Quaternion.Euler(0f, 0f, 45f);
                    metal.Add(GunDesign.Shape.Chamfer, p + n * 0.015f, q, new Vector3(0.13f, 0.13f, 0.055f) * s);
                    glow.Add(GunDesign.Shape.Cylinder, p + n * 0.055f * s, q, new Vector3(0.105f, 0.105f, 0.095f) * s);
                    metal.Add(GunDesign.Shape.Ring, p + n * 0.104f * s, q, new Vector3(0.13f, 0.13f, 0.025f) * s);
                    sparks.Add(p + n * 0.06f);
                }
                break;
            case InfectedKind.Corruptor:
                // Tendrils of corruption curling up from its back
                for (int i = 0; i < 3; i++)
                {
                    Vector3 p = Surface(Mathf.PI + (i - 1) * 0.6f, hy * 0.4f);
                    Vector3 at = p;
                    Vector3 dir = (Normal(Mathf.PI + (i - 1) * 0.6f) + Vector3.up).normalized;
                    for (int k = 0; k < 4; k++)
                    {
                        float length = 0.07f * s;
                        glow.Box(at + dir * length * 0.5f, Quaternion.FromToRotation(Vector3.up, dir), new Vector3(0.022f - k * 0.004f, length, 0.022f - k * 0.004f) * s);
                        at += dir * length;
                        dir = Quaternion.Euler(R(-35f, 35f), 0f, R(-35f, 35f)) * dir;
                    }
                }
                break;
            case InfectedKind.Spitter:
            {
                // A swollen acid sac on its back feeding a nozzle over its shoulder
                Vector3 sac = Surface(Mathf.PI, side * 0.3f) + Vector3.back * 0.06f * s;
                glow.Add(GunDesign.Shape.Cylinder, sac, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.2f, 0.2f, 0.26f) * s);
                metal.Add(GunDesign.Shape.Ring, sac + Vector3.up * 0.1f * s, Quaternion.Euler(90f, 0f, 0f), new Vector3(0.22f, 0.22f, 0.03f) * s);
                Quaternion nozzle = Quaternion.Euler(-40f, 0f, 0f);
                Vector3 neck = new Vector3(0.12f * s, hy * 0.9f, -rz * 0.3f);
                metal.Add(GunDesign.Shape.Cylinder, neck, nozzle, new Vector3(0.05f, 0.05f, 0.24f) * s);
                glow.Box(neck + nozzle * new Vector3(0f, 0f, 0.13f * s), nozzle, Vector3.one * 0.04f * s);
                sparks.Add(neck);
                break;
            }
            case InfectedKind.Bloater:
                // Bile sacs bulging out of its swollen shell all round
                for (int i = 0; i < 5; i++)
                {
                    float angle = Mathf.Deg2Rad * (72f * i + R(-20f, 20f));
                    Vector3 p = Surface(angle, R(-side * 0.6f, side * 0.6f));
                    Vector3 n = Normal(angle);
                    Quaternion q = Quaternion.LookRotation(n);
                    float size = R(0.12f, 0.18f) * s;
                    glow.Add(GunDesign.Shape.Cylinder, p + n * 0.03f * s, q, new Vector3(size, size, size * 0.7f));
                    metal.Add(GunDesign.Shape.Ring, p + n * 0.02f * s, q, new Vector3(size * 1.15f, size * 1.15f, 0.025f * s));
                    sparks.Add(p + n * 0.05f);
                }
                break;
        }

        // The visor: cracked across, one eye blacked out by a dark shard
        float hr = headRadius;
        Vector3 c = FaceDesigns.ScreenCentre * hr;
        Vector3 radii = FaceDesigns.ScreenRadii * hr;
        Vector3 OnScreen(float x, float y, float lift)
        {
            float u = (x - c.x) / radii.x, v = (y - c.y) / radii.y;
            float z = c.z + radii.z * Mathf.Sqrt(Mathf.Max(0f, 1f - u * u - v * v));
            return new Vector3(x, y, z + lift);
        }
        Vector3 ScreenNormal(Vector3 p) => new Vector3((p.x - c.x) / (radii.x * radii.x), (p.y - c.y) / (radii.y * radii.y), (p.z - c.z) / (radii.z * radii.z)).normalized;

        Vector3 eye = OnScreen(-0.3f * hr, c.y + 0.03f * hr, 0.012f);
        headMetal.Box(eye, Quaternion.LookRotation(ScreenNormal(eye)) * Quaternion.Euler(0f, 0f, 14f), new Vector3(0.36f * hr, 0.26f * hr, 0.02f));
        headMetal.Box(OnScreen(-0.12f * hr, c.y - 0.12f * hr, 0.01f), Quaternion.LookRotation(ScreenNormal(eye)) * Quaternion.Euler(0f, 0f, -30f), new Vector3(0.14f * hr, 0.05f * hr, 0.015f));
        float cx = 0.55f * hr, cy = c.y + 0.32f * hr;
        for (int k = 0; k < 7; k++)
        {
            float nx = cx - R(0.08f, 0.16f) * hr, ny = cy - R(0.06f, 0.13f) * hr + (k % 2 == 0 ? 0.05f * hr : -0.02f * hr);
            Vector3 a0 = OnScreen(cx, cy, 0.008f), a1 = OnScreen(nx, ny, 0.008f);
            Vector3 along = a1 - a0;
            if (along.sqrMagnitude > 1e-6f)
                headGlow.Box((a0 + a1) * 0.5f, Quaternion.LookRotation(ScreenNormal(a0), along), new Vector3(0.012f, along.magnitude + 0.01f, 0.005f));
            if (k == 3)
            {
                // A branch off the main crack
                Vector3 b1 = OnScreen(nx + 0.12f * hr, ny - 0.1f * hr, 0.008f);
                Vector3 bAlong = b1 - a1;
                headGlow.Box((a1 + b1) * 0.5f, Quaternion.LookRotation(ScreenNormal(a1), bAlong), new Vector3(0.008f, bAlong.magnitude, 0.005f));
            }
            cx = nx;
            cy = ny;
        }
        // A gash torn in the back of the head, the core showing
        {
            Vector3 n = new Vector3(0.45f, 0.55f, -0.7f).normalized;
            Vector3 p = n * hr;
            Quaternion q = Quaternion.LookRotation(n) * Quaternion.Euler(0f, 0f, 35f);
            headMetal.Box(p, q, new Vector3(0.3f * hr, 0.16f * hr, 0.03f));
            headGlow.Box(p + n * 0.01f, q, new Vector3(0.18f * hr, 0.05f * hr, 0.02f));
            for (int k = 0; k < 3; k++)
            {
                Quaternion r = q * Quaternion.Euler(0f, 0f, 120f * k) * Quaternion.Euler(50f, 0f, 0f);
                headMetal.Box(p + r * new Vector3(0f, 0.05f, 0f), r, new Vector3(0.018f, 0.09f, 0.012f) * (hr / 0.35f));
            }
        }
        if (boss)
        {
            for (int k = 0; k < 6; k++)
            {
                float a = k * 60f * Mathf.Deg2Rad + 0.3f;
                Vector3 n = new Vector3(Mathf.Sin(a) * 0.55f, 0.83f, Mathf.Cos(a) * 0.55f).normalized;
                Quaternion r = Quaternion.FromToRotation(Vector3.up, (n + Vector3.up * 0.6f).normalized);
                float length = R(0.18f, 0.3f);
                headMetal.Box(n * hr + r * new Vector3(0f, length * 0.4f, 0f), r, new Vector3(0.04f, length, 0.03f));
            }
        }

        // Cables hanging out of the bottom, ends glowing, and a snapped arm on a wire
        int cables = kind == InfectedKind.Corruptor ? 4 : boss ? 5 : kind == InfectedKind.Brute ? 3 : 2;
        for (int i = 0; i < cables; i++)
        {
            float a = R(0f, Mathf.PI * 2f);
            Vector3 top = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * R(0.03f, 0.13f) * s;
            float l1 = R(0.12f, 0.26f) * s;
            Quaternion r1 = Quaternion.Euler(R(-10f, 10f), 0f, R(-10f, 10f));
            dangleMetal.Add(GunDesign.Shape.Cylinder, top + r1 * new Vector3(0f, -l1 * 0.5f, 0f), r1 * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.018f, 0.018f, l1));
            Vector3 knee = top + r1 * new Vector3(0f, -l1, 0f);
            float l2 = R(0.05f, 0.12f) * s;
            Quaternion r2 = Quaternion.Euler(R(-35f, 35f), 0f, R(-35f, 35f));
            dangleMetal.Add(GunDesign.Shape.Cylinder, knee + r2 * new Vector3(0f, -l2 * 0.5f, 0f), r2 * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.014f, 0.014f, l2));
            dangleGlow.Box(knee + r2 * new Vector3(0f, -l2 - 0.01f, 0f), r2 * Quaternion.Euler(0f, 45f, 0f), Vector3.one * 0.028f);
        }
        if (!boss)
        {
            // What's left of a rotor arm, hanging by its wiring
            Vector3 wire = new Vector3(rx * 0.8f, 0f, -0.04f);
            dangleMetal.Add(GunDesign.Shape.Cylinder, wire + new Vector3(0f, -0.06f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.01f, 0.01f, 0.12f));
            Quaternion arm = Quaternion.Euler(10f, 0f, 18f);
            dangleMetal.Box(wire + new Vector3(0f, -0.12f, 0f) + arm * new Vector3(0f, -0.11f, 0f), arm, new Vector3(0.045f, 0.22f, 0.035f) * s);
            dangleMetal.Add(GunDesign.Shape.Ring, wire + new Vector3(0f, -0.12f, 0f) + arm * new Vector3(0f, -0.24f, 0f), arm * Quaternion.Euler(90f, 0f, 0f), new Vector3(0.16f, 0.16f, 0.02f) * s);
        }

        return new Meshes
        {
            metal = metal.Build("Infected Wounds"),
            scrap = scrap.Build("Infected Scrap"),
            glow = glow.Build("Infected Corruption"),
            headMetal = headMetal.Build("Infected Visor"),
            headGlow = headGlow.Build("Infected Visor Cracks"),
            dangleMetal = dangleMetal.Build("Infected Cables"),
            dangleGlow = dangleGlow.Build("Infected Cable Ends"),
            sparks = sparks.ToArray(),
        };
    }

    #endregion
}
