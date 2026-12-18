using System.Collections.Generic;
using UnityEngine;

// Orbit's environment detail (from Dress in MapLook, on every peer at scene load, cosmetic only: no
// colliders, no real lights, nothing a shot, a bot or a player touches, so collision, navigation and
// the layout are unchanged). The same approach as Test Site 07's detail pass (MapArtPass.TestSiteDetail):
//  - the deck floor: grates, access hatches with bolts, worn and replaced plates, thruster scorch and
//    tie-down rings, scattered (seeded, so every peer sees the same) over open floor only
//  - contact plates: a dark mounting plate and a darker band of deck round the foot of everything that
//    stands on the deck (walls, blocks, crates, the command structure, cabinets, the transfer decks)
//  - the arena's hull walls and blocks: panel seams, storey grooves, kick plates, copings and hatches
//    (thin walls share the command structure's WallDetail)
//  - freight doors, airlock ribs and transfer lane markings aligned to imported boxes
//  - the outer deck: cable trays with clamps along the north and south edges, behind the railing
//  - far out: a few satellites and drifting debris, kept clear of the Moon and the ring station
// Floor pieces lie on the flat floor surfaces found at load and are skipped where they would cross a
// lane light or another surface, near the Domination targets and the cap anchors (whose own floor
// pieces sit at these heights) or near anything standing. Merged into one mesh per colour; floor and
// hull pieces receive shadows, none cast them.
public partial class OrbitalPlatform
{
    // Stacking heights over the floor (as Test Site 07): 15 mm off it and 12 mm apart, so overlapping
    // pieces hold apart in a WebGL (non-reversed) depth buffer
    private const float D1 = .015f, D2 = .027f, D3 = .039f, D4 = .051f;

    private static readonly Color DeckWorn = new Color(0.40f, 0.47f, 0.55f);
    private static readonly Color DeckPatch = new Color(0.32f, 0.385f, 0.455f);
    private static readonly Color DeckShade = new Color(0.30f, 0.355f, 0.42f);
    private static readonly Color DeckContact = new Color(0.22f, 0.265f, 0.32f);
    private static readonly Color Scorch = new Color(0.17f, 0.19f, 0.22f);
    private static readonly Color ScorchCore = new Color(0.10f, 0.11f, 0.13f);
    private static readonly Color Bolt = new Color(0.60f, 0.66f, 0.73f);

    private struct Standing
    {
        public Vector3 center;
        public Quaternion turn;
        public Vector2 half;
    }

    private readonly List<MeshRenderer> hullRenderers = new(), crateRenderers = new();
    private readonly List<Bounds> flatSurfaces = new();
    private readonly List<Standing> standing = new();
    // Rectangles (x, z, half x, half z) where floor pieces don't go: objective sites always, and the
    // footprints (plus their contact plates) for the scattered pieces, which also reserve their own
    private readonly List<Vector4> objectiveClear = new(), floorTaken = new();
    private readonly StaticGeometry deckDetail = new(), hullDetail = new(), farDetail = new();
    private readonly List<Matrix4x4> detailLamps = new();
    private Vector3 moonDirection, stationDirection;
    private System.Random detailRandom;

    private void BuildDeckDetail()
    {
        detailRandom = new System.Random(202);
        Rect arena = new Rect(deck.xMin + Margin, deck.yMin + Margin, deck.width - Margin * 2f, deck.height - Margin * 2f);
        IndexFloor(arena);
        CollectStanding(arena);
        CollectObjectives();

        foreach (Standing s in standing) ContactPlates(s);
        MarkTransferApproaches(arena);
        MarkTransferLanes(arena);
        ScatterFloor(arena);
        HullDetail();
        CrateDetail();
        CableTrays(arena);
        DistantTraffic();

        deckDetail.Flush(this, "Deck floor detail", true);
        hullDetail.Flush(this, "Arena hull detail", true);
        serviceAssets.Flush(this, "Arena wall panels");
        farDetail.Flush(this, "Distant satellites");
        if (detailLamps.Count > 0)
        {
            Renderer lamps = Merged("Deck detail lamps", PrimitiveType.Cube, detailLamps, Cyan, true);
            ownedMeshes.Add(lamps.GetComponent<MeshFilter>().sharedMesh);
        }
        flatSurfaces.Clear(); standing.Clear(); objectiveClear.Clear(); floorTaken.Clear(); detailLamps.Clear();
        hullRenderers.Clear(); crateRenderers.Clear();
    }

    private void ReleaseDeckDetail()
    {
        deckDetail.Release(); hullDetail.Release(); farDetail.Release();
    }

    private float Roll(float a, float b) => a + (float)detailRandom.NextDouble() * (b - a);

    private static bool Upright(Quaternion rotation) => Vector3.Dot(rotation * Vector3.up, Vector3.up) > .995f;

