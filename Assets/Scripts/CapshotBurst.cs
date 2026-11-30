using UnityEngine;

// The headshot kill effect: a metallic pop and energy chirp, an expanding ring, and logo stars.
// Each client plays this at the ragdoll's head, including in replays. The flying cap shares the
// ring's material for its trail.
public class CapshotBurst : MonoBehaviour
{
    private const int ConfettiCount = 18;
    private const int StarCount = 5;
    private const float Gravity = 9.81f;
    private const float FlashTime = 0.09f;
    private const float FlashIntensity = 3.2f;
    private const float RingTime = 0.28f;

    // The yellow of the sparkle in the logo
    private static readonly Color StarColor = new Color(1f, 0.82f, 0.31f);

    // Measured (A-weighted) against the other synthesized sounds: twice the level it started at, so
    // about as loud as a sniper shot. A cap shot should be heard across the map.
    private const float PopVolume = 0.25f;

    private Transform[] pieces;
    private Vector3[] velocities;
    private Vector3[] spins;
    private float[] lifetimes;
    private Vector3[] scales;
    private float[] drags;
    private float[] gravityScales;
    private bool[] isStar;
    private Light flash;
    private LineRenderer ring;
    private float age;
    // Height of the floor under the burst: pieces settle on it instead of sinking through
    private float groundY = float.NegativeInfinity;

    // Idle live bursts belong to their scene. Replay/preview bursts belong to their view.
    private static readonly System.Collections.Generic.Stack<CapshotBurst> idle = new System.Collections.Generic.Stack<CapshotBurst>();
    private const int MaxIdle = 8;
    private Renderer[] renderers;
    private MaterialPropertyBlock block;
    private AudioSource source;
    private bool reusable;
    private static Mesh starMesh;
    private static AudioClip popClip;
    private static Material energyMaterial;

    public static CapshotBurst Spawn(Vector3 position, Vector3 push, Color capColor, Transform parent = null)
    {
        CapshotBurst burst = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        CombatFrameCapture.Burst();
#endif
        while (parent == null && idle.Count > 0 && burst == null) burst = idle.Pop();
        if (burst == null) burst = new GameObject("Capshot Burst").AddComponent<CapshotBurst>();
        burst.reusable = parent == null;
        burst.transform.SetParent(parent, false);
        burst.transform.position = position;
        burst.gameObject.SetActive(true);
        burst.Build(push, capColor);
        return burst;
    }

