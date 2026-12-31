using System.Collections.Generic;
using UnityEngine;

// Containment 09 environment detail (runs on every peer when the generated map is built, cosmetic only:
// no colliders, no lights and no emission, so collision, bots and the layout are unchanged and the
// emergency power and Blackout dimming darken it with the rooms it sits in):
//  - contact shading: two darker bands of the floor's own colour round walls, machines, cover and props
//  - floor wear: darker scuffs and lighter traffic patches on open floor
//  - walls: dark skirting along the room walls, low vent grilles, pipe runs with brackets and junction
//    boxes (with an area-coloured label) high on the taller walls; the boxes are handed to
//    ContainmentAtmosphere.SparkPoints for its emergency-power sparks
// Floor pieces lie on the generated floor slabs and skip anything flat on them (paint, accents, hazard
// strips, other slabs), so nothing shares a plane. One batch per area, one mesh per colour, hidden
// beyond the art pass's culling range like the district batches.
public sealed partial class MapArtPass
{
    // Heights over the floor's top: wear patches, outer and inner contact bands (12 mm apart, so they
    // hold apart in a WebGL depth buffer)
    private const float CdWear = .012f, CdOuter = .024f, CdInner = .036f, CdSheet = .01f;

    private struct CdSlab
    {
        public Bounds bounds;
        public int material;
    }

    private readonly List<CdSlab> cdSlabs = new();
    private readonly Dictionary<Vector2Int, List<int>> cdSlabCells = new();
    private readonly List<Vector4> cdPatches = new();
    private readonly Dictionary<string, StaticGeometry> cdAreas = new();
    private readonly Dictionary<string, Bounds> cdAreaBounds = new();
    private OfficeMapData cdData;
    private System.Random cdRandom;

    private List<(MeshRenderer light, string area)> BuildContainmentDetail(OfficeMapData data)
    {
        cdData = data;
        cdRandom = new System.Random(909);
        IndexContainmentFloors();
        ContainmentAtmosphere.SparkPoints.Clear();
        foreach (var b in data.boxes)
        {
            if (!CdSolid(b)) continue;
            CdContactShading(b);
            string name = data.materials[b.material].name;
            if (name.EndsWith("_wall") && b.size.y >= 2.5f) CdWallDetail(b);
        }
        CdFloorWear();
        foreach (var area in cdAreas)
        {
            area.Value.Flush(this, "Containment detail " + area.Key);
        }
        List<(MeshRenderer light, string area)> lampLight = ContainmentLampLight();
        cdSlabs.Clear(); cdSlabCells.Clear(); cdPatches.Clear(); cdData = null;
        return lampLight;
    }

    private void ReleaseContainmentDetail()
    {
        foreach (var batch in cdAreas.Values) batch.Release();
        cdAreas.Clear();
        ReleaseContainmentLight();
    }

    private void CullContainmentDetail(Vector3 eye, float range)
    {
        foreach (var area in cdAreas)
        {
            if (!cdAreaBounds.TryGetValue(area.Key, out Bounds b)) continue;
            float dx = Mathf.Max(0f, Mathf.Abs(eye.x - b.center.x) - b.extents.x);
            float dz = Mathf.Max(0f, Mathf.Abs(eye.z - b.center.z) - b.extents.z);
            area.Value.SetVisible(dx * dx + dz * dz < range * range);
        }
    }

    // ---------------------------------------------------------------- lookups

