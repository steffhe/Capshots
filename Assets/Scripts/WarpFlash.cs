using UnityEngine;

// A drone warping in (spawning) or out (leaving the match, or a bot making way): a column of light in the
// player's colour shoots up from the floor and fades, with a flash of light and a few sparks. Arriving,
// the column narrows as it fades; leaving, it collapses back into the floor. Made by Player (Spawned,
// Despawned) on every client; local visuals only, nothing networked. Its own object, so it outlives the
// body that made it. At most MaxLights of them light the scene at once (everyone warps in together at
// the start of a match, and extra lights are costly in the browser's forward renderer). Your own arrival
// (own) has no column, a dimmer light and rings that stay below the eyes, as the camera stands inside it;
// FeedbackUI.Respawned adds a soft glow at the screen's edges instead. The squad's deployment under a
// roof stretches the arrival out (stretch), as the arrival shot watches it.
public class WarpFlash : MonoBehaviour
{
    private void Awake() => ReplayEffectRegistry.Register(this);
    private const float Duration = 0.75f, Height = 3.2f, Radius = 0.35f;

    private BeaconPillar pillar;
    private readonly LineRenderer[] scanRings = new LineRenderer[3];
    private MaterialPropertyBlock ringBlock;
    private Light flash;
    private Color color;
    private bool arriving, own;
    private float age, stretch = 1f;
    private const int MaxLights = 2;
    private static int lights;
    private bool ownsLight;
    private static readonly System.Collections.Generic.Stack<WarpFlash> idle = new System.Collections.Generic.Stack<WarpFlash>();
    private const int MaxIdle = 12;