    private static bool SquareToWorld(Quaternion rotation)
    {
        float yaw = rotation.eulerAngles.y;
        return Upright(rotation) && Mathf.Abs(Mathf.DeltaAngle(yaw, Mathf.Round(yaw / 90f) * 90f)) < 1f;
    }

    // The world x/z half extents of a rectangle turned by q
    private static Vector2 Extents(Quaternion q, float hx, float hz)
    {
        Vector3 ax = q * new Vector3(hx, 0f, 0f), az = q * new Vector3(0f, 0f, hz);
        return new Vector2(Mathf.Abs(ax.x) + Mathf.Abs(az.x), Mathf.Abs(ax.z) + Mathf.Abs(az.z));
    }

    private static bool Overlaps(List<Vector4> rects, Vector3 c, Vector2 e)
    {
        foreach (Vector4 r in rects)
            if (Mathf.Abs(c.x - r.x) < r.z + e.x && Mathf.Abs(c.z - r.y) < r.w + e.y) return true;
        return false;
    }

    // ---------------------------------------------------------------- what's on the deck

    // The flat floor surfaces at deck level: the deck itself, floor borders and the lane lights
    private void IndexFloor(Rect arena)
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            if (root.transform == transform || root.GetComponentInChildren<Manager>(true) != null) continue;
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled) continue;
                Bounds b = r.bounds;
                if (b.size.y > .3f || b.max.y < floor - .05f || b.max.y > floor + .3f || b.size.x * b.size.z < .05f) continue;
                if (b.max.x < arena.xMin || b.min.x > arena.xMax || b.max.z < arena.yMin || b.min.z > arena.yMax) continue;
                flatSurfaces.Add(b);
            }
        }
    }

    // The highest flat surface over a point (the deck when there is none)
    private float SurfaceTop(float x, float z)
    {
        float top = floor;
        foreach (Bounds b in flatSurfaces)
            if (x > b.min.x + .01f && x < b.max.x - .01f && z > b.min.z + .01f && z < b.max.z - .01f && b.max.y > top) top = b.max.y;
        return top;
    }

    // Whether a rectangle lies on one level surface, with no other surface at its height or above
    // anywhere under it (a lane light, a raised border), and inside the arena
    private bool OnFloor(Rect arena, Vector3 c, Quaternion q, float hx, float hz, out float top)
    {
        top = SurfaceTop(c.x, c.z);
        Vector2 e = Extents(q, hx, hz);
        if (c.x - e.x < arena.xMin + .3f || c.x + e.x > arena.xMax - .3f || c.z - e.y < arena.yMin + .3f || c.z + e.y > arena.yMax - .3f) return false;
        if (Overlaps(objectiveClear, c, e)) return false;
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
            {
                Vector3 p = c + q * new Vector3(i * hx, 0f, j * hz);
                if (Mathf.Abs(SurfaceTop(p.x, p.z) - top) > .001f) return false;
            }
        foreach (Bounds b in flatSurfaces)
            if (b.max.y > top + .001f && b.min.x < c.x + e.x && b.max.x > c.x - e.x && b.min.z < c.z + e.y && b.max.z > c.z - e.y) return false;
        return true;
    }

    // Everything standing on the deck: box colliders (walls, blocks, crates, cabinets, the structure,
    // the transfer decks' supports and stairs) as turned rectangles, other colliders (ramps, stair
    // meshes) by their bounds. Not the boundary walls.
    private void CollectStanding(Rect arena)
    {
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            if (root.transform == transform || root.GetComponentInChildren<Manager>(true) != null) continue;
            foreach (Collider collider in root.GetComponentsInChildren<Collider>())
            {
                if (!collider.enabled || collider.GetComponentInParent<BoundaryField>() != null) continue;
                Bounds wb = collider.bounds;
                // Triggers at floor level (the jump pads, whose plates sit at these heights): keep the floor clear round them
                if (collider.isTrigger)
                {
                    if (wb.min.y < floor + .5f && wb.size.x < 30f && wb.size.z < 30f && arena.Contains(new Vector2(wb.center.x, wb.center.z)))
                        objectiveClear.Add(new Vector4(wb.center.x, wb.center.z, wb.extents.x + 1.5f, wb.extents.z + 1.5f));
                    continue;
                }
                if (wb.min.y > floor + .15f || wb.max.y < floor + .3f || wb.size.x > 30f || wb.size.z > 30f) continue;
                if (!arena.Contains(new Vector2(wb.center.x, wb.center.z))) continue;
                Standing s;
                if (collider is BoxCollider box && BoxFrame(box, out Quaternion turn, out Vector3 size))
                {
                    s.center = box.transform.TransformPoint(box.center);
                    s.center.y = floor;
                    s.turn = turn;
                    s.half = new Vector2(size.x, size.z) * .5f;
                    standing.Add(s);
                }
                else
                {
                    s.center = new Vector3(wb.center.x, floor, wb.center.z);
                    s.turn = Quaternion.identity;
                    s.half = new Vector2(wb.extents.x, wb.extents.z);
                }
                Vector2 e = Extents(s.turn, s.half.x + .9f, s.half.y + .9f);
                floorTaken.Add(new Vector4(s.center.x, s.center.z, e.x, e.y));
            }
        }
    }

    // The Domination targets (Manager.Orbit) and the cap anchors (Manager.CapObjectives), whose floor
    // decks and rings sit at these heights: nothing goes on the floor near them
    private void CollectObjectives()
    {
        const float point = DominationRules.DefaultRadius + 2.5f, cap = 4.5f;
        foreach (Vector2 p in Manager.OrbitPoints) objectiveClear.Add(new Vector4(p.x, p.y, point, point));
        Transform spawns = null;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if ((spawns = FindNamed(root.transform, "Spawns")) != null) break;
        if (spawns == null) return;
        foreach (Vector3 anchor in Manager.OrbitCapAnchors)
        {
            Vector3 p = spawns.TransformPoint(anchor);
            objectiveClear.Add(new Vector4(p.x, p.z, cap, cap));
        }
    }

    // ---------------------------------------------------------------- the floor

    // A flat piece lying on the floor, its top 'lift' above the surface
    private void FloorPiece(StaticGeometry batch, float top, Vector3 c, Quaternion q, float sx, float sz, Color color, float lift, bool disc = false)
    {
        float h = lift + .002f;
        var p = new Vector3(c.x, top + lift - h * .5f, c.z);
        if (disc) batch.Add(PrimitiveType.Cylinder, color, Matrix4x4.TRS(p, q, new Vector3(sx, h * .5f, sz)));
        else batch.Add(PrimitiveType.Cube, color, Matrix4x4.TRS(p, q, new Vector3(sx, h, sz)));
    }

    // Contact shading round a standing thing's foot: a dark mounting plate, then a darker band of deck,
    // in segments so each can be skipped where it would cross a lane light or an objective
    private void ContactPlates(Standing s)
    {
        Rect arena = new Rect(deck.xMin + Margin, deck.yMin + Margin, deck.width - Margin * 2f, deck.height - Margin * 2f);
        const float plate = .28f, band = .45f;
        bool big = s.half.x > .8f || s.half.y > .8f;
        for (int side = 0; side < 4; side++)
        {
            Quaternion r = s.turn * Quaternion.Euler(0f, side * 90f, 0f);
            float along = side % 2 == 0 ? s.half.x : s.half.y, depth = side % 2 == 0 ? s.half.y : s.half.x;
            int n = Mathf.Max(1, Mathf.RoundToInt(along * 2f / 1.2f));
            float seg = along * 2f / n;
            for (int i = 0; i < n; i++)
            {
                float a = -along + seg * (i + .5f);
                // Each segment reaches round the corner on its last piece, so the plates meet
                float length = seg + (i == n - 1 ? plate : 0f), shift = i == n - 1 ? plate * .5f : 0f;
                Vector3 c = s.center + r * new Vector3(a + shift, 0f, depth + plate * .5f);
                if (OnFloor(arena, c, r, length * .5f, plate * .5f, out float top))
                    FloorPiece(deckDetail, top, c, r, length, plate, DeckContact, D2);
                if (!big) continue;
                length = seg + (i == n - 1 ? plate + band : 0f);
                shift = i == n - 1 ? (plate + band) * .5f : 0f;
                c = s.center + r * new Vector3(a + shift, 0f, depth + plate + band * .5f);
                if (OnFloor(arena, c, r, length * .5f, band * .5f, out top))
                    FloorPiece(deckDetail, top, c, r, length, band, DeckShade, D1);
            }
        }
    }

    // Lead in to the transfer stairs. Use the same exclusions as deck hardware, reserving
    // the full marking so it cannot end up half painted through a cap site or a lane strip.
    private const float TransferApproach = TransferGap + TransferLength + (TransferRises - 1) * TransferTread + 2.4f;

    private void MarkTransferApproaches(Rect arena)
    {
        foreach (float x in new[] { PortTransfer, StarboardTransfer })
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector3 c = new Vector3(x, floor, TransferMid + sign * TransferApproach);
            Vector2 extent = new Vector2(1.52f, 1.18f);
            if (Overlaps(floorTaken, c, extent) || !OnFloor(arena, c, Quaternion.identity, extent.x, extent.y, out float top)) continue;
            floorTaken.Add(new Vector4(c.x, c.z, extent.x, extent.y));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 rail = c + Vector3.right * (side * 1.34f);
                FloorPiece(deckDetail, top, rail, Quaternion.identity, .3f, 2.32f, DeckContact, D1);
                for (int i = -1; i <= 1; i++)
                    FloorPiece(deckDetail, top, rail + Vector3.forward * (i * .74f), Quaternion.identity,
                        .14f, .54f, x == PortTransfer ? Cyan : Amber, D2);
            }
        }
    }

    // Broken guide strips lead from the open deck to the four transfer approaches.
    // Repeat the landing's single/double code so the two sides read without colour.
    private void MarkTransferLanes(Rect arena)
    {
        for (int flank = -1; flank <= 1; flank += 2)
        {
            float x = flank < 0 ? PortTransfer : StarboardTransfer;
            Color lane = flank < 0 ? Cyan : Amber;
            for (int end = -1; end <= 1; end += 2)
            for (int section = 0; section < 8; section++)
            {
                Vector3 c = At(x - flank * (3.5f + section * 3.6f), 0f, TransferMid + end * TransferApproach);
                Vector2 extent = new Vector2(1.65f, .41f);
                if (Overlaps(floorTaken, c, extent) ||
                    !OnFloor(arena, c, Quaternion.identity, extent.x, extent.y, out float top) ||
                    Mathf.Abs(top - floor) > .01f) continue;

                floorTaken.Add(new Vector4(c.x, c.z, extent.x, extent.y));
                FloorPiece(deckDetail, top, c, Quaternion.identity, 3.18f, .32f, DeckContact, D1);
                FloorPiece(deckDetail, top, c - Vector3.right * (flank * .32f), Quaternion.identity,
                    2.32f, .12f, lane, D2);
                int bars = flank < 0 ? 1 : 2;
                for (int i = 0; i < bars; i++)
                {
                    Vector3 at = c + Vector3.right * (flank * (1.24f + (i - (bars - 1) * .5f) * .26f));
                    FloorPiece(deckDetail, top, at, Quaternion.identity, bars == 1 ? .3f : .14f, .64f, lane, D2);
                }
            }
        }
    }

    // Grates, hatches, replaced plates, scorch and tie-downs on open floor, each in its own reserved
    // rectangle (so pieces of different colours never share a plane)
    private void ScatterFloor(Rect arena)
    {
        int area = Mathf.RoundToInt(arena.width * arena.height);
        Place(arena, area / 450, 1.25f, .65f, (top, c, q) => Grate(top, c, q));
        Place(arena, area / 600, .8f, .8f, (top, c, q) => Hatch(top, c, q));
        Place(arena, area / 500, 1.25f, 1.25f, (top, c, q) => WornPlate(top, c, q));
        Place(arena, area / 350, 1.3f, 1.1f, (top, c, q) => ScorchMark(top, c, q));
        Place(arena, area / 300, .55f, .3f, (top, c, q) => TieDowns(top, c, q));
    }

    private void Place(Rect arena, int count, float hx, float hz, System.Action<float, Vector3, Quaternion> build)
    {
        for (int tries = 0, placed = 0; placed < count && tries < count * 40; tries++)
        {
            var c = new Vector3(Roll(arena.xMin, arena.xMax), floor, Roll(arena.yMin, arena.yMax));
            // Square to the deck's panel grid, either way round
            Quaternion q = Quaternion.Euler(0f, detailRandom.Next(2) * 90f, 0f);
            Vector2 e = Extents(q, hx, hz);
            if (Overlaps(floorTaken, c, e + new Vector2(.4f, .4f)) || !OnFloor(arena, c, q, hx, hz, out float top)) continue;
            floorTaken.Add(new Vector4(c.x, c.z, e.x, e.y));
            build(top, c, q);
            placed++;
        }
    }

    // A floor grate: a frame, a dark well and slats across it
    private void Grate(float top, Vector3 c, Quaternion q)
    {
        FloorPiece(deckDetail, top, c, q, 2.5f, 1.3f, Frame, D1);
        FloorPiece(deckDetail, top, c, q, 2.3f, 1.1f, HullDark, D2);
        for (float x = -1.05f; x <= 1.06f; x += .15f)
            FloorPiece(deckDetail, top, c + q * new Vector3(x, 0f, 0f), q, .05f, 1.1f, Frame, D3);
        FloorPiece(deckDetail, top, c, q, 2.3f, .06f, Frame, D4);
    }

    // An access hatch: a frame, a panel, a recessed handle, four bolts and an amber tag
    private void Hatch(float top, Vector3 c, Quaternion q)
    {
        FloorPiece(deckDetail, top, c, q, 1.6f, 1.6f, Frame, D1);
        FloorPiece(deckDetail, top, c, q, 1.4f, 1.4f, DeckWorn, D2);
        FloorPiece(deckDetail, top, c + q * new Vector3(0f, 0f, -.35f), q, .5f, .1f, HullDark, D3);
        FloorPiece(deckDetail, top, c + q * new Vector3(.4f, 0f, .45f), q, .4f, .12f, Amber, D3);
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
                FloorPiece(deckDetail, top, c + q * new Vector3(i * .6f, 0f, j * .6f), q, .09f, .09f, Bolt, D3, true);
    }

    // A replaced deck plate: a different tone of steel with a seam round it and bolts in its corners
    private void WornPlate(float top, Vector3 c, Quaternion q)
    {
        FloorPiece(deckDetail, top, c, q, 2.5f, 2.5f, HullDark, D1);
        FloorPiece(deckDetail, top, c, q, 2.4f, 2.4f, detailRandom.Next(2) == 0 ? DeckWorn : DeckPatch, D2);
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
                FloorPiece(deckDetail, top, c + q * new Vector3(i * 1.05f, 0f, j * 1.05f), q, .08f, .08f, Bolt, D3, true);
    }

    // Thruster scorch: overlapping dark ovals with a darker core on the layer above
    private void ScorchMark(float top, Vector3 c, Quaternion q)
    {
        for (int i = 0; i < 3; i++)
        {
            Vector3 p = c + q * new Vector3(Roll(-.45f, .45f), 0f, Roll(-.35f, .35f));
            FloorPiece(deckDetail, top, p, Quaternion.Euler(0f, Roll(0f, 180f), 0f), Roll(.9f, 1.4f), Roll(.6f, 1f), Scorch, D1, true);
        }
        FloorPiece(deckDetail, top, c, Quaternion.Euler(0f, Roll(0f, 180f), 0f), Roll(.35f, .55f), Roll(.25f, .4f), ScorchCore, D2, true);
    }

    // A pair of cargo tie-down rings: a ring plate with a dark eye
    private void TieDowns(float top, Vector3 c, Quaternion q)
    {
        for (int i = -1; i <= 1; i += 2)
        {
            Vector3 p = c + q * new Vector3(i * .32f, 0f, 0f);
            FloorPiece(deckDetail, top, p, q, .32f, .32f, Amber, D1, true);
            FloorPiece(deckDetail, top, p, q, .16f, .16f, HullDark, D2, true);
        }
    }

    // ---------------------------------------------------------------- walls, blocks and crates

    // The arena's hull walls and blocks (not the command structure, which has its own pass): thin
    // walls get the structure's panel grid (WallDetail), blocks seams, grooves, a kick plate, a coping
    // and a hatch on their long faces. Only pieces standing square to the world (their bounds are
    // their shape).
    private void HullDetail()
    {
        Transform structure = null;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if ((structure = FindNamed(root.transform, "Structure_Prefab")) != null) break;
        var trims = new List<Matrix4x4>();
        foreach (MeshRenderer r in hullRenderers)
        {
            if (r == null || (structure != null && r.transform.IsChildOf(structure)) || !SquareToWorld(r.transform.rotation)) continue;
            Bounds b = r.bounds;
            if (b.size.y < .4f || b.size.x > 40f || b.size.z > 40f) continue;
            if (Mathf.Min(b.size.x, b.size.z) < .7f) WallDetail(b, trims);
            else BlockPanels(b);
        }
        if (trims.Count > 0) Merged("Arena wall trims", PrimitiveType.Cube, trims, Cyan, true);
    }

    private void BlockPanels(Bounds b)
    {
        Vector3 c = b.center, s = b.size;
        void Piece(Color tint, Vector3 at, Vector3 size) => hullDetail.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(at, Quaternion.identity, size));

        Piece(Frame, new Vector3(c.x, b.max.y + .03f, c.z), new Vector3(s.x + .06f, .06f, s.z + .06f));
        foreach (int side in new[] { -1, 1 })
        {
            float zFace = c.z + side * (s.z * .5f + .007f), xFace = c.x + side * (s.x * .5f + .007f);
            if (b.min.y < floor + .1f)
            {
                Piece(Frame, new Vector3(c.x, b.min.y + .15f, zFace + side * .004f), new Vector3(s.x + .03f, .3f, .02f));
                Piece(Frame, new Vector3(xFace + side * .004f, b.min.y + .15f, c.z), new Vector3(.02f, .3f, s.z + .03f));
            }
            for (float y = b.min.y + 1.2f; y < b.max.y - .3f; y += 1.2f)
            {
                Piece(HullDark, new Vector3(c.x, y, zFace), new Vector3(s.x - .04f, .04f, .014f));
                Piece(HullDark, new Vector3(xFace, y, c.z), new Vector3(.014f, .04f, s.z - .04f));
            }
            int bx = Mathf.Max(1, Mathf.RoundToInt(s.x / 2.4f)), bz = Mathf.Max(1, Mathf.RoundToInt(s.z / 2.4f));
            for (int k = 1; k < bx; k++)
                Piece(HullDark, new Vector3(b.min.x + k * s.x / bx, c.y, zFace), new Vector3(.05f, s.y - .1f, .014f));
            for (int k = 1; k < bz; k++)
                Piece(HullDark, new Vector3(xFace, c.y, b.min.z + k * s.z / bz), new Vector3(.014f, s.y - .1f, .05f));
            // A service hatch low on the long faces, with an amber tag
            if (s.y > 1.1f)
            {
                bool alongX = s.x >= s.z;
                float length = alongX ? s.x : s.z;
                if (length < 1.6f) continue;
                Vector3 at = alongX ? new Vector3(c.x + length * .2f, b.min.y + .75f, zFace) : new Vector3(xFace, b.min.y + .75f, c.z + length * .2f);
                Vector3 normal = alongX ? new Vector3(0f, 0f, side) : new Vector3(side, 0f, 0f);
                Piece(HullDark, at + normal * .004f, alongX ? new Vector3(.7f, .6f, .02f) : new Vector3(.02f, .6f, .7f));
                Piece(Amber, at + normal * .008f + Vector3.up * .38f, alongX ? new Vector3(.4f, .07f, .02f) : new Vector3(.02f, .07f, .4f));
            }
        }
    }

    // Small boxes are Y-up, freight and tunnel meshes Z-up. Use their actual horizontal
    // axes for the trim and the contact shadows. Skip tilted or sheared shapes.
    private static bool BoxFrame(BoxCollider box, out Quaternion turn, out Vector3 size)
    {
        Transform t = box.transform;
        Vector3 x = t.TransformVector(Vector3.right * box.size.x);
        Vector3 y = t.TransformVector(Vector3.up * box.size.y);
        Vector3 z = t.TransformVector(Vector3.forward * box.size.z);
        if (Mathf.Abs(z.y) > Mathf.Abs(y.y)) (y, z) = (z, y);
        size = new Vector3(x.magnitude, y.magnitude, z.magnitude);
        turn = Quaternion.identity;
        if (Mathf.Min(size.x, size.z) < .1f || size.y < .1f || Mathf.Abs(y.normalized.y) < .9999f ||
            Mathf.Abs(x.normalized.y) > .001f || Mathf.Abs(z.normalized.y) > .001f ||
            Mathf.Abs(Vector3.Dot(x.normalized, z.normalized)) > .001f) return false;
        turn = Quaternion.LookRotation(Vector3.Cross(x, Vector3.up), Vector3.up);
        return true;
    }

    private void CrateDetail()
    {
        foreach (MeshRenderer r in crateRenderers)
        {
            if (r == null) continue;
            bool tunnel = r.name.StartsWith("Tunnel");
            foreach (BoxCollider box in r.GetComponents<BoxCollider>())
            {
                if (!box.enabled || box.isTrigger || !BoxFrame(box, out Quaternion turn, out Vector3 size)) continue;
                Vector3 center = box.transform.TransformPoint(box.center);
                if (tunnel) AirlockSection(center, turn, size, r.bounds.center);
                else if (Mathf.Min(size.x, size.z) >= .7f && size.y >= .7f && size.x <= 8f && size.z <= 8f)
                    CargoModule(center, turn, size);
            }
        }
    }

    private void CargoModule(Vector3 center, Quaternion turn, Vector3 size)
    {
        Vector3 half = size * .5f;
        Color stripe = center.x < deck.center.x ? Cyan : Amber;
        void Piece(Color tint, Vector3 at, Quaternion angle, Vector3 scale) =>
            hullDetail.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(at, angle, scale));

        Piece(Frame, center + Vector3.up * half.y, turn, new Vector3(size.x + .04f, .036f, size.z + .04f));
        Piece(HullDark, center + Vector3.up * (half.y + .022f), turn, new Vector3(size.x - .22f, .02f, size.z - .22f));
        for (int i = 0; i < 4; i++)
        {
            Quaternion face = turn * Quaternion.Euler(0f, i * 90f, 0f);
            float w = i % 2 == 0 ? size.x : size.z;
            float depth = i % 2 == 0 ? half.z : half.x;
            Vector3 P(float u, float y, float offset) => center + face * new Vector3(u, y, depth + offset);

            // Diagonal corner guard, recessed light channel and a colour-coded latch.
            Piece(Frame, P(w * .5f - .036f, 0f, -.036f), face * Quaternion.Euler(0f, 45f, 0f),
                new Vector3(.14f, size.y, .075f));
            Piece(HullDark, P(0f, half.y - .16f, .006f), face, new Vector3(w - .2f, .16f, .02f));
            AddBox(detailLamps, P(0f, half.y - .16f, .02f), face, new Vector3(w * .49f, .055f, .018f));
            // Large freight pods have a split door on the long faces and a
            // louvred service panel on the ends. Keep both between the straps.
            if (w >= 2.2f && size.y >= 1.8f)
            {
                float span = w - 1.04f;
                float height = size.y - .83f;
                Piece(HullDark, P(0f, -.04f, .006f), face, new Vector3(span, height, .02f));
                if (w >= Mathf.Max(size.x, size.z))
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float mid = side * span * .25f;
                        Piece(Hull, P(mid, -.04f, .021f), face, new Vector3(span * .5f - .08f, height - .12f, .016f));
                        Piece(stripe, P(mid, height * .5f - .24f, .036f), face,
                            new Vector3(span * .5f - .16f, .12f, .016f));
                    }
                }
                else
                {
                    for (int row = -2; row <= 2; row++)
                        Piece(Frame, P(0f, -.04f + row * height * .16f, .022f), face,
                            new Vector3(span - .18f, height * .075f, .018f));
                }
                Piece(stripe, P(0f, -.04f, .046f), face, new Vector3(.38f, .13f, .018f));
            }
            else
            {
                Piece(HullDark, P(0f, -.04f, .006f), face, new Vector3(.36f, .18f, .02f));
                Piece(stripe, P(0f, -.04f, .021f), face, new Vector3(.23f, .06f, .02f));
            }
            if (size.y < 1.4f || w < 1.4f) continue;
            for (int side = -1; side <= 1; side += 2)
            {
                float u = side * (w * .5f - .26f);
                Piece(Frame, P(u, -.13f, .007f), face, new Vector3(.14f, size.y - .3f, .024f));
                Piece(stripe, P(u, -.24f, .026f), face, new Vector3(.14f, .35f, .018f));
            }
        }
    }

    // The lintel and each jamb have separate boxes. Leave the opening clear.
    private void AirlockSection(Vector3 center, Quaternion turn, Vector3 size, Vector3 tunnelCenter)
    {
        bool lintel = size.y < .5f;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 end = center + turn * Vector3.forward * (side * size.z * .5f);
            hullDetail.Add(PrimitiveType.Cube, Hull, Matrix4x4.TRS(end, turn, new Vector3(size.x, size.y, .032f)));
            Vector3 inset = end + turn * Vector3.forward * (side * .022f);
            if (lintel) AddBox(detailLamps, inset, turn, new Vector3(size.x * .72f, .08f, .018f));
            else hullDetail.Add(PrimitiveType.Cube, Amber, Matrix4x4.TRS(inset, turn, new Vector3(size.x * .6f, size.y * .66f, .02f)));
        }
        if (!lintel)
        {
            // Only the outside of each jamb gets a thermal shield. The bore stays clear.
            if (size.z < 2f || size.y < 1.4f) return;
            float outward = Mathf.Sign(Vector3.Dot(center - tunnelCenter, turn * Vector3.right));
            void Shield(Color tint, float y, float z, float offset, float h, float length)
            {
                Vector3 p = center + turn * new Vector3(outward * (size.x * .5f + offset), y, z);
                hullDetail.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(p, turn, new Vector3(.024f, h, length)));
            }

            float bay = size.z / 3f;
            for (int i = -1; i <= 1; i++)
            {
                Shield(Frame, 0f, i * bay, .006f, size.y - .34f, bay - .1f);
                Shield(Hull, 0f, i * bay, .024f, size.y - .5f, bay - .26f);
                Shield(Amber, size.y * .5f - .43f, i * bay, .042f, .14f, bay - .26f);
            }
            return;
        }
        for (int i = -1; i <= 1; i++)
            AddBox(detailLamps, center + turn * new Vector3(0f, -size.y * .5f, i * size.z * .32f),
                turn, new Vector3(size.x * .55f, .028f, .12f));
    }

    // ---------------------------------------------------------------- outer deck and far out

    // Cable trays along the north and south edges of the outer deck, between the railing and the rim:
    // three conduits on a low tray, clamped every 3 m, with a junction box and a status lamp every 12 m
    private void CableTrays(Rect arena)
    {
        foreach (int side in new[] { -1, 1 })
        {
            float z = side < 0 ? deck.yMin + 2.2f : deck.yMax - 2.2f;
            if (side < 0 ? z > arena.yMin - 1f : z < arena.yMax + 1f) continue;
            float x0 = deck.xMin + 2.5f, x1 = deck.xMax - 2.5f, length = x1 - x0, mid = (x0 + x1) * .5f;
            hullDetail.Add(PrimitiveType.Cube, HullDark, Matrix4x4.TRS(At(mid, .03f, z), Quaternion.identity, new Vector3(length, .06f, .62f)));
            for (int k = -1; k <= 1; k++)
                hullDetail.Add(PrimitiveType.Cylinder, k == 0 ? Amber : Frame,
                    Matrix4x4.TRS(At(mid, .12f, z + k * .17f), Quaternion.Euler(0f, 0f, 90f), new Vector3(.12f, length * .5f, .12f)));
            for (float x = x0 + 1.5f; x < x1; x += 3f)
                hullDetail.Add(PrimitiveType.Cube, Frame, Matrix4x4.TRS(At(x, .13f, z), Quaternion.identity, new Vector3(.08f, .2f, .66f)));
            for (float x = x0 + 6f; x < x1 - 3f; x += 12f)
            {
                hullDetail.Add(PrimitiveType.Cube, Hull, Matrix4x4.TRS(At(x, .3f, z), Quaternion.identity, new Vector3(.7f, .5f, .55f)));
                hullDetail.Add(PrimitiveType.Cube, HullDark, Matrix4x4.TRS(At(x, .3f, z + side * .28f), Quaternion.identity, new Vector3(.5f, .3f, .02f)));
                detailLamps.Add(Matrix4x4.TRS(At(x + .2f, .45f, z + side * .29f), Quaternion.identity, new Vector3(.12f, .06f, .02f)));
            }
        }
    }

    // A few satellites and drifting debris far out, kept 18 degrees from the Moon and the ring
    // station so the skyline's landmarks stay clean
    private void DistantTraffic()
    {
        Vector3 centre = At(deck.center.x, 0f, deck.center.y);
        bool Clear(Vector3 dir) =>
            (moonDirection == Vector3.zero || Vector3.Angle(dir, moonDirection) > 18f) &&
            (stationDirection == Vector3.zero || Vector3.Angle(dir, stationDirection) > 18f);
        Vector3 Direction(float minUp, float maxUp)
        {
            for (int i = 0; i < 20; i++)
            {
                float yaw = Roll(0f, 360f), up = Roll(minUp, maxUp);
                Vector3 dir = Quaternion.Euler(-up, yaw, 0f) * Vector3.forward;
                if (Clear(dir)) return dir;
            }
            return Vector3.up;
        }

        for (int i = 0; i < 5; i++)
        {
            Vector3 p = centre + Direction(8f, 38f) * Roll(170f, 300f);
            Quaternion q = Quaternion.Euler(Roll(-30f, 30f), Roll(0f, 360f), Roll(-40f, 40f));
            float k = Roll(.8f, 1.3f);
            void Piece(PrimitiveType type, Color tint, Vector3 local, Vector3 size, Quaternion? turn = null)
                => farDetail.Add(type, tint, Matrix4x4.TRS(p + q * (local * k), q * (turn ?? Quaternion.identity), size * k));
            bool gold = i % 2 == 0;
            Piece(PrimitiveType.Cube, gold ? FoilGold : Hull, Vector3.zero, new Vector3(3f, 3f, 4.2f));
            Piece(PrimitiveType.Cube, HullDark, new Vector3(0f, 0f, 2.3f), new Vector3(2f, 2f, .4f));
            foreach (int s in new[] { -1, 1 })
            {
                Piece(PrimitiveType.Cylinder, Frame, new Vector3(s * 3.2f, 0f, 0f), new Vector3(.25f, 1.8f, .25f), Quaternion.Euler(0f, 0f, 90f));
                Piece(PrimitiveType.Cube, Solar, new Vector3(s * 9.5f, 0f, 0f), new Vector3(10f, .15f, 3.4f));
                Piece(PrimitiveType.Cube, Frame, new Vector3(s * 9.5f, 0f, 0f), new Vector3(10.2f, .1f, .2f));
            }
            Piece(PrimitiveType.Cylinder, Hull, new Vector3(0f, 2.6f, 0f), new Vector3(3.2f, .15f, 3.2f));
            Piece(PrimitiveType.Cylinder, Frame, new Vector3(0f, 1.9f, 0f), new Vector3(.2f, .5f, .2f));
        }
        for (int i = 0; i < 14; i++)
        {
            Vector3 p = centre + Direction(-25f, 30f) * Roll(110f, 220f);
            Quaternion q = Quaternion.Euler(Roll(0f, 360f), Roll(0f, 360f), Roll(0f, 360f));
            Color tint = i % 3 == 0 ? FoilGold : i % 3 == 1 ? Frame : HullDark;
            farDetail.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(p, q, new Vector3(Roll(.8f, 3f), Roll(.3f, 1.2f), Roll(.8f, 2.5f))));
            if (i % 2 == 0)
                farDetail.Add(PrimitiveType.Cube, Solar, Matrix4x4.TRS(p + q * new Vector3(1.6f, 0f, 0f), q * Quaternion.Euler(0f, 0f, 25f), new Vector3(2.4f, .08f, 1.4f)));
        }
    }
}
