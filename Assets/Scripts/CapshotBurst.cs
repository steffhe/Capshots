using UnityEngine;

// The burst on a headshot kill: a quick flash, a "pop" with the Capshot bell motif ringing after it, a spray of confetti in
// the cap's colours and a few yellow four-pointed stars like the sparkle in the logo, flung up and along
// the bullet's path. Timed in beats: the flash first, then a big four-point star in the cap's colour that
// bursts open and is gone by about 0.2 s (the impact shape), the stars and confetti, and from 0.3 s a few
// small sparkles that twinkle out by 0.7 s. Each piece is a small mesh moved by this script rather than a ParticleSystem, so it
// can use the same lit material as the caps (a particle shader might be left out of builds).
// Purely cosmetic and local: every client spawns its own burst together with the ragdoll.
public class CapshotBurst : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private const int ConfettiCount = 40;
    private const int StarCount = 10;
    // The late small sparkles, then one impact star (the last piece)
    private const int LateStarCount = 6;
    private const int PieceCount = ConfettiCount + StarCount + LateStarCount + 1;
    private const float Gravity = 9.81f;
    private const float FlashTime = 0.12f;
    private const float FlashIntensity = 6f;
    private float peak;

    internal static float CombatEffectScale(Vector3 at)
    {
        // Your own death: the death camera starts at your eyes, right in the burst, so it is drawn smaller
        // there (the burst can come a moment before the death camera, so a dead player's eyes count too)
        Transform deathView = DeathCam.View;
        if (deathView == null && Player.Local != null && Player.Local.IsDead && Player.Local.normalCam != null)
            deathView = Player.Local.normalCam.transform;
        if (deathView != null)
            return Mathf.Lerp(.45f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 4.5f, Vector3.Distance(deathView.position, at))));
        if (Manager.Instance == null || !Manager.Instance.IsCoop || Player.Local == null) return 1f;
        Camera view = Player.Local.normalCam;
        if (view == null || !view.isActiveAndEnabled) return 1f;
        return Mathf.Lerp(.42f, 1f, Mathf.SmoothStep(0f, 1f,
            Mathf.InverseLerp(1.5f, 6f, Vector3.Distance(view.transform.position, at))));
    }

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
    private float[] delays;
    private Light flash;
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

    public static void Spawn(Vector3 position, Vector3 push, Color capColor, Transform parent = null)
    {
        CapshotBurst burst = null;
        FpsCounter.MarkEvent(FpsCounter.CapshotEvent);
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
        flash.range = 7f;
        float readability = reusable ? CombatEffectScale(transform.position) : 1f;
        peak = FlashIntensity * readability;
        flash.intensity = peak;
        flash.shadows = LightShadows.None;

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

        EnsureParts();
        int confetti = Mathf.RoundToInt(GameSettings.CosmeticCount(ConfettiCount, 12) * readability);
        // Only thin secondary confetti at distance, never the ten stars or the flash/pop.
        if (Browser.IsBrowser && BrowserGraphics.EffectiveParticles < 2 && reusable)
        {
            Camera camera = Manager.ViewCamera;
            if (camera != null && (camera.transform.position - transform.position).sqrMagnitude > 35f * 35f)
                confetti = Mathf.Max(8, confetti / 2);
        }
        for (int i = 0; i < pieces.Length; i++)
        {
            bool star = isStar[i];
            bool late = i >= ConfettiCount + StarCount && i < PieceCount - 1, impact = i == PieceCount - 1;
            Transform piece = pieces[i];
            delays[i] = 0f;
            // Keep every star, flash, pop and the flying cap; only thin out background confetti.
            if (!star && i >= confetti) { piece.gameObject.SetActive(false); continue; }
            // The late sparkles thin out with the particle setting (all six on High, three on Low)
            if (late && i - ConfettiCount - StarCount >= Mathf.CeilToInt(LateStarCount * GameSettings.CosmeticDensity)) { piece.gameObject.SetActive(false); continue; }
            piece.gameObject.SetActive(true);
            piece.localPosition = Random.insideUnitSphere * 0.1f;
            Renderer renderer = renderers[i];
            Color color = impact ? Color.Lerp(capColor, Color.white, 0.3f) : star ? StarColor : (i % 3 == 0 ? capColor : i % 3 == 1 ? dark : Color.white);
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            block.SetColor("_EmissionColor", star ? color * (impact ? 2.2f : 1.8f) : Color.black);
            renderer.SetPropertyBlock(block);

            if (impact)
            {
                // Faces the camera in Step; grows open and is gone fast
                float size = 1.5f;
                scales[i] = new Vector3(size, size, size);
                piece.localPosition = Vector3.zero;
                velocities[i] = Vector3.zero;
                spins[i] = Vector3.zero;
                delays[i] = 0.03f;
                lifetimes[i] = 0.2f;
            }
            else if (late)
            {
                // Small sparkles that pop in round the hit after the main burst and twinkle out
                float size = Random.Range(0.13f, 0.21f);
                scales[i] = new Vector3(size, size, size);
                piece.localPosition = Random.insideUnitSphere * 0.7f + Vector3.up * 0.25f;
                piece.localRotation = Quaternion.Euler(Random.Range(-30f, 30f), Random.Range(0f, 360f), 0f);
                velocities[i] = Random.insideUnitSphere * 1.2f + Vector3.up * 0.8f + push * 0.3f;
                spins[i] = new Vector3(0f, 0f, Random.Range(120f, 240f) * (Random.value < 0.5f ? -1f : 1f));
                delays[i] = Random.Range(0.28f, 0.38f);
                lifetimes[i] = Random.Range(0.6f, 0.72f);
                drags[i] = 3f;
                gravityScales[i] = 0.1f;
            }
            else if (star)
            {
                // Stars fan out around the hit, leaving the middle clear for the flying cap.
                float size = Random.Range(0.36f, 0.52f);
                scales[i] = new Vector3(size, size, size);
                piece.localRotation = Quaternion.Euler(Random.Range(-30f, 30f), Random.Range(0f, 360f), 0f);
                float angle = starOffset + (i - ConfettiCount) * (2f * Mathf.PI / StarCount);
                Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                velocities[i] = outward * Random.Range(3f, 5f) + Vector3.up * Random.Range(2f, 4f) + push;
                spins[i] = new Vector3(Random.Range(-40f, 40f), Random.Range(-40f, 40f), Random.Range(180f, 360f) * (Random.value < 0.5f ? -1f : 1f));
                lifetimes[i] = Random.Range(0.65f, 1f);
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

            scales[i] *= readability;
            lifetimes[i] *= Mathf.Lerp(.55f, 1f, readability);
            piece.localScale = scales[i];
        }
    }

    private void EnsureParts()
    {
        if (flash == null) flash = gameObject.AddComponent<Light>();
        if (source == null) source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        int count = PieceCount;
        if (pieces == null || pieces.Length != count)
        {
            pieces = new Transform[count];
            velocities = new Vector3[count];
            spins = new Vector3[count];
            lifetimes = new float[count];
            scales = new Vector3[count];
            drags = new float[count];
            gravityScales = new float[count];
            isStar = new bool[count];
            delays = new float[count];
            renderers = new Renderer[count];
            block = new MaterialPropertyBlock();
        }

        for (int i = 0; i < count; i++)
        {
            bool star = i >= ConfettiCount;
            isStar[i] = star;

            if (pieces[i] == null)
            {
                GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(obj.GetComponent<Collider>());
                obj.name = i == count - 1 ? "Impact Star" : star ? "Sparkle" : "Confetti";
                obj.transform.SetParent(transform, false);
                if (star) obj.GetComponent<MeshFilter>().sharedMesh = StarMesh();
                pieces[i] = obj.transform;
                renderers[i] = obj.GetComponent<Renderer>();
                renderers[i].sharedMaterial = star ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderers[i].sharedMaterial);
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            pieces[i].gameObject.SetActive(false);
        }
    }

    internal static System.Collections.IEnumerator PrewarmPool()
    {
        while (idle.Count > 0 && idle.Peek() == null) idle.Pop();
        int target = Application.isMobilePlatform ? 1 : 3;
        for (int i = 0; i < target && idle.Count < target; i++)
        {
            CapshotBurst burst = new GameObject("Capshot Burst").AddComponent<CapshotBurst>();
            burst.gameObject.SetActive(false);
            burst.reusable = true;
            burst.EnsureParts();
            burst.flash.enabled = false;
            idle.Push(burst);
            yield return null;
        }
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
        // A little quieter or louder each time, but never retuned: a pitch shift puts the motif out of tune
        // with the killer's confirmation and the music
        source.pitch = 1f;
        source.PlayOneShot(PopClip(), PopVolume * Random.Range(0.9f, 1f));
    }

    private void Update() => Step(Time.deltaTime);

    internal void Step(float dt)
    {
        age += dt;

        if (flash.enabled)
        {
            flash.intensity = Mathf.Lerp(peak, 0f, age / FlashTime);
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
            // Not out yet
            if (age < delays[i]) { piece.localScale = Vector3.zero; continue; }
            if (i == pieces.Length - 1)
            {
                // The impact star: bursts open, turned a little, facing the camera, then shrinks away
                float t = (age - delays[i]) / Mathf.Max(0.01f, lifetimes[i] - delays[i]);
                Camera view = Manager.ViewCamera != null ? Manager.ViewCamera : Camera.main;
                if (view != null) piece.rotation = Quaternion.LookRotation(piece.position - view.transform.position) * Quaternion.Euler(0f, 0f, 20f * t);
                piece.localScale = scales[i] * (Mathf.Sqrt(Mathf.Clamp01(t * 2.5f)) * (1f - t * t * t));
                continue;
            }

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

    // The logo's four-point sparkle as an outline in the XY plane, one unit across: the sides curve
    // inwards between the points. Shared by the in-world star mesh and the HUD sprite
    // (UITheme.Sparkle), so both are the same shape.
    internal static Vector2[] StarOutline(int pointsPerEdge = 6)
    {
        const float waist = 0.1f; // how far in the sides curve, as a fraction of the size
        Vector2[] outline = new Vector2[4 * pointsPerEdge];
        for (int p = 0; p < 4; p++)
        {
            float a0 = p * Mathf.PI * 0.5f, a1 = a0 + Mathf.PI * 0.5f;
            Vector2 tip0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * 0.5f;
            Vector2 tip1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * 0.5f;
            for (int k = 0; k < pointsPerEdge; k++)
            {
                float t = (float)k / pointsPerEdge;
                // A curve from one tip to the next that bends in towards the centre
                Vector2 straight = Vector2.Lerp(tip0, tip1, t);
                float pull = Mathf.Sin(t * Mathf.PI); // 0 at the tips, 1 halfway
                Vector2 inward = Vector2.Lerp(straight, straight.normalized * waist, pull);
                outline[p * pointsPerEdge + k] = k == 0 ? tip0 : inward;
            }
        }
        return outline;
    }

    // A flat four-pointed star in the XY plane, one unit across, drawn from both sides.
    internal static Mesh StarMesh()
    {
        if (starMesh != null) return starMesh;
        starMesh = ProceduralAssets.Mesh("CapshotStar");
        if (starMesh != null) return starMesh;

        Vector2[] outline = StarOutline();
        int rim = outline.Length;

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

    // A cork-like pop (a fast downward pitch sweep with a click) followed by the Capshot motif on bells,
    // synthesized once so no audio file is needed
    internal static void Prewarm()
    {
        StarMesh();
        PopClip();
    }

    internal static AudioClip PopClip()
    {
        if (popClip != null) return popClip;
        popClip = ProceduralAssets.Audio("Capshot Pop");
        if (popClip != null) return popClip;

        // The signature: the pop, then the Capshot motif (a quick rising E-G-C bell figure, shared with the
        // killer's own Capshot confirmation in FeedbackUI) ringing out over a shimmering high C
        const int rate = 44100;
        int samples = Mathf.CeilToInt(0.95f * rate);
        float[] data = new float[samples];
        System.Random rng = new System.Random(5);
        float phase = 0f, noiseFilter = 0f, peak = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            float noise = (float)rng.NextDouble() * 2f - 1f;

            float frequency = 250f + 650f * Mathf.Exp(-t * 60f);
            phase += 2f * Mathf.PI * frequency / rate;
            float body = Mathf.Sin(phase) * Mathf.Exp(-t * 28f);

            noiseFilter += (noise - noiseFilter) * 0.6f;
            float click = noiseFilter * Mathf.Exp(-t * 220f) * 0.8f;

            float motif = 0f;
            for (int n = 0; n < MotifNotes.Length; n++) motif += Bell(t - 0.035f - n * 0.045f, MotifNotes[n], n == MotifNotes.Length - 1 ? 5f : 14f);
            float sinceTing = Mathf.Max(0f, t - 0.13f);
            float shimmer = t > 0.13f
                ? Mathf.Sin(2f * Mathf.PI * 4186.01f * t) * (0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 11f * t)) * Mathf.Exp(-sinceTing * 6f) * Mathf.Clamp01(sinceTing / 0.02f) * 0.12f
                : 0f;

            float edge = Mathf.Clamp01(i / 16f) * Mathf.Clamp01((samples - i) / 1024f);
            data[i] = (float)System.Math.Tanh(body + click + motif * 0.42f + shimmer) * edge;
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

    // The Capshot motif: E6, G6, C7
    internal static readonly float[] MotifNotes = { 1318.51f, 1567.98f, 2093f };

    // A struck bell, tuned like a celesta: the note with softer octave overtones that fade faster. Only
    // octaves, so notes rung together stay consonant (an inharmonic partial lands between scale notes)
    internal static float Bell(float t, float frequency, float decay)
    {
        if (t <= 0f) return 0f;
        float attack = Mathf.Min(1f, t / 0.002f);
        return attack * (Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * decay)
            + 0.3f * Mathf.Sin(2f * Mathf.PI * frequency * 2f * t) * Mathf.Exp(-t * decay * 2f)
            + 0.12f * Mathf.Sin(2f * Mathf.PI * frequency * 4f * t) * Mathf.Exp(-t * decay * 3.5f));
    }
}
