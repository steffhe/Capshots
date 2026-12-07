// Local, static aerospace landmarks for Downtown. Each roof, board and spacecraft uses
// its own frame, then joins the surrounding landmark's material batches.
using UnityEngine;

public partial class TownOutskirts
{
    private static readonly Vector3 NorthBoard = new Vector3(13f, 0f, 124f);
    private static readonly Vector3 WestBoard = new Vector3(-83f, 0f, 11f);
    private static readonly Vector3 SouthBoard = new Vector3(-15f, 0f, -66f);
    private static readonly Color Bronze = Hex(0x9B8168);
    internal const string ReflectorKey = "DowntownTelemetryReflector";
    private Mesh reflector;
    private bool ownsReflector;

    private static bool NearBoard(Vector2 p)
    {
        return Near(p, NorthBoard) || Near(p, WestBoard) || Near(p, SouthBoard);

        static bool Near(Vector2 point, Vector3 board)
            => (point - new Vector2(board.x, board.z)).sqrMagnitude < 20f * 20f;
    }

    private void Beam(Vector3 a, Vector3 b, float width, Color tint)
    {
        Vector3 d = b - a;
        Add(PrimitiveType.Cube, tint, (a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, d),
            new Vector3(width, d.magnitude, width));
    }

    private void BuildCommunicationsCentre()
    {
        Vector3 at = new Vector3(CivicLots[2].x, 0f, CivicLots[2].y);
        Quaternion q = Quaternion.LookRotation(new Vector3(Centre.x - at.x, 0f, Centre.y - at.z));
        Box(Haze, at, q, Vector3.zero, new Vector3(27f, 13f, 17f));
        Box(Deep, at, q, Vector3.up * 13f, new Vector3(28f, 0.7f, 18f));
        Box(Light, at, q, Vector3.up * 13.7f, new Vector3(20f, 4f, 13f));
        for (int row = 0; row < 3; row++)
        {
            float y = 1.5f + row * 3.8f;
            for (int bay = -2; bay <= 2; bay++)
                Box(Navy, at, q, new Vector3(bay * 5.2f, y, 8.5f), new Vector3(4.6f, 2.6f, 0.2f));
            for (int side = -1; side <= 1; side += 2)
                Box(Navy, at, q, new Vector3(side * 13.5f, y, 0f), new Vector3(0.2f, 2.6f, 15f));
        }
        FacadeSign(at, q, new Vector3(0f, 15.7f, 6.5f), 16f, 2.7f, "MOONLINK", Teal);
        Vector3 deck = at + Vector3.up * 17.7f;
        Vector3 mount = deck + q * Vector3.left * 4f;
        Box(Deep, mount, q, Vector3.zero, new Vector3(5f, 0.45f, 4f));
        Vector3 hub = mount + Vector3.up * 4.4f;
        for (int side = -1; side <= 1; side += 2)
            Beam(mount + q * new Vector3(side * 1.8f, 0.45f, 0f), hub, 0.48f, Steel);
        Dish(hub, q * Quaternion.Euler(-32f, -18f, 0f), 3.8f);
        EquipmentCabinet(deck + q * Vector3.right * 3f, q);
        TelemetryMast(deck + q * new Vector3(7f, 0f, -3f), q, 5f);
        geometry.Flush(this, "Moonlink communications centre");
    }

    private void EquipmentCabinet(Vector3 basePoint, Quaternion q)
    {
        AddServiceAsset(geometry, ServiceAsset.AvionicsCabinet, basePoint, q, 1.12f);
        AddServiceAsset(geometry, ServiceAsset.CoolingRack, basePoint + q * new Vector3(2.1f, 0f, -0.7f), q, 1.08f);
    }

    internal void AddRoofAerial(Vector3 foot, Quaternion facing)
    {
        TelemetryMast(foot, facing, 2.4f);
        geometry.Flush(this, "Downtown rooftop aerial");
    }

    private void TelemetryMast(Vector3 foot, Quaternion q, float height)
    {
        Box(Slate, foot, q, Vector3.zero, new Vector3(2.5f, 0.3f, 2.5f));
        Box(Steel, foot, q, Vector3.up * 0.3f, new Vector3(0.32f, height, 0.32f));
        for (int i = 0; i < 3; i++)
        {
            Quaternion radial = q * Quaternion.Euler(0f, i * 120f, 0f);
            Beam(foot + radial * new Vector3(0f, 0.3f, 1.2f), foot + Vector3.up * (height * 0.65f), 0.14f, Steel);
        }
        // Directional Yagi array on a horizontal boom.
        Box(Deep, foot, q, new Vector3(0f, height, 0.55f), new Vector3(0.18f, 0.18f, 3.5f));
        for (int i = 0; i < 4; i++)
            Box(Haze, foot, q, new Vector3(0f, height + 0.18f, -0.85f + i * 0.95f), new Vector3(2.2f - i * 0.28f, 0.13f, 0.13f));
    }

