using UnityEngine;

// PlayerCap's generated meshes (domes, brims, visors, tori, sculpted shells), built once and shared,
// and the baked copies the editor saves through ProceduralAssets. Local presentation only.
public partial class PlayerCap
{
    // A shaped baseball-cap peak, with a curved forehead edge, rounded front and a slight
    // downward wrap at the sides. Built once in head-radius units; both faces and the edge
    // are closed so it also reads correctly when the cap is knocked off.
    private static Mesh SportVisor()
    {
        const string key = "Sport Visor";
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }

        const int columns = 24, rows = 8;
        const float halfThickness = 0.025f;
        int stride = columns + 1, layerSize = stride * (rows + 1);
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();

        Vector3 Point(float u, float t)
        {
            float rear = 0.91f * Mathf.Sqrt(1f - 0.65f * u * u);
            float length = 0.07f + 0.62f * Mathf.Sqrt(Mathf.Max(0f, 1f - u * u));
            return new Vector3(0.82f * u, 0.33f - 0.09f * t - 0.12f * u * u, rear + length * t);
        }

        for (int face = 0; face < 2; face++)
        {
            float sign = face == 0 ? 1f : -1f;
            for (int j = 0; j <= rows; j++)
            {
                float t = (float)j / rows;
                for (int i = 0; i <= columns; i++)
                {
                    float u = 2f * i / columns - 1f;
                    Vector3 across = Point(Mathf.Min(1f, u + 0.002f), t) - Point(Mathf.Max(-1f, u - 0.002f), t);
                    Vector3 forward = Point(u, Mathf.Min(1f, t + 0.002f)) - Point(u, Mathf.Max(0f, t - 0.002f));
                    vertices.Add(Point(u, t) + Vector3.up * (sign * halfThickness));
                    normals.Add(SurfaceNormal(forward, across) * sign);
                    uvs.Add(new Vector2((u + 1f) * 0.5f, t));
                }
            }
            int start = face * layerSize;
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < columns; i++)
                {
                    int at = start + j * stride + i;
                    Quad(vertices, normals, triangles, at, at + stride, at + 1, at + stride + 1);
                }
        }

        // The four edges are separate strips, giving the fabric-covered peak a crisp outline.
        void Edge(int first, int second, Vector3 outward)
        {
            int start = vertices.Count;
            vertices.Add(vertices[first]); vertices.Add(vertices[first + layerSize]);
            vertices.Add(vertices[second]); vertices.Add(vertices[second + layerSize]);
            Vector3 edgeNormal = Vector3.Cross(vertices[second] - vertices[first], Vector3.up).normalized;
            if (Vector3.Dot(edgeNormal, outward) < 0f) edgeNormal = -edgeNormal;
            for (int i = 0; i < 4; i++) normals.Add(edgeNormal);
            uvs.Add(Vector2.zero); uvs.Add(Vector2.up); uvs.Add(Vector2.right); uvs.Add(Vector2.one);
            Quad(vertices, normals, triangles, start, start + 1, start + 2, start + 3);
        }

        for (int i = 0; i < columns; i++)
        {
            Edge(i, i + 1, Vector3.back);
            Edge(rows * stride + i, rows * stride + i + 1, Vector3.forward);
        }
        for (int j = 0; j < rows; j++)
        {
            Edge(j * stride, (j + 1) * stride, Vector3.left);
            Edge(j * stride + columns, (j + 1) * stride + columns, Vector3.right);
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    private static Mesh SparkMesh()
    {
        const string key = "Four Point Spark";
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int face = 0; face < 2; face++)
        {
            float sign = face == 0 ? 1f : -1f;
            int start = vertices.Count;
            vertices.Add(new Vector3(0f, 0f, 0.12f * sign));
            normals.Add(Vector3.forward * sign);
            uvs.Add(Vector2.one * 0.5f);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                float radius = i % 2 == 0 ? 1f : 0.27f;
                Vector3 point = new Vector3(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius, 0f);
                vertices.Add(point);
                normals.Add(Vector3.forward * sign);
                uvs.Add(new Vector2(point.x, point.y) * 0.5f + Vector2.one * 0.5f);
            }
            for (int i = 0; i < 8; i++)
                Triangle(vertices, normals, triangles, start, start + 1 + i, start + 1 + (i + 1) % 8);
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    private static Mesh domeMesh, colliderDome;
    private static readonly System.Collections.Generic.Dictionary<string, Mesh> meshes = new System.Collections.Generic.Dictionary<string, Mesh>();
    private static string HatMeshKey(string key) => "Hat_" + Hash128.Compute(key);
    private static string PrintKey(string key) => "HatPrint_" + Hash128.Compute(key);

#if UNITY_EDITOR
    internal static System.Collections.Generic.IEnumerable<(string key, Mesh mesh)> GenerateBakedMeshes()
    {
        // Generate all hat designs at their actual player and ragdoll head sizes. Worn and
        // solid versions can have different geometry/prints, so visit both variants.
        meshes.Clear();
        prints.Clear();
        domeMesh = colliderDome = liningDome = propellerDisc = null;
        var sizes = new System.Collections.Generic.HashSet<float>();
        Player player = Resources.Load<GameObject>("Player")?.GetComponent<Player>();
        if (player != null)
        {
            foreach (GameObject head in new[] { player.standingColliderHead, player.crouchingColliderHead })
                if (head != null) sizes.Add(0.5f * Mathf.Max(head.transform.lossyScale.x, head.transform.lossyScale.z));
        }
        GameObject ragdoll = Resources.Load<GameObject>("Dead Player");
        SphereCollider collider = ragdoll != null ? ragdoll.GetComponentInChildren<SphereCollider>(true) : null;
        if (collider != null)
            sizes.Add(0.5f * Mathf.Max(collider.transform.lossyScale.x, collider.transform.lossyScale.z));
        GameObject root = new GameObject("Bake hats");
        root.SetActive(false);
        try
        {
            foreach (float radius in sizes)
            {
                root.transform.localScale = Vector3.one * (2f * radius);
                for (int hat = 0; hat < Hats.Count; hat++)
                {
                    foreach (bool solid in new[] { false, true })
                    {
                        PlayerCap cap = Attach(root.transform, Color.white, solid, hat);
                        if (cap != null) DestroyImmediate(cap.gameObject);
                    }
                }
            }
            foreach (var entry in meshes)
                if (entry.Value != null) yield return (HatMeshKey(entry.Key), entry.Value);
            if (domeMesh != null) yield return ("HatDome", domeMesh);
            if (colliderDome != null) yield return ("HatColliderDome", colliderDome);
            if (liningDome != null) yield return ("HatLiningDome", liningDome);
            if (propellerDisc != null) yield return ("HatPropellerDisc", propellerDisc);
            foreach (var entry in prints)
                if (entry.Value.mesh != null)
                    yield return (PrintKey(entry.Key), entry.Value.mesh);
        }
        finally { DestroyImmediate(root); }
    }

    internal static System.Collections.Generic.IEnumerable<(string key, Vector3 offset)> BakedPrintOffsets()
    {
        foreach (var entry in prints)
            if (entry.Value.mesh != null) yield return (PrintKey(entry.Key), entry.Value.at);
    }
#endif

    // The dome's resolution: fine enough that its flat facets don't sag away from parts laid on it
    // (seams, prints, panels), which would let them flicker through
    private const int DomeRings = 16, DomeSegments = 48;

    private static Mesh Dome()
    {
        if (domeMesh == null) domeMesh = ProceduralAssets.Mesh("HatDome");
        if (domeMesh == null) domeMesh = BuildDome(DomeRings, DomeSegments, "Cap Crown", true);
        return domeMesh;
    }

    // The dome's inside faces only, for a lining (see Line)
    private static Mesh liningDome;
    private static Mesh LiningDome()
    {
        if (liningDome != null) return liningDome;
        liningDome = ProceduralAssets.Mesh("HatLiningDome");
        if (liningDome != null) return liningDome;
        liningDome = BuildDome(DomeRings, DomeSegments, "Hat Lining", true);
        // The double-sided dome's triangles are the outside, then the inside: keep the inside
        int[] all = liningDome.triangles;
        int[] inside = new int[all.Length / 2];
        System.Array.Copy(all, all.Length / 2, inside, 0, inside.Length);
        liningDome.triangles = inside;
        liningDome.RecalculateBounds();
        return liningDome;
    }

    // A wedge of the dome, sweep degrees round from +x towards +z: a panel of a cap
    private static Mesh DomeSlice(float sweep)
    {
        string key = "Dome Slice " + sweep.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        Mesh mesh;
        if (meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        mesh = BuildDome(DomeRings, Mathf.Max(2, Mathf.CeilToInt(sweep * DomeSegments / 360f)), "Hat " + key, true, sweep);
        meshes[key] = mesh;
        return mesh;
    }

    // A round tube 1 high with a bottom radius of 1 and a top radius of topRadius (0 for a cone),
    // seen from inside and out; capTop closes its top with a flat disc
    // insideOnly: only the inside faces, for a lining (see Line)
    private static Mesh Frustum(float topRadius, bool capTop, bool insideOnly = false)
    {
        string key = "Frustum " + topRadius.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + (capTop ? " capped" : "") + (insideOnly ? " inside" : "");
        Mesh mesh;
        if (meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }

        const int segments = 24;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();

        // The side: a ring at the bottom and one at the top. Its outward normal leans up as it narrows.
        for (int side = insideOnly ? 1 : 0; side < 2; side++)
        {
            int start = vertices.Count;
            float flip = side == 0 ? 1f : -1f;
            for (int j = 0; j <= segments; j++)
            {
                float a = 2f * Mathf.PI * j / segments;
                Vector3 around = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 normal = (around + Vector3.up * (1f - topRadius)).normalized * flip;
                vertices.Add(around); normals.Add(normal); uvs.Add(new Vector2((float)j / segments, 0f));
                vertices.Add(around * topRadius + Vector3.up); normals.Add(normal); uvs.Add(new Vector2((float)j / segments, 1f));
            }
            for (int j = 0; j < segments; j++)
            {
                int b0 = start + j * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                if (side == 0) { triangles.Add(b0); triangles.Add(t0); triangles.Add(b1); triangles.Add(b1); triangles.Add(t0); triangles.Add(t1); }
                else { triangles.Add(b0); triangles.Add(b1); triangles.Add(t0); triangles.Add(b1); triangles.Add(t1); triangles.Add(t0); }
            }
        }

        // The top, like the side seen from inside too: from under the hat (a hat knocked off and
        // landed upside down, or the camera inside the brim) it would otherwise be a hole
        for (int side = insideOnly ? 1 : 0; capTop && topRadius > 0f && side < 2; side++)
        {
            Vector3 normal = side == 0 ? Vector3.up : Vector3.down;
            int centre = vertices.Count;
            vertices.Add(Vector3.up); normals.Add(normal); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int j = 0; j <= segments; j++)
            {
                float a = 2f * Mathf.PI * j / segments;
                vertices.Add(new Vector3(Mathf.Cos(a) * topRadius, 1f, Mathf.Sin(a) * topRadius)); normals.Add(normal);
                uvs.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)));
            }
            for (int j = 0; j < segments; j++)
            {
                if (side == 0) { triangles.Add(centre); triangles.Add(centre + j + 2); triangles.Add(centre + j + 1); }
                else { triangles.Add(centre); triangles.Add(centre + j + 1); triangles.Add(centre + j + 2); }
            }
        }

        mesh = new Mesh { name = "Hat " + key };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        // Tangents, for the surfaces' normal maps
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        meshes[key] = mesh;
        return mesh;
    }

    // The shape of a hat's brim, in head radii, round the crown's foot (y 0): from the inner edge (an
    // ellipse, tucked under the crown) out to the outer edge, which is an ellipse, or a triangle with
    // rounded corners when apothem is set (a tricorne: a flat side to the front). The brim rises
    // towards its edge by curl * (how far out)^power: sideCurl at the sides, frontCurl at the front
    // and back (negative: it dips), blended in between.
    private struct BrimShape
    {
        public float innerX, innerZ, outerX, outerZ;
        public float apothem, cornerCap;
        public float sideCurl, frontCurl, power, thickness;

        public string Key => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.###} {1:0.###} {2:0.###} {3:0.###} {4:0.###} {5:0.###} {6:0.###} {7:0.###} {8:0.###} {9:0.###}",
            innerX, innerZ, outerX, outerZ, apothem, cornerCap, sideCurl, frontCurl, power, thickness);
    }

    // A point on a brim's middle surface: a is radians round from the front (+z) towards +x, t how
    // far out (0 at the crown, 1 at the edge)
    private static Vector3 BrimPoint(BrimShape b, float a, float t)
    {
        float sin = Mathf.Sin(a), cos = Mathf.Cos(a);
        float inner = 1f / Mathf.Sqrt(sin * sin / (b.innerX * b.innerX) + cos * cos / (b.innerZ * b.innerZ));
        float outer;
        if (b.apothem > 0f)
        {
            float side = Mathf.Repeat(a * Mathf.Rad2Deg + 60f, 120f) - 60f;
            outer = Mathf.Min(b.apothem / Mathf.Cos(side * Mathf.Deg2Rad), b.apothem * b.cornerCap);
        }
        else
        {
            outer = 1f / Mathf.Sqrt(sin * sin / (b.outerX * b.outerX) + cos * cos / (b.outerZ * b.outerZ));
        }
        float curl = b.sideCurl * sin * sin + b.frontCurl * cos * cos;
        return new Vector3(sin, 0f, cos) * Mathf.Lerp(inner, outer, t) + Vector3.up * (curl * Mathf.Pow(t, b.power));
    }

    // Finite-difference steps are small enough that their cross product can fall below Unity's
    // normalization threshold even when the directions are perpendicular.
    private static Vector3 SurfaceNormal(Vector3 along, Vector3 across)
    {
        return Vector3.Cross(along.normalized, across.normalized).normalized;
    }

    // The way a brim's top faces at a point (up, or in towards the crown where it curls up)
    private static Vector3 BrimNormal(BrimShape b, float a, float t)
    {
        const float e = 0.002f;
        Vector3 around = BrimPoint(b, a + e, t) - BrimPoint(b, a - e, t);
        Vector3 outward = BrimPoint(b, a, Mathf.Min(1f, t + e)) - BrimPoint(b, a, Mathf.Max(0f, t - e));
        return SurfaceNormal(outward, around);
    }

    // The way out along a brim's surface towards its edge at a point
    private static Vector3 BrimOutward(BrimShape b, float a, float t)
    {
        const float e = 0.002f;
        return (BrimPoint(b, a, Mathf.Min(1f, t + e)) - BrimPoint(b, a, Mathf.Max(0f, t - e))).normalized;
    }

    // A brim as one closed piece: a top and an underside a thickness apart. (Its inner edge is open,
    // but it's tucked under the crown.)
    private static Mesh BrimMesh(BrimShape b)
    {
        string key = "Brim " + b.Key;
        Mesh mesh;
        if (meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }

        const int rings = 10, segments = 72;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int face = 0; face < 2; face++)
        {
            float flip = face == 0 ? 1f : -1f;
            int start = vertices.Count;
            for (int i = 0; i <= rings; i++)
            {
                float t = (float)i / rings;
                for (int j = 0; j <= segments; j++)
                {
                    float a = 2f * Mathf.PI * j / segments;
                    Vector3 n = BrimNormal(b, a, t) * flip;
                    vertices.Add(BrimPoint(b, a, t) + n * (b.thickness * 0.5f));
                    normals.Add(n);
                    uvs.Add(new Vector2(4f * j / segments, t));
                }
            }
            for (int i = 0; i < rings; i++)
            {
                for (int j = 0; j < segments; j++)
                {
                    int a0 = start + i * (segments + 1) + j, a1 = a0 + 1;
                    int b0 = a0 + segments + 1, b1 = b0 + 1;
                    Quad(vertices, normals, triangles, a0, b0, a1, b1);
                }
            }
        }
        // Join the two lips with an outward-facing cut edge, including at grazing angles.
        int edge = vertices.Count;
        for (int j = 0; j <= segments; j++)
        {
            float a = 2f * Mathf.PI * j / segments;
            Vector3 centre = BrimPoint(b, a, 1f);
            Vector3 half = BrimNormal(b, a, 1f) * (b.thickness * 0.5f);
            Vector3 outward = BrimOutward(b, a, 1f);
            vertices.Add(centre + half);
            vertices.Add(centre - half);
            normals.Add(outward);
            normals.Add(outward);
            uvs.Add(new Vector2(4f * j / segments, 1f));
            uvs.Add(new Vector2(4f * j / segments, 0f));
            if (j == 0) continue;
            int k = edge + 2 * j;
            Quad(vertices, normals, triangles, k - 2, k - 1, k, k + 1);
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A hollow shell sampled from its mouth to a single tip. Profiles use head-radius units;
    // the detached hat has inward-facing fabric and shares this mesh with the worn version.
    private static Mesh SculptedShell(string key, System.Func<float, float, Vector3> profile)
    {
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        const int rows = 16, segments = 48, stride = segments + 1;
        const float step = 0.002f;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        Vector3 apex = profile(0f, 1f);
        for (int face = 0; face < 2; face++)
        {
            int start = vertices.Count;
            float sign = face == 0 ? 1f : -1f;
            for (int row = 0; row < rows; row++)
            {
                float t = (float)row / rows;
                for (int j = 0; j <= segments; j++)
                {
                    float u = (float)j / segments;
                    float a = j % segments * (2f * Mathf.PI / segments);
                    Vector3 around = profile(a + step, t) - profile(a - step, t);
                    Vector3 rise = profile(a, t + step) - profile(a, Mathf.Max(0f, t - step));
                    vertices.Add(profile(a, t));
                    normals.Add(SurfaceNormal(around, rise) * sign);
                    uvs.Add(new Vector2(u, t));
                    if (j == 0 || row == 0) continue;
                    int k = start + row * stride + j;
                    Quad(vertices, normals, triangles, k - stride - 1, k - 1, k - stride, k);
                }
            }
            int last = start + (rows - 1) * stride;
            for (int j = 0; j < segments; j++)
            {
                int k = last + j;
                int tip = vertices.Count;
                vertices.Add(apex);
                normals.Add(SurfaceNormal(vertices[k + 1] - vertices[k], apex - vertices[k]) * sign);
                uvs.Add(new Vector2((j + 0.5f) / segments, 1f));
                Triangle(vertices, normals, triangles, k, k + 1, tip);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A tube round a closed loop (path: 0 to 2 pi), in head radii
    private static Mesh Tube(string key, System.Func<float, Vector3> path, float thickness)
    {
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        const int segments = 64, sides = 8, stride = sides + 1;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int i = 0; i <= segments; i++)
        {
            float a = i % segments * (2f * Mathf.PI / segments);
            Vector3 along = path(a + 0.01f) - path(a - 0.01f), at = path(a);
            Vector3 across = Vector3.Cross(along * 100f, at).normalized, outward = Vector3.Cross(across, along * 100f).normalized;
            for (int j = 0; j <= sides; j++)
            {
                float turn = j % sides * (2f * Mathf.PI / sides);
                Vector3 normal = outward * Mathf.Cos(turn) + across * Mathf.Sin(turn);
                vertices.Add(at + normal * thickness);
                normals.Add(normal);
                uvs.Add(new Vector2((float)i / segments, (float)j / sides));
                if (i == 0 || j == 0) continue;
                int k = i * stride + j;
                Quad(vertices, normals, triangles, k - stride - 1, k - stride, k - 1, k);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // The shark's teeth: cones along its upper jaw pointing down and smaller ones along the lower jaw pointing up, in one mesh
    private static Mesh SharkTeeth()
    {
        const string key = "Shark Teeth";
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        const int each = 5, sides = 8;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int jaw = 0; jaw < 2; jaw++)
            for (int i = -each; i <= each; i++)
            {
                bool upper = jaw == 0;
                float round = i * 0.205f, length = (i % 2 == 0 ? 0.2f : 0.15f) * (upper ? 1f : -0.6f);
                Quaternion turn = Quaternion.Euler(0f, round * Mathf.Rad2Deg, 0f);
                Vector3 root = SharkSkin(round, SharkJaw(round, upper));
                int start = vertices.Count;
                for (int j = 0; j <= sides; j++)
                {
                    float a = j % sides * (2f * Mathf.PI / sides);
                    Vector3 way = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    Vector3 normal = (turn * new Vector3(way.x, upper ? -0.4f : 0.4f, way.z)).normalized;
                    vertices.Add(root + turn * new Vector3(0.085f * way.x, 0f, 0.05f * way.z));
                    vertices.Add(root - Vector3.up * length);
                    normals.Add(normal);
                    normals.Add(normal);
                    uvs.Add(new Vector2((float)j / sides, 0f));
                    uvs.Add(new Vector2((float)j / sides, 1f));
                    if (j > 0) Triangle(vertices, normals, triangles, start + 2 * j - 2, start + 2 * j, start + 2 * j + 1);
                }
            }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A row of the samurai helmet's neck guard, open in front of the face: a band flaring out and
    // down from top (a height) and inner (a radius), in head radii. from, to: the part of its way
    // down that's made, for its gold edge. Seen from both sides.
    private static Mesh NeckGuard(float top, float inner, float from, float to)
    {
        string key = System.FormattableString.Invariant($"Neck Guard {top:F3} {inner:F3} {from:F2} {to:F2}");
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        const int columns = 32;
        const float drop = 0.25f, flare = 0.15f, open = 62f;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int face = 0; face < 2; face++)
        {
            int start = vertices.Count;
            for (int i = 0; i <= columns; i++)
            {
                float a = Mathf.Lerp(open, 360f - open, (float)i / columns) * Mathf.Deg2Rad;
                Vector3 outward = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                Vector3 normal = (outward * drop + Vector3.up * flare).normalized * (face == 0 ? 1f : -1f);
                for (int j = 0; j < 2; j++)
                {
                    float down = j == 0 ? from : to;
                    vertices.Add(outward * (inner + flare * down) + Vector3.up * (top - drop * down));
                    normals.Add(normal);
                    uvs.Add(new Vector2(4f * i / columns, down));
                }
                if (i > 0) Quad(vertices, normals, triangles, start + 2 * i - 2, start + 2 * i - 1, start + 2 * i, start + 2 * i + 1);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A flat zigzag of lightning hanging from its top (y 0) to its point (y -1), with a little thickness
    private static Mesh LightningBolt()
    {
        const string key = "Lightning Bolt";
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        // Its left and right edge, from the top down; the last pair meets in the point
        Vector2[] left = { new Vector2(-0.06f, 0f), new Vector2(-0.24f, -0.48f), new Vector2(-0.05f, -0.48f), new Vector2(-0.16f, -1f) };
        Vector2[] right = { new Vector2(0.2f, 0f), new Vector2(0.08f, -0.34f), new Vector2(0.26f, -0.34f), new Vector2(-0.16f, -1f) };
        const float thick = 0.05f;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        void Add(Vector2 at, float z, Vector3 normal)
        {
            vertices.Add(new Vector3(at.x, at.y, z));
            normals.Add(normal);
            uvs.Add(at);
        }
        for (int face = -1; face <= 1; face += 2)
        {
            int start = vertices.Count;
            for (int i = 0; i < left.Length; i++)
            {
                Add(left[i], thick * face, Vector3.forward * face);
                Add(right[i], thick * face, Vector3.forward * face);
                if (i > 0) Quad(vertices, normals, triangles, start + 2 * i - 2, start + 2 * i - 1, start + 2 * i, start + 2 * i + 1);
            }
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2[] edge = side < 0 ? left : right;
            for (int i = 1; i < edge.Length; i++)
            {
                Vector2 along = edge[i] - edge[i - 1];
                Vector3 normal = new Vector3(-along.y, along.x, 0f).normalized * side;
                int start = vertices.Count;
                Add(edge[i - 1], -thick, normal);
                Add(edge[i - 1], thick, normal);
                Add(edge[i], -thick, normal);
                Add(edge[i], thick, normal);
                Quad(vertices, normals, triangles, start, start + 1, start + 2, start + 3);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A tapered fabric point folded over a quadratic arch. All three share the mesh.
    private static Mesh JesterTip()
    {
        const string key = "Jester Tip";
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }
        const int rings = 12, sides = 16;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int i = 0; i <= rings; i++)
        {
            float t = (float)i / rings;
            Vector3 centre = new Vector3(0f, 1.8f * t - 1.65f * t * t, 0.84f * t);
            Vector3 tangent = new Vector3(0f, 1.8f - 3.3f * t, 0.84f);
            Vector3 across = Vector3.Cross(tangent.normalized, Vector3.right);
            float radius = Mathf.Lerp(0.34f, 0.035f, t);
            for (int j = 0; j <= sides; j++)
            {
                float a = 2f * Mathf.PI * j / sides;
                Vector3 radial = Vector3.right * Mathf.Cos(a) + across * Mathf.Sin(a);
                vertices.Add(centre + radial * radius);
                normals.Add((radial + tangent.normalized * (0.305f / tangent.magnitude)).normalized);
                uvs.Add(new Vector2((float)j / sides, t));
                if (i == 0 || j == 0) continue;
                int k = i * (sides + 1) + j;
                Quad(vertices, normals, triangles, k - sides - 2, k - 1, k - sides - 1, k);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // A round tube along a brim's outer edge: its rolled edge, or a trim
    private static Mesh BrimEdge(BrimShape b, float radius)
    {
        string key = "Brim Edge " + b.Key + " " + radius.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        Mesh mesh;
        if (meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }

        const int segments = 72, sides = 10;
        var vertices = new System.Collections.Generic.List<Vector3>();
        var normals = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var triangles = new System.Collections.Generic.List<int>();
        for (int j = 0; j < segments; j++)
        {
            float a = 2f * Mathf.PI * j / segments;
            Vector3 centre = BrimPoint(b, a, 1f);
            Vector3 up = BrimNormal(b, a, 1f);
            Vector3 outward = BrimOutward(b, a, 1f);
            for (int k = 0; k < sides; k++)
            {
                float c = 2f * Mathf.PI * k / sides;
                Vector3 n = outward * Mathf.Cos(c) + up * Mathf.Sin(c);
                vertices.Add(centre + n * radius);
                normals.Add(n);
                uvs.Add(new Vector2(8f * j / segments, (float)k / sides));
            }
        }
        for (int j = 0; j < segments; j++)
        {
            int jn = (j + 1) % segments;
            for (int k = 0; k < sides; k++)
            {
                int kn = (k + 1) % sides;
                Quad(vertices, normals, triangles, j * sides + k, jn * sides + k, j * sides + kn, jn * sides + kn);
            }
        }
        mesh = FinishMesh(key, vertices, normals, uvs, triangles);
        meshes[key] = mesh;
        return mesh;
    }

    // Two triangles across a quad (a0 a1 along one edge, b0 b1 along the next), each wound so it
    // faces the way its corners' normals point
    private static void Quad(System.Collections.Generic.List<Vector3> v, System.Collections.Generic.List<Vector3> n, System.Collections.Generic.List<int> triangles, int a0, int b0, int a1, int b1)
    {
        Triangle(v, n, triangles, a0, b0, a1);
        Triangle(v, n, triangles, a1, b0, b1);
    }

    private static void Triangle(System.Collections.Generic.List<Vector3> v, System.Collections.Generic.List<Vector3> n, System.Collections.Generic.List<int> triangles, int a, int b, int c)
    {
        // Unity draws a triangle's front where Cross(b - a, c - a) points
        Vector3 facing = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
        if (Vector3.Dot(facing, n[a] + n[b] + n[c]) < 0f)
        {
            int swap = b;
            b = c;
            c = swap;
        }
        triangles.Add(a);
        triangles.Add(b);
        triangles.Add(c);
    }

    private static Mesh FinishMesh(string name, System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<Vector3> normals, System.Collections.Generic.List<Vector2> uvs, System.Collections.Generic.List<int> triangles)
    {
        Mesh mesh = new Mesh { name = "Hat " + name };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    // A ring lying flat, 1 from its centre to the middle of its tube, the tube thickness/2 across.
    // sweep: how much of the ring there is, in degrees round from +x towards +z (all of it at 360).
    internal static Mesh Torus(float thickness, float sweep = 360f)
    {
        string key = "Torus " + thickness.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + sweep.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        Mesh mesh;
        if (meshes.TryGetValue(key, out mesh) && mesh != null) return mesh;
        mesh = ProceduralAssets.Mesh(HatMeshKey(key));
        if (mesh != null) { meshes[key] = mesh; return mesh; }

        const int segments = 32, sides = 10;
        float tube = thickness * 0.5f;
        Vector3[] vertices = new Vector3[(segments + 1) * (sides + 1)];
        Vector3[] normals = new Vector3[vertices.Length];
        Vector2[] torusUvs = new Vector2[vertices.Length];
        for (int i = 0; i <= segments; i++)
        {
            float a = sweep * Mathf.Deg2Rad * i / segments;
            Vector3 around = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            for (int j = 0; j <= sides; j++)
            {
                float b = 2f * Mathf.PI * j / sides;
                Vector3 normal = around * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                vertices[i * (sides + 1) + j] = around + normal * tube;
                normals[i * (sides + 1) + j] = normal;
                torusUvs[i * (sides + 1) + j] = new Vector2((float)i / segments, (float)j / sides);
            }
        }
        int[] triangles = new int[segments * sides * 6];
        int t = 0;
        for (int i = 0; i < segments; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                int a = i * (sides + 1) + j, b = a + sides + 1;
                triangles[t++] = a; triangles[t++] = a + 1; triangles[t++] = b;
                triangles[t++] = a + 1; triangles[t++] = b + 1; triangles[t++] = b;
            }
        }

        mesh = new Mesh { name = "Hat " + key };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = torusUvs;
        mesh.triangles = triangles;
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        meshes[key] = mesh;
        return mesh;
    }

    // The top of a unit sphere (radius 1), down to a little above its middle, like the crown of a cap.
    // Unity has no such primitive, and a squashed sphere bulges out below its widest point.
    // doubleSided adds the inside of the dome, so an upside-down or knocked-off cap doesn't turn
    // invisible when seen from below (Unity only draws the side a triangle faces).
    private static Mesh BuildDome(int rings, int segments, string name, bool doubleSided, float sweep = 360f)
    {
        // Down to 78 degrees from the top: the edge sits at 0.2 of the radius above the centre
        float maxAngle = 78f * Mathf.Deg2Rad;

        Vector3[] vertices = new Vector3[(rings + 1) * (segments + 1)];
        Vector2[] uvs = new Vector2[vertices.Length];
        for (int i = 0; i <= rings; i++)
        {
            float polar = maxAngle * i / rings;
            for (int j = 0; j <= segments; j++)
            {
                float around = sweep * Mathf.Deg2Rad * j / segments;
                int v = i * (segments + 1) + j;
                vertices[v] = new Vector3(Mathf.Sin(polar) * Mathf.Cos(around), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(around));
                uvs[v] = new Vector2((float)j / segments, (float)i / rings);
            }
        }

        int[] triangles = new int[rings * segments * 6];
        int t = 0;
        for (int i = 0; i < rings; i++)
        {
            for (int j = 0; j < segments; j++)
            {
                int a = i * (segments + 1) + j, b = a + segments + 1;
                // Wound so the outside faces outwards
                triangles[t++] = a; triangles[t++] = a + 1; triangles[t++] = b;
                triangles[t++] = a + 1; triangles[t++] = b + 1; triangles[t++] = b;
            }
        }

        // On a unit sphere the outward normal is the position itself
        Vector3[] normals = (Vector3[])vertices.Clone();

        if (doubleSided)
        {
            // A second copy of every vertex with the normal pointing in, and every triangle wound the
            // other way round, so the inside is drawn and lit as a surface of its own
            int count = vertices.Length;
            System.Array.Resize(ref vertices, count * 2);
            System.Array.Resize(ref normals, count * 2);
            System.Array.Resize(ref uvs, count * 2);
            for (int v = 0; v < count; v++)
            {
                vertices[count + v] = vertices[v];
                normals[count + v] = -normals[v];
                uvs[count + v] = uvs[v];
            }

            int outside = triangles.Length;
            System.Array.Resize(ref triangles, outside * 2);
            for (int i = 0; i < outside; i += 3)
            {
                triangles[outside + i] = triangles[i] + count;
                triangles[outside + i + 1] = triangles[i + 2] + count;
                triangles[outside + i + 2] = triangles[i + 1] + count;
            }
        }

        Mesh mesh = new Mesh { name = name };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        // Tangents, for the surfaces' normal maps
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }
}
