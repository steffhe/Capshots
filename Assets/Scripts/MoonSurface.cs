using UnityEngine;
using UnityEngine.SceneManagement;

// The lunar surface round the Prototype station, built by MapLook when the scene loads: one mesh
// in rings out to 900 m (fine near the station, coarse far away), flat just under the station's
// deck, rolling further out, pitted with craters and rising to ridges at the horizon. Grey regolith
// (MapSurface). Seeded, so it is the same every time; scenery only (no collider,
// so bots' navigation and shots ignore it), local on every peer. The dust is darker in broad plains and
// crater floors and paler on fresh rims (vertex colours), with boulders in the same mesh, so all of it
// is one draw. A map with rooms below ground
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
    internal static string MeshKey(Vector2 hole) => "Moon2_" + Hash128.Compute(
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
        Color32[] tones = new Color32[vertices.Length];
        for (int ring = 0; ring <= Rings; ring++)
        {
            float r = Inner * Mathf.Pow(Outer / Inner, ring / (float)Rings);
            for (int s = 0; s <= Segments; s++)
            {
                float angle = s * Mathf.PI * 2f / Segments;
                float x = Mathf.Cos(angle) * r, z = Mathf.Sin(angle) * r;
                int i = ring * columns + s;
                vertices[i] = new Vector3(x, Height(x, z, craters), z);
                tones[i] = Tone(x, z, craters);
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

        var points = new System.Collections.Generic.List<Vector3>(vertices);
        var colors = new System.Collections.Generic.List<Color32>(tones);
        AddBoulders(points, colors, triangles, craters, hole);
        Mesh mesh = new Mesh { name = "Moon Surface" };
        mesh.SetVertices(points);
        mesh.SetColors(colors);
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

    // How pale the dust is: broad dark plains, mottling, and craters with bright rims and dark floors
    private static Color32 Tone(float x, float z, Crater[] craters)
    {
        float tone = 0.86f + (Fbm(x * 0.004f + 50f, z * 0.004f) - 0.5f) * 0.5f + (Fbm(x * 0.04f + 20f, z * 0.04f) - 0.5f) * 0.22f;
        foreach (Crater c in craters)
        {
            float dx = x - c.centre.x, dz = z - c.centre.y;
            float k = Mathf.Sqrt(dx * dx + dz * dz) / c.radius;
            if (k > 2.2f) continue;
            float edge = (k - 1f) / 0.3f;
            tone += 0.14f * Mathf.Exp(-edge * edge) - 0.12f * Mathf.Clamp01(1f - k * 1.2f);
        }
        byte b = (byte)(Mathf.Clamp(tone, 0.55f, 1f) * 255f);
        return new Color32(b, b, b, 255);
    }

    private const int Boulders = 280;
    // An icosahedron
    private static readonly int[] BoulderFaces = { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
        3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };

    // Scattered rocks, half sunk, with flat faces: small ones near the station, large ones far out
    private static void AddBoulders(System.Collections.Generic.List<Vector3> points, System.Collections.Generic.List<Color32> colors,
        System.Collections.Generic.List<int> triangles, Crater[] craters, Vector2 hole)
    {
        const float t = 1.618f;
        Vector3[] corners = { new(-1,t,0), new(1,t,0), new(-1,-t,0), new(1,-t,0), new(0,-1,t), new(0,1,t), new(0,-1,-t), new(0,1,-t), new(t,0,-1), new(t,0,1), new(-t,0,-1), new(-t,0,1) };
        System.Random random = new System.Random(Seed + 1);
        float Next(float from, float to) => from + (to - from) * (float)random.NextDouble();
        var shape = new Vector3[corners.Length];
        for (int n = 0; n < Boulders; n++)
        {
            float angle = Next(0f, Mathf.PI * 2f), distance = 62f + 330f * Mathf.Pow(Next(0f, 1f), 1.6f);
            // Mostly small, with a big one now and then
            float size = Mathf.Lerp(0.35f, 1.5f, Mathf.Pow(Next(0f, 1f), 3f)) * (1f + distance / 80f);
            float x = Mathf.Cos(angle) * distance, z = Mathf.Sin(angle) * distance;
            Quaternion turn = Quaternion.Euler(Next(0f, 360f), Next(0f, 360f), 0f);
            Vector3 stretch = new Vector3(Next(0.8f, 1.3f), Next(0.55f, 0.85f), Next(0.8f, 1.2f)) * size;
            float pale = Next(0.7f, 0.95f);
            for (int i = 0; i < shape.Length; i++) shape[i] = Vector3.Scale(turn * corners[i].normalized * Next(0.75f, 1.15f), stretch);
            if (InHole(new Vector3(x, 0f, z), hole + Vector2.one * 6f)) continue;
            var centre = new Vector3(x, Height(x, z, craters) + stretch.y * 0.25f, z);
            foreach (int corner in BoulderFaces)
            {
                Vector3 p = shape[corner];
                triangles.Add(points.Count);
                points.Add(centre + p);
                // Darker towards the ground
                byte b = (byte)(255f * pale * Mathf.Lerp(0.6f, 1f, Mathf.InverseLerp(-stretch.y * 0.4f, stretch.y * 0.6f, p.y)));
                colors.Add(new Color32(b, b, b, 255));
            }
        }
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

    // Grey dust from the maps' shared surfaces, toned by the mesh's vertex colours
    private static Material RegolithMaterial()
    {
        if (material != null) return material;
        Color grey = new Color(0.58f, 0.59f, 0.61f);
        if (MapSurface.Supported) material = MapSurface.Shaded(MapSurface.Create("regolith", grey, 0.04f, 0f, false));
        else
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", grey * 0.85f);
            material.SetFloat("_Smoothness", 0.04f);
            ToonLook.Follow(material, false);
        }
        material.name = "Regolith";
        return material;
    }
}
