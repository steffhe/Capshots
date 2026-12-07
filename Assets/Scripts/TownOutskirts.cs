using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Downtown's outskirts, built by MapLook when the map loads: the town used to end at its ring of
// streets with nothing but sky past it. Round it now, all outside the play area's walls:
//  - Ground out to the fog, a ring road round the town and four roads leading away, with lane dashes
//    and street lights; the east road runs out towards the distant rocket (LaunchSite).
//  - Along the ring road: apartment blocks with window bands and rooftop units, and warehouses with
//    loading doors; further out, a suburb of gabled houses with trees in their yards.
//  - A power line on pylons to the west, a water tower, billboards facing the town, a skyline of
//    towers (with blinking red lights) fading into the haze, and low hills on the horizon.
// The view east to the rocket is kept low (houses and trees only). Laid out from a fixed seed, so
// every peer sees the same; parts of one colour are merged into one mesh (SetDressing.Merged), so the
// whole backdrop is a few dozen draw calls. Scenery only: no colliders, no shadows.
public class TownOutskirts : SetDressing
{
    // The play area's middle, and the town's footprint (its outer streets) with a margin
    private static readonly Vector2 Centre = new Vector2(-1f, 25f);
    private static readonly Rect TownFootprint = new Rect(-61f, -44f, 120f, 146f);
    private const float RingRoadOffset = 6f, RoadWidth = 9f, GroundRadius = 480f;

    // Map palette (Tools/MapPalette/palette.py)
    private static readonly Color Ink = Hex(0x1E2835), Deep = Hex(0x2F3C4C), Slate = Hex(0x4A5869), Steel = Hex(0x6C7A8B);
    private static readonly Color Mist = Hex(0x98A5B4), Haze = Hex(0xC3CCD6), Light = Hex(0xE3E8EE), Sand = Hex(0xC9B897);
    private static readonly Color SandDark = Hex(0xAE9C7C), Clay = Hex(0xA9806A), Brick = Hex(0x94604F), Bone = Hex(0xD6D2C8);
    private static readonly Color Moss = Hex(0x74866A), Leaf = Hex(0x6B7F58), LeafDark = Hex(0x4F6347), Pine = Hex(0x3F5A4A);
    private static readonly Color Wood = Hex(0x8C7360), Bark = Hex(0x5F4E43), Teal = Hex(0x6FA6A4), Rose = Hex(0xB8726B);
    private static readonly Color Ochre = Hex(0xCDAE6E), Navy = Hex(0x3E5A80), Beacon = new Color(1f, 0.25f, 0.2f);

    private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

    private readonly Dictionary<(PrimitiveType, Color), List<Matrix4x4>> batches = new Dictionary<(PrimitiveType, Color), List<Matrix4x4>>();
    private System.Random random;
    private Rect ring;

    public static void Build(Scene scene)
    {
        TownOutskirts outskirts = new GameObject("Town Outskirts").AddComponent<TownOutskirts>();
        SceneManager.MoveGameObjectToScene(outskirts.gameObject, scene);
        outskirts.Lay();
    }

