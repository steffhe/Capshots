using System.Collections.Generic;
using UnityEngine;

// Downtown environment detail (runs on every peer when OfficeMap builds Downtown.txt, cosmetic only: no
// colliders, no real lights, nothing a shot, a bot or a player touches, so collision, navigation and the
// layout are unchanged). It reuses Test Site 07's detail helpers (MapArtPass.TestSiteDetail.cs):
//  - streets: curb faces and lips, gutters and storm drains along every pavement, stop bars before the
//    boulevard crossings, lane arrows, manholes, asphalt patches, cracks and oil stains
//  - pavements: expansion joints and stains; the park lawn gets colour patches and tufts
//  - contact shading: darker bands of the ground's own colour round buildings, cover, planters and
//    vans, and shade under the park trees
//  - buildings: a sill with a shadow line under every window and a drip cap over it, and a lamp over
//    each street doorway; shopfronts get an accent awning, and every third a lit blade sign (mint ones
//    flash like a marquee)
//  - roofs: membrane patches and seams, drains, hatches and skylights on the roofs above the playable
//    decks (flat only, so nothing stands where a drone could land)
//  - planting: low shrubs and flowers in the planters and the tree beds
// Ground pieces lie on the flat boxes of the layout, in their own colour, and skip markings, the jump
// pads, objective sites and anything standing on the ground. Merged into one mesh per colour (ground
// and buildings receive shadows), plus one glow batch for the lamps.
public sealed partial class MapArtPass
{
    private static readonly Color DtBloom = new Color(.80f, .52f, .50f);

    private void BuildDowntownPolish(OfficeMapData data)
    {
        siteRandom = new System.Random(2077);
        Color asphalt = TsAsphaltDark;
        foreach (var m in data.materials) if (m.name == "asphalt") asphalt = new Color(m.color.r, m.color.g, m.color.b, 1f);
        siteArea = new Rect(-61f, -44f, 120f, 146f);
        siteBaseColor = asphalt;
        siteBaseKind = "Asphalt";

        IndexDowntownGround(data);
        Curbs();
        DowntownMarkings();
        DowntownContactShading(data);
        DowntownSurfaces(asphalt);
        DowntownPlanting(data);
        foreach (var pane in data.panes) WindowTrim(pane, data);
        DowntownDoorLamps(data);
        DowntownRoofs(data);

        siteGround.Flush(this, "Downtown ground detail", true, MapSurface.Foliage(TsFoliage));
        siteBuild.Flush(this, "Downtown building detail", true);
        FlushGlow("Downtown lamps", PrimitiveType.Sphere, warmBulbs, TsWarmLamp);
        // The shop signs: the mint ones flash like a marquee, the rose ones stay lit
        if (neonMint.Count > 0)
        {
            Renderer marquee = Merged("Downtown mint signs", PrimitiveType.Cube, neonMint, NeonMint, true);
            siteGlowMeshes.Add(marquee.GetComponent<MeshFilter>().sharedMesh);
            Blink(marquee.transform, NeonMint, 1.6f, 0f);
            neonMint.Clear();
        }
        FlushGlow("Downtown rose signs", PrimitiveType.Cube, neonRose, NeonRose);
        shopfront = 0;
        siteSlabs.Clear(); slabCells.Clear(); siteAvoid.Clear(); sitePatches.Clear(); siteShades.Clear();
    }

    // ---------------------------------------------------------------- lookups

