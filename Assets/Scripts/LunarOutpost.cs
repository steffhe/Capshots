using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Cosmetic identity of Lunar Outpost (the Prototype scene). The generated arena stays the
// source of truth for all cover, collision, spawning and navigation. The side lanes have their own
// colour and signs: west the research wing (teal), east the excavation lane (amber hazard slats). Dress its surfaces and
// put the large station infrastructure outside the 41 m edge; nothing here has a collider. Floor, cover,
// wall and outskirts detail (surface variation, contact shading, props) is in LunarOutpost.Detail.cs.
public sealed partial class LunarOutpost : SetDressing
{
    private static readonly Color Hull = new Color(0.78f, 0.82f, 0.86f);
    private static readonly Color Frame = new Color(0.37f, 0.44f, 0.52f);
    private static readonly Color Ink = new Color(0.14f, 0.19f, 0.25f);
    private static readonly Color Glass = new Color(0.22f, 0.35f, 0.46f);
    private static readonly Color Solar = new Color(0.13f, 0.23f, 0.38f);
    private static readonly Color SolarAlt = new Color(0.19f, 0.30f, 0.44f);
    private static readonly Color Thermal = new Color(0.67f, 0.52f, 0.34f);
    private static readonly Color Lamp = new Color(0.78f, 0.86f, 0.92f);
    private static readonly Color PaintWhite = new Color(0.71f, 0.76f, 0.81f);
    // Lane identity: the west side lane is the research wing, the east one the excavation lane
    private static readonly Color Research = new Color(0.36f, 0.75f, 0.78f);
    private static readonly Color Hazard = new Color(0.86f, 0.62f, 0.18f);
    private readonly Dictionary<(PrimitiveType, Color, bool, bool), List<Matrix4x4>> batches = new();
    private readonly List<Mesh> ownedMeshes = new();
    private readonly StaticGeometry serviceYard = new();

