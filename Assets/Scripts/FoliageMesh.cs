using System.Collections.Generic;
using UnityEngine;

// Stylized low-poly plants, collected into one mesh: leafy crowns and bushes as clusters of rounded lobes,
// conifers as layers of drooping branches, clipped hedges, tufts of grass and tapered trunks. Used by the
// Office streets and courtyard (MapArtPass.OfficeDetail), Downtown's park and outskirts (DowntownDistrict,
// TownOutskirts) and Test Site 07 (MapArtPass.TestSiteDetail).
// Built at scene load on every peer, the same everywhere (seeded by position), cosmetic only: no
// colliders. The creases between lobes and the undersides are darker in the vertex colours, which
// corner-shaded materials (MapSurface.Shaded) read; the cel shading turns that into one clean darker tone.
public sealed class FoliageMesh
{
    public readonly List<Vector3> points = new List<Vector3>(), normals = new List<Vector3>();
    public readonly List<int> triangles = new List<int>();
    private readonly List<Vector2> uvs = new List<Vector2>();
    private readonly List<Color32> colors = new List<Color32>();

    private const float Turn = Mathf.PI * 2f;

    // A once-divided icosahedron: 42 points, 80 faces
    private static Vector3[] lobePoints;
    private static int[] lobeTriangles;

    private struct Lobe
    {
        public Vector3 centre, radii;

        // Below 1 inside the lobe, 1 on its surface (squared distance)
        public float Depth(Vector3 p)
        {
            float x = (p.x - centre.x) / radii.x, y = (p.y - centre.y) / radii.y, z = (p.z - centre.z) / radii.z;
            return x * x + y * y + z * z;
        }
    }

    // A crown of leaves of about these radii: a core with lobes round and on top of it. With no lobes it's
    // a single rough ball, for scenery far away.
    public void Crown(Vector3 centre, Vector3 radii, int lobes, int seed)
    {
        LobeShape();
        var parts = new Lobe[lobes + 1];
        parts[0] = new Lobe { centre = centre, radii = lobes > 0 ? radii * .8f : radii };
        float turn = Chance(seed, 1) * Turn;
        int top = lobes / 3, ring = lobes - top;
        for (int i = 0; i < lobes; i++)
        {
            bool upper = i >= ring;
            float angle = turn + ((upper ? i - ring + .5f : i) + .35f * (Chance(seed, 10 + i) - .5f)) * Turn / (upper ? top : ring);
            float reach = upper ? .34f : .6f, height = (upper ? .42f : -.22f) + .2f * (Chance(seed, 30 + i) - .5f);
            parts[i + 1] = new Lobe
            {
                centre = centre + Vector3.Scale(radii, new Vector3(Mathf.Cos(angle) * reach, height, Mathf.Sin(angle) * reach)),
                radii = radii * ((upper ? .52f : .5f) + .12f * (Chance(seed, 50 + i) - .5f)),
            };
        }

        var buriedIn = new int[lobePoints.Length];
        for (int l = 0; l < parts.Length; l++)
        {
            int start = points.Count;
            for (int i = 0; i < lobePoints.Length; i++)
            {
                Vector3 d = lobePoints[i];
                float bump = lobes > 0 ? .93f + .14f * Chance(seed + l * 7, 100 + i) : .86f + .28f * Chance(seed, 100 + i);
                Vector3 p = parts[l].centre + Vector3.Scale(d, parts[l].radii) * bump;
                // How close the nearest other lobe is, and which ones the point is well inside (a bit each)
                float near = 9f;
                int buried = 0;
                for (int other = 0; other < parts.Length; other++)
                {
                    if (other == l) continue;
                    float depth = parts[other].Depth(p);
                    near = Mathf.Min(near, depth);
                    if (depth < .78f) buried |= 1 << other;
                }
                buriedIn[i] = buried;
                Vector3 from = p - centre;
                Vector3 whole = new Vector3(from.x / radii.x, from.y / radii.y, from.z / radii.z);
                // Partly the whole crown's direction, so the light falls on it as one shape
                Vector3 normal = (d * .6f + whole.normalized * .4f).normalized;
                float shade = Mathf.Min(Mathf.Lerp(.62f, 1f, (whole.y + 1f) * .95f), Mathf.Lerp(.66f, 1f, (near - .85f) / .3f));
                Add(p, normal, shade);
            }
            for (int t = 0; t < lobeTriangles.Length; t += 3)
            {
                int a = lobeTriangles[t], b = lobeTriangles[t + 1], c = lobeTriangles[t + 2];
                // Hidden inside one of the other lobes
                if ((buriedIn[a] & buriedIn[b] & buriedIn[c]) != 0) continue;
                triangles.Add(start + a); triangles.Add(start + b); triangles.Add(start + c);
            }
        }
    }

