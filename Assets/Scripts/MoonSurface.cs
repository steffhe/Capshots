using UnityEngine;
using UnityEngine.SceneManagement;

// The lunar surface round the Prototype station, built by MapLook when the scene loads: one mesh
// in rings out to 900 m (fine near the station, coarse far away), flat just under the station's
// deck, rolling further out, pitted with craters and rising to ridges at the horizon. Grey regolith
// with a generated grain texture. Seeded, so it is the same every time; scenery only (no collider,
// so bots' navigation and shots ignore it), local on every peer. A map with rooms below ground
// (Containment 09) leaves a rectangle under itself out of the mesh, so the surface doesn't cover its pits.
public static class MoonSurface
{
    private const float Inner = 25f, Outer = 900f;
    private const int Rings = 72, Segments = 192;
    // The station's square (Tools/PrototypeMap: the playable square is -40..40, its edge walls 41)
    private const float StationHalf = 42f;
    private const float Base = -0.35f;
    private const int Seed = 1969;

    private struct Crater
    {
        public Vector2 centre;
        public float radius, depth, rim;
    }

    public static void Build(Scene scene) => Build(scene, Vector3.zero);

    // Centred on position instead of the station's origin (the main menu's backdrop, MenuStation);
    // quads wholly inside |x| < hole.x and |z| < hole.y are left out
    private static readonly System.Collections.Generic.Dictionary<Vector2, Mesh> cached = new();
    internal static string MeshKey(Vector2 hole) => "Moon_" + Hash128.Compute(
        hole.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "_" +
        hole.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

    internal static Mesh GetMesh(Vector2 hole, bool useCache = true)
    {
        if (useCache && cached.TryGetValue(hole, out Mesh ready) && ready != null) return ready;
        if (useCache)
        {
            Mesh baked = ProceduralAssets.Mesh(MeshKey(hole));
            if (baked != null) { cached[hole] = baked; return baked; }
        }
        Crater[] craters = MakeCraters();

        int columns = Segments + 1;
        Vector3[] vertices = new Vector3[(Rings + 1) * columns];
        Vector2[] uvs = new Vector2[vertices.Length];
        for (int ring = 0; ring <= Rings; ring++)
        {
            float r = Inner * Mathf.Pow(Outer / Inner, ring / (float)Rings);
            for (int s = 0; s <= Segments; s++)
            {
                float angle = s * Mathf.PI * 2f / Segments;
                float x = Mathf.Cos(angle) * r, z = Mathf.Sin(angle) * r;
                int i = ring * columns + s;
                vertices[i] = new Vector3(x, Height(x, z, craters), z);
                uvs[i] = new Vector2(x, z) / 12f;
            }
        }

        var triangles = new System.Collections.Generic.List<int>(Rings * Segments * 6);
        for (int ring = 0; ring < Rings; ring++)
        {
            for (int s = 0; s < Segments; s++)
            {
                int a = ring * columns + s, b = a + 1, c = a + columns, d = c + 1;
                if (InHole(vertices[a], hole) && InHole(vertices[b], hole) && InHole(vertices[c], hole) && InHole(vertices[d], hole))
                    continue;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(b); triangles.Add(d); triangles.Add(c);
            }
        }

        Mesh mesh = new Mesh { name = "Moon Surface", vertices = vertices, uv = uvs };
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (useCache)
        {
            mesh.UploadMeshData(true);
            cached[hole] = mesh;
        }
        return mesh;
    }

    public static GameObject Build(Scene scene, Vector3 position, Vector2 hole = default)
    {
        Mesh mesh = GetMesh(hole);
        GameObject go = new GameObject("Moon Surface", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(go, scene);
        go.layer = LayerMask.NameToLayer("Default");
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = RegolithMaterial();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.transform.position = position;
        return go;
    }

    private static bool InHole(Vector3 v, Vector2 hole) => Mathf.Abs(v.x) < hole.x && Mathf.Abs(v.z) < hole.y;

    private static float Height(float x, float z, Crater[] craters)
    {
        float r = Mathf.Sqrt(x * x + z * z);
        float square = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
        // Flat under and just round the station, so it sits on the ground with no gaps
        float open = Smooth(StationHalf + 4f, StationHalf + 80f, square);

        float rolling = (Fbm(x * 0.005f, z * 0.005f) - 0.5f) * 14f + (Fbm(x * 0.03f + 7f, z * 0.03f) - 0.5f) * 1.6f;
        float pits = 0f;
        foreach (Crater c in craters)
        {
            float dx = x - c.centre.x, dz = z - c.centre.y;
            float k = Mathf.Sqrt(dx * dx + dz * dz) / c.radius;
            if (k > 1.8f) continue;
            if (k < 1f) pits -= c.depth * (1f - k * k);
            float edge = (k - 1f) / 0.25f;
            pits += c.rim * Mathf.Exp(-edge * edge);
        }
        // Ridges at the horizon, so the edge of the world is hills against the stars
        float ridge = Smooth(420f, 820f, r) * (35f + Fbm(x * 0.004f + 3f, z * 0.004f) * 70f);
        // Rises a little toward the open ground, so the station reads as set into a levelled pad
        float pad = Smooth(StationHalf + 2f, StationHalf + 30f, square) * 0.6f;
        return Base + pad + open * (rolling + pits) + ridge;
    }

    private static Crater[] MakeCraters()
    {
        System.Random random = new System.Random(Seed);
        Crater[] craters = new Crater[70];
        for (int i = 0; i < craters.Length; i++)
        {
            float size = (float)random.NextDouble();
            float radius = 5f + 70f * size * size * size;
            Vector2 centre;
            do
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float distance = 70f + (float)random.NextDouble() * 480f;
                centre = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            }
            while (Mathf.Max(Mathf.Abs(centre.x), Mathf.Abs(centre.y)) - radius * 1.8f < StationHalf + 20f);
            craters[i] = new Crater { centre = centre, radius = radius, depth = radius * 0.22f, rim = radius * 0.07f };
        }
        return craters;
    }

    private static float Smooth(float from, float to, float value)
    {
        float t = Mathf.Clamp01((value - from) / (to - from));
        return t * t * (3f - 2f * t);
    }

    private static float Fbm(float x, float z)
    {
        float sum = 0f, amplitude = 0.5f;
        for (int i = 0; i < 4; i++)
        {
            sum += Mathf.PerlinNoise(x + 31.7f * i, z - 12.3f * i) * amplitude;
            x *= 2.03f;
            z *= 2.03f;
            amplitude *= 0.5f;
        }
        return sum / 0.9375f;
    }

    private static Material material;

    // URP Lit in the palette's neutral grey, with a grain of darker and lighter specks
    private static Material RegolithMaterial()
    {
        if (material != null) return material;
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        material = new Material(lit) { name = "Regolith" };
        material.SetColor("_BaseColor", new Color(0.56f, 0.57f, 0.59f));
        material.SetFloat("_Smoothness", 0.04f);

        const int size = 128;
        Texture2D grain = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Regolith Grain", wrapMode = TextureWrapMode.Repeat };
        System.Random random = new System.Random(Seed);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // Soft mottling plus a few specks; tiles seamlessly by sampling the noise on a torus
                float u = x / (float)size * Mathf.PI * 2f, v = y / (float)size * Mathf.PI * 2f;
                float mottle = Mathf.PerlinNoise(3f + Mathf.Cos(u) * 1.5f, 3f + Mathf.Sin(u) * 1.5f + Mathf.Cos(v) * 1.5f + Mathf.Sin(v) * 1.5f);
                float speck = (float)random.NextDouble();
                float value = 0.82f + mottle * 0.18f + (speck > 0.97f ? 0.1f : speck < 0.03f ? -0.12f : 0f);
                byte b = (byte)Mathf.Clamp(value * 255f, 0f, 255f);
                pixels[y * size + x] = new Color32(b, b, b, 255);
            }
        }
        grain.SetPixels32(pixels);
        grain.Apply(true, true);
        material.SetTexture("_BaseMap", grain);
        return ToonLook.Follow(material, false);
    }
}
