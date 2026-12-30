using UnityEngine;
using UnityEngine.SceneManagement;

// A rocket launch complex for a map's backdrop, built by MapLook when the map loads: a rocket with two
// boosters on a pad, its service gantry with swing arms, two lightning masts and red beacons blinking.
//  - Test Site 07 (Full): on the eastern flats about 140 m from the arena, in the gap between two of
//    the backdrop's mesas, so both teams see it side-on; with propellant spheres, a blockhouse and a
//    radar dish turned towards the rocket on the arena side. The rest of the backdrop (desert,
//    highways, mesas) is the kit's (Editor/TestSite07/Layout.cs).
//  - Downtown: a batched pad and tank farm at the end of the east road, with
//    the service tower and boosters presented side-on to the town.
// The complex is laid out in its own frame (x: from the rocket towards the flame trench, z: across),
// turned by heading. The rocket and the swing arms move when it launches near a match's end
// (RocketLaunch). Scenery only (no colliders, no shadows), in the map palette; local on every peer.
public class LaunchSite : SetDressing
{
    public static readonly Vector3 TestSitePad = new Vector3(190f, 0f, 66f);
    public static readonly Vector3 DowntownPad = new Vector3(190f, 0f, 25f);

    // Map palette (Tools/MapPalette/palette.py)
    private static readonly Color Light = new Color(0.890f, 0.910f, 0.933f);
    private static readonly Color Ink = new Color(0.118f, 0.157f, 0.208f);
    private static readonly Color Deep = new Color(0.184f, 0.235f, 0.298f);
    private static readonly Color Steel = new Color(0.424f, 0.478f, 0.545f);
    private static readonly Color Mist = new Color(0.596f, 0.647f, 0.706f);
    private static readonly Color Rose = new Color(0.722f, 0.447f, 0.420f);
    private static readonly Color Navy = new Color(0.243f, 0.353f, 0.502f);
    private static readonly Color Sand = new Color(0.78f, 0.69f, 0.55f);
    private static readonly Color Beacon = new Color(1f, 0.25f, 0.2f);

    private StaticGeometry downtownGeometry;
    private readonly StaticGeometry serviceAssets = new();
    // The rocket and the gantry's swing arms, which move at a launch (RocketLaunch)
    private readonly StaticGeometry rocketGeometry = new(), armGeometry = new();
    private StaticGeometry into;
    private const float ArmHinge = -8f, EngineHeight = 4f;
    private Vector3 centre;
    private Quaternion turn;

