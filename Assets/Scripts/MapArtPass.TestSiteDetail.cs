using System.Collections.Generic;
using UnityEngine;

// Test Site 07 environment detail (runs on every peer at scene load, cosmetic only: no colliders, no
// real lights, nothing a shot, a bot or a player touches, so collision and navigation are unchanged):
//  - streets: curb faces and lips, gutters, storm drains, manholes, stop bars and arrows, asphalt
//    patches, cracks and oil stains, joints in the pavements and the courtyard's concrete
//  - ground: colour variation and tufts on grass and sand, and contact shading (darker bands of the
//    ground's own colour) round buildings, walls, cover and vehicles, and under trees
//  - buildings: a darker plinth, drip caps and sill shadows on windows, parapet coping and roof
//    shading, vents, hatches, skylights, roof patches, downpipes and lamps over the doors; porch
//    lamps, gutters and downpipes on the cottages
//  - the test tower: collars, base plates, hazard bands, deck joists and edge stripes, cab windows,
//    a conduit, instrument boxes and red warning lamps on the deck rail corners
//  - trees: extra canopy lumps, branches and tints seeded by position, so no two look the same
//  - interiors: the diner's menu board, clock, pendant lamps, table and counter items and kitchen
//    hoods; pegboards, posters and strip lights in the workshop, garage and depot. Wall items go only
//    where a raycast finds the wall and nothing stands in front of it
//  - outside the fence: low mounds, scrub, rocks, cacti, Joshua trees and varied trees, access tracks,
//    bunkers, a radar dish, highway billboards, low hills between the mesas and banded hoodoo spires
// Ground details lie on the flat surface blocks found at load, in their own material's colour, and are
// skipped where they would cross a marking, the sector paint or another surface. Everything is merged
// into one mesh per colour (ground and buildings receive shadows), plus one glow batch per lamp colour.
public sealed partial class MapArtPass
{
    private const int BaseGround = -2;
    // Stacking heights over a surface, so overlapping pieces never share a plane: colour variation,
    // contact shading, joints and gutters, cracks and markings, then the layers of drains and manholes.
    // 12 mm apart and 15 mm off the surface, so they hold apart in a WebGL (non-reversed) depth buffer
    private const float L1 = .015f, L2 = .027f, L3 = .039f, L4 = .051f, L5 = .063f, L6 = .075f;

    private static readonly Color TsSand = new Color(.788f, .722f, .592f);
    private static readonly Color TsSandDark = new Color(.682f, .612f, .486f);
    private static readonly Color TsMesa = new Color(.663f, .502f, .416f);
    private static readonly Color TsGrassLight = new Color(.53f, .57f, .42f);
    private static readonly Color TsGrassDark = new Color(.40f, .48f, .37f);
    private static readonly Color TsDirt = new Color(.60f, .55f, .44f);
    private static readonly Color TsAsphaltDark = new Color(.155f, .2f, .255f);
    private static readonly Color TsAsphaltLight = new Color(.235f, .285f, .345f);
    private static readonly Color TsCrack = new Color(.11f, .14f, .18f);
    private static readonly Color TsCurbFace = new Color(.6f, .66f, .72f);
    private static readonly Color TsCurbTop = new Color(.8f, .84f, .88f);
    private static readonly Color TsPaint = new Color(.89f, .91f, .933f);
    private static readonly Color TsCream = new Color(.81f, .85f, .89f);
    private static readonly Color TsOrange = new Color(.73f, .63f, .51f);
    private static readonly Color TsTurquoise = new Color(.32f, .52f, .67f);
    private static readonly Color TsConcrete = new Color(.55f, .62f, .7f);
    private static readonly Color TsYellow = new Color(.804f, .682f, .431f);
    private static readonly Color TsCoral = new Color(.62f, .36f, .24f);
    private static readonly Color TsRed = new Color(.659f, .337f, .314f);
    private static readonly Color TsRoof = new Color(.596f, .647f, .706f);
    private static readonly Color TsMetal = new Color(.32f, .41f, .5f);
    private static readonly Color TsChrome = new Color(.765f, .8f, .839f);
    private static readonly Color TsWood = new Color(.549f, .451f, .376f);
    private static readonly Color TsBark = new Color(.373f, .306f, .263f);
    private static readonly Color TsCactus = new Color(.36f, .47f, .36f);
    private static readonly Color TsScrub = new Color(.56f, .55f, .40f);
    private static readonly Color[] TsFoliage =
    {
        new Color(.42f, .498f, .345f), new Color(.31f, .388f, .278f), new Color(.5f, .53f, .33f), new Color(.36f, .47f, .4f),
    };
    private static readonly Color TsWarmLamp = new Color(1f, .902f, .722f);
    private static readonly Color TsWarnLamp = new Color(.95f, .32f, .25f);
    private static readonly Color TsTube = new Color(.86f, .93f, 1f);

    // The kit's building styles: module name prefix, wall, trim, parapet height, storeys
    private static readonly string[] StyleNames = { "Diner", "Workshop", "Garage", "Depot" };
    private static readonly Color[] StyleWall = { TsCream, TsOrange, TsTurquoise, TsConcrete };
    private static readonly Color[] StyleTrim = { TsTurquoise, TsCream, TsCream, TsYellow };
    private static readonly float[] StyleFascia = { 2.9f, 1.4f, 2.9f, 2.9f };

    private struct SiteSlab
    {
        public Bounds bounds;
        public Color color;
        public string kind;
    }

    private readonly List<SiteSlab> siteSlabs = new();
    private readonly Dictionary<Vector2Int, List<int>> slabCells = new();
    private readonly List<Vector4> siteAvoid = new(), sitePatches = new();
    private readonly List<(Vector4 rect, float tone)> siteShades = new();
    private readonly Dictionary<string, List<Transform>> siteProps = new();
    private readonly StaticGeometry siteGround = new(), siteBuild = new(), siteFar = new();
    private readonly List<Matrix4x4> warmBulbs = new(), warnBulbs = new(), stripTubes = new();
    private readonly List<Mesh> siteGlowMeshes = new();
    private System.Random siteRandom;
    // The plain ground under the map (Test Site's sand; Downtown's asphalt) and where it lies
    private Rect siteArea = new Rect(-2f, -2f, 124f, 94f);
    private Color siteBaseColor = TsSand;
    private string siteBaseKind = "Sand";
    private static Mesh[] blobMeshes;
    private static Mesh coneMesh;

    private void BuildTestSiteDetail()
    {
        siteRandom = new System.Random(707);
        IndexSiteGround();
        CollectSiteProps();
        SiteAvoidSectorPaint();

        StreetDetail();
        TreeVariety();
        ContactShading();
        SurfaceVariation();
        foreach (Transform t in SiteProps("Diner")) { BuildingShell(t, 0, new Vector2(22f, 18f)); DinerInterior(t); }
        foreach (Transform t in SiteProps("Radio Workshop")) { BuildingShell(t, 1, new Vector2(22f, 18f)); WorkshopInterior(t); }
        foreach (Transform t in SiteProps("Garage")) { BuildingShell(t, 2, new Vector2(16f, 14f)); ShedInterior(t, false); }
        foreach (Transform t in SiteProps("CD Depot")) { BuildingShell(t, 3, new Vector2(16f, 14f)); ShedInterior(t, true); }
        foreach (string name in new[] { "Cottage Coral", "Cottage Turquoise", "Cottage Cream", "Cottage Orange" })
            foreach (Transform t in SiteProps(name)) CottageDetail(t);
        foreach (Transform t in SiteProps("Test Tower")) TowerDetail(t);
        Outskirts();

        var leaves = MapSurface.Foliage(TsFoliage);
        siteGround.Flush(this, "Test Site ground detail", true, leaves);
        siteBuild.Flush(this, "Test Site building detail", true, leaves);
        siteFar.Flush(this, "Test Site outskirts", false, leaves);
        FlushGlow("Test Site lamps", PrimitiveType.Sphere, warmBulbs, TsWarmLamp);
        FlushGlow("Test Site warning lamps", PrimitiveType.Sphere, warnBulbs, TsWarnLamp);
        FlushGlow("Test Site strip lights", PrimitiveType.Cube, stripTubes, TsTube);
        siteSlabs.Clear(); slabCells.Clear(); siteProps.Clear(); siteAvoid.Clear(); sitePatches.Clear(); siteShades.Clear();
    }

    private void FlushGlow(string name, PrimitiveType type, List<Matrix4x4> placements, Color color)
    {
        if (placements.Count == 0) return;
        Renderer r = Merged(name, type, placements, color, true);
        siteGlowMeshes.Add(r.GetComponent<MeshFilter>().sharedMesh);
        placements.Clear();
    }

    private void ReleaseTestSiteDetail()
    {
        siteGround.Release(); siteBuild.Release(); siteFar.Release();
        foreach (Mesh mesh in siteGlowMeshes) if (mesh != null) Destroy(mesh);
        siteGlowMeshes.Clear();
    }

    // ---------------------------------------------------------------- lookups

    private static Color Shade(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);
    private float Rand(float a, float b) => a + (float)siteRandom.NextDouble() * (b - a);
    private static Vector2Int SlabCell(float x, float z) => new Vector2Int(Mathf.FloorToInt(x / 8f), Mathf.FloorToInt(z / 8f));

    private static string SiteName(Transform t)
    {
        string n = t.name;
        if (n.EndsWith("(Clone)")) n = n.Substring(0, n.Length - 7).Trim();
        int suffix = n.LastIndexOf(" (", System.StringComparison.Ordinal);
        return suffix >= 0 ? n.Substring(0, suffix) : n;
    }

