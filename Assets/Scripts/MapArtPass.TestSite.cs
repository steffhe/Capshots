using UnityEngine;

// Test Site 07 sector identity (runs on every peer at scene load, cosmetic only, no colliders):
// each lane has its own colour and number, 1 Gardens (west, green), 2 Test Range (centre, amber),
// 3 Signals (east, violet). Numbered sector pylons at spawn exits and the courtyard (kept 3 m from
// the town's signs), lane bands and big painted numbers on the streets, spawn exit chevrons and a
// rooftop sector board (number and name) on the diner and the radio workshop. Placed for the south
// half and turned 180 degrees about the centre (60, 45) for the north, like the map. Ground spots
// are found by raycast and skipped or nudged when a prop is in the way. One never-culled batch, so
// the sectors read from a distance.
public sealed partial class MapArtPass
{
    private static readonly Color[] SectorColors =
    {
        new Color(.36f, .66f, .33f),
        new Color(.95f, .70f, .20f),
        new Color(.56f, .42f, .78f),
    };
    private static readonly string[] SectorNames = { "GARDENS", "TEST RANGE", "SIGNALS" };
    private readonly StaticGeometry sectorIdentity = new();
    private readonly System.Collections.Generic.List<Bounds> signs = new();

    private static int Sector(float x) => x < 36.5f ? 0 : x > 83.5f ? 2 : 1;

    private void BuildTestSiteSectors()
    {
        // TestSiteRoutes moves props in Manager.Awake; see them before testing for clearance
        Physics.SyncTransforms();
        // Keep pylons out of the way of the town's own signs (diner, radio, welcome sign)
        signs.Clear();
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        foreach (Transform t in root.GetComponentsInChildren<Transform>(false))
        {
            if (!t.name.Contains("Sign") || t.name.StartsWith("District Sign", System.StringComparison.Ordinal)) continue;
            Renderer[] parts = t.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0) continue;
            Bounds b = parts[0].bounds;
            foreach (Renderer r in parts) b.Encapsulate(r.bounds);
            signs.Add(b);
        }
        for (int half = 0; half < 2; half++)
        {
            bool turned = half == 1;
            Vector3 P(float x, float z) => turned ? new Vector3(120f - x, 0f, 90f - z) : new Vector3(x, 0f, z);
            float Yaw(float yaw) => turned ? yaw + 180f : yaw;

            // Pylons: spawn exits, street lane crossings, courtyard corners, the gardens corridor
            // (none at the street crossings: the diner and radio lane signs stand there, and the lane
            // bands already mark the crossing)
            foreach (var (x, z) in new[] { (34.6f, 4.5f), (85.4f, 4.5f), (52.2f, 23.4f),
                         (40.5f, 36.5f), (79.5f, 36.5f), (31.2f, 22.5f) })
                SectorPylon(P(x, z), Yaw(0f));

            // Lane bands across the street where the lanes meet
            foreach (float x in new[] { 36.5f, 83.5f })
                for (int side = -1; side <= 1; side += 2)
                {
                    float bx = x + side * .3f;
                    Vector3 c = P(bx, 29.5f);
                    FloorPaint(c, Yaw(0f), new Vector2(.5f, 6.6f), SectorColors[Sector(c.x)]);
                }

            // Painted sector numbers on the street and the garage apron
            foreach (var (x, z) in new[] { (22f, 29.5f), (61.5f, 29.5f), (100f, 31f) })
                FloorNumber(P(x, z), Yaw(0f));

            // Spawn exit chevrons pointing to each lane
            foreach (var (x, z, yaw) in new[] { (37.5f, 8f, -90f), (60f, 11.2f, 0f), (82.5f, 8f, 90f) })
            {
                Vector3 c = P(x, z);
                Chevron(c, Yaw(yaw), SectorColors[Sector(c.x)]);
            }
        }

