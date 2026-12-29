using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// A restrained scene-specific art pass. All added geometry is cosmetic, mounted to actual map
// surfaces or located beyond the boundary. No floor collision, AI paths or objective anchors change.
// Test Site 07's sector colours and signs are in MapArtPass.TestSite.cs, its streets, building, tower,
// tree, interior and outskirts detail in MapArtPass.TestSiteDetail.cs, Downtown's street, surface,
// window, door lamp, roof and planting detail in MapArtPass.DowntownPolish.cs, Office's wing colours in
// MapArtPass.Office.cs, Containment 09's contact shading, floor wear and wall detail in
// MapArtPass.ContainmentDetail.cs.
public sealed partial class MapArtPass : SetDressing
{
    private static readonly Color Ink = new Color(.118f, .157f, .208f);
    private static readonly Color Deep = new Color(.184f, .235f, .298f);
    private static readonly Color Steel = new Color(.424f, .478f, .545f);
    private static readonly Color Mist = new Color(.596f, .647f, .706f);
    private static readonly Color Light = new Color(.78f, .81f, .84f);
    private static readonly Color Teal = new Color(.435f, .651f, .643f);
    private static readonly Color Ochre = new Color(.70f, .58f, .36f);
    private static readonly Color Navy = new Color(.243f, .353f, .502f);
    private static readonly Color Rose = new Color(.62f, .34f, .39f);
    private static readonly Color Corrupt = new Color(.29f, .086f, .251f);
    private const float Cell = 20f;
    private readonly Dictionary<Vector2Int, StaticGeometry> sectors = new();
    private readonly Dictionary<Vector2Int, int> counts = new();
    private readonly Dictionary<Vector2Int, List<OfficeMapData.Box>> occupied = new();
    private readonly Dictionary<Vector2Int, StaticGeometry>[] infection = { new(), new(), new() };
    private readonly StaticGeometry orbital = new();
    private Transform orbitGroup;
    private float nextCull;
    private int shownStage = -1;
    private bool containment;