    private void CollectSiteProps()
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
        {
            if (t.IsChildOf(transform)) continue;
            string n = SiteName(t);
            if (!siteProps.TryGetValue(n, out List<Transform> list)) siteProps[n] = list = new List<Transform>();
            list.Add(t);
        }
    }

    private List<Transform> SiteProps(string name) =>
        siteProps.TryGetValue(name, out List<Transform> list) ? list : new List<Transform>();

    // The flat surface blocks (roads, pavements, grass, paint lines) with their material colours
    private void IndexSiteGround()
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!r.enabled || r.transform.IsChildOf(transform)) continue;
            Bounds b = r.bounds;
            if (b.size.y > .3f || b.max.y > .3f || b.max.y < -.01f || b.size.x * b.size.z < .2f) continue;
            if (b.size.x > 130f || b.size.z > 100f || b.max.x < -2f || b.min.x > 122f || b.max.z < -2f || b.min.z > 92f) continue;
            Material m = r.sharedMaterial;
            if (m == null) continue;
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.gray;
            c.a = 1f;
            AddSiteSlab(b, c, m.name.Replace(" (Instance)", ""));
        }
    }

    private void AddSiteSlab(Bounds b, Color c, string kind)
    {
        int index = siteSlabs.Count;
        siteSlabs.Add(new SiteSlab { bounds = b, color = c, kind = kind });
        Vector2Int lo = SlabCell(b.min.x, b.min.z), hi = SlabCell(b.max.x, b.max.z);
        for (int x = lo.x; x <= hi.x; x++)
            for (int z = lo.y; z <= hi.y; z++)
            {
                var key = new Vector2Int(x, z);
                if (!slabCells.TryGetValue(key, out List<int> list)) slabCells[key] = list = new List<int>();
                list.Add(index);
            }
    }

    // The visible surface at a point: the highest flat block over it, the plain ground inside the
    // map, or -1 outside
    private int SlabAt(float x, float z)
    {
        bool inside = x > siteArea.xMin && x < siteArea.xMax && z > siteArea.yMin && z < siteArea.yMax;
        int best = inside ? BaseGround : -1;
        float top = inside ? 0f : float.MinValue;
        if (slabCells.TryGetValue(SlabCell(x, z), out List<int> list))
            foreach (int i in list)
            {
                Bounds b = siteSlabs[i].bounds;
                if (x <= b.min.x + .01f || x >= b.max.x - .01f || z <= b.min.z + .01f || z >= b.max.z - .01f || b.max.y <= top) continue;
                best = i;
                top = b.max.y;
            }
        return best;
    }

    private float SlabTop(int s) => s >= 0 ? siteSlabs[s].bounds.max.y : 0f;
    private Color SlabColor(int s) => s >= 0 ? siteSlabs[s].color : siteBaseColor;
    private string SlabKind(int s) => s >= 0 ? siteSlabs[s].kind : s == BaseGround ? siteBaseKind : "";

    private bool Shadeable(int s)
    {
        string k = SlabKind(s);
        return k == "Asphalt" || k == "Concrete" || k == "Sidewalk" || k == "Grass" || k == "SandDark" || k == "Sand";
    }

    private bool Avoided(Vector3 p, float r)
    {
        foreach (Vector4 a in siteAvoid)
            if (Mathf.Abs(p.x - a.x) < a.z + r && Mathf.Abs(p.z - a.y) < a.w + r) return true;
        return false;
    }

    // Colour patches of different tones on one plane must not overlap: reserve a square for each
    private bool PatchFree(Vector3 c, float half)
    {
        foreach (Vector4 a in sitePatches)
            if (Mathf.Abs(c.x - a.x) < a.z + half && Mathf.Abs(c.z - a.y) < a.z + half) return false;
        sitePatches.Add(new Vector4(c.x, c.z, half, half));
        return true;
    }

    // Whether a rectangle (half sizes along q's x and z) lies on one surface only
    private bool SameSlab(Vector3 c, Quaternion q, float hx, float hz, out int slab)
    {
        slab = SlabAt(c.x, c.z);
        if (slab == -1 || Avoided(c, Mathf.Max(hx, hz))) return false;
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                if (i == 0 && j == 0) continue;
                Vector3 p = c + q * new Vector3(i * hx, 0f, j * hz);
                if (SlabAt(p.x, p.z) != slab) return false;
            }
        // No other surface at its height or above (a paint line, a raised pavement) anywhere under it,
        // however thin: tested on the rectangle's bounding box
        Vector3 ax = q * new Vector3(hx, 0f, 0f), az = q * new Vector3(0f, 0f, hz);
        float ex = Mathf.Abs(ax.x) + Mathf.Abs(az.x), ez = Mathf.Abs(ax.z) + Mathf.Abs(az.z), top = SlabTop(slab) - .001f;
        Vector2Int lo = SlabCell(c.x - ex, c.z - ez), hi = SlabCell(c.x + ex, c.z + ez);
        for (int x = lo.x; x <= hi.x; x++)
            for (int z = lo.y; z <= hi.y; z++)
            {
                if (!slabCells.TryGetValue(new Vector2Int(x, z), out List<int> list)) continue;
                foreach (int i in list)
                {
                    if (i == slab) continue;
                    Bounds b = siteSlabs[i].bounds;
                    if (b.max.y >= top && b.min.x < c.x + ex - .005f && b.max.x > c.x - ex + .005f && b.min.z < c.z + ez - .005f && b.max.z > c.z - ez + .005f)
                        return false;
                }
            }
        return true;
    }

    // Contact shading of different tones on one plane must not overlap: reserve each piece's bounding
    // box with its tone, and refuse a piece that overlaps one of another tone
    private bool ShadeFree(Vector3 c, Quaternion q, float hx, float hz, float k)
    {
        Vector3 ax = q * new Vector3(hx, 0f, 0f), az = q * new Vector3(0f, 0f, hz);
        float ex = Mathf.Abs(ax.x) + Mathf.Abs(az.x), ez = Mathf.Abs(ax.z) + Mathf.Abs(az.z);
        foreach (var (rect, tone) in siteShades)
            if (tone != k && Mathf.Abs(c.x - rect.x) < rect.z + ex - .01f && Mathf.Abs(c.z - rect.y) < rect.w + ez - .01f) return false;
        siteShades.Add((new Vector4(c.x, c.z, ex, ez), k));
        return true;
    }

    // A flat piece lying on a surface, its top 'lift' above it
    private void GroundDecal(StaticGeometry batch, int slab, Vector3 c, Quaternion q, float sx, float sz, Color color, float lift, bool disc = false)
        => TopDecal(batch, SlabTop(slab), c, q, sx, sz, color, lift, disc);

    // A flat piece lying on any flat top at height 'top'
    private static void TopDecal(StaticGeometry batch, float top, Vector3 c, Quaternion q, float sx, float sz, Color color, float lift, bool disc = false)
        => batch.AddFlat(top, c, q, sx, sz, color, lift, disc);

    // Keep decals off the sector paint (MapArtPass.TestSite.cs), both halves
    private void SiteAvoidSectorPaint()
    {
        var spots = new (float x, float z, float hx, float hz)[]
        {
            (36.5f, 29.5f, 1f, 3.6f), (83.5f, 29.5f, 1f, 3.6f),
            (22f, 29.5f, 2.3f, 2.3f), (61.5f, 29.5f, 2.3f, 2.3f), (100f, 31f, 2.3f, 2.3f),
            (37.5f, 8f, 1.9f, 1.9f), (60f, 11.2f, 1.9f, 1.9f), (82.5f, 8f, 1.9f, 1.9f),
        };
        foreach (var s in spots)
        {
            siteAvoid.Add(new Vector4(s.x, s.z, s.hx, s.hz));
            siteAvoid.Add(new Vector4(120f - s.x, 90f - s.z, s.hx, s.hz));
        }
    }

    // ---------------------------------------------------------------- streets

    private void StreetDetail()
    {
        Curbs();
        StreetMarkings();
    }

    private void Curbs()
    {
        // Curbs: wherever a raised pavement or apron meets asphalt, a curb face, a lighter lip, a
        // darker gutter and every so often a storm drain
        for (int i = 0; i < siteSlabs.Count; i++)
        {
            SiteSlab s = siteSlabs[i];
            Bounds b = s.bounds;
            if ((s.kind != "Sidewalk" && s.kind != "Concrete") || b.max.y < .1f || b.min.y > .05f) continue;
            for (int side = 0; side < 4; side++)
            {
                Quaternion q = Quaternion.Euler(0f, side * 90f, 0f);
                Vector3 n = q * Vector3.forward;
                bool alongX = side % 2 == 0;
                float from = alongX ? b.min.x : b.min.z, to = alongX ? b.max.x : b.max.z;
                float edge = side == 0 ? b.max.z : side == 1 ? b.max.x : side == 2 ? b.min.z : b.min.x;
                int run = 0;
                for (float a = from + .5f; a < to - .45f; a += 1f, run++)
                {
                    Vector3 e = alongX ? new Vector3(a, 0f, edge) : new Vector3(edge, 0f, a);
                    Vector3 road = e + n * .2f;
                    int asphalt = SlabAt(road.x, road.z);
                    Vector3 lip = e - n * .11f;
                    if (SlabKind(asphalt) != "Asphalt" || SlabAt(lip.x, lip.z) != i || Avoided(e, .5f)) continue;
                    float top = b.max.y, low = SlabTop(asphalt);
                    Part(siteGround, TsCurbFace, new Vector3(e.x, (top + low) * .5f, e.z) + n * .006f, q, new Vector3(1f, top - low, .012f));
                    GroundDecal(siteGround, i, lip, q, 1f, .22f, TsCurbTop, L4);
                    Vector3 gutter = e + n * .19f;
                    if (!SameSlab(gutter, q, .5f, .17f, out int g) || g != asphalt) continue;
                    GroundDecal(siteGround, g, gutter, q, 1f, .36f, Shade(SlabColor(g), .82f), L3);
                    if (run % 11 != 6) continue;
                    Vector3 drain = e + n * .36f;
                    if (!SameSlab(drain, q, .5f, .32f, out int d) || d != asphalt) continue;
                    GroundDecal(siteGround, d, drain, q, .95f, .6f, Steel, L4);
                    GroundDecal(siteGround, d, drain, q, .8f, .46f, Ink, L5);
                    for (int k = -1; k <= 1; k++)
                        GroundDecal(siteGround, d, drain + q * new Vector3(k * .2f, 0f, 0f), q, .05f, .44f, Steel, L6);
                    siteAvoid.Add(new Vector4(drain.x, drain.z, .55f, .55f));
                    Part(siteGround, Ink, new Vector3(e.x, low + .07f, e.z) + n * .013f, q, new Vector3(.8f, .055f, .01f));
                }
            }
        }
    }

    private void StreetMarkings()
    {
        for (int half = 0; half < 2; half++)
        {
            bool turned = half == 1;
            Vector3 P(float x, float z) => turned ? new Vector3(120f - x, 0f, 90f - z) : new Vector3(x, 0f, z);
            Quaternion Yaw(float yaw) => Quaternion.Euler(0f, turned ? yaw + 180f : yaw, 0f);

            // Stop bars before the zebra crossings, lane arrows
            foreach (var (x, z) in new[] { (46.6f, 27.85f), (53.4f, 31.15f), (66.6f, 27.85f), (73.4f, 31.15f) })
                if (SameSlab(P(x, z), Quaternion.identity, .2f, 1.45f, out int s) && SlabKind(s) == "Asphalt")
                {
                    GroundDecal(siteGround, s, P(x, z), Quaternion.identity, .4f, 2.9f, TsPaint, L4);
                    siteAvoid.Add(new Vector4(P(x, z).x, P(x, z).z, .2f, 1.45f));
                }
            LaneArrow(P(40.5f, 27.8f), Yaw(90f));
            LaneArrow(P(79.5f, 31.2f), Yaw(-90f));

            // Manholes
            foreach (var (x, z) in new[] { (44.5f, 28f), (76.5f, 31.3f), (8f, 27.5f), (98f, 20f), (60f, 7.5f) })
            {
                Vector3 c = P(x, z);
                if (!SameSlab(c, Quaternion.identity, .5f, .5f, out int s) || SlabKind(s) != "Asphalt") continue;
                GroundDecal(siteGround, s, c, Quaternion.identity, .98f, .98f, Steel, L4, true);
                GroundDecal(siteGround, s, c, Quaternion.identity, .84f, .84f, Deep, L5, true);
                for (int k = -1; k <= 1; k += 2)
                    GroundDecal(siteGround, s, c + new Vector3(k * .16f, 0f, 0f), Quaternion.identity, .05f, .62f, Steel, L6);
                GroundDecal(siteGround, s, c, Quaternion.identity, .62f, .05f, Steel, L6);
                siteAvoid.Add(new Vector4(c.x, c.z, .5f, .5f));
            }
        }
    }

    private void LaneArrow(Vector3 c, Quaternion q)
    {
        if (!SameSlab(c, q, .5f, 1.3f, out int s) || SlabKind(s) != "Asphalt") return;
        GroundDecal(siteGround, s, c - q * new Vector3(0f, 0f, .25f), q, .18f, 1.7f, TsPaint, L4);
        for (int side = -1; side <= 1; side += 2)
        {
            Quaternion r = q * Quaternion.Euler(0f, side * 35f, 0f);
            GroundDecal(siteGround, s, c + q * new Vector3(side * .22f, 0f, .72f), r, .16f, .8f, TsPaint, L4);
        }
        siteAvoid.Add(new Vector4(c.x, c.z, 1.3f, 1.3f));
    }

    // Patches, cracks and oil on the asphalt; joints and stains on pavements and concrete; patches,
    // worn earth and tufts on the grass; pebbles and darker drifts on the sand
    private void SurfaceVariation()
    {
        for (int i = 0; i < siteSlabs.Count; i++)
        {
            SiteSlab s = siteSlabs[i];
            Bounds b = s.bounds;
            float area = b.size.x * b.size.z;
            if (area < 6f || b.min.x < -1f || b.max.x > 121f || b.min.z < -1f || b.max.z > 91f) continue;
            Vector3 RandomIn() => new Vector3(Rand(b.min.x, b.max.x), 0f, Rand(b.min.z, b.max.z));
            switch (s.kind)
            {
                case "Asphalt":
                    for (int k = 0; k < area / 28f; k++)
                    {
                        Vector3 c = RandomIn();
                        Quaternion q = Quaternion.Euler(0f, (siteRandom.Next(2) * 90f) + Rand(-6f, 6f), 0f);
                        float sx = Rand(.8f, 3.2f), sz = Rand(.6f, 2.2f);
                        if (SameSlab(c, q, sx * .5f, sz * .5f, out int at) && at == i && PatchFree(c, Mathf.Max(sx, sz) * .5f))
                            GroundDecal(siteGround, i, c, q, sx, sz, k % 3 == 0 ? TsAsphaltLight : TsAsphaltDark, L1);
                    }
                    for (int k = 0; k < area / 40f; k++) Crack(i, RandomIn());
                    for (int k = 0; k < area / 140f; k++)
                    {
                        Vector3 c = RandomIn();
                        float r = Rand(.35f, .75f), sx = r * Rand(1f, 1.5f);
                        if (SameSlab(c, Quaternion.identity, sx * .5f + .4f, r * .5f + .4f, out int at) && at == i && PatchFree(c, sx * .5f))
                            GroundDecal(siteGround, i, c, Quaternion.identity, sx, r, TsCrack, L1, true);
                    }
                    break;
                case "Sidewalk":
                case "Concrete":
                    Joints(i, s.kind == "Sidewalk" ? 1.5f : 3f, Shade(s.color, .8f));
                    for (int k = 0; k < area / 70f; k++)
                    {
                        Vector3 c = RandomIn();
                        float sx = Rand(.8f, 2.4f), sz = Rand(.8f, 2.4f);
                        if (SameSlab(c, Quaternion.identity, sx * .5f, sz * .5f, out int at) && at == i && PatchFree(c, Mathf.Max(sx, sz) * .5f))
                            GroundDecal(siteGround, i, c, Quaternion.identity, sx, sz, Shade(s.color, k % 2 == 0 ? .93f : 1.05f), L1);
                    }
                    break;
                case "Grass":
                    for (int k = 0; k < area / 16f; k++)
                    {
                        Vector3 c = RandomIn();
                        if (!PatchFree(c, 2f)) continue;
                        Color tone = k % 7 == 0 ? TsDirt : k % 2 == 0 ? TsGrassLight : TsGrassDark;
                        int blobs = 2 + siteRandom.Next(3);
                        for (int j = 0; j < blobs; j++)
                        {
                            Vector3 p = c + new Vector3(Rand(-1.2f, 1.2f), 0f, Rand(-1.2f, 1.2f));
                            float r = Rand(.5f, 1.5f), sz = r * Rand(.7f, 1.1f);
                            if (SameSlab(p, Quaternion.identity, r * .5f, sz * .5f, out int at) && at == i)
                                GroundDecal(siteGround, i, p, Quaternion.identity, r, sz, tone, L1, true);
                        }
                        if (k % 2 == 0) Tufts(i, c);
                    }
                    break;
                case "SandDark":
                    for (int k = 0; k < area / 22f; k++)
                    {
                        Vector3 c = RandomIn();
                        float r = Rand(.8f, 2f), sz = r * Rand(.6f, 1f);
                        if (SameSlab(c, Quaternion.identity, r * .5f, sz * .5f, out int at) && at == i && PatchFree(c, r * .5f))
                            GroundDecal(siteGround, i, c, Quaternion.identity, r, sz, Shade(s.color, k % 2 == 0 ? .9f : 1.06f), L1, true);
                        if (k % 3 == 0) Pebbles(i, c);
                    }
                    break;
            }
        }
    }

    private void Crack(int slab, Vector3 start)
    {
        float angle = Rand(0f, 360f);
        Vector3 p = start;
        for (int seg = 0; seg < 8; seg++)
        {
            angle += Rand(-38f, 38f);
            Quaternion q = Quaternion.Euler(0f, angle, 0f);
            float len = Rand(.18f, .5f);
            Vector3 mid = p + q * new Vector3(0f, 0f, len * .5f);
            if (!SameSlab(mid, q, .03f, len * .5f, out int at) || at != slab) return;
            GroundDecal(siteGround, slab, mid, q, .034f - seg * .003f, len + .02f, TsCrack, L4);
            p += q * new Vector3(0f, 0f, len);
        }
    }

    // Expansion joints across a pavement every 'spacing' metres (both ways on wide slabs), cut where
    // another surface lies over it
    private void Joints(int slab, float spacing, Color color)
    {
        Bounds b = siteSlabs[slab].bounds;
        for (int axis = 0; axis < 2; axis++)
        {
            bool acrossX = axis == 0;
            float length = acrossX ? b.size.x : b.size.z, width = acrossX ? b.size.z : b.size.x;
            if (Mathf.Min(b.size.x, b.size.z) < 1.2f) { if (length < width) continue; }
            else if (length < 6f) continue;
            float from = acrossX ? b.min.x : b.min.z, to = acrossX ? b.max.x : b.max.z;
            float wFrom = acrossX ? b.min.z : b.min.x, wTo = acrossX ? b.max.z : b.max.x;
            for (float a = from + spacing; a < to - .3f; a += spacing)
                for (float w = wFrom; w < wTo - .05f; w += 1f)
                {
                    float piece = Mathf.Min(1f, wTo - w);
                    Vector3 c = acrossX ? new Vector3(a, 0f, w + piece * .5f) : new Vector3(w + piece * .5f, 0f, a);
                    Quaternion q = acrossX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                    if (SameSlab(c, q, .015f, piece * .5f, out int at))
                    {
                        if (at == slab) GroundDecal(siteGround, slab, c, q, .03f, piece, color, L3);
                        continue;
                    }
                    // Up to the curb or paint that crosses it
                    for (int k = 0; k < 5; k++)
                    {
                        Vector3 part = c + q * new Vector3(0f, 0f, (k - 2) * piece * .2f);
                        if (SameSlab(part, q, .015f, piece * .1f, out at) && at == slab) GroundDecal(siteGround, slab, part, q, .03f, piece * .2f, color, L3);
                    }
                }
        }
    }

    private void Tufts(int slab, Vector3 c)
    {
        int n = 3 + siteRandom.Next(4);
        for (int k = 0; k < n; k++)
        {
            Vector3 p = c + new Vector3(Rand(-1.5f, 1.5f), 0f, Rand(-1.5f, 1.5f));
            if (SlabAt(p.x, p.z) != slab || Avoided(p, .3f)) continue;
            float s = Rand(.14f, .26f);
            siteGround.Add(SiteCone(), TsFoliage[siteRandom.Next(TsFoliage.Length)],
                Matrix4x4.TRS(new Vector3(p.x, SlabTop(slab), p.z), Quaternion.Euler(0f, Rand(0f, 360f), 0f), new Vector3(s, s * Rand(1.2f, 1.8f), s)));
        }
    }

    private void Pebbles(int slab, Vector3 c)
    {
        int n = 2 + siteRandom.Next(4);
        for (int k = 0; k < n; k++)
        {
            Vector3 p = c + new Vector3(Rand(-1f, 1f), 0f, Rand(-1f, 1f));
            if (SlabAt(p.x, p.z) != slab || Avoided(p, .3f)) continue;
            float s = Rand(.12f, .3f);
            siteGround.Add(SiteBlob(k % 3), k % 2 == 0 ? TsMesa : TsSandDark,
                Matrix4x4.TRS(new Vector3(p.x, SlabTop(slab) + s * .15f, p.z), Quaternion.Euler(0f, Rand(0f, 360f), 0f), new Vector3(s, s * .6f, s * .85f)));
        }
    }

    // ---------------------------------------------------------------- contact shading

    private void ContactShading()
    {
        // Buildings (pivot at the south-west corner, or the middle for the cottages)
        foreach (var (name, min, max) in new[]
        {
            ("Diner", new Vector2(0f, 0f), new Vector2(22f, 18f)), ("Radio Workshop", new Vector2(0f, 0f), new Vector2(22f, 18f)),
            ("Garage", new Vector2(0f, 0f), new Vector2(16f, 14f)), ("CD Depot", new Vector2(0f, 0f), new Vector2(16f, 14f)),
            ("Cottage Coral", new Vector2(-6.05f, -3.55f), new Vector2(6.05f, 3.55f)), ("Cottage Turquoise", new Vector2(-6.05f, -3.55f), new Vector2(6.05f, 3.55f)),
            ("Cottage Cream", new Vector2(-6.05f, -3.55f), new Vector2(6.05f, 3.55f)), ("Cottage Orange", new Vector2(-6.05f, -3.55f), new Vector2(6.05f, 3.55f)),
        })
            foreach (Transform t in SiteProps(name))
            {
                Quaternion q = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
                Vector3 c = t.TransformPoint(new Vector3((min.x + max.x) * .5f, 0f, (min.y + max.y) * .5f));
                ShadeRing(c, q, (max - min) * .5f, .4f, .6f);
            }

        // Walls, cover and yard props: a band round their own ground colliders
        foreach (string name in new[]
        {
            "Planter Wall 4m", "Low Wall 4m", "Blast Wall 5m", "Sandbags 3m", "Kiosk", "Jersey Barrier", "Hedge 2m",
            "Shed Turquoise", "Shed Coral", "Shed Wood", "Dumpster", "Generator", "Transformer", "Crate Stack", "Crate",
            "Barrel Group", "Barrel Red", "Tire Stack", "Picnic Table", "Planter Round", "Welcome Sign", "Bench",
        })
            foreach (Transform t in SiteProps(name))
                if (Footprint(t, out Vector3 c, out Vector2 half, out Quaternion q))
                    ShadeRing(c, q, half, .25f, half.x > 1.5f || half.y > 1.5f ? .35f : 0f);

        // Vehicles: dark underneath, a thin band round
        foreach (string name in new[] { "Car Coral", "Car Yellow", "Car Turquoise", "Pickup Truck", "Delivery Van", "Camper Trailer" })
            foreach (Transform t in SiteProps(name))
            {
                if (!Footprint(t, out Vector3 c, out Vector2 half, out Quaternion q)) continue;
                if (SameSlab(c, q, half.x * .95f, half.y * .95f, out int s) && Shadeable(s) && SlabTop(s) < .2f && ShadeFree(c, q, half.x * .95f, half.y * .95f, .6f))
                    GroundDecal(siteGround, s, c, q, half.x * 1.9f, half.y * 1.9f, Shade(SlabColor(s), .6f), L2);
                ShadeRing(c, q, half, .22f, 0f);
            }
    }

    private void ShadeRing(Vector3 center, Quaternion q, Vector2 half, float inner, float outer)
    {
        for (int side = 0; side < 4; side++)
        {
            Quaternion r = q * Quaternion.Euler(0f, side * 90f, 0f);
            float along = side % 2 == 0 ? half.x : half.y, depth = side % 2 == 0 ? half.y : half.x;
            int n = Mathf.Max(1, Mathf.RoundToInt(along * 2f / 1.2f));
            float seg = along * 2f / n;
            for (int i = 0; i < n; i++)
            {
                float a = -along + seg * (i + .5f);
                ShadeBand(center + r * new Vector3(a, 0f, depth + inner * .5f), r, seg, inner, .68f);
                if (outer > 0f) ShadeBand(center + r * new Vector3(a, 0f, depth + inner + outer * .5f), r, seg, outer, .83f);
            }
        }
    }

    private void ShadeBand(Vector3 c, Quaternion r, float length, float width, float k)
    {
        if (!SameSlab(c, r, length * .5f, width * .5f, out int slab) || SlabTop(slab) > .2f || !Shadeable(slab) ||
            !ShadeFree(c, r, length * .5f, width * .5f, k)) return;
        GroundDecal(siteGround, slab, c, r, length, width, Shade(SlabColor(slab), k), L2);
    }

    // The rectangle (in the object's own turn) round its box colliders that reach the ground
    private static bool Footprint(Transform t, out Vector3 center, out Vector2 half, out Quaternion q)
    {
        q = Quaternion.Euler(0f, t.eulerAngles.y, 0f);
        center = t.position; half = Vector2.zero;
        bool any = false;
        float x0 = 0f, x1 = 0f, z0 = 0f, z1 = 0f;
        Quaternion back = Quaternion.Inverse(q);
        foreach (BoxCollider box in t.GetComponentsInChildren<BoxCollider>(false))
        {
            if (box.isTrigger) continue;
            Transform bt = box.transform;
            if (bt.TransformPoint(box.center - new Vector3(0f, box.size.y * .5f, 0f)).y > t.position.y + .4f) continue;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = bt.TransformPoint(box.center + new Vector3((i & 1) == 0 ? -box.size.x : box.size.x, 0f, (i & 2) == 0 ? -box.size.z : box.size.z) * .5f);
                Vector3 l = back * (corner - t.position);
                if (!any) { x0 = x1 = l.x; z0 = z1 = l.z; any = true; }
                else { x0 = Mathf.Min(x0, l.x); x1 = Mathf.Max(x1, l.x); z0 = Mathf.Min(z0, l.z); z1 = Mathf.Max(z1, l.z); }
            }
        }
        if (!any || x1 - x0 > 30f || z1 - z0 > 30f) return false;
        half = new Vector2((x1 - x0) * .5f, (z1 - z0) * .5f);
        center = t.position + q * new Vector3((x0 + x1) * .5f, 0f, (z0 + z1) * .5f);
        center.y = 0f;
        return true;
    }

    // ---------------------------------------------------------------- buildings

    private void LocalPart(Transform t, Color color, Vector3 p, Vector3 size, PrimitiveType type = PrimitiveType.Cube, Quaternion? rotation = null)
        => siteBuild.Add(type, color, t.localToWorldMatrix * Matrix4x4.TRS(p, rotation ?? Quaternion.identity, size));

    // A cylinder from a to b (local to t)
    private void LocalStick(Transform t, Color color, Vector3 a, Vector3 b, float radius)
        => LocalPart(t, color, (a + b) * .5f, new Vector3(radius * 2f, (b - a).magnitude * .5f, radius * 2f), PrimitiveType.Cylinder,
            Quaternion.FromToRotation(Vector3.up, b - a));

    private void Bulb(List<Matrix4x4> list, Transform t, Vector3 p, float size)
        => list.Add(t.localToWorldMatrix * Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * size));

    private void BuildingShell(Transform root, int style, Vector2 size)
    {
        Vector3 middle = root.TransformPoint(new Vector3(size.x * .5f, 0f, size.y * .5f));
        Color wall = StyleWall[style], trim = StyleTrim[style];
        float fascia = StyleFascia[style];
        int storeys = style == 1 ? 2 : 1;
        float roof = storeys * 4.5f + fascia - .3f;
        string prefix = StyleNames[style] + " ";
        var doors = new List<(Transform t, float s)>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
        {
            string n = SiteName(t);
            if (!n.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
            string module = n.Substring(prefix.Length);
            bool ground = root.InverseTransformPoint(t.position).y < .5f;
            float s = Vector3.Dot(t.forward, t.position - middle) >= 0f ? 1f : -1f;
            switch (module)
            {
                case "Wall":
                case "Window":
                case "Window Glazed":
                    if (ground) LocalPart(t, Shade(wall, .78f), new Vector3(0f, .2f, s * .17f), new Vector3(2f, .4f, .04f));
                    if (module == "Wall") break;
                    LocalPart(t, Shade(trim, .8f), new Vector3(0f, 3.36f, s * .2f), new Vector3(2.12f, .1f, .16f));
                    LocalPart(t, Deep, new Vector3(0f, .87f, s * .155f), new Vector3(1.88f, .04f, .012f));
                    break;
                case "Door":
                    doors.Add((t, s));
                    break;
                case "Fascia":
                    LocalPart(t, TsCurbTop, new Vector3(0f, fascia + .03f, 0f), new Vector3(2.02f, .06f, .44f));
                    LocalPart(t, Shade(TsRoof, .8f), new Vector3(0f, fascia - .3f + .008f, -s * .45f), new Vector3(2f, .016f, .6f));
                    break;
                case "Corner":
                    LocalPart(t, TsCurbTop, new Vector3(0f, storeys * 4.5f + fascia + .03f, 0f), new Vector3(.5f, .06f, .5f));
                    break;
            }
        }

        // Lamps over the doors (one at the middle of a double door)
        foreach (var (t, s) in doors)
        {
            float x = 0f;
            bool skip = false;
            foreach (var (other, _) in doors)
            {
                if (other == t || (other.position - t.position).sqrMagnitude > 4.5f) continue;
                float dx = t.InverseTransformPoint(other.position).x;
                if (dx < 0f) skip = true;
                else x = dx * .5f;
            }
            if (skip) continue;
            LocalPart(t, Ink, new Vector3(x, 3.75f, s * .17f), new Vector3(.22f, .3f, .04f));
            LocalPart(t, Steel, new Vector3(x, 3.84f, s * .3f), new Vector3(.05f, .05f, .26f));
            LocalPart(t, Deep, new Vector3(x, 3.8f, s * .44f), new Vector3(.32f, .1f, .24f));
            Bulb(warmBulbs, t, new Vector3(x, 3.71f, s * .44f), .15f);
        }

        // Roof: vents, a hatch, a skylight and patches of newer membrane, away from the AC units,
        // the antenna and the sector boards
        Vector2[] pipes, mushrooms;
        Vector2 hatch, skylight;
        if (size.x > 20f && style == 0)
        {
            pipes = new[] { new Vector2(3f, 4f), new Vector2(19.5f, 15f), new Vector2(8f, 3.2f), new Vector2(17.5f, 3f) };
            mushrooms = new[] { new Vector2(13.5f, 15.5f), new Vector2(3f, 15.5f) };
            hatch = new Vector2(19f, 10.5f); skylight = new Vector2(7f, 8.5f);
        }
        else if (size.x > 20f)
        {
            pipes = new[] { new Vector2(3f, 15f), new Vector2(19.5f, 3.5f), new Vector2(9f, 2.5f) };
            mushrooms = new[] { new Vector2(14f, 15.5f), new Vector2(3f, 10f) };
            hatch = new Vector2(19f, 7.5f); skylight = new Vector2(6.5f, 13f);
        }
        else
        {
            pipes = new[] { new Vector2(12f, 3f), new Vector2(13.5f, 11f), new Vector2(8f, 12f) };
            mushrooms = new[] { new Vector2(2.5f, 12f) };
            hatch = new Vector2(10.5f, 7.5f); skylight = new Vector2(8f, 3.5f);
        }
        foreach (Vector2 v in pipes)
        {
            LocalPart(root, Steel, new Vector3(v.x, roof + .35f, v.y), new Vector3(.14f, .35f, .14f), PrimitiveType.Cylinder);
            LocalPart(root, Ink, new Vector3(v.x, roof + .72f, v.y), new Vector3(.22f, .03f, .22f), PrimitiveType.Cylinder);
        }
        foreach (Vector2 v in mushrooms)
        {
            LocalPart(root, Steel, new Vector3(v.x, roof + .18f, v.y), new Vector3(.36f, .18f, .36f), PrimitiveType.Cylinder);
            LocalPart(root, TsMetal, new Vector3(v.x, roof + .42f, v.y), new Vector3(.6f, .06f, .6f), PrimitiveType.Cylinder);
        }
        LocalPart(root, Shade(TsRoof, .85f), new Vector3(hatch.x, roof + .15f, hatch.y), new Vector3(1f, .3f, 1f));
        LocalPart(root, Steel, new Vector3(hatch.x, roof + .33f, hatch.y), new Vector3(1.1f, .06f, 1.1f));
        LocalPart(root, Ink, new Vector3(hatch.x + .4f, roof + .38f, hatch.y), new Vector3(.06f, .04f, .3f));
        LocalPart(root, Steel, new Vector3(skylight.x, roof + .13f, skylight.y), new Vector3(1.6f, .26f, 1.2f));
        LocalPart(root, Deep, new Vector3(skylight.x, roof + .27f, skylight.y), new Vector3(1.4f, .04f, 1f));
        var roofRandom = new System.Random(style * 31 + Mathf.RoundToInt(root.position.x * 7f + root.position.z * 13f));
        var placed = new List<Vector4>();
        for (int i = 0; i < 6; i++)
        {
            float x = 1.5f + (float)roofRandom.NextDouble() * (size.x - 3f), z = 1.5f + (float)roofRandom.NextDouble() * (size.y - 3f);
            float sx = 1f + (float)roofRandom.NextDouble() * 2.5f, sz = 1f + (float)roofRandom.NextDouble() * 2f;
            bool overlaps = false;
            foreach (Vector4 o in placed)
                overlaps |= Mathf.Abs(x - o.x) < (sx + o.z) * .5f && Mathf.Abs(z - o.y) < (sz + o.w) * .5f;
            if (overlaps) continue;
            placed.Add(new Vector4(x, z, sx, sz));
            LocalPart(root, Shade(TsRoof, i % 2 == 0 ? .9f : 1.06f), new Vector3(x, roof + .004f, z), new Vector3(sx, .008f, sz));
        }

        // Downpipes from a scupper in the parapet, on the west wall near both ends (clear of doors
        // and the workshop's outside stair)
        foreach (float z in new[] { .8f, size.y - .8f })
        {
            LocalPart(root, Steel, new Vector3(-.1f, (roof + .1f) * .5f, z), new Vector3(.13f, roof + .1f, .13f));
            LocalPart(root, Steel, new Vector3(-.16f, roof - .05f, z), new Vector3(.26f, .3f, .24f));
            LocalPart(root, Ink, new Vector3(-.06f, roof + .15f, z), new Vector3(.14f, .1f, .16f));
        }
    }

    private void CottageDetail(Transform t)
    {
        // Gutters under the eaves (front and back), downpipes at the corners, a porch lamp
        foreach (float z in new[] { 3.98f, -3.98f })
        {
            LocalPart(t, Steel, new Vector3(0f, 4.52f, z), new Vector3(12.9f, .12f, .12f));
            float dz = Mathf.Sign(z);
            foreach (float x in new[] { -5.75f, 5.75f })
            {
                LocalPart(t, Steel, new Vector3(x, 2.25f, dz * 3.56f), new Vector3(.09f, 4.5f, .09f));
                LocalPart(t, Steel, new Vector3(x, 4.42f, dz * 3.77f), new Vector3(.09f, .09f, .46f));
            }
        }
        LocalPart(t, Ink, new Vector3(.72f, 2.35f, 3.53f), new Vector3(.16f, .26f, .04f));
        LocalPart(t, Shade(TsCream, .9f), new Vector3(.72f, 2.36f, 3.62f), new Vector3(.18f, .24f, .14f));
        Bulb(warmBulbs, t, new Vector3(.72f, 2.33f, 3.66f), .12f);
    }

    // ---------------------------------------------------------------- the test tower

    private void TowerDetail(Transform t)
    {
        const float half = 3f, top = 10.4f;
        float[] levels = { 2.6f, 6.5f, top - .3f };
        foreach (float x in new[] { -half, half })
            foreach (float z in new[] { -half, half })
            {
                // Base plate, bolts and hazard bands on the footing
                LocalPart(t, Steel, new Vector3(x, .62f, z), new Vector3(.82f, .04f, .82f));
                for (int i = 0; i < 4; i++)
                    LocalPart(t, Ink, new Vector3(x + ((i & 1) == 0 ? -.3f : .3f), .66f, z + ((i & 2) == 0 ? -.3f : .3f)), new Vector3(.07f, .03f, .07f), PrimitiveType.Cylinder);
                for (int face = 0; face < 4; face++)
                {
                    Quaternion r = Quaternion.Euler(0f, face * 90f, 0f);
                    for (int i = 0; i < 4; i++)
                        LocalPart(t, i % 2 == 0 ? TsYellow : Ink, new Vector3(x, .32f, z) + r * new Vector3(-.4125f + i * .275f, 0f, .556f),
                            new Vector3(.275f, .3f, .012f), PrimitiveType.Cube, r);
                }
                // Collars where the braces meet the leg
                foreach (float y in levels) LocalPart(t, Steel, new Vector3(x, y, z), new Vector3(.64f, .26f, .64f));
            }

        // A conduit up the south-west leg with two junction boxes, and an instrument box on the
        // north-east leg
        LocalPart(t, Ink, new Vector3(-half - .29f, (top + .6f) * .5f, -half + .1f), new Vector3(.07f, top - .6f, .09f));
        foreach (float y in new[] { 3.4f, 7.6f })
            LocalPart(t, Ochre, new Vector3(-half - .4f, y, -half + .1f), new Vector3(.24f, .4f, .32f));
        LocalPart(t, Steel, new Vector3(half + .38f, 4.2f, half), new Vector3(.26f, .7f, .5f));
        LocalPart(t, Ink, new Vector3(half + .52f, 4.3f, half), new Vector3(.02f, .2f, .3f));

        // Joists under the deck and hazard stripes round its edge
        for (int i = -3; i <= 3; i++) LocalPart(t, Deep, new Vector3(i * 1.15f, top - .09f, 0f), new Vector3(.12f, .18f, 7.8f));
        for (int side = 0; side < 4; side++)
        {
            Quaternion r = Quaternion.Euler(0f, side * 90f, 0f);
            for (int i = 0; i < 16; i++)
                LocalPart(t, i % 2 == 0 ? TsYellow : Ink, r * new Vector3(-3.75f + i * .5f, top + .2f, 4.01f), new Vector3(.5f, .3f, .02f), PrimitiveType.Cube, r);
            // Red warning lamps on the rail corners
            Vector3 corner = r * new Vector3(3.95f, top + 1.47f, 3.95f);
            LocalPart(t, Ink, corner - new Vector3(0f, .06f, 0f), new Vector3(.14f, .06f, .14f));
            Bulb(warnBulbs, t, corner + new Vector3(0f, .05f, 0f), .17f);
            // Cab windows on the three faces without the hatch
            if (side == 0) continue;
            LocalPart(t, Deep, r * new Vector3(0f, top + 2.55f, 2.11f), new Vector3(2.6f, .7f, .02f), PrimitiveType.Cube, r);
            LocalPart(t, Steel, r * new Vector3(0f, top + 2.17f, 2.12f), new Vector3(2.7f, .06f, .03f), PrimitiveType.Cube, r);
            LocalPart(t, Steel, r * new Vector3(0f, top + 2.55f, 2.12f), new Vector3(.05f, .7f, .025f), PrimitiveType.Cube, r);
        }
    }

    // ---------------------------------------------------------------- trees

    private void TreeVariety()
    {
        foreach (string name in new[] { "Tree Round A", "Tree Round B", "Tree Pine" })
            foreach (Transform t in SiteProps(name))
            {
                var rand = new System.Random(Mathf.RoundToInt(t.position.x * 73f + t.position.z * 151f) + name.Length);
                float R(float a, float b) => a + (float)rand.NextDouble() * (b - a);
                bool pine = name == "Tree Pine";
                if (pine)
                {
                    // A darker or yellower tier, and on some a taller tip
                    float yaw = R(0f, 360f);
                    LocalPart2(t, FoliageMesh.Tier(), TsFoliage[rand.Next(TsFoliage.Length)], new Vector3(0f, R(1.8f, 2.4f), 0f), new Vector3(3.1f, 2.1f, 3.1f), yaw);
                    if (rand.Next(2) == 0) LocalPart2(t, FoliageMesh.Tier(), TsFoliage[1], new Vector3(0f, 5.6f, 0f), new Vector3(1.1f, R(1.2f, 1.9f), 1.1f), yaw);
                }
                else
                {
                    // One to three extra canopy lumps on branches, in mixed greens
                    int lumps = 1 + rand.Next(3);
                    for (int i = 0; i < lumps; i++)
                    {
                        float a = R(0f, 360f) * Mathf.Deg2Rad, d = R(1f, 1.7f), y = R(3.6f, 4.9f);
                        var at = new Vector3(Mathf.Cos(a) * d, y, Mathf.Sin(a) * d);
                        LocalPart2(t, FoliageMesh.Puff(rand.Next(3)), TsFoliage[rand.Next(TsFoliage.Length)], at,
                            new Vector3(R(1.5f, 2.3f), R(1.2f, 1.8f), R(1.5f, 2.3f)), R(0f, 360f));
                        LocalStick(t, TsBark, new Vector3(0f, y - 1.3f, 0f), at - new Vector3(0f, .4f, 0f), .07f);
                    }
                }
                // Shade under the canopy
                Vector3 c = t.position; c.y = 0f;
                float r = (pine ? 1.4f : 1.7f) * Mathf.Abs(t.lossyScale.x);
                if (SameSlab(c, Quaternion.identity, r, r, out int s) && Shadeable(s) && SlabTop(s) < .2f && ShadeFree(c, Quaternion.identity, r, r, .78f))
                    GroundDecal(siteGround, s, c, Quaternion.identity, r * 2f, r * 2f, Shade(SlabColor(s), .78f), L2, true);
            }
    }

    private void LocalPart2(Transform t, Mesh mesh, Color color, Vector3 p, Vector3 size, float yaw)
        => siteBuild.Add(mesh, color, t.localToWorldMatrix * Matrix4x4.TRS(p, Quaternion.Euler(0f, yaw, 0f), size));

    // ---------------------------------------------------------------- interiors

    // A wall item: only where the wall really is (a raycast meets it at p) and nothing stands in front
    private static bool OnWall(Vector3 p, Vector3 n, float w, float h)
    {
        if (!Physics.Raycast(p + n * .3f, -n, out RaycastHit hit, .45f, ~0, QueryTriggerInteraction.Ignore)) return false;
        if (Mathf.Abs(hit.distance - .3f) > .08f) return false;
        return !Physics.CheckBox(p + n * .14f, new Vector3(w * .5f, h * .5f, .08f), Quaternion.LookRotation(n), ~0, QueryTriggerInteraction.Ignore);
    }

    // Parts on a wall face: x along the wall, y up, z out of the wall
    private void WallPart(Vector3 p, Quaternion q, Color color, float x, float y, float z, Vector3 size, float roll = 0f)
        => Part(siteBuild, color, p + q * new Vector3(x, y, z), q * Quaternion.Euler(0f, 0f, roll), size);

    private void Poster(Transform root, Vector3 local, Vector3 normal, Color frame, Color art)
    {
        Vector3 p = root.TransformPoint(local), n = root.TransformDirection(normal);
        if (!OnWall(p, n, .8f, 1.1f)) return;
        Quaternion q = Quaternion.LookRotation(n);
        WallPart(p, q, frame, 0f, 0f, .01f, new Vector3(.76f, 1.04f, .02f));
        WallPart(p, q, TsPaint, 0f, 0f, .022f, new Vector3(.64f, .92f, .01f));
        WallPart(p, q, art, 0f, .1f, .03f, new Vector3(.46f, .46f, .01f));
        WallPart(p, q, Ink, 0f, -.3f, .03f, new Vector3(.5f, .06f, .01f));
        WallPart(p, q, Ink, 0f, -.38f, .03f, new Vector3(.36f, .04f, .01f));
    }

    private void Pegboard(Transform root, Vector3 local, Vector3 normal, float width)
    {
        Vector3 p = root.TransformPoint(local), n = root.TransformDirection(normal);
        if (!OnWall(p, n, width, 1.1f)) return;
        Quaternion q = Quaternion.LookRotation(n);
        WallPart(p, q, TsWood, 0f, 0f, .012f, new Vector3(width, 1.1f, .024f));
        var tools = new[] { TsRed, Ink, Steel, TsYellow, Deep, TsRed };
        int count = Mathf.RoundToInt(width / .3f);
        for (int i = 0; i < count; i++)
        {
            float x = -width * .5f + (i + .5f) * width / count;
            bool row = i % 2 == 0;
            WallPart(p, q, tools[i % tools.Length], x, row ? .22f : -.18f, .035f, new Vector3(.05f, row ? .42f : .3f, .03f), i % 3 == 0 ? 12f : -8f);
            if (i % 3 == 1) WallPart(p, q, Steel, x, row ? .46f : .02f, .035f, new Vector3(.16f, .06f, .03f));
        }
    }

    private void StripLight(Transform root, Vector3 local, float length, float yaw = 0f)
    {
        Quaternion q = root.rotation * Quaternion.Euler(0f, yaw, 0f);
        Vector3 p = root.TransformPoint(local);
        Part(siteBuild, Steel, p + Vector3.up * .05f, q, new Vector3(.22f, .05f, length + .1f));
        stripTubes.Add(Matrix4x4.TRS(p, q, new Vector3(.1f, .05f, length)));
    }

    private void Pendant(Transform root, Vector3 local, float ceiling)
    {
        Vector3 p = root.TransformPoint(local);
        float drop = ceiling - local.y;
        Part(siteBuild, Ink, p + Vector3.up * (drop * .5f + .1f), Quaternion.identity, new Vector3(.03f, drop - .2f, .03f));
        Part(siteBuild, TsCoral, p + Vector3.up * .1f, Quaternion.identity, new Vector3(.42f, .09f, .42f), PrimitiveType.Cylinder);
        warmBulbs.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * .17f));
    }

    private void DinerInterior(Transform d)
    {
        // Menu board and clock on the kitchen wall, over the serving hatch (dining room side)
        Vector3 board = d.TransformPoint(new Vector3(9f, 3.25f, 13.9f));
        Quaternion back = d.rotation * Quaternion.Euler(0f, 180f, 0f);
        WallPart(board, back, Ink, 0f, 0f, .015f, new Vector3(4.8f, 1f, .03f));
        WallPart(board, back, TsCoral, 0f, .38f, .034f, new Vector3(4.6f, .16f, .01f));
        for (int row = 0; row < 3; row++)
            for (int col = -1; col <= 1; col += 2)
            {
                WallPart(board, back, TsPaint, col * 1.2f - .25f, .14f - row * .2f, .034f, new Vector3(1.3f, .05f, .01f));
                WallPart(board, back, TsYellow, col * 1.2f + .75f, .14f - row * .2f, .034f, new Vector3(.3f, .05f, .01f));
            }
        Vector3 clock = d.TransformPoint(new Vector3(15.5f, 3.3f, 13.9f));
        Quaternion face = back * Quaternion.Euler(90f, 0f, 0f);
        Part(siteBuild, Ink, clock + back * new Vector3(0f, 0f, .01f), face, new Vector3(.58f, .01f, .58f), PrimitiveType.Cylinder);
        Part(siteBuild, TsPaint, clock + back * new Vector3(0f, 0f, .025f), face, new Vector3(.5f, .008f, .5f), PrimitiveType.Cylinder);
        WallPart(clock, back, Ink, 0f, .08f, .04f, new Vector3(.025f, .17f, .01f));
        WallPart(clock, back, Ink, .06f, 0f, .04f, new Vector3(.13f, .025f, .01f), 20f);

        // Pendant lamps over the tables and the booths
        foreach (Vector2 v in new[] { new Vector2(3.5f, 7f), new Vector2(8f, 7.5f), new Vector2(19.5f, 10.5f), new Vector2(4.3f, 1.9f), new Vector2(15.7f, 1.9f) })
            Pendant(d, new Vector3(v.x, 3.45f, v.y), 4.5f);

        // Kitchen hoods over the stoves, a shelf with jars over the counters
        LocalPart(d, Steel, new Vector3(2.35f, 2.55f, 17.3f), new Vector3(3.2f, .5f, .8f));
        LocalPart(d, Steel, new Vector3(2.35f, 3.65f, 17.5f), new Vector3(.45f, 1.7f, .4f));
        LocalPart(d, Steel, new Vector3(10.3f, 2.55f, 17.3f), new Vector3(1.4f, .5f, .8f));
        LocalPart(d, Steel, new Vector3(10.3f, 3.65f, 17.5f), new Vector3(.4f, 1.7f, .4f));
        LocalPart(d, TsWood, new Vector3(6.2f, 2.1f, 17.55f), new Vector3(2.8f, .05f, .3f));
        for (int i = 0; i < 5; i++)
            LocalPart(d, i % 2 == 0 ? TsCoral : TsYellow, new Vector3(5.2f + i * .5f, 2.22f, 17.55f), new Vector3(.14f, .1f, .14f), PrimitiveType.Cylinder);

        // Posters between the windows
        Poster(d, new Vector3(.3f, 2.5f, 9f), Vector3.right, TsCoral, TsTurquoise);
        Poster(d, new Vector3(21.7f, 2.5f, 11f), Vector3.left, TsTurquoise, TsCoral);

        // Condiments on the tables, a register, a coffee urn and a mixer on the counter
        foreach (Transform t in d.GetComponentsInChildren<Transform>(false))
        {
            string n = SiteName(t);
            if (n == "Diner Table")
            {
                LocalPart(t, TsChrome, new Vector3(0f, .84f, 0f), new Vector3(.12f, .14f, .08f));
                LocalPart(t, TsRed, new Vector3(.12f, .85f, .06f), new Vector3(.06f, .08f, .06f), PrimitiveType.Cylinder);
                LocalPart(t, TsYellow, new Vector3(.15f, .85f, -.05f), new Vector3(.06f, .08f, .06f), PrimitiveType.Cylinder);
                LocalPart(t, TsPaint, new Vector3(-.13f, .82f, .05f), new Vector3(.05f, .05f, .05f), PrimitiveType.Cylinder);
            }
            else if (n == "Counter 4m")
            {
                int which = Mathf.Abs(Mathf.RoundToInt(d.InverseTransformPoint(t.position).x)) % 3;
                if (which == 0)
                {
                    LocalPart(t, Steel, new Vector3(1f, 1.23f, -.15f), new Vector3(.45f, .3f, .35f));
                    LocalPart(t, Ink, new Vector3(1f, 1.42f, -.05f), new Vector3(.3f, .12f, .03f), PrimitiveType.Cube, Quaternion.Euler(-20f, 0f, 0f));
                }
                else if (which == 1)
                {
                    LocalPart(t, TsChrome, new Vector3(.6f, 1.33f, -.2f), new Vector3(.32f, .25f, .32f), PrimitiveType.Cylinder);
                    LocalPart(t, Ink, new Vector3(.6f, 1.6f, -.2f), new Vector3(.2f, .03f, .2f), PrimitiveType.Cylinder);
                    for (int i = 0; i < 3; i++)
                        LocalPart(t, TsPaint, new Vector3(1f + i * .16f, 1.125f, -.15f), new Vector3(.09f, .045f, .09f), PrimitiveType.Cylinder);
                }
                else
                {
                    LocalPart(t, TsTurquoise, new Vector3(1.1f, 1.14f, -.15f), new Vector3(.3f, .12f, .26f));
                    LocalPart(t, TsChrome, new Vector3(1.1f, 1.42f, -.18f), new Vector3(.08f, .2f, .08f), PrimitiveType.Cylinder);
                    LocalPart(t, TsChrome, new Vector3(1.1f, 1.3f, -.05f), new Vector3(.12f, .08f, .12f), PrimitiveType.Cylinder);
                }
            }
        }
    }

    private void WorkshopInterior(Transform w)
    {
        Pegboard(w, new Vector3(.3f, 1.9f, 3f), Vector3.right, 1.8f);
        Pegboard(w, new Vector3(.3f, 1.9f, 15f), Vector3.right, 1.8f);
        Poster(w, new Vector3(21.7f, 2.4f, 13f), Vector3.left, TsTurquoise, TsYellow);
        // Strip lights under the upper floor, and in the control room
        foreach (Vector2 v in new[] { new Vector2(4f, 6f), new Vector2(4f, 12f), new Vector2(10f, 6f), new Vector2(10f, 12f) })
            StripLight(w, new Vector3(v.x, 4.1f, v.y), 1.4f);
        foreach (float x in new[] { 5f, 11f, 17f })
            StripLight(w, new Vector3(x, 8.88f, 9f), 1.6f);
    }

    private void ShedInterior(Transform s, bool depot)
    {
        foreach (Vector2 v in new[] { new Vector2(5f, 4f), new Vector2(5f, 10f), new Vector2(11f, 4f), new Vector2(11f, 10f) })
            StripLight(s, new Vector3(v.x, 4.38f, v.y), 1.4f);
        if (depot)
        {
            Poster(s, new Vector3(.3f, 2.4f, 9f), Vector3.right, TsYellow, Ink);
            Poster(s, new Vector3(.3f, 2.4f, 5f), Vector3.right, TsYellow, TsCoral);
            return;
        }
        Pegboard(s, new Vector3(15.7f, 2.05f, 2.6f), Vector3.left, 2f);
        Poster(s, new Vector3(.3f, 2.4f, 9f), Vector3.right, TsCoral, TsYellow);
        // Oil stains on the workshop floor
        foreach (Vector3 v in new[] { new Vector3(6f, 0f, 9f), new Vector3(9f, 0f, 4.5f), new Vector3(4.5f, 0f, 6f) })
            LocalPart(s, Shade(TsConcrete, .7f), v + new Vector3(0f, .124f, 0f), new Vector3(.9f, .003f, .7f), PrimitiveType.Cylinder);
    }

    // ---------------------------------------------------------------- outside the fence

    private bool OutskirtClear(float x, float z, float r)
    {
        if (x > -6f - r && x < 126f + r && z > -6f - r && z < 96f + r) return false;
        if (z > -23f - r && z < -13f + r || z > 103f - r && z < 113f + r) return false;
        foreach (var (px, pz, pr) in new[]
        {
            (190f, 66f, 60f), (-12f, 15f, 10f), (-12f, 62f, 10f), (132f, 28f, 10f), (132f, 75f, 10f),
            (-6f, 38f, 3f), (-7f, 82f, 3f), (127f, 52f, 3f), (126f, 8f, 3f), (70f, 190f, 14f),
            (-34f, 34f, 9f), (152f, -4f, 9f), (40f, -42f, 9f), (-36f, 76f, 8f), (35f, -32f, 7f), (85f, 122f, 7f),
        })
            if ((x - px) * (x - px) + (z - pz) * (z - pz) < (pr + r) * (pr + r)) return false;
        // The power lines (poles every 20 m at z -8 and 98) and the access tracks
        if (Mathf.Abs(z + 8f) < r + 1.5f || Mathf.Abs(z - 98f) < r + 1.5f) return false;
        if (Mathf.Abs(x - 60f) < r + 2.5f) return false;
        return true;
    }

    private bool OutskirtSpot(float minOut, float maxOut, float r, out Vector3 p)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            float x = Rand(-6f - maxOut, 126f + maxOut), z = Rand(-6f - maxOut, 96f + maxOut);
            float dx = Mathf.Max(0f, Mathf.Max(-6f - x, x - 126f)), dz = Mathf.Max(0f, Mathf.Max(-6f - z, z - 96f));
            float out_ = Mathf.Max(dx, dz);
            if (out_ < minOut || out_ > maxOut || !OutskirtClear(x, z, r)) continue;
            p = new Vector3(x, -.02f, z);
            return true;
        }
        p = default;
        return false;
    }

    private void FarStick(Color color, Vector3 a, Vector3 b, float radius)
        => Part(siteFar, color, (a + b) * .5f, Quaternion.FromToRotation(Vector3.up, b - a), new Vector3(radius * 2f, (b - a).magnitude * .5f, radius * 2f), PrimitiveType.Cylinder);

    private void FarBlob(Color color, Vector3 p, Vector3 size, float yaw)
        => siteFar.Add(SiteBlob(siteRandom.Next(3)), color, Matrix4x4.TRS(p, Quaternion.Euler(0f, yaw, 0f), size));

    private void FarLeaves(Color color, Vector3 p, Vector3 size, float yaw)
        => siteFar.Add(FoliageMesh.Puff(siteRandom.Next(3)), color, Matrix4x4.TRS(p, Quaternion.Euler(0f, yaw, 0f), size));

    private void Outskirts()
    {
        // Low mounds along the fence so the town's edge meets the desert in rolling ground
        for (int side = 0; side < 4; side++)
        {
            bool alongX = side % 2 == 0;
            for (float a = -10f; a < (alongX ? 130f : 100f); a += Rand(7f, 11f))
            {
                float length = Rand(5f, 9f), depth = alongX ? Rand(2f, 3f) : Rand(3.5f, 6f), height = alongX ? Rand(.8f, 1.5f) : Rand(1.2f, 2.4f);
                float hx = alongX ? length * .5f : depth * .5f, hz = alongX ? depth * .5f : length * .5f;
                Vector3 p = side switch
                {
                    0 => new Vector3(a, 0f, -4f - hz - Rand(0f, 1.5f)),
                    1 => new Vector3(124f + hx + Rand(0f, 4f), 0f, a),
                    2 => new Vector3(a, 0f, 94f + hz + Rand(0f, 1.5f)),
                    _ => new Vector3(-4f - hx - Rand(0f, 4f), 0f, a),
                };
                if (!MoundClear(p, hx, hz)) continue;
                Color tone = Shade(siteRandom.Next(3) == 0 ? TsSandDark : TsSand, siteRandom.Next(2) == 0 ? .95f : 1f);
                FarBlob(tone, new Vector3(p.x, -height * .35f, p.z), new Vector3(hx * 2f, height * 2f, hz * 2f), Rand(-8f, 8f));
            }
        }

        // Scrub, rocks, cacti, Joshua trees and other trees, thinning out away from the fence
        for (int i = 0; i < 150; i++)
            if (OutskirtSpot(1f, 70f * Mathf.Sqrt((float)siteRandom.NextDouble()) + 2f, 1f, out Vector3 p))
            {
                int n = 2 + siteRandom.Next(3);
                Color tone = siteRandom.Next(3) == 0 ? TsFoliage[1] : TsScrub;
                for (int k = 0; k < n; k++)
                {
                    float s = Rand(.4f, .9f);
                    FarBlob(tone, p + new Vector3(Rand(-.6f, .6f), s * .25f, Rand(-.6f, .6f)), new Vector3(s, s * .7f, s), Rand(0f, 360f));
                }
            }
        for (int i = 0; i < 70; i++)
            if (OutskirtSpot(2f, 90f, 1.5f, out Vector3 p))
            {
                float s = Rand(.5f, 2.4f);
                FarBlob(Shade(siteRandom.Next(2) == 0 ? TsMesa : TsSandDark, siteRandom.Next(2) == 0 ? .88f : 1f), p + new Vector3(0f, s * .15f, 0f),
                    new Vector3(s * Rand(1f, 1.6f), s * Rand(.5f, .9f), s), Rand(0f, 360f));
            }
        for (int i = 0; i < 24; i++)
            if (OutskirtSpot(8f, 70f, 1f, out Vector3 p)) Cactus(p, Rand(2.2f, 4.2f));
        for (int i = 0; i < 18; i++)
            if (OutskirtSpot(12f, 90f, 2f, out Vector3 p)) JoshuaTree(p, Rand(3f, 5.5f));
        for (int i = 0; i < 26; i++)
            if (OutskirtSpot(4f, 40f, 2.5f, out Vector3 p)) FarTree(p, siteRandom.Next(4), Rand(.7f, 1.5f));

        // Access tracks from the highways up to the fence
        foreach (var (z0, z1) in new[] { (-13.9f, -2.5f), (92.5f, 103.9f) })
        {
            float len = z1 - z0, cz = (z0 + z1) * .5f;
            Part(siteFar, TsSandDark, new Vector3(60f, -.016f, cz), Quaternion.identity, new Vector3(3.4f, .012f, len));
            for (int k = -1; k <= 1; k += 2)
                Part(siteFar, Shade(TsSandDark, .88f), new Vector3(60f + k * .75f, -.01f, cz), Quaternion.identity, new Vector3(.35f, .012f, len));
        }

        // Observation bunkers facing the test site, a radar dish, billboards on the highways
        Bunker(new Vector3(-34f, 0f, 34f));
        Bunker(new Vector3(152f, 0f, -4f));
        Bunker(new Vector3(40f, 0f, -42f));
        RadarDish(new Vector3(-36f, 0f, 76f));
        Billboard(new Vector3(35f, 0f, -32f), Quaternion.Euler(0f, 180f, 0f), "ATOMIC DINER", TsCoral);
        Billboard(new Vector3(85f, 0f, 122f), Quaternion.identity, "RADIO + TV REPAIR", TsTurquoise);

        // Low hills between and behind the mesas
        for (int i = 0; i < 14; i++)
        {
            float angle = (i * 360f / 14f + Rand(-8f, 8f)) * Mathf.Deg2Rad, dist = Rand(200f, 260f);
            var p = new Vector3(60f + Mathf.Cos(angle) * dist, 0f, 45f + Mathf.Sin(angle) * dist);
            if ((p - new Vector3(190f, 0f, 66f)).sqrMagnitude < 90f * 90f || (p - new Vector3(70f, 0f, 190f)).sqrMagnitude < 50f * 50f) continue;
            float w = Rand(70f, 120f), h = Rand(9f, 20f);
            FarBlob(Shade(siteRandom.Next(2) == 0 ? TsMesa : TsSandDark, .96f), new Vector3(p.x, -h * .4f, p.z),
                new Vector3(w, h * 2f, w * Rand(.4f, .7f)), Mathf.Atan2(p.x - 60f, p.z - 45f) * Mathf.Rad2Deg + 90f);
        }

        // Hoodoos: rock spires in banded strata, narrowing upward under a wider cap rock, in small groups
        // out in the desert (placed last, so the seeded layout of everything above is unchanged)
        for (int i = 0; i < 9; i++)
            if (OutskirtSpot(18f, 90f, 4f, out Vector3 p))
            {
                int spires = 1 + siteRandom.Next(3);
                for (int k = 0; k < spires; k++)
                {
                    Vector3 foot = p + new Vector3(Rand(-2.5f, 2.5f), 0f, Rand(-2.5f, 2.5f));
                    float height = Rand(3.5f, 8f), width = Rand(1.4f, 2.4f), y = 0f;
                    int bands = 3 + siteRandom.Next(2);
                    for (int b = 0; b < bands; b++)
                    {
                        float h = height / bands, w = width * Mathf.Lerp(1f, .55f, (float)b / bands);
                        FarBlob(Shade(TsMesa, b % 2 == 0 ? 1f : .84f), foot + new Vector3(0f, y + h * .5f, 0f), new Vector3(w, h * 1.15f, w * Rand(.8f, 1f)), Rand(0f, 360f));
                        y += h * .92f;
                    }
                    FarBlob(Shade(TsSandDark, .9f), foot + new Vector3(0f, y + .25f, 0f), new Vector3(width * .95f, .7f, width * .85f), Rand(0f, 360f));
                }
            }
    }

    // A mound just outside the fence: clear of the highways, the power poles, the access tracks, the
    // houses and trees out there
    private static bool MoundClear(Vector3 p, float hx, float hz)
    {
        if (p.x + hx > -4f && p.x - hx < 124f && p.z + hz > -4f && p.z - hz < 94f) return false;
        if (p.z - hz < -13f && p.z + hz > -23f || p.z - hz < 113f && p.z + hz > 103f) return false;
        if (Mathf.Abs(p.x - 60f) < hx + 2.5f && (p.z < 0f || p.z > 90f)) return false;
        foreach (var (line, first) in new[] { (-8f, -60f), (98f, -50f) })
        {
            if (Mathf.Abs(p.z - line) > hz + .5f) continue;
            for (float px = first; px <= 190f; px += 20f)
                if (Mathf.Abs(p.x - px) < hx + .5f) return false;
        }
        float r = Mathf.Max(hx, hz);
        foreach (var (px, pz, pr) in new[] { (-12f, 15f, 6f), (-12f, 62f, 6f), (132f, 28f, 6f), (132f, 75f, 6f), (-6f, 38f, 2f), (-7f, 82f, 2f), (127f, 52f, 2f), (126f, 8f, 2f) })
            if ((p.x - px) * (p.x - px) + (p.z - pz) * (p.z - pz) < (pr + r) * (pr + r)) return false;
        return true;
    }

    private void Cactus(Vector3 p, float h)
    {
        FarStick(TsCactus, p, p + Vector3.up * h, .2f);
        Part(siteFar, TsCactus, p + Vector3.up * h, Quaternion.identity, Vector3.one * .4f, PrimitiveType.Sphere);
        int arms = 1 + siteRandom.Next(2);
        for (int i = 0; i < arms; i++)
        {
            float yaw = Rand(0f, 360f) * Mathf.Deg2Rad, y = Rand(h * .35f, h * .6f), up = Rand(.6f, 1.2f);
            Vector3 dir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)) * .55f;
            Vector3 elbow = p + Vector3.up * y + dir;
            FarStick(TsCactus, p + Vector3.up * y, elbow, .13f);
            FarStick(TsCactus, elbow, elbow + Vector3.up * up, .13f);
            Part(siteFar, TsCactus, elbow + Vector3.up * up, Quaternion.identity, Vector3.one * .26f, PrimitiveType.Sphere);
        }
    }

    private void JoshuaTree(Vector3 p, float h)
    {
        Vector3 lean = new Vector3(Rand(-.4f, .4f), 0f, Rand(-.4f, .4f));
        Vector3 fork = p + Vector3.up * h * .55f + lean;
        FarStick(TsBark, p, fork, .18f);
        int arms = 2 + siteRandom.Next(3);
        for (int i = 0; i < arms; i++)
        {
            float yaw = (i * 360f / arms + Rand(-25f, 25f)) * Mathf.Deg2Rad;
            Vector3 tip = fork + new Vector3(Mathf.Cos(yaw) * Rand(.7f, 1.4f), Rand(.6f, h * .45f), Mathf.Sin(yaw) * Rand(.7f, 1.4f));
            FarStick(TsBark, fork, tip, .11f);
            FarLeaves(TsFoliage[3], tip + Vector3.up * .15f, new Vector3(.7f, .6f, .7f), Rand(0f, 360f));
        }
    }

    // Round, pine, poplar or dead, at a size
    private void FarTree(Vector3 p, int kind, float s)
    {
        Color green = TsFoliage[siteRandom.Next(TsFoliage.Length)];
        switch (kind)
        {
            case 0:
                FarStick(TsBark, p, p + Vector3.up * 3.1f * s, .22f * s);
                FarLeaves(green, p + Vector3.up * 3.9f * s, new Vector3(3.6f, 2.9f, 3.4f) * s, Rand(0f, 360f));
                FarLeaves(TsFoliage[1], p + new Vector3(.6f, 4.8f, .3f) * s, new Vector3(2.5f, 2.1f, 2.5f) * s, Rand(0f, 360f));
                break;
            case 1:
                FarStick(TsBark, p, p + Vector3.up * 1.6f * s, .2f * s);
                for (int i = 0; i < 3; i++)
                    siteFar.Add(FoliageMesh.Tier(), i == 2 ? TsFoliage[1] : green,
                        Matrix4x4.TRS(p + Vector3.up * (1.1f + i * 1.45f) * s, Quaternion.Euler(0f, Rand(0f, 360f), 0f), new Vector3(3.6f - i * .8f, 2.6f, 3.6f - i * .8f) * s));
                break;
            case 2:
                FarStick(TsBark, p, p + Vector3.up * 2f * s, .16f * s);
                FarLeaves(green, p + Vector3.up * 4.6f * s, new Vector3(1.6f, 6.4f, 1.6f) * s, Rand(0f, 360f));
                break;
            default:
                Vector3 top = p + Vector3.up * 4.2f * s;
                FarStick(TsBark, p, top, .16f * s);
                for (int i = 0; i < 4; i++)
                {
                    float yaw = (i * 90f + Rand(-30f, 30f)) * Mathf.Deg2Rad, y = Rand(2f, 3.8f) * s;
                    FarStick(TsBark, p + Vector3.up * y, p + new Vector3(Mathf.Cos(yaw) * 1.3f * s, y + 1.1f * s, Mathf.Sin(yaw) * 1.3f * s), .07f * s);
                }
                break;
        }
    }

    private void Bunker(Vector3 p)
    {
        // Faces the middle of the test site; the earth piled up behind and over it
        Quaternion q = Quaternion.LookRotation(new Vector3(60f - p.x, 0f, 45f - p.z));
        Part(siteFar, TsConcrete, p + q * new Vector3(0f, 1f, 0f), q, new Vector3(6f, 2.4f, 4.5f));
        Part(siteFar, Shade(TsConcrete, .9f), p + q * new Vector3(0f, 2.35f, .2f), q, new Vector3(6.6f, .3f, 5f));
        Part(siteFar, Ink, p + q * new Vector3(0f, 1.7f, 2.26f), q, new Vector3(4f, .25f, .05f));
        Part(siteFar, Deep, p + q * new Vector3(3.01f, .9f, -.8f), q, new Vector3(.05f, 1.8f, 1f));
        FarBlob(Shade(TsSandDark, .95f), p + q * new Vector3(0f, .4f, -3.2f), new Vector3(10f, 5f, 7f), q.eulerAngles.y);
        FarBlob(TsSand, p + q * new Vector3(0f, 1.6f, -1f), new Vector3(8f, 2.2f, 5.5f), q.eulerAngles.y);
    }

    private void RadarDish(Vector3 p)
    {
        Part(siteFar, TsCream, p + new Vector3(0f, 1.25f, 0f), Quaternion.identity, new Vector3(3f, 2.5f, 3f));
        Part(siteFar, Deep, p + new Vector3(0f, 1f, 1.51f), Quaternion.identity, new Vector3(1f, 2f, .04f));
        FarStick(Steel, p + Vector3.up * 2.5f, p + Vector3.up * 9f, .25f);
        Quaternion tilt = Quaternion.Euler(-35f, 110f, 0f);
        Vector3 dish = p + Vector3.up * 9.6f;
        Part(siteFar, TsPaint, dish, tilt, new Vector3(5f, .12f, 5f), PrimitiveType.Cylinder);
        Part(siteFar, Steel, dish - tilt * Vector3.up * .15f, tilt, new Vector3(1.2f, .2f, 1.2f), PrimitiveType.Cylinder);
        FarStick(Steel, dish, dish + tilt * Vector3.up * 2f, .05f);
        warnBulbs.Add(Matrix4x4.TRS(dish + tilt * Vector3.up * 2.1f, Quaternion.identity, Vector3.one * .25f));
    }

    private void Billboard(Vector3 p, Quaternion q, string text, Color accent)
    {
        foreach (float x in new[] { -3f, 3f }) FarStick(TsWood, p + q * new Vector3(x, 0f, 0f), p + q * new Vector3(x, 5.5f, 0f), .14f);
        Vector3 board = p + Vector3.up * 5.5f;
        Part(siteFar, accent, board, q, new Vector3(9.4f, 3.4f, .2f));
        Part(siteFar, TsPaint, board + q * new Vector3(0f, 0f, -.06f), q, new Vector3(8.8f, 2.8f, .12f));
        Part(siteFar, accent, board + q * new Vector3(0f, -.9f, -.13f), q, new Vector3(8.8f, .4f, .02f));
        DowntownDistrict.WorldLabel(transform, text, board + q * new Vector3(0f, .3f, -.14f), q, 8.2f, 1.6f).color = Ink;
    }

    // ---------------------------------------------------------------- shapes

    // A lumpy low-poly ball (radius about 0.5), flat shaded like the kit's rocks
    internal static Mesh SiteBlob(int variant)
    {
        blobMeshes ??= new Mesh[3];
        if (blobMeshes[variant] != null) return blobMeshes[variant];
        Vector3[] c = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        int[] f = { 2, 4, 0, 2, 0, 5, 2, 5, 1, 2, 1, 4, 3, 0, 4, 3, 5, 0, 3, 1, 5, 3, 4, 1 };
        var tris = new List<Vector3>();
        Vector3 J(Vector3 v)
        {
            v.Normalize();
            float n = Mathf.Sin(v.x * 12.9898f + v.y * 78.233f + v.z * 37.719f + variant * 4.1f) * 43758.5453f;
            return v * (.5f * (1f + (n - Mathf.Floor(n) - .5f) * .3f));
        }
        for (int i = 0; i < f.Length; i += 3)
        {
            Vector3 a = c[f[i]], b = c[f[i + 1]], d = c[f[i + 2]];
            Vector3 ab = (a + b) * .5f, bd = (b + d) * .5f, da = (d + a) * .5f;
            foreach (var (x, y, z) in new[] { (a, ab, da), (ab, b, bd), (da, bd, d), (ab, bd, da) })
            {
                tris.Add(J(x)); tris.Add(J(y)); tris.Add(J(z));
            }
        }
        return blobMeshes[variant] = FlatMesh("Test Site blob " + variant, tris, Vector3.zero);
    }

    // An eight-sided cone, base (radius 0.5) at y 0, tip at y 1
    private static Mesh SiteCone()
    {
        if (coneMesh != null) return coneMesh;
        const int sides = 8;
        var tris = new List<Vector3>();
        Vector3 tip = Vector3.up;
        Vector3 Ring(int i) => new Vector3(Mathf.Cos(i * Mathf.PI * 2f / sides) * .5f, 0f, Mathf.Sin(i * Mathf.PI * 2f / sides) * .5f);
        for (int i = 0; i < sides; i++)
        {
            tris.Add(Ring(i)); tris.Add(tip); tris.Add(Ring(i + 1));
            tris.Add(Ring(i)); tris.Add(Ring(i + 1)); tris.Add(Vector3.zero);
        }
        return coneMesh = FlatMesh("Test Site cone", tris, new Vector3(0f, .3f, 0f));
    }

    // Triangles (three points each) as a flat-shaded mesh, each turned to face away from 'inside'
    private static Mesh FlatMesh(string name, List<Vector3> points, Vector3 inside)
    {
        var indices = new int[points.Count];
        for (int i = 0; i < points.Count; i += 3)
        {
            Vector3 a = points[i], b = points[i + 1], d = points[i + 2];
            if (Vector3.Dot(Vector3.Cross(b - a, d - a), (a + b + d) / 3f - inside) < 0f)
            {
                points[i + 1] = d;
                points[i + 2] = b;
            }
            indices[i] = i; indices[i + 1] = i + 1; indices[i + 2] = i + 2;
        }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(points);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
