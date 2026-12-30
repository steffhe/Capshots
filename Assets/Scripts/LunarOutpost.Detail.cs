using System.Collections.Generic;
using UnityEngine;

// Lunar Outpost environment detail (runs on every peer at scene load, cosmetic only: no colliders and
// no real lights, so collision, bots, spawns and the layout are unchanged). Reads the generated arena
// (Resources/Maps/Prototype.txt) to place it:
//  - floor: deck plates in slightly different tones on the 2 m tile grid, regolith dust drifts along
//    the outer walls, in front of the airlocks and through the lane wall gaps, scuffs, contact shading
//    (darker bands of the floor's own colour) round everything standing on it, service hatches, drain
//    grates and hazard "keep clear" outlines round the machinery
//  - cover: corner guards, base grime and stencil plates on crates, coping and base grime on low
//    walls, the tower and the team decks, amber nosings on every stair step
//  - outer walls: top coping, pipe runs with brackets and flanges, risers with valve wheels, wall
//    lamps and vent grilles on the east and west walls
//  - outside: radiator arrays, floodlight masts and a power line from the solar fields to the habitats
// Flat pieces are stacked 12 mm apart and clear of the existing lane and apron paint (18 mm), so
// nothing shares a plane in a WebGL depth buffer. Random detail is laid out in the south half and
// turned 180 degrees for the north, like the arena.
public sealed partial class LunarOutpost
{
    private const float F1 = .03f, F2 = .042f, F3 = .054f, F4 = .066f, F5 = .078f, F6 = .09f, F7 = .102f;
    // The outer walls' inner faces
    private const float Inner = 40f;

    private static readonly Color Dust = new Color(0.53f, 0.535f, 0.545f);
    private static readonly Color StepEdge = new Color(0.78f, 0.62f, 0.30f);
    private static readonly Color Valve = new Color(0.70f, 0.28f, 0.24f);

    private readonly List<(Bounds bounds, string material)> solids = new();
    private readonly List<(Bounds bounds, string material)> standing = new();
    private readonly List<Vector4> keepClear = new();
    private readonly Dictionary<string, Color> arenaColors = new();
    private System.Random detailRandom;
    private Color floorTone;

    private float DetailRand(float a, float b) => a + (float)detailRandom.NextDouble() * (b - a);
    private static Color Tone(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

    private void BuildArenaDetail()
    {
        TextAsset layout = Resources.Load<TextAsset>("Maps/Prototype");
        if (layout == null) return;
        OfficeMapData data = OfficeMapData.Parse(layout.text);
        foreach (OfficeMapData.MaterialDef m in data.materials) arenaColors[m.name] = m.color;
        if (!arenaColors.TryGetValue("floor", out floorTone)) return;
        // The tile texture darkens the material a little
        floorTone = Tone(floorTone, .96f);
        foreach (OfficeMapData.Box box in data.boxes)
        {
            if (box.material < 0 || !box.collider) continue;
            string material = data.materials[box.material].name;
            if (material == "floor") continue;
            Bounds b = box.Bounds;
            solids.Add((b, material));
            if (b.min.y < .05f) standing.Add((b, material));
        }
        // The lane lines and apron marks LunarOutpost paints, the capture points and Cap Heist bases
        foreach (int s in new[] { -1, 1 })
        {
            keepClear.Add(new Vector4(s * 15.6f, 0f, .3f, 28.2f));
            foreach (int t in new[] { -1, 1 }) keepClear.Add(new Vector4(s * 25f, t * 31f, 9f, .25f));
            keepClear.Add(new Vector4(0f, s * 22.5f, 2.6f, 2.6f));
        }
        foreach (OfficeMapData.CapturePoint p in data.capturePoints)
            keepClear.Add(new Vector4(p.position.x, p.position.z, p.radius + .4f, p.radius + .4f));

        detailRandom = new System.Random(4113);
        FloorPlates();
        RegolithDust();
        ContactShading();
        HatchesAndGrates();
        MachineOutlines();
        Flush("Arena floor detail");
        floorDetail.Flush(this, "Arena floor", true);
        CoverDetail();
        StairNosings();
        OuterWallSystems();
        Flush("Arena structure detail");
    }

    // ---------------------------------------------------------------- helpers

    private readonly StaticGeometry floorDetail = new();

    // A flat piece on the floor at the given layer
    private void Flat(float x, float z, float w, float d, float top, Color color, float yaw = 0f)
        => floorDetail.AddFlat(0f, new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f), w, d, color, top);