    // The layout's flat boxes (pavements, park, paint) are the surfaces; the big asphalt plane is the
    // base ground. Turned flat boxes are kept clear instead.
    private void IndexDowntownGround(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.far || b.pitch != 0f) continue;
            Bounds bb = b.Bounds;
            if (bb.size.y > .3f || bb.max.y > .3f || bb.max.y < -.01f || bb.size.x * bb.size.z < .02f) continue;
            OfficeMapData.MaterialDef m = data.materials[b.material];
            if (m.name == "asphalt") continue;
            if (b.yaw != 0f) { siteAvoid.Add(new Vector4(bb.center.x, bb.center.z, bb.extents.x, bb.extents.z)); continue; }
            string kind = m.name == "mist" ? "Sidewalk" : m.name == "parkpave" ? "Concrete" : m.name == "parkgrass" ? "Grass" : m.name;
            AddSiteSlab(bb, new Color(m.color.r, m.color.g, m.color.b, 1f), kind);
        }
        // Jump pad plates, Domination sites and Cap Grab bases keep their own ground
        foreach (var pad in data.launchPads) siteAvoid.Add(new Vector4(pad.position.x, pad.position.z, 1.6f, 1.6f));
        foreach (var point in data.capturePoints) siteAvoid.Add(new Vector4(point.position.x, point.position.z, point.radius + .4f, point.radius + .4f));
        siteAvoid.Add(new Vector4(-1f, -12f, 1.8f, 1.8f));
        siteAvoid.Add(new Vector4(-6f, 58f, 1.8f, 1.8f));
    }

    // Nothing that stands on the ground (cover, planters, vans, walls) overlaps the rectangle
    private bool GroundClear(Vector3 c, float hx, float hz)
    {
        Vector2Int lo = Key(new Vector3(c.x - hx, 0f, c.z - hz)), hi = Key(new Vector3(c.x + hx, 0f, c.z + hz));
        for (int x = lo.x; x <= hi.x; x++)
            for (int z = lo.y; z <= hi.y; z++)
            {
                if (!occupied.TryGetValue(new Vector2Int(x, z), out var list)) continue;
                foreach (var b in list)
                {
                    Bounds bb = b.Bounds;
                    if (bb.max.y <= .3f || bb.min.y > .6f) continue;
                    if (bb.min.x < c.x + hx && bb.max.x > c.x - hx && bb.min.z < c.z + hz && bb.max.z > c.z - hz) return false;
                }
            }
        return true;
    }

    // The box a point lies in (not turned), if any
    private bool BoxAt(Vector3 p, out OfficeMapData.Box box)
    {
        box = default;
        if (!occupied.TryGetValue(Key(p), out var list)) return false;
        foreach (var b in list)
        {
            if (b.yaw != 0f) continue;
            Vector3 d = p - b.center, h = b.size * .5f;
            if (Mathf.Abs(d.x) < h.x && Mathf.Abs(d.y) < h.y && Mathf.Abs(d.z) < h.z) { box = b; return true; }
        }
        return false;
    }

    // Under a ceiling or roof (a broad slab within 6 m above): indoors, or under a canopy
    private bool Roofed(Vector3 p)
    {
        if (!occupied.TryGetValue(Key(p), out var list)) return false;
        foreach (var b in list)
        {
            Bounds bb = b.Bounds;
            if (bb.min.y > p.y && bb.min.y < p.y + 6f && bb.size.x * bb.size.z > 6f &&
                p.x > bb.min.x && p.x < bb.max.x && p.z > bb.min.z && p.z < bb.max.z) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- streets

    private void DowntownMarkings()
    {
        // Stop bars before the two boulevard crossings, in the lane that approaches each one
        foreach (var (x0, x1, z) in new[] { (-.8f, 4.6f, 13.6f), (-6.6f, -1.2f, 18.2f), (-.8f, 4.6f, 42.6f), (-6.6f, -1.2f, 47.2f) })
            for (float x = x0 + .5f; x < x1; x += 1f)
            {
                var c = new Vector3(x, 0f, z);
                if (SameSlab(c, Quaternion.identity, .5f, .2f, out int s) && SlabKind(s) == "Asphalt" && GroundClear(c, .5f, .2f))
                    GroundDecal(siteGround, s, c, Quaternion.identity, 1f, .4f, TsPaint, L4);
            }

        // Lane arrows (northbound east of the centre line, southbound west of it)
        foreach (var (x, z, yaw) in new[] { (2.2f, 5f, 0f), (2.2f, 36.5f, 0f), (2.2f, 66f, 0f), (-4.2f, 25f, 180f), (-4.2f, 52.5f, 180f), (-4.2f, -14f, 180f) })
        {
            var c = new Vector3(x, 0f, z);
            if (GroundClear(c, 1.3f, 1.3f)) LaneArrow(c, Quaternion.Euler(0f, yaw, 0f));
        }

        // Manholes in the lanes and on the ring roads
        foreach (var (x, z) in new[] { (2f, -2f), (-4f, 9f), (2.5f, 27f), (-3.8f, 38f), (2.5f, 51f), (-4f, 68f), (-34.2f, -6f), (-34f, 38f), (32.3f, 6f), (32.2f, 50f) })
        {
            var c = new Vector3(x, 0f, z);
            if (!SameSlab(c, Quaternion.identity, .5f, .5f, out int s) || SlabKind(s) != "Asphalt" || !GroundClear(c, .5f, .5f)) continue;
            GroundDecal(siteGround, s, c, Quaternion.identity, .98f, .98f, Steel, L4, true);
            GroundDecal(siteGround, s, c, Quaternion.identity, .84f, .84f, Deep, L5, true);
            for (int k = -1; k <= 1; k += 2)
                GroundDecal(siteGround, s, c + new Vector3(k * .16f, 0f, 0f), Quaternion.identity, .05f, .62f, Steel, L6);
            GroundDecal(siteGround, s, c, Quaternion.identity, .62f, .05f, Steel, L6);
            siteAvoid.Add(new Vector4(c.x, c.z, .5f, .5f));
        }
    }

    // ---------------------------------------------------------------- contact shading

    private void DowntownContactShading(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || !b.collider || b.glass || b.far || b.pitch != 0f) continue;
            Bounds bb = b.Bounds;
            if (bb.min.y > .2f || bb.max.y < .5f || Mathf.Max(b.size.x, b.size.z) > 30f) continue;
            if (Mathf.Max(b.size.x, b.size.z) < .8f && b.size.x * b.size.z < .15f) continue;
            bool big = b.size.x > 2.5f || b.size.z > 2.5f;
            ShadeRing(new Vector3(b.center.x, 0f, b.center.z), Quaternion.Euler(0f, b.yaw, 0f),
                new Vector2(b.size.x * .5f, b.size.z * .5f), .25f, big && bb.max.y > 1.2f ? .35f : 0f);

            // Shade under the park trees: soft discs round each trunk
            if (data.materials[b.material].name != "wood" || b.size.y < 2f || Mathf.Max(b.size.x, b.size.z) > .5f) continue;
            for (int k = 0; k < 9; k++)
            {
                float a = Rand(0f, Mathf.PI * 2f), r = Rand(.9f, 1.9f), d = Rand(.7f, 1.2f);
                var c = new Vector3(b.center.x + Mathf.Cos(a) * r, 0f, b.center.z + Mathf.Sin(a) * r);
                if (SameSlab(c, Quaternion.identity, d * .5f, d * .5f, out int s) && Shadeable(s) && SlabTop(s) < .2f &&
                    ShadeFree(c, Quaternion.identity, d * .5f, d * .5f, .84f))
                    GroundDecal(siteGround, s, c, Quaternion.identity, d, d, Shade(SlabColor(s), .84f), L2, true);
            }
        }
    }

    // ---------------------------------------------------------------- surfaces

    private void DowntownSurfaces(Color asphalt)
    {
        // Asphalt over the district and its ring roads: patches, cracks and oil
        var streets = new Rect(-40f, -30f, 78f, 110f);
        Vector3 InStreets() => new Vector3(Rand(streets.xMin, streets.xMax), 0f, Rand(streets.yMin, streets.yMax));
        float area = streets.width * streets.height;
        Color dark = Shade(asphalt, .84f), light = Shade(asphalt, 1.14f);
        for (int k = 0; k < area / 30f; k++)
        {
            Vector3 c = InStreets();
            Quaternion q = Quaternion.Euler(0f, siteRandom.Next(2) * 90f + Rand(-6f, 6f), 0f);
            float sx = Rand(.8f, 3.2f), sz = Rand(.6f, 2.2f);
            if (SameSlab(c, q, sx * .5f, sz * .5f, out int at) && at == BaseGround && GroundClear(c, sx * .5f, sz * .5f) && PatchFree(c, Mathf.Max(sx, sz) * .5f))
                GroundDecal(siteGround, at, c, q, sx, sz, k % 3 == 0 ? light : dark, L1);
        }
        for (int k = 0; k < area / 45f; k++) Crack(BaseGround, InStreets());
        for (int k = 0; k < area / 130f; k++)
        {
            Vector3 c = InStreets();
            float r = Rand(.35f, .75f), sx = r * Rand(1f, 1.5f);
            if (SameSlab(c, Quaternion.identity, sx * .5f + .4f, r * .5f + .4f, out int at) && at == BaseGround && PatchFree(c, sx * .5f))
                GroundDecal(siteGround, at, c, Quaternion.identity, sx, r, TsCrack, L1, true);
        }

        // Pavements and the park
        int slabs = siteSlabs.Count;
        for (int i = 0; i < slabs; i++)
        {
            SiteSlab s = siteSlabs[i];
            Bounds b = s.bounds;
            float size = b.size.x * b.size.z;
            Vector3 RandomIn() => new Vector3(Rand(b.min.x, b.max.x), 0f, Rand(b.min.z, b.max.z));
            switch (s.kind)
            {
                case "Sidewalk":
                    Joints(i, 2f, Shade(s.color, .82f));
                    for (int k = 0; k < size / 60f; k++)
                    {
                        Vector3 c = RandomIn();
                        float sx = Rand(.8f, 2.2f), sz = Rand(.8f, 2.2f);
                        if (SameSlab(c, Quaternion.identity, sx * .5f, sz * .5f, out int at) && at == i && PatchFree(c, Mathf.Max(sx, sz) * .5f))
                            GroundDecal(siteGround, i, c, Quaternion.identity, sx, sz, Shade(s.color, k % 2 == 0 ? .93f : 1.05f), L1);
                    }
                    break;
                case "Concrete":
                    for (int k = 0; k < size / 8f; k++)
                    {
                        Vector3 c = RandomIn();
                        float d = Rand(.3f, .7f);
                        if (SameSlab(c, Quaternion.identity, d * .5f, d * .5f, out int at) && at == i && PatchFree(c, d * .5f))
                            GroundDecal(siteGround, i, c, Quaternion.identity, d, d * Rand(.7f, 1f), Shade(s.color, .9f), L1, true);
                    }
                    break;
                case "Grass":
                    for (int k = 0; k < size / 5f; k++)
                    {
                        Vector3 c = RandomIn();
                        if (!PatchFree(c, .9f)) continue;
                        Color tone = k % 6 == 0 ? Shade(TsDirt, .8f) : Shade(s.color, k % 2 == 0 ? 1.14f : .86f);
                        for (int j = 0; j < 2; j++)
                        {
                            Vector3 p = c + new Vector3(Rand(-.5f, .5f), 0f, Rand(-.5f, .5f));
                            float r = Rand(.4f, .9f), sz = r * Rand(.7f, 1.1f);
                            if (SameSlab(p, Quaternion.identity, r * .5f, sz * .5f, out int at) && at == i)
                                GroundDecal(siteGround, i, p, Quaternion.identity, r, sz, tone, L1, true);
                        }
                    }
                    for (int k = 0; k < size / 10f; k++) Tufts(i, RandomIn());
                    break;
            }
        }
    }

    // ---------------------------------------------------------------- planting

    // Low shrubs and flowers on the planters' leaf and moss beds and in the tree beds. Kept under
    // 0.25 m so the cover reads as tall as it is
    private void DowntownPlanting(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.far || b.pitch != 0f || b.yaw != 0f) continue;
            string m = data.materials[b.material].name;
            if (m != "leaf" && m != "moss" && m != "soil") continue;
            float top = b.center.y + b.size.y * .5f;
            if (b.size.y > .3f || top < .3f || top > 1.3f || b.size.x * b.size.z < .4f) continue;
            int n = Mathf.Clamp(Mathf.RoundToInt(b.size.x * b.size.z * 2.5f), 3, 10);
            for (int k = 0; k < n; k++)
            {
                var p = new Vector3(b.center.x + Rand(-.5f, .5f) * (b.size.x - .3f), top, b.center.z + Rand(-.5f, .5f) * (b.size.z - .3f));
                if (Covered(p + Vector3.up * .05f)) continue;
                float s = Rand(.18f, .34f);
                siteGround.Add(FoliageMesh.Puff(siteRandom.Next(3), true), TsFoliage[siteRandom.Next(TsFoliage.Length)],
                    Matrix4x4.TRS(p + Vector3.up * s * .2f, Quaternion.Euler(0f, Rand(0f, 360f), 0f), new Vector3(s, s * .6f, s * .9f)));
                if (k % 3 != 0) continue;
                float f = Rand(.05f, .08f);
                Part(siteGround, k % 2 == 0 ? DtBloom : TsYellow, p + new Vector3(Rand(-.06f, .06f), s * .45f, Rand(-.06f, .06f)), Quaternion.identity,
                    Vector3.one * f, PrimitiveType.Sphere);
            }
        }
    }

    // ---------------------------------------------------------------- buildings

    // A sill and its shadow line on the wall under a window, a drip cap on the header over it
    private void WindowTrim(OfficeMapData.Pane pane, OfficeMapData data)
    {
        bool alongX = pane.size.x >= pane.size.z;
        float width = alongX ? pane.size.x : pane.size.z;
        if (width < .5f || pane.size.y < .6f) return;
        Vector3 Size(float length, float height, float depth) => alongX ? new Vector3(length, height, depth) : new Vector3(depth, height, length);

        if (BoxAt(pane.center - Vector3.up * (pane.size.y * .5f + .06f), out var below) && below.material >= 0)
        {
            float depth = alongX ? below.size.z : below.size.x, top = below.center.y + below.size.y * .5f;
            if (depth < .6f)
            {
                var c = new Vector3(pane.center.x, 0f, pane.center.z);
                Part(siteBuild, Light, c + Vector3.up * (top + .015f), Quaternion.identity, Size(width + .1f, .04f, depth + .1f));
                Part(siteBuild, Shade(data.materials[below.material].color, .68f), c + Vector3.up * (top - .03f), Quaternion.identity,
                    Size(width + .02f, .02f, depth + .03f));
            }
        }
        if (BoxAt(pane.center + Vector3.up * (pane.size.y * .5f + .06f), out var above) && above.material >= 0)
        {
            float depth = alongX ? above.size.z : above.size.x, bottom = above.center.y - above.size.y * .5f;
            if (depth < .6f)
                Part(siteBuild, Shade(data.materials[above.material].color, .82f), new Vector3(pane.center.x, bottom + .015f, pane.center.z),
                    Quaternion.identity, Size(width + .14f, .05f, depth + .07f));
        }
    }

    // A lamp on the street side of each doorway's header: a header box over an opening with no wall
    // or window under it
    private void DowntownDoorLamps(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || !b.collider || b.glass || b.far || b.pitch != 0f || b.yaw != 0f) continue;
            float width = Mathf.Max(b.size.x, b.size.z), depth = Mathf.Min(b.size.x, b.size.z), bottom = b.center.y - b.size.y * .5f;
            if (depth > .5f || width < 1.2f || width > 5f || b.size.y < .3f || b.size.y > 1.2f || bottom < 2f || bottom > 3.6f) continue;
            var opening = new Vector3(b.center.x, 1.2f, b.center.z);
            if (Covered(opening) || Covered(opening + Vector3.up * .8f)) continue;
            bool pane = false;
            foreach (var p in data.panes) if (p.Bounds.Contains(opening)) { pane = true; break; }
            if (pane) continue;
            int first = b.size.x >= b.size.z ? 0 : 1;
            for (int side = first; side < 4; side += 2)
            {
                Face(b, side, out Vector3 face, out Quaternion q, out float w);
                Vector3 n = q * Vector3.forward;
                if (Roofed(face + n * .8f) || Covered(face + n * .3f)) continue;
                Part(siteBuild, Ink, face + n * .02f, q, new Vector3(.18f, .24f, .04f));
                Part(siteBuild, Steel, face + n * .13f + Vector3.up * .06f, q, new Vector3(.05f, .05f, .22f));
                Part(siteBuild, Ink, face + n * .25f + Vector3.up * .06f, q, new Vector3(.24f, .04f, .2f));
                warmBulbs.Add(Matrix4x4.TRS(face + n * .25f - Vector3.up * .02f, Quaternion.identity, Vector3.one * .13f));

                // Shopfronts: an awning in one of the district's accents over the header, and on every
                // third a lit blade sign beside it, seen down the street (all above head height)
                shopfront++;
                float top = b.center.y + b.size.y * .5f;
                Color accent = DtAwnings[shopfront % DtAwnings.Length];
                Quaternion slope = q * Quaternion.Euler(16f, 0f, 0f);
                Vector3 awning = new Vector3(face.x, top + .02f, face.z) + n * .42f;
                Part(siteBuild, accent, awning, slope, new Vector3(w * .92f, .05f, .86f));
                Part(siteBuild, Shade(accent, 1.25f), awning + n * .41f - Vector3.up * .15f, q, new Vector3(w * .92f, .16f, .03f));
                if (shopfront % 3 != 0) continue;
                Vector3 right = q * Vector3.right;
                Vector3 blade = new Vector3(face.x, top + .95f, face.z) + right * (w * .5f + .4f) + n * .36f;
                if (Covered(blade) || Covered(blade + n * .3f)) continue;
                Part(siteBuild, Ink, blade - n * .3f, q, new Vector3(.08f, .08f, .12f));
                Part(siteBuild, Ink, blade, q, new Vector3(.08f, 1.3f, .56f));
                (shopfront % 2 == 0 ? neonRose : neonMint).Add(Matrix4x4.TRS(blade, q, new Vector3(.1f, 1.12f, .44f)));
            }
        }
    }

    private int shopfront;
    private readonly List<Matrix4x4> neonRose = new List<Matrix4x4>(), neonMint = new List<Matrix4x4>();
    // Awning colours from the palette's muted accents (Teal, Rose, Ochre, Navy)
    private static readonly Color[] DtAwnings =
    {
        new Color(.435f, .651f, .643f), new Color(.722f, .447f, .42f), new Color(.804f, .682f, .431f), new Color(.243f, .353f, .502f),
    };
    private static readonly Color NeonRose = new Color(.941f, .549f, .627f), NeonMint = new Color(.459f, .875f, .792f);

    // ---------------------------------------------------------------- roofs

    // Flat detail on the roofs above the tower's top deck (6.17 m) whose top nothing else covers
    private void DowntownRoofs(OfficeMapData data)
    {
        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.far || b.pitch != 0f || b.yaw != 0f || b.glass) continue;
            Bounds bb = b.Bounds;
            if (b.size.y > .4f || bb.max.y < 6.5f || b.size.x * b.size.z < 30f) continue;
            float top = bb.max.y;
            Color roof = data.materials[b.material].color;
            roof.a = 1f;
            Vector3 RandomOn(float inset) => new Vector3(Rand(bb.min.x + inset, bb.max.x - inset), 0f, Rand(bb.min.z + inset, bb.max.z - inset));
            bool Free(Vector3 c, float hx, float hz)
            {
                if (c.x - hx < bb.min.x + .3f || c.x + hx > bb.max.x - .3f || c.z - hz < bb.min.z + .3f || c.z + hz > bb.max.z - .3f) return false;
                Vector2Int lo = Key(new Vector3(c.x - hx, 0f, c.z - hz)), hi = Key(new Vector3(c.x + hx, 0f, c.z + hz));
                for (int x = lo.x; x <= hi.x; x++)
                    for (int z = lo.y; z <= hi.y; z++)
                    {
                        if (!occupied.TryGetValue(new Vector2Int(x, z), out var list)) continue;
                        foreach (var o in list)
                        {
                            Bounds ob = o.Bounds;
                            if (ob.max.y <= top - .001f || ob.min.y > top + 2f || o.center == b.center && o.size == b.size) continue;
                            if (ob.min.x < c.x + hx && ob.max.x > c.x - hx && ob.min.z < c.z + hz && ob.max.z > c.z - hz) return false;
                        }
                    }
                return true;
            }
            if (!Free(new Vector3(bb.center.x, 0f, bb.center.z), .5f, .5f) && !Free(RandomOn(1f), .5f, .5f)) continue;
            // Drains, hatch and skylight share their layers: reserve each one's square
            var fixtures = new List<Vector4>();
            bool Fixture(Vector3 c, float hx, float hz)
            {
                if (!Free(c, hx, hz)) return false;
                foreach (Vector4 f in fixtures) if (Mathf.Abs(c.x - f.x) < f.z + hx + .1f && Mathf.Abs(c.z - f.y) < f.w + hz + .1f) return false;
                fixtures.Add(new Vector4(c.x, c.z, hx, hz));
                return true;
            }

            // Membrane patches in two tones, reserved so they never overlap
            var patches = new List<Vector4>();
            float area = b.size.x * b.size.z;
            for (int k = 0; k < area / 10f; k++)
            {
                Vector3 c = RandomOn(1f);
                float sx = Rand(1f, 3f), sz = Rand(.8f, 2.4f);
                bool clash = false;
                foreach (Vector4 p in patches) if (Mathf.Abs(c.x - p.x) < p.z + sx * .5f && Mathf.Abs(c.z - p.y) < p.w + sz * .5f) { clash = true; break; }
                if (clash || !Free(c, sx * .5f, sz * .5f)) continue;
                patches.Add(new Vector4(c.x, c.z, sx * .5f, sz * .5f));
                TopDecal(siteBuild, top, c, Quaternion.identity, sx, sz, Shade(roof, k % 2 == 0 ? 1.3f : 1.18f), L1);
            }
            // Seams across the membrane every 2.5 m, in 1 m pieces where clear
            bool acrossX = b.size.x < b.size.z;
            float along = acrossX ? b.size.z : b.size.x, span = acrossX ? b.size.x : b.size.z;
            for (float a = -along * .5f + 2.5f; a < along * .5f - 1f; a += 2.5f)
                for (float w = -span * .5f + .8f; w < span * .5f - .8f; w += 1f)
                {
                    Vector3 c = bb.center + (acrossX ? new Vector3(w + .5f, 0f, a) : new Vector3(a, 0f, w + .5f));
                    if (Free(c, acrossX ? .5f : .03f, acrossX ? .03f : .5f))
                        TopDecal(siteBuild, top, c, Quaternion.identity, acrossX ? 1f : .05f, acrossX ? .05f : 1f, Shade(roof, 1.55f), L3);
                }
            // Drains near two corners, a hatch, and a skylight on the bigger roofs
            for (int k = -1; k <= 1; k += 2)
            {
                var c = new Vector3(bb.center.x + k * (b.size.x * .5f - 1f), 0f, bb.center.z - k * (b.size.z * .5f - 1f));
                if (!Fixture(c, .35f, .35f)) continue;
                TopDecal(siteBuild, top, c, Quaternion.identity, .6f, .6f, Steel, L4, true);
                TopDecal(siteBuild, top, c, Quaternion.identity, .42f, .42f, Ink, L5, true);
            }
            for (int tries = 0; tries < 6; tries++)
            {
                Vector3 c = RandomOn(1.5f);
                if (!Fixture(c, .55f, .55f)) continue;
                TopDecal(siteBuild, top, c, Quaternion.identity, 1.1f, 1.1f, Mist, L4);
                TopDecal(siteBuild, top, c, Quaternion.identity, .9f, .9f, Deep, L5);
                TopDecal(siteBuild, top, c + new Vector3(.3f, 0f, 0f), Quaternion.identity, .08f, .3f, Steel, L6);
                break;
            }
            if (area < 80f) continue;
            for (int tries = 0; tries < 6; tries++)
            {
                Vector3 c = RandomOn(2f);
                if (!Fixture(c, 1f, .8f)) continue;
                TopDecal(siteBuild, top, c, Quaternion.identity, 2f, 1.6f, Steel, L4);
                TopDecal(siteBuild, top, c, Quaternion.identity, 1.76f, 1.36f, Navy, L5);
                TopDecal(siteBuild, top, c, Quaternion.identity, .06f, 1.36f, Steel, L6);
                break;
            }
        }
    }
}