    private void Build(Vector3 push, Color capColor)
    {
        // Flash of light in the cap's colour, brightest at the start
        age = 0f;
        groundY = float.NegativeInfinity;
        if (flash == null) flash = gameObject.AddComponent<Light>();
        flash.enabled = true;
        flash.type = LightType.Point;
        flash.color = Color.Lerp(capColor, Color.white, 0.4f);
        flash.range = 4f;
        flash.intensity = FlashIntensity;
        flash.shadows = LightShadows.None;

        Quaternion impactPlane = Quaternion.LookRotation(push,
            Mathf.Abs(push.y) > 0.98f ? Vector3.forward : Vector3.up);
        if (ring == null) BuildRing();
        if (ring != null)
        {
            ring.transform.rotation = impactPlane;
            UpdateRing();
        }
        PlayPop();

        // The nearest surface below that isn't moving: the ragdoll, its head and players have Rigidbodies
        float nearest = float.PositiveInfinity;
        foreach (RaycastHit hit in Physics.RaycastAll(transform.position + Vector3.up * 0.5f, Vector3.down, 20f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.rigidbody != null || hit.distance >= nearest) continue;
            nearest = hit.distance;
            groundY = hit.point.y;
        }

        Color dark = Color.Lerp(capColor, Color.black, 0.35f);

        // Sprays mostly upwards, leaning the way the bullet was going
        Vector3 mainDirection = (Vector3.up * 1.5f + push).normalized;
        float starOffset = Random.Range(0f, 2f * Mathf.PI);

        int count = ConfettiCount + StarCount;
        if (pieces == null)
        {
            pieces = new Transform[count];
            velocities = new Vector3[count];
            spins = new Vector3[count];
            lifetimes = new float[count];
            scales = new Vector3[count];
            drags = new float[count];
            gravityScales = new float[count];
            isStar = new bool[count];
            renderers = new Renderer[count];
            block = new MaterialPropertyBlock();
        }

        for (int i = 0; i < count; i++)
        {
            bool star = i >= ConfettiCount;
            isStar[i] = star;

            if (pieces[i] == null)
            {
                GameObject obj;
                if (star)
                {
                    obj = new GameObject("Logo Star", typeof(MeshFilter), typeof(MeshRenderer));
                    obj.GetComponent<MeshFilter>().sharedMesh = StarMesh();
                }
                else
                {
                    obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    DestroyImmediate(obj.GetComponent<Collider>());
                    obj.name = "Confetti";
                }
                obj.transform.SetParent(transform, false);
                pieces[i] = obj.transform;
                renderers[i] = obj.GetComponent<Renderer>();
                renderers[i].sharedMaterial = star ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderers[i].sharedMaterial);
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Transform piece = pieces[i];
            piece.gameObject.SetActive(true);
            piece.localPosition = Random.insideUnitSphere * 0.1f;
            Renderer renderer = renderers[i];
            Color color = star ? StarColor : (i % 3 == 0 ? capColor : i % 3 == 1 ? dark : Color.white);
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            block.SetColor("_EmissionColor", star ? StarColor * 1.3f : Color.black);
            renderer.SetPropertyBlock(block);

            if (star)
            {
                // Fan out in the impact plane so a shooter sees the logo shape clearly.
                float size = i == ConfettiCount ? 0.88f : Random.Range(0.57f, 0.72f);
                scales[i] = Vector3.one * size;
                float angle = starOffset + (i - ConfettiCount) * (2f * Mathf.PI / StarCount);
                Vector3 outward = impactPlane * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                piece.position = transform.position + outward * 0.34f;
                piece.rotation = impactPlane * Quaternion.Euler(0f, 0f, Random.Range(-18f, 18f));
                velocities[i] = outward * Random.Range(3.5f, 4.8f) + Vector3.up * 1.3f + push;
                spins[i] = Vector3.forward * Random.Range(-125f, 125f);
                lifetimes[i] = Random.Range(0.46f, 0.64f);
                drags[i] = 2.2f;
                gravityScales[i] = 0.3f;
            }
            else
            {
                // Thin flakes of a few centimetres, sprayed in a cone around the main direction
                scales[i] = new Vector3(Random.Range(0.06f, 0.11f), Random.Range(0.1f, 0.18f), 0.008f);
                piece.localRotation = Random.rotation;
                Vector3 direction = (mainDirection + Random.insideUnitSphere * 0.9f).normalized;
                velocities[i] = direction * Random.Range(4f, 9f);
                spins[i] = Random.insideUnitSphere * 720f;
                lifetimes[i] = Random.Range(0.4f, 0.75f);
                drags[i] = 2.5f;
                gravityScales[i] = 1f;
            }

            piece.localScale = scales[i];
        }
    }

    private static Material EnergyMaterial()
    {
        if (energyMaterial == null)
        {
            Shader shader = Resources.Load<Shader>("CapshotEnergy");
            if (shader != null) energyMaterial = new Material(shader) { name = "Capshot Energy" };
        }
        return energyMaterial;
    }

    private void BuildRing()
    {
        Material material = EnergyMaterial();
        if (material == null) return;
        GameObject part = new GameObject("Capshot Shock Ring");
        part.transform.SetParent(transform, false);
        ring = part.AddComponent<LineRenderer>();
        ring.sharedMaterial = material;
        ring.useWorldSpace = false;
        ring.loop = true;
        ring.alignment = LineAlignment.TransformZ;
        ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ring.receiveShadows = false;

        const int samples = 48;
        ring.positionCount = samples;
        for (int i = 0; i < samples; i++)
        {
            float angle = i * (2f * Mathf.PI / samples);
            ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
        }
    }