    private static WarpFlash Create()
    {
        WarpFlash warp = new GameObject("Warp Flash").AddComponent<WarpFlash>();
        warp.gameObject.SetActive(false);
        warp.pillar = BeaconPillar.Create(warp.transform, Vector3.zero, Height, Radius, Color.clear, 0f);
        warp.ringBlock = new MaterialPropertyBlock();
        for (int i = 0; i < warp.scanRings.Length; i++)
        {
            var go = new GameObject("Materialization ring");
            go.transform.SetParent(warp.transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = HoverVisuals.GlowMaterial();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = 24;
            line.startWidth = line.endWidth = 0.025f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            for (int j = 0; j < 24; j++)
            {
                float angle = j * Mathf.PI * 2f / 24f;
                line.SetPosition(j, new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)));
            }
            warp.scanRings[i] = line;
        }
        warp.flash = warp.gameObject.AddComponent<Light>();
        warp.flash.type = LightType.Point;
        warp.flash.range = 5f;
        warp.flash.shadows = LightShadows.None;
        warp.flash.enabled = false;
        return warp;
    }

    internal static System.Collections.IEnumerator Prewarm()
    {
        while (idle.Count > 0 && idle.Peek() == null) idle.Pop();
        int target = Application.isMobilePlatform ? 3 : 6;
        for (int i = 0; i < target && idle.Count < target; i++)
        {
            idle.Push(Create());
            yield return null;
        }
    }

    // stretch: how many times longer than usual it lasts (the squad's deployment under a roof)
    public static void Spawn(Vector3 feet, Color color, bool arriving, bool own = false, float stretch = 1f)
    {
        WarpFlash warp = null;
        FpsCounter.MarkEvent(FpsCounter.WarpEvent);
        while (warp == null && idle.Count > 0) warp = idle.Pop();
        if (warp == null) warp = Create();
        warp.age = 0f;
        warp.stretch = Mathf.Max(1f, stretch);
        warp.gameObject.name = arriving ? "Warp In" : "Warp Out";
        warp.transform.position = feet;
        warp.color = color;
        warp.arriving = arriving;
        warp.own = own;
        warp.pillar.gameObject.SetActive(!own);
        warp.pillar.SetColor(new Color(color.r, color.g, color.b, 0.8f), 2.5f);
        warp.gameObject.SetActive(true);
        warp.pillar.SetRise(arriving ? 0f : 1f);
        warp.UpdateScanRings(0f);

        if (lights < MaxLights && !GameSettings.LowDetail)
        {
            lights++;
            warp.ownsLight = true;
            warp.flash.color = color;
            warp.flash.intensity = 0f;
            warp.flash.enabled = true;
        }

        int sparks = GameSettings.ReducedMotion || own ? 3 : 7;
        KillSpark.SpawnSmall(feet + Vector3.up * (own ? 0.15f : 0.8f), Vector3.up, color, sparks);
    }

    internal static WarpFlash SpawnReplay(Vector3 feet, Color color)
    {
        WarpFlash warp = Create();
        warp.transform.position = feet;
        warp.color = color;
        warp.arriving = true;
        warp.pillar.SetColor(new Color(color.r, color.g, color.b, .8f), 2.5f);
        warp.gameObject.SetActive(true);
        warp.pillar.SetRise(0f);
        warp.pillar.enabled = false;
        warp.enabled = false;
        return warp;
    }

    internal bool SampleReplay(float elapsed)
    {
        age = Mathf.Max(0f, elapsed);
        SampleVisual();
        if (pillar != null) pillar.Sample(age);
        return age >= Duration;
    }

    private void Update()
    {
        age += Time.deltaTime / stretch;
        SampleVisual();
        if (age >= Duration)
        {
            gameObject.SetActive(false);
            if (idle.Count < MaxIdle) idle.Push(this);
            else Destroy(gameObject);
        }
    }

    private void SampleVisual()
    {
        float t = Mathf.Clamp01(age / Duration);
        if (pillar != null)
        {
            // Arriving: up in the first fifth, then thinning out. Leaving: down into the floor.
            float rise = arriving ? Mathf.Min(1f, t / 0.2f) * (1f - 0.7f * Mathf.SmoothStep(0.2f, 1f, t)) : 1f - Mathf.SmoothStep(0f, 1f, t);
            pillar.SetRise(Mathf.Max(0.001f, rise));
            float fade = 1f - Mathf.SmoothStep(0.35f, 1f, t);
            pillar.SetColor(new Color(color.r, color.g, color.b, 0.8f * fade), 2.5f * fade);
        }
        UpdateScanRings(t);
        if (flash != null) flash.intensity = (own ? 1.2f : 3f) * Mathf.Sin(Mathf.PI * Mathf.Min(1f, t / 0.5f));
    }

    private void UpdateScanRings(float t)
    {
        bool still = GameSettings.ReducedMotion;
        int visibleRings = GameSettings.CosmeticCount(scanRings.Length);
        for (int i = 0; i < scanRings.Length; i++)
        {
            LineRenderer ring = scanRings[i];
            float progress = Mathf.Clamp01((t - i * 0.09f) / 0.78f);
            bool show = !still && i < visibleRings && t >= i * 0.09f && progress < 1f;
            ring.enabled = show;
            if (!show) continue;
            float travel = arriving ? progress : 1f - progress;
            float radius = Mathf.Lerp(0.85f, own ? 0.6f : 0.37f, travel);
            ring.transform.localPosition = Vector3.up * (0.06f + travel * (own ? 0.8f : 1.7f));
            ring.transform.localScale = new Vector3(radius, 1f, radius);
            Color tint = new Color(color.r, color.g, color.b, Mathf.Sin(progress * Mathf.PI) * 0.8f);
            ring.startColor = ring.endColor = tint;
            ringBlock.SetColor("_BaseColor", tint);
            ringBlock.SetColor("_Color", tint);
            ringBlock.SetColor("_EmissionColor", tint * 1.3f);
            ring.SetPropertyBlock(ringBlock);
        }
    }

    private void OnDisable()
    {
        if (flash != null) flash.enabled = false;
        if (ownsLight) { lights = Mathf.Max(0, lights - 1); ownsLight = false; }
    }

    private void OnDestroy() { ReplayEffectRegistry.Unregister(this); OnDisable(); }
}
