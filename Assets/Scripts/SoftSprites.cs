using UnityEngine;
using UnityEngine.Rendering;

// Soft round sprites for shots and blasts, owned and stepped by a ShotEffects (the live one, or a kill
// replay's on the clip's clock): light on the surface round an impact, dust and smoke puffs, scorch.
// A fixed number of slots, the oldest reused first (scorch has its own, so gunfire never cuts it short), drawn as one mesh (Resources/SoftSprite.shader).
// Cosmetic and local.
internal sealed class SoftSprites
{
    // Light that fades fast; dust that swells and thins out; a dark mark that stays, then fades
    public enum Kind { Glow, Puff, Burn }

    private const int Max = 128, Burns = 8;
    private const float Drag = 3f, BurnFade = 1.5f;

    private struct Sprite
    {
        public Kind kind;
        public Vector3 position, velocity, normal;
        public float from, to, age, life, opacity;
        public Color color;
    }

    private static Material material;
    private static int[] indices;
    private readonly Sprite[] sprites = new Sprite[Max];
    private readonly Vector3[] vertices = new Vector3[Max * 4];
    private readonly Vector3[] uvs = new Vector3[Max * 4];
    private readonly Color[] colors = new Color[Max * 4];
    private readonly Mesh mesh;
    private readonly MeshRenderer renderer;
    private readonly Transform host;
    private int next = Burns, nextBurn;
    private bool live;

    public static Material SharedMaterial()
    {
        if (material == null)
        {
            Shader shader = Resources.Load<Shader>("SoftSprite");
            if (shader != null) material = new Material(shader) { name = "Soft Sprite" };
        }
        return material;
    }

    public SoftSprites(Transform parent)
    {
        if (indices == null)
        {
            indices = new int[Max * 6];
            for (int i = 0; i < Max; i++)
            {
                int v = i * 4, n = i * 6;
                indices[n] = v; indices[n + 1] = v + 1; indices[n + 2] = v + 2;
                indices[n + 3] = v; indices[n + 4] = v + 2; indices[n + 5] = v + 3;
            }
        }
        host = parent;
        mesh = new Mesh { name = "Soft Sprites" };
        mesh.MarkDynamic();
        var go = new GameObject("Soft Sprites") { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = SharedMaterial();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enabled = false;
    }

    // Lying on a surface when a normal is given, else facing the camera. Glows add their colour times
    // opacity; the others cover what's behind by opacity.
    public void Add(Kind kind, Vector3 position, Vector3 normal, Vector3 velocity, float from, float to, float life, Color color, float opacity)
    {
        int slot = kind == Kind.Burn ? nextBurn : next;
        if (kind == Kind.Burn) nextBurn = (nextBurn + 1) % Burns;
        else next = next + 1 < Max ? next + 1 : Burns;
        sprites[slot] = new Sprite
        {
            kind = kind, position = host.InverseTransformPoint(position), normal = normal, velocity = velocity,
            from = from, to = to, life = life, color = color.linear, opacity = opacity
        };
        live = true;
    }

    public void Step(float dt)
    {
        if (!live) return;
        int count = 0;
        Bounds bounds = default;
        float drag = Mathf.Exp(-Drag * dt);
        for (int i = 0; i < Max; i++)
        {
            ref Sprite s = ref sprites[i];
            if (s.life <= 0f) continue;
            s.age += dt;
            if (s.age >= s.life) { s.life = 0f; continue; }
            s.position += s.velocity * dt;
            s.velocity *= drag;

            float t = s.age / s.life, left = 1f - t;
            float size = Mathf.Lerp(s.from, s.to, 1f - left * left);
            float strength = s.opacity * (s.kind == Kind.Glow ? left * left
                : s.kind == Kind.Puff ? Mathf.Min(1f, t * 8f) * left
                : Mathf.Clamp01((s.life - s.age) / BurnFade));
            Color c = s.color * strength;
            c.a = s.kind == Kind.Glow ? 0f : strength;

            bool flat = s.normal != Vector3.zero;
            Vector3 right = Vector3.zero, up = Vector3.zero;
            if (flat)
            {
                right = Vector3.Cross(Mathf.Abs(s.normal.y) > 0.9f ? Vector3.forward : Vector3.up, s.normal).normalized * size;
                up = Vector3.Cross(s.normal, right);
            }
            for (int corner = 0; corner < 4; corner++)
            {
                float x = corner == 0 || corner == 3 ? -1f : 1f, y = corner < 2 ? -1f : 1f;
                int v = count * 4 + corner;
                vertices[v] = flat ? s.position + right * x + up * y : s.position;
                uvs[v] = new Vector3(x, y, flat ? 0f : size);
                colors[v] = c;
            }
            var box = new Bounds(s.position, Vector3.one * (size * 3f));
            if (count == 0) bounds = box; else bounds.Encapsulate(box);
            count++;
        }

        live = count > 0;
        renderer.enabled = live;
        if (!live) return;
        mesh.Clear(true);
        mesh.SetVertices(vertices, 0, count * 4);
        mesh.SetUVs(0, uvs, 0, count * 4);
        mesh.SetColors(colors, 0, count * 4);
        mesh.SetIndices(indices, 0, count * 6, MeshTopology.Triangles, 0, false);
        mesh.bounds = bounds;
    }

    public void Release()
    {
        if (mesh != null) Object.Destroy(mesh);
    }
}
