using UnityEngine;

// A column of light that marks an objective from across the map: a bright, narrow core inside a wider,
// fainter haze, both see-through and glowing (Resources/BeaconLight.shader), breathing gently. Used by
// Domination's capture points (DominationPoint) and dropped caps (CapPickup). Local visuals only:
// no collider, no shadows, nothing networked.
public class BeaconPillar : MonoBehaviour
{
    private const int Segments = 24;
    // The haze around the core: how much wider and how strong
    private const float HazeWidth = 2.4f;
    private const float HazeStrength = 0.35f;

    private static Mesh cylinder;
    private static Material material;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int SoftnessId = Shader.PropertyToID("_Softness");

    private MeshRenderer core, haze;
    private MaterialPropertyBlock block;
    private Color color = Color.white;
    private float strength = 1f;
    private float fade = 1f;
    private float height, radius;
    private float rise = 1f;
    private float phase;

    // A pillar standing on localPosition of parent, height tall with a core radius wide
    public static BeaconPillar Create(Transform parent, Vector3 localPosition, float height, float radius, Color color, float strength = 1f)
    {
        GameObject root = new GameObject("Beacon");
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPosition;
        BeaconPillar pillar = root.AddComponent<BeaconPillar>();
        pillar.height = height;
        pillar.radius = radius;
        pillar.phase = Random.value * 10f;
        pillar.block = new MaterialPropertyBlock();
        pillar.core = pillar.Layer("Core", 1f);
        pillar.haze = pillar.Layer("Haze", HazeWidth);
        pillar.SetColor(color, strength);
        pillar.SetRise(1f);
        return pillar;
    }

    private MeshRenderer Layer(string label, float width)
    {
        GameObject part = new GameObject(label, typeof(MeshFilter), typeof(MeshRenderer));
        part.transform.SetParent(transform, false);
        part.transform.localScale = new Vector3(radius * width, height, radius * width);
        part.GetComponent<MeshFilter>().sharedMesh = Cylinder();
        MeshRenderer r = part.GetComponent<MeshRenderer>();
        r.sharedMaterial = SharedMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        r.enabled = r.sharedMaterial != null;
        return r;
    }

    // color's alpha is how see-through it is; strength (1 = normal) scales the glow
    public void SetColor(Color color, float strength = 1f)
    {
        this.color = color;
        this.strength = strength;
        Apply(1f);
    }

    // 0..1: how much of it shows, without changing its colour (a capture point fades it near the camera)
    public void SetFade(float fade) => this.fade = Mathf.Clamp01(fade);

    // 0..1: how far it has risen out of the floor (it grows up and out as it appears)
    public void SetRise(float rise)
    {
        this.rise = rise;
        float w = Mathf.Max(0f, rise);
        core.transform.localScale = new Vector3(radius * w, height * Mathf.Min(1f, rise), radius * w);
        haze.transform.localScale = new Vector3(radius * HazeWidth * w, height * Mathf.Min(1f, rise), radius * HazeWidth * w);
    }

    // A capture, t from 0 to 1: it shoots up out of the floor, too wide for a moment, and settles to its
    // usual size (which it has at 1 and after)
    public void Surge(float t)
    {
        const float peak = 1.7f, up = 0.3f;
        float target = t >= 1f ? 1f
            : t < up ? Mathf.Lerp(0f, peak, Mathf.Sin(Mathf.Clamp01(t / up) * Mathf.PI * 0.5f))
            : Mathf.Lerp(peak, 1f, Mathf.SmoothStep(0f, 1f, (t - up) / (1f - up)));
        if (!Mathf.Approximately(target, rise)) SetRise(target);
    }

    public void SetVisible(bool visible)
    {
        bool can = core.sharedMaterial != null;
        core.enabled = haze.enabled = visible && can;
    }

    private void Apply(float breath)
    {
        if (block == null || core == null) return;
        // HDR: over 1 so the bloom picks it up
        Color glow = color * (2.2f * strength * breath);
        glow.a = Mathf.Clamp01(color.a * Mathf.Max(0.35f, strength)) * fade;
        block.SetColor(ColorId, glow);
        block.SetFloat(SoftnessId, 2.6f);
        core.SetPropertyBlock(block);

        Color soft = color * (1.4f * strength * breath);
        soft.a = Mathf.Clamp01(color.a * HazeStrength * Mathf.Max(0.35f, strength)) * fade;
        block.SetColor(ColorId, soft);
        block.SetFloat(SoftnessId, 1.1f);
        haze.SetPropertyBlock(block);
    }

    private void Update() => Sample(Time.time);

    internal void Sample(float time)
    {
        if (rise <= 0f) return;
        Apply(1f + 0.08f * Mathf.Sin((time + phase) * 2.1f));
    }

    private static Material SharedMaterial()
    {
        if (material != null) return material;
        Shader shader = Resources.Load<Shader>("BeaconLight");
        if (shader == null) return null;
        material = new Material(shader) { name = "Beacon Light" };
        return material;
    }

    // An open cylinder, radius 1 and 1 tall, standing on its origin; uv.x round it, uv.y up it
    internal static Mesh Cylinder()
    {
        if (cylinder != null) return cylinder;
        cylinder = ProceduralAssets.Mesh("BeaconCylinder");
        if (cylinder != null) return cylinder;
        Vector3[] vertices = new Vector3[(Segments + 1) * 2];
        Vector3[] normals = new Vector3[vertices.Length];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[Segments * 6];
        for (int i = 0; i <= Segments; i++)
        {
            float u = i / (float)Segments;
            float angle = u * Mathf.PI * 2f;
            Vector3 n = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            vertices[i * 2] = n;
            vertices[i * 2 + 1] = n + Vector3.up;
            normals[i * 2] = normals[i * 2 + 1] = n;
            uvs[i * 2] = new Vector2(u, 0f);
            uvs[i * 2 + 1] = new Vector2(u, 1f);
            if (i == Segments) break;
            int t = i * 6, v = i * 2;
            triangles[t] = v;
            triangles[t + 1] = v + 1;
            triangles[t + 2] = v + 2;
            triangles[t + 3] = v + 2;
            triangles[t + 4] = v + 1;
            triangles[t + 5] = v + 3;
        }
        cylinder = new Mesh { name = "Beacon Cylinder", vertices = vertices, normals = normals, uv = uvs, triangles = triangles };
        cylinder.bounds = new Bounds(Vector3.up * 0.5f, new Vector3(2f, 1f, 2f));
        return cylinder;
    }
}