    private void SolarRack(Vector3 foot, Quaternion q)
    {
        Quaternion tilt = q * Quaternion.Euler(-18f, 0f, 0f);
        Vector3 center = foot + Vector3.up * 1.1f;
        for (int side = -1; side <= 1; side += 2)
        for (int end = -1; end <= 1; end += 2)
        {
            Vector3 joint = center + tilt * new Vector3(side * 2.6f, 0f, end * 1.2f);
            Beam(new Vector3(joint.x, foot.y, joint.z), joint, 0.18f, Steel);
        }
        SolarPanel(center, tilt, 6.4f, 3f, 3);
    }

    // The steel backsheet remains visible in the gaps between photovoltaic modules.
    private void SolarPanel(Vector3 center, Quaternion frame, float width, float depth, int columns)
    {
        Add(PrimitiveType.Cube, Steel, center, frame, new Vector3(width, 0.13f, depth));
        for (int i = 0; i < columns; i++)
        for (int j = -1; j <= 1; j += 2)
        {
            Vector3 offset = new Vector3(((i + 0.5f) / columns - 0.5f) * width, 0f, j * depth * 0.245f);
            // Cells protrude on both sides so the wing also reads from below.
            Add(PrimitiveType.Cube, Navy, center + frame * offset, frame,
                new Vector3(width / columns * 0.91f, 0.21f, depth * 0.43f));
        }
    }