    private bool Kept(float x, float z, float hx, float hz)
    {
        foreach (Vector4 k in keepClear)
            if (Mathf.Abs(x - k.x) < k.z + hx && Mathf.Abs(z - k.y) < k.w + hz) return true;
        return false;
    }

    private bool Blocked(float x, float z, float hx, float hz, float margin)
    {
        if (Mathf.Abs(x) + hx > Inner - margin || Mathf.Abs(z) + hz > Inner - margin) return true;
        foreach (var (b, _) in standing)
            if (x + hx > b.min.x - margin && x - hx < b.max.x + margin && z + hz > b.min.z - margin && z - hz < b.max.z + margin)
                return true;
        return false;
    }

    // ---------------------------------------------------------------- floor

    private void FloorPlates()
    {
        // A few deck plates replaced over the years: whole 2 m tiles a shade lighter or darker, inset
        // so the tile joints still show. Partly under cover is fine; never over paint or objectives.
        float[] tones = { .9f, .95f, 1.07f };
        for (int i = -20; i < 20; i++)
            for (int j = -20; j < 0; j++)
            {
                if (detailRandom.NextDouble() > .13) continue;
                Color tone = Tone(floorTone, tones[detailRandom.Next(tones.Length)]);
                foreach (int s in new[] { -1, 1 })
                {
                    float x = s * (i * 2f + 1f), z = s * (j * 2f + 1f);
                    if (Kept(x, z, .95f, .95f) || Mathf.Abs(x) > 39f || Mathf.Abs(z) > 39f) continue;
                    Flat(x, z, 1.86f, 1.86f, F1, tone);
                }
            }
    }

    private void RegolithDust()
    {
        // Drifts along the outer walls, deeper in the corners
        foreach (int s in new[] { -1, 1 })
            for (float t = -39.5f; t < 39.5f;)
            {
                float length = DetailRand(1.5f, 4.5f), c = Mathf.Min(t + length * .5f, 39.4f);
                float depth = DetailRand(.35f, 1.1f) + Mathf.Max(0f, Mathf.Abs(c) - 33f) * .15f;
                foreach (int m in new[] { -1, 1 })
                {
                    // East and west walls, then north and south (mirrored)
                    float x = m * s * (Inner - depth * .5f), z = m * c;
                    if (!Kept(x, z, depth * .5f, length * .5f)) Flat(x, z, depth, length, F2, Dust);
                    x = m * c; z = m * s * (Inner - depth * .5f);
                    if (!Kept(x, z, length * .5f, depth * .5f)) Flat(x, z, length, depth, F2, Dust);
                }
                t += length * DetailRand(.7f, 1.05f);
            }
        // Tracked in at the cargo airlocks (LunarOutpost.BuildArena: x = +/-21, +/-31.5 on the end walls)
        foreach (int s in new[] { -1, 1 })
            foreach (float ax in new[] { -31.5f, -21f, 21f, 31.5f })
            {
                Flat(ax, s * (Inner - 1f), 3.2f, 2f, F2, Dust);
                Flat(ax + DetailRand(-.4f, .4f), s * (Inner - 2.6f), 2.2f, 1.4f, F2, Dust, DetailRand(-8f, 8f));
            }
        // Scuffs where traffic crosses: the lane wall gaps, then scattered over the open floor
        var spots = new List<Vector2>();
        foreach (int s in new[] { -1, 1 }) spots.Add(new Vector2(s * 14f, -8.5f));
        for (int i = 0; i < 26; i++) spots.Add(new Vector2(DetailRand(-38f, 38f), DetailRand(-38f, -1f)));
        foreach (Vector2 spot in spots)
        {
            int blobs = detailRandom.Next(2, 5);
            for (int k = 0; k < blobs; k++)
            {
                float x = spot.x + DetailRand(-1f, 1f), z = spot.y + DetailRand(-1f, 1f);
                float w = DetailRand(.5f, 1.6f), d = DetailRand(.3f, .9f), yaw = DetailRand(0f, 180f), r = Mathf.Max(w, d) * .5f;
                if (Blocked(x, z, r, r, .1f) || Kept(x, z, r, r) || Blocked(-x, -z, r, r, .1f) || Kept(-x, -z, r, r)) continue;
                Flat(x, z, w, d, F2, Dust, yaw);
                Flat(-x, -z, w, d, F2, Dust, yaw + 180f);
            }
        }
    }

