using System.Collections.Generic;
using UnityEngine;

// One cached set per unlocked finish, shared across cameras. Team energy always uses DroneGlow.
public static class GunParts
{
    private static readonly Dictionary<GunDesign.Shape, Mesh> meshes = new Dictionary<GunDesign.Shape, Mesh>();
    private static readonly Dictionary<(int, GunDesign.Finish, bool, bool), Material> studioMaterials = new Dictionary<(int, GunDesign.Finish, bool, bool), Material>();
    private static Cubemap studio;

    // One row per GunFinishes ID: chassis (Graphite), mechanisms (Gunmetal), panels (Ceramic),
    // accents such as rails, trigger and barrel (Steel), and grips (Rubber).
    // Each surface is an sRGB colour with its metallic and smoothness; metals keep almost no diffuse.
    private struct Surface
    {
        public int rgb;
        public float metallic, smoothness;
        public Surface(int rgb, float metallic, float smoothness) { this.rgb = rgb; this.metallic = metallic; this.smoothness = smoothness; }
    }

    private static readonly Surface[,] Surfaces =
    {
        // Titanium: bead-blasted grey alloy, polished titanium accents
        { new Surface(0x4a5361, .85f, .80f), new Surface(0x6f7d8f, .95f, .78f), new Surface(0xbcc8d4, 0f, .70f), new Surface(0xa7b4c2, 1f, .86f), new Surface(0x24262b, 0f, .22f) },
        // Onyx: polished black stone, dark chrome mechanisms, gold accents like its veins
        { new Surface(0x15161b, .10f, .97f), new Surface(0x3d4450, .95f, .84f), new Surface(0x3a3f4c, .05f, .90f), new Surface(0xd9b26a, 1f, .92f), new Surface(0x121317, 0f, .32f) },
        // Ceramic: white glaze, chrome mechanisms, matte bisque grips
        { new Surface(0xe6e9ec, 0f, .97f), new Surface(0x9aa3ad, 1f, .90f), new Surface(0xb5bfc9, 0f, .92f), new Surface(0xd4dbe2, 1f, .94f), new Surface(0xcfd3d8, 0f, .45f) },
        // Midnight: blue anodized aluminium
        { new Surface(0x233968, .85f, .90f), new Surface(0x41609a, .95f, .82f), new Surface(0xb1c4dc, 0f, .72f), new Surface(0x8299c2, 1f, .88f), new Surface(0x1a2442, .20f, .32f) },
        // Copper: satin copper body, polished copper mechanisms and accents, walnut grips
        { new Surface(0x9a5233, 1f, .92f), new Surface(0xd77a4c, 1f, .86f), new Surface(0xeb9b6c, 1f, .80f), new Surface(0xf2ad85, 1f, .93f), new Surface(0x3a221a, 0f, .46f) },
        // Arctic: frosted ice-blue alloy, white panels, deep glacier blue grips
        { new Surface(0x72afca, .85f, .85f), new Surface(0x5a90ac, .95f, .80f), new Surface(0xe7f4fa, 0f, .86f), new Surface(0xbfdeec, 1f, .90f), new Surface(0x2a5580, .10f, .34f) },
        // Gold: the same polished, engraved gold on every part, grips too
        { new Surface(0xf0b840, 1f, .94f), new Surface(0xf0b840, 1f, .94f), new Surface(0xf0b840, 1f, .94f), new Surface(0xf0b840, 1f, .94f), new Surface(0xf0b840, 1f, .94f) },
        // Afterburn: vermilion enamel, smoked steel, porcelain panels and amber rails
        { new Surface(0xe33721, .12f, .90f), new Surface(0x45252a, .85f, .78f), new Surface(0xfff1dd, 0f, .88f), new Surface(0xff981f, .82f, .92f), new Surface(0x281f24, 0f, .30f) },
        // Supernova, Black Ice and Kintsugi: the same patterns as the drone skins (GunFinishes.Coats)
        { new Surface(0x492683,.87f,.94f), new Surface(0x30234d,.8f,.8f), new Surface(0x8157cb,.75f,.92f), new Surface(0x83dde8,.95f,.9f), new Surface(0x3f2a80,0f,.3f) },
        { new Surface(0x101d2d,.62f,.96f), new Surface(0x273b50,.9f,.83f), new Surface(0x132738,.6f,.94f), new Surface(0x62dcef,.88f,.9f), new Surface(0x1f4358,0f,.28f) },
        { new Surface(0xf6f1e6,.08f,.87f), new Surface(0xa8742c,1f,.8f), new Surface(0xfffaf1,.04f,.91f), new Surface(0xe9ae45,1f,.93f), new Surface(0xc8912f,1f,.5f) }
    };

