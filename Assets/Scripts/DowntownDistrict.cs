using System.Collections.Generic;
using TMPro;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Shared world-space sign styling (Downtown's aerospace backdrop, Test Site 07 sector signs).
// The playable district is now authored in Resources/Maps/Downtown.txt.
public static class DowntownDistrict
{
    private static readonly Color Light = new Color(0.89f, 0.91f, 0.933f);

    internal static TextMeshPro WorldLabel(Transform parent, string label, Vector3 position, Quaternion rotation, float width, float height)
    {
        var go = new GameObject("District Sign " + label);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, rotation);
        var text = go.AddComponent<TextMeshPro>();
        UITheme.SetWorldFont(text);
        text.text = label;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.fontSizeMax = height * 10f;
        text.fontSizeMin = height * 0.5f;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Truncate;
        text.color = Light;
        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        return text;
    }
    // Decorative meshes are combined by material. Solid tree trunks, planters and cover stay in
    // Downtown.txt, so physics and networked glass are unchanged.
    public static void Build(Scene scene)
    {
        var root = new GameObject("Downtown landscape details");
        SceneManager.MoveGameObjectToScene(root, scene);
        var palette = new Dictionary<Color, DetailBatch>();
        DetailBatch ColorBatch(Color color)
        {
            if (!palette.TryGetValue(color, out DetailBatch batch)) palette[color] = batch = new DetailBatch();
            return batch;
        }
        Color foliage = new Color(.28f, .43f, .30f), leaf = new Color(.43f, .58f, .35f), bright = new Color(.53f, .64f, .39f);
        Color dark = new Color(.11f, .16f, .21f), steel = new Color(.49f, .56f, .62f), blue = new Color(.30f, .48f, .61f);
        int treeIndex = 0;
        foreach (var tree in new[] {new Vector3(-2.75f, 1f, 27.25f), new Vector3(.75f, 1.1f, 32.5f), new Vector3(.75f, .8f, 26.7f), new Vector3(-2.75f, .92f, 33.3f)})
        {
            float size = tree.y;
            Vector3 pos = new Vector3(tree.x, 0f, tree.z);
            // Three interlocking crowns of rounded lobes and two bushes at the foot (FoliageMesh)
            ColorBatch(foliage).Crown(pos + new Vector3(-.3f, 3.5f, .12f), new Vector3(1.04f * size, .86f, .94f * size), treeIndex * 19 + 2);
            ColorBatch(leaf).Crown(pos + new Vector3(.33f, 3.91f, -.17f), new Vector3(.94f * size, 1.03f, 1f * size), treeIndex * 19 + 6);
            ColorBatch(bright).Crown(pos + new Vector3(-.08f, 4.42f, .19f), new Vector3(.67f * size, .63f, .72f * size), treeIndex * 19 + 11);
            ColorBatch(foliage).Crown(pos + new Vector3(.43f, .68f, .24f), new Vector3(.36f, .24f, .33f), treeIndex * 13 + 4);
            ColorBatch(leaf).Crown(pos + new Vector3(-.4f, .68f, -.32f), new Vector3(.34f, .23f, .31f), treeIndex * 13 + 7);
            treeIndex++;
        }
        // Round tyres and hubs make the existing cargo vehicles read as vans, not solid boxes.
        foreach (var van in new[] {new Vector3(-8.6f, 0f, -7.5f), new Vector3(5.1f, 0f, 60.3f)})
            foreach (float side in new[]{-1f, 1f})
                foreach (float z in new[]{-1.25f, 1.38f})
                {
                    Vector3 at = van + new Vector3(side * 1.16f, .42f, z);
                    ColorBatch(dark).Cylinder(at, Vector3.right, .39f, .31f, 12);
                    ColorBatch(steel).Cylinder(at + Vector3.right * side * .17f, Vector3.right, .19f, .05f, 10);
                }

        // Cargo vehicle hardware: contrasting headlamps, tail lights and inset side handles.
        Color lamp = new Color(.87f, .90f, .93f), brake = new Color(.75f, .20f, .16f);
        foreach (var van in new[] {new Vector3(-8.6f, 0f, -7.5f), new Vector3(5.1f, 0f, 60.3f)})
        {
            foreach (float side in new[]{-1f, 1f})
            {
                ColorBatch(dark).Cylinder(van + new Vector3(side * 1.18f, 1.15f, .40f), Vector3.right, .065f, .055f, 8);
                ColorBatch(lamp).Cylinder(van + new Vector3(side * .73f, .80f, 1.83f), Vector3.forward, .15f, .055f, 10);
                ColorBatch(brake).Cylinder(van + new Vector3(side * .81f, .91f, -1.83f), Vector3.forward, .12f, .05f, 10);
            }
        }

        // U-shaped bicycle parking rails near the café and curved rooftop antenna dishes.
        foreach (float z in new[]{34.8f, 35.7f, 36.6f})
        {
            Vector3 origin = new Vector3(-24.1f, .14f, z);
            ColorBatch(steel).Cylinder(origin + new Vector3(-.36f, .40f, 0f), Vector3.up, .055f, .8f, 8);
            ColorBatch(steel).Cylinder(origin + new Vector3(.36f, .40f, 0f), Vector3.up, .055f, .8f, 8);
            ColorBatch(steel).Cylinder(origin + Vector3.up * .8f, Vector3.right, .055f, .72f, 8);
        }
        foreach (var at in new[]{new Vector3(17.5f, 5.95f, 54.7f), new Vector3(13.2f, 11f, 29.15f), new Vector3(-23.8f, 11.8f, 51.15f)})
        {
            Vector3 axis = new Vector3(.35f, .8f, -.48f).normalized;
            ColorBatch(steel).Dish(at, axis, .9f, .22f);
            ColorBatch(blue).Cylinder(at + axis * .36f, axis, .09f, .5f, 10);
            ColorBatch(dark).Ellipsoid(at + axis * .65f, Vector3.one * .12f, 17);
        }
        var leaves = MapSurface.Foliage(foliage, leaf, bright);
        foreach (var entry in palette)
            entry.Value.Build(root.transform, entry.Key, leaves.TryGetValue(entry.Key, out Material swaying) ? swaying : null);
        // Domination markers come from the y lines in Downtown.txt (OfficeMap)
    }

    private sealed class DetailBatch
    {
        private readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();
        private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < .000001f) return;
            if (Vector3.Dot(normal, outward) < 0f) {Vector3 swap = b; b = c; c = swap; normal = -normal; }
            normal.Normalize(); int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(normal); normals.Add(normal); normals.Add(normal);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        }
        public void Crown(Vector3 centre, Vector3 radii, int seed)
        {
            var crown = new FoliageMesh();
            crown.Crown(centre, radii, 5, seed);
            int start = vertices.Count;
            vertices.AddRange(crown.points); normals.AddRange(crown.normals);
            foreach (int t in crown.triangles) triangles.Add(start + t);
        }
        public void Ellipsoid(Vector3 centre, Vector3 scale, int seed)
        {
            const int rings = 5, sides = 10;
            var grid = new Vector3[rings + 1, sides];
            var random = new System.Random(seed);
            for (int j = 0; j <= rings; j++) for (int i = 0; i < sides; i++)
            {
                float lat = Mathf.PI * j / rings, lon = Mathf.PI * 2f * i / sides + seed * .071f;
                float irregular = j == 0 || j == rings ? 1f : .84f + (float)random.NextDouble() * .29f;
                grid[j, i] = centre + Vector3.Scale(scale, new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon) * irregular, Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Sin(lon) * irregular));
            }
            for (int j = 0; j < rings; j++) for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides; Vector3 a = grid[j, i], b = grid[j, next], c = grid[j + 1, i], d = grid[j + 1, next];
                Face(a, c, b, (a + b + c) / 3f - centre); Face(b, c, d, (b + c + d) / 3f - centre);
            }
        }
        public void Cylinder(Vector3 centre, Vector3 axis, float radius, float length, int sides)
        {
            axis.Normalize();
            Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.right : Vector3.up).normalized;
            Vector3 forward = Vector3.Cross(axis, right);
            Vector3 bottom = centre - axis * length * .5f, top = centre + axis * length * .5f;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides, b = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 u = (right * Mathf.Cos(a) + forward * Mathf.Sin(a)) * radius, v = (right * Mathf.Cos(b) + forward * Mathf.Sin(b)) * radius;
                Face(bottom + u, bottom + v, top + u, u + v); Face(top + u, bottom + v, top + v, u + v);
                Face(bottom, bottom + v, bottom + u, -axis); Face(top, top + u, top + v, axis);
            }
        }
        public void Dish(Vector3 centre, Vector3 axis, float radius, float depth)
        {
            Vector3 right = Vector3.Cross(axis, Vector3.right).normalized, forward = Vector3.Cross(axis, right);
            const int sides = 16;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides, b = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 u = (right * Mathf.Cos(a) + forward * Mathf.Sin(a)) * radius, v = (right * Mathf.Cos(b) + forward * Mathf.Sin(b)) * radius;
                Vector3 outerA = centre + u + axis * depth, outerB = centre + v + axis * depth;
                Vector3 innerA = centre + u * .5f + axis * depth * .25f, innerB = centre + v * .5f + axis * depth * .25f;
                Face(centre, innerA, innerB, axis); Face(innerA, outerA, outerB, axis); Face(innerA, outerB, innerB, axis);
                Face(centre - axis * .06f, outerB - axis * .06f, outerA - axis * .06f, -axis);
            }
        }
        // shared: a material from elsewhere, or null for one of its own
        public void Build(Transform parent, Color color, Material shared)
        {
            var obj = new GameObject("Batched district details", typeof(MeshFilter), typeof(MeshRenderer));
            obj.transform.SetParent(parent, false);
            var mesh = new Mesh {name ="Downtown detail mesh"};
            mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            obj.GetComponent<MeshFilter>().sharedMesh = mesh;
            Material mat = null;
            if (shared == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader){name ="District detail"};
                mat.SetColor("_BaseColor", color); mat.SetColor("_Color", color); mat.SetFloat("_Smoothness", .13f);
                ToonLook.Follow(mat, false); // loose faces: an outline would tear
            }
            var renderer = obj.GetComponent<MeshRenderer>(); renderer.sharedMaterial = shared != null ? shared : mat;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            obj.AddComponent<DistrictDetailLifetime>().Init(mesh, mat);
        }
    }
}

internal sealed class DistrictDetailLifetime : MonoBehaviour
{
    private Mesh mesh; private Material material;
    public void Init(Mesh m, Material mat){mesh = m; material = mat; }
    private void OnDestroy(){if (mesh != null) Destroy(mesh); if (material != null) Destroy(material); }
}
