using UnityEngine;
using UnityEngine.SceneManagement;

// Test Site 07's launch complex on the eastern flats, built by MapLook when the map loads: a rocket
// with two boosters on a pad, its service gantry with swing arms, two lightning masts, propellant
// spheres, a blockhouse and a radar dish turned towards the rocket, with red beacons blinking. It
// stands about 140 m east of the arena in the gap between two of the backdrop's mesas, so both teams
// see it side-on over the buildings, softened by the desert haze. Scenery only (no colliders, no
// shadows), in the map palette; local on every peer. The rest of the backdrop (desert, highways,
// mesas) is the kit's (Editor/TestSite07/Layout.cs).
public class LaunchSite : SetDressing
{
    // The pad's centre in the map's space (the arena is x 0-120, z 0-90)
    private static readonly Vector3 PadCentre = new Vector3(190f, 0f, 66f);

    // Map palette (Tools/MapPalette/palette.py)
    private static readonly Color Light = new Color(0.890f, 0.910f, 0.933f);
    private static readonly Color Ink = new Color(0.118f, 0.157f, 0.208f);
    private static readonly Color Deep = new Color(0.184f, 0.235f, 0.298f);
    private static readonly Color Steel = new Color(0.424f, 0.478f, 0.545f);
    private static readonly Color Mist = new Color(0.596f, 0.647f, 0.706f);
    private static readonly Color Rose = new Color(0.722f, 0.447f, 0.420f);
    private static readonly Color Navy = new Color(0.243f, 0.353f, 0.502f);
    private static readonly Color Beacon = new Color(1f, 0.25f, 0.2f);

    public static void Build(Scene scene)
    {
        LaunchSite site = new GameObject("Launch Site").AddComponent<LaunchSite>();
        SceneManager.MoveGameObjectToScene(site.gameObject, scene);
        site.BuildPad();
        site.BuildRocket();
        site.BuildGantry();
        site.BuildSupport();
        // Too far for the sun's shadows to reach, so none are drawn
        foreach (Renderer r in site.GetComponentsInChildren<Renderer>())
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static Vector3 At(float x, float y, float z) => PadCentre + new Vector3(x, y, z);

    private Transform Cylinder(string name, Vector3 centre, float radius, float height, Color color, bool lit = false)
        => Part(name, PrimitiveType.Cylinder, centre, Quaternion.identity, new Vector3(radius * 2f, height * 0.5f, radius * 2f), color, lit);

    private Transform Box(string name, Vector3 centre, Vector3 size, Color color, float yaw = 0f, float roll = 0f)
        => Part(name, PrimitiveType.Cube, centre, Quaternion.Euler(0f, yaw, roll), size, color);

    // A round concrete pad with a darker flame trench running out east
    private void BuildPad()
    {
        Cylinder("Pad", At(0f, 0.5f, 0f), 18f, 1f, Mist);
        Cylinder("Pad Ring", At(0f, 1.02f, 0f), 7f, 0.02f, Steel);
        Box("Flame Trench", At(22f, 0.02f, 0f), new Vector3(26f, 0.06f, 7f), Deep);
        Box("Trench Wall", At(22f, 1.2f, 4f), new Vector3(26f, 2.4f, 0.6f), Mist);
        Box("Trench Wall", At(22f, 1.2f, -4f), new Vector3(26f, 2.4f, 0.6f), Mist);
        Box("Launch Mount", At(0f, 2.5f, 0f), new Vector3(9f, 3f, 9f), Deep);
    }

    // A two-stage rocket with a payload fairing and two strap-on boosters, about 65 m tall
    private void BuildRocket()
    {
        const float r = 3f, baseY = 4f, first = 36f, second = 18f;
        Cylinder("First Stage", At(0f, baseY + first * 0.5f, 0f), r, first, Light);
        Cylinder("Interstage", At(0f, baseY + first + 1f, 0f), r + 0.05f, 2f, Ink);
        Cylinder("Second Stage", At(0f, baseY + first + 2f + second * 0.5f, 0f), r, second, Light);
        Cylinder("Stage Band", At(0f, baseY + 8f, 0f), r + 0.05f, 1.2f, Navy);
        Cylinder("Stage Band", At(0f, baseY + first + 2f + second - 2f, 0f), r + 0.05f, 0.8f, Ink);
        float top = baseY + first + 2f + second;
        Cylinder("Fairing", At(0f, top + 3f, 0f), r + 0.3f, 6f, Light);
        Part("Fairing Nose", PrimitiveType.Sphere, At(0f, top + 6f, 0f), Quaternion.identity, new Vector3((r + 0.3f) * 2f, 9f, (r + 0.3f) * 2f), Light);
        Box("Flag Stripe", At(0f, baseY + 22f, -r), new Vector3(1.6f, 8f, 0.2f), Navy);
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 booster = new Vector3(0f, 0f, side * (r + 1.7f));
            Cylinder("Booster", At(booster.x, baseY + 13f, booster.z), 1.6f, 26f, Light);
            Part("Booster Nose", PrimitiveType.Sphere, At(booster.x, baseY + 26f, booster.z), Quaternion.identity, new Vector3(3.2f, 5f, 3.2f), Light);
            Cylinder("Booster Band", At(booster.x, baseY + 3f, booster.z), 1.65f, 1f, Ink);
        }
        for (int i = 0; i < 4; i++)
        {
            Quaternion yaw = Quaternion.Euler(0f, 45f + i * 90f, 0f);
            Part("Fin", PrimitiveType.Cube, At(0f, baseY + 2.5f, 0f) + yaw * new Vector3(0f, 0f, r + 1.2f), yaw, new Vector3(0.3f, 5f, 2.6f), Ink);
        }
    }

