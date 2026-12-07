using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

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

    // Shared low-profile cargo/utility furniture kit. Detail is purely visual: the authored
    // cover remains the only collision shape. Keep it grouped by map sector for culling.
    private readonly Dictionary<Vector2Int, StaticGeometry> propBatches = new();
    private static readonly Color PropInk = new Color(0.12f, 0.16f, 0.21f);
    private static readonly Color PropSteel = new Color(0.48f, 0.55f, 0.62f);
    private static readonly Color PropAmber = new Color(0.82f, 0.63f, 0.34f);

    internal static void BuildPropKit(Scene scene, OfficeMapData data = null)
    {
        const string rootName = "Modular Prop Details";
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == rootName) return;
        var rootObject = new GameObject(rootName);
        SceneManager.MoveGameObjectToScene(rootObject, scene);
        SetDressing kit = rootObject.AddComponent<SetDressing>();
        if (data != null)
        {
            foreach (OfficeMapData.Box box in data.boxes)
            {
                if (box.material < 0 || box.far || box.glass || box.pitch != 0f) continue;
                string name = data.materials[box.material].name;
                bool cargo = name == "crate";
                bool utility = name == "locker" || (scene.name == "Office" && name == "metal");
                bool urban = scene.name == "Downtown" && (name == "steel" || name == "slate");
                if (!cargo && !utility && !urban) continue;
                Vector3 s = box.size;
                if (s.y < 0.7f || s.y > 2.8f || s.x < 0.65f || s.z < 0.65f || s.x > 3.8f || s.z > 3.8f) continue;
                if (urban && (s.y < 0.85f || !box.collider)) continue;
                kit.DressProp(box.center, box.Rotation, s, utility);
            }
        }
        else
        {
            // Hand-authored arenas: only explicit crate/cargo objects, not arbitrary architecture.
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!renderer.enabled) continue;
                    string name = renderer.name.ToLowerInvariant();
                    if (!name.Contains("crate") && !name.Contains("cargo container")) continue;
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    Bounds b = filter.sharedMesh.bounds;
                    Transform tr = renderer.transform;
                    Vector3 scale = tr.lossyScale;
                    Vector3 s = Vector3.Scale(b.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    if (s.y < 0.7f || s.y > 3f || s.x < 0.65f || s.z < 0.65f || s.x > 4f || s.z > 4f) continue;
                    if (Vector3.Dot(tr.up, Vector3.up) < 0.995f) continue;
                    kit.DressProp(tr.TransformPoint(b.center), tr.rotation, s, false);
                }
            }
        }
        foreach (var sector in kit.propBatches) sector.Value.Flush(kit, "Prop details " + sector.Key);
    }

    private void DressProp(Vector3 center, Quaternion rotation, Vector3 size, bool utility)
    {
        var key = new Vector2Int(Mathf.FloorToInt(center.x / 24f), Mathf.FloorToInt(center.z / 24f));
        if (!propBatches.TryGetValue(key, out StaticGeometry batch)) propBatches[key] = batch = new StaticGeometry();
        void Detail(Color tint, Vector3 p, Vector3 s, Quaternion turn)
        {
            batch.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(center + rotation * p, rotation * turn, s));
        }
        // Four faces: raised perimeter rails and recessed-looking latch plates. Keep details only
        // centimetres proud of the source shape; avoid the floor/top and collision silhouette.
        for (int side = 0; side < 4; side++)
        {
            Quaternion turn = Quaternion.Euler(0f, side * 90f, 0f);
            float w = side % 2 == 0 ? size.x : size.z;
            float depth = side % 2 == 0 ? size.z : size.x;
            float z = depth * 0.5f + 0.012f;
            float rail = Mathf.Min(0.075f, size.y * 0.08f);
            for (int edge = -1; edge <= 1; edge += 2)
            {
                Detail(PropInk, turn * new Vector3(0f, edge * size.y * 0.37f, z), new Vector3(w * 0.88f, rail, 0.024f), turn);
                Detail(PropSteel, turn * new Vector3(edge * w * 0.38f, 0f, z), new Vector3(rail, size.y * 0.64f, 0.024f), turn);
            }
            float latchY = utility ? 0.08f : size.y * 0.20f;
            Detail(PropInk, turn * new Vector3(w * 0.18f, latchY, z + 0.012f), new Vector3(Mathf.Min(0.28f, w * 0.30f), 0.10f, 0.025f), turn);
            Detail(PropAmber, turn * new Vector3(w * 0.18f, latchY, z + 0.029f), new Vector3(Mathf.Min(0.17f, w * 0.20f), 0.035f, 0.012f), turn);
        }
    }

    private void OnDestroy()
    {
        foreach (StaticGeometry batch in propBatches.Values) batch.Release();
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
