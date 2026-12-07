using System.Collections.Generic;
using UnityEngine;

// Code-built scenery pieces for backdrops (MenuStation, OrbitalPlatform): primitives without colliders
// (unless solid), in the palette's lit material or the glow material, and lights that blink. Purely
// local presentation.
public class SetDressing : MonoBehaviour
{
    private struct Beacon
    {
        public Renderer renderer;
        public Color color;
        public float period, phase;
    }

    private readonly List<Beacon> beacons = new List<Beacon>();
    private MaterialPropertyBlock block;

    private MaterialPropertyBlock Block => block ?? (block = new MaterialPropertyBlock());

    // A primitive under this object, placed in world space
    public Transform Part(string name, PrimitiveType type, Vector3 position, Quaternion rotation, Vector3 scale, Color color,
        bool lit = false, bool solid = false)
    {
        GameObject part;
        if (solid) part = GameObject.CreatePrimitive(type);
        else
        {
            Mesh mesh = PrimitiveMesh(type);
            part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = defaultMaterial;
        }
        part.name = name;
        part.transform.SetParent(transform, false);
        part.transform.SetPositionAndRotation(position, rotation);
        part.transform.localScale = scale;
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderer.sharedMaterial);
        if (lit) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Paint(renderer, color, lit ? 1.4f : 0f);
        return part.transform;
    }

    private static readonly Dictionary<PrimitiveType, Mesh> primitiveMeshes = new Dictionary<PrimitiveType, Mesh>();
    private static Material defaultMaterial;

    // Unity's mesh for a primitive (and its default material, which the palette material is made from)
    private static Mesh PrimitiveMesh(PrimitiveType type)
    {
        if (primitiveMeshes.TryGetValue(type, out Mesh mesh) && mesh != null) return mesh;
        GameObject probe = GameObject.CreatePrimitive(type);
        mesh = probe.GetComponent<MeshFilter>().sharedMesh;
        if (defaultMaterial == null) defaultMaterial = probe.GetComponent<Renderer>().sharedMaterial;
        DestroyImmediate(probe);
        primitiveMeshes[type] = mesh;
        return mesh;
    }

    // Many copies of a primitive, placed by world matrices, as one mesh: one draw call for the lot
    public Renderer Merged(string name, PrimitiveType type, List<Matrix4x4> placements, Color color, bool lit)
    {
        Mesh mesh = PrimitiveMesh(type);
        var combine = new CombineInstance[placements.Count];
        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        for (int i = 0; i < placements.Count; i++) combine[i] = new CombineInstance { mesh = mesh, transform = toLocal * placements[i] };
        return CombinedRenderer(name, combine, color, lit, UnityEngine.Rendering.IndexFormat.UInt32);
    }

    private Renderer CombinedRenderer(string name, CombineInstance[] combine, Color color, bool lit,
        UnityEngine.Rendering.IndexFormat indexFormat)
    {
        Mesh merged = new Mesh { name = name, indexFormat = indexFormat };
        merged.CombineMeshes(combine, true, true);
        merged.RecalculateBounds();

        GameObject go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = merged;
        Renderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(defaultMaterial);
        if (lit) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Paint(renderer, color, lit ? 1.4f : 0f);
        return renderer;
    }

    // Collect a zone in its owner's local space. Each tint gets one mesh, including mixed primitives.
    protected sealed class StaticGeometry
    {
        private readonly Dictionary<Color, List<CombineInstance>> pending = new();
        private readonly List<Mesh> owned = new();

        public void Add(PrimitiveType type, Color tint, Matrix4x4 local)
            => Add(PrimitiveMesh(type), tint, local);

        public void Add(Mesh mesh, Color tint, Matrix4x4 local)
        {
            if (!pending.TryGetValue(tint, out var pieces)) pending[tint] = pieces = new();
            pieces.Add(new CombineInstance { mesh = mesh, transform = local });
        }

        public void Flush(SetDressing owner, string zone)
        {
            foreach (var batch in pending)
            {
                int vertices = 0;
                foreach (var piece in batch.Value) vertices += piece.mesh.vertexCount;
                var format = vertices < 65535 ? UnityEngine.Rendering.IndexFormat.UInt16 : UnityEngine.Rendering.IndexFormat.UInt32;
                Renderer renderer = owner.CombinedRenderer(zone, batch.Value.ToArray(), batch.Key, false, format);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                owned.Add(mesh);
                mesh.UploadMeshData(true);
            }
            pending.Clear();
        }

        public void Release()
        {
            foreach (Mesh mesh in owned) Destroy(mesh);
            owned.Clear();
        }
    }

    // Open, two-sided paraboloid shared by Orbit's full-size reflector and Downtown's low-detail dishes.
    internal static Mesh ReflectorMesh(string name, float radius, float depth, float thickness, int rings, int sides)
    {
        int perFace = 1 + rings * sides;
        var vertices = new Vector3[perFace * 2];
        var normals = new Vector3[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var indices = new List<int>(sides * (rings * 2 - 1) * 6);
        for (int face = 0; face < 2; face++)
        {
            int offset = face * perFace;
            float sign = face == 0 ? 1f : -1f;
            float back = face == 0 ? 0f : -thickness;
            vertices[offset] = new Vector3(0f, 0f, back);
            normals[offset] = Vector3.forward * sign;
            uv[offset] = Vector2.one * 0.5f;
            for (int ring = 1; ring <= rings; ring++)
            {
                float r = radius * ring / rings;
                for (int i = 0; i < sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides;
                    float x = r * Mathf.Cos(a), y = r * Mathf.Sin(a);
                    int index = offset + 1 + (ring - 1) * sides + i;
                    vertices[index] = new Vector3(x, y, depth * r * r / (radius * radius) + back);
                    normals[index] = new Vector3(-2f * depth * x / (radius * radius), -2f * depth * y / (radius * radius), 1f).normalized * sign;
                    uv[index] = new Vector2(x / radius, y / radius) * 0.5f + Vector2.one * 0.5f;
                }
            }
            void Triangle(int a, int b, int c)
            {
                indices.Add(a);
                indices.Add(face == 0 ? b : c);
                indices.Add(face == 0 ? c : b);
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                Triangle(offset, offset + 1 + i, offset + 1 + next);
                for (int ring = 1; ring < rings; ring++)
                {
                    int a = offset + 1 + (ring - 1) * sides + i;
                    int b = offset + 1 + (ring - 1) * sides + next;
                    Triangle(a, a + sides, b + sides);
                    Triangle(a, b + sides, b);
                }
            }
        }
        var mesh = new Mesh { name = name, vertices = vertices, normals = normals, uv = uv, triangles = indices.ToArray() };
        mesh.RecalculateBounds();
        return mesh;
    }

    public void Paint(Renderer renderer, Color color, float glow)
    {
        renderer.GetPropertyBlock(Block);
        Block.SetColor("_BaseColor", color);
        Block.SetColor("_Color", color);
        if (glow > 0f) Block.SetColor("_EmissionColor", color * glow);
        renderer.SetPropertyBlock(Block);
    }

    // A lit part that flashes once every period seconds (held lit with reduced motion)
    public void Blink(Transform part, Color color, float period, float phase)
    {
        beacons.Add(new Beacon { renderer = part.GetComponent<Renderer>(), color = color, period = period, phase = phase });
    }

    private void Update()
    {
        if (beacons.Count == 0) return;
        float time = Time.time;
        bool still = GameSettings.ReducedMotion;
        foreach (Beacon b in beacons)
        {
            if (b.renderer == null) continue;
            float t = Mathf.Repeat(time / b.period + b.phase, 1f);
            float on = still ? 0.7f : Mathf.Clamp01(1f - t * 5f);
            b.renderer.GetPropertyBlock(Block);
            Block.SetColor("_EmissionColor", b.color * (0.25f + 2.5f * on));
            b.renderer.SetPropertyBlock(Block);
        }
    }
}