    private void UpdateRing()
    {
        float t = Mathf.Clamp01(age / RingTime);
        ring.enabled = t < 1f;
        ring.transform.localScale = Vector3.one * Mathf.Lerp(0.35f, 1.65f, 1f - (1f - t) * (1f - t));
        ring.startWidth = ring.endWidth = Mathf.Lerp(0.075f, 0.015f, t);
        Color tint = Color.Lerp(StarColor, Color.white, 0.25f * (1f - t));
        tint.a = 0.85f * (1f - t) * (1f - t);
        ring.startColor = ring.endColor = tint;
    }

    internal static TrailRenderer AttachTrail(PlayerCap cap, Color capColor)
    {
        Material material = EnergyMaterial();
        if (material == null || cap == null) return null;
        GameObject anchor = new GameObject("Capshot Trail");
        anchor.layer = cap.gameObject.layer;
        anchor.transform.SetParent(cap.transform, false);
        anchor.transform.localPosition = cap.TrailAnchor;
        TrailRenderer trail = anchor.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.emitting = true;
        trail.time = 0.2f;
        trail.minVertexDistance = 0.04f;
        trail.startWidth = 0.095f;
        trail.endWidth = 0.012f;
        Color tint = Color.Lerp(capColor, StarColor, 0.6f);
        tint.a = 0.58f;
        trail.startColor = tint;
        tint.a = 0f;
        trail.endColor = tint;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        return trail;
    }

    private void PlayPop()
    {
        if (source == null) source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f; // heard from where the head was
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 2f;
        source.maxDistance = 80f;
        source.dopplerLevel = 0f;
        source.PlayOneShot(PopClip(), PopVolume);
    }

    private void Update() => Step(Time.deltaTime);

    internal void Step(float dt)
    {
        age += dt;
        if (ring != null && ring.enabled) UpdateRing();

        if (flash.enabled)
        {
            flash.intensity = Mathf.Lerp(FlashIntensity, 0f, age / FlashTime);
            if (age >= FlashTime) flash.enabled = false;
        }

        bool anyLeft = false;
        for (int i = 0; i < pieces.Length; i++)
        {
            Transform piece = pieces[i];
            if (!piece.gameObject.activeSelf) continue;

            float left = lifetimes[i] - age;
            if (left <= 0f) { piece.gameObject.SetActive(false); continue; }
            anyLeft = true;

            if (velocities[i] != Vector3.zero)
            {
                // Falls, slowed by the air like paper, and tumbles
                velocities[i] = velocities[i] * Mathf.Exp(-drags[i] * dt) + Vector3.down * (Gravity * gravityScales[i] * dt);
                Vector3 position = piece.position + velocities[i] * dt;
                piece.Rotate(spins[i] * dt, Space.Self);

                // Landed: lie flat on the floor and stay put
                if (position.y <= groundY + 0.005f && velocities[i].y < 0f)
                {
                    position.y = groundY + 0.005f;
                    velocities[i] = Vector3.zero;
                    piece.rotation = Quaternion.Euler(90f, spins[i].z, 0f);
                }
                piece.position = position;
            }

            // Stars twinkle by pulsing in size; everything shrinks away over its last moments
            float scale = isStar[i] ? 1f + 0.2f * Mathf.Sin(age * 18f + i) : 1f;
            if (left < 0.3f) scale *= left / 0.3f;
            piece.localScale = scales[i] * scale;
        }

        // Stay until the pop has finished playing too
        if (anyLeft || age <= PopClip().length) return;
        if (reusable && idle.Count < MaxIdle)
        {
            gameObject.SetActive(false);
            idle.Push(this);
        }
        else Destroy(gameObject);
    }

