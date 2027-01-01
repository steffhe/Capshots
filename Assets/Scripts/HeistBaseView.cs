using UnityEngine;

// Persistent local capture-zone visuals. A base remains visible even when its cap is stolen. A small ring
// pulses when its cap leaves or comes home; a capture sends a wider one past the boundary and the light
// column shoots up (not with reduced motion).
public sealed class HeistBaseView : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private LineRenderer outer, inner, pulseRing;
    private Renderer segments;
    private static Mesh segmentMesh;
    private MaterialPropertyBlock tintBlock;
    private SpriteRenderer emblem;
    private LineRenderer statusDiamond;
    private float pulseAt = -10f;
    private bool capturePulse;
    private const float PulseTime = .8f, CaptureReach = 2.2f;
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
        if (initialized && score > shownScore) Pulse(true);
        else if (initialized && shownHome != home) Pulse();
        shownScore = score;
        if (initialized && shownColor == color && shownHome == home) return;
        initialized = true; shownColor = color; shownHome = home;
        Tint(outer, color, home ? 1.5f : .55f);
        Tint(inner, color, home?.75f:.25f);
        beacon.SetColor(color, home?.55f:.18f);
        Tint(segments, color, home ? 1.8f : .35f);
        if (emblem != null) emblem.color = new Color(color.r, color.g, color.b, home?.9f:.3f);
        if (statusDiamond != null)
        {
            Tint(statusDiamond, color, home ? 1.3f : .25f);
            statusDiamond.transform.localScale = Vector3.one * (home ? 1f : .7f);
        }
    }

    private void BuildDetails(Color color)
    {
        var strips = new GameObject("Illuminated pad segments",typeof(MeshFilter),typeof(MeshRenderer));
        strips.transform.SetParent(transform,false);
        strips.GetComponent<MeshFilter>().sharedMesh = SegmentMesh();
        segments = strips.GetComponent<MeshRenderer>();
        segments.sharedMaterial = material;
        segments.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        segments.receiveShadows = false;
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

    // capture: the big one, which plays out before another pulse can start (the score and the host's
    // message both ask for it, and the caps move at the same moment)
    public void Pulse(bool capture = false)
    {
        float now = replay ? replayTime : Time.unscaledTime;
        if (capturePulse && now >= pulseAt && now < pulseAt + PulseTime) return;
        pulseAt = now;
        capturePulse = capture && !GameSettings.ReducedMotion;
    }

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
        if (!replay) SampleVisual(Time.unscaledTime, Manager.ViewCamera);
    }

    private void SampleVisual(float time, Camera camera)
    {
        if (emblem != null && camera != null)
        {
            emblem.transform.rotation = camera.transform.rotation;
            emblem.transform.localPosition = Vector3.up * (2.55f + (GameSettings.HudAnimations?.10f * Mathf.Sin(time * 2f):0f));
        }
        if (pulseRing == null) return;
        float t = (time - pulseAt) / PulseTime;
        if (beacon != null) beacon.Surge(capturePulse && t >= 0f ? t : 1f);
        pulseRing.enabled = t >= 0f && t < 1f;
        if (pulseRing.enabled)
        {
            float size = capturePulse
                ? CapObjectiveRules.CaptureRadius * Mathf.Lerp(1f, CaptureReach, 1f - (1f - t) * (1f - t))
                : Mathf.Lerp(.4f, CapObjectiveRules.CaptureRadius, t);
            // The wide one stays down on the floor
            pulseRing.transform.localScale = new Vector3(size, capturePulse ? 1.25f : size, size);
            pulseRing.startWidth = pulseRing.endWidth = capturePulse ? .3f * (1f - t) : .11f;
            Color c = shownColor; c.a = 1f - t;
            Tint(pulseRing, c, (capturePulse ? 5f : 2f) * (1f - t));
        }
    }
    private static Mesh SegmentMesh()
    {
        if (segmentMesh != null) return segmentMesh;
        const int segments = 12, samples = 5;
        var vertices = new Vector3[segments*samples*2];
        var normals = new Vector3[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var indices = new int[segments*(samples-1)*6];
        float radius = CapObjectiveRules.CaptureRadius - .16f;
        int v = 0, t = 0;
        for (int i = 0; i < segments; i++)
        {
            for (int k = 0; k < samples; k++)
            {
                float a = (i + k*.16f)*Mathf.PI*2f/segments;
                Vector3 direction = new Vector3(Mathf.Cos(a),0f,Mathf.Sin(a));
                vertices[v] = direction*(radius-.09f)+Vector3.up*.065f;
                vertices[v+1] = direction*(radius+.09f)+Vector3.up*.065f;
                normals[v] = normals[v+1] = Vector3.up;
                uv[v] = new Vector2(k/4f,0f); uv[v+1] = new Vector2(k/4f,1f);
                if (k < samples-1)
                {
                    indices[t++] = v; indices[t++] = v+2; indices[t++] = v+1;
                    indices[t++] = v+1; indices[t++] = v+2; indices[t++] = v+3;
                }
                v += 2;
            }
        }
        segmentMesh = new Mesh { name = "Shared Heist pad segments", vertices = vertices, normals = normals, uv = uv, triangles = indices };
        segmentMesh.RecalculateBounds();
        segmentMesh.UploadMeshData(true);
        return segmentMesh;
    }

    private void Tint(Renderer renderer, Color color, float strength)
    {
        if (renderer == null) return;
        if (renderer is LineRenderer line) line.startColor = line.endColor = color;
        // Native Unity resources must be constructed on the main thread, not in field initializers.
        tintBlock ??= new MaterialPropertyBlock();
        tintBlock.Clear();
        tintBlock.SetColor("_BaseColor", color);
        tintBlock.SetColor("_Color", color);
        tintBlock.SetColor("_EmissionColor", color * strength);
        renderer.SetPropertyBlock(tintBlock);
    }
}
