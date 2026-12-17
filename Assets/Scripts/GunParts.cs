using System.Collections.Generic;
using UnityEngine;

// One cached set per unlocked finish, shared across cameras. Team energy always uses DroneGlow.
public static class GunParts
{
    private static readonly Dictionary<GunDesign.Shape, Mesh> meshes = new Dictionary<GunDesign.Shape, Mesh>();
    private static readonly Dictionary<(int, GunDesign.Finish, bool), Material> studioMaterials = new Dictionary<(int, GunDesign.Finish, bool), Material>();
    private static Cubemap studio;

    // sRGB swatches in GunFinishes order. Separate chassis, mechanisms and panel colours.
    private static readonly int[,] Paint =
    {
        { 0x444d5b, 0x68778a, 0xbcc8d4 },
        { 0x222531, 0x414956, 0x586171 },
        { 0xe0e4e7, 0x465261, 0x8997a4 },
        { 0x233968, 0x415b8a, 0xb1c4dc },
        { 0x39383b, 0xc66840, 0xec9765 },
        { 0x72afca, 0x568ba6, 0xe7f4fa },
        { 0x2b2930, 0xe6a624, 0xffda65 }
    };

    public static Color FinishColor(GunDesign.Finish finish, int skin = 0)
    {
        skin = GunFinishes.Valid(skin);
        int rgb;
        switch (finish)
        {
            case GunDesign.Finish.Graphite: rgb = Paint[skin, 0]; break;
            case GunDesign.Finish.Gunmetal: rgb = Paint[skin, 1]; break;
            case GunDesign.Finish.Ceramic: rgb = Paint[skin, 2]; break;
            case GunDesign.Finish.Steel: rgb = 0xa7b4c2; break;
            case GunDesign.Finish.Rubber: rgb = 0x24262b; break;
            default: return Color.white;
        }
        return new Color32((byte)((rgb >> 16) & 255), (byte)((rgb >> 8) & 255), (byte)(rgb & 255), 255);
    }

    public static Material FinishMaterial(GunDesign.Finish finish, int skin = 0, bool world = false)
    {
        if (finish == GunDesign.Finish.Glow) return DroneBody.GlowMaterial;
        skin = GunFinishes.Valid(skin);
        if (finish == GunDesign.Finish.Steel || finish == GunDesign.Finish.Rubber) skin = 0;
        var key = (skin, finish, world);
        if (studioMaterials.TryGetValue(key, out Material material) && material != null) return material;
        float metallic, smoothness;
        switch (finish)
        {
            case GunDesign.Finish.Graphite:
                metallic = skin == 2 ? 0f : .70f;
                smoothness = skin == 2 ? .58f : .48f;
                break;
            case GunDesign.Finish.Gunmetal:
                metallic = skin == 6 || skin == 4 ? .97f : .90f;
                smoothness = skin == 6 ? .81f : skin == 4 ? .58f : .65f;
                break;
            case GunDesign.Finish.Steel: metallic = 1f; smoothness = .72f; break;
            case GunDesign.Finish.Ceramic:
                metallic = skin == 4 || skin == 6 ? .95f : 0f;
                smoothness = skin == 6 ? .78f : skin == 4 ? .62f : .58f;
                break;
            default: metallic = 0f; smoothness = .22f; break;
        }
        Shader shader = Resources.Load<Shader>("GunStudio");
        bool supported = shader != null && shader.isSupported;
        material = supported ? new Material(shader) : new Material(DroneBody.ShellMaterial);
        material.name = "Gun " + GunFinishes.Name(skin) + " " + finish;
        material.enableInstancing = true;
        material.SetColor("_BaseColor", FinishColor(finish, skin));
        material.SetFloat("_Metallic", supported ? metallic : metallic * .55f);
        material.SetFloat("_Smoothness", smoothness);
        if (supported)
        {
            if (studio == null) studio = BuildStudio();
            material.SetTexture("_Studio", studio);
            material.SetFloat("_WorldGun", world ? 1f : 0f);
            material.SetFloat("_Brush", metallic * (skin == 4 ? 1f : skin == 6 ? .35f : .65f));
            material.SetFloat("_Panel", finish == GunDesign.Finish.Ceramic ? 1f : 0f);
        }
        studioMaterials[key] = material;
        return material;
    }