    // How strongly each finish shows brushed grain on its metals.
    private static readonly float[] Brush = { .55f, .25f, .30f, .45f, .65f, .40f, .25f, .35f, .12f, .08f, .18f };

    private static int Role(GunDesign.Finish finish)
    {
        switch (finish)
        {
            case GunDesign.Finish.Graphite: return 0;
            case GunDesign.Finish.Gunmetal: return 1;
            case GunDesign.Finish.Ceramic: return 2;
            case GunDesign.Finish.Steel: return 3;
            case GunDesign.Finish.Rubber: return 4;
            default: return -1;
        }
    }

    public static Color FinishColor(GunDesign.Finish finish, int skin = 0)
    {
        int role = Role(finish);
        if (role < 0) return Color.white;
        int rgb = Surfaces[GunFinishes.Valid(skin), role].rgb;
        return new Color32((byte)((rgb >> 16) & 255), (byte)((rgb >> 8) & 255), (byte)(rgb & 255), 255);
    }

    // merged: for a mesh made by Merge
    public static Material FinishMaterial(GunDesign.Finish finish, int skin = 0, bool world = false, bool merged = false)
    {
        if (finish == GunDesign.Finish.Glow) return DroneBody.GlowMaterial;
        skin = GunFinishes.Valid(skin);
        var key = (skin, finish, world, merged);
        if (studioMaterials.TryGetValue(key, out Material material) && material != null) return material;
        int role = Role(finish);
        Surface surface = role >= 0 ? Surfaces[skin, role] : new Surface(0x24262b, 0f, .22f);
        float metallic = surface.metallic, smoothness = surface.smoothness;
        // Keep the skin's hue on the overmould but separate it from the polished chassis, unless the pattern covers it too
        GunFinishes.Coat coat = GunFinishes.CoatOf(skin);
        bool coated = role >= 0 && (coat.Roles & 1 << role) != 0;
        if (finish == GunDesign.Finish.Rubber && !coated)
        {
            metallic *= .22f;
            smoothness = Mathf.Min(smoothness, .32f);
        }
        material = StudioMaterial("Gun " + GunFinishes.Name(skin) + " " + finish, metallic, smoothness, world);
        bool supported = material != null;
        if (!supported)
        {
            material = new Material(DroneBody.ShellMaterial) { name = "Gun " + GunFinishes.Name(skin) + " " + finish, enableInstancing = true };
            material.SetFloat("_Metallic", metallic * .55f);
            material.SetFloat("_Smoothness", smoothness);
        }
        material.SetColor("_BaseColor", FinishColor(finish, skin));
        if (supported)
        {
            if (coated)
                Lay(material, FinishPattern(skin), coat.Tiling, false, coat.InkMetal, coat.InkGlow, coat.Film);
            material.SetFloat("_Brush", metallic * Brush[skin]);
            material.SetFloat("_Grip", finish == GunDesign.Finish.Rubber && !coated ? 1f : 0f);
            material.SetFloat("_Panel", finish == GunDesign.Finish.Ceramic ? 1f : 0f);
            material.SetFloat("_Merged", merged ? 1f : 0f);
        }
        studioMaterials[key] = material;
        return material;
    }

    private static readonly Dictionary<int, Texture2D> finishPatterns = new Dictionary<int, Texture2D>();

    private static Texture2D FinishPattern(int skin)
    {
        if (finishPatterns.TryGetValue(skin, out Texture2D texture) && texture != null) return texture;
        GunFinishes.Coat coat = GunFinishes.CoatOf(skin);
        const int size = 256;
        return finishPatterns[skin] = PatternTexture("Gun Finish " + GunFinishes.Name(skin), size, SurfacePatterns.Cover(coat.Pattern, size, coat.Seed, coat.InkRgb, coat.Ink2Rgb));
    }