    // The service gantry west of the rocket (the arena side): a lattice tower with swing arms, a
    // crane jib on top and a beacon
    private void BuildGantry()
    {
        const float x = -11f, half = 3f, height = 74f;
        foreach (Vector2 c in new[] { new Vector2(-half, -half), new Vector2(half, -half), new Vector2(-half, half), new Vector2(half, half) })
            Box("Gantry Leg", At(x + c.x, height * 0.5f, c.y), new Vector3(0.7f, height, 0.7f), Rose);
        for (float y = 6f; y < height; y += 6f)
        {
            Box("Gantry Deck", At(x, y, 0f), new Vector3(half * 2f + 0.7f, 0.4f, half * 2f + 0.7f), Rose);
            foreach (int side in new[] { -1, 1 })
                Box("Gantry Brace", At(x, y - 3f, side * half), new Vector3(0.25f, 8.3f, 0.25f), Rose, 0f, side * 45f);
        }
        foreach (float y in new[] { 26f, 44f, 58f })
            // From the gantry's face (x + half) to the rocket's skin (radius 3)
            Box("Swing Arm", At((x + half - 3f) * 0.5f, y, 0f), new Vector3(-(x + half) - 3f, 0.8f, 1.6f), Rose);
        Box("Crane Jib", At(x + 4f, height + 1f, 0f), new Vector3(16f, 1f, 1f), Rose);
        Blink(Part("Gantry Beacon", PrimitiveType.Sphere, At(x, height + 2.2f, 0f), Quaternion.identity, Vector3.one * 1.1f, Beacon, lit: true), Beacon, 1.8f, 0f);
    }

    // Lightning masts, and on the arena side (the mesas close in east of the pad) propellant spheres,
    // the blockhouse and a radar dish
    private void BuildSupport()
    {
        foreach (Vector2 m in new[] { new Vector2(-14f, 16f), new Vector2(12f, -13f) })
        {
            Cylinder("Lightning Mast", At(m.x, 42f, m.y), 0.6f, 84f, Steel);
            Blink(Part("Mast Beacon", PrimitiveType.Sphere, At(m.x, 84.8f, m.y), Quaternion.identity, Vector3.one * 1f, Beacon, lit: true), Beacon, 1.8f, 0.5f);
        }
        foreach (Vector2 s in new[] { new Vector2(-28f, 18f), new Vector2(-20f, 26f) })
        {
            Part("Propellant Sphere", PrimitiveType.Sphere, At(s.x, 7f, s.y), Quaternion.identity, Vector3.one * 8f, Light);
            for (int i = 0; i < 4; i++)
            {
                Quaternion yaw = Quaternion.Euler(0f, i * 90f + 45f, 0f);
                Box("Sphere Leg", At(s.x, 2f, s.y) + yaw * new Vector3(0f, 0f, 2.4f), new Vector3(0.4f, 4f, 0.4f), Steel);
            }
        }
        Box("Blockhouse", At(-38f, 2.5f, -24f), new Vector3(14f, 5f, 10f), Mist, 20f);
        Part("Blockhouse Dome", PrimitiveType.Sphere, At(-38f, 5f, -24f), Quaternion.Euler(0f, 20f, 0f), new Vector3(12f, 4f, 8f), Mist);
        Box("Blockhouse Slit", At(-37f, 3.4f, -29.1f), new Vector3(6f, 0.4f, 0.2f), Ink, 20f);

        Vector3 dish = At(-44f, 0f, 8f);
        Box("Radar Base", dish + new Vector3(0f, 3f, 0f), new Vector3(4f, 6f, 4f), Steel);
        Vector3 toRocket = At(0f, 40f, 0f) - (dish + new Vector3(0f, 8f, 0f));
        Part("Radar Dish", PrimitiveType.Sphere, dish + new Vector3(0f, 8f, 0f), Quaternion.LookRotation(toRocket.normalized, Vector3.up),
            new Vector3(9f, 9f, 2f), Light);
        Part("Radar Feed", PrimitiveType.Cylinder, dish + new Vector3(0f, 8f, 0f) + toRocket.normalized * 2.2f, Quaternion.FromToRotation(Vector3.up, toRocket),
            new Vector3(0.3f, 1.6f, 0.3f), Steel);
    }
}
