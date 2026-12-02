using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// The main menu's backdrop: a lunar station like the Prototype map's, built in code round the menu
// model so the menu scene needn't change. The scene's town (its "Town Backdrop" and "Envirnoment"
// floor) is switched off and replaced with a landing pad at the same height (with a collider, so the
// fighting bots of MenuBattle still find ground), habitat modules, a dome, a comms mast with a dish,
// solar arrays, a parked lander and fuel tanks, kept clear of the bots' arena, on the generated lunar
// surface (MoonSurface). The sky, sun and Earth are the Moon's (MapLook.ApplyMenuMoon), with the Earth
// hung above and right of the camera's view and a low sun raking across from the left. Beacons blink.
// Made by MenuScenery; purely local presentation.
public class MenuStation : MonoBehaviour
{
    // The menu scene's town scenery, switched off
    private static readonly string[] TownRoots = { "Town Backdrop", "Envirnoment" };

    private static readonly Color Hull = new Color(0.80f, 0.82f, 0.85f);
    private static readonly Color HullDark = new Color(0.36f, 0.39f, 0.43f);
    private static readonly Color Deck = new Color(0.19f, 0.21f, 0.24f);
    private static readonly Color DeckLine = new Color(0.30f, 0.33f, 0.37f);
    private static readonly Color Solar = new Color(0.08f, 0.13f, 0.26f);
    private static readonly Color Cyan = new Color(0.12f, 0.91f, 1f);
    private static readonly Color Violet = new Color(0.64f, 0.46f, 1f);
    private static readonly Color Amber = new Color(1f, 0.67f, 0.2f);
    private static readonly Color Red = new Color(1f, 0.25f, 0.2f);

    private struct Beacon
    {
        public Renderer renderer;
        public Color color;
        public float period, phase;
    }

    private readonly List<Beacon> beacons = new List<Beacon>();
    private MaterialPropertyBlock block;
    private Vector3 origin, forward, right;