    internal static Texture2D PatternTexture(string name, int size, Color32[] pixels)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4
        };
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    // Lays a pattern (SurfacePatterns.Cover) over a studio material's paint. byUv: by the mesh's uv, for drones
    internal static void Lay(Material material, Texture2D pattern, float tiling, bool byUv, float inkMetal, float inkGlow, float film)
    {
        material.SetFloat("_Coating", 1f);
        material.SetTexture("_Pattern", pattern);
        material.SetFloat("_PatternTiling", tiling);
        material.SetFloat("_PatternUV", byUv ? 1f : 0f);
        material.SetFloat("_InkMetal", inkMetal);
        material.SetFloat("_InkGlow", inkGlow);
        material.SetFloat("_Film", film);
    }

    // A material on the studio shader (Resources/GunStudio): polished surfaces reflect a baked soft box
    // instead of the scene's environment, which is too dark on most maps for metal to read as metal.
    // world: lit by the scene's lights and shadows (a gun in the world, a drone) rather than the fixed
    // key of the viewmodel and previews. Null where the shader isn't supported.
    internal const string StudioShaderName = "Capshots/GunStudio";

    internal static Material StudioMaterial(string name, float metallic, float smoothness, bool world)
    {
        Shader shader = Resources.Load<Shader>("GunStudio");
        if (shader == null || !shader.isSupported) return null;
        if (studio == null) studio = BuildStudio();
        Material material = new Material(shader) { name = name, enableInstancing = true };
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        material.SetTexture("_Studio", studio);
        material.SetFloat("_WorldGun", world ? 1f : 0f);
        return ToonLook.Follow(material, true);
    }

    // Bake a soft box above the gun, two strip lights and a dark horizon once. No scene captures.
    private static Cubemap BuildStudio()
    {
        const int size = 128;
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
                float top = Mathf.SmoothStep(0f, 1f,
    Mathf.InverseLerp(.55f, .80f, d.y));

float strip = Mathf.Clamp01(
    1f - Mathf.Abs(d.y - .18f + .24f * d.x) * 12f);

float bounce = Mathf.Clamp01(
    1f - Mathf.Abs(d.y + .54f) * 7f);

pixels[y * size + x] =
    Color.white * (.10f + .90f * top + .85f * strip)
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
        return ToonLook.Follow(material, true);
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

    // Each pair is (axial position, radius multiplier). Cut into the unit envelope so
    // sights, floating parts and morph endpoints still fit. No extra renderers or materials.
    internal enum Cut { Receiver, Sleeve, Slide, Coupling, Barrel, Pump }
    private static readonly Dictionary<Cut, Mesh> machined = new();

    internal static Mesh CloseMesh(GunDesign.Part part, GunSatelliteLayout.Form form)
    {
        Cut cut;
        switch (part.name)
        {
            case "Receiver Rear": cut = Cut.Receiver; break;
            case "Shroud": cut = form == GunSatelliteLayout.Form.Tight ? Cut.Slide : Cut.Sleeve; break;
            case "Spindle" when form == GunSatelliteLayout.Form.Rail: cut = Cut.Barrel; break;
            case "Spindle" when form == GunSatelliteLayout.Form.Orbit: cut = Cut.Coupling; break;
            case "Foregrip" when form == GunSatelliteLayout.Form.Fan: cut = Cut.Pump; break;
            default: return WeaponMesh(part.shape);
        }
        return ProfileMesh(cut);
    }

    internal static Mesh ProfileMesh(Cut cut)
    {
        if (machined.TryGetValue(cut, out Mesh mesh) && mesh != null) return mesh;

        var profile = new List<Vector2> { new Vector2(-.47f, 1f) };
        void Recess(float z, float halfWidth, float depth)
        {
            profile.Add(new Vector2(z - halfWidth, 1f));
            profile.Add(new Vector2(z - halfWidth * .55f, 1f - depth));
            profile.Add(new Vector2(z + halfWidth * .55f, 1f - depth));
            profile.Add(new Vector2(z + halfWidth, 1f));
        }
        switch (cut)
        {
            case Cut.Receiver: Recess(-.29f, .044f, .065f); break;
            case Cut.Slide: Recess(.22f, .056f, .08f); break;
            case Cut.Sleeve:
                Recess(-.425f, .023f, .065f);
                Recess(.385f, .024f, .07f);
                break;
            case Cut.Coupling: Recess(-.23f, .095f, .22f); break;
            case Cut.Barrel:
                Recess(-.23f, .026f, .18f);
                Recess(.34f, .028f, .18f);
                break;
            case Cut.Pump:
                for (int i = -2; i <= 2; i++) Recess(i * .16f, .045f, .13f);
                break;
        }
        profile.Add(new Vector2(.47f, 1f));
        bool round = cut == Cut.Barrel || cut == Cut.Coupling;
        mesh = Prism("Machined " + cut, round ? Circle(16) : Octagon(.16f), round, true, profile);
        machined[cut] = mesh;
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
    private static Mesh Prism(string name, Vector2[] outline, bool smooth = false, bool bevelEnds = false, List<Vector2> profile = null)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var triangles = new List<int>();
        int n = outline.Length;
        // Four vertices per span and bevel, then two capped ends. Caps and bevels have no cavity.
        int spans = profile == null ? 1 : profile.Count - 1;
        Vector2[] cavity = profile == null ? null : new Vector2[4 * n * (spans + 2) + 2 * (n + 1)];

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
            for (int j = 0; j < spans; j++)
            {
                Vector2 from = profile == null ? new Vector2(-shoulder, 1f) : profile[j];
                Vector2 to = profile == null ? new Vector2(shoulder, 1f) : profile[j + 1];
                int v = vertices.Count;
                if (cavity != null)
                {
                    cavity[v].x = cavity[v + 1].x = Mathf.Clamp01((1f - from.y) * 14f);
                    cavity[v + 2].x = cavity[v + 3].x = Mathf.Clamp01((1f - to.y) * 14f);
                }
                vertices.Add(new Vector3(p0.x * from.y, p0.y * from.y, from.x));
                vertices.Add(new Vector3(p1.x * from.y, p1.y * from.y, from.x));
                vertices.Add(new Vector3(p1.x * to.y, p1.y * to.y, to.x));
                vertices.Add(new Vector3(p0.x * to.y, p0.y * to.y, to.x));
                Vector3 a = n0, b = n1;
                if (from.y != to.y)
                {
                    // Preserve a smooth circumference on the turned collars and hard flats on the housing.
                    float slope = (from.y - to.y) / (to.x - from.x);
                    a = new Vector3(n0.x, n0.y, slope * (p0.x * n0.x + p0.y * n0.y)).normalized;
                    b = new Vector3(n1.x, n1.y, slope * (p1.x * n1.x + p1.y * n1.y)).normalized;
                }
                normals.Add(a); normals.Add(b); normals.Add(b); normals.Add(a);
                triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            }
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

        return Finish(name, vertices, normals, triangles, cavity);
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

    // Several parts as one mesh. GunStudio draws brushing, tread, seams and coatings from a point's place in
    // its own part, so that goes along in UV4 (xyz) with the recess depth (w), and its part's size in UV3, for materials with _Merged on.
    internal static Mesh Merge(string name, List<(Mesh mesh, Matrix4x4 pose)> pieces)
    {
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var places = new List<Vector4>();
        var sizes = new List<Vector3>();
        var triangles = new List<int>();
        foreach ((Mesh mesh, Matrix4x4 pose) in pieces)
        {
            int start = vertices.Count;
            Vector3[] points = mesh.vertices, directions = mesh.normals;
            Vector2[] cavity = mesh.uv4;
            // Parts are stretched, so their normals need the inverse transpose
            Matrix4x4 turn = pose.inverse.transpose;
            Vector3 size = new Vector3(pose.GetColumn(0).magnitude, pose.GetColumn(1).magnitude, pose.GetColumn(2).magnitude);
            for (int i = 0; i < points.Length; i++)
            {
                vertices.Add(pose.MultiplyPoint3x4(points[i]));
                normals.Add(turn.MultiplyVector(directions[i]).normalized);
                places.Add(new Vector4(points[i].x, points[i].y, points[i].z, cavity.Length > i ? cavity[i].x : 0f));
                sizes.Add(size);
            }
            foreach (int corner in mesh.triangles) triangles.Add(start + corner);
        }
        Mesh merged = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        merged.SetVertices(vertices);
        merged.SetNormals(normals);
        merged.SetUVs(2, sizes);
        merged.SetUVs(3, places);
        merged.SetTriangles(triangles, 0);
        merged.RecalculateBounds();
        return merged;
    }

    private static Mesh Finish(string name, List<Vector3> vertices, List<Vector3> normals, List<int> triangles, Vector2[] cavity = null)
    {
        Mesh mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        if (cavity != null) mesh.uv4 = cavity;
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);
        return mesh;
    }

    #endregion
}