    // Darker bands of the floor's own colour round everything standing on it, wider for taller things
    private void ContactShading()
    {
        Color outer = Tone(floorTone, .8f), inner = Tone(floorTone, .66f);
        foreach ((Bounds b, string material) in standing)
        {
            float h = b.size.y;
            if (h < .45f) continue;
            bool outerWall = material == "edge";
            float w = outerWall ? .3f : Mathf.Clamp(.22f + h * .07f, .28f, .6f);
            if (!outerWall) Band(b, w, F3, outer);
            Band(b, w * .45f, F4, inner);
        }
    }

    private void Band(Bounds b, float w, float top, Color color)
    {
        float cx = b.center.x, cz = b.center.z, sx = b.size.x, sz = b.size.z;
        Strip(cx, b.max.z + w * .5f, sx + 2f * w, w, top, color);
        Strip(cx, b.min.z - w * .5f, sx + 2f * w, w, top, color);
        Strip(b.max.x + w * .5f, cz, w, sz, top, color);
        Strip(b.min.x - w * .5f, cz, w, sz, top, color);
    }

    // A floor strip, cut back to the inside of the outer walls
    private void Strip(float x, float z, float w, float d, float top, Color color)
    {
        float x0 = Mathf.Max(x - w * .5f, -Inner), x1 = Mathf.Min(x + w * .5f, Inner);
        float z0 = Mathf.Max(z - d * .5f, -Inner), z1 = Mathf.Min(z + d * .5f, Inner);
        if (x1 - x0 < .05f || z1 - z0 < .05f) return;
        Flat((x0 + x1) * .5f, (z0 + z1) * .5f, x1 - x0, z1 - z0, top, color);
    }

    private void HatchesAndGrates()
    {
        // On tile centres, clear of cover, paint and objectives, at least 7 m apart; mirrored
        var placed = new List<Vector2>();
        int hatches = 0, grates = 0;
        for (int attempt = 0; attempt < 400 && (hatches < 7 || grates < 6); attempt++)
        {
            float x = detailRandom.Next(-19, 19) * 2f + 1f, z = detailRandom.Next(-19, -1) * 2f + 1f;
            bool hatch = hatches < 7 && (grates >= 6 || detailRandom.NextDouble() < .55);
            bool along = detailRandom.NextDouble() < .5;
            float hx = hatch ? .8f : along ? .9f : .4f, hz = hatch ? .8f : along ? .4f : .9f;
            if (Blocked(x, z, hx, hz, 1f) || Kept(x, z, hx, hz) || Kept(-x, -z, hx, hz)) continue;
            bool near = false;
            foreach (Vector2 p in placed) near |= (p - new Vector2(x, z)).sqrMagnitude < 49f;
            if (near) continue;
            placed.Add(new Vector2(x, z));
            foreach (int s in new[] { -1, 1 })
            {
                if (hatch) Hatch(s * x, s * z);
                else Grate(s * x, s * z, along);
            }
            if (hatch) hatches++; else grates++;
        }
    }

    private void Hatch(float x, float z)
    {
        Flat(x, z, 1.5f, 1.5f, F5, Ink);
        Flat(x, z, 1.3f, 1.3f, F6, Frame);
        Flat(x, z - .35f, .34f, .09f, F7, Ink);
        Flat(x - .3f, z + .3f, .22f, .22f, F7, Hazard);
        foreach (int a in new[] { -1, 1 })
            foreach (int c in new[] { -1, 1 })
                Flat(x + a * .56f, z + c * .56f, .07f, .07f, F7, Hull);
    }

    private void Grate(float x, float z, bool along)
    {
        float l = 1.8f, w = .8f;
        if (along) Flat(x, z, l, w, F5, Ink); else Flat(x, z, w, l, F5, Ink);
        for (float t = -.75f; t <= .751f; t += .15f)
        {
            if (along) Flat(x + t, z, .06f, w - .14f, F6, Frame);
            else Flat(x, z + t, w - .14f, .06f, F6, Frame);
        }
    }

