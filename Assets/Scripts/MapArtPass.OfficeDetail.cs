using System.Collections.Generic;
using UnityEngine;

// Office environment detail (runs on every peer at scene load, cosmetic only: no colliders, no real
// lights, nothing a shot, a bot or a player touches). The layout, rooms, room numbers and signs never
// change: every piece sits on a surface that is already there.
//  - walls: skirting on the solid walls, power outlets and light switches, and one item per wall by
//    the room in front of it (a whiteboard or screen in meeting rooms, framed mountain prints in
//    offices, fire extinguishers and notice boards in the corridors). Wall items only go where nothing
//    stands in front of them
//  - floors: contact shading (a darker band of the floor's own colour) along the walls, round sofas,
//    counters, printers and pots, and under desks and tables; outside a step darker, with soft round
//    shade under the courtyard's low plants
//  - desks and tables: keyboards and mice at every monitor, with mugs, papers, notebooks and small
//    plants seeded by position; a conference phone and notepads on meeting tables
//  - ceilings: air diffusers, sprinkler heads and smoke detectors on a grid, clear of lamps and walls
//  - the courtyard garden: joints in the paving, shading along the bed edges, gravel tones and pebbles,
//    mulch and leaf litter in the beds
//  - the streets below: centre dashes and manholes, parking bay lines, wheels and shade under the
//    parked cars, joints in the pavements
//  - the plants: the layout's boxes for trees, trunks, bushes, conifers, hedges and grass ("leaves",
//    "leaves2", "twig", "shrub", "shrub2", "conifer", "reed") are hidden and drawn as stylized plants of
//    the same size and colour (FoliageMesh), merged per material and 160 m square. Trees past 110 m are
//    simpler. The colliders stay the layout's
// Indoor pieces go into MapArtPass's sector batches (culled by distance) and, like the street batch,
// receive shadows. Ground pieces sit 15 mm (shading) and 27 mm (joints, tones) over the one floor block
// they cover, are skipped where they would cross onto another floor, and each layer has one colour per
// floor, so nothing z-fights in a WebGL depth buffer.
public sealed partial class MapArtPass
{
    private const float OfShadeLift = .015f, OfMarkLift = .027f;
    private static readonly Color OfLeaf = new Color(.42f, .498f, .345f);
    private static readonly Color OfRed = new Color(.70f, .22f, .20f);
    private static readonly Color OfPaint = new Color(.89f, .91f, .933f);

    private struct OfFloor
    {
        public Bounds bounds;
        public Color color;
        public string name;
    }

    private readonly List<OfFloor> ofFloors = new();
    private readonly List<Bounds> ofDesks = new(), ofCeilings = new();
    private readonly Dictionary<(Vector2Int, int), int> ofCounts = new();
    private readonly StaticGeometry officeStreet = new();
    private bool officeShadows;

    private static Color OfDark(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);
    private static int OfSeed(Vector3 p) => (Mathf.RoundToInt(p.x * 37.3f) * 73856093 ^ Mathf.RoundToInt(p.z * 41.7f) * 19349663) & 0x7fffffff;

    private bool OfReserve(Vector3 p, int kind, int max)
    {
        var key = (Key(p), kind); ofCounts.TryGetValue(key, out int n);
        if (n >= max) return false; ofCounts[key] = n + 1; return true;
    }