    // Builds the station for a menu camera looking at a model whose root is at modelRoot. False (and
    // the town left as it was) when there's nothing to build round.
    public static bool Create(Camera cam, Transform model)
    {
        if (cam == null || model == null) return false;
        Scene scene = model.gameObject.scene;

        // The floor the model stands on now, before the town (and its floor) goes
        float floor = model.position.y - 0.97f;
        if (Physics.Raycast(model.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && hit.transform.root != model.root)
            floor = hit.point.y;
        foreach (GameObject root in scene.GetRootGameObjects())
            if (System.Array.IndexOf(TownRoots, root.name) >= 0) root.SetActive(false);

        MenuStation station = new GameObject("Menu Station").AddComponent<MenuStation>();
        SceneManager.MoveGameObjectToScene(station.gameObject, scene);
        station.Build(cam, new Vector3(model.position.x, floor, model.position.z));
        return true;
    }

    private void Build(Camera cam, Vector3 feet)
    {
        block = new MaterialPropertyBlock();
        forward = cam.transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
        right = Vector3.Cross(Vector3.up, forward);
        origin = feet;
        transform.SetPositionAndRotation(origin, Quaternion.LookRotation(forward, Vector3.up));

        // Sun low from behind the camera's left, raking across the pad; the Earth above and right of
        // the view, over the station
        Vector3 sunTravel = right * 0.55f + forward * 0.7f + Vector3.down * 0.42f;
        Vector3 earth = Quaternion.AngleAxis(-15f, cam.transform.right) * (Quaternion.AngleAxis(20f, Vector3.up) * cam.transform.forward);
        MapLook.ApplyMenuMoon(gameObject.scene, sunTravel, earth.normalized);

        BuildPad();
        BuildHabitat();
        BuildMast();
        BuildSolarArrays();
        BuildLander();
        BuildTanks();
        // The regolith comes up to just under the pad's top, flat for 46 m round its middle (so the
        // habitat, mast, arrays and lander stand on it), then rolls away to ridges at the horizon
        MoonSurface.Build(gameObject.scene, Point(0f, 0.3f, 14f)).transform.SetParent(transform, true);

        Physics.SyncTransforms();
    }

    // In the station's frame: x right of the camera's view, y up from the floor, z away from the camera
    private Vector3 Point(float x, float y, float z) => origin + right * x + Vector3.up * y + forward * z;

    private Transform Part(string name, PrimitiveType type, Vector3 at, Vector3 scale, Vector3 euler, Color color,
        bool lit = false, bool solid = false)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = name;
        part.transform.SetParent(transform, false);
        part.transform.position = Point(at.x, at.y, at.z);
        part.transform.localRotation = Quaternion.Euler(euler);
        part.transform.localScale = scale;
        if (!solid) Destroy(part.GetComponent<Collider>());
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderer.sharedMaterial);
        if (lit) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Paint(renderer, color, lit ? 1.4f : 0f);
        return part.transform;
    }

    private void Paint(Renderer renderer, Color color, float glow)
    {
        renderer.GetPropertyBlock(block);
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        if (glow > 0f) block.SetColor("_EmissionColor", color * glow);
        renderer.SetPropertyBlock(block);
    }

    private void AddBeacon(Transform part, Color color, float period, float phase)
    {
        beacons.Add(new Beacon { renderer = part.GetComponent<Renderer>(), color = color, period = period, phase = phase });
    }

    // The landing pad the model and the bots stand on: a slab with panel seams, a landing circle,
    // light strips along its edges and amber lights blinking in a chase along the near edge
    private void BuildPad()
    {
        Part("Pad", PrimitiveType.Cube, new Vector3(0f, -0.2f, 12f), new Vector3(46f, 0.4f, 44f), Vector3.zero, Deck, solid: true);
        for (int i = -3; i <= 3; i++)
            Part("Seam", PrimitiveType.Cube, new Vector3(i * 6.5f, 0.005f, 12f), new Vector3(0.06f, 0.01f, 44f), Vector3.zero, DeckLine);
        for (int i = -3; i <= 3; i++)
            Part("Seam", PrimitiveType.Cube, new Vector3(0f, 0.005f, 12f + i * 6.2f), new Vector3(46f, 0.01f, 0.06f), Vector3.zero, DeckLine);
        Part("Landing Circle", PrimitiveType.Cylinder, new Vector3(-4f, 0.01f, 13f), new Vector3(9f, 0.005f, 9f), Vector3.zero, DeckLine);
        Part("Landing Circle Inner", PrimitiveType.Cylinder, new Vector3(-4f, 0.015f, 13f), new Vector3(8.4f, 0.005f, 8.4f), Vector3.zero, Deck);
        foreach (int side in new[] { -1, 1 })
            Part("Edge Strip", PrimitiveType.Cube, new Vector3(side * 22.8f, 0.03f, 12f), new Vector3(0.18f, 0.06f, 44f), Vector3.zero, side < 0 ? Cyan : Violet, lit: true);
        Part("Far Edge Strip", PrimitiveType.Cube, new Vector3(0f, 0.03f, 33.8f), new Vector3(46f, 0.06f, 0.18f), Vector3.zero, Cyan, lit: true);
        for (int i = 0; i < 10; i++)
        {
            Transform light = Part("Edge Light", PrimitiveType.Cube, new Vector3(-20f + i * 4.4f, 0.08f, -9.6f), new Vector3(0.3f, 0.12f, 0.3f), Vector3.zero, Amber, lit: true);
            AddBeacon(light, Amber, 2.4f, i * 0.12f);
        }
    }

    // Two habitat modules lying on cradles, joined by a tube to a dome, with lit window strips
    private void BuildHabitat()
    {
        foreach (float x in new[] { 3f, 15f })
        {
            Part("Habitat", PrimitiveType.Cylinder, new Vector3(x, 2.4f, 40f), new Vector3(4.2f, 5f, 4.2f), new Vector3(0f, 0f, 90f), Hull);
            Part("Habitat Band", PrimitiveType.Cylinder, new Vector3(x - 2.5f, 2.4f, 40f), new Vector3(4.35f, 0.25f, 4.35f), new Vector3(0f, 0f, 90f), HullDark);
            Part("Habitat Band", PrimitiveType.Cylinder, new Vector3(x + 2.5f, 2.4f, 40f), new Vector3(4.35f, 0.25f, 4.35f), new Vector3(0f, 0f, 90f), HullDark);
            Part("Windows", PrimitiveType.Cube, new Vector3(x, 2.9f, 37.85f), new Vector3(6.5f, 0.35f, 0.1f), Vector3.zero, Cyan, lit: true);
            foreach (float end in new[] { -3.5f, 3.5f })
                Part("Cradle", PrimitiveType.Cube, new Vector3(x + end, 0.4f, 40f), new Vector3(0.6f, 0.8f, 3.6f), Vector3.zero, HullDark);
        }
        Part("Connector", PrimitiveType.Cylinder, new Vector3(9f, 2.4f, 40f), new Vector3(1.6f, 1.2f, 1.6f), new Vector3(0f, 0f, 90f), HullDark);
        Part("Connector", PrimitiveType.Cylinder, new Vector3(-6f, 2f, 40f), new Vector3(1.6f, 3.6f, 1.6f), new Vector3(0f, 0f, 90f), HullDark);
        Part("Dome", PrimitiveType.Sphere, new Vector3(-15f, 0f, 42f), new Vector3(14f, 11f, 14f), Vector3.zero, Hull);
        Part("Dome Ring", PrimitiveType.Cylinder, new Vector3(-15f, 0.2f, 42f), new Vector3(14.6f, 0.2f, 14.6f), Vector3.zero, HullDark);
        Part("Dome Door", PrimitiveType.Cube, new Vector3(-15f, 1.4f, 35.05f), new Vector3(2.2f, 2.8f, 0.2f), Vector3.zero, Violet, lit: true);
        Part("Dome Window", PrimitiveType.Cube, new Vector3(-15f, 4.6f, 35.8f), new Vector3(6f, 0.3f, 0.1f), new Vector3(-22f, 0f, 0f), Cyan, lit: true);
    }

    // A lattice mast with a dish and a red beacon blinking at the top
    private void BuildMast()
    {
        const float x = 24f, z = 30f, height = 15f;
        foreach (Vector2 c in new[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(-0.5f, 0.5f), new Vector2(0.5f, 0.5f) })
            Part("Mast Leg", PrimitiveType.Cube, new Vector3(x + c.x, height * 0.5f, z + c.y), new Vector3(0.14f, height, 0.14f), Vector3.zero, HullDark);
        for (int i = 1; i < 8; i++)
            Part("Mast Brace", PrimitiveType.Cube, new Vector3(x, i * height / 8f, z - 0.5f), new Vector3(1.1f, 0.08f, 0.08f), new Vector3(0f, 0f, i % 2 == 0 ? 40f : -40f), HullDark);
        Part("Dish", PrimitiveType.Sphere, new Vector3(x - 1.4f, height - 2.5f, z), new Vector3(3.6f, 3.6f, 0.9f), new Vector3(-30f, -50f, 0f), Hull);
        Part("Dish Arm", PrimitiveType.Cube, new Vector3(x - 0.7f, height - 2.5f, z), new Vector3(1.4f, 0.12f, 0.12f), Vector3.zero, HullDark);
        AddBeacon(Part("Mast Beacon", PrimitiveType.Sphere, new Vector3(x, height + 0.3f, z), Vector3.one * 0.5f, Vector3.zero, Red, lit: true), Red, 1.6f, 0f);
    }

    // Rows of tilted solar panels on stands, off to the sides
    private void BuildSolarArrays()
    {
        for (int row = 0; row < 2; row++)
        {
            for (int i = 0; i < 4; i++)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    float x = side * (30f + i * 4.6f), z = 22f + row * 6f;
                    Part("Solar Panel", PrimitiveType.Cube, new Vector3(x, 1.6f, z), new Vector3(4f, 0.08f, 2.6f), new Vector3(-28f, 0f, 0f), Solar);
                    Part("Solar Frame", PrimitiveType.Cube, new Vector3(x, 1.62f, z), new Vector3(4.1f, 0.05f, 0.08f), new Vector3(-28f, 0f, 0f), HullDark);
                    Part("Solar Stand", PrimitiveType.Cube, new Vector3(x, 0.75f, z), new Vector3(0.12f, 1.5f, 0.12f), Vector3.zero, HullDark);
                }
            }
        }
    }

    // A parked lander on four splayed legs, off the near left corner of the pad
    private void BuildLander()
    {
        Vector3 at = new Vector3(-17f, 0f, 6f);
        Part("Lander Body", PrimitiveType.Cube, at + new Vector3(0f, 2.2f, 0f), new Vector3(3.2f, 1.8f, 3.2f), new Vector3(0f, 20f, 0f), Hull);
        Part("Lander Cabin", PrimitiveType.Sphere, at + new Vector3(0f, 3.5f, 0f), new Vector3(2.6f, 1.8f, 2.6f), Vector3.zero, Hull);
        Part("Lander Window", PrimitiveType.Cube, at + new Vector3(0.3f, 3.6f, -1.15f), new Vector3(1.2f, 0.35f, 0.1f), new Vector3(0f, 20f, 0f), Cyan, lit: true);
        Part("Lander Engine", PrimitiveType.Cylinder, at + new Vector3(0f, 1f, 0f), new Vector3(1.4f, 0.4f, 1.4f), Vector3.zero, HullDark);
        for (int i = 0; i < 4; i++)
        {
            float yaw = 20f + 45f + i * 90f;
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Part("Lander Leg", PrimitiveType.Cylinder, at + dir * 1.9f + Vector3.up * 1.1f, new Vector3(0.14f, 1.25f, 0.14f), new Vector3(28f, yaw, 0f), HullDark);
            Part("Lander Foot", PrimitiveType.Cylinder, at + dir * 2.5f + Vector3.up * 0.05f, new Vector3(0.6f, 0.05f, 0.6f), Vector3.zero, HullDark);
        }
        AddBeacon(Part("Lander Light", PrimitiveType.Sphere, at + new Vector3(0f, 4.5f, 0f), Vector3.one * 0.25f, Vector3.zero, Amber, lit: true), Amber, 2f, 0.5f);
    }

    // Fuel tanks and cargo by the near right of the pad
    private void BuildTanks()
    {
        Part("Tank", PrimitiveType.Capsule, new Vector3(13f, 1.1f, 2f), new Vector3(1.4f, 1.1f, 1.4f), Vector3.zero, Hull);
        Part("Tank", PrimitiveType.Capsule, new Vector3(14.8f, 1.1f, 3.2f), new Vector3(1.4f, 1.1f, 1.4f), Vector3.zero, Hull);
        Part("Tank Band", PrimitiveType.Cylinder, new Vector3(13f, 1.1f, 2f), new Vector3(1.46f, 0.08f, 1.46f), Vector3.zero, Amber, lit: true);
        Part("Tank Band", PrimitiveType.Cylinder, new Vector3(14.8f, 1.1f, 3.2f), new Vector3(1.46f, 0.08f, 1.46f), Vector3.zero, Amber, lit: true);
        Part("Crate", PrimitiveType.Cube, new Vector3(12.4f, 0.5f, 5.4f), new Vector3(1.4f, 1f, 1.4f), new Vector3(0f, 12f, 0f), HullDark);
        Part("Crate", PrimitiveType.Cube, new Vector3(12.6f, 1.35f, 5.3f), new Vector3(1f, 0.7f, 1f), new Vector3(0f, -8f, 0f), HullDark);
    }

    // Beacons blink: a quick flash each period (held lit with reduced motion)
    private void Update()
    {
        float time = Time.time;
        bool still = GameSettings.ReducedMotion;
        foreach (Beacon b in beacons)
        {
            if (b.renderer == null) continue;
            float t = Mathf.Repeat(time / b.period + b.phase, 1f);
            float on = still ? 0.7f : Mathf.Clamp01(1f - t * 5f);
            b.renderer.GetPropertyBlock(block);
            block.SetColor("_EmissionColor", b.color * (0.25f + 2.5f * on));
            b.renderer.SetPropertyBlock(block);
        }
    }
}