    // One layer of a conifer: branches out from the trunk, drooping to pointed tips, dark where the layer
    // above covers them and underneath. The tip layer closes to a point.
    public void Branches(Vector3 foot, float height, float radius, bool tip, int seed)
    {
        const int sides = 16;
        int firstPoint = points.Count, firstTriangle = triangles.Count;
        float turn = Chance(seed, 0) * Turn;
        for (int row = 0; row < 4; row++)
        for (int i = 0; i < sides; i++)
        {
            bool isLong = (i & 1) == 0;
            float reach, y, shade = 1f;
            if (row == 0) { reach = tip ? 0f : .3f * (isLong ? 1f : .94f); y = height * (tip ? 1.55f : 1.25f); shade = tip ? 1f : .62f; }
            else if (row == 1) { reach = .62f * (isLong ? 1f : .94f); y = height * .62f; }
            else if (row == 2) { reach = (isLong ? 1.12f : .84f) + .08f * (Chance(seed, 10 + i) - .5f); y = height * (isLong ? -.22f : .05f); }
            else { reach = .45f; y = height * .18f; shade = .5f; }
            float angle = turn + i * Turn / sides;
            Add(foot + new Vector3(Mathf.Cos(angle) * radius * reach, y, Mathf.Sin(angle) * radius * reach), Vector3.zero, shade);
        }
        Vector3 inside = foot + Vector3.up * (height * .3f), above = foot + Vector3.up * (height * 4f);
        for (int row = 0; row < 3; row++)
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides, a = firstPoint + row * sides;
            Quad(a + i, a + next, a + sides + i, a + sides + next, row < 2 ? inside : above);
        }
        Smooth(firstPoint, firstTriangle);
    }

    // A clipped hedge filling the box: rounded along the top, a little uneven, darker at the foot
    public void Hedge(Bounds box, int seed)
    {
        bool alongX = box.size.x > box.size.z;
        float length = alongX ? box.size.x : box.size.z, half = (alongX ? box.size.z : box.size.x) * .5f, height = box.size.y;
        float round = Mathf.Min(half, height) * .4f;
        int pieces = Mathf.Clamp(Mathf.RoundToInt(length / .9f), 2, 60);
        const int rim = 8;
        int firstPoint = points.Count, firstTriangle = triangles.Count;
        for (int s = 0; s <= pieces; s++)
        for (int i = 0; i < rim; i++)
        {
            // Up one side, over the top and down the other
            int k = i < 4 ? i : rim - 1 - i;
            float side = i < 4 ? -1f : 1f;
            float across = k == 3 ? half - round : k == 1 ? half * 1.04f : half;
            float y = k == 0 ? 0f : k == 1 ? height * .5f : k == 2 ? height - round : height;
            float wobble = .05f * Mathf.Min(1f, half) * (Chance(seed + s, i) - .5f) * 2f;
            // The ends are drawn in, so they're rounded too
            if (s == 0 || s == pieces) { across *= .86f; if (k == 3) y -= round * .4f; }
            float along = (s / (float)pieces - .5f) * length, off = side * (across + wobble);
            Vector3 p = new Vector3(box.center.x + (alongX ? along : off), box.min.y + y + (k >= 2 ? wobble : 0f), box.center.z + (alongX ? off : along));
            Add(p, Vector3.zero, k == 0 ? .6f : 1f);
        }
        for (int s = 0; s < pieces; s++)
        {
            float along = ((s + .5f) / pieces - .5f) * length;
            Vector3 middle = new Vector3(box.center.x + (alongX ? along : 0f), box.min.y + height * .4f, box.center.z + (alongX ? 0f : along));
            for (int i = 0; i < rim - 1; i++)
            {
                int a = firstPoint + s * rim + i;
                Quad(a, a + 1, a + rim, a + rim + 1, middle);
            }
        }
        for (int end = 0; end < 2; end++)
        for (int i = 1; i < rim - 1; i++)
        {
            int a = firstPoint + end * pieces * rim;
            Triangle(a, a + i, a + i + 1, box.center);
        }
        Smooth(firstPoint, firstTriangle);
    }

    // A tuft of long grass: bent blades fanning out from the foot, seen from both sides
    public void Tuft(Vector3 foot, float height, float spread, int seed)
    {
        const int blades = 12;
        for (int i = 0; i < blades; i++)
        {
            float angle = (i + Chance(seed, i)) * Turn / blades, tall = height * (.7f + .5f * Chance(seed, 20 + i));
            Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)), side = new Vector3(-outward.z, 0f, outward.x) * .022f;
            Vector3 root = foot + outward * (spread * .15f), bend = foot + outward * (spread * .4f) + Vector3.up * (tall * .65f);
            Vector3 tip = foot + outward * (spread * (.8f + .4f * Chance(seed, 40 + i))) + Vector3.up * tall;
            Vector3 normal = (Vector3.up + outward * .4f).normalized;
            for (int face = 0; face < 2; face++)
            {
                int a = points.Count;
                Add(root - side, normal, .6f); Add(root + side, normal, .6f);
                Add(bend - side, normal, 1f); Add(bend + side, normal, 1f);
                Add(tip, normal, 1f);
                int b = face == 0 ? 1 : 2, c = face == 0 ? 2 : 1;
                triangles.Add(a); triangles.Add(a + b); triangles.Add(a + c);
                triangles.Add(a + 1); triangles.Add(a + (face == 0 ? 3 : 2)); triangles.Add(a + (face == 0 ? 2 : 3));
                triangles.Add(a + 2); triangles.Add(a + (face == 0 ? 3 : 4)); triangles.Add(a + (face == 0 ? 4 : 3));
            }
        }
    }

    // A trunk that flares at the foot and narrows upwards, with branches reaching into the crown
    public void Trunk(Vector3 foot, float height, float width, int branches, float reach, int seed)
    {
        const int sides = 7;
        Tube(foot, foot + Vector3.up * (height * .12f), width, width * .56f, sides);
        Tube(foot + Vector3.up * (height * .12f), foot + Vector3.up * height, width * .56f, width * .36f, sides);
        for (int i = 0; i < branches; i++)
        {
            float angle = Chance(seed, 0) * Turn + i * Turn / branches;
            Tube(foot + Vector3.up * (height * (.55f + .08f * i)),
                foot + new Vector3(Mathf.Cos(angle) * reach, height * .94f, Mathf.Sin(angle) * reach), width * .23f, width * .12f, 5);
        }
    }

    // An open tube from one point to another
    public void Tube(Vector3 from, Vector3 to, float fromRadius, float toRadius, int sides)
    {
        Vector3 axis = (to - from).normalized;
        Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.right : Vector3.up).normalized, forward = Vector3.Cross(axis, right);
        int first = points.Count, firstTriangle = triangles.Count;
        for (int end = 0; end < 2; end++)
        for (int i = 0; i < sides; i++)
        {
            float angle = i * Turn / sides, radius = end == 0 ? fromRadius : toRadius;
            Add((end == 0 ? from : to) + (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * radius, Vector3.zero, 1f);
        }
        Vector3 middle = (from + to) * .5f;
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            Quad(first + i, first + next, first + sides + i, first + sides + next, middle);
        }
        Smooth(first, firstTriangle);
    }

    private static readonly Mesh[] puffs = new Mesh[6];
    private static Mesh tier;

    // A shared clump of leaves about a metre across, centred on its middle, for scenery merged from parts.
    // variant 0 to 2; simple: a single rough ball for far away
    public static Mesh Puff(int variant, bool simple = false)
    {
        int slot = variant + (simple ? 3 : 0);
        if (puffs[slot] != null) return puffs[slot];
        var clump = new FoliageMesh();
        clump.Crown(Vector3.zero, Vector3.one * (simple ? .5f : .46f), simple ? 0 : 4, 31 + variant * 17);
        return puffs[slot] = clump.Build("Foliage puff " + slot, true);
    }

    // A shared layer of a conifer, about a metre wide at its foot (y 0) with its tip at y 1
    public static Mesh Tier()
    {
        if (tier != null) return tier;
        var layer = new FoliageMesh();
        layer.Branches(Vector3.zero, 1f / 1.55f, .47f, true, 5);
        return tier = layer.Build("Foliage tier", true);
    }

    public Mesh Build(string name, bool readable = false)
    {
        var mesh = new Mesh { name = name };
        if (points.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        if (!readable) mesh.UploadMeshData(true);
        return mesh;
    }

    // 0 to 1, always the same for the same numbers
    private static float Chance(int seed, int i)
    {
        unchecked
        {
            uint n = (uint)seed * 374761393u + (uint)i * 668265263u;
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xffffu) / 65535f;
        }
    }

    private void Add(Vector3 p, Vector3 normal, float shade)
    {
        points.Add(p);
        normals.Add(normal);
        uvs.Add(new Vector2(p.x + p.z * .6f, p.y + p.z * .4f) / 1.5f);
        byte s = (byte)Mathf.RoundToInt(Mathf.Clamp01(shade) * 255f);
        colors.Add(new Color32(s, s, s, 255));
    }

    private void Quad(int a, int b, int c, int d, Vector3 inside)
    {
        Triangle(a, b, c, inside);
        Triangle(b, d, c, inside);
    }

    // Wound to face away from the point inside
    private void Triangle(int a, int b, int c, Vector3 inside)
    {
        Vector3 pa = points[a], pb = points[b], pc = points[c];
        bool outward = Vector3.Dot(Vector3.Cross(pb - pa, pc - pa), (pa + pb + pc) / 3f - inside) >= 0f;
        triangles.Add(a); triangles.Add(outward ? b : c); triangles.Add(outward ? c : b);
    }

    // Normals averaged over the faces added from these points and triangles on
    private void Smooth(int firstPoint, int firstTriangle)
    {
        for (int t = firstTriangle; t < triangles.Count; t += 3)
        {
            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            Vector3 n = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            normals[a] += n; normals[b] += n; normals[c] += n;
        }
        for (int i = firstPoint; i < normals.Count; i++) normals[i] = normals[i].sqrMagnitude > 1e-12f ? normals[i].normalized : Vector3.up;
    }

    private static void LobeShape()
    {
        if (lobePoints != null) return;
        float g = (1f + Mathf.Sqrt(5f)) * .5f;
        var corners = new List<Vector3>
        {
            new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g),
            new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1),
        };
        for (int i = 0; i < corners.Count; i++) corners[i] = corners[i].normalized;
        int[] faces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        var middles = new Dictionary<(int, int), int>();
        int Middle(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (middles.TryGetValue(key, out int m)) return m;
            corners.Add(((corners[a] + corners[b]) * .5f).normalized);
            return middles[key] = corners.Count - 1;
        }
        var split = new List<int>();
        for (int f = 0; f < faces.Length; f += 3)
        {
            int a = faces[f], b = faces[f + 1], c = faces[f + 2];
            int ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
            split.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
        }
        lobePoints = corners.ToArray();
        lobeTriangles = split.ToArray();
    }
}