    // A flat four-pointed star in the XY plane, one unit across, drawn from both sides.
    // The sides curve inwards between the points, like the sparkle in the logo.
    internal static Mesh StarMesh()
    {
        if (starMesh != null) return starMesh;

        const int pointsPerEdge = 6;
        const float waist = 0.1f; // how far in the sides curve, as a fraction of the size
        int rim = 4 * pointsPerEdge;
        Vector3[] outline = new Vector3[rim];
        for (int p = 0; p < 4; p++)
        {
            float a0 = p * Mathf.PI * 0.5f, a1 = a0 + Mathf.PI * 0.5f;
            Vector3 tip0 = new Vector3(Mathf.Cos(a0), Mathf.Sin(a0)) * 0.5f;
            Vector3 tip1 = new Vector3(Mathf.Cos(a1), Mathf.Sin(a1)) * 0.5f;
            for (int k = 0; k < pointsPerEdge; k++)
            {
                float t = (float)k / pointsPerEdge;
                // A curve from one tip to the next that bends in towards the centre
                Vector3 straight = Vector3.Lerp(tip0, tip1, t);
                float pull = Mathf.Sin(t * Mathf.PI); // 0 at the tips, 1 halfway
                Vector3 inward = Vector3.Lerp(straight, straight.normalized * waist, pull);
                outline[p * pointsPerEdge + k] = k == 0 ? tip0 : inward;
            }
        }

        // Front: centre + rim, normals towards -Z (Unity's camera-facing side for an unrotated quad);
        // back: the same vertices again with flipped normals and winding
        Vector3[] vertices = new Vector3[(rim + 1) * 2];
        Vector3[] normals = new Vector3[vertices.Length];
        int[] triangles = new int[rim * 6];
        for (int side = 0; side < 2; side++)
        {
            int start = side * (rim + 1);
            Vector3 normal = side == 0 ? Vector3.back : Vector3.forward;
            vertices[start] = Vector3.zero;
            normals[start] = normal;
            for (int k = 0; k < rim; k++)
            {
                vertices[start + 1 + k] = outline[k];
                normals[start + 1 + k] = normal;
            }
            for (int k = 0; k < rim; k++)
            {
                int a = start + 1 + k, b = start + 1 + (k + 1) % rim;
                int t = side * rim * 3 + k * 3;
                triangles[t] = start;
                triangles[t + 1] = side == 0 ? b : a;
                triangles[t + 2] = side == 0 ? a : b;
            }
        }

        starMesh = new Mesh { name = "Sparkle Star" };
        starMesh.vertices = vertices;
        starMesh.normals = normals;
        starMesh.triangles = triangles;
        starMesh.RecalculateBounds();
        return starMesh;
    }

    // A short metallic strike followed by a rising energy sweep. The delay leaves room for
    // the initial impact to cut through the weapon sound.
    private static AudioClip PopClip()
    {
        if (popClip != null) return popClip;

        const int rate = 44100;
        const int samples = (int)(0.38f * rate);
        float[] data = new float[samples];
        System.Random rng = new System.Random(5);
        float energyPhase = 0f, peak = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float metal = Mathf.Sin(2f * Mathf.PI * 1160f * t) * Mathf.Exp(-t * 52f)
                + 0.45f * Mathf.Sin(2f * Mathf.PI * 2840f * t) * Mathf.Exp(-t * 85f)
                + 0.24f * Mathf.Sin(2f * Mathf.PI * 4660f * t) * Mathf.Exp(-t * 112f);
            float pop = 0.52f * metal + 0.3f * noise * Mathf.Exp(-t * 180f)
                + 0.38f * Mathf.Sin(2f * Mathf.PI * 310f * t) * Mathf.Exp(-t * 70f);

            float sincePop = Mathf.Max(0f, t - 0.044f);
            float frequency = 690f + 970f * (1f - Mathf.Exp(-sincePop * 15f));
            energyPhase += 2f * Mathf.PI * frequency / rate;
            float envelope = Mathf.Clamp01(sincePop / 0.018f) * Mathf.Exp(-sincePop * 12f);
            float energy = (Mathf.Sin(energyPhase) + 0.27f * Mathf.Sin(2f * energyPhase)) * envelope * 0.58f;
            float edge = Mathf.Clamp01(i / 16f) * Mathf.Clamp01((samples - i) / 1024f);
            data[i] = (float)System.Math.Tanh(pop + energy) * edge;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }

        // Same peak level as the other synthesized sounds, so PopVolume alone sets how loud it is
        if (peak > 0f)
        {
            float gain = 0.9f / peak;
            for (int i = 0; i < samples; i++) data[i] *= gain;
        }

        popClip = AudioClip.Create("Capshot Pop", samples, 1, rate, false);
        popClip.SetData(data, 0);
        return popClip;
    }
}