    private void Dish(Vector3 hub, Quaternion facing, float radius)
    {
        if (reflector == null)
        {
            reflector = ProceduralAssets.Mesh(ReflectorKey);
            ownsReflector = reflector == null;
            if (ownsReflector) reflector = MakeDowntownReflector();
        }
        geometry.Add(reflector, Light, Matrix4x4.TRS(hub, facing, Vector3.one * radius));
        Vector3 feed = hub + facing * Vector3.forward * (radius / 1.2f);
        for (int i = 0; i < 3; i++)
        {
            float angle = i * Mathf.PI * 2f / 3f;
            Vector3 rim = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0.3f);
            Beam(hub + facing * rim * radius, feed, 0.055f * radius, Steel);
        }
        Add(PrimitiveType.Cube, Deep, feed, facing, Vector3.one * (0.2f * radius));
    }

    internal static Mesh MakeDowntownReflector() => ReflectorMesh(ReflectorKey, 1f, 0.3f, 0.035f, 3, 12);

    private Transform passingSatellite;
    private Vector3 satelliteStart;
    private void LateUpdate()
    {
        if (passingSatellite == null) return;
        float t = GameSettings.ReducedMotion ? 0f : Time.time;
        passingSatellite.localPosition = satelliteStart + new Vector3(Mathf.Sin(t * .024f) * 19f, Mathf.Sin(t * .019f) * 3.5f, Mathf.Cos(t * .024f) * 2f - 2f);
    }

    private void BuildSatellite()
    {
        // North boulevard: high enough to clear the roofline but inside the default 70-degree view.
        Vector3 bus = new Vector3(17f, 88f, 229f);
        Quaternion q = Quaternion.Euler(16f, -12f, -15f);
        Add(PrimitiveType.Cube, Deep, bus, q, new Vector3(4.3f, 2.4f, 2.6f));
        for (int end = -1; end <= 1; end += 2)
        {
            Add(PrimitiveType.Cube, Light, bus + q * Vector3.right * (end * 1.45f), q, new Vector3(1.05f, 2.6f, 2.8f));
            Add(PrimitiveType.Cube, Steel, bus + q * Vector3.right * (end * 2.75f), q, new Vector3(1.6f, 0.42f, 0.42f));
            SolarPanel(bus + q * Vector3.right * (end * 6.8f), q * Quaternion.Euler(60f, 0f, 0f), 6.8f, 3.9f, 3);
        }
        Add(PrimitiveType.Cube, Bronze, bus + q * new Vector3(0f, 0f, -1.34f), q, new Vector3(1.5f, 1.9f, 0.2f));
        Vector3 hub = bus + q * new Vector3(-0.5f, 1.9f, -0.5f);
        Beam(bus + q * Vector3.up, hub, 0.34f, Steel);
        Dish(hub, q * Quaternion.Euler(-20f, 155f, 0f), 1.35f);
        Beam(bus + q * Vector3.down, bus + q * new Vector3(0.7f, -3f, 0f), 0.17f, Haze);
        // The landmark geometry is already batched by material. Move that small group as a
        // unit instead of animating the individual panels or adding particles.
        int before = transform.childCount;
        geometry.Flush(this, "Northern orbital platform");
        var group = new GameObject("Passing orbital satellite").transform;
        group.SetParent(transform, false);
        for (int i = transform.childCount - 2; i >= before; i--)
            transform.GetChild(i).SetParent(group, true);
        passingSatellite = group;
        satelliteStart = group.localPosition;
    }

    private void FacadeSign(Vector3 at, Quaternion q, Vector3 wall, float width, float height, string title, Color accent)
    {
        Vector3 center = at + q * (wall + Vector3.forward * 0.09f);
        Add(PrimitiveType.Cube, Deep, center, q, new Vector3(width, height, 0.18f));
        Add(PrimitiveType.Cube, accent, center + q * new Vector3(width * 0.47f, 0f, 0.12f), q,
            new Vector3(width * 0.025f, height * 0.66f, 0.08f));
        DowntownDistrict.WorldLabel(transform, title, center + q * new Vector3(-width * 0.02f, 0f, 0.16f),
            q * Quaternion.Euler(0f, 180f, 0f), width * 0.86f, height * 0.82f);
    }

    private enum BoardArt { Launcher, Relay, Lander }

    private void BuildBillboard(Vector3 at, float yaw, string headline, string subhead, Color accent, BoardArt art)
    {
        Quaternion q = Quaternion.Euler(0f, yaw, 0f);
        for (int side = -1; side <= 1; side += 2)
            Box(Steel, at, q, new Vector3(side * 4f, 0f, 0f), new Vector3(0.65f, 16f, 0.65f));
        Box(Steel, at, q, new Vector3(0f, 14f, 0.35f), new Vector3(14f, 5.8f, 0.5f));
        Box(Deep, at, q, new Vector3(0f, 14.15f, 0.64f), new Vector3(13.7f, 5.5f, 0.16f));
        Box(accent, at, q, new Vector3(4.7f, 14.4f, 0.76f), new Vector3(3.8f, 5f, 0.12f));
        Quaternion reader = q * Quaternion.Euler(0f, 180f, 0f);
        Vector3 copy = at + q * new Vector3(-2.1f, 17.55f, 0.85f);
        DowntownDistrict.WorldLabel(transform, headline, copy, reader, 8.8f, 2.1f);
        DowntownDistrict.WorldLabel(transform, subhead, copy - Vector3.up * 1.75f, reader, 8.5f, 0.85f);
        DrawEmblem(at + q * new Vector3(4.7f, 16.85f, 0.85f), q, art);
        geometry.Flush(this, headline + " billboard");
    }

    private void DrawEmblem(Vector3 icon, Quaternion q, BoardArt art)
    {
        if (art == BoardArt.Lander)
        {
            Add(PrimitiveType.Cube, Haze, icon, q, new Vector3(1.45f, 0.95f, 0.09f));
            Add(PrimitiveType.Cube, Light, icon + q * Vector3.up * 0.7f, q, new Vector3(0.85f, 0.5f, 0.09f));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 foot = icon + q * new Vector3(side * 1.15f, -1.02f, 0f);
                Beam(icon + q * new Vector3(side * 0.61f, -0.4f, 0f), foot, 0.12f, Haze);
                Add(PrimitiveType.Cube, Light, foot, q, new Vector3(0.56f, 0.13f, 0.14f));
            }
            return;
        }
        bool rocket = art == BoardArt.Launcher;
        Quaternion diagonal = q * Quaternion.Euler(0f, 0f, rocket ? 28f : -22f);
        Add(PrimitiveType.Cube, Light, icon, diagonal, new Vector3(0.68f, rocket ? 2.8f : 1.2f, 0.09f));
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 offset = rocket ? new Vector3(side * 0.46f, -0.7f, 0f) : new Vector3(side * 1.03f, 0f, 0f);
            Vector3 size = rocket ? new Vector3(0.22f, 1.2f, 0.1f) : new Vector3(1.05f, 0.7f, 0.1f);
            Add(PrimitiveType.Cube, Haze, icon + diagonal * offset, diagonal, size);
        }
    }
}