        // Rooftop sector boards on the two landmarks (roof tops from the TestSite07 building styles)
        RoofBoard(new Vector3(23f, 7.1f, 42f), 0);
        RoofBoard(new Vector3(97f, 10.1f, 48f), 2);
        sectorIdentity.Flush(this, "Test Site sector identity");
    }

    private static bool Ground(Vector3 p, out float y)
    {
        y = 0f;
        if (!Physics.Raycast(new Vector3(p.x, 15f, p.z), Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.point.y > .35f || hit.normal.y < .95f) return false;
        y = hit.point.y < .05f ? .034f : hit.point.y + .012f;
        return true;
    }

    private static bool Clear(Vector3 p) =>
        !Physics.CheckBox(new Vector3(p.x, 2.9f, p.z), new Vector3(.6f, 2.5f, .6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);

    // At least 3 m (flat) from any sign, so a pylon never stands in front of one
    private bool AwayFromSigns(Vector3 p)
    {
        foreach (Bounds b in signs)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(p.x - b.center.x) - b.extents.x);
            float dz = Mathf.Max(0f, Mathf.Abs(p.z - b.center.z) - b.extents.z);
            if (dx * dx + dz * dz < 9f) return false;
        }
        return true;
    }

    private void FloorPaint(Vector3 c, float yaw, Vector2 size, Color color)
    {
        if (!Ground(c, out float y)) return;
        Part(sectorIdentity, color, new Vector3(c.x, y - .006f, c.z), Quaternion.Euler(0f, yaw, 0f), new Vector3(size.x, .012f, size.y));
    }

    private void FloorNumber(Vector3 c, float yaw)
    {
        if (!Ground(c, out float y)) return;
        int sector = Sector(c.x);
        var text = DowntownDistrict.WorldLabel(transform, (sector + 1).ToString(), new Vector3(c.x, y + .004f, c.z),
            Quaternion.Euler(90f, yaw, 0f), 3.2f, 4.2f);
        text.color = new Color(SectorColors[sector].r, SectorColors[sector].g, SectorColors[sector].b, .85f);
    }

    private void Chevron(Vector3 c, float yaw, Color color)
    {
        if (!Ground(c, out float y)) return;
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        for (int i = 0; i < 2; i++)
        {
            Vector3 tip = c + q * new Vector3(0f, 0f, i * 1.1f);
            for (int side = -1; side <= 1; side += 2)
                Part(sectorIdentity, color, new Vector3(tip.x, y - .006f, tip.z) + q * new Vector3(side * .55f, 0f, -.45f),
                    q * Quaternion.Euler(0f, -side * 45f, 0f), new Vector3(.32f, .012f, 1.5f));
        }
    }

    private void SectorPylon(Vector3 p, float yaw)
    {
        // Nudge up to 2 m off the spot when a prop or wall is there
        Vector3 spot = p; bool found = false;
        foreach (var o in new[] { Vector2.zero, new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f),
                     new Vector2(2f, 0f), new Vector2(-2f, 0f), new Vector2(0f, 2f), new Vector2(0f, -2f) })
        {
            spot = p + new Vector3(o.x, 0f, o.y);
            if (Ground(spot, out _) && Clear(spot) && AwayFromSigns(spot)) { found = true; break; }
        }
        if (!found) return;
        Ground(spot, out float y); y -= .034f;
        int sector = Sector(spot.x);
        Color color = SectorColors[sector];
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        Part(sectorIdentity, Deep, new Vector3(spot.x, y + .15f, spot.z), q, new Vector3(.7f, .3f, .7f));
        Part(sectorIdentity, Steel, new Vector3(spot.x, y + 2.3f, spot.z), q, new Vector3(.18f, 4.2f, .18f));
        Part(sectorIdentity, color, new Vector3(spot.x, y + 1.3f, spot.z), q, new Vector3(.22f, .5f, .22f));
        Vector3 head = new Vector3(spot.x, y + 4.2f, spot.z);
        Part(sectorIdentity, color, head, q, new Vector3(1.5f, 1.3f, .14f));
        Part(sectorIdentity, Ink, head + q * new Vector3(0f, .12f, 0f), q, new Vector3(1.3f, 1f, .16f));
        for (int face = 0; face < 2; face++)
        {
            Quaternion r = q * Quaternion.Euler(0f, face * 180f, 0f);
            Vector3 front = head + r * new Vector3(0f, 0f, -.085f);
            DowntownDistrict.WorldLabel(transform, (sector + 1).ToString(), front + Vector3.up * .17f, r, 1.1f, .8f).color = color;
        }
    }

    private void RoofBoard(Vector3 roof, int sector)
    {
        Color color = SectorColors[sector];
        Quaternion q = Quaternion.identity;
        for (int side = -1; side <= 1; side += 2)
            Part(sectorIdentity, Steel, roof + new Vector3(side * 1.6f, .8f, 0f), q, new Vector3(.16f, 1.6f, .16f));
        Vector3 board = roof + new Vector3(0f, 2.6f, 0f);
        Part(sectorIdentity, color, board, q, new Vector3(4.4f, 2.2f, .18f));
        Part(sectorIdentity, Ink, board, q, new Vector3(4.0f, 1.8f, .2f));
        for (int face = 0; face < 2; face++)
        {
            Quaternion r = Quaternion.Euler(0f, face * 180f, 0f);
            Vector3 front = board + r * new Vector3(0f, 0f, -.11f);
            DowntownDistrict.WorldLabel(transform, (sector + 1).ToString(), front + r * new Vector3(-1.3f, 0f, 0f), r, 1.2f, 1.5f).color = color;
            DowntownDistrict.WorldLabel(transform, SectorNames[sector], front + r * new Vector3(.55f, 0f, 0f), r, 2.6f, .5f);
        }
    }
}