    // Bake a soft box above the gun, two strip lights and a dark horizon once. No scene captures.
    private static Cubemap BuildStudio()
    {
        const int size = 32;
        Cubemap cube = new Cubemap(size, TextureFormat.RGBA32, true)
        {
            name = "Gun studio", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
        };
        Color[] pixels = new Color[size * size];
        for (int face = 0; face < 6; face++)
        {
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) * 2f / size - 1f, v = (y + .5f) * 2f / size - 1f;
                Vector3 d;
                switch ((CubemapFace)face)
                {
                    case CubemapFace.PositiveX: d = new Vector3(1, -v, -u); break;
                    case CubemapFace.NegativeX: d = new Vector3(-1, -v, u); break;
                    case CubemapFace.PositiveY: d = new Vector3(u, 1, v); break;
                    case CubemapFace.NegativeY: d = new Vector3(u, -1, -v); break;
                    case CubemapFace.PositiveZ: d = new Vector3(u, -v, 1); break;
                    default: d = new Vector3(-u, -v, -1); break;
                }
                d.Normalize();
                float top = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.48f, .85f, d.y));
                float strip = Mathf.Clamp01(1f - Mathf.Abs(d.y - .18f + .24f * d.x) * 9f);
                float bounce = Mathf.Clamp01(1f - Mathf.Abs(d.y + .54f) * 5f);
                pixels[y * size + x] = Color.white * (.19f + .8f * top + .61f * strip)
                    + new Color(.21f, .29f, .38f) * bounce;
            }
            cube.SetPixels(pixels, (CubemapFace)face);
        }
        cube.Apply(true, true);
        return cube;
    }

    // Legacy surfaces and primitives also used by map geometry, drones and utility props.
    private static readonly Dictionary<GunDesign.Finish, Material> materials = new Dictionary<GunDesign.Finish, Material>();

    #region Materials

    // Original prop colours for non-weapon callers
    public static Color ColorOf(GunDesign.Finish finish)
    {
        switch (finish)
        {
            case GunDesign.Finish.Graphite: return new Color(0.045f, 0.047f, 0.052f);
            case GunDesign.Finish.Gunmetal: return new Color(0.075f, 0.08f, 0.09f);
            case GunDesign.Finish.Steel: return new Color(0.42f, 0.44f, 0.47f);
            case GunDesign.Finish.Rubber: return new Color(0.03f, 0.03f, 0.032f);
            case GunDesign.Finish.Ceramic: return new Color(0.5f, 0.52f, 0.55f);
            default: return Color.white;
        }
    }

    public static Material MaterialOf(GunDesign.Finish finish)
    {
        if (materials.TryGetValue(finish, out Material material) && material != null) return material;
        switch (finish)
        {
            // Glow: the drones' glowing material (an asset, so builds keep its glowing shader variant),
            // tinted per gun with a property block
            case GunDesign.Finish.Glow: material = DroneBody.GlowMaterial; break;
            case GunDesign.Finish.Graphite: material = Lit("Gun Graphite", ColorOf(finish), 0.28f, 0.35f); break;
            case GunDesign.Finish.Gunmetal: material = Lit("Gun Gunmetal", ColorOf(finish), 0.5f, 0.92f); break;
            case GunDesign.Finish.Steel: material = Lit("Gun Steel", ColorOf(finish), 0.62f, 1f); break;
            case GunDesign.Finish.Ceramic: material = Lit("Gun Ceramic", ColorOf(finish), 0.45f, 0f); break;
            default: material = Lit("Gun Rubber", ColorOf(finish), 0.12f, 0f); break;
        }
        materials[finish] = material;
        return material;
    }

    private static Material Lit(string name, Color color, float smoothness, float metallic)
    {
        // The same shader the drones' and caps' materials made in code use, which every build includes
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Material material = lit != null ? new Material(lit) : new Material(DroneBody.ShellMaterial);
        material.name = name;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", null);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        material.enableInstancing = true;
        return material;
    }

    #endregion

    #region Meshes

    public static Mesh MeshOf(GunDesign.Shape shape)
    {
        if (meshes.TryGetValue(shape, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh("Gun_" + shape);
        if (mesh != null) { meshes[shape] = mesh; return mesh; }
        switch (shape)
        {
            case GunDesign.Shape.Chamfer: mesh = Prism("Gun Chamfer", Octagon(0.16f)); break;
            case GunDesign.Shape.Cylinder: mesh = Prism("Gun Cylinder", Circle(16), smooth: true); break;
            case GunDesign.Shape.Ring: mesh = Ring("Gun Ring", 20, 8, 0.12f); break;
            default: mesh = Prism("Gun Box", new[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) }); break;
        }
        meshes[shape] = mesh;
        return mesh;
    }

    private static readonly Dictionary<GunDesign.Shape, Mesh> finished = new Dictionary<GunDesign.Shape, Mesh>();

    public static Mesh WeaponMesh(GunDesign.Shape shape)
    {
        if (shape == GunDesign.Shape.Ring) return MeshOf(shape);
        if (finished.TryGetValue(shape, out Mesh mesh) && mesh != null) return mesh;
        if (shape == GunDesign.Shape.Chamfer) mesh = Prism("Receiver", Octagon(.16f), bevelEnds: true);
        else if (shape == GunDesign.Shape.Cylinder) mesh = Prism("Barrel", Circle(16), true, true);
        else mesh = Prism("Plate", Octagon(.055f), bevelEnds: true);
        finished[shape] = mesh;
        return mesh;
    }

    // A unit square with its corners cut off by 'cut' (a share of the side), counter-clockwise
    private static Vector2[] Octagon(float cut)
    {
        float a = 0.5f, b = 0.5f - cut;
        return new[]
        {
            new Vector2(-b, -a), new Vector2(b, -a), new Vector2(a, -b), new Vector2(a, b),
            new Vector2(b, a), new Vector2(-b, a), new Vector2(-a, b), new Vector2(-a, -b),
        };
    }

    // A circle of unit diameter, counter-clockwise
    private static Vector2[] Circle(int sides)
    {
        var points = new Vector2[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = i * Mathf.PI * 2f / sides;
            points[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.5f;
        }
        return points;
    }

    // An outline (convex, counter-clockwise seen from the front, +z) extruded from z -0.5 to 0.5,
    // with both ends capped. Flat sides, or smooth ones for a cylinder.
    private static Mesh Prism(string name, Vector2[] outline, bool smooth = false, bool bevelEnds = false)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        int n = outline.Length;

        float shoulder = bevelEnds ? .47f : .5f, inset = bevelEnds ? .92f : 1f;
        // Sides
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = outline[i], p1 = outline[(i + 1) % n];
            Vector3 n0, n1;
            if (smooth)
            {
                n0 = new Vector3(p0.x, p0.y, 0f).normalized;
                n1 = new Vector3(p1.x, p1.y, 0f).normalized;
            }
            else
            {
                Vector2 edge = p1 - p0;
                n0 = n1 = new Vector3(edge.y, -edge.x, 0f).normalized;
            }
            int v = vertices.Count;
            vertices.Add(new Vector3(p0.x, p0.y, -shoulder)); normals.Add(n0);
            vertices.Add(new Vector3(p1.x, p1.y, -shoulder)); normals.Add(n1);
            vertices.Add(new Vector3(p1.x, p1.y, shoulder)); normals.Add(n1);
            vertices.Add(new Vector3(p0.x, p0.y, shoulder)); normals.Add(n0);
            // Facing outwards (Unity winds clockwise as seen from the front of a face)
            triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
            triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            if (!bevelEnds) continue;
            // Bevel both ends without moving the fitting bounds.
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 a = sign > 0 ? p0 : p1, b = sign > 0 ? p1 : p0;
                int first = vertices.Count;
                vertices.Add(new Vector3(a.x, a.y, sign * shoulder));
                vertices.Add(new Vector3(b.x, b.y, sign * shoulder));
                vertices.Add(new Vector3(b.x * inset, b.y * inset, sign * .5f));
                vertices.Add(new Vector3(a.x * inset, a.y * inset, sign * .5f));
                Vector3 bevel = Vector3.Cross(vertices[first + 1] - vertices[first], vertices[first + 2] - vertices[first]).normalized;
                for (int j = 0; j < 4; j++) normals.Add(bevel);
                triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
                triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
            }
        }

        // Caps: a fan from the middle, at the back (facing -z) and the front (facing +z)
        for (int end = 0; end < 2; end++)
        {
            float z = end == 0 ? -0.5f : 0.5f;
            Vector3 normal = new Vector3(0f, 0f, end == 0 ? -1f : 1f);
            int centre = vertices.Count;
            vertices.Add(new Vector3(0f, 0f, z)); normals.Add(normal);
            for (int i = 0; i < n; i++)
            {
                vertices.Add(new Vector3(outline[i].x * inset, outline[i].y * inset, z));
                normals.Add(normal);
            }
            for (int i = 0; i < n; i++)
            {
                int a = centre + 1 + i, b = centre + 1 + (i + 1) % n;
                if (end == 0) { triangles.Add(centre); triangles.Add(b); triangles.Add(a); }
                else { triangles.Add(centre); triangles.Add(a); triangles.Add(b); }
            }
        }

        return Finish(name, vertices, normals, triangles);
    }

    // A torus round z of unit outside diameter: 'tube' is the tube's radius (a share of the
    // diameter). Its thickness along z is 2 * tube, so a part's size z of 2 * tube keeps it round.
    private static Mesh Ring(string name, int segments, int sides, float tube)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        float radius = 0.5f - tube;
        // Scaled along z so the mesh is a unit deep: a part's size z is the ring's thickness
        float depth = 0.5f / tube;
        for (int s = 0; s <= segments; s++)
        {
            float a = s * Mathf.PI * 2f / segments;
            Vector3 round = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            for (int t = 0; t <= sides; t++)
            {
                float b = t * Mathf.PI * 2f / sides;
                Vector3 normal = round * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                Vector3 p = round * (radius + tube * Mathf.Cos(b)) + Vector3.forward * (tube * Mathf.Sin(b) * depth);
                vertices.Add(p);
                normals.Add(normal.normalized);
            }
        }
        int row = sides + 1;
        for (int s = 0; s < segments; s++)
        {
            for (int t = 0; t < sides; t++)
            {
                int a = s * row + t, b = (s + 1) * row + t;
                triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                triangles.Add(b); triangles.Add(b + 1); triangles.Add(a + 1);
            }
        }
        return Finish(name, vertices, normals, triangles);
    }

    private static Mesh Finish(string name, List<Vector3> vertices, List<Vector3> normals, List<int> triangles)
    {
        Mesh mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);
        return mesh;
    }

    #endregion
}
