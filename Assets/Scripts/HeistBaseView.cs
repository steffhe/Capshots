using UnityEngine;

// Persistent local capture-zone visuals. A base remains visible even when its cap is stolen.
public sealed class HeistBaseView : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private LineRenderer outer, inner, pulseRing;
    private readonly LineRenderer[] segments = new LineRenderer[12];
    private SpriteRenderer emblem;
    private LineRenderer statusDiamond;
    private float pulseAt = -10f;
    private bool replay;
    private float replayTime;
    private int shownScore = -1;
    private BeaconPillar beacon;
    private Color shownColor;
    private bool shownHome, initialized;
    private static Material material;
    public static HeistBaseView Create(Transform parent, Vector3 floor, Color color)
    {
        var root = new GameObject("Cap Heist base");
        root.transform.SetParent(parent, true);
        root.transform.position = floor;
        var view = root.AddComponent<HeistBaseView>();
        view.outer = view.Ring("Capture boundary", CapObjectiveRules.CaptureRadius, .095f, .04f);
        view.inner = view.Ring("Base inner ring", CapObjectiveRules.CaptureRadius - .35f, .04f, .05f);
        view.beacon = BeaconPillar.Create(root.transform, Vector3.up * .04f, 3.6f, .2f, color, .55f);
        view.BuildDetails(color);
        view.Show(color, true, 0);
        return view;
    }
    private LineRenderer Ring(string name, float radius, float width, float height)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(transform, false);
        var line = obj.AddComponent<LineRenderer>();
        if (material == null) material = new Material(HoverVisuals.GlowMaterial()) { name = "Heist base ring" };
        line.sharedMaterial = material;
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = 64;
        line.startWidth = line.endWidth = width;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        for (int i = 0; i < 64; i++)
        {
            float a = i * Mathf.PI * 2f / 64f;
            line.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, height, Mathf.Sin(a) * radius));
        }
        return line;
    }
    public void Show(Color color, bool home, int score)
    {
        if (initialized && (score > shownScore || shownHome != home)) Pulse();
        shownScore = score;
        if (initialized && shownColor == color && shownHome == home) return;
        initialized = true; shownColor = color; shownHome = home;
        Tint(outer, color, home ? 1.5f : .55f);
        Tint(inner, color, home?.75f:.25f);
        beacon.SetColor(color, home?.55f:.18f);
        for (int i = 0; i < segments.Length; i++) Tint(segments[i], color, home ? 1.8f : .35f);
        if (emblem != null) emblem.color = new Color(color.r, color.g, color.b, home?.9f:.3f);
        if (statusDiamond != null)
        {
            Tint(statusDiamond, color, home ? 1.3f : .25f);
            statusDiamond.transform.localScale = Vector3.one * (home ? 1f : .7f);
        }
    }

    private void BuildDetails(Color color)
    {
        float radius = CapObjectiveRules.CaptureRadius - .16f;
        for (int i = 0; i < segments.Length; i++)
        {
            var line = Ring("Illuminated pad segment", radius, .18f, .065f);
            line.loop = false; line.positionCount = 5;
            for (int k = 0; k < 5; k++)
            {
                float a = (i + (k / 4f) * .64f) * Mathf.PI * 2f / segments.Length;
                line.SetPosition(k, new Vector3(Mathf.Cos(a) * radius, .065f, Mathf.Sin(a) * radius));
            }
            segments[i] = line;
        }
        statusDiamond = Ring("Base status diamond", .70f, .065f, .10f);
        statusDiamond.positionCount = 4;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * .5f;
            statusDiamond.SetPosition(i, new Vector3(Mathf.Cos(a) * .70f, .10f, Mathf.Sin(a) * .70f));
        }
        pulseRing = Ring("Capture pulse", 1f, .11f, .08f);
        pulseRing.enabled = false;
        var icon = new GameObject("Holographic cap", typeof(SpriteRenderer));
        icon.transform.SetParent(transform, false);
        icon.transform.localPosition = Vector3.up * 2.55f;
        icon.transform.localScale = Vector3.one * .65f;
        emblem = icon.GetComponent<SpriteRenderer>();
        emblem.sprite = UITheme.ObjectiveCapIcon;
        emblem.color = color;
        // Flat pad is decorative only; no collision, navigation obstacles or dynamic lights.
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pad.name ="Capture pad";
        pad.transform.SetParent(transform, false);
        pad.transform.localPosition = Vector3.up * .012f;
        pad.transform.localScale = new Vector3(3.8f, .012f, 3.8f);
        var collider = pad.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        var renderer = pad.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", new Color(.09f, .13f, .18f, .8f));
        block.SetColor("_Color", new Color(.09f, .13f, .18f, .8f));
        block.SetColor("_EmissionColor", new Color(.015f, .025f, .035f));
        renderer.SetPropertyBlock(block);
    }

    public void Pulse() { pulseAt = replay ? replayTime : Time.unscaledTime; }

    internal void SampleReplay(float elapsed, Camera camera, Color color, bool home, int score, bool initial)
    {
        replay = true;
        replayTime = elapsed;
        if (initial) initialized = false;
        Show(color, home, score);
        if (beacon != null) { beacon.enabled = false; beacon.Sample(elapsed); }
        SampleVisual(elapsed, camera);
    }

    private void LateUpdate()
    {
        if (!replay) SampleVisual(Time.unscaledTime, Camera.main);
    }

    private void SampleVisual(float time, Camera camera)
    {
        if (emblem != null && camera != null)
        {
            emblem.transform.rotation = camera.transform.rotation;
            emblem.transform.localPosition = Vector3.up * (2.55f + (GameSettings.HudAnimations?.10f * Mathf.Sin(time * 2f):0f));
        }
        if (pulseRing == null) return;
        float t = (time - pulseAt) / .8f;
        pulseRing.enabled = t >= 0f && t < 1f;
        if (pulseRing.enabled)
        {
            pulseRing.transform.localScale = Vector3.one * Mathf.Lerp(.4f, CapObjectiveRules.CaptureRadius, t);
            Color c = shownColor; c.a = 1f - t;
            Tint(pulseRing, c, 2f * (1f - t));
        }
    }
    private static void Tint(LineRenderer line, Color color, float strength)
    {
        line.startColor = line.endColor = color;
        var block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * strength);
        line.SetPropertyBlock(block);
    }
}
