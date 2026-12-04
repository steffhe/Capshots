using System.Collections.Generic;
using UnityEngine;

// Makes Outbreak's infected look broken and wrong. Added by InfectedDrone.Spawned on every peer, on top
// of the corrupted DroneBody: torn holes in the shell with the core glowing through, peeled metal shards
// round them, mismatched scrap plates, corruption veins crawling out of the wounds, jagged shards
// jutting from the back, a cracked visor with one eye blacked out, cables dangling underneath, and a
// broken silhouette for each kind (the Rusher's raked blades, the Brute's spines, the Sentinel's bent
// antenna, the Overloader's ruptured cells, the Corruptor's tendrils, Patient Zero's crown).
// It moves: the head twitches and snaps to cocked angles (in fits, more when hurt), the body wobbles on
// a broken gyro, the whole drone stutters now and then like a dropped frame, the cables swing, the
// corruption flickers and sparks spit from the wounds. Reduced Motion tones the movement down.
// Local and cosmetic: nothing is networked, and only the Body and Head visuals move (hitboxes and the
// CharacterController are separate objects). The parts' meshes are made once per kind and shared.
public class InfectedLook : MonoBehaviour
{
    private const float GlowStrength = 2.6f;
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

    private float seed;
    private Quaternion twitch = Quaternion.identity, twitchTarget = Quaternion.identity;
    private float twitchSpeed = 20f, nextTwitch;
    private int burst;
    private float glitchUntil, nextGlitch, nextSpark, blackoutUntil, nextBlackout;
    private Vector3 glitchOffset;
    private Vector3 lastPosition;
    private float swing, swingSpeed;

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

    // From InfectedDrone.Render: the kind's colour, whether it's winding up an attack, and its health (0-1)
    public void SetState(Color color, bool warning, float healthFraction)
    {
        accent = color;
        telegraph = warning;
        health = Mathf.Clamp01(healthFraction);
    }

    private void Setup(Transform shell, Transform headVisual, InfectedKind kind, IEnumerable<Transform> bodyParts)
    {
        int layer = gameObject.layer;
        // Each one out of step with the others
        int number = ++built;
        seed = (number * 37 & 1023) * 0.731f;
        float offset = (number * 0.618034f) % 1f;
        nextTwitch = Time.time + 0.2f + offset;
        nextGlitch = Time.time + 1f + 3f * offset;
        nextSpark = Time.time + 0.5f + 1.5f * offset;
        nextBlackout = Time.time + 2f + 4f * offset;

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

        // The head: holds a cocked angle, then snaps to another; sometimes a fit of quick jerks
        if (time >= nextTwitch)
        {
            if (burst > 0)
            {
                burst--;
                twitchTarget = twitchTarget * Quaternion.Euler(Random.Range(-9f, 9f) * amount, Random.Range(-14f, 14f) * amount, Random.Range(-16f, 16f) * amount);
                twitchSpeed = 45f;
                nextTwitch = time + Random.Range(0.04f, 0.1f);
            }
            else
            {
                if (!calm && Random.value < 0.22f + 0.35f * hurt) burst = Random.Range(3, 7);
                twitchTarget = Quaternion.Euler(Random.Range(-16f, 20f) * amount, Random.Range(-28f, 28f) * amount, Random.Range(-34f, 34f) * amount);
                twitchSpeed = Random.Range(12f, 30f);
                nextTwitch = time + Random.Range(0.45f, 2.6f) * Mathf.Lerp(1f, 0.5f, hurt);
            }
        }
        twitch = Quaternion.Slerp(twitch, twitchTarget, 1f - Mathf.Exp(-twitchSpeed * dt));

        // A stutter now and then: everything jumps a few centimetres for a couple of frames
        if (!calm && time >= nextGlitch)
        {
            glitchUntil = time + Random.Range(0.05f, 0.11f);
            glitchOffset = Random.insideUnitSphere * Random.Range(0.03f, 0.08f);
            nextGlitch = time + Random.Range(1.2f, 4.5f) * Mathf.Lerp(1f, 0.45f, hurt);
        }
        Vector3 jolt = time < glitchUntil ? glitchOffset : Vector3.zero;

        head.localRotation = headRestRotation * twitch;
        head.localPosition = headRest + jolt * 1.4f + Vector3.up * (Mathf.Sin(time * 2.3f + seed + 1.1f) * 0.025f);

        // The body: a broken gyro, rolling and pitching off level, with an uneven hover
        float pitch = (Mathf.PerlinNoise(seed, time * 0.8f) - 0.5f) * 16f * amount;
        float roll = (Mathf.PerlinNoise(seed + 7.3f, time * 1.05f) - 0.5f) * 22f * amount;
        frame.localRotation = Quaternion.Euler(pitch + 6f * amount, 0f, roll);
        frame.localPosition = frameRest + jolt + Vector3.up * (Mathf.Sin(time * 2.1f + seed) * 0.035f);

        // The cables swing behind the way it moves
        Vector3 velocity = dt > 0f ? (transform.position - lastPosition) / dt : Vector3.zero;
        lastPosition = transform.position;
        float forward = Vector3.Dot(velocity, transform.forward);
        float target = Mathf.Clamp(-forward * 6f, -40f, 40f) + (Mathf.PerlinNoise(seed + 3f, time * 1.7f) - 0.5f) * 18f * amount;
        swingSpeed += ((target - swing) * 40f - swingSpeed * 6f) * dt;
        swing += swingSpeed * dt;
        dangle.localRotation = Quaternion.Euler(swing, 0f, (Mathf.PerlinNoise(seed + 9f, time * 1.3f) - 0.5f) * 20f * amount);

        // The corruption: flickering, with short blackouts and surges (never a strobe)
        float flicker = 0.7f + 0.45f * Mathf.PerlinNoise(seed + 11f, time * 5f);
        if (!calm && time >= nextBlackout)
        {
            blackoutUntil = time + Random.Range(0.06f, 0.2f);
            nextBlackout = time + Random.Range(1.5f, 5f) * Mathf.Lerp(1f, 0.5f, hurt);
        }
        if (time < blackoutUntil) flicker = 0.12f;
        Color color = telegraph ? Color.Lerp(accent, Color.white, 0.6f) : accent;
        float strength = (telegraph ? GlowStrength * 1.6f : GlowStrength) * flicker;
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
            Camera view = Camera.main;
            if (view != null && (view.transform.position - transform.position).sqrMagnitude < SparkRange * SparkRange)
            {
                Vector3 point = frame.TransformPoint(sparkPoints[Random.Range(0, sparkPoints.Length)]);
                KillSpark.SpawnSmall(point, (point - frame.position).normalized + Vector3.up * 0.5f, Color.Lerp(accent, Color.white, 0.5f), Random.Range(2, 4));
            }
        }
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
            case InfectedKind.Rusher:
                // Blades raked back along its flanks
                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    Vector3 p = Surface(sideSign * 1.1f, side * 0.4f);
                    Quaternion r = Quaternion.Euler(-65f, sideSign * 20f, sideSign * 10f);
                    metal.Box(p + r * new Vector3(0f, 0.14f * s, 0f), r, new Vector3(0.015f * s, 0.3f * s, 0.07f * s));
                    glow.Box(p + r * new Vector3(0f, 0.14f * s, 0.037f * s), r, new Vector3(0.008f, 0.26f * s, 0.006f));
                }
                break;
            case InfectedKind.Sentinel:
            {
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
                    glow.Box(p + n * 0.03f, q, Vector3.one * 0.07f * s);
                    metal.Box(p + n * 0.01f, q, new Vector3(0.1f, 0.1f, 0.03f) * s);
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
