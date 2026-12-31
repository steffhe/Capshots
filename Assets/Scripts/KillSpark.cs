using System.Collections.Generic;
using UnityEngine;

// What an ordinary kill (not a cap shot) leaves behind: the drone shorting out. A quick flash in the
// dead player's colour, a handful of tiny bright sparks spitting out and falling, a soft glow with a
// wisp of smoke (ShotEffects.Kill) and a short electric zap. Deliberately
// small and with no stars or confetti; a destroyed drone also bares its energy core for a moment (a white-hot
// ball inside a shell of its colour that swells and collapses in about a quarter second), so the cap shot burst (CapshotBurst) stays the big one. Purely cosmetic and local: every client spawns its own with the ragdoll.
public class KillSpark : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private const int SparkCount = 14;
    private const float Gravity = 9.81f;
    private const float FlashTime = 0.1f;
    private const float FlashIntensity = 3f;
    // Well under the cap shot pop (0.25): heard nearby, not across the map
    private const float ZapVolume = 0.09f;

    private Transform[] sparks;
    private Vector3[] velocities;
    private float[] lifetimes;
    private Vector3[] scales;
    private Light flash;
    private float age;

    private static AudioClip zapClip;

    // How many sparks, how bright the flash, and whether it zaps: the full kill, or a small hit
    private int sparkCount = SparkCount;
    private float flashIntensity = FlashIntensity;
    private bool zap = true;

    public static void Spawn(Vector3 position, Vector3 push, Color color, Transform parent = null)
        => SpawnFull(position, push, color, parent, false);

    // Upgrades and broken armour share the full pool. Only a destroyed drone gets the discharge.
    public static void SpawnDestruction(Vector3 position, Vector3 push, Color color, Transform parent = null)
    {
        SpawnFull(position, push, color, parent, true);
        ShotEffects.Kill(position, color, CapshotBurst.CombatEffectScale(position));
    }

    internal static KillSpark ReplayDestruction(Vector3 position, Vector3 push, Color color, Transform parent)
    {
        KillSpark spark = SpawnFull(position, push, color, parent, true);
        spark.enabled = false;
        return spark;
    }

    private static KillSpark SpawnFull(Vector3 position, Vector3 push, Color color, Transform parent, bool destruction)
    {
        KillSpark spark = parent == null ? Take(fullPool) : null;
        if (spark == null) spark = Create(false, parent == null);
        spark.transform.SetParent(parent, false);
        spark.transform.position = position;
        spark.gameObject.SetActive(true);
        spark.Build(push, color, destruction);
        return spark;
    }

    // Silent hit sparks come on every hit, so they're kept and reused: a finished one hides itself
    // (its light off, its cubes inactive) and waits here. A scene change destroys them with it.
    private static readonly Stack<KillSpark> smallPool = new Stack<KillSpark>();
    private static readonly Stack<KillSpark> fullPool = new Stack<KillSpark>();
    private const int MaxSmallIdle = 16, MaxFullIdle = 8;
    private bool pooled;
    private AudioSource source;

    private static KillSpark Take(Stack<KillSpark> pool)
    {
        KillSpark spark = null;
        while (spark == null && pool.Count > 0) spark = pool.Pop();
        return spark;
    }

    private static KillSpark Create(bool small, bool pooled)
    {
        KillSpark spark = new GameObject(small ? "Hit Spark" : "Kill Spark").AddComponent<KillSpark>();
        spark.gameObject.SetActive(false);
        spark.pooled = pooled;
        spark.zap = !small;
        spark.flashIntensity = small ? FlashIntensity * 0.35f : FlashIntensity;
        spark.EnsureParts();
        return spark;
    }

    internal static System.Collections.IEnumerator Prewarm()
    {
        ZapClip();
        while (smallPool.Count > 0 && smallPool.Peek() == null) smallPool.Pop();
        while (fullPool.Count > 0 && fullPool.Peek() == null) fullPool.Pop();
        int smallTarget = Application.isMobilePlatform ? 3 : 6;
        int fullTarget = Application.isMobilePlatform ? 1 : 5;
        for (int i = 0; i < smallTarget && smallPool.Count < smallTarget; i++)
        {
            smallPool.Push(Create(true, true));
            yield return null;
        }
        for (int i = 0; i < fullTarget && fullPool.Count < fullTarget; i++)
        {
            fullPool.Push(Create(false, true));
            yield return null;
        }
    }

    // A few sparks and a dim flash, silent: a drone taking a hit, or one sparking when badly hurt
    public static void SpawnSmall(Vector3 position, Vector3 push, Color color, int count = 5)
    {
        KillSpark spark = Take(smallPool);
        if (spark == null) spark = Create(true, true);
        spark.transform.position = position;
        spark.sparkCount = Mathf.Clamp(count, 1, SparkCount);
        spark.gameObject.SetActive(true);
        spark.Build(push, color);
    }

    private static Mesh cubeMesh;
    private static Material cubeSource;

    // A small unlit-by-shadow cube in the shared cap material, with no collider: sparks are spawned
    // on every hit, and making a primitive (then destroying its collider) costs physics work each time
    internal static Renderer NewSparkCube()
    {
        if (cubeMesh == null)
        {
            GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubeMesh = primitive.GetComponent<MeshFilter>().sharedMesh;
            cubeSource = primitive.GetComponent<Renderer>().sharedMaterial;
            DestroyImmediate(primitive);
        }
        GameObject spark = new GameObject("Spark", typeof(MeshFilter), typeof(MeshRenderer));
        spark.GetComponent<MeshFilter>().sharedMesh = cubeMesh;
        MeshRenderer renderer = spark.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = PlayerCap.SharedMaterial(cubeSource);
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return renderer;
    }

    private bool[] alive;
    private bool flashOn, arcBurst, reduced;
    // The bared core: an outer ball in the drone's colour and a white-hot one inside it
    private Transform coreOuter, coreInner;
    private float coreSize;
    private const float CoreTime = 0.26f;
    private float flashPeak;
    private static MaterialPropertyBlock block;

    private void EnsureParts()
    {
        if (flash == null)
        {
            flash = gameObject.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.range = 4f;
            flash.shadows = LightShadows.None;
            flash.enabled = false;
        }
        if (zap && source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = 40f;
            source.dopplerLevel = 0f;
        }
        if (sparks == null)
        {
            sparks = new Transform[SparkCount];
            velocities = new Vector3[SparkCount];
            lifetimes = new float[SparkCount];
            scales = new Vector3[SparkCount];
            alive = new bool[SparkCount];
        }
        if (block == null) block = new MaterialPropertyBlock();
        for (int i = 0; i < sparks.Length; i++)
        {
            if (sparks[i] != null) continue;
            Renderer created = NewSparkCube();
            created.transform.SetParent(transform, false);
            sparks[i] = created.transform;
            sparks[i].gameObject.SetActive(false);
        }
    }

    private void Build(Vector3 push, Color color, bool destruction = false)
    {
        Color bright = Color.Lerp(color, Color.white, 0.5f);
        age = 0f;

        EnsureParts();
        flash.color = bright;
        reduced = GameSettings.ReducedMotion;
        arcBurst = destruction && !reduced;
        float readability = destruction && transform.parent == null ? CapshotBurst.CombatEffectScale(transform.position) : 1f;
        flashPeak = (reduced ? flashIntensity * .35f : flashIntensity) * readability;
        flash.intensity = flashPeak;
        flash.enabled = !GameSettings.LowDetail;
        flashOn = true;
        if (zap)
        {
            source.Stop();
            source.PlayOneShot(ZapClip(), ZapVolume);
        }

        coreSize = 0f;
        if (destruction && !reduced)
        {
            if (coreOuter == null) coreOuter = CoreBall("Core", transform);
            if (coreInner == null) coreInner = CoreBall("Core Heart", coreOuter);
            Color shell = Color.Lerp(color, Color.white, .15f);
            Paint(coreOuter, shell, shell * 2.4f);
            Paint(coreInner, Color.white, new Color(1f, .97f, .9f) * 3f);
            coreInner.localScale = Vector3.one * .55f;
            coreOuter.localPosition = Vector3.zero;
            coreOuter.localScale = Vector3.zero;
            coreOuter.gameObject.SetActive(true);
            coreSize = .3f * readability;
        }
        else if (coreOuter != null) coreOuter.gameObject.SetActive(false);

        Vector3 away = push.sqrMagnitude > 0.001f ? push.normalized : Vector3.forward;
        // Spread across the incoming direction so the burst reads from the shooter's view.
        Quaternion plane = arcBurst ? Quaternion.FromToRotation(Vector3.forward, away) : Quaternion.identity;
        int visibleCount = GameSettings.CosmeticCount(reduced ? (sparkCount + 1) / 2 : sparkCount, Mathf.Min(2, sparkCount));
        visibleCount = Mathf.Max(1, Mathf.RoundToInt(visibleCount * readability));
        for (int i = 0; i < sparks.Length; i++)
        {
            alive[i] = i < visibleCount;
            if (!alive[i])
            {
                if (sparks[i] != null) sparks[i].gameObject.SetActive(false);
                continue;
            }
            if (sparks[i] == null)
            {
                Renderer created = NewSparkCube();
                created.transform.SetParent(transform, false);
                sparks[i] = created.transform;
            }
            Transform spark = sparks[i];
            spark.gameObject.SetActive(true);
            spark.localPosition = Random.insideUnitSphere * 0.15f;

            // Mostly white-hot, a few in the player's colour
            // Spend part of the full burst on a short, coloured discharge around the chassis.
            // The other sparks retain their longer ballistic tails. Small hits keep the original effect.
            bool arc = arcBurst && i % 2 == 0;
            Color c = arc ? Color.Lerp(color, Color.white, .1f) : i % 3 == 0 ? bright : new Color(1f, 0.95f, 0.8f);
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            block.SetColor(EmissionColorId, c * (reduced ? 1f : arc ? 1.4f : 3f));
            // A destroyed drone's sparks glow; small hits keep the plain material
            Renderer drawn = spark.GetComponent<Renderer>();
            drawn.sharedMaterial = destruction ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(cubeSource);
            drawn.SetPropertyBlock(block);

            // Short thin streaks, spat out all round, a little more the way the bullet went
            float size = Random.Range(0.015f, 0.03f);
            scales[i] = new Vector3(size, size, size * 3f);
            Vector3 direction = (Random.onUnitSphere + away * 0.6f + Vector3.up * 0.5f).normalized;
            velocities[i] = direction * Random.Range(2f, 5f) * (reduced ? .5f : 1f);
            lifetimes[i] = Random.Range(0.25f, 0.5f);
            if (arc)
            {
                float angle = Mathf.PI * (i / 2) * 2f / ((visibleCount + 1) / 2);
                direction = plane * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), -.18f).normalized;
                spark.localPosition = direction * .09f;
                // The discharge opens into coloured rays, leaving the centre clear for debris.
                velocities[i] = direction;
                scales[i] = new Vector3(size * .45f, size * .45f, size * 8f);
                lifetimes[i] = .22f;
            }
            spark.rotation = Quaternion.LookRotation(direction);
            scales[i] *= readability;
            spark.localScale = scales[i];
        }
    }

    private static Transform CoreBall(string name, Transform parent)
    {
        GameObject ball = SetDressing.Primitive(name, PrimitiveType.Sphere);
        ball.transform.SetParent(parent, false);
        Renderer renderer = ball.GetComponent<Renderer>();
        renderer.sharedMaterial = DroneBody.GlowMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ball.transform;
    }

    private static void Paint(Transform part, Color color, Color emission)
    {
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, color);
        block.SetColor(ColorId, color);
        block.SetColor(EmissionColorId, emission);
        renderer.SetPropertyBlock(block);
    }

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private void Update() => Advance(Time.deltaTime);

    // The clip can start partway through a death or hold on the finishing frame.
    internal void SampleReplay(float elapsed)
    {
        if (elapsed > age) Advance(elapsed - age);
    }

    private void Advance(float dt)
    {
        age += dt;

        if (flashOn)
        {
            // Flickers as it dies, like a short circuit
            float flicker = !reduced && Random.value < 0.3f ? 0.3f : 1f;
            flash.intensity = Mathf.Lerp(flashPeak, 0f, age / FlashTime) * flicker;
            if (age >= FlashTime) { flash.enabled = false; flashOn = false; }
        }

        bool anyLeft = false;
        if (coreSize > 0f && coreOuter != null)
        {
            // Swells fast, holds a beat, collapses to a point
            float t = age / CoreTime;
            if (t >= 1f) { coreOuter.gameObject.SetActive(false); coreSize = 0f; }
            else
            {
                anyLeft = true;
                float swell = Mathf.Sqrt(Mathf.Clamp01(t * 4f)) * (1f - Mathf.Pow(t, 4f));
                coreOuter.localScale = Vector3.one * (coreSize * swell);
            }
        }
        for (int i = 0; i < sparks.Length; i++)
        {
            if (!alive[i]) continue;
            Transform spark = sparks[i];

            float left = lifetimes[i] - age;
            if (left <= 0f) { spark.gameObject.SetActive(false); alive[i] = false; continue; }
            anyLeft = true;

            if (arcBurst && i % 2 == 0)
            {
                float remaining = left / lifetimes[i];
                spark.localPosition = velocities[i] * (.09f + .67f * (1f - remaining * remaining));
                spark.localScale = scales[i] * Mathf.Clamp01(remaining * 1.6f);
                continue;
            }
            spark.position += velocities[i] * dt + Vector3.down * (.5f * Gravity * dt * dt);
            velocities[i] += Vector3.down * Gravity * dt;
            if (velocities[i].sqrMagnitude > 0.01f) spark.rotation = Quaternion.LookRotation(velocities[i]);
            // Shrink as they burn out
            spark.localScale = scales[i] * Mathf.Clamp01(left / 0.15f);
        }

        if (anyLeft || flashOn || (zap && age <= ZapClip().length)) return;
        Stack<KillSpark> pool = zap ? fullPool : smallPool;
        if (pooled && pool.Count < (zap ? MaxFullIdle : MaxSmallIdle))
        {
            gameObject.SetActive(false);
            pool.Push(this);
        }
        else Destroy(gameObject);
    }

    // A short electric zap: a buzzy crackle that drops in pitch, synthesized once. NeckSparks
    // crackles with it too.
    internal static AudioClip ZapClip()
    {
        if (zapClip != null) return zapClip;
        zapClip = ProceduralAssets.Audio("Kill Zap");
        if (zapClip != null) return zapClip;

        const int rate = 44100;
        const float length = 0.3f;
        int samples = Mathf.CeilToInt(length * rate);
        float[] data = new float[samples];
        System.Random rng = new System.Random(11);
        float phase = 0f, peak = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float frequency = Mathf.Lerp(900f, 120f, Mathf.Sqrt(t / length));
            phase += 2f * Mathf.PI * frequency / rate;
            // A square-ish buzz, chopped on and off for the crackle
            float buzz = Mathf.Sign(Mathf.Sin(phase)) * 0.5f + Mathf.Sin(phase) * 0.3f;
            float chop = Mathf.Sin(2f * Mathf.PI * 47f * t) > -0.2f ? 1f : 0.2f;
            float envelope = Mathf.Exp(-t * 11f);
            float edge = Mathf.Clamp01(i / 32f) * Mathf.Clamp01((samples - i) / 512f);
            data[i] = (buzz * chop + noise * 0.35f) * envelope * edge;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }

        // Same peak level as the other synthesized sounds, so ZapVolume alone sets how loud it is
        if (peak > 0f)
        {
            float gain = 0.9f / peak;
            for (int i = 0; i < samples; i++) data[i] *= gain;
        }

        zapClip = AudioClip.Create("Kill Zap", samples, 1, rate, false);
        zapClip.SetData(data, 0);
        return zapClip;
    }
}