    // Dashed amber "keep clear" lines round the machinery
    private void MachineOutlines()
    {
        Color line = Tone(Hazard, .85f);
        foreach ((Bounds b, string material) in standing)
        {
            if (material != "machine") continue;
            float o = .75f, x0 = b.min.x - o, x1 = b.max.x + o, z0 = b.min.z - o, z1 = b.max.z + o;
            Dashes(new Vector2(x0, z0), new Vector2(x1, z0), line);
            Dashes(new Vector2(x0, z1), new Vector2(x1, z1), line);
            Dashes(new Vector2(x0, z0), new Vector2(x0, z1), line);
            Dashes(new Vector2(x1, z0), new Vector2(x1, z1), line);
        }
    }

    private void Dashes(Vector2 a, Vector2 b, Color color)
    {
        Vector2 d = b - a;
        float length = d.magnitude;
        bool alongX = Mathf.Abs(d.x) > Mathf.Abs(d.y);
        for (float t = 0f; t < length; t += .7f)
        {
            float dash = Mathf.Min(.42f, length - t);
            Vector2 c = a + d / length * (t + dash * .5f);
            float hx = alongX ? dash * .5f : .05f, hz = alongX ? .05f : dash * .5f;
            if (Mathf.Abs(c.x) + hx > Inner - .05f || Mathf.Abs(c.y) + hz > Inner - .05f) continue;
            if (Blocked(c.x, c.y, hx, hz, .02f)) continue;
            Flat(c.x, c.y, hx * 2f, hz * 2f, F5, color);
        }
    }

    // ---------------------------------------------------------------- cover

    private void CoverDetail()
    {
        foreach ((Bounds b, string material) in solids)
        {
            if (!arenaColors.TryGetValue(material, out Color own)) continue;
            float h = b.size.y;
            bool onFloor = b.min.y < .05f;
            if (material == "crate" && b.size.x >= .7f && b.size.z >= .7f)
            {
                // Corner guards over the chamfered edges, a stencil plate on the long faces
                foreach (int a in new[] { -1, 1 })
                    foreach (int c in new[] { -1, 1 })
                        Box(new Vector3(a < 0 ? b.min.x : b.max.x, b.center.y, c < 0 ? b.min.z : b.max.z), new Vector3(.09f, h + .01f, .09f), Frame);
                if (onFloor) FaceBand(b, 0f, Mathf.Min(.2f, h * .25f), Tone(own, .72f));
                bool longX = b.size.x >= b.size.z;
                float plateW = Mathf.Min(.6f, (longX ? b.size.x : b.size.z) * .35f), plateY = b.max.y - Mathf.Min(.28f, h * .3f);
                foreach (int s in new[] { -1, 1 })
                {
                    Vector3 p = longX ? new Vector3(b.center.x, plateY, s < 0 ? b.min.z - .006f : b.max.z + .006f)
                                      : new Vector3(s < 0 ? b.min.x - .006f : b.max.x + .006f, plateY, b.center.z);
                    Box(p, longX ? new Vector3(plateW, .16f, .012f) : new Vector3(.012f, .16f, plateW), Ink);
                }
            }
            else if (material == "wall" || material == "centre" || material == "red" || material == "blue")
            {
                // The lane walls already carry LunarOutpost's base trim
                bool laneWall = material == "wall" && Mathf.Abs(Mathf.Abs(b.center.x) - 14f) < .01f;
                bool step = Mathf.Min(b.size.x, b.size.z) <= .5f && onFloor;
                if (onFloor && h >= .9f && !laneWall && !step) FaceBand(b, 0f, Mathf.Min(.22f, h * .2f), Tone(own, .74f));
                // Coping on low walls and parapets (thin, raised boxes)
                if ((material == "wall" && !laneWall) || (material != "wall" && !onFloor && Mathf.Min(b.size.x, b.size.z) <= .5f))
                    Box(new Vector3(b.center.x, b.max.y + .02f, b.center.z), new Vector3(b.size.x + .05f, .04f, b.size.z + .05f), Frame);
            }
        }
    }

    // A band round the four faces of a box, 12 mm proud, from y0 up for height h
    private void FaceBand(Bounds b, float y0, float h, Color color)
    {
        float y = b.min.y + y0 + h * .5f;
        Box(new Vector3(b.center.x, y, b.min.z - .006f), new Vector3(b.size.x, h, .012f), color);
        Box(new Vector3(b.center.x, y, b.max.z + .006f), new Vector3(b.size.x, h, .012f), color);
        Box(new Vector3(b.min.x - .006f, y, b.center.z), new Vector3(.012f, h, b.size.z), color);
        Box(new Vector3(b.max.x + .006f, y, b.center.z), new Vector3(.012f, h, b.size.z), color);
    }