    private static Vector2Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.z / Cell));
    private static MapArtPass Create(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects()) if (root.GetComponent<MapArtPass>() != null) return null;
        var go = new GameObject("Map-specific art pass"); SceneManager.MoveGameObjectToScene(go, scene);
        return go.AddComponent<MapArtPass>();
    }
    private StaticGeometry Batch(Vector3 p)
    {
        Vector2Int k = Key(p);
        if (!sectors.TryGetValue(k, out StaticGeometry batch)) sectors[k] = batch = new StaticGeometry();
        return batch;
    }
    private StaticGeometry InfectionBatch(int stage, Vector3 p)
    {
        Vector2Int key = Key(p);
        if (!infection[stage].TryGetValue(key, out StaticGeometry batch))
            infection[stage][key] = batch = new StaticGeometry();
        return batch;
    }
    private bool Reserve(Vector3 p, int max)
    {
        Vector2Int k = Key(p); counts.TryGetValue(k, out int count);
        if (count >= max) return false; counts[k] = count + 1; return true;
    }
    private void Index(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.glass || b.far || b.pitch != 0f || b.material < 0) continue;
            Bounds bounds = b.Bounds;
            var lo = Key(bounds.min); var hi = Key(bounds.max);
            if ((hi.x - lo.x + 1) * (hi.y - lo.y + 1) > 100) continue;
            for (int x = lo.x; x <= hi.x; x++) for (int z = lo.y; z <= hi.y; z++)
            {var k = new Vector2Int(x, z); if (!occupied.TryGetValue(k, out var list)) occupied[k] = list = new(); list.Add(b); }
        }
    }
    private bool Covered(Vector3 p)
    {
        if (!occupied.TryGetValue(Key(p), out var list)) return false;
        foreach (var b in list)
        {
            Vector3 q = Quaternion.Inverse(b.Rotation) * (p - b.center);
            Vector3 h = b.size * .5f;
            if (Mathf.Abs(q.x) < h.x - .001f && Mathf.Abs(q.y) < h.y - .001f && Mathf.Abs(q.z) < h.z - .001f) return true;
        }
        return false;
    }
    private static bool Face(OfficeMapData.Box b, int side, out Vector3 center, out Quaternion rotation, out float width)
    {
        Quaternion q = Quaternion.Euler(0f, side * 90f, 0f);
        rotation = b.Rotation * q; width = (side % 2 == 0 ? b.size.x : b.size.z);
        float depth = side % 2 == 0 ? b.size.z : b.size.x;
        center = b.center + rotation * Vector3.forward * (depth * .5f);
        return width > .1f;
    }
    private bool ClearFace(Vector3 center, Quaternion rotation, float width, float height)
    {
        // Sample the proposed detail face beyond its surface. Do not decorate a buried face,
        // monitor backing or a counter pressed against another furnishing.
        int clear = 0;
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++)
            if (!Covered(center + rotation * new Vector3(x * width * .30f, y * height * .28f, .022f))) clear++;
        return clear >= 7;
    }
    private static void Part(StaticGeometry batch, Color tint, Vector3 pos, Quaternion q, Vector3 size, PrimitiveType type = PrimitiveType.Cube)
        => batch.Add(type, tint, Matrix4x4.TRS(pos, q, size));
    private static void Panel(StaticGeometry batch, Color tint, Vector3 face, Quaternion q, float x, float y, float z, float w, float h, float depth = .008f)
        => Part(batch, tint, face + q * new Vector3(x, y, z), q, new Vector3(w, h, depth));

    // Actual monitor art, not floating screens. Each uses a restrained header, sidebar and either
    // a telemetry graph, editor rows or a document. The original luminous screen remains a border.
    private void Monitor(OfficeMapData.Box b)
    {
        int first = b.size.x < b.size.z ? 1 : 0;
        for (int side = first; side < 4; side += 2)
        {
            Face(b, side, out Vector3 p, out Quaternion q, out float w);
            float h = b.size.y; if (!ClearFace(p, q, w, h)) continue;
            if (!Reserve(p, 16)) return;
            StaticGeometry batch = Batch(p);
            int variant = Mathf.Abs(Mathf.RoundToInt(b.center.x * 71f + b.center.z * 113f)) % 3;
            Panel(batch, Ink, p, q, 0, 0, .007f, w * .94f, h * .93f);
            Panel(batch, variant == 1 ? Navy : Teal, p, q, 0, h * .35f, .013f, w * .85f, h * .13f, .004f);
            Panel(batch, Deep, p, q, -w * .32f, -h * .045f, .013f, w * .18f, h * .58f, .004f);
            if (variant == 0)
            {
                for (int row = 0; row < 4; row++)
                    Panel(batch, row % 2 == 0 ? Mist : Steel, p, q, w * .085f, -h * .24f + row * h * .13f, .014f, w * (.31f + .08f * (row % 2)), h * .038f, .004f);
            }
            else if (variant == 1)
            {
                for (int i = 0; i < 5; i++)
                {
                    float v = h * (.10f + .065f * ((i * 7 + 2) % 5));
                    Panel(batch, i == 4 ? Teal : Steel, p, q, -w * .06f + i * w * .09f, -h * .28f + v * .5f, .014f, w * .06f, v, .004f);
                }
            }
            else
            {
                Panel(batch, Mist, p, q, w * .10f, -h * .04f, .014f, w * .40f, h * .52f, .004f);
                for (int row = 0; row < 3; row++) Panel(batch, Steel, p, q, w * .10f, h * .09f - row * h * .11f, .018f, w * .31f, h * .027f, .003f);
            }
            return;
        }
    }

    private void DowntownFurnishing(OfficeMapData.Box b, string material)
    {
        // Distinct businesses identified from the actual district layout. The known interior
        // counters and seats have continuous colliders; dressing remains on the existing faces.
        Vector3 p0 = b.center;
        if (!b.collider || p0.y < .25f || p0.y > 1.2f || Mathf.Abs(p0.x) < 10f || Mathf.Abs(p0.x) > 30f) return;
        float width = Mathf.Max(b.size.x, b.size.z), depth = Mathf.Min(b.size.x, b.size.z);
        if (width < 1.2f || width > 3.9f || depth < .45f || depth > 1.55f || b.size.y < .48f || b.size.y > 1.55f) return;
        if (material != "wood" && material != "slate" && material != "steel" && material != "navy") return;
        if (!Reserve(p0, 5)) return;
        int first = b.size.x >= b.size.z ? 0 : 1;
        bool cafe = p0.x < 0 && p0.z > 20 && p0.z < 40;
        bool lab = p0.x > 0 && p0.z > 20 && p0.z < 44 || p0.x < 0 && p0.z > 44;
        bool transit = p0.x > 0 && p0.z > 44;
        Color accent = cafe ? Rose : lab ? Teal : transit ? Navy : Ochre;
        for (int side = first; side < 4; side += 2)
        {
            Face(b, side, out Vector3 p, out Quaternion q, out float w);
            if (!ClearFace(p, q, w, b.size.y)) continue;
            var batch = Batch(p);
            if (lab)
            {
                // Actual instrument bank with bezel, waveform, status bars and ventilation.
                Panel(batch, Ink, p, q, 0, b.size.y * .13f, .008f, w * .73f, b.size.y * .53f);
                Panel(batch, Navy, p, q, -w * .14f, b.size.y * .17f, .016f, w * .31f, b.size.y * .27f);
                for (int i = 0; i < 5; i++) Panel(batch, Teal, p, q, -w * .25f + i * w * .055f, b.size.y * (.12f + .025f * (i % 3)), .022f, w * .035f, b.size.y * .045f, .004f);
                for (int i = 0; i < 3; i++) Panel(batch, Steel, p, q, w * .20f, b.size.y * (.02f + i * .11f), .018f, w * .17f, b.size.y * .035f);
            }
            else if (transit && material == "navy")
            {
                // Individual seat divisions on the solid bench, not collision-less seat models.
                for (int i = -1; i <= 1; i++) Panel(batch, Steel, p, q, i * w * .30f, 0, .009f, w * .023f, b.size.y * .66f);
                Panel(batch, Light, p, q, 0, -b.size.y * .31f, .011f, w * .86f, .045f);
            }
            else
            {
                // Café cabinetry / market storage. Separate door fronts, pulls and kick strip.
                int doors = Mathf.Clamp(Mathf.RoundToInt(w / .67f), 2, 5);
                for (int i = 0; i < doors; i++)
                {
                    float x = w * ((i + .5f) / doors - .5f);
                    Panel(batch, cafe ? Deep : accent, p, q, x, 0, .010f, w / doors * .87f, b.size.y * .69f, .014f);
                    Panel(batch, Steel, p, q, x, b.size.y * .22f, .024f, w / doors * .37f, .035f, .010f);
                }
                Panel(batch, Ink, p, q, 0, -b.size.y * .39f, .009f, w * .93f, .060f);
            }
        }
    }

    // A second visual layer for Downtown, attached to the existing authored surfaces.
    // These details are batched with the rest of the district; none add a collider or light.
    private void DowntownDetail(OfficeMapData.Box b, string material)
    {
        Vector3 c = b.center;
        if (Mathf.Abs(c.x) < 10f || Mathf.Abs(c.x) > 31f || c.z < -9f || c.z > 62f) return;
        float w = Mathf.Max(b.size.x, b.size.z), d = Mathf.Min(b.size.x, b.size.z);

        // Give the actual mission terminal displays a dark bezel and readable telemetry rather than
        // an uninterrupted cyan slab. Skip buried faces and keep the original lit edge.
        if ((material == "teal" || material == "glow") && d < .04f && w > .6f && w < 1.6f &&
            b.size.y > .28f && b.size.y < .65f && c.y > 1.1f && c.y < 6f)
        {
            Monitor(b);
            return;
        }

        // Grocery packaging already sits on authored shelves. Add printed bands and labels,
        // inset into the front face rather than inventing collisionless loose boxes.
        bool market = c.x < -13f && c.x > -26f && Mathf.Abs(c.z) < 7.5f;
        if (market && !b.collider && b.size.x > .3f && b.size.x < .45f &&
            b.size.z > .35f && b.size.z < .45f && b.size.y > .12f && b.size.y < .25f)
        {
            for (int side = 0; side <= 2; side += 2)
            {
                Face(b, side, out Vector3 face, out Quaternion q, out float width);
                if (!ClearFace(face, q, width, b.size.y)) continue;
                var batch = Batch(face);
                Panel(batch, Light, face, q, 0f, b.size.y * .05f, .005f, width * .72f, b.size.y * .58f, .004f);
                Panel(batch, Deep, face, q, -width * .10f, b.size.y * .10f, .010f, width * .35f, b.size.y * .10f, .003f);
                Panel(batch, material == "teal" ? Navy : Teal, face, q, width * .18f, -b.size.y * .10f, .010f, width * .13f, b.size.y * .19f, .003f);
            }
            return;
        }

        // Break up flat storefront bases with a kick band and recessed-looking panels.
        // Only the street-facing face is decorated; windows and doorways stay untouched.
        if (b.collider && (material == "bone" || material == "clay") && c.y > .35f && c.y < .65f &&
            b.size.y > .55f && b.size.y < .95f && d < .35f && w >= 2f && w <= 7f)
        {
            int side = b.size.x < b.size.z ? (c.x < 0f ? 1 : 3) : -1;
            if (side < 0 || !Reserve(c, 18)) return;
            Face(b, side, out Vector3 face, out Quaternion q, out float width);
            if (!ClearFace(face, q, width, b.size.y)) return;
            var batch = Batch(face);
            Panel(batch, Deep, face, q, 0f, -b.size.y * .36f, .012f, width * .97f, .075f, .016f);
            int count = Mathf.Clamp(Mathf.RoundToInt(width / 1.25f), 2, 5);
            for (int i = 0; i < count; i++)
            {
                float x = width * ((i + .5f) / count - .5f);
                Panel(batch, Steel, face, q, x, 0f, .008f, width / count * .85f, b.size.y * .48f, .008f);
                Panel(batch, Mist, face, q, x, 0f, .016f, width / count * .77f, b.size.y * .37f, .006f);
            }
            return;
        }

        // Louvered service equipment on roofs: a restrained aerospace industrial detail.
        if (material == "steel" && !b.collider && c.y > 8f && c.y < 14f &&
            b.size.y > .65f && b.size.y < 1.5f && w > 1.2f && w < 3.5f && d > .8f && Reserve(c, 18))
        {
            for (int side = 0; side < 4; side += 2)
            {
                Face(b, side, out Vector3 face, out Quaternion q, out float width);
                if (!ClearFace(face, q, width, b.size.y)) continue;
                var batch = Batch(face);
                Panel(batch, Ink, face, q, 0f, 0f, .010f, width * .8f, b.size.y * .68f);
                for (int i = 0; i < 5; i++)
                    Panel(batch, Steel, face, q, 0f, b.size.y * (-.24f + .12f * i), .025f, width * .72f, b.size.y * .045f, .009f);
            }
        }
    }

    private void DowntownStreetDetail()
    {
        // Edge markings follow the existing asphalt/sidewalk boundary. Leave the park,
        // crosswalks and approach areas alone; no new collision or route changes.
        foreach (float x in new[] { -6.68f, 4.68f })
        foreach (float z in new[] { -13f, -4f, 5f, 11f, 51f, 60f })
        {
            Vector3 p = new Vector3(x, .024f, z);
            if (Covered(p)) continue;
            Part(Batch(p), new Color(.57f, .62f, .64f), p, Quaternion.identity, new Vector3(.095f, .009f, 4.5f));
            // A surface for the detail pass, so its gutters and patches keep off the line
            AddSiteSlab(new Bounds(p, new Vector3(.095f, .009f, 4.5f)), Light, "Paint");
        }
    }

    private void OfficeFurniture(OfficeMapData.Box b, string name)
    {
        if (name != "counter" && name != "printer" && name != "sofa") return;
        if (!b.collider || b.size.y < .35f || b.size.y > 1.3f || Mathf.Max(b.size.x, b.size.z) > 4.2f || Mathf.Min(b.size.x, b.size.z) < .5f) return;
        if (!Reserve(b.center, 14)) return;
        int first = b.size.x >= b.size.z ? 0 : 1;
        for (int side = first; side < 4; side += 2)
        {
            Face(b, side, out Vector3 p, out Quaternion q, out float w);
            if (!ClearFace(p, q, w, b.size.y)) continue;
            var batch = Batch(p);
            if (name == "printer")
            {
                Panel(batch, Ink, p, q, 0, b.size.y * .23f, .010f, w * .72f, b.size.y * .22f);
                Panel(batch, Mist, p, q, 0, b.size.y * .13f, .018f, w * .5f, .025f);
                Panel(batch, Teal, p, q, w * .24f, b.size.y * .32f, .018f, .05f, .035f);
            }
            else if (name == "counter")
            {
                int n = Mathf.Clamp(Mathf.RoundToInt(w / .65f), 1, 5);
                for (int i = 0; i < n; i++)
                {
                    float x = w * ((i + .5f) / n - .5f);
                    Panel(batch, Deep, p, q, x, 0, .010f, w / n * .9f, b.size.y * .72f);
                    Panel(batch, Steel, p, q, x, b.size.y * .25f, .018f, w / n * .42f, .025f);
                }
            }
            else
            {
                int n = Mathf.Clamp(Mathf.RoundToInt(w / .75f), 2, 5);
                for (int i = 1; i < n; i++) Panel(batch, Ink, p, q, w * (i / (float)n - .5f), 0, .007f, .018f, b.size.y * .74f);
            }
        }
    }

    private void InfectionSurface(OfficeMapData.Box box, string name)
    {
        // These are the actual pre-authored lower wall panels on the room side of the walls
        // (not arbitrary structural walls, or the opening/door mesh). Only use the flat front.
        if (box.glass || box.pitch != 0 || box.size.y < .65f || box.size.y > 1.2f || box.center.y < .35f || box.center.y > 1.2f) return;
        if (name != "labs_panel" && name != "reactor_panel" && name != "observatory_panel" && name != "biodome_panel") return;
        float narrow = Mathf.Min(box.size.x, box.size.z), longSide = Mathf.Max(box.size.x, box.size.z);
        if (narrow > .065f || longSide < 2.6f) return;
        int side = box.size.x >= box.size.z ? 0 : 1;
        for (int j = side; j < 4; j += 2)
        {
            Face(box, j, out Vector3 face, out Quaternion q, out float w);
            // The other side is buried in the wall. Choose only the exposed side.
            if (!ClearFace(face, q, w, box.size.y)) continue;
            int sites = Mathf.Clamp(Mathf.FloorToInt(w / 5f), 1, 3);
            for (int site = 0; site < sites; site++)
            {
                float x = w * ((site + .5f) / sites - .5f);
                Vector3 p = face + q * new Vector3(x, 0f, 0f);
                if (!ClearFace(p, q, 1.15f, .75f) || !Reserve(p, 3)) continue;
                int seed = Mathf.Abs(Mathf.RoundToInt(p.x * 103f + p.z * 79f));
                // Stage one starts near the bottom, the next stages branch sideways. Nothing
                // sticks out further than 4 cm, and all pieces stay on the existing wall panel.
                float handed = seed % 2 == 0 ? 1f : -1f;
                for (int stage = 0; stage < 3; stage++)
                {
                    StaticGeometry batch = InfectionBatch(stage, p);
                    float k = stage + 1f;
                    Vector3 a = new Vector3((stage == 0 ? 0f : stage == 1?.21f:-.24f) * handed, -.33f + stage * .045f, .018f);
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 end = a + new Vector3((i % 2 == 0 ? 1f : -1f) * handed * (.09f + .035f * k), .16f + stage * .015f, 0f);
                        Vector3 mid = (a + end) * .5f;
                        Quaternion slope = Quaternion.Euler(0, 0, -Mathf.Atan2(end.x - a.x, end.y - a.y) * Mathf.Rad2Deg);
                        Part(batch, Corrupt, p + q * mid, q * slope, new Vector3(.045f + k * .012f, (end - a).magnitude, .022f));
                        Part(batch, Rose, p + q * (mid + Vector3.forward * .014f), q * slope, new Vector3(.015f, (end - a).magnitude * .74f, .005f));
                        a = end;
                    }
                    Part(batch, Corrupt, p + q * (a + Vector3.forward * .007f), q, new Vector3(.13f, .12f, .028f), PrimitiveType.Sphere);
                }
            }
            return;
        }
    }

    // Returns the light round Containment 09's lamps, by area, for ContainmentAtmosphere to bring up with
    // the power (null on other maps)
    public static List<(MeshRenderer light, string area)> BuildGenerated(Scene scene, OfficeMapData data)
    {
        bool downtown = scene.name == "Downtown", office = scene.name == "Office", infected = scene.name == "Containment 09";
        if (!downtown && !office && !infected) return null;
        MapArtPass art = Create(scene); if (art == null) return null;
        art.containment = infected; art.Index(data);
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.glass || b.far || b.pitch != 0) continue;
            string name = data.materials[b.material].name;
            if (office && name == "screen" && b.size.y > .2f && b.size.y < .8f && Mathf.Min(b.size.x, b.size.z) < .02f)art.Monitor(b);
            else if (office) { art.OfficeFurniture(b, name); art.OfficeWingTrim(b, name); }
            else if (downtown) art.DowntownFurnishing(b, name);
            else if (infected) art.InfectionSurface(b, name);
        }
        if (downtown)
        {
            foreach (var b in data.boxes)
            {
                if (b.material < 0 || b.glass || b.far || b.pitch != 0f) continue;
                art.DowntownDetail(b, data.materials[b.material].name);
            }
            art.DowntownStreetDetail();
            art.BuildDowntownPolish(data);
        }
        if (office) art.BuildOfficeDetail(data);
        List<(MeshRenderer light, string area)> lampLight = infected ? art.BuildContainmentDetail(data) : null;
        art.Finish();
        return lampLight;
    }

    public static void BuildAuthored(Scene scene)
    {
        MapArtPass art = Create(scene); if (art == null) return;
        if (scene.name == "Test Site 07")
        {
            // Exact TestSite07 prefab names and their generator-defined local face coordinates.
            // Never infer a shape from a generic renderer name or alter the saved scene/prefab.
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
            {
                string n = t.name;
                if (n.EndsWith("(Clone)"))n = n.Substring(0, n.Length - 7).Trim();
                int suffix = n.LastIndexOf(" (", System.StringComparison.Ordinal);
                if (suffix >= 0) n = n.Substring(0, suffix);
                if (n != "Generator" && n != "Radio Console" && n != "Radio Rack" && n != "Workbench") continue;
                if (t.GetComponentInChildren<BoxCollider>() == null || !art.Reserve(t.position, 8)) continue;
                Vector3 s = t.lossyScale;
                if (Mathf.Abs(s.x - 1f) > .15f || Mathf.Abs(s.y - 1f) > .15f || Mathf.Abs(s.z - 1f) > .15f) continue;
                art.TestEquipment(t, n);
            }
            art.BuildTestSiteSectors();
            art.BuildTestSiteDetail();
            MapSurface.ApplyTestSite(scene);
        }
        else if (scene.name == "Map 2")art.BuildOrbitTraffic();
        art.Finish();
    }

    private void TestEquipment(Transform t, string n)
    {
        StaticGeometry b = Batch(t.position); Quaternion q = t.rotation;
        Vector3 P(float x, float y, float z) => t.TransformPoint(new Vector3(x, y, z));
        if (n == "Generator")
        {
            // Vent grille and genuine circular cable sockets in the unused front panel.
            for (int i = 0; i < 5; i++) Part(b, Ink, P(.20f, .36f + i * .083f, .622f), q, new Vector3(.75f, .035f, .025f));
            for (int i = 0; i < 2; i++)
            {
                Part(b, Steel, P(-.47f + i * .24f, .58f, .647f), q * Quaternion.Euler(90, 0, 0), new Vector3(.15f, .024f, .15f), PrimitiveType.Cylinder);
                Part(b, Ink, P(-.47f + i * .24f, .58f, .674f), q * Quaternion.Euler(90, 0, 0), new Vector3(.09f, .007f, .09f), PrimitiveType.Cylinder);
            }
        }
        else if (n == "Radio Console")
        {
            // Add actual telemetry traces to the existing displays, with front-face dial markings.
            for (int i = 0; i < 5; i++) for (int k = 0; k < 4; k++)
                Part(b, Ink, P(-.85f + i * .42f - .075f + k * .05f, 1.36f + Mathf.Sin(k * 2f + i) * .032f, .028f), q, new Vector3(.037f, .016f, .008f));
        }
        else if (n == "Radio Rack")
        {
            for (int i = 0; i < 4; i++)
            {
                float y = .4f + i * .45f;
                for (int j = 0; j < 4; j++) Part(b, Ink, P(.06f + j * .055f, y - .10f, .336f), q, new Vector3(.036f, .040f, .012f));
                Part(b, Teal, P(.38f, y + .10f, .344f), q, new Vector3(.052f, .035f, .012f));
            }
        }
        else
        {
            // Lower shelf tool cases already inside the collision footprint.
            Part(b, Deep, P(-.69f, .40f, -.13f), q, new Vector3(.36f, .25f, .27f));
            Part(b, Steel, P(-.69f, .49f, .014f), q, new Vector3(.18f, .035f, .018f));
            Part(b, Ochre, P(.63f, .40f, -.10f), q, new Vector3(.43f, .24f, .30f));
            Part(b, Ink, P(.63f, .47f, .059f), q, new Vector3(.21f, .045f, .018f));
        }
    }
    private void BuildOrbitTraffic()
    {
        // Distant autonomous cargo craft: read as space traffic, not an enemy or a pickup.
        Vector3 p = new Vector3(145f, 72f, 185f); Quaternion q = Quaternion.Euler(8f, 36f, -12f);
        AddServiceAsset(orbital, ServiceAsset.CargoPod, p, q, 2.4f);
        Part(orbital, Steel, p + q * new Vector3(0f, 2.1f, 0f), q, new Vector3(5.8f, 2.1f, 3.1f));
        Part(orbital, Deep, p + q * new Vector3(0f, 2.0f, -2.0f), q * Quaternion.Euler(90f, 0f, 0f), new Vector3(2.1f, .9f, 2.1f), PrimitiveType.Cylinder);
        for (int side = -1; side <= 1; side += 2)
        {
            Part(orbital, Steel, p + q * new Vector3(side * 4.8f, 2.1f, 0f), q, new Vector3(4f, .3f, .4f));
            Part(orbital, Navy, p + q * new Vector3(side * 7.2f, 2.1f, 0f), q, new Vector3(4.7f, .24f, 3.4f));
            for (int i = -2; i <= 2; i++) Part(orbital, Steel, p + q * new Vector3(side * 7.2f + i * .84f, 2.27f, 0f), q, new Vector3(.05f, .06f, 3.2f));
        }
        int before = transform.childCount;
        orbital.Flush(this,"Passing cargo shuttle");
        var group = new GameObject("Orbital cargo traffic").transform; group.SetParent(transform, false);
        for (int i = transform.childCount - 2; i >= before; i--) transform.GetChild(i).SetParent(group, true);
        orbitGroup = group;
    }
    private void Finish()
    {
        foreach (var item in sectors) item.Value.Flush(this, "District art " + item.Key, officeShadows);
        for (int i = 0; i < infection.Length; i++)
        {
            foreach (var entry in infection[i])
            {
                entry.Value.Flush(this,"Infection stage "+(i + 1) +" sector "+entry.Key);
                entry.Value.SetVisible(false);
            }
        }
        occupied.Clear(); counts.Clear();
    }
    private void LateUpdate()
    {
        if (orbitGroup != null)
        {
            float t = GameSettings.ReducedMotion ? 0 : Time.time;
            orbitGroup.localPosition = new Vector3(Mathf.Sin(t * .025f) * 42f, Mathf.Sin(t * .017f) * 9f, Mathf.Cos(t * .025f) * 14f - 14f);
        }
        if (Time.unscaledTime < nextCull) return; nextCull = Time.unscaledTime + .4f;
        Camera cam = Camera.main;
        if (cam != null)
        {
            float range = Application.isMobilePlatform ? 45f : 70f;
            foreach (var item in sectors)
            {
                Vector3 p = cam.transform.position;
                float dx = Mathf.Max(0, Mathf.Abs(p.x - (item.Key.x + .5f) * Cell) - Cell * .5f);
                float dz = Mathf.Max(0, Mathf.Abs(p.z - (item.Key.y + .5f) * Cell) - Cell * .5f);
                item.Value.SetVisible(dx * dx + dz * dz < range * range);
            }
        }
        if (containment)
        {
            Manager manager = Manager.Instance;
            int stage = manager != null && manager.Object != null && manager.Object.IsValid && manager.IsCoop ? AtmosphereRules.InfectionStage(manager.ScalingWave) : 0;
            shownStage = stage;
            Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
            float range = Application.isMobilePlatform ? 42f : 65f;
            if (cam != null) CullContainmentDetail(eye, range);
            for (int i = 0; i < infection.Length; i++)
            foreach (var entry in infection[i])
            {
                float dx = Mathf.Max(0f, Mathf.Abs(eye.x - (entry.Key.x + .5f) * Cell) - Cell * .5f);
                float dz = Mathf.Max(0f, Mathf.Abs(eye.z - (entry.Key.y + .5f) * Cell) - Cell * .5f);
                entry.Value.SetVisible(i < shownStage && (cam == null || dx * dx + dz * dz < range * range));
            }
        }
    }
    private void OnDestroy()
    {
        ReleaseOfficeDetail();
        foreach (var batch in sectors.Values) batch.Release();
        foreach (var stage in infection) foreach (var batch in stage.Values) batch.Release();
        orbital.Release();
        sectorIdentity.Release();
        ReleaseTestSiteDetail();
        ReleaseContainmentDetail();
    }
}