    private static Color CdDim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);
    private float CdRange(float a, float b) => a + (float)cdRandom.NextDouble() * (b - a);
    private static Vector2Int CdCell(float x, float z) => new Vector2Int(Mathf.FloorToInt(x / 8f), Mathf.FloorToInt(z / 8f));

    private bool CdFloorMaterial(int material)
    {
        if (material < 0) return false;
        string n = cdData.materials[material].name;
        return n.EndsWith("_floor") || n == "floor" || n == "floor_panel" || n == "walkway";
    }

    private bool CdSolid(OfficeMapData.Box b) =>
        b.material >= 0 && !b.glass && !b.far && b.pitch == 0f
        && cdData.materials[b.material].kind == OfficeMapData.MaterialKind.Opaque;

    // The area a point lies in (its zone's name), and the batch for it
    private StaticGeometry CdAreaBatch(Vector3 p)
    {
        string area = "outside";
        foreach (var zone in cdData.zones)
        {
            Bounds z = zone.bounds;
            if (p.x >= z.min.x && p.x <= z.max.x && p.z >= z.min.z && p.z <= z.max.z) { area = zone.name; break; }
        }
        if (!cdAreas.TryGetValue(area, out StaticGeometry batch))
        {
            cdAreas[area] = batch = new StaticGeometry();
            Bounds all = default; bool any = false;
            foreach (var zone in cdData.zones)
            {
                if (zone.name != area) continue;
                if (!any) { all = zone.bounds; any = true; } else all.Encapsulate(zone.bounds);
            }
            if (any) cdAreaBounds[area] = all;
        }
        return batch;
    }

    private Color CdAreaAccent(Vector3 p)
    {
        foreach (var zone in cdData.zones)
        {
            Bounds z = zone.bounds;
            if (p.x < z.min.x || p.x > z.max.x || p.z < z.min.z || p.z > z.max.z) continue;
            foreach (var m in cdData.materials) if (m.name == zone.name + "_accent") return m.color;
        }
        return Ochre;
    }

    // Flat, unturned floor slabs (the rooms' floor overlays, tunnel and balcony floors)
    private void IndexContainmentFloors()
    {
        foreach (var b in cdData.boxes)
        {
            if (b.glass || b.far || b.pitch != 0f || !CdFloorMaterial(b.material) || b.size.y > 1.2f) continue;
            if (Mathf.Abs(Mathf.DeltaAngle(b.yaw, Mathf.Round(b.yaw / 90f) * 90f)) > .5f) continue;
            Bounds bounds = b.Bounds;
            int index = cdSlabs.Count;
            cdSlabs.Add(new CdSlab { bounds = bounds, material = b.material });
            Vector2Int lo = CdCell(bounds.min.x, bounds.min.z), hi = CdCell(bounds.max.x, bounds.max.z);
            for (int x = lo.x; x <= hi.x; x++)
                for (int z = lo.y; z <= hi.y; z++)
                {
                    var key = new Vector2Int(x, z);
                    if (!cdSlabCells.TryGetValue(key, out List<int> list)) cdSlabCells[key] = list = new List<int>();
                    list.Add(index);
                }
        }
    }

    // The highest floor slab under a point whose top is near the given height, or -1
    private int CdFloorAt(float x, float z, float y)
    {
        int best = -1; float top = float.MinValue;
        if (!cdSlabCells.TryGetValue(CdCell(x, z), out List<int> list)) return -1;
        foreach (int i in list)
        {
            Bounds b = cdSlabs[i].bounds;
            if (x <= b.min.x + .01f || x >= b.max.x - .01f || z <= b.min.z + .01f || z >= b.max.z - .01f) continue;
            if (b.max.y > y + .07f || b.max.y < y - .07f || b.max.y <= top) continue;
            best = i; top = b.max.y;
        }
        return best;
    }

    // A flat rectangle (half sizes along q's x and z) lies on one floor material at one height, and no
    // paint, accent, hazard strip or other slab lies flat on the floor under it
    private bool CdFloorClear(Vector3 c, Quaternion q, float hx, float hz, float y, out int slab)
    {
        slab = CdFloorAt(c.x, c.z, y);
        if (slab < 0) return false;
        CdSlab s = cdSlabs[slab];
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
            {
                Vector3 p = c + q * new Vector3(i * hx, 0f, j * hz);
                int other = CdFloorAt(p.x, p.z, y);
                if (other < 0 || cdSlabs[other].material != s.material || Mathf.Abs(cdSlabs[other].bounds.max.y - s.bounds.max.y) > .001f) return false;
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
        float top = s.bounds.max.y;
        var lo = Key(new Vector3(minX, 0f, minZ)); var hi = Key(new Vector3(maxX, 0f, maxZ));
        for (int x = lo.x; x <= hi.x; x++)
            for (int z = lo.y; z <= hi.y; z++)
            {
                if (!occupied.TryGetValue(new Vector2Int(x, z), out var boxes)) continue;
                foreach (var b in boxes)
                {
                    Bounds bb = b.Bounds;
                    if (bb.max.x <= minX || bb.min.x >= maxX || bb.max.z <= minZ || bb.min.z >= maxZ) continue;
                    if (bb.max.y < top - .001f || bb.max.y > top + .1f || bb.min.y < top - .3f) continue;
                    if (CdFloorMaterial(b.material) && bb.max.y <= top + .001f) continue;
                    return false;
                }
            }
        return true;
    }

    private bool CdPatchSpace(Vector3 c, float half)
    {
        foreach (Vector4 a in cdPatches)
            if (Mathf.Abs(c.x - a.x) < a.z + half && Mathf.Abs(c.z - a.y) < a.z + half) return false;
        cdPatches.Add(new Vector4(c.x, c.z, half, 0f));
        return true;
    }

    // ---------------------------------------------------------------- contact shading

    private void CdContactShading(OfficeMapData.Box b)
    {
        if (CdFloorMaterial(b.material) || b.size.y < .3f || Mathf.Min(b.size.x, b.size.z) < .12f) return;
        float bottom = b.center.y - b.size.y * .5f;
        // Most boxes (wall panels, fittings, upper parts) don't stand on a floor: skip them cheaply
        Vector3 e = b.Bounds.extents;
        if (CdFloorAt(b.center.x + e.x + .3f, b.center.z, bottom) < 0 && CdFloorAt(b.center.x - e.x - .3f, b.center.z, bottom) < 0
            && CdFloorAt(b.center.x, b.center.z + e.z + .3f, bottom) < 0 && CdFloorAt(b.center.x, b.center.z - e.z - .3f, bottom) < 0) return;
        for (int side = 0; side < 4; side++)
        {
            if (!Face(b, side, out Vector3 face, out Quaternion q, out float w)) continue;
            int segments = Mathf.Max(1, Mathf.RoundToInt(w / 1.2f));
            float seg = w / segments;
            for (int i = 0; i < segments; i++)
            {
                // The end pieces reach round the corner, so neighbouring faces' bands meet
                float from = -w * .5f + seg * i, to = from + seg;
                bool start = i == 0, end = i == segments - 1;
                CdShadeBand(face, q, from, to, start, end, bottom, .7f, .84f, CdOuter);
                CdShadeBand(face, q, from, to, start, end, bottom, .26f, .68f, CdInner);
            }
        }
    }

    // An end piece first tries to reach round the corner, then to stop at it, then to stop short of
    // whatever stands at the corner (a wall meeting this one)
    private void CdShadeBand(Vector3 face, Quaternion q, float from, float to, bool start, bool end, float bottom, float depth, float k, float layer)
    {
        float[] reach = { depth, 0f, -depth };
        for (int a = start ? 0 : 1; a < (start ? 3 : 2); a++)
            for (int b = end ? 0 : 1; b < (end ? 3 : 2); b++)
            {
                float lo = from - (start ? reach[a] : 0f), hi = to + (end ? reach[b] : 0f);
                if (hi - lo < .3f) continue;
                Vector3 c = face + q * new Vector3((lo + hi) * .5f, 0f, depth * .5f);
                if (!CdFloorClear(c, q, (hi - lo) * .5f, depth * .5f, bottom, out int slab)) continue;
                c.y = cdSlabs[slab].bounds.max.y + layer - CdSheet * .5f;
                Part(CdAreaBatch(c), CdDim(cdData.materials[cdSlabs[slab].material].color, k), c, q, new Vector3(hi - lo, CdSheet, depth));
                return;
            }
    }

    // ---------------------------------------------------------------- floor wear

    private void CdFloorWear()
    {
        for (int s = 0; s < cdSlabs.Count; s++)
        {
            Bounds b = cdSlabs[s].bounds;
            if (b.size.x < 3f || b.size.z < 3f) continue;
            Color floor = cdData.materials[cdSlabs[s].material].color;
            int count = Mathf.Min(24, Mathf.RoundToInt(b.size.x * b.size.z / 28f));
            for (int n = 0; n < count; n++)
            {
                bool scuff = cdRandom.NextDouble() < .55;
                float hx = scuff ? CdRange(.25f, .7f) : CdRange(.6f, 1.3f), hz = scuff ? CdRange(.12f, .3f) : CdRange(.5f, 1.1f);
                Quaternion q = Quaternion.Euler(0f, scuff ? CdRange(0f, 180f) : (cdRandom.Next(2) * 90f), 0f);
                var c = new Vector3(CdRange(b.min.x + 1f, b.max.x - 1f), b.max.y, CdRange(b.min.z + 1f, b.max.z - 1f));
                if (CdFloorAt(c.x, c.z, b.max.y) != s || !CdFloorClear(c, q, hx, hz, b.max.y, out _) || !CdPatchSpace(c, Mathf.Max(hx, hz))) continue;
                c.y = b.max.y + CdWear - CdSheet * .5f;
                Part(CdAreaBatch(c), scuff ? CdDim(floor, .8f) : CdDim(floor, 1.09f), c, q, new Vector3(hx * 2f, CdSheet, hz * 2f));
            }
        }
    }

    // ---------------------------------------------------------------- walls

    // Whether the space in front of a wall face is free of anything else (out to depth)
    private bool CdWallClear(Vector3 face, Quaternion q, float x, float y, float w, float h, float depth)
    {
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
                if (Covered(face + q * new Vector3(x + i * w * .45f, y + j * h * .45f, .012f))
                    || Covered(face + q * new Vector3(x + i * w * .45f, y + j * h * .45f, depth))) return false;
        return true;
    }

    private void CdWallDetail(OfficeMapData.Box b)
    {
        Color wall = cdData.materials[b.material].color;
        float bottom = b.center.y - b.size.y * .5f;
        int first = b.size.x >= b.size.z ? 0 : 1;
        for (int side = first; side < 4; side += 2)
        {
            if (!Face(b, side, out Vector3 face, out Quaternion q, out float w) || w < 1f) continue;
            // Only the room side: a floor slab at the wall's foot in front of it
            Vector3 front = face + q * new Vector3(0f, 0f, .6f);
            int slab = CdFloorAt(front.x, front.z, bottom);
            if (slab < 0) continue;
            float floorTop = cdSlabs[slab].bounds.max.y;
            float lift = floorTop - b.center.y;
            int segments = Mathf.Max(1, Mathf.RoundToInt(w / 2f));
            float seg = w / segments;
            int seed = Mathf.Abs(Mathf.RoundToInt(face.x * 31f + face.z * 17f));
            float pipeY = lift + Mathf.Min(b.size.y - 1.1f, 4.3f);
            for (int i = 0; i < segments; i++)
            {
                float x = -w * .5f + seg * (i + .5f);
                Vector3 at = face + q * new Vector3(x, 0f, 0f);
                StaticGeometry batch = CdAreaBatch(at + q * Vector3.forward * .5f);

                // Skirting: a dark plinth, sunk 5 mm into the floor so it never floats
                if (CdWallClear(face, q, x, lift + .08f, seg * .9f, .1f, .05f))
                    Panel(batch, CdDim(wall, .5f), face, q, x, lift + .065f, .0125f, seg + .002f, .14f, .025f);

                // A vent grille near the floor every few metres
                if ((seed + i) % 4 == 1 && seg > 1.2f && CdWallClear(face, q, x, lift + .45f, .8f, .4f, .08f))
                {
                    Panel(batch, CdDim(wall, .42f), face, q, x, lift + .45f, .012f, .74f, .36f, .024f);
                    for (int r = 0; r < 4; r++) Panel(batch, Deep, face, q, x, lift + .32f + r * .085f, .026f, .64f, .035f, .012f);
                }

                // Pipes, brackets and junction boxes high on the walls that leave room for them
                if (b.size.y < 4.5f || !CdWallClear(face, q, x, pipeY, seg, .6f, .5f)) continue;
                Quaternion along = q * Quaternion.Euler(0f, 0f, 90f);
                Part(batch, Steel, face + q * new Vector3(x, pipeY + .1f, .17f), along, new Vector3(.16f, seg * .5f, .16f), PrimitiveType.Cylinder);
                Part(batch, Deep, face + q * new Vector3(x, pipeY - .14f, .13f), along, new Vector3(.1f, seg * .5f, .1f), PrimitiveType.Cylinder);
                Panel(batch, Ink, face, q, x - seg * .5f + .12f, pipeY, .14f, .06f, .5f, .28f);
                if ((seed + i) % 3 == 0)
                {
                    Panel(batch, Mist, face, q, x + seg * .2f, pipeY - .58f, .07f, .38f, .46f, .14f);
                    Panel(batch, Steel, face, q, x + seg * .2f, pipeY - .58f, .142f, .3f, .38f, .006f);
                    Panel(batch, CdAreaAccent(at), face, q, x + seg * .2f, pipeY - .45f, .15f, .24f, .06f, .006f);
                    Part(batch, Deep, face + q * new Vector3(x + seg * .2f, pipeY - .29f, .07f), q, new Vector3(.05f, .12f, .05f), PrimitiveType.Cylinder);
                    // Faulty boxes spark on emergency power (ContainmentAtmosphere)
                    ContainmentAtmosphere.SparkPoints.Add((transform.TransformPoint(face + q * new Vector3(x + seg * .2f, pipeY - .78f, .16f)), transform.TransformDirection(q * Vector3.forward)));
                }
            }
        }
    }
}