    // An amber nosing on the outer edge of every stair step (steps: thin boxes in a run of rising heights)
    private void StairNosings()
    {
        var steps = new List<Bounds>();
        foreach (var (b, _) in standing)
        {
            float shortSide = Mathf.Min(b.size.x, b.size.z), longSide = Mathf.Max(b.size.x, b.size.z);
            if (shortSide <= .51f && longSide >= 2.5f && b.size.y <= 3.45f) steps.Add(b);
        }
        foreach (Bounds s in steps)
        {
            bool runX = s.size.x < s.size.z;
            float depth = runX ? s.size.x : s.size.z;
            int down = 0;
            foreach (Bounds n in steps)
            {
                if (n == s) continue;
                float along = runX ? n.center.x - s.center.x : n.center.z - s.center.z;
                float across = runX ? n.center.z - s.center.z : n.center.x - s.center.x;
                if (Mathf.Abs(across) > .02f || Mathf.Abs(Mathf.Abs(along) - depth) > .03f) continue;
                down = (n.size.y < s.size.y ? 1 : -1) * (along > 0f ? 1 : -1);
                break;
            }
            if (down == 0) continue;
            float edge = down * (depth * .5f - .045f);
            Vector3 p = s.center + (runX ? new Vector3(edge, 0f, 0f) : new Vector3(0f, 0f, edge));
            p.y = s.max.y + .006f;
            Box(p, runX ? new Vector3(.07f, .012f, s.size.z - .12f) : new Vector3(s.size.x - .12f, .012f, .07f), StepEdge);
        }
    }

    // ---------------------------------------------------------------- outer walls

    private bool WallClear(int side, float z, float half, float reach)
    {
        foreach (var (b, _) in solids)
        {
            if (Mathf.Abs(b.center.x) > 39.9f && b.size.x <= 1.01f) continue;
            if (side * b.max.x < Inner - reach && side * b.min.x < Inner - reach) continue;
            if (b.max.z > z - half && b.min.z < z + half && b.min.y < 4.3f) return false;
        }
        return true;
    }

    private void OuterWallSystems()
    {
        foreach (int s in new[] { -1, 1 })
        {
            // Coping under the top edge of every outer wall (the cladding band ends at 5.79 m)
            Box(new Vector3(s * (Inner - .015f), 5.92f, 0f), new Vector3(.03f, .14f, 79.9f), Frame);
            Box(new Vector3(0f, 5.92f, s * (Inner - .015f)), new Vector3(79.9f, .14f, .03f), Frame);

            // East and west walls: two pipe runs with brackets and flanges, above head height
            float wall = s * Inner;
            for (float z = -38f; z < 38f; z += 12.6f)
            {
                float zc = z + 6.3f;
                Cylinder(new Vector3(wall - s * .16f, 4.55f, zc), new Vector3(.2f, 6.25f, .2f), Hull, Quaternion.Euler(90f, 0f, 0f));
                Cylinder(new Vector3(wall - s * .12f, 4.88f, zc), new Vector3(.12f, 6.25f, .12f), Frame, Quaternion.Euler(90f, 0f, 0f));
                Cylinder(new Vector3(wall - s * .16f, 4.55f, z + 12.55f), new Vector3(.27f, .05f, .27f), Frame, Quaternion.Euler(90f, 0f, 0f));
                for (float bz = z + 1.6f; bz < z + 12.6f; bz += 3.15f)
                    Box(new Vector3(wall - s * .13f, 4.72f, bz), new Vector3(.26f, .62f, .07f), Ink);
            }
            // Risers down to the floor with a valve wheel, where nothing stands against the wall
            foreach (float z in new[] { -33f, -26f, -12f, 0f, 12f, 26f, 33f })
            {
                float zr = s * z;
                if (!WallClear(s, zr, .6f, 1.2f)) continue;
                Cylinder(new Vector3(wall - s * .16f, 2.38f, zr), new Vector3(.16f, 2.17f, .16f), Hull, Quaternion.identity);
                Cylinder(new Vector3(wall - s * .16f, .12f, zr), new Vector3(.3f, .12f, .3f), Frame, Quaternion.identity);
                Cylinder(new Vector3(wall - s * .34f, 1.35f, zr), new Vector3(.38f, .02f, .38f), Valve, Quaternion.Euler(0f, 0f, 90f));
                Box(new Vector3(wall - s * .26f, 1.35f, zr), new Vector3(.2f, .05f, .05f), Ink);
            }
            // Lamps and vent grilles between them
            for (float z = -35f; z <= 35.1f; z += 10f)
            {
                float zl = s * z;
                if (WallClear(s, zl, .5f, .4f))
                {
                    Box(new Vector3(wall - s * .05f, 3.45f, zl), new Vector3(.1f, .18f, .9f), Ink);
                    Box(new Vector3(wall - s * .105f, 3.42f, zl), new Vector3(.012f, .07f, .78f), Lamp, true);
                }
                float zv = zl + s * 5f;
                if (Mathf.Abs(zv) < 38f && WallClear(s, zv, .8f, 1.2f))
                {
                    Box(new Vector3(wall - s * .02f, 2.1f, zv), new Vector3(.04f, .8f, 1.3f), Ink);
                    for (float y = 1.82f; y <= 2.39f; y += .14f)
                        Box(new Vector3(wall - s * .05f, y, zv), new Vector3(.024f, .05f, 1.16f), Frame);
                }
            }
        }
    }

