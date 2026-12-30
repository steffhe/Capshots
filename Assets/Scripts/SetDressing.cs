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
            part = Primitive(name, type);
        }
        part.name = name;
        part.transform.SetParent(transform, false);
        part.transform.SetPositionAndRotation(position, rotation);
        part.transform.localScale = scale;
        if (!lit && Outlined(type, Matrix4x4.Scale(scale))) part.GetComponent<MeshFilter>().sharedMesh = SceneryMesh(type, true);
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderer.sharedMaterial);
        if (lit) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Paint(renderer, color, lit ? 1.4f : 0f);
        return part.transform;
    }

    private static readonly Dictionary<PrimitiveType, Mesh> primitiveMeshes = new Dictionary<PrimitiveType, Mesh>();
    private static Material defaultMaterial;

    // A primitive that never had a collider. Unity's own comes with one, and making and destroying it
    // is physics work for every part of every drone, hat and gun that is built during a match.
    internal static GameObject Primitive(string name, PrimitiveType type)
    {
        Mesh mesh = PrimitiveMesh(type);
        GameObject part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        part.GetComponent<MeshFilter>().sharedMesh = mesh;
        part.GetComponent<MeshRenderer>().sharedMaterial = defaultMaterial;
        return part;
    }

    // Unity's mesh for a primitive (and its default material, which the palette material is made from)
    internal static Mesh PrimitiveMesh(PrimitiveType type)
    {
        if (primitiveMeshes.TryGetValue(type, out Mesh mesh) && mesh != null) return mesh;
        GameObject probe = GameObject.CreatePrimitive(type);
        mesh = probe.GetComponent<MeshFilter>().sharedMesh;
        if (defaultMaterial == null) defaultMaterial = probe.GetComponent<Renderer>().sharedMaterial;
        DestroyImmediate(probe);
        primitiveMeshes[type] = mesh;
        return mesh;
    }

    private static readonly Dictionary<(PrimitiveType, bool), Mesh> sceneryMeshes = new Dictionary<(PrimitiveType, bool), Mesh>();

    // A primitive for scenery, with the cel shading's lines along its edges in uv3 (Toon.hlsl, ToonEdgeInk):
    // a cube's twelve edges and a cylinder's rims. inked false: the same mesh with no lines, so it can be
    // merged with the others. Drones, caps and guns keep Unity's own meshes and get an outline instead.
    internal static Mesh SceneryMesh(PrimitiveType type, bool inked)
    {
        if (sceneryMeshes.TryGetValue((type, inked), out Mesh mesh) && mesh != null) return mesh;
        mesh = Object.Instantiate(PrimitiveMesh(type));
        mesh.name = type + (inked ? " (inked)" : " (scenery)");
        Vector3[] points = mesh.vertices, normals = mesh.normals;
        var edges = new Vector4[points.Length];
        for (int i = 0; inked && i < edges.Length; i++)
        {
            if (type == PrimitiveType.Cube) edges[i] = BoxEdges(points[i], normals[i]);
            else if (type == PrimitiveType.Cylinder && Mathf.Abs(normals[i].y) < 0.5f)
                edges[i] = new Vector4(2f + points[i].y, 2f - points[i].y, NoEdge, NoEdge);
        }
        mesh.SetUVs(3, edges);
        sceneryMeshes[(type, inked)] = mesh;
        return mesh;
    }

    private const float NoEdge = 1000f;

    // How far a point on a unit box is from its face's four edges, plus 1
    private static Vector4 BoxEdges(Vector3 p, Vector3 normal)
    {
        float x = Mathf.Abs(normal.x), y = Mathf.Abs(normal.y);
        float u = x > 0.7f ? p.z : p.x, v = y > 0.7f ? p.z : p.y;
        return new Vector4(1.5f + u, 1.5f - u, 1.5f + v, 1.5f - v);
    }

    // Lines only on real volumes: paint, contact shading and thin panels laid on a surface have none
    internal static bool Outlined(PrimitiveType type, Matrix4x4 placement)
    {
        if (type != PrimitiveType.Cube && type != PrimitiveType.Cylinder) return false;
        float height = placement.GetColumn(1).magnitude * (type == PrimitiveType.Cylinder ? 2f : 1f);
        return Mathf.Min(height, Mathf.Min(placement.GetColumn(0).magnitude, placement.GetColumn(2).magnitude)) >= 0.045f;
    }

    // Many copies of a primitive, placed by world matrices, as one mesh: one draw call for the lot
    public Renderer Merged(string name, PrimitiveType type, List<Matrix4x4> placements, Color color, bool lit)
    {
        var combine = new CombineInstance[placements.Count];
        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        for (int i = 0; i < placements.Count; i++) combine[i] = new CombineInstance { mesh = SceneryMesh(type, !lit && Outlined(type, placements[i])), transform = toLocal * placements[i] };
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
        private readonly List<Renderer> renderers = new();

        public void Add(PrimitiveType type, Color tint, Matrix4x4 local)
            => Add(SceneryMesh(type, Outlined(type, local)), tint, local);

        public void Add(Mesh mesh, Color tint, Matrix4x4 local)
        {
            if (!pending.TryGetValue(tint, out var pieces)) pending[tint] = pieces = new();
            pieces.Add(new CombineInstance { mesh = mesh, transform = local });
        }

        // Flat pieces, all colours in one mesh
        private readonly List<Vector3> flatVertices = new();
        private readonly List<Color32> flatColors = new();
        private readonly List<int> flatTriangles = new();
        private const float FlatLayer = 0.012f;

        // A flat rectangle or disc lying on a floor at height 'top'. 'lift' only orders pieces that overlap
        // (12 mm per layer): it is drawn on the floor itself, with no sides, by MapSurface.Flat
        public void AddFlat(float top, Vector3 center, Quaternion turn, float sizeX, float sizeZ, Color color, float lift, bool disc = false)
        {
            if (MapSurface.Flat() == null)
            {
                float h = lift + .002f;
                Add(disc ? PrimitiveType.Cylinder : PrimitiveType.Cube, color,
                    Matrix4x4.TRS(new Vector3(center.x, top + lift - h * .5f, center.z), turn, new Vector3(sizeX, disc ? h * .5f : h, sizeZ)));
                return;
            }
            center.y = top + lift * 0.12f;
            color.a = Mathf.Clamp01(lift / FlatLayer * 0.1f);
            int first = flatVertices.Count, corners = disc ? 16 : 4;
            for (int i = 0; i < corners; i++)
            {
                // Clockwise from above
                float angle = disc ? -i * Mathf.PI * 2f / corners : 0f;
                Vector3 p = disc ? new Vector3(Mathf.Cos(angle) * .5f, 0f, Mathf.Sin(angle) * .5f)
                    : new Vector3(i < 2 ? -.5f : .5f, 0f, i == 0 || i == 3 ? -.5f : .5f);
                flatVertices.Add(center + turn * new Vector3(p.x * sizeX, 0f, p.z * sizeZ));
                flatColors.Add(color);
                if (i < 2) continue;
                flatTriangles.Add(first); flatTriangles.Add(first + i - 1); flatTriangles.Add(first + i);
            }
        }

        private void FlushFlat(SetDressing owner, string zone, bool receiveShadows)
        {
            if (flatVertices.Count == 0) return;
            var mesh = new Mesh { name = zone + " flat" };
            if (flatVertices.Count >= 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(flatVertices);
            mesh.SetColors(flatColors);
            var up = new Vector3[flatVertices.Count];
            for (int i = 0; i < up.Length; i++) up[i] = Vector3.up;
            mesh.SetNormals(up);
            mesh.SetTriangles(flatTriangles, 0);
            mesh.UploadMeshData(true);
            owned.Add(mesh);
            var go = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(owner.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = MapSurface.Flat();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = receiveShadows;
            renderers.Add(renderer);
            flatVertices.Clear(); flatColors.Clear(); flatTriangles.Clear();
        }

        // Lit by the sun's shadows only when asked (ground and wall detail that sits in building shadow)
        // materials: for tints that aren't drawn in the palette's own material
        public void Flush(SetDressing owner, string zone, bool receiveShadows = false, Dictionary<Color, Material> materials = null)
        {
            foreach (var batch in pending)
            {
                int vertices = 0;
                foreach (var piece in batch.Value) vertices += piece.mesh.vertexCount;
                var format = vertices < 65535 ? UnityEngine.Rendering.IndexFormat.UInt16 : UnityEngine.Rendering.IndexFormat.UInt32;
                Renderer renderer = owner.CombinedRenderer(zone, batch.Value.ToArray(), batch.Key, false, format);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = receiveShadows;
                if (materials != null && materials.TryGetValue(batch.Key, out Material material) && material != null)
                {
                    renderer.sharedMaterial = material;
                    renderer.SetPropertyBlock(null);
                }
                renderers.Add(renderer);
                Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                owned.Add(mesh);
                mesh.UploadMeshData(true);
            }
            pending.Clear();
            FlushFlat(owner, zone, receiveShadows);
        }

        public void SetVisible(bool visible)
        {
            foreach (Renderer renderer in renderers)
                if (renderer != null) renderer.enabled = visible;
        }

        public void Release()
        {
            renderers.Clear();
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

    private enum PropKind { Cargo, Utility, Barrier, Electronics }
    private readonly HashSet<Vector3> dressedCenters = new();
    private readonly List<Bounds> propOccluders = new();
    private readonly Dictionary<Vector2Int, List<Bounds>> occluderCells = new();
    private const float PropSectorSize = 24f;
    private CullTimer propCull;
    private static Mesh chamferPlate;

    // A thin bevel around a status plate, shared by all detail batches.
    private static Mesh ChamferPlate()
    {
        if (chamferPlate != null) return chamferPlate;
        const float c = 0.13f;
        Vector2[] outline = {
            new(-0.5f+c,-0.5f), new(0.5f-c,-0.5f), new(0.5f,-0.5f+c), new(0.5f,0.5f-c),
            new(0.5f-c,0.5f), new(-0.5f+c,0.5f), new(-0.5f,0.5f-c), new(-0.5f,-0.5f+c)
        };
        var verts = new List<Vector3>(); var tris = new List<int>();
        for (int side = 0; side < 2; side++)
        {
            int first = verts.Count;
            float z = side == 0 ? 0.5f : -0.5f;
            foreach (Vector2 p in outline) verts.Add(new Vector3(p.x,p.y,z));
            for (int i=1;i<7;i++)
            {
                tris.Add(first); tris.Add(first+(side==0?i:i+1)); tris.Add(first+(side==0?i+1:i));
            }
        }
        for(int i=0;i<8;i++)
        {
            int j=(i+1)%8, k=verts.Count;
            Vector2 a=outline[i], b=outline[j];
            verts.Add(new Vector3(a.x,a.y,0.5f)); verts.Add(new Vector3(a.x,a.y,-0.5f));
            verts.Add(new Vector3(b.x,b.y,-0.5f)); verts.Add(new Vector3(b.x,b.y,0.5f));
            tris.Add(k); tris.Add(k+1); tris.Add(k+2); tris.Add(k); tris.Add(k+2); tris.Add(k+3);
        }
        chamferPlate = new Mesh { name = "Modular chamfered plate" };
        chamferPlate.SetVertices(verts); chamferPlate.SetTriangles(tris,0);
        var uv = new List<Vector2>(verts.Count);
        foreach (Vector3 v in verts) uv.Add(new Vector2(v.x+0.5f,v.y+0.5f));
        chamferPlate.SetUVs(0,uv); chamferPlate.RecalculateNormals(); chamferPlate.RecalculateBounds();
        // The cel shading's lines: the front and back faces' four long sides, and the rim between them
        Vector3[] normals = chamferPlate.normals;
        var edges = new Vector4[verts.Count];
        for (int i = 0; i < edges.Length; i++)
            edges[i] = i < 16 ? BoxEdges(verts[i], normals[i]) : new Vector4(1.5f + verts[i].z, 1.5f - verts[i].z, NoEdge, NoEdge);
        chamferPlate.SetUVs(3, edges);
        return chamferPlate;
    }

    // Full, reusable scenery assets, in metres with their origin on the mounting surface.
    // These are not overlays on a placeholder box. Their frames, cylindrical components and
    // cut-corner panels form the entire asset. Callers place them only in non-playable scenery.
    protected enum ServiceAsset { CargoPod, PowerSkid, AvionicsCabinet, CoolingRack, SurveyMast }

    protected static void AddServiceAsset(StaticGeometry batch, ServiceAsset asset, Vector3 origin, Quaternion facing, float scale = 1f)
    {
        Color ink = new Color(0.118f, 0.157f, 0.208f);
        Color frame = new Color(0.424f, 0.478f, 0.545f);
        Color shell = new Color(0.765f, 0.8f, 0.839f);
        Color deep = new Color(0.184f, 0.235f, 0.298f);
        Color accent = new Color(0.64f, 0.53f, 0.36f);
        Color glass = new Color(0.28f, 0.44f, 0.52f);
        void Part(PrimitiveType type, Color tint, Vector3 p, Vector3 size, Quaternion q)
            => batch.Add(type, tint, Matrix4x4.TRS(origin + facing * (p * scale), facing * q, size * scale));
        void Box(Color tint, Vector3 p, Vector3 size)
            => Part(PrimitiveType.Cube, tint, p, size, Quaternion.identity);
        void Plate(Color tint, Vector3 p, Vector3 size, Quaternion q)
            => batch.Add(ChamferPlate(), tint, Matrix4x4.TRS(origin + facing * (p * scale), facing * q, size * scale));
        void Rod(Color tint, Vector3 a, Vector3 b, float width)
        {
            Vector3 delta = b - a;
            Part(PrimitiveType.Cylinder, tint, (a + b) * 0.5f,
                new Vector3(width, delta.magnitude * 0.5f, width), Quaternion.FromToRotation(Vector3.up, delta));
        }
        void Skid(float width, float length)
        {
            for (int side = -1; side <= 1; side += 2)
                Box(deep, new Vector3(side * width * 0.37f, 0.09f, 0f), new Vector3(width * 0.22f, 0.18f, length));
            Box(frame, new Vector3(0f, 0.24f, 0f), new Vector3(width, 0.16f, length * 0.94f));
        }
        switch (asset)
        {
            case ServiceAsset.CargoPod:
                Skid(2.35f, 1.75f);
                // Chamfered transport hull, a distinct lid, corner castings and two handles.
                Plate(shell, new Vector3(0f, 0.99f, 0f), new Vector3(2.16f, 1.34f, 1.56f), Quaternion.identity);
                Plate(ink, new Vector3(0f, 1.62f, 0f), new Vector3(2.22f, 0.16f, 1.62f), Quaternion.identity);
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int end = -1; end <= 1; end += 2)
                    {
                        Box(frame, new Vector3(side * 1.015f, 0.99f, end * 0.71f), new Vector3(0.17f, 1.27f, 0.19f));
                        Box(accent, new Vector3(side * 0.66f, 1.39f, end * 0.80f), new Vector3(0.18f, 0.16f, 0.055f));
                    }
                    Plate(deep, new Vector3(0f, 0.99f, side * 0.791f), new Vector3(0.76f, 0.42f, 0.046f), Quaternion.identity);
                    Rod(frame, new Vector3(-0.24f, 0.98f, side * 0.86f), new Vector3(0.24f, 0.98f, side * 0.86f), 0.09f);
                    for (int rib = -1; rib <= 1; rib++)
                        Box(frame, new Vector3(side * 1.091f, 0.95f, rib * 0.39f), new Vector3(0.045f, 0.9f, 0.12f));
                }
                break;
            case ServiceAsset.PowerSkid:
                Skid(2.8f, 1.9f);
                // Two rounded pressure vessels, strapped into a steel frame and piped to a manifold.
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 p = new Vector3(side * 0.66f, 1.04f, 0f);
                    Quaternion horizontal = Quaternion.Euler(90f, 0f, 0f);
                    Part(PrimitiveType.Capsule, shell, p, new Vector3(0.88f, 0.79f, 0.88f), horizontal);
                    foreach (float z in new[] { -0.41f, 0.41f })
                        Part(PrimitiveType.Cylinder, frame, p + Vector3.forward * z, new Vector3(0.94f, 0.07f, 0.94f), horizontal);
                    Rod(accent, p + Vector3.forward * 0.79f, new Vector3(side * 0.66f, 1.04f, 1.02f), 0.12f);
                    Rod(frame, new Vector3(side * 0.66f, 1.04f, 1.02f), new Vector3(0f, 1.04f, 1.02f), 0.10f);
                    for (int end = -1; end <= 1; end += 2)
                        Box(deep, new Vector3(side * 0.66f, 0.43f, end * 0.41f), new Vector3(0.84f, 0.34f, 0.16f));
                }
                Plate(ink, new Vector3(0f, 1.51f, 0.05f), new Vector3(0.52f, 0.37f, 0.66f), Quaternion.identity);
                Plate(glass, new Vector3(0f, 1.55f, 0.39f), new Vector3(0.34f, 0.20f, 0.035f), Quaternion.identity);
                break;
            case ServiceAsset.AvionicsCabinet:
                Skid(1.30f, 0.90f);
                Plate(frame, new Vector3(0f, 1.33f, 0f), new Vector3(1.25f, 2.02f, 0.78f), Quaternion.identity);
                Plate(shell, new Vector3(0f, 1.33f, 0.407f), new Vector3(1.12f, 1.86f, 0.08f), Quaternion.identity);
                Plate(ink, new Vector3(0f, 1.85f, 0.47f), new Vector3(0.90f, 0.51f, 0.07f), Quaternion.identity);
                Plate(glass, new Vector3(-0.12f, 1.88f, 0.512f), new Vector3(0.49f, 0.30f, 0.025f), Quaternion.identity);
                for (int row = 0; row < 6; row++)
                    Box(deep, new Vector3(0f, 0.69f + row * 0.125f, 0.461f), new Vector3(0.78f, 0.044f, 0.038f));
                for (int i = 0; i < 3; i++)
                    Box(i == 0 ? accent : glass, new Vector3(0.31f, 1.70f + i * 0.12f, 0.52f), new Vector3(0.075f, 0.063f, 0.026f));
                Rod(ink, new Vector3(0.45f, 1.23f, 0.51f), new Vector3(0.45f, 1.52f, 0.51f), 0.065f);
                break;
            case ServiceAsset.CoolingRack:
                Skid(2.25f, 1.40f);
                // A genuinely open frame: six separated heat-exchanger fins and copper-like headers.
                for (int side = -1; side <= 1; side += 2)
                {
                    Box(frame, new Vector3(side * 0.95f, 1.15f, 0f), new Vector3(0.17f, 1.76f, 1.25f));
                    Rod(accent, new Vector3(side * 0.73f, 0.50f, -0.66f), new Vector3(side * 0.73f, 1.82f, -0.66f), 0.16f);
                }
                for (int i = 0; i < 7; i++)
                    Plate(shell, new Vector3(0f, 1.13f, -0.51f + i * 0.17f), new Vector3(1.73f, 1.42f, 0.085f), Quaternion.identity);
                Box(ink, new Vector3(0f, 2.06f, 0f), new Vector3(2.05f, 0.15f, 1.28f));
                Rod(accent, new Vector3(-0.73f, 1.82f, -0.66f), new Vector3(0.73f, 1.82f, -0.66f), 0.16f);
                break;
            case ServiceAsset.SurveyMast:
                Skid(1.65f, 1.45f);
                // Articulated surveying head with braced tripod, optics and sensor fins.
                for (int i = 0; i < 3; i++)
                {
                    Vector3 foot = Quaternion.Euler(0f, i * 120f, 0f) * new Vector3(0f, 0.32f, 0.61f);
                    Rod(frame, foot, new Vector3(0f, 1.35f, 0f), 0.12f);
                }
                Rod(deep, new Vector3(0f, 0.35f, 0f), new Vector3(0f, 2.63f, 0f), 0.20f);
                Part(PrimitiveType.Cylinder, frame, new Vector3(0f, 2.42f, 0f), new Vector3(0.56f, 0.12f, 0.56f), Quaternion.identity);
                Plate(shell, new Vector3(0f, 2.74f, 0f), new Vector3(0.80f, 0.51f, 0.55f), Quaternion.identity);
                Part(PrimitiveType.Cylinder, ink, new Vector3(0f, 2.75f, 0.31f), new Vector3(0.33f, 0.09f, 0.33f), Quaternion.Euler(90f, 0f, 0f));
                Part(PrimitiveType.Cylinder, glass, new Vector3(0f, 2.75f, 0.414f), new Vector3(0.25f, 0.018f, 0.25f), Quaternion.Euler(90f, 0f, 0f));
                for (int side = -1; side <= 1; side += 2)
                    Plate(frame, new Vector3(side * 0.60f, 2.7f, 0f), new Vector3(0.48f, 0.39f, 0.08f), Quaternion.Euler(0f, side * 25f, 0f));
                break;
        }
    }

    private void IndexOccluder(Bounds bounds)
    {
        propOccluders.Add(bounds);
        var min = Sector(bounds.min); var max = Sector(bounds.max);
        // Do not duplicate enormous floors or background boxes across thousands of cells.
        if ((max.x-min.x+1)*(max.y-min.y+1)>64) return;
        for (int x=min.x;x<=max.x;x++)
            for(int y=min.y;y<=max.y;y++)
            {
                var key=new Vector2Int(x,y);
                if(!occluderCells.TryGetValue(key,out var cell)) occluderCells[key]=cell=new List<Bounds>();
                cell.Add(bounds);
            }
    }
    private static Vector2Int Sector(Vector3 p) => new(Mathf.FloorToInt(p.x / PropSectorSize), Mathf.FloorToInt(p.z / PropSectorSize));

    private bool FaceObstructed(Vector3 center, Quaternion rotation, float width, float height, float depth)
    {
        // Sample the exposed face rather than relying on collider names or doing physics queries.
        // Skip mostly buried faces, including crates pushed against walls or other crates.
        int blocked=0;
        for(int i=-1;i<=1;i++)
        {
            Vector3 p=center+rotation*new Vector3(width*0.28f*i, height*0.12f, depth*0.5f+0.06f);
            if(!occluderCells.TryGetValue(Sector(p),out var cell)) continue;
            foreach(Bounds b in cell)
                if(b.Contains(p)){blocked++; break;}
        }
        return blocked>=2;
    }

    // When distant detail is next hidden or shown: every so often, and at once when the view cuts or
    // teleports elsewhere or a scope opens, so nothing is missing from the new view.
    protected struct CullTimer
    {
        private const float Jump = 10f;
        private float next;
        private Vector3 eye;
        // How much further detail has to show in a narrow (scoped) view, where it is drawn larger
        public float Zoom { get; private set; }

        public bool Due(Camera view, float interval)
        {
            Vector3 at = view != null ? view.transform.position : eye;
            float zoom = view == null ? Mathf.Max(1f, Zoom) : Mathf.Max(1f,
                Mathf.Tan(GameSettings.DefaultFov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad));
            if (Time.unscaledTime < next && (at - eye).sqrMagnitude < Jump * Jump && zoom < Zoom * 1.2f) return false;
            next = Time.unscaledTime + interval;
            eye = at;
            Zoom = zoom;
            return true;
        }
    }

    private void CullPropDetails()
    {
        if (propBatches.Count==0) return;
        Camera cam=Manager.ViewCamera;
        if(!propCull.Due(cam,0.35f) || cam==null) return;
        float distance=(Application.isMobilePlatform ? 58f : 90f)*propCull.Zoom;
        foreach(var pair in propBatches)
        {
            Vector3 p=cam.transform.position;
            float dx=Mathf.Max(0f,Mathf.Abs(p.x-(pair.Key.x+0.5f)*PropSectorSize)-PropSectorSize*0.5f);
            float dz=Mathf.Max(0f,Mathf.Abs(p.z-(pair.Key.y+0.5f)*PropSectorSize)-PropSectorSize*0.5f);
            pair.Value.SetVisible(dx*dx+dz*dz<distance*distance);
        }
    }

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
                if (box.collider && !box.glass && !box.far && box.pitch == 0f && box.yaw == 0f && box.size.y > 0.35f)
                    kit.IndexOccluder(new Bounds(box.center,box.size));
            foreach (OfficeMapData.Box box in data.boxes)
            {
                if (box.material < 0 || box.far || box.glass || box.pitch != 0f) continue;
                string name = data.materials[box.material].name;
                Vector3 s = box.size;
                PropKind kind;
                if (name == "crate") kind = Mathf.Max(s.x, s.z) > 3.8f ? PropKind.Barrier : PropKind.Cargo;
                else if (name == "cover") kind = PropKind.Barrier;
                else if (name == "server") kind = PropKind.Electronics;
                else if (name == "locker") kind = PropKind.Utility;
                else if (scene.name == "Office" && name == "metal" && s.y > 1.1f) kind = PropKind.Utility;
                else if (scene.name == "Downtown" && (name == "steel" || name == "slate") && box.collider && s.y >= 0.85f && Mathf.Max(s.x,s.z) <= 3.8f)
                    kind = Mathf.Max(s.x, s.z) > 3.8f ? PropKind.Barrier : PropKind.Cargo;
                else continue;
                if (!FitsProp(s, kind)) continue;
                kit.DressProp(box.center, box.Rotation, s, kind);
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
                    PropKind kind;
                    if (name.Contains("crate") || name.Contains("cargo container")) kind = PropKind.Cargo;
                    else if (name.Contains("barrier") || name.Contains("blast wall")) kind = PropKind.Barrier;
                    else if (name.Contains("electrical panel") || name.Contains("server") || name.Contains("ac unit")) kind = PropKind.Electronics;
                    else if (name.Contains("locker") || name.Contains("cabinet")) kind = PropKind.Utility;
                    else continue;
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    Bounds b = filter.sharedMesh.bounds;
                    Transform tr = renderer.transform;
                    Vector3 scale = tr.lossyScale;
                    Vector3 s = Vector3.Scale(b.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    if (!FitsProp(s, kind)) continue;
                    if (Vector3.Dot(tr.up, Vector3.up) < 0.995f) continue;
                    kit.DressProp(tr.TransformPoint(b.center), tr.rotation, s, kind);
                }
            }
        }
        foreach (var sector in kit.propBatches) sector.Value.Flush(kit, "Prop details " + sector.Key);
        kit.occluderCells.Clear();
        kit.propOccluders.Clear();
        kit.dressedCenters.Clear();
    }

    private static bool FitsProp(Vector3 s, PropKind kind)
    {
        if (kind == PropKind.Barrier)
            return s.y >= 0.65f && s.y <= 2.8f && Mathf.Min(s.x, s.z) >= 0.35f && Mathf.Max(s.x, s.z) <= 8.1f;
        if (kind == PropKind.Electronics || kind == PropKind.Utility)
            return s.y >= 0.55f && s.y <= 2.8f && s.x >= 0.45f && s.z >= 0.28f && s.x <= 2.4f && s.z <= 2.4f;
        return s.y >= 0.7f && s.y <= 2.8f && s.x >= 0.65f && s.z >= 0.65f && s.x <= 3.8f && s.z <= 3.8f;
    }

    private void DressProp(Vector3 center, Quaternion rotation, Vector3 size, PropKind kind)
    {
        if (!dressedCenters.Add(center)) return;
        var key = Sector(center);
        if (!propBatches.TryGetValue(key, out StaticGeometry batch)) propBatches[key] = batch = new StaticGeometry();
        bool variant = (Mathf.Abs(Mathf.RoundToInt(center.x*3f)+Mathf.RoundToInt(center.z*7f)) & 1) != 0;
        void Detail(Color tint, Vector3 p, Vector3 s, Quaternion turn, bool chamfer=false)
        {
            Matrix4x4 matrix=Matrix4x4.TRS(center+rotation*p,rotation*turn,s);
            if(chamfer) batch.Add(ChamferPlate(),tint,matrix);
            else batch.Add(PrimitiveType.Cube,tint,matrix);
        }
        // Four faces: raised perimeter rails and recessed-looking latch plates. Keep details only
        // centimetres proud of the source shape; avoid the floor/top and collision silhouette.
        for (int side = 0; side < 4; side++)
        {
            Quaternion turn = Quaternion.Euler(0f, side * 90f, 0f);
            float w = side % 2 == 0 ? size.x : size.z;
            float depth = side % 2 == 0 ? size.z : size.x;
            if (FaceObstructed(center,rotation*turn,w,size.y,depth)) continue;
            float z = depth * 0.5f + 0.012f;
            float rail = Mathf.Min(0.075f, size.y * 0.08f);
            if (kind == PropKind.Barrier)
            {
                if (w < 0.65f) continue;
                Detail(PropInk, turn * new Vector3(0f, size.y * 0.31f, z), new Vector3(w * 0.92f, rail * 1.4f, 0.024f), turn);
                int braces = Mathf.Clamp(Mathf.FloorToInt(w / 1.25f), 1, 6);
                for (int i = 0; i < braces; i++)
                {
                    float x = w * (-0.38f + 0.76f * (i + 0.5f) / braces);
                    Detail(PropSteel, turn * new Vector3(x, -size.y * 0.08f, z), new Vector3(rail * 1.3f, size.y * 0.55f, 0.024f), turn);
                    Detail(PropAmber, turn * new Vector3(x, size.y * 0.31f, z + 0.018f), new Vector3(0.12f, rail * 1.4f, 0.015f), turn);
                }
                continue;
            }
            // Cabinets and electronics have their own vent and status motifs, instead of cargo latches.
            if (kind != PropKind.Cargo && w >= 0.55f)
            {
                float panelWidth = w * 0.67f;
                Detail(PropInk, turn * new Vector3(0f, size.y * 0.12f, z), new Vector3(panelWidth, size.y * 0.43f, 0.026f), turn, true);
                int rows = kind == PropKind.Electronics ? (variant ? 4 : 5) : (variant ? 2 : 3);
                for (int row = 0; row < rows; row++)
                {
                    float y = size.y * (-0.025f + 0.29f * row / (rows - 1f));
                    Detail(PropSteel, turn * new Vector3(-w * 0.03f, y, z + 0.019f), new Vector3(panelWidth * 0.77f, Mathf.Min(0.036f, size.y * 0.035f), 0.015f), turn);
                }
                Color status = kind == PropKind.Electronics ? new Color(0.43f, 0.78f, 0.90f) : PropAmber;
                Detail(status, turn * new Vector3(w * 0.23f, -size.y * 0.19f, z + 0.018f), new Vector3(0.075f, 0.07f, 0.016f), turn);
                continue;
            }
            for (int edge = -1; edge <= 1; edge += 2)
            {
                Detail(PropInk, turn * new Vector3(0f, edge * size.y * 0.37f, z), new Vector3(w * 0.88f, rail, 0.024f), turn);
                Detail(PropSteel, turn * new Vector3(edge * w * 0.38f, 0f, z), new Vector3(rail, size.y * 0.64f, 0.024f), turn);
            }
            float latchY = size.y * (variant ? -0.18f : 0.20f);
            Detail(PropInk, turn * new Vector3(w * 0.18f, latchY, z + 0.012f), new Vector3(Mathf.Min(0.28f, w * 0.30f), 0.10f, 0.025f), turn, true);
            Detail(PropAmber, turn * new Vector3(w * 0.18f, latchY, z + 0.029f), new Vector3(Mathf.Min(0.17f, w * 0.20f), 0.035f, 0.012f), turn);
        }
    }

    private void LateUpdate() => CullPropDetails();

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