    private void BuildOfficeDetail(OfficeMapData data)
    {
        officeShadows = true;
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.glass || b.pitch != 0f || b.yaw != 0f) continue;
            string name = data.materials[b.material].name;
            Bounds bounds = b.Bounds;
            if (name == "ceiling") ofCeilings.Add(bounds);
            else if (name == "desk" && b.size.y <= .06f && b.center.y > .6f && b.center.y < .9f) ofDesks.Add(bounds);
            else if (!b.far && b.size.y <= .45f && bounds.max.y > -.02f && bounds.max.y < .15f &&
                     (name == "wood" || name == "carpet" || name == "carpet_blue" || name == "vinyl" || name == "rubber" ||
                      name == "rug_black" || name == "teal" || name == "paver" || name == "gravel" || name == "soil"))
                ofFloors.Add(new OfFloor { bounds = bounds, color = data.materials[b.material].color, name = name });
        }

        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.glass || b.far || b.pitch != 0f || b.yaw != 0f) continue;
            string name = data.materials[b.material].name;
            if (name == "wall" || name == "grey_wall") OfficeWallDetail(b, data.materials[b.material].color);
            else if (name == "screen" && b.size.y > .25f && b.size.y < .4f && Mathf.Min(b.size.x, b.size.z) < .02f) DeskItems(b);
            else if (name == "desk" && b.size.y <= .06f) UnderShade(b, -.06f, .8f);
            else if ((name == "table" || name == "walnut") && b.size.y <= .06f) { UnderShade(b, -.04f, .8f); TableItems(b); }
            else if (name == "sofa" || name == "sofa_red" || name == "counter" || name == "printer" || name == "pot")
                UnderShade(b, .07f, .3f);
            else if (name == "corten") BedEdgeShade(b);
            else if (name == "shrub" || name == "shrub2" || name == "conifer" || name == "reed") PlantShade(b);
        }
        CeilingFixtures();
        OfficeLampLight(data);
        GardenDetail();
        OfficeStreets(data);
        OfficeTrees(data);
        officeStreet.Flush(this, "Office street detail", true);
        ofFloors.Clear(); ofDesks.Clear(); ofCeilings.Clear(); ofCounts.Clear();
    }

    private void ReleaseOfficeDetail()
    {
        officeStreet.Release();
        ReleaseOfficeLight();
        foreach (Object made in ofPlantAssets)
            if (made != null) Destroy(made);
        ofPlantAssets.Clear();
    }

    // ---------------------------------------------------------------- floors

    private int FloorAt(float x, float z)
    {
        int best = -1; float top = float.MinValue;
        for (int i = 0; i < ofFloors.Count; i++)
        {
            Bounds f = ofFloors[i].bounds;
            if (x < f.min.x || x > f.max.x || z < f.min.z || z > f.max.z || f.max.y <= top) continue;
            best = i; top = f.max.y;
        }
        return best;
    }

    // The one floor block a rectangle lies on, or -1 where it would cross onto another
    private int FlatFloor(Vector3 c, Quaternion q, float hx, float hz)
    {
        int floor = FloorAt(c.x, c.z);
        if (floor < 0) return -1;
        for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
        {
            Vector3 p = c + q * new Vector3(i * hx, 0f, j * hz);
            if (FloorAt(p.x, p.z) != floor) return -1;
        }
        return floor;
    }

    private void FloorDecal(StaticGeometry batch, int floor, Vector3 c, Quaternion q, float sx, float sz, Color color, float lift, bool disc = false)
    {
        Vector3 p = new Vector3(c.x, ofFloors[floor].bounds.max.y + lift, c.z);
        if (disc) Part(batch, color, p, q, new Vector3(sx, .002f, sz), PrimitiveType.Cylinder);
        else Part(batch, color, p, q, new Vector3(sx, .004f, sz));
    }

    private static bool OfIndoor(string floor) => floor != "gravel" && floor != "paver" && floor != "soil";

    // Outside (gravel, paving, soil) a step darker, so benches, beds and pots sit on the courtyard under the sun
    private Color FloorShade(int floor) => OfDark(ofFloors[floor].color, OfIndoor(ofFloors[floor].name) ? .8f : .7f);

    // A darker rectangle round (grow > 0) or under (grow < 0) a piece of furniture
    private void UnderShade(OfficeMapData.Box b, float grow, float maxBottom)
    {
        Bounds f = b.Bounds;
        if (f.min.y > maxBottom || f.size.x > 6.5f || f.size.z > 6.5f) return;
        float hx = f.extents.x + grow, hz = f.extents.z + grow;
        if (hx < .1f || hz < .1f) return;
        Vector3 c = f.center;
        int floor = FlatFloor(c, Quaternion.identity, hx, hz);
        if (floor < 0 || ofFloors[floor].name == "soil" || ofFloors[floor].bounds.max.y > f.min.y + .02f && grow > 0f) return;
        FloorDecal(Batch(c), floor, c, Quaternion.identity, hx * 2f, hz * 2f, FloorShade(floor), OfShadeLift);
    }

    // A soft round shade on the ground under a low plant in the courtyard (soil or gravel), a little wider
    // than its foot
    private void PlantShade(OfficeMapData.Box b)
    {
        Bounds f = b.Bounds;
        if (f.min.y > .6f || f.size.x > 3f || f.size.z > 3f) return;
        float d = Mathf.Max(f.size.x, f.size.z) * 1.1f + .2f;
        Vector3 c = new Vector3(f.center.x, 0f, f.center.z);
        int floor = FlatFloor(c, Quaternion.identity, d * .5f, d * .5f);
        if (floor < 0 || OfIndoor(ofFloors[floor].name) || ofFloors[floor].bounds.max.y > f.min.y + .05f) return;
        FloorDecal(Batch(c), floor, c, Quaternion.identity, d, d, FloorShade(floor), OfShadeLift, true);
    }

    // ---------------------------------------------------------------- walls

    private bool WallClear(Vector3 face, Quaternion q, float x, float y, float w, float h, float depth)
    {
        for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
        {
            Vector3 p = face + q * new Vector3(x + i * w * .5f, y + j * h * .5f, 0f);
            if (Covered(p + q * new Vector3(0f, 0f, .006f)) || Covered(p + q * new Vector3(0f, 0f, depth + .03f))) return false;
        }
        return true;
    }

    private void OfficeWallDetail(OfficeMapData.Box b, Color wallColor)
    {
        Bounds bounds = b.Bounds;
        if (bounds.min.y > .05f || bounds.max.y < 3f) return;
        for (int side = 0; side < 4; side++)
        {
            if (!Face(b, side, out Vector3 face, out Quaternion q, out float width) || width < .6f) continue;
            if (!ClearFace(face, q, width, b.size.y)) continue;
            Vector3 front = face + q * new Vector3(0f, 0f, .5f);
            int floor = FloorAt(front.x, front.z);
            if (floor < 0 || ofFloors[floor].bounds.max.y > .05f) continue;
            string room = ofFloors[floor].name;
            float floorY = ofFloors[floor].bounds.max.y - b.center.y;
            StaticGeometry batch = Batch(face);

            // Skirting, then the floor's contact shading along it in about 1.2 m pieces
            Panel(batch, OfDark(wallColor, .74f), face, q, 0f, floorY + .05f, .007f, width - .01f, .1f, .014f);
            int pieces = Mathf.Max(1, Mathf.RoundToInt(width / 1.2f));
            for (int i = 0; i < pieces; i++)
            {
                float len = width / pieces;
                Vector3 c = face + q * new Vector3(-width * .5f + len * (i + .5f), 0f, .15f);
                int f = FlatFloor(c, q, len * .5f, .13f);
                if (f == floor) FloorDecal(Batch(c), f, c, q, len, .26f, FloorShade(f), OfShadeLift);
            }

            bool room0 = room == "carpet" || room == "carpet_blue" || room == "vinyl" || room == "rubber";
            // Power outlets low on the wall
            for (float x = -width * .5f + 1.2f; x < width * .5f - .6f; x += 3.2f)
            {
                if (!WallClear(face, q, x, floorY + .3f, .1f, .12f, .02f)) continue;
                Panel(batch, OfPaint, face, q, x, floorY + .3f, .006f, .08f, .12f, .012f);
                Panel(batch, Ink, face, q, x - .015f, floorY + .3f, .013f, .008f, .025f, .003f);
                Panel(batch, Ink, face, q, x + .015f, floorY + .3f, .013f, .008f, .025f, .003f);
            }
            // A light switch at one end of a room's wall
            if (room0 && width > 1.2f && WallClear(face, q, width * .5f - .25f, floorY + 1.25f, .1f, .1f, .02f))
            {
                Panel(batch, OfPaint, face, q, width * .5f - .25f, floorY + 1.25f, .006f, .08f, .08f, .012f);
                Panel(batch, Mist, face, q, width * .5f - .25f, floorY + 1.25f, .013f, .03f, .045f, .004f);
            }

            int seed = OfSeed(face);
            if (room == "carpet_blue" && width >= 2.6f && OfReserve(face, 0, 3)) MeetingWall(batch, face, q, floorY, seed);
            else if (room == "carpet" && width >= 1.4f && seed % 5 < 3 && OfReserve(face, 1, 8)) MountainPrint(batch, face, q, floorY, seed);
            else if (room == "wood" && width >= 1.2f)
            {
                if (OfReserve(face, 2, 1)) Extinguisher(batch, face, q, floorY, width);
                else if (width >= 1.8f && OfReserve(face, 3, 1)) NoticeBoard(batch, face, q, floorY, seed);
            }
        }
    }

    private void MeetingWall(StaticGeometry batch, Vector3 face, Quaternion q, float floorY, int seed)
    {
        float y = floorY + 1.7f;
        if (seed % 2 == 0)
        {
            y += .15f;
            if (!WallClear(face, q, 0f, y, 1.6f, 1.1f, .06f)) return;
            // Wall screen with a slim bezel, a status bar on the display and a soundbar under it
            Panel(batch, Ink, face, q, 0f, y, .025f, 1.6f, .92f, .05f);
            Panel(batch, Deep, face, q, 0f, y, .052f, 1.5f, .84f, .004f);
            Panel(batch, Navy, face, q, 0f, y + .36f, .056f, 1.5f, .08f, .004f);
            Panel(batch, Teal, face, q, -.58f, y + .36f, .06f, .2f, .03f, .003f);
            Panel(batch, Ink, face, q, 0f, y - .55f, .04f, .9f, .07f, .08f);
        }
        else
        {
            if (!WallClear(face, q, 0f, y, 1.9f, 1.15f, .04f)) return;
            // Whiteboard: frame, board, marker tray and a few half-wiped strokes
            Panel(batch, Steel, face, q, 0f, y, .01f, 1.9f, 1.15f, .02f);
            Panel(batch, OfPaint, face, q, 0f, y, .022f, 1.82f, 1.07f, .006f);
            Panel(batch, Steel, face, q, 0f, y - .6f, .05f, 1.2f, .03f, .07f);
            Panel(batch, Rose, face, q, -.2f, y - .57f, .06f, .12f, .02f, .02f);
            Panel(batch, Navy, face, q, .05f, y - .57f, .06f, .12f, .02f, .02f);
            for (int i = 0; i < 4; i++)
                Panel(batch, i == 1 ? Rose : Navy, face, q, -.45f + (i % 2) * .12f, y + .3f - i * .15f, .027f, .5f - (seed >> i & 3) * .08f, .025f, .002f);
            Part(batch, Navy, face + q * new Vector3(.45f, y + .05f, .027f), q * Quaternion.Euler(0f, 0f, 45f), new Vector3(.35f, .35f, .002f));
            Part(batch, OfPaint, face + q * new Vector3(.45f, y + .05f, .029f), q * Quaternion.Euler(0f, 0f, 45f), new Vector3(.31f, .31f, .002f));
        }
    }

    // A framed print of a mountain range, the same motif as the frosted film on the glass walls
    private void MountainPrint(StaticGeometry batch, Vector3 face, Quaternion q, float floorY, int seed)
    {
        float y = floorY + 1.65f, w = seed % 3 == 0 ? .9f : .62f, h = .62f;
        if (!WallClear(face, q, 0f, y, w, h, .03f)) return;
        Color sky = (seed >> 3) % 3 == 0 ? Teal : (seed >> 3) % 3 == 1 ? Ochre : Navy;
        Panel(batch, Ink, face, q, 0f, y, .012f, w, h, .024f);
        Panel(batch, OfPaint, face, q, 0f, y, .026f, w - .06f, h - .06f, .004f);
        float aw = w - .18f, ah = h - .18f;
        Panel(batch, sky, face, q, 0f, y, .03f, aw, ah, .004f);
        // Peaks: squares turned 45°, their lower halves hidden by the valley strip in front
        float valley = ah * .3f, groundTop = y - ah * .5f + valley;
        for (int i = 0; i < 2; i++)
        {
            float s = (i == 0 ? .34f : .26f) * aw, half = s * .7071f;
            float x = (i == 0 ? -.12f : .17f) * aw;
            if (half > valley) s = valley / .7071f;
            Part(batch, i == 0 ? Steel : Deep, face + q * new Vector3(x, groundTop, .034f + i * .003f), q * Quaternion.Euler(0f, 0f, 45f), new Vector3(s, s, .003f));
        }
        Panel(batch, Deep, face, q, 0f, y - ah * .5f + valley * .5f, .042f, aw, valley, .004f);
        Panel(batch, Rose, face, q, aw * .32f, y + ah * .3f, .034f, .05f, .05f, .003f);
    }

    private void Extinguisher(StaticGeometry batch, Vector3 face, Quaternion q, float floorY, float width)
    {
        float x = width * .5f - .45f;
        if (!WallClear(face, q, x, floorY + .95f, .22f, .9f, .2f)) return;
        Panel(batch, Steel, face, q, x, floorY + .62f, .01f, .12f, .05f, .02f);
        Part(batch, OfRed, face + q * new Vector3(x, floorY + .62f, .1f), q, new Vector3(.15f, .22f, .15f), PrimitiveType.Cylinder);
        Part(batch, OfRed, face + q * new Vector3(x, floorY + .87f, .1f), q, new Vector3(.12f, .06f, .12f), PrimitiveType.Sphere);
        Part(batch, Ink, face + q * new Vector3(x, floorY + .93f, .1f), q, new Vector3(.05f, .06f, .05f));
        Part(batch, Ink, face + q * new Vector3(x + .05f, floorY + .92f, .14f), q * Quaternion.Euler(0f, 0f, -30f), new Vector3(.12f, .025f, .03f));
        Part(batch, Ink, face + q * new Vector3(x - .085f, floorY + .66f, .1f), q, new Vector3(.025f, .4f, .025f));
        // Sign above it
        Panel(batch, OfRed, face, q, x, floorY + 1.5f, .006f, .2f, .2f, .01f);
        Panel(batch, OfPaint, face, q, x, floorY + 1.5f, .012f, .05f, .12f, .003f);
    }

    private void NoticeBoard(StaticGeometry batch, Vector3 face, Quaternion q, float floorY, int seed)
    {
        float y = floorY + 1.55f;
        if (!WallClear(face, q, 0f, y, 1.2f, .8f, .03f)) return;
        Panel(batch, Deep, face, q, 0f, y, .01f, 1.2f, .8f, .02f);
        Panel(batch, Ochre, face, q, 0f, y, .022f, 1.12f, .72f, .004f);
        for (int i = 0; i < 5; i++)
        {
            int s = seed >> (i * 3);
            float px = -.4f + i * .2f + (s & 3) * .02f, py = (s & 4) != 0 ? .12f : -.1f;
            Part(batch, i == 2 ? Mist : OfPaint, face + q * new Vector3(px, y + py, .026f), q * Quaternion.Euler(0f, 0f, ((s & 3) - 1.5f) * 3f), new Vector3(.17f, .23f, .003f));
            Part(batch, i % 2 == 0 ? Rose : Teal, face + q * new Vector3(px, y + py + .1f, .03f), q, new Vector3(.018f, .018f, .006f));
        }
    }

    // ---------------------------------------------------------------- desks and tables

    private float DeskTop(Vector3 p)
    {
        foreach (Bounds d in ofDesks)
            if (p.x > d.min.x + .02f && p.x < d.max.x - .02f && p.z > d.min.z + .02f && p.z < d.max.z - .02f) return d.max.y;
        return float.NaN;
    }

    private void DeskItems(OfficeMapData.Box screen)
    {
        int first = screen.size.x < screen.size.z ? 1 : 0;
        for (int side = first; side < 4; side += 2)
        {
            Face(screen, side, out Vector3 face, out Quaternion q, out float w);
            if (!ClearFace(face, q, w, screen.size.y)) continue;
            Vector3 Spot(float x, float fwd) => new Vector3(face.x, 0f, face.z) + q * new Vector3(x, 0f, fwd);
            Vector3 kb = Spot(0f, .28f);
            float top = DeskTop(kb);
            if (float.IsNaN(top) || top > face.y) return;
            StaticGeometry batch = Batch(kb);
            int seed = OfSeed(kb);
            bool Free(Vector3 p, float lift) => !float.IsNaN(DeskTop(p)) && Mathf.Abs(DeskTop(p) - top) < .01f && !Covered(p + Vector3.up * (top + lift));
            if (!Covered(kb + Vector3.up * (top + .02f)))
            {
                Part(batch, Ink, kb + Vector3.up * (top + .01f), q, new Vector3(.44f, .02f, .14f));
                Part(batch, Deep, kb + Vector3.up * (top + .021f), q, new Vector3(.4f, .004f, .1f));
            }
            Vector3 mouse = Spot(.32f, .28f);
            if (Free(mouse, .02f)) Part(batch, Ink, mouse + Vector3.up * (top + .015f), q, new Vector3(.06f, .03f, .1f), PrimitiveType.Sphere);
            Vector3 left = Spot(-.42f, .2f);
            if (seed % 3 == 0 && Free(left, .05f))
            {
                Color mug = (seed >> 2) % 4 == 0 ? Rose : (seed >> 2) % 4 == 1 ? Teal : (seed >> 2) % 4 == 2 ? Ochre : OfPaint;
                Part(batch, mug, left + Vector3.up * (top + .05f), q, new Vector3(.08f, .05f, .08f), PrimitiveType.Cylinder);
                Part(batch, mug, left + q * new Vector3(.05f, 0f, 0f) + Vector3.up * (top + .05f), q, new Vector3(.02f, .05f, .012f));
            }
            else if (seed % 3 == 1 && Free(left, .02f))
                Part(batch, OfPaint, left + Vector3.up * (top + .012f), q * Quaternion.Euler(0f, (seed % 17) - 8f, 0f), new Vector3(.21f, .024f, .3f));
            Vector3 right = Spot(.55f, .12f);
            if (seed % 5 == 2 && Free(right, .02f))
                Part(batch, Navy, right + Vector3.up * (top + .01f), q * Quaternion.Euler(0f, 12f, 0f), new Vector3(.15f, .02f, .21f));
            else if (seed % 7 == 3 && Free(right, .1f))
            {
                Part(batch, Deep, right + Vector3.up * (top + .05f), q, new Vector3(.1f, .05f, .1f), PrimitiveType.Cylinder);
                Part(batch, OfLeaf, right + Vector3.up * (top + .14f), q, new Vector3(.16f, .12f, .16f), PrimitiveType.Sphere);
            }
            return;
        }
    }

    private void TableItems(OfficeMapData.Box t)
    {
        Bounds f = t.Bounds;
        float top = f.max.y, len = Mathf.Max(f.size.x, f.size.z);
        if (len < 1f) return;
        Vector3 c = new Vector3(f.center.x, 0f, f.center.z);
        Quaternion q = f.size.x >= f.size.z ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
        int floor = FloorAt(c.x, c.z);
        if (floor < 0) return;
        StaticGeometry batch = Batch(c);
        bool Free(Vector3 p, float lift) => !Covered(p + Vector3.up * (top + lift));
        if (top > .6f && ofFloors[floor].name == "carpet_blue" && len >= 1.8f)
        {
            // Meeting table: conference phone in the middle, notepads and pens along both sides
            if (Free(c, .03f))
            {
                Part(batch, Ink, c + Vector3.up * (top + .012f), q, new Vector3(.3f, .012f, .3f), PrimitiveType.Cylinder);
                Part(batch, Steel, c + Vector3.up * (top + .026f), q, new Vector3(.1f, .004f, .1f), PrimitiveType.Cylinder);
            }
            float depth = Mathf.Min(f.size.x, f.size.z);
            int seats = Mathf.Clamp(Mathf.FloorToInt(len / 1.1f), 1, 5);
            for (int i = 0; i < seats; i++)
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 p = c + q * new Vector3(len * ((i + .5f) / seats - .5f), 0f, s * (depth * .5f - .22f));
                if (Mathf.Abs(p.x - c.x) + Mathf.Abs(p.z - c.z) < .3f || OfSeed(p) % 3 == 0 || !Free(p, .02f)) continue;
                Part(batch, OfPaint, p + Vector3.up * (top + .006f), q * Quaternion.Euler(0f, OfSeed(p) % 13 - 6f, 0f), new Vector3(.21f, .012f, .15f));
                Part(batch, Navy, p + q * new Vector3(.14f, 0f, 0f) + Vector3.up * (top + .008f), q, new Vector3(.012f, .012f, .14f));
            }
        }
        else if (top < .6f && Free(c, .04f))
        {
            // Lounge table: a stack of magazines
            Part(batch, Teal, c + Vector3.up * (top + .008f), q * Quaternion.Euler(0f, 8f, 0f), new Vector3(.22f, .016f, .3f));
            Part(batch, OfPaint, c + Vector3.up * (top + .022f), q * Quaternion.Euler(0f, -5f, 0f), new Vector3(.21f, .012f, .28f));
        }
    }

    // ---------------------------------------------------------------- ceilings

    private void CeilingFixtures()
    {
        const float step = 1.2f;
        for (int i = 0; i * step < 100f; i++)
        for (int j = 0; j * step < 83f; j++)
        {
            int kind = i % 3 == 1 && j % 3 == 1 ? 0 : i % 6 == 4 && j % 6 == 4 ? 2 : (i + 2 * j) % 4 == 0 ? 1 : -1;
            if (kind < 0) continue;
            float x = -50f + step * (i + .5f), z = -41.4f + step * (j + .5f);
            float ceiling = float.NaN;
            foreach (Bounds c in ofCeilings)
                if (x > c.min.x && x < c.max.x && z > c.min.z && z < c.max.z) { ceiling = c.min.y; break; }
            if (float.IsNaN(ceiling)) continue;
            int floor = FloorAt(x, z);
            if (floor < 0 || ofFloors[floor].bounds.max.y > .05f || !OfIndoor(ofFloors[floor].name)) continue;
            // Anything that reaches the ceiling (walls, glass wall rails, lamps) crosses this plane; sample
            // it every 10 cm or so over the fixture's footprint plus a margin
            float r = kind == 0 ? .42f : .12f;
            int n = kind == 0 ? 4 : 1;
            bool clear = true;
            for (int a = -n; a <= n && clear; a++) for (int b = -n; b <= n; b++)
                if (Covered(new Vector3(x + a * r / n, ceiling - .03f, z + b * r / n))) { clear = false; break; }
            if (!clear) continue;
            Vector3 p = new Vector3(x, ceiling, z);
            StaticGeometry batch = Batch(p);
            if (kind == 0)
            {
                // Square air diffuser: frame, louvred ring and centre plate
                Part(batch, OfPaint, p + Vector3.down * .006f, Quaternion.identity, new Vector3(.62f, .012f, .62f));
                Part(batch, Mist, p + Vector3.down * .014f, Quaternion.identity, new Vector3(.48f, .006f, .48f));
                Part(batch, OfPaint, p + Vector3.down * .02f, Quaternion.identity, new Vector3(.3f, .008f, .3f));
            }
            else if (kind == 1)
            {
                Part(batch, Light, p + Vector3.down * .004f, Quaternion.identity, new Vector3(.07f, .004f, .07f), PrimitiveType.Cylinder);
                Part(batch, Steel, p + Vector3.down * .03f, Quaternion.identity, new Vector3(.025f, .025f, .025f), PrimitiveType.Cylinder);
            }
            else
            {
                Part(batch, OfPaint, p + Vector3.down * .02f, Quaternion.identity, new Vector3(.12f, .02f, .12f), PrimitiveType.Cylinder);
                Part(batch, Rose, p + new Vector3(.035f, -.042f, 0f), Quaternion.identity, new Vector3(.012f, .004f, .012f), PrimitiveType.Cylinder);
            }
        }
    }

    // ---------------------------------------------------------------- courtyard garden

    private void BedEdgeShade(OfficeMapData.Box b)
    {
        if (Mathf.Max(b.size.x, b.size.z) < 1f) return;
        for (int side = 0; side < 4; side++)
        {
            if (!Face(b, side, out Vector3 face, out Quaternion q, out float width) || width < 1f) continue;
            Vector3 c = face + q * new Vector3(0f, 0f, .08f);
            int floor = FlatFloor(c, q, width * .5f - .05f, .07f);
            if (floor < 0 || ofFloors[floor].name != "gravel") continue;
            FloorDecal(Batch(c), floor, c, q, width - .1f, .14f, FloorShade(floor), OfShadeLift);
        }
    }

    private void GardenDetail()
    {
        var random = new System.Random(303);
        float R(float a, float b) => a + (float)random.NextDouble() * (b - a);
        for (int f = 0; f < ofFloors.Count; f++)
        {
            OfFloor floor = ofFloors[f];
            Bounds g = floor.bounds;
            if (floor.name == "paver")
            {
                // Joints across the paving every 60 cm
                bool alongZ = g.size.z > g.size.x;
                float len = alongZ ? g.size.z : g.size.x, wide = alongZ ? g.size.x : g.size.z;
                Quaternion q = alongZ ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                for (float d = -len * .5f + .6f; d < len * .5f - .3f; d += .6f)
                {
                    Vector3 c = new Vector3(g.center.x, 0f, g.center.z) + q * new Vector3(0f, 0f, d);
                    if (FlatFloor(c, q, wide * .5f - .03f, .012f) != f) continue;
                    FloorDecal(Batch(c), f, c, q, wide - .06f, .024f, OfDark(floor.color, .7f), OfMarkLift);
                }
            }
            else if (floor.name == "gravel")
            {
                // Lighter raked patches, then loose pebbles
                Color tone = OfDark(floor.color, 1.06f);
                for (int i = 0; i < 70; i++)
                {
                    Vector3 c = new Vector3(R(g.min.x, g.max.x), 0f, R(g.min.z, g.max.z));
                    float sx = R(.5f, 1.6f), sz = R(.4f, 1.2f);
                    Quaternion q = Quaternion.Euler(0f, R(0f, 180f), 0f);
                    if (FlatFloor(c, q, sx * .5f, sz * .5f) != f) continue;
                    FloorDecal(Batch(c), f, c, q, sx, sz, tone, OfMarkLift, true);
                }
                for (int i = 0; i < 260; i++)
                {
                    Vector3 c = new Vector3(R(g.min.x, g.max.x), 0f, R(g.min.z, g.max.z));
                    if (FloorAt(c.x, c.z) != f || Covered(c + Vector3.up * (g.max.y + .03f))) continue;
                    float s = R(.05f, .12f);
                    Part(Batch(c), i % 3 == 0 ? Light : Mist, c + Vector3.up * (g.max.y + s * .15f), Quaternion.Euler(0f, R(0f, 180f), 0f), new Vector3(s, s * .5f, s * R(.7f, 1f)), PrimitiveType.Sphere);
                }
            }
            else if (floor.name == "soil")
            {
                // Mulch lumps and fallen leaves between the plants
                Color mulch = OfDark(floor.color, .78f);
                int n = Mathf.RoundToInt(g.size.x * g.size.z * 1.2f);
                for (int i = 0; i < n; i++)
                {
                    Vector3 c = new Vector3(R(g.min.x + .15f, g.max.x - .15f), 0f, R(g.min.z + .15f, g.max.z - .15f));
                    if (Covered(c + Vector3.up * (g.max.y + .06f))) continue;
                    float s = R(.15f, .4f);
                    bool leaf = i % 4 == 0;
                    Part(Batch(c), leaf ? Ochre : mulch, c + Vector3.up * g.max.y, Quaternion.Euler(0f, R(0f, 180f), 0f),
                        leaf ? new Vector3(.07f, .02f, .05f) : new Vector3(s, .08f, s * R(.6f, 1f)), PrimitiveType.Sphere);
                }
            }
        }
    }

    // ---------------------------------------------------------------- the streets below

    private void OfficeStreets(OfficeMapData data)
    {
        var roads = new List<Bounds>();
        var pavements = new List<Bounds>();
        var cars = new List<Bounds>();
        Color pavementColor = Mist;
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.pitch != 0f || b.yaw != 0f) continue;
            string name = data.materials[b.material].name;
            Bounds bounds = b.Bounds;
            if (bounds.max.y > -6f || bounds.max.y < -8f && !name.StartsWith("car_")) continue;
            if (name == "asphalt") roads.Add(bounds);
            else if (name == "pavement") { pavements.Add(bounds); pavementColor = data.materials[b.material].color; }
            else if (name.StartsWith("car_") && b.size.y > .7f && b.size.y < 1f && Mathf.Min(b.size.x, b.size.z) < 2.6f) cars.Add(bounds);
        }
        int RoadAt(Vector3 p)
        {
            for (int i = 0; i < roads.Count; i++)
                if (p.x > roads[i].min.x && p.x < roads[i].max.x && p.z > roads[i].min.z && p.z < roads[i].max.z) return i;
            return -1;
        }
        bool Near(Vector3 p) => Mathf.Abs(p.x) < 160f && Mathf.Abs(p.z) < 160f;
        bool UnderOther(Vector3 p, Bounds self)
        {
            foreach (Bounds o in pavements)
                if (o != self && p.x >= o.min.x && p.x <= o.max.x && p.z >= o.min.z && p.z <= o.max.z) return true;
            return false;
        }

        foreach (Bounds r in roads)
        {
            bool alongZ = r.size.z > r.size.x;
            float len = alongZ ? r.size.z : r.size.x, wide = alongZ ? r.size.x : r.size.z;
            if (wide > 8f || len < 40f) continue;
            Quaternion q = alongZ ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
            Vector3 mid = new Vector3(r.center.x, r.max.y, r.center.z);
            for (float d = -len * .5f + 4f; d < len * .5f - 4f; d += 9f)
            {
                Vector3 p = mid + q * new Vector3(0f, OfShadeLift, d);
                if (!Near(p)) continue;
                Part(officeStreet, OfPaint, p, q, new Vector3(.12f, .004f, 3f));
                if (Mathf.RoundToInt(d / 9f) % 5 == 0)
                    Part(officeStreet, Steel, mid + q * new Vector3(wide * .25f, OfShadeLift, d + 4.5f), q, new Vector3(.7f, .002f, .7f), PrimitiveType.Cylinder);
            }
        }

        // Parked cars: wheels, shade under the body and bay lines either side of each row
        var rows = new Dictionary<int, (float min, float max, float z, int road)>();
        foreach (Bounds car in cars)
        {
            Vector3 c = car.center;
            int road = RoadAt(c);
            if (road < 0 || !Near(c)) continue;
            float ground = roads[road].max.y;
            float gap = car.min.y - ground;
            if (gap < .05f || gap > .4f) continue;
            bool alongZ = car.size.z > car.size.x;
            Quaternion q = alongZ ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
            float half = (alongZ ? car.size.x : car.size.z) * .5f, length = alongZ ? car.size.z : car.size.x;
            Part(officeStreet, Ink, new Vector3(c.x, ground + OfShadeLift, c.z), q, new Vector3(half * 2f + .1f, .004f, length - .1f));
            float radius = Mathf.Max(.3f, gap + .12f);
            for (int sx = -1; sx <= 1; sx += 2) for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 w = new Vector3(c.x, ground + radius, c.z) + q * new Vector3(sx * (half - .08f), 0f, sz * length * .31f);
                Part(officeStreet, Ink, w, q * Quaternion.Euler(0f, 0f, 90f), new Vector3(radius * 2f, .11f, radius * 2f), PrimitiveType.Cylinder);
                Part(officeStreet, Steel, w + q * new Vector3(sx * .115f, 0f, 0f), q * Quaternion.Euler(0f, 0f, 90f), new Vector3(radius, .01f, radius), PrimitiveType.Cylinder);
            }
            if (!alongZ) continue;
            int key = Mathf.RoundToInt(c.z * 10f);
            rows[key] = rows.TryGetValue(key, out var row) ? (Mathf.Min(row.min, c.x), Mathf.Max(row.max, c.x), c.z, road) : (c.x, c.x, c.z, road);
        }
        foreach (var row in rows.Values)
        {
            Bounds lot = roads[row.road];
            for (float x = row.min - 1.4f; x <= row.max + 1.5f; x += 2.8f)
            {
                Vector3 p = new Vector3(x, lot.max.y + OfMarkLift, row.z);
                if (RoadAt(p + Vector3.forward * 2.6f) != row.road || RoadAt(p - Vector3.forward * 2.6f) != row.road) continue;
                Part(officeStreet, OfPaint, p, Quaternion.identity, new Vector3(.1f, .004f, 5f));
            }
        }

        // Pavement joints every 1.8 m near the building
        Color joint = OfDark(pavementColor, .8f);
        foreach (Bounds pv in pavements)
        {
            bool alongZ = pv.size.z > pv.size.x;
            float len = alongZ ? pv.size.z : pv.size.x, wide = alongZ ? pv.size.x : pv.size.z;
            if (wide > 6f) continue;
            Quaternion q = alongZ ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
            Vector3 mid = new Vector3(pv.center.x, pv.max.y + OfShadeLift, pv.center.z);
            for (float d = -len * .5f + 1.8f; d < len * .5f - .5f; d += 1.8f)
            {
                Vector3 p = mid + q * new Vector3(0f, 0f, d);
                if (!Near(p) || UnderOther(p, pv) || UnderOther(p + q * new Vector3(wide * .5f, 0f, 0f), pv) ||
                    UnderOther(p - q * new Vector3(wide * .5f, 0f, 0f), pv)) continue;
                Part(officeStreet, joint, p, q, new Vector3(wide - .04f, .004f, .03f));
            }
        }
    }

    // ---------------------------------------------------------------- plants

    private const float OfPlantCell = 160f, OfPlantNear = 110f;
    // The meshes and material copies made for the plants
    private readonly List<Object> ofPlantAssets = new();

    private static bool OfPlant(string name) => name == "leaves" || name == "leaves2" || name == "twig" ||
        name == "shrub" || name == "shrub2" || name == "conifer" || name == "reed";

    // The streets' long clipped hedges share their materials with the bushes
    private static bool OfHedge(Bounds box) => Mathf.Max(box.size.x, box.size.z) > 2.5f * Mathf.Min(box.size.x, box.size.z);

    private void OfficeTrees(OfficeMapData data)
    {
        var plants = new Dictionary<string, List<Bounds>>();
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.pitch != 0f) continue;
            string name = data.materials[b.material].name;
            if (!OfPlant(name)) continue;
            Bounds box = b.Bounds;
            if (!plants.TryGetValue("Office " + name, out var list)) plants["Office " + name] = list = new List<Bounds>();
            // A conifer's layers are its square boxes; the crossed ones only roughened their outline
            if (name == "conifer" && Mathf.Abs(box.size.x - box.size.z) > .01f) continue;
            // A bush is a few boxes round one middle
            int same = name.StartsWith("shrub") && !OfHedge(box) ? list.FindIndex(c => !OfHedge(c) && Mathf.Abs(c.center.x - box.center.x) < .5f && Mathf.Abs(c.center.z - box.center.z) < .5f) : -1;
            if (same >= 0)
            {
                Bounds whole = list[same];
                whole.Encapsulate(box);
                list[same] = whole;
            }
            else list.Add(box);
        }
        if (plants.Count == 0) return;

        // The merged box meshes (built at load, or the editor bake), one material each
        var looks = new Dictionary<string, MeshRenderer>();
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>())
        {
            Material m = r.sharedMaterial;
            if (r.sharedMaterials.Length != 1 || m == null) continue;
            string key = plants.ContainsKey(r.name) ? r.name : plants.ContainsKey(m.name) ? m.name : null;
            if (key == null) continue;
            if (!looks.ContainsKey(key)) looks[key] = r;
            r.enabled = false;
        }

        // Where the trees' crowns stand, to tell their trunks from the marina's masts
        var crowns = new Dictionary<Vector2Int, Bounds>();
        foreach (string leaves in new[] { "Office leaves", "Office leaves2" })
            if (plants.TryGetValue(leaves, out var list))
                foreach (Bounds crown in list)
                {
                    Vector2Int at = OfPlantSpot(crown.center);
                    if (!crowns.TryGetValue(at, out Bounds lower) || crown.min.y < lower.min.y) crowns[at] = crown;
                }

        foreach (var entry in plants)
        {
            if (!looks.TryGetValue(entry.Key, out MeshRenderer look)) continue;
            var cells = new Dictionary<Vector2Int, FoliageMesh>();
            foreach (Bounds box in entry.Value)
            {
                var cell = new Vector2Int(Mathf.FloorToInt(box.center.x / OfPlantCell), Mathf.FloorToInt(box.center.z / OfPlantCell));
                if (!cells.TryGetValue(cell, out var mesh)) cells[cell] = mesh = new FoliageMesh();
                AddPlant(mesh, entry.Key, box, crowns);
            }
            // The leaves' creases are in the vertex colours, which only a corner-shaded copy reads. They bend in the wind
            Material material = look.sharedMaterial;
            if (MapSurface.IsSurface(material)) ofPlantAssets.Add(material = MapSurface.Swaying(MapSurface.Shaded(material)));
            foreach (FoliageMesh cell in cells.Values)
            {
                Mesh mesh = cell.Build(entry.Key + " plants");
                ofPlantAssets.Add(mesh);
                var go = new GameObject(mesh.name) { layer = look.gameObject.layer };
                go.transform.SetParent(transform, true);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = look.shadowCastingMode;
                renderer.receiveShadows = look.receiveShadows;
            }
        }
    }

    private static Vector2Int OfPlantSpot(Vector3 p) => new Vector2Int(Mathf.RoundToInt(p.x * 10f), Mathf.RoundToInt(p.z * 10f));

    private static void AddPlant(FoliageMesh mesh, string kind, Bounds box, Dictionary<Vector2Int, Bounds> crowns)
    {
        Vector3 centre = box.center, size = box.size, foot = new Vector3(centre.x, box.min.y, centre.z);
        int seed = OfSeed(centre) + Mathf.RoundToInt(centre.y * 10f);
        bool near = centre.x * centre.x + centre.z * centre.z < OfPlantNear * OfPlantNear;
        switch (kind)
        {
            case "Office twig":
                if (crowns.TryGetValue(OfPlantSpot(centre), out Bounds crown))
                    mesh.Trunk(foot, size.y, size.x, near ? 3 : 0, crown.extents.x * .55f, seed);
                else mesh.Tube(foot, foot + Vector3.up * size.y, size.x * .55f, size.x * .45f, 7);
                break;
            case "Office conifer":
                mesh.Branches(foot, size.y, size.x * .575f, size.x < .65f, seed);
                break;
            case "Office reed":
                mesh.Tuft(foot, size.y * 1.4f, size.x * 1.1f, seed);
                break;
            case "Office leaves":
            case "Office leaves2":
                // The wide lower crown, or the smaller one on top of it
                mesh.Crown(centre, box.extents * 1.1f, !near ? 0 : size.x > 3f ? 6 : 4, seed);
                break;
            default:
                if (OfHedge(box)) mesh.Hedge(box, seed);
                // Its lower part is in the soil, so it stands wide on the ground
                else mesh.Crown(foot + Vector3.up * (size.y * .42f), new Vector3(size.x * .56f, size.y * .62f, size.z * .6f), 6, seed);
                break;
        }
    }
}