    // ---------------------------------------------------------------- outside

    private void BuildOutskirts(int side)
    {
        // Radiator array: tall white heat-rejection panels on a spine, turned to the arena corner
        Vector3 rad = new Vector3(side * 56f, 0f, side * 50f);
        Quaternion turn = Quaternion.Euler(0f, side * 40f, 0f);
        Box(rad + Vector3.up * .3f, new Vector3(9f, 1.6f, 4f), Frame);
        Add(PrimitiveType.Cube, rad + Vector3.up * 7f, new Vector3(.5f, 12.5f, .5f), Ink, turn);
        for (int i = -1; i <= 1; i++)
        {
            Vector3 p = rad + Vector3.up * 7.2f + turn * new Vector3(i * 2.6f, 0f, 0f);
            Add(PrimitiveType.Cube, p, new Vector3(2.3f, 10f, .12f), Hull, turn, shadows: true);
            for (float y = -4.2f; y <= 4.21f; y += 2.1f)
                Add(PrimitiveType.Cube, p + Vector3.up * y, new Vector3(2.36f, .1f, .2f), Frame, turn);
        }
        Add(PrimitiveType.Cube, rad + Vector3.up * 12.4f, new Vector3(8.4f, .3f, .3f), Frame, turn);

        // Floodlight mast looking over the wall
        Vector3 flood = new Vector3(-side * 50f, 0f, side * 47f);
        Box(flood + Vector3.up * .3f, new Vector3(2.4f, 1.6f, 2.4f), Frame);
        Beam(flood, flood + Vector3.up * 15f, .35f, Frame);
        Quaternion aim = Quaternion.LookRotation(new Vector3(-flood.x, -12f, -flood.z).normalized);
        foreach (int k in new[] { -1, 1 })
        {
            Vector3 head = flood + Vector3.up * 15.2f + Quaternion.Euler(0f, aim.eulerAngles.y, 0f) * new Vector3(k * .8f, 0f, 0f);
            Add(PrimitiveType.Cube, head, new Vector3(1.3f, .8f, .5f), Ink, aim);
            Add(PrimitiveType.Cube, head + aim * new Vector3(0f, 0f, .26f), new Vector3(1.1f, .6f, .03f), Lamp, aim, lit: true);
        }

        // Power line from the solar field to the habitat modules
        Vector3[] pylons =
        {
            new Vector3(side * 53f, 0f, side * 34f), new Vector3(side * 45f, 0f, side * 45f), new Vector3(side * 34f, 0f, side * 50f),
        };
        Vector3 previous = new Vector3(side * 53f, 8f, side * 24f + side * 6f);
        foreach (Vector3 p in pylons)
        {
            Beam(p + new Vector3(-.5f, 0f, 0f), p + new Vector3(-.15f, 10f, 0f), .22f, Frame);
            Beam(p + new Vector3(.5f, 0f, 0f), p + new Vector3(.15f, 10f, 0f), .22f, Frame);
            Box(p + Vector3.up * 10f, new Vector3(2.4f, .22f, .22f), Ink);
            Box(p + Vector3.up * 10.3f, Vector3.one * .2f, Lamp, true);
            Beam(previous, p + Vector3.up * 9.85f, .06f, Ink);
            previous = p + Vector3.up * 9.85f;
        }
        Beam(previous, new Vector3(side * 22.6f, 6.5f, side * 54f), .06f, Ink);
    }
}