    public static void Build(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.GetComponent<LunarOutpost>() != null) return;
        var go = new GameObject("Lunar Outpost Dressing");
        SceneManager.MoveGameObjectToScene(go, scene);
        var station = go.AddComponent<LunarOutpost>();
        station.BuildArena();
        station.BuildArenaDetail();
        station.BuildInteriorSystems();
        // Separate zones keep bounds tight for camera frustum culling.
        foreach (int side in new[] { -1, 1 })
        {
            station.BuildHabitat(side);
            station.Flush("Habitat " + side);
            station.BuildPower(side);
            station.Flush("Power " + side);
            station.BuildLanding(side);
            station.Flush("Landing " + side);
            station.BuildServiceYard(side);
            station.serviceYard.Flush(station, "Lunar engineering yard " + side);
            station.BuildOutskirts(side);
            station.Flush("Outskirts " + side);
        }
    }

    private void Add(PrimitiveType type, Vector3 p, Vector3 size, Color color, Quaternion rotation,
        bool lit = false, bool shadows = false)
    {
        var key = (type, color, lit, shadows);
        if (!batches.TryGetValue(key, out var list)) batches[key] = list = new List<Matrix4x4>();
        list.Add(Matrix4x4.TRS(p, rotation, size));
    }

    private void Box(Vector3 p, Vector3 size, Color color, bool lit = false, bool shadows = false)
        => Add(PrimitiveType.Cube, p, size, color, Quaternion.identity, lit, shadows);

    private void Cylinder(Vector3 p, Vector3 size, Color color, Quaternion rotation, bool shadows = false)
        => Add(PrimitiveType.Cylinder, p, size, color, rotation, false, shadows);

    private void Beam(Vector3 a, Vector3 b, float width, Color color)
    {
        Vector3 delta = b - a;
        Add(PrimitiveType.Cube, (a + b) * 0.5f, new Vector3(width, delta.magnitude, width),
            color, Quaternion.FromToRotation(Vector3.up, delta));
    }

    private void Flush(string zone)
    {
        int i = 0;
        foreach (var batch in batches)
        {
            var (type, color, lit, shadows) = batch.Key;
            Renderer r = Merged(zone + " " + ++i, type, batch.Value, color, lit);
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            Mesh mesh = r.GetComponent<MeshFilter>().sharedMesh;
            ownedMeshes.Add(mesh);
            mesh.UploadMeshData(true);
        }
        batches.Clear();
    }

    private void OnDestroy()
    {
        serviceYard.Release();
        foreach (Mesh mesh in ownedMeshes)
            if (mesh != null) Destroy(mesh);
    }

    // A face-mounted label, with its physical bounds authored in metres. TMP faces local -Z.
    private void Sign(string label, Vector3 p, float yaw, float width, float height, Color color)
    {
        var go = new GameObject("Station Sign " + label);
        go.transform.SetParent(transform, false);
        go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, yaw, 0f));
        var text = go.AddComponent<TextMeshPro>();
        UITheme.SetWorldFont(text);
        text.text = label;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.fontSizeMax = height * 10f;
        text.fontSizeMin = height * 0.5f;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Truncate;
        text.color = color;
        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    private void BuildArena()
    {
        // The lane walls are at x = +/-14, faces +/-13.5 and +/-14.5; each has three
        // 14 m segments. Surface trim is only centimetres proud of existing solid faces.
        foreach (int side in new[] { -1, 1 })
        {
            foreach (float center in new[] { -17f, 0f, 17f })
            {
                foreach (int face in new[] { -1, 1 })
                {
                    float x = side * 14f + face * 0.5f;
                    Box(new Vector3(x + face * 0.014f, 0.23f, center), new Vector3(0.028f, 0.34f, 13.8f), Frame);
                    Box(new Vector3(x + face * 0.014f, 4.15f, center), new Vector3(0.028f, 0.34f, 13.8f), Ink);
                    for (int panel = -2; panel <= 2; panel++)
                    {
                        float z = center + panel * 2.65f;
                        Box(new Vector3(x + face * 0.016f, 2.05f, z), new Vector3(0.032f, 3.15f, 0.07f), Frame);
                        if (panel % 2 == 0) ServicePanel(x, z + 0.75f, face);
                    }
                    Box(new Vector3(x + face * 0.03f, 3.3f, center + 1.32f), new Vector3(0.045f, 0.74f, 2.35f), Ink);
                    bool sideLane = face == side;
                    string label = sideLane ? (side < 0 ? "RESEARCH" : "EXCAVATION") : center == 0f ? "LAB 02" : "SERVICE";
                    Sign(label, new Vector3(x + face * 0.062f, 3.3f, center + 1.32f),
                        face > 0 ? -90f : 90f, 2.16f, 0.62f, sideLane ? (side < 0 ? Research : Hazard) : PaintWhite);
                    if (sideLane && side < 0)
                    {
                        // Research wing: a lit teal strip along the wall, in front of the panel ribs
                        Box(new Vector3(x + face * 0.045f, 2.85f, center), new Vector3(0.02f, 0.06f, 13.6f), Research, true);
                    }
                    else if (sideLane)
                    {
                        // Excavation lane: hazard slats over the base trim
                        Box(new Vector3(x + face * 0.035f, 0.23f, center), new Vector3(0.03f, 0.36f, 13.8f), Ink);
                        for (float dz = -6.6f; dz <= 6.61f; dz += 0.6f)
                            Add(PrimitiveType.Cube, new Vector3(x + face * 0.056f, 0.23f, center + dz), new Vector3(0.012f, 0.38f, 0.12f), Hazard,
                                Quaternion.Euler(45f, 0f, 0f));
                    }
                    Box(new Vector3(x + face * 0.035f, 4.15f, center + 1.32f), new Vector3(0.035f, 0.08f, 1.8f), Lamp, true);
                }
            }

            // Real-looking cargo airlocks and wall cladding on the already solid outer walls.
            // The painted door remains visibly closed; no new passage is suggested.
            float zWall = side * 39.975f;
            for (int i = -3; i <= 3; i++)
            {
                float x = i * 10.5f;
                Box(new Vector3(x, 5.52f, zWall), new Vector3(9.9f, 0.53f, 0.05f), Hull);
                Box(new Vector3(side * 39.975f, 5.52f, x), new Vector3(0.05f, 0.53f, 9.9f), Hull);
                // The base deck (x -10..10, 2.5 m up against this wall) has its own central station
                // ID; a 3.2 m airlock beside it would be half buried in the deck
                if (Mathf.Abs(x) < 12f) continue;
                Box(new Vector3(x, 2.4f, zWall), new Vector3(3.2f, 3.5f, 0.05f), Frame);
                Box(new Vector3(x, 2.4f, zWall - side * 0.04f), new Vector3(2.8f, 3.1f, 0.025f), Hull);
                Box(new Vector3(x, 2.4f, zWall - side * 0.06f), new Vector3(0.08f, 3.1f, 0.018f), Ink);
                Box(new Vector3(x, 3.6f, zWall - side * 0.065f), new Vector3(1.3f, 0.30f, 0.025f), Glass);
                for (int edge = -1; edge <= 1; edge += 2)
                {
                    Box(new Vector3(x + edge * 1.48f, 2.4f, zWall - side * 0.073f), new Vector3(0.09f, 3.1f, 0.028f), Ink);
                    Box(new Vector3(x + edge * 1.22f, 3.85f, zWall - side * 0.082f), new Vector3(0.12f, 0.11f, 0.026f), Lamp, true);
                }
                Box(new Vector3(x + 1.05f, 1.8f, zWall - side * 0.085f), new Vector3(0.20f, 0.38f, 0.035f), Ink);
                Box(new Vector3(x + 1.05f, 1.89f, zWall - side * 0.105f), new Vector3(0.11f, 0.11f, 0.01f), Lamp, true);
            }
            Box(new Vector3(0f, 4.7f, zWall - side * 0.045f), new Vector3(11f, 1.0f, 0.08f), Ink);
            Sign(side < 0 ? "HABITAT 01" : "HABITAT 02", new Vector3(0f, 4.7f, zWall - side * 0.095f),
                side > 0 ? 0f : 180f, 10f, 0.8f, PaintWhite);
            // Dashed lane line down each side lane, in the lane's colour (clear of the apron marks)
            for (float lz = -27f; lz <= 27f; lz += 3f)
                Box(new Vector3(side * 15.6f, 0.012f, lz), new Vector3(0.25f, 0.012f, 2f), side < 0 ? Research : Hazard);
            // Base-side apron markings, away from the existing stairs and routes.
            for (int i = 0; i < 6; i++)
            {
                float x = side * (17f + i * 3.2f);
                Box(new Vector3(x, 0.012f, side * 31f), new Vector3(1.7f, 0.012f, 0.09f), PaintWhite);
                Box(new Vector3(-x, 0.012f, side * 31f), new Vector3(1.7f, 0.012f, 0.09f), PaintWhite);
            }
            // Identify the central laboratory/bridge on the existing tower side parapet.
            Box(new Vector3(side * 6.023f, 3.88f, 0f), new Vector3(0.046f, 0.58f, 4.6f), Ink);
            Sign("CONTROL", new Vector3(side * 6.058f, 3.88f, 0f), side > 0 ? -90f : 90f, 4.3f, 0.5f, PaintWhite);
        }
        Flush("Arena Details");
    }

    private void BuildInteriorSystems()
    {
        // Closed habitat wall bays already authored at z = +/-40. Their upper wall area
        // can carry visible engineering systems without changing floor or cover.
        for (int side = -1; side <= 1; side += 2)
        {
            float z = side * 39.86f;
            Color utility = side < 0 ? new Color(.47f,.60f,.57f) : new Color(.60f,.52f,.39f);
            for (int bay = -2; bay <= 2; bay++)
            {
                if (bay == 0) continue;
                float x = bay * 10.5f + 2.8f;
                // Over the base deck (x -10..10, top 2.5 m) the bay sits higher, clear of its floor
                float dy = Mathf.Abs(x) < 11f ? 0.18f : 0f;
                Box(new Vector3(x, 3.12f + dy, z), new Vector3(1.9f, 1.44f, .12f), Ink);
                Box(new Vector3(x, 3.12f + dy, z-side*.075f), new Vector3(1.72f, 1.28f, .04f), Hull);
                if (side < 0)
                {
                    // Habitat life-support: two circulation cartridges and an oxygen gauge.
                    for(int k=-1;k<=1;k+=2)
                    {
                        Cylinder(new Vector3(x+k*.49f,3.13f+dy,z-side*.16f),new Vector3(.33f,.45f,.30f),utility,Quaternion.identity);
                        Box(new Vector3(x+k*.49f,3.53f+dy,z-side*.26f),new Vector3(.45f,.08f,.11f),Frame);
                    }
                    Box(new Vector3(x,3.13f+dy,z-side*.13f),new Vector3(.28f,.52f,.06f),Ink);
                    Box(new Vector3(x,3.22f+dy,z-side*.17f),new Vector3(.18f,.21f,.026f),Lamp,true);
                }
                else
                {
                    // Engineering: radiator fins and manifold. The cabin front stays flush.
                    for(int k=-3;k<=3;k++)
                        Box(new Vector3(x+k*.19f,3.18f+dy,z-side*.13f),new Vector3(.095f, .82f,.065f),Frame);
                    Box(new Vector3(x,2.72f+dy,z-side*.19f),new Vector3(1.45f,.13f,.11f),utility);
                }
            }
        }
        Flush("Habitat and engineering wall systems");
    }

    // Reusable low-profile equipment panel; uses the same wall-detail mesh batches.
    private void ServicePanel(float x, float z, int face)
    {
        Box(new Vector3(x + face * 0.027f, 1.05f, z), new Vector3(0.048f, 0.56f, 1.05f), Ink);
        Box(new Vector3(x + face * 0.055f, 1.05f, z), new Vector3(0.012f, 0.42f, 0.88f), Frame);
        for (int row = 0; row < 3; row++)
            Box(new Vector3(x + face * 0.064f, 0.93f + row * 0.11f, z - 0.09f), new Vector3(0.014f, 0.025f, 0.52f), Ink);
        Box(new Vector3(x + face * 0.066f, 1.14f, z + 0.30f), new Vector3(0.015f, 0.055f, 0.07f), Lamp, true);
    }

    // Two mirrored habitat complexes: tall enough to be seen beyond the existing 6 m wall.
    private void BuildHabitat(int side)
    {
        float z = side * 54f;
        Quaternion across = Quaternion.Euler(0f, 0f, 90f);
        foreach (float x in new[] { -12f, 12f })
        {
            Box(new Vector3(x, -0.15f, z), new Vector3(21f, 2.5f, 12f), Frame, shadows: true);
            foreach (float support in new[] { -6.5f, 6.5f })
                Box(new Vector3(x + support, 2f, z), new Vector3(2.1f, 3.3f, 8f), Ink);
            Cylinder(new Vector3(x, 6.0f, z), new Vector3(9f, 9f, 9f), Hull, across, true);
            foreach (float band in new[] { -8.6f, -4.4f, 4.4f, 8.6f })
                Cylinder(new Vector3(x + band, 6f, z), new Vector3(9.15f, 0.22f, 9.15f), Frame, across);
            foreach (int i in new[] { -2, -1, 0, 1, 2 })
            {
                float px = x + i * 2.55f;
                Box(new Vector3(px, 7.0f, z - side * 4.43f), new Vector3(1.55f, 0.75f, 0.22f), Ink);
                Box(new Vector3(px, 7.0f, z - side * 4.59f), new Vector3(1.25f, 0.49f, 0.10f), Glass);
            }
            Box(new Vector3(x, 8.35f, z - side * 3.95f), new Vector3(4.7f, 0.65f, 0.26f), Ink);
            Sign("LUNAR SYSTEMS", new Vector3(x, 8.35f, z - side * 4.12f), side > 0 ? 0f : 180f, 4.4f, 0.58f, PaintWhite);
            // Equipment tray and ventilation paneling on the upper hull.
            Box(new Vector3(x, 10.6f, z), new Vector3(7.4f, 0.40f, 3.5f), Frame);
            for (int i = -3; i <= 3; i++)
                Box(new Vector3(x + i * 0.9f, 10.87f, z), new Vector3(0.20f, 0.14f, 2.7f), Hull);
        }
        Cylinder(new Vector3(0f, 6f, z), new Vector3(4.4f, 4.2f, 4.4f), Frame, across);
        foreach (float x in new[] { -3.2f, 3.2f })
            Cylinder(new Vector3(x, 6f, z), new Vector3(4.65f, 0.3f, 4.65f), Ink, across);

        // A science/greenhouse pressure dome on a supported plinth behind the modules.
        Vector3 dome = new Vector3(side * 25f, 5f, side * 67f);
        Cylinder(dome - Vector3.up * 3.8f, new Vector3(13.6f, 1.4f, 13.6f), Frame, Quaternion.identity, true);
        Add(PrimitiveType.Sphere, dome, new Vector3(12.8f, 10f, 12.8f), Hull, Quaternion.identity, shadows: true);
        Cylinder(dome, new Vector3(13f, 0.20f, 13f), Ink, Quaternion.identity);
        Box(dome + new Vector3(0f, 0.8f, -side * 6.4f), new Vector3(3f, 1.5f, 0.32f), Glass);

        // Tall lattice communications mast: recognisable above the wall from player height.
        Vector3 mast = new Vector3(-side * 29f, 0f, side * 55f);
        Box(mast + Vector3.up * 0.1f, new Vector3(5.6f, 2.6f, 5.6f), Frame);
        foreach (float dx in new[] { -1.45f, 1.45f })
        foreach (float dz in new[] { -1.45f, 1.45f })
            Beam(mast + new Vector3(dx, 1f, dz), mast + new Vector3(dx * 0.5f, 20f, dz * 0.5f), 0.23f, Frame);
        for (int i = 0; i < 5; i++)
        {
            float y = 1f + i * 3.8f;
            float a = Mathf.Lerp(1.45f, 0.725f, (y - 1f) / 19f);
            float b = Mathf.Lerp(1.45f, 0.725f, (y + 3.8f - 1f) / 19f);
            foreach (int f in new[] { -1, 1 })
            {
                Beam(mast + new Vector3(-a, y, f * a), mast + new Vector3(b, y + 3.8f, f * b), 0.15f, Frame);
                Beam(mast + new Vector3(f * a, y, -a), mast + new Vector3(f * b, y + 3.8f, b), 0.15f, Frame);
            }
        }
        Box(mast + Vector3.up * 20f, new Vector3(2.3f, 0.7f, 2.3f), Hull);
        // Directional panel antenna with separate feed and backing.
        Quaternion facing = Quaternion.Euler(0f, side > 0 ? 0f : 180f, 0f);
        Vector3 antenna = mast + Vector3.up * 17f + facing * new Vector3(0f, 0f, -2f);
        Add(PrimitiveType.Cube, antenna, new Vector3(4.1f, 3.4f, 0.32f), Hull, facing);
        Add(PrimitiveType.Cube, antenna + facing * new Vector3(0f, 0f, -0.22f), new Vector3(3.65f, 2.9f, 0.12f), Glass, facing);
        Beam(antenna, mast + Vector3.up * 17f, 0.4f, Ink);
        Box(mast + Vector3.up * 20.6f, Vector3.one * 0.36f, Lamp, true);
    }

    private void BuildPower(int side)
    {
        float x = side * 53f;
        Quaternion tilt = Quaternion.Euler(0f, 0f, side * 55f);
        // Rows of elevated photovoltaic panels; their faces tilt towards the arena.
        foreach (float z in new[] { -24f, -8f, 8f, 24f })
        {
            Vector3 center = new Vector3(x, 8f, z);
            Box(new Vector3(x, 0f, z), new Vector3(8f, 2.6f, 12f), Frame);
            foreach (float dz in new[] { -4f, 4f })
                Beam(new Vector3(x, 1f, z + dz), new Vector3(x, 8f, z + dz), 0.46f, Frame);
            Add(PrimitiveType.Cube, center, new Vector3(10f, 0.24f, 13f), Frame, tilt, shadows: true);
            for (int ix = 0; ix < 6; ix++)
            for (int iz = 0; iz < 8; iz++)
            {
                float px = -4.6f + (ix + 0.5f) * 9.2f / 6f;
                float pz = -6.1f + (iz + 0.5f) * 12.2f / 8f;
                Add(PrimitiveType.Cube, center + tilt * new Vector3(px, 0.15f, pz),
                    new Vector3(9.2f / 6f - 0.07f, 0.04f, 12.2f / 8f - 0.07f),
                    (ix + iz) % 3 == 0 ? SolarAlt : Solar, tilt);
            }
            Add(PrimitiveType.Cube, center + tilt * new Vector3(0f, 0.19f, 0f), new Vector3(10f, 0.07f, 0.14f), Hull, tilt);
        }
    }

    private void BuildServiceYard(int side)
    {
        // Exterior equipment between the photovoltaic fields and the landing apron.
        // It is well beyond the arena walls and does not pretend to be playable cover.
        Quaternion facing = Quaternion.Euler(0f, side > 0 ? -90f : 90f, 0f);
        Vector3 at = new Vector3(side * 65f, 0.03f, -side * 23f);
        AddServiceAsset(serviceYard, ServiceAsset.PowerSkid, at, facing, 2.1f);
        AddServiceAsset(serviceYard, ServiceAsset.CoolingRack, at + Vector3.forward * 4.4f, facing, 1.9f);
        AddServiceAsset(serviceYard, ServiceAsset.CargoPod, at + Vector3.forward * -4.9f, facing, 1.65f);
        AddServiceAsset(serviceYard, ServiceAsset.SurveyMast, at + Vector3.right * side * 4.0f, facing, 1.7f);
    }

    private void BuildLanding(int side)
    {
        // One landing/service area beyond each flank, framed by the solar arrays.
        float x = side * 74f, z = side * 5f;
        Vector3 pad = new Vector3(x, 0.5f, z);
        Cylinder(pad, new Vector3(25f, 2.2f, 25f), Frame, Quaternion.identity, true);
        Cylinder(pad + Vector3.up * 2.24f, new Vector3(23.8f, 0.05f, 23.8f), Ink, Quaternion.identity);
        for (int i = 0; i < 16; i++)
        {
            float a = i * Mathf.PI / 8f;
            Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Add(PrimitiveType.Cube, pad + radial * 11.3f + Vector3.up * 2.32f,
                new Vector3(0.25f, 0.06f, 1.6f), PaintWhite, Quaternion.LookRotation(radial));
        }
        // Four-leg, uncrewed cargo lander with a high cabin and thermal insulation.
        Vector3 body = pad + Vector3.up * 6.8f;
        Box(body, new Vector3(5.1f, 3.4f, 5.1f), Thermal, shadows: true);
        Cylinder(body + Vector3.up * 2.8f, new Vector3(4.2f, 1.7f, 4.2f), Hull, Quaternion.identity, true);
        Cylinder(body - Vector3.up * 2.1f, new Vector3(2.1f, 0.7f, 2.1f), Ink, Quaternion.identity);
        foreach (float dx in new[] { -1f, 1f })
        foreach (float dz in new[] { -1f, 1f })
        {
            Vector3 foot = pad + new Vector3(dx * 4.6f, 2.35f, dz * 4.6f);
            Vector3 hip = body + new Vector3(dx * 2.15f, -0.85f, dz * 2.15f);
            Beam(hip, foot, 0.36f, Hull);
            Beam(body + new Vector3(dx * 1.5f, -1.45f, dz * 1.5f), Vector3.Lerp(hip, foot, 0.7f), 0.18f, Frame);
            Cylinder(foot, new Vector3(1.4f, 0.14f, 1.4f), Frame, Quaternion.identity);
        }
        Box(body + new Vector3(-side * 2.12f, 2.8f, 0f), new Vector3(0.23f, 0.85f, 2.1f), Glass);
        Beam(body + Vector3.up * 4.0f, body + Vector3.up * 6.2f, 0.13f, Frame);
        Box(body + Vector3.up * 6.25f, Vector3.one * 0.30f, Lamp, true);

        // Pressurized resource tanks on an exterior service skid.
        float tankZ = z + side * 22f;
        Box(new Vector3(x, 0f, tankZ), new Vector3(11f, 3f, 10f), Frame);
        foreach (float dx in new[] { -3f, 3f })
        {
            Vector3 tank = new Vector3(x + dx, 4f, tankZ);
            Add(PrimitiveType.Capsule, tank, new Vector3(4.2f, 2.7f, 4.2f), Hull, Quaternion.identity, shadows: true);
            foreach (float y in new[] { -1.3f, 1.3f })
                Cylinder(tank + Vector3.up * y, new Vector3(4.3f, 0.12f, 4.3f), Frame, Quaternion.identity);
            Beam(tank + Vector3.up * 2.7f, tank + new Vector3(0f, 3.4f, -side * 3f), 0.22f, Frame);
        }
    }
}