    // full: the support buildings too (close enough to read); ground: a patch of ground under it
    public static void Build(Scene scene, Vector3 padCentre, float heading, bool full, bool ground)
    {
        bool downtown = scene.name == "Downtown";
        if (downtown)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.GetComponent<LaunchSite>() != null) return;
        }
        LaunchSite site = new GameObject("Launch Site").AddComponent<LaunchSite>();
        SceneManager.MoveGameObjectToScene(site.gameObject, scene);
        site.centre = padCentre;
        site.turn = Quaternion.Euler(0f, heading, 0f);
        if (downtown) site.into = site.downtownGeometry = new StaticGeometry();
        if (ground) site.Cylinder("Ground", new Vector3(0f, -0.2f, 0f), 80f, 0.2f, Sand);
        site.BuildPad();
        // Offset the boosters from the gantry axis in Downtown's west-facing profile.
        if (downtown) site.turn = Quaternion.Euler(0f, heading - 55f, 0f);
        site.into = site.rocketGeometry;
        site.BuildRocket();
        site.into = site.downtownGeometry;
        Transform rocket = site.Moving("Rocket", site.rocketGeometry, padCentre);
        site.turn = Quaternion.Euler(0f, heading, 0f);
        site.BuildGantry();
        site.BuildMasts();
        if (full)
        {
            site.BuildSupport();
            site.BuildServiceAssets();
            site.serviceAssets.Flush(site, "Launch engineering equipment");
        }
        if (downtown)
        {
            site.BuildDowntownServices();
            site.downtownGeometry.Flush(site, "Downtown launch complex");
            site.enabled = false;
        }
        Transform arms = site.Moving("Swing Arms", site.armGeometry, site.At(ArmHinge, 0f, 0f));
        RocketLaunch.Create(site.transform, rocket, arms, padCentre, site.turn * Vector3.right, EngineHeight);
        // Too far for the sun's shadows to reach, so none are drawn
        foreach (Renderer r in site.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // A group's pieces under one transform that turns and moves about 'pivot'
    private Transform Moving(string name, StaticGeometry pieces, Vector3 pivot)
    {
        Transform group = new GameObject(name).transform;
        group.SetParent(transform, false);
        group.position = pivot;
        int first = transform.childCount;
        pieces.Flush(this, name);
        while (transform.childCount > first) transform.GetChild(first).SetParent(group, true);
        return group;
    }

    // A point in the complex's frame, in world space
    private Vector3 At(Vector3 local) => centre + turn * local;
    private Vector3 At(float x, float y, float z) => At(new Vector3(x, y, z));

    private void OnDestroy()
    {
        downtownGeometry?.Release();
        serviceAssets.Release();
        rocketGeometry.Release();
        armGeometry.Release();
    }

    private void Piece(string name, PrimitiveType type, Vector3 local, Quaternion rotation, Vector3 scale, Color color)
    {
        if (into == null) Part(name, type, At(local), turn * rotation, scale, color);
        else into.Add(type, color, Matrix4x4.TRS(At(local), turn * rotation, scale));
    }

    private void Cylinder(string name, Vector3 local, float radius, float height, Color color)
        => Piece(name, PrimitiveType.Cylinder, local, Quaternion.identity, new Vector3(radius * 2f, height * 0.5f, radius * 2f), color);

    private void Box(string name, Vector3 local, Vector3 size, Color color, float yaw = 0f, float roll = 0f)
        => Piece(name, PrimitiveType.Cube, local, Quaternion.Euler(0f, yaw, roll), size, color);

    private void BeaconAt(string name, Vector3 local, float size, float phase)
    {
        if (downtownGeometry != null)
        {
            Piece(name, PrimitiveType.Sphere, local, Quaternion.identity, Vector3.one * size, Rose);
            return;
        }
        Blink(Part(name, PrimitiveType.Sphere, At(local), turn, Vector3.one * size, Beacon, lit: true), Beacon, 1.8f, phase);
    }

    private void BuildDowntownServices()
    {
        // Enclosed lift shaft and a glazed control level inside the existing lattice.
        Box("Lift shaft", new Vector3(-11f, 33f, 0f), new Vector3(2.6f, 66f, 2.6f), Steel);
        Box("Service cab", new Vector3(-11f, 67.5f, 0f), new Vector3(7.2f, 3f, 7.2f), Mist);
        Box("Service cab glazing", new Vector3(-11f, 68f, 0f), new Vector3(7.3f, 1.1f, 7.3f), Navy);
        for (int level = 0; level < 12; level++)
        {
            Quaternion slope = Quaternion.Euler(level % 2 == 0 ? 45f : -45f, 0f, 0f);
            for (int side = -1; side <= 1; side += 2)
                Piece("Tower side brace", PrimitiveType.Cube, new Vector3(-11f + side * 3f, level * 6f + 3f, 0f),
                    slope, new Vector3(0.35f, 8.45f, 0.35f), Steel);
        }
        // Service apron and paired storage vessels behind the flame trench, clear of the access road.
        Box("Storage apron", new Vector3(21f, 0.1f, 19f), new Vector3(27f, 0.2f, 14f), Mist);
        for (int i = 0; i < 2; i++)
        {
            float x = 14f + i * 13f;
            Cylinder("Tank footing", new Vector3(x, 0.7f, 19f), 4.6f, 1f, Steel);
            Cylinder("Tank shell", new Vector3(x, 6.7f, 19f), 4f, 11f, Light);
            Piece("Tank dome", PrimitiveType.Sphere, new Vector3(x, 12.2f, 19f), Quaternion.identity,
                new Vector3(8f, 3.4f, 8f), Light);
            Cylinder("Tank band", new Vector3(x, 8.5f, 19f), 4.06f, 0.9f, Navy);
        }
        Box("Pipe rack", new Vector3(9.5f, 3.2f, 11.5f), new Vector3(21f, 0.65f, 1.1f), Steel);
        for (int i = 0; i < 4; i++)
            Box("Pipe support", new Vector3(i * 6f, 1.5f, 11.5f), new Vector3(0.5f, 3f, 0.8f), Deep);
    }

    // A round concrete pad with a darker flame trench running out away from the gantry
    private void BuildPad()
    {
        Cylinder("Pad", new Vector3(0f, 0.5f, 0f), 18f, 1f, Mist);
        Cylinder("Pad Ring", new Vector3(0f, 1.02f, 0f), 7f, 0.02f, Steel);
        Box("Flame Trench", new Vector3(22f, 0.02f, 0f), new Vector3(26f, 0.06f, 7f), Deep);
        Box("Trench Wall", new Vector3(22f, 1.2f, 4f), new Vector3(26f, 2.4f, 0.6f), Mist);
        Box("Trench Wall", new Vector3(22f, 1.2f, -4f), new Vector3(26f, 2.4f, 0.6f), Mist);
        Box("Launch Mount", new Vector3(0f, 2.5f, 0f), new Vector3(9f, 3f, 9f), Deep);
    }

    // A two-stage rocket with a payload fairing and two strap-on boosters, about 65 m tall
    private void BuildRocket()
    {
        const float r = 3f, baseY = EngineHeight, first = 36f, second = 18f;
        Cylinder("First Stage", new Vector3(0f, baseY + first * 0.5f, 0f), r, first, Light);
        Cylinder("Interstage", new Vector3(0f, baseY + first + 1f, 0f), r + 0.05f, 2f, Ink);
        Cylinder("Second Stage", new Vector3(0f, baseY + first + 2f + second * 0.5f, 0f), r, second, Light);
        Cylinder("Stage Band", new Vector3(0f, baseY + 8f, 0f), r + 0.05f, 1.2f, Navy);
        Cylinder("Stage Band", new Vector3(0f, baseY + first + 2f + second - 2f, 0f), r + 0.05f, 0.8f, Ink);
        float top = baseY + first + 2f + second;
        Cylinder("Fairing", new Vector3(0f, top + 3f, 0f), r + 0.3f, 6f, Light);
        Piece("Fairing Nose", PrimitiveType.Sphere, new Vector3(0f, top + 6f, 0f), Quaternion.identity, new Vector3((r + 0.3f) * 2f, 9f, (r + 0.3f) * 2f), Light);
        Box("Flag Stripe", new Vector3(-r, baseY + 22f, 0f), new Vector3(0.2f, 8f, 1.6f), Navy);
        foreach (int side in new[] { -1, 1 })
        {
            float z = side * (r + 1.7f);
            Cylinder("Booster", new Vector3(0f, baseY + 13f, z), 1.6f, 26f, Light);
            Piece("Booster Nose", PrimitiveType.Sphere, new Vector3(0f, baseY + 26f, z), Quaternion.identity, new Vector3(3.2f, 5f, 3.2f), Light);
            Cylinder("Booster Band", new Vector3(0f, baseY + 3f, z), 1.65f, 1f, Ink);
        }
        for (int i = 0; i < 4; i++)
        {
            Quaternion yaw = Quaternion.Euler(0f, 45f + i * 90f, 0f);
            Piece("Fin", PrimitiveType.Cube, new Vector3(0f, baseY + 2.5f, 0f) + yaw * new Vector3(0f, 0f, r + 1.2f), yaw, new Vector3(0.3f, 5f, 2.6f), Ink);
        }
    }

    // The service gantry on the rocket's -x side: a lattice tower with swing arms, a crane jib on top
    // and a beacon
    private void BuildGantry()
    {
        const float x = -11f, half = 3f, height = 74f;
        foreach (Vector2 c in new[] { new Vector2(-half, -half), new Vector2(half, -half), new Vector2(-half, half), new Vector2(half, half) })
            Box("Gantry Leg", new Vector3(x + c.x, height * 0.5f, c.y), new Vector3(0.7f, height, 0.7f), Rose);
        for (float y = 6f; y < height; y += 6f)
        {
            Box("Gantry Deck", new Vector3(x, y, 0f), new Vector3(half * 2f + 0.7f, 0.4f, half * 2f + 0.7f), Rose);
            foreach (int side in new[] { -1, 1 })
                Box("Gantry Brace", new Vector3(x, y - 3f, side * half), new Vector3(0.25f, 8.3f, 0.25f), Rose, 0f, side * 45f);
        }
        // From the gantry's face (x + half, where they hinge) to the rocket's skin (radius 3)
        into = armGeometry;
        foreach (float y in new[] { 26f, 44f, 58f })
            Box("Swing Arm", new Vector3((x + half - 3f) * 0.5f, y, 0f), new Vector3(-(x + half) - 3f, 0.8f, 1.6f), Rose);
        into = downtownGeometry;
        Box("Crane Jib", new Vector3(x + 4f, height + 1f, 0f), new Vector3(16f, 1f, 1f), Rose);
        BeaconAt("Gantry Beacon", new Vector3(x, height + 2.2f, 0f), 1.1f, 0f);
    }

    // Two lightning masts on opposite sides of the pad
    private void BuildMasts()
    {
        foreach (Vector2 m in new[] { new Vector2(-14f, 16f), new Vector2(12f, -13f) })
        {
            Cylinder("Lightning Mast", new Vector3(m.x, 42f, m.y), 0.6f, 84f, Steel);
            BeaconAt("Mast Beacon", new Vector3(m.x, 84.8f, m.y), 1f, 0.5f);
        }
    }

    // On the gantry's side: propellant spheres, the blockhouse and a radar dish aimed at the rocket
    private void BuildServiceAssets()
    {
        // Separate machinery skids beside the blockhouse, clear of the rocket and flame trench.
        // These large-scale assets are scenery only, on the existing distant launch site.
        Quaternion q = turn * Quaternion.Euler(0f, 145f, 0f);
        Vector3 at = At(-24f, 0.03f, -23f);
        AddServiceAsset(serviceAssets, ServiceAsset.PowerSkid, at, q, 2.8f);
        AddServiceAsset(serviceAssets, ServiceAsset.CoolingRack, At(-17f, 0.03f, -24f), q, 2.6f);
        AddServiceAsset(serviceAssets, ServiceAsset.AvionicsCabinet, At(-24f, 0.03f, -31f), q, 2.8f);
        AddServiceAsset(serviceAssets, ServiceAsset.SurveyMast, At(-14f, 0.03f, -31f), q, 3.1f);
    }

    private void BuildSupport()
    {
        foreach (Vector2 s in new[] { new Vector2(-28f, 18f), new Vector2(-20f, 26f) })
        {
            Piece("Propellant Sphere", PrimitiveType.Sphere, new Vector3(s.x, 7f, s.y), Quaternion.identity, Vector3.one * 8f, Light);
            for (int i = 0; i < 4; i++)
            {
                Quaternion yaw = Quaternion.Euler(0f, i * 90f + 45f, 0f);
                Box("Sphere Leg", new Vector3(s.x, 2f, s.y) + yaw * new Vector3(0f, 0f, 2.4f), new Vector3(0.4f, 4f, 0.4f), Steel);
            }
        }
        Box("Blockhouse", new Vector3(-38f, 2.5f, -24f), new Vector3(14f, 5f, 10f), Mist, 20f);
        Piece("Blockhouse Dome", PrimitiveType.Sphere, new Vector3(-38f, 5f, -24f), Quaternion.Euler(0f, 20f, 0f), new Vector3(12f, 4f, 8f), Mist);
        Box("Blockhouse Slit", new Vector3(-37f, 3.4f, -29.1f), new Vector3(6f, 0.4f, 0.2f), Ink, 20f);

        Vector3 dish = new Vector3(-44f, 8f, 8f);
        Vector3 toRocket = new Vector3(0f, 40f, 0f) - dish;
        Box("Radar Base", new Vector3(dish.x, 3f, dish.z), new Vector3(4f, 6f, 4f), Steel);
        Piece("Radar Dish", PrimitiveType.Sphere, dish, Quaternion.LookRotation(toRocket.normalized, Vector3.up), new Vector3(9f, 9f, 2f), Light);
        Piece("Radar Feed", PrimitiveType.Cylinder, dish + toRocket.normalized * 2.2f, Quaternion.FromToRotation(Vector3.up, toRocket), new Vector3(0.3f, 1.6f, 0.3f), Steel);
    }
}