    private void Lay()
    {
        random = new System.Random(20261202);
        ring = new Rect(TownFootprint.xMin - RingRoadOffset, TownFootprint.yMin - RingRoadOffset,
            TownFootprint.width + RingRoadOffset * 2f, TownFootprint.height + RingRoadOffset * 2f);

        // Ground under it all, a hair below the town's own
        Add(PrimitiveType.Cylinder, Moss, new Vector3(Centre.x, -0.15f, Centre.y), Quaternion.identity, new Vector3(GroundRadius * 2f, 0.05f, GroundRadius * 2f));
        BuildRoads();
        BuildRingBlocks();
        BuildCivicLandmarks();
        BuildSuburb();
        BuildPowerLine();
        BuildWaterTower(new Vector3(ring.xMin - 28f, 0f, ring.yMax + 28f));
        BuildBillboard(new Vector3(Centre.x + 14f, 0f, ring.yMax + 29f), 180f, Rose);
        BuildBillboard(new Vector3(ring.xMin - 29f, 0f, Centre.y - 14f), 90f, Teal);
        BuildBillboard(new Vector3(Centre.x - 14f, 0f, ring.yMin - 29f), 0f, Navy);
        BuildSkyline();
        BuildHills();

        foreach (KeyValuePair<(PrimitiveType, Color), List<Matrix4x4>> batch in batches)
        {
            Renderer r = Merged("Outskirts " + batch.Key.Item1, batch.Key.Item1, batch.Value, batch.Key.Item2, false);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    #region Helpers

    private float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);
    private bool Chance(float p) => random.NextDouble() < p;
    private T Pick<T>(params T[] options) => options[random.Next(options.Length)];

    private void Add(PrimitiveType type, Color color, Matrix4x4 placement)
    {
        if (!batches.TryGetValue((type, color), out List<Matrix4x4> list)) batches[(type, color)] = list = new List<Matrix4x4>();
        list.Add(placement);
    }

    private void Add(PrimitiveType type, Color color, Vector3 position, Quaternion rotation, Vector3 scale)
        => Add(type, color, Matrix4x4.TRS(position, rotation, scale));

    // A box standing on the ground at a point in a building's frame (x across, z out of its front)
    private void Box(Color color, Vector3 origin, Quaternion turn, Vector3 local, Vector3 size)
        => Add(PrimitiveType.Cube, color, origin + turn * (local + Vector3.up * (size.y * 0.5f)), turn, size);

    // Whether a spot is in the low view east, out to the rocket
    private static bool InRocketView(Vector2 p) => p.x > 30f && Mathf.Abs(p.y - Centre.y) < 12f + (p.x - 30f) * 0.25f;

    // The launch pad's own ground (LaunchSite.DowntownPad, with its gantry and masts)
    private static bool NearCivicLot(Vector2 p)
    {
        foreach (Vector2 lot in CivicLots)
            if ((p - lot).sqrMagnitude < 42f * 42f) return true;
        return false;
    }

    private static bool NearRocket(Vector2 p) => (p - new Vector2(LaunchSite.DowntownPad.x, LaunchSite.DowntownPad.z)).magnitude < 50f;

    private static bool OnRoad(Vector2 p, float margin) =>
        Mathf.Abs(p.x - Centre.x) < RoadWidth * 0.5f + margin || Mathf.Abs(p.y - Centre.y) < RoadWidth * 0.5f + margin;

    #endregion

    #region Roads

    private void BuildRoads()
    {
        // The ring road
        Strip(new Vector2(ring.xMin, ring.yMin), new Vector2(ring.xMax, ring.yMin));
        Strip(new Vector2(ring.xMax, ring.yMin), new Vector2(ring.xMax, ring.yMax));
        Strip(new Vector2(ring.xMax, ring.yMax), new Vector2(ring.xMin, ring.yMax));
        Strip(new Vector2(ring.xMin, ring.yMax), new Vector2(ring.xMin, ring.yMin));
        // Four roads out of town, to the fog
        float reach = GroundRadius - 20f;
        // (from the town's edge, under its own streets, so they join up)
        Strip(new Vector2(Centre.x, TownFootprint.yMax - 8f), new Vector2(Centre.x, Centre.y + reach));
        Strip(new Vector2(Centre.x, TownFootprint.yMin + 8f), new Vector2(Centre.x, Centre.y - reach));
        Strip(new Vector2(TownFootprint.xMax - 8f, Centre.y), new Vector2(Centre.x + reach, Centre.y));
        Strip(new Vector2(TownFootprint.xMin + 8f, Centre.y), new Vector2(Centre.x - reach, Centre.y));
    }

    // A straight road: asphalt with a sidewalk kerb each side, lane dashes, and street lights along it
    private void Strip(Vector2 from, Vector2 to)
    {
        Vector2 way = to - from;
        float length = way.magnitude;
        Quaternion turn = Quaternion.LookRotation(new Vector3(way.x, 0f, way.y));
        Vector3 middle = new Vector3((from.x + to.x) * 0.5f, 0f, (from.y + to.y) * 0.5f);
        Add(PrimitiveType.Cube, Deep, middle + Vector3.down * 0.1f, turn, new Vector3(RoadWidth, 0.08f, length + RoadWidth));
        Vector3 across = turn * Vector3.right;
        for (int side = -1; side <= 1; side += 2)
            Add(PrimitiveType.Cube, Mist, middle + across * (side * (RoadWidth * 0.5f + 1f)) + Vector3.down * 0.06f, turn, new Vector3(2f, 0.16f, length));
        Vector3 start = new Vector3(from.x, 0f, from.y), along = turn * Vector3.forward;
        for (float d = 6f; d < length - 4f; d += 9f)
            Add(PrimitiveType.Cube, Light, start + along * d + Vector3.down * 0.05f, turn, new Vector3(0.25f, 0.02f, 4f));
        for (float d = 14f; d < length - 6f; d += 30f)
        {
            float side = ((int)(d / 30f)) % 2 == 0 ? 1f : -1f;
            StreetLight(start + along * d + across * (side * (RoadWidth * 0.5f + 1.6f)), Quaternion.LookRotation(-across * side));
        }
    }

    private void StreetLight(Vector3 at, Quaternion facing)
    {
        Add(PrimitiveType.Cylinder, Steel, at + Vector3.up * 3.6f, Quaternion.identity, new Vector3(0.22f, 3.6f, 0.22f));
        Add(PrimitiveType.Cube, Steel, at + Vector3.up * 7.1f + facing * Vector3.forward * 0.9f, facing, new Vector3(0.18f, 0.18f, 1.9f));
        Add(PrimitiveType.Cube, Light, at + Vector3.up * 6.95f + facing * Vector3.forward * 1.8f, facing, new Vector3(0.45f, 0.18f, 0.8f));
    }

    #endregion

    #region Buildings

    // Just outside the ring road: apartment blocks and warehouses facing it, with small parks between
    private void BuildRingBlocks()
    {
        const float setback = 16f, spacing = 22f;
        Rect lots = new Rect(ring.xMin - setback, ring.yMin - setback, ring.width + setback * 2f, ring.height + setback * 2f);
        Vector2[] corners = { lots.min, new Vector2(lots.xMax, lots.yMin), lots.max, new Vector2(lots.xMin, lots.yMax) };
        for (int edge = 0; edge < 4; edge++)
        {
            Vector2 a = corners[edge], b = corners[(edge + 1) % 4];
            float length = (b - a).magnitude;
            Vector2 dir = (b - a) / length;
            // Facing the ring road: the edges go anticlockwise, so the road is on the left
            Vector2 inward = new Vector2(-dir.y, dir.x);
            Quaternion turn = Quaternion.LookRotation(new Vector3(inward.x, 0f, inward.y));
            for (float d = spacing * 0.5f; d < length; d += spacing)
            {
                Vector2 p = a + dir * d;
                if (OnRoad(p, 9f)) continue;
                Vector3 at = new Vector3(p.x, 0f, p.y);
                if (InRocketView(p) || Chance(0.14f)) { Grove(at, 3); continue; }
                if (Chance(0.78f)) Apartments(at, turn, random.Next(3, 9));
                else Warehouse(at, turn);
            }
        }
    }

    // A block of flats: a ribbon of windows round each floor, a parapet and rooftop units
    private void Apartments(Vector3 at, Quaternion turn, int floors)
    {
        float w = Range(12f, 17f), d = Range(10f, 13f), storey = 3.2f, h = floors * storey + 0.6f;
        Color body = Pick(Haze, Bone, Mist, Light, Sand);
        Box(body, at, turn, Vector3.zero, new Vector3(w, h, d));
        // Recessed-looking individual window bays and continuous slab lines instead of dark ribbons.
        int bays = Mathf.Max(3, Mathf.FloorToInt(w / 2.7f));
        int sideBays = Mathf.Max(2, Mathf.FloorToInt(d / 2.7f));
        for (int f = 1; f < floors; f++)
        {
            float y = f * storey + 0.8f;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < bays; i++)
                {
                    float x = (i - (bays - 1) * 0.5f) * (w - 1.2f) / bays;
                    Box((i + f) % 4 == 0 ? Navy : Ink, at, turn, new Vector3(x, y, side * (d * 0.5f + 0.025f)), new Vector3(1.45f, 1.65f, 0.08f));
                }
                for (int i = 0; i < sideBays; i++)
                {
                    float z = (i - (sideBays - 1) * 0.5f) * (d - 1.2f) / sideBays;
                    Box((i + f) % 4 == 0 ? Navy : Ink, at, turn, new Vector3(side * (w * 0.5f + 0.025f), y, z), new Vector3(0.08f, 1.65f, 1.45f));
                }
            }
            Box(Mist, at, turn, Vector3.up * (f * storey - 0.15f), new Vector3(w + 0.18f, 0.16f, d + 0.18f));
        }
        // Ground-floor retail bays face the street with a simple canopy and glazing.
        for (int i = 0; i < bays; i++)
        {
            float x = (i - (bays - 1) * 0.5f) * (w - 1.2f) / bays;
            if (Mathf.Abs(x) < 1.4f) continue;
            Box(Navy, at, turn, new Vector3(x, 0.55f, d * 0.5f + 0.03f), new Vector3(1.9f, 2.0f, 0.12f));
        }
        Box(Deep, at, turn, new Vector3(0f, 2.85f, d * 0.5f + 0.65f), new Vector3(w - 0.7f, 0.32f, 1.6f));
        Box(Slate, at, turn, Vector3.up * h, new Vector3(w + 0.4f, 0.5f, d + 0.4f));
        Box(Deep, at, turn, new Vector3(0f, 0f, d * 0.5f), new Vector3(2.4f, 2.6f, 0.3f));
        for (int u = 0; u < 2; u++)
            Box(Mist, at, turn, new Vector3(Range(-w * 0.3f, w * 0.3f), h + 0.5f, Range(-d * 0.25f, d * 0.25f)), new Vector3(Range(1.5f, 3f), 1.2f, Range(1.5f, 2.5f)));
        if (Chance(0.4f))
        {
            Vector3 tank = at + turn * new Vector3(w * 0.25f, h + 0.5f, 0f);
            for (int leg = 0; leg < 4; leg++)
                Add(PrimitiveType.Cube, Steel, tank + turn * new Vector3(leg < 2 ? -0.9f : 0.9f, 1f, leg % 2 == 0 ? -0.9f : 0.9f), turn, new Vector3(0.15f, 2f, 0.15f));
            Add(PrimitiveType.Cylinder, Wood, tank + Vector3.up * 3.2f, Quaternion.identity, new Vector3(2.4f, 1.2f, 2.4f));
        }
    }

    // A warehouse: a long low shed with roller doors on its front and a band along its top
    private void Warehouse(Vector3 at, Quaternion turn)
    {
        float w = Range(18f, 24f), d = Range(13f, 18f), h = Range(6f, 8.5f);
        Color body = Pick(Mist, Steel, SandDark, Haze);
        Box(body, at, turn, Vector3.zero, new Vector3(w, h, d));
        Box(Slate, at, turn, Vector3.up * h, new Vector3(w + 0.3f, 0.4f, d + 0.3f));
        Box(Pick(Navy, Rose, Teal, Ochre), at, turn, Vector3.up * (h - 1.2f), new Vector3(w + 0.1f, 0.8f, d + 0.1f));
        int doors = Mathf.FloorToInt(w / 6f);
        for (int i = 0; i < doors; i++)
        {
            float x = (i - (doors - 1) * 0.5f) * 5.5f;
            Box(Deep, at, turn, new Vector3(x, 0f, d * 0.5f), new Vector3(3.6f, 4f, 0.2f));
            for (int slat = 1; slat <= 8; slat++)
                Box(Steel, at, turn, new Vector3(x, slat * 0.42f, d * 0.5f + 0.12f), new Vector3(3.35f, 0.065f, 0.06f));
            Box(Slate, at, turn, new Vector3(x, 4.1f, d * 0.5f + 0.7f), new Vector3(4.2f, 0.2f, 1.6f));
        }
        Box(Slate, at, turn, new Vector3(0f, 0f, d * 0.5f + 5f), new Vector3(w, 0.06f, 9f));
    }

    // Civic skyline anchors stand behind the ring blocks and in front of the distant towers.
    // Keep their footprints off the arterial roads and the suburb grid (explicit reserved lots).
    private static readonly Vector2[] CivicLots = { new Vector2(-118f, 122f), new Vector2(-120f, -70f) };

    private void BuildCivicLandmarks()
    {
        Vector3 at = new Vector3(CivicLots[0].x, 0f, CivicLots[0].y);
        Quaternion q = Quaternion.Euler(0f, 135f, 0f);
        Box(Haze, at, q, Vector3.zero, new Vector3(26f, 8f, 20f));
        Box(Deep, at, q, new Vector3(0f, 8f, 0f), new Vector3(24f, 0.45f, 18f));
        Box(Mist, at, q, new Vector3(0f, 8.45f, 0f), new Vector3(12f, 35f, 12f));
        Box(Slate, at, q, new Vector3(0f, 43.45f, 0f), new Vector3(13.2f, 1.2f, 13.2f));
        Box(Haze, at, q, new Vector3(0f, 44.65f, 0f), new Vector3(8f, 4f, 8f));
        Box(Deep, at, q, new Vector3(0f, 48.65f, 0f), new Vector3(1.2f, 7f, 1.2f));
        for (int f = 0; f < 9; f++)
        for (int side = -1; side <= 1; side += 2)
        {
            float y = 10f + f * 3.5f;
            for (int i = -1; i <= 1; i++)
            {
                Box(Navy, at, q, new Vector3(i * 3f, y, side * 6.04f), new Vector3(1.75f, 2.1f, 0.1f));
                Box(Navy, at, q, new Vector3(side * 6.04f, y, i * 3f), new Vector3(0.1f, 2.1f, 1.75f));
            }
        }
        // Broad transit hall with a raised roof and repeated structural entrance bays.
        at = new Vector3(CivicLots[1].x, 0f, CivicLots[1].y);
        q = Quaternion.Euler(0f, 45f, 0f);
        Box(Bone, at, q, Vector3.zero, new Vector3(34f, 8f, 18f));
        Box(Navy, at, q, new Vector3(0f, 8f, 0f), new Vector3(35f, 0.65f, 19f));
        Box(Haze, at, q, new Vector3(0f, 8.65f, 0f), new Vector3(26f, 4.5f, 11f));
        for (int i = -3; i <= 3; i++)
        {
            Box(Ink, at, q, new Vector3(i * 4.4f, 1f, 9.04f), new Vector3(3.1f, 5.8f, 0.1f));
            Box(Steel, at, q, new Vector3(i * 4.4f + 2.0f, 0f, 10.2f), new Vector3(0.5f, 6f, 0.5f));
        }
        Box(Deep, at, q, new Vector3(0f, 6f, 10.2f), new Vector3(35f, 0.42f, 3.2f));
    }

    // The suburb further out: houses on a grid between the roads, a tree or two in each yard
    private void BuildSuburb()
    {
        const float spacing = 24f, inner = 34f, outer = 215f;
        Rect skip = new Rect(ring.xMin - inner, ring.yMin - inner, ring.width + inner * 2f, ring.height + inner * 2f);
        for (float x = Centre.x - outer; x <= Centre.x + outer; x += spacing)
        {
            for (float z = Centre.y - outer; z <= Centre.y + outer; z += spacing)
            {
                Vector2 p = new Vector2(x + Range(-3f, 3f), z + Range(-3f, 3f));
                if (skip.Contains(p) || (p - Centre).magnitude > outer || OnRoad(p, 9f) || NearRocket(p) || NearCivicLot(p)) continue;
                Vector3 at = new Vector3(p.x, 0f, p.y);
                if (Chance(0.18f)) { Grove(at, random.Next(3, 7)); continue; }
                // Facing the nearer road out of town
                Vector2 toRoad = Mathf.Abs(p.x - Centre.x) < Mathf.Abs(p.y - Centre.y)
                    ? new Vector2(Centre.x - p.x, 0f) : new Vector2(0f, Centre.y - p.y);
                Quaternion turn = Quaternion.LookRotation(new Vector3(toRoad.x, 0f, toRoad.y));
                House(at, turn);
                Tree(at + turn * new Vector3(Range(5f, 8f) * (Chance(0.5f) ? 1f : -1f), 0f, Range(-7f, -4f)), Range(0.8f, 1.2f));
            }
        }
    }

    // A house: walls, a gabled roof, windows, a door and sometimes a chimney and a garage
    private void House(Vector3 at, Quaternion turn)
    {
        float w = Range(7f, 10f), d = Range(7f, 9f), h = Range(3.2f, 4.2f) * (Chance(0.35f) ? 1.8f : 1f);
        Color wall = Pick(Bone, Haze, Sand, Light, Mist, Ochre);
        Box(wall, at, turn, Vector3.zero, new Vector3(w, h, d));
        // The roof: a box turned 45 degrees along the ridge, squashed, sitting on the walls
        float s = d / Mathf.Sqrt(2f) * 1.06f;
        Matrix4x4 roof = Matrix4x4.TRS(at + Vector3.up * h, turn, Vector3.one) * Matrix4x4.Scale(new Vector3(1f, 0.6f, 1f))
            * Matrix4x4.Rotate(Quaternion.Euler(45f, 0f, 0f)) * Matrix4x4.Scale(new Vector3(w + 0.8f, s, s));
        Add(PrimitiveType.Cube, Pick(Clay, Brick, Slate, Deep), roof);
        for (int side = -1; side <= 1; side += 2)
            Box(Ink, at, turn, new Vector3(side * w * 0.27f, h * 0.35f, d * 0.5f), new Vector3(1.6f, 1.3f, 0.15f));
        Box(Wood, at, turn, new Vector3(0f, 0f, d * 0.5f), new Vector3(1.2f, 2.2f, 0.15f));
        if (Chance(0.5f)) Box(Brick, at, turn, new Vector3(w * 0.3f, h, -d * 0.15f), new Vector3(0.8f, d * 0.3f + 1.6f, 0.8f));
        if (Chance(0.4f))
        {
            Box(wall, at, turn, new Vector3(w * 0.5f + 2.6f, 0f, 0.5f), new Vector3(4.8f, 2.8f, 6f));
            Box(Slate, at, turn, new Vector3(w * 0.5f + 2.6f, 2.8f, 0.5f), new Vector3(5.1f, 0.3f, 6.3f));
            Box(Light, at, turn, new Vector3(w * 0.5f + 2.6f, 0f, 3.55f), new Vector3(3.4f, 2.2f, 0.12f));
        }
        Box(Slate, at, turn, new Vector3(0f, 0f, d * 0.5f + 4f), new Vector3(1.4f, 0.04f, 8f));
    }

    private void Tree(Vector3 at, float size)
    {
        float trunk = 2.4f * size;
        Add(PrimitiveType.Cylinder, Bark, at + Vector3.up * (trunk * 0.5f), Quaternion.identity, new Vector3(0.45f * size, trunk * 0.5f, 0.45f * size));
        Color leaves = Pick(Leaf, LeafDark, Pine, Moss);
        float c = Range(3.2f, 4.4f) * size;
        Add(PrimitiveType.Cube, leaves, at + Vector3.up * (trunk + c * 0.4f), Quaternion.Euler(Range(-12f, 12f), Range(0f, 90f), 35f), Vector3.one * c);
        Add(PrimitiveType.Cube, leaves, at + Vector3.up * (trunk + c * 0.95f), Quaternion.Euler(30f, Range(0f, 90f), Range(-12f, 12f)), Vector3.one * (c * 0.65f));
    }

    private void Grove(Vector3 at, int count)
    {
        for (int i = 0; i < count; i++) Tree(at + new Vector3(Range(-8f, 8f), 0f, Range(-8f, 8f)), Range(0.8f, 1.4f));
    }

    #endregion

    #region Landmarks

    // A power line on pylons running north to south west of town
    private void BuildPowerLine()
    {
        const float x = -240f, spacing = 60f, height = 26f;
        Vector3? last = null;
        for (float z = Centre.y - 270f; z <= Centre.y + 270f; z += spacing)
        {
            Vector3 at = new Vector3(x, 0f, z);
            for (int leg = 0; leg < 4; leg++)
            {
                Vector3 foot = at + new Vector3(leg < 2 ? -2.2f : 2.2f, 0f, leg % 2 == 0 ? -2.2f : 2.2f);
                Vector3 top = at + new Vector3(leg < 2 ? -0.5f : 0.5f, height, leg % 2 == 0 ? -0.5f : 0.5f);
                Add(PrimitiveType.Cube, Steel, (foot + top) * 0.5f, Quaternion.FromToRotation(Vector3.up, top - foot), new Vector3(0.25f, (top - foot).magnitude, 0.25f));
            }
            for (int level = 0; level < 3; level++)
                Add(PrimitiveType.Cube, Steel, at + Vector3.up * (8f + level * 6f), Quaternion.identity, new Vector3(4f - level * 1.1f, 0.25f, 4f - level * 1.1f));
            Add(PrimitiveType.Cube, Steel, at + Vector3.up * (height - 4f), Quaternion.identity, new Vector3(12f, 0.4f, 0.4f));
            Add(PrimitiveType.Cube, Steel, at + Vector3.up * (height - 9f), Quaternion.identity, new Vector3(9f, 0.4f, 0.4f));
            if (last.HasValue)
            {
                foreach (Vector3 wire in new[] { new Vector3(-5.8f, height - 4.4f, 0f), new Vector3(5.8f, height - 4.4f, 0f), new Vector3(-4.3f, height - 9.4f, 0f), new Vector3(4.3f, height - 9.4f, 0f) })
                {
                    Vector3 a = last.Value + wire, b = at + wire;
                    Add(PrimitiveType.Cube, Ink, (a + b) * 0.5f - Vector3.up * 1.2f, Quaternion.LookRotation(b - a), new Vector3(0.08f, 0.08f, (b - a).magnitude));
                }
            }
            last = at;
        }
    }

    private void BuildWaterTower(Vector3 at)
    {
        const float legs = 20f;
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
            Vector3 foot = at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 5.5f;
            Vector3 top = at + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 3.8f + Vector3.up * legs;
            Add(PrimitiveType.Cylinder, Steel, (foot + top) * 0.5f, Quaternion.FromToRotation(Vector3.up, top - foot), new Vector3(0.6f, (top - foot).magnitude * 0.5f, 0.6f));
        }
        Add(PrimitiveType.Cylinder, Steel, at + Vector3.up * 9f, Quaternion.identity, new Vector3(9.5f, 0.15f, 9.5f));
        Add(PrimitiveType.Cylinder, Light, at + Vector3.up * (legs + 3.5f), Quaternion.identity, new Vector3(11f, 3.5f, 11f));
        Add(PrimitiveType.Cylinder, Navy, at + Vector3.up * (legs + 4f), Quaternion.identity, new Vector3(11.1f, 0.8f, 11.1f));
        Add(PrimitiveType.Sphere, Light, at + Vector3.up * (legs + 7f), Quaternion.identity, new Vector3(11f, 4f, 11f));
    }

    // A billboard on two legs by a road, facing the town
    private void BuildBillboard(Vector3 at, float yaw, Color panel)
    {
        Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
        for (int side = -1; side <= 1; side += 2) Box(Steel, at, turn, new Vector3(side * 4f, 0f, 0f), new Vector3(0.4f, 9f, 0.4f));
        Box(Light, at, turn, new Vector3(0f, 8f, 0.3f), new Vector3(14f, 6f, 0.4f));
        Box(panel, at, turn, new Vector3(0f, 8.6f, 0.52f), new Vector3(12.6f, 4.8f, 0.1f));
        Box(Light, at, turn, new Vector3(-2.5f, 10.2f, 0.6f), new Vector3(6f, 1f, 0.06f));
        Box(Light, at, turn, new Vector3(-3.5f, 9f, 0.6f), new Vector3(4f, 0.5f, 0.06f));
    }

    // Towers in the haze all round (taller towards the north-west), none in the view to the rocket
    private void BuildSkyline()
    {
        for (float angle = 0f; angle < 360f; angle += 7f)
        {
            float a = (angle + Range(-2.5f, 2.5f)) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            if (dir.x > 0.82f) continue;
            float distance = Range(290f, 360f);
            Vector2 p = Centre + dir * distance;
            float cityward = 0.5f + 0.5f * Vector2.Dot(dir, new Vector2(-0.7f, 0.7f));
            float h = Range(22f, 50f) + cityward * Range(20f, 70f);
            float w = Range(14f, 24f);
            Quaternion turn = Quaternion.Euler(0f, Range(0f, 90f), 0f);
            Vector3 at = new Vector3(p.x, 0f, p.y);
            Color body = Pick(Haze, Mist, Light, Bone);
            float depth = w * Range(0.7f, 1f);
            Box(body, at, turn, Vector3.zero, new Vector3(w, h, depth));
            bool glazed = Mathf.RoundToInt(angle / 7f) % 3 == 0;
            for (float y = 4f; y < h - 3f; y += 4.5f)
            {
                Box(glazed ? Navy : Steel, at, turn, Vector3.up * y, new Vector3(w + 0.12f, glazed ? 2.9f : 1.4f, depth - 0.6f));
                Box(glazed ? Navy : Steel, at, turn, Vector3.up * y, new Vector3(w - 0.6f, glazed ? 2.9f : 1.4f, depth + 0.12f));
            }
            float crown = Range(3f, 8f);
            Box(glazed ? Slate : body, at, turn, Vector3.up * h, new Vector3(w * 0.72f, crown, depth * 0.72f));
            if (glazed)
                Box(Mist, at, turn, Vector3.up * (h + crown), new Vector3(w * 0.48f, 2f, depth * 0.48f));
            if (h > 70f)
            {
                Vector3 top = at + Vector3.up * (h + 12f);
                Add(PrimitiveType.Cube, Steel, top - Vector3.up * 2.5f, Quaternion.identity, new Vector3(0.4f, 9f, 0.4f));
                Blink(Part("Tower Light", PrimitiveType.Sphere, top + Vector3.up * 2.2f, Quaternion.identity, Vector3.one * 1.6f, Beacon, lit: true), Beacon, 2.2f, Range(0f, 1f));
            }
        }
    }

    private void BuildHills()
    {
        for (int i = 0; i < 16; i++)
        {
            float a = (i * 22.5f + Range(-8f, 8f)) * Mathf.Deg2Rad;
            Vector2 p = Centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Range(400f, 450f);
            Add(PrimitiveType.Sphere, Pick(Moss, LeafDark, Leaf), new Vector3(p.x, -Range(8f, 14f), p.y),
                Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f), new Vector3(Range(140f, 220f), Range(45f, 75f), Range(70f, 110f)));
        }
    }

    #endregion
}
